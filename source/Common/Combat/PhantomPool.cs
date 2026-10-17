// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// native-v249 (row 63: "hagamos que hayan slots desocupados dependiendo la cantidad de enemigos de Terraria para todos los luchadores
	/// fantasma de los enemigos"): the host's side of the engine's phantom pool (MTB v2.49, mtb.h "native-v249 (v2.49)" 1). Every grab,
	/// swallow and bury of an enemy takes ITS OWN phantom victim (NpcGrab, NpcSwallow, NpcBury): an idle parked phantom when there is
	/// one, else a new one made in the next free slot (<see cref="PhantomPoolPolicy.CandidateSlots"/>: the engine-only slots 4..5
	/// only, which never hold a human or a CPU). So as many enemies can be held at once as
	/// there are phantoms: with the four slots of a match taken, the two engine-only slots still give two. No free slot: the request is
	/// refused (one client.log line per creation) and the move behaves as without the phantom (the grab whiffs, the bury launches).
	/// Before v2.49 no phantom is acquired: those DLLs only support player slots.
	/// Every phantom is hidden from the host's slot reads (MeleeCore.HiddenMask) and never touches the camera (the engine's rule).
	/// phantoms-unlimited (MTB v2.50, mtb.h "phantoms-unlimited (v2.50)" 1; the user: "que sean fantasmas aparte y no interrumpan los
	/// espacios", "no tener ese maximo de 2"): the phantoms are the engine's pool OUTSIDE player_slots, named by handles 64..79 (16: four
	/// players hold at most 8 at once, Popo + Nana each; Kirby's three enemies share one). No slot holds one, so nothing is hidden
	/// (MeleeCore.HiddenMask stays 0) and every slot stays free for a human or a CPU. A bury holds no phantom at all (NpcBury). Before
	/// v2.50 no phantom is made (v2.49 put them in engine slots 4..5).
	/// </summary>
	public static class PhantomPool
	{
		private static readonly int[] _owner = new int[GrabSeamNative.PoolCapacity];   // by pool index: 0 idle; else the owner id of a lease
		private static readonly bool[] _made = new bool[GrabSeamNative.PoolCapacity];
		private static EngineSession _session;
		private static int _spawns = -1;
		private static bool _toldFull, _toldOne;
		private static string _oldEngineSaid;

		/// <summary>Counters for the log.</summary>
		public static int Made, Refused, Watchdogs;

		/// <summary>True for a handle that names one of this session's phantoms.</summary>
		public static bool IsPhantom(int slot)
		{
			int i = PhantomPoolPolicy.Index(slot);
			return i >= 0 && _made[i];
		}

		/// <summary>The phantoms made this session (bit i = handle 64 + i).</summary>
		public static int Mask
		{
			get
			{
				int m = 0;
				for (int i = 0; i < _made.Length; i++) if (_made[i]) m |= 1 << i;
				return m;
			}
		}

		/// <summary>A new world, a mode change, a reload (HitBridge.Reset): nothing is owned, nothing exists, nothing is hidden.</summary>
		public static void Reset()
		{
			Array.Clear(_owner);
			Array.Clear(_made);
			_session = null;
			_spawns = -1;
			_toldFull = _toldOne = false;
			MeleeCore.HiddenMask = 0;
		}

		/// <summary>A new creation of the fighters forgets every phantom (they went with the old fighters: mtb_create_fighters).</summary>
		public static void Sync(EngineSession s)
		{
			if (ReferenceEquals(_session, s) && _spawns == s.Spawns)
				return;
			Array.Clear(_owner);
			Array.Clear(_made);
			_session = s;
			_spawns = s.Spawns;
			_toldFull = _toldOne = false;
			MeleeCore.HiddenMask = 0;
		}

		/// <summary>
		/// A phantom for <paramref name="owner"/> (a lease's id, never 0): an idle parked one, or a new one of the pool. Its handle, or -1
		/// when none is free (logged once per creation); the caller then behaves as without a phantom.
		/// </summary>
		public static int Acquire(EngineSession s, int owner, Action<string> log)
		{
			if (s == null || owner == 0 || !GrabSeamNative.Available)
				return -1;
			if (global::MeleeTerraria.Common.Camera.MeleeCameraSystem.PhantomWouldMoveCamera)
			{
				string dll = MeleeCore.LoadedPath ?? "";
				if (_oldEngineSaid != dll)
				{
					_oldEngineSaid = dll;
					log?.Invoke("[phantom] no phantom victim: this engine cannot keep phantoms out of every camera path (requires MTB v2.48 or later)");
				}
				return -1;
			}
			Sync(s);
			if (!GrabSeamNative.UnlimitedAvailable)
			{
				Refused++;
				if (!_toldOne)
				{
					_toldOne = true;
					log?.Invoke("[phantom] this melee_core.dll keeps its phantoms in engine slots (MTB before v2.50): no phantom is made; enemy grabs and swallows need MTB v2.50");
				}
				return -1;
			}
			int[] order = PhantomPoolPolicy.CandidateSlots(true);
			// an idle phantom of the session that the engine has parked
			foreach (int h in order)
			{
				int i = PhantomPoolPolicy.Index(h);
				if (_made[i] && _owner[i] == 0 && GrabSeamNative.ReadGrab(h, out MtbGrabState g) == 0 && g.Exists != 0 && g.Parked != 0)
				{
					_owner[i] = owner;
					return h;
				}
			}
			string why = null;
			foreach (int h in order)
			{
				int i = PhantomPoolPolicy.Index(h);
				if (_made[i])
					continue;
				int rc = GrabSeamNative.PhantomCreate(h);
				if (rc == 0)
				{
					_made[i] = true;
					_owner[i] = owner;
					Made++;
					log?.Invoke($"[phantom] phantom victim (Sandbag) {PhantomPoolPolicy.Count(Mask)} created: pool handle {h}, outside every player slot, parked");
					return h;
				}
				why = $"handle {h}: {GrabSeamNative.Describe(rc)}";
				break;   // the engine refused a new one (its camera budget): no later handle would do better
			}
			Refused++;
			if (!_toldFull)
			{
				_toldFull = true;
				log?.Invoke($"[phantom] no phantom victim free ({PhantomPoolPolicy.Count(Mask)} made, all busy{(why != null ? "; " + why : "")}): " +
				            "this enemy is not grabbed / swallowed (the move acts as without it) until a phantom is free again");
			}
			return -1;
		}

		/// <summary>The lease <paramref name="owner"/> lets its phantom go (the phantom stays made, idle, for the next lease).</summary>
		public static void Release(int slot, int owner)
		{
			int i = PhantomPoolPolicy.Index(slot);
			if (i >= 0 && _owner[i] == owner)
				_owner[i] = 0;
		}

		/// <summary>Parks one phantom (force: its holder lets go first). Nothing for a handle that names no phantom.</summary>
		public static void Park(int slot, bool force)
		{
			if (!IsPhantom(slot) || !GrabSeamNative.Available)
				return;
			int rc = GrabSeamNative.PhantomPark(slot, force);
			if (rc == GrabSeamNative.E_GRAB_BUSY && !force)
				GrabSeamNative.PhantomPark(slot, true);
		}

		/// <summary>Review ALTA 2 of d2b, for every phantom: one that is awake and owned by no lease is parked (force).</summary>
		public static void Watchdog(HitBridgeConfig cfg, Action<string> log)
		{
			if (!GrabSeamNative.Available)
				return;
			for (int i = 0; i < _made.Length; i++)
			{
				int h = GrabSeamNative.HandleBase + i;
				if (!_made[i] || GrabSeamNative.ReadGrab(h, out MtbGrabState ph) != 0 || ph.Exists == 0)
					continue;
				if (!NpcGrabPolicy.ShouldPark(true, ph.Parked != 0, _owner[i] != 0))
					continue;
				int rc = GrabSeamNative.PhantomPark(h, true);
				Watchdogs++;
				if (cfg.LogHits || rc != 0)
					log?.Invoke($"[phantom] watchdog: the phantom of handle {h} (action {ph.MotionId}, held {ph.Held}) was awake with no lease: parked ({(rc == 0 ? "ok" : GrabSeamNative.Describe(rc))}); {Watchdogs} so far");
			}
		}

		/// <summary>The bridge lost the player: every awake phantom is parked.</summary>
		public static void ParkAll()
		{
			if (!GrabSeamNative.Available)
				return;
			for (int i = 0; i < _made.Length; i++)
			{
				int h = GrabSeamNative.HandleBase + i;
				if (_made[i] && GrabSeamNative.ReadGrab(h, out MtbGrabState ph) == 0 && ph.Exists != 0 && ph.Parked == 0)
					GrabSeamNative.PhantomPark(h, true);
			}
		}

		public static string StatsLine() => $"phantoms {PhantomPoolPolicy.Count(Mask)} (pool mask 0x{Mask:X}, handles from {GrabSeamNative.HandleBase}), made {Made}, refused {Refused}, watchdog {Watchdogs}";
	}
}
