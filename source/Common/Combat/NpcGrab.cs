// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// R16 (grabs, pummels, escapes and throws on Terraria enemies) and R28 (the body block), task d2b-grabs, on the MTB v2.44 seam
	/// (Native.GrabSeam.cs; docs/D2_CONTACT_SEAM_DESIGN.md sections 5-6 and 9).
	///
	/// The grab. A human fighter's catch capsule (HbCatch, read by the hit bridge after every step) that meets an eligible enemy
	/// (<see cref="NpcGrabPolicy"/>: D04 size, never a boss / miniboss / boss part / segment / worm) is reported to the engine with
	/// mtb_grab_phantom: inside its next step the engine hands the grabber its parked phantom victim (a Sandbag fighter it creates
	/// in a free slot the first time an eligible enemy is actually in a catch capsule), woken where the enemy stands, and Melee's own
	/// grab chain runs unchanged: CatchPull, CatchWait, CatchAttack (pummel), the four throws, the escape timer (D06: the phantom's
	/// pad is neutral, it never mashes). This class holds the InteractionLease of the enemy meanwhile (<see cref="NpcGrabLease"/>:
	/// AI off, frozen, standing on the phantom), mirrors what the engine did to the phantom onto the enemy after every step (its
	/// percent delta becomes damage through the hit bridge's normalization, with the hit's element; its launch becomes NpcMeleeLaunch
	/// with the throw's own ThrowData, or, for a throw that shoots at its victim, the phantom's own flight until the shots are over:
	/// row 62), and parks the phantom again when the engine let it go. Row 61: a standard grab asks for the phantom at 0 % (Melee's
	/// escape timer at 0 %, about 75 frames). Every release path ends in exactly
	/// one <see cref="EndLease"/>; a watchdog parks a phantom that is awake and belongs to no lease.
	///
	/// The phantom is an engine fighter the host never planned: MeleeCore.HiddenMask hides it from every read of a slot (the HUD,
	/// the match life, the results, the camera, the tags, the lock-on...); only this class reads it, through GrabSeamNative.
	///
	/// R29: only human slots grab or push (the callers gate the slot; the engine refuses other slots too).
	/// native-v249 (MTB v2.49): row 63, every lease takes its own phantom from <see cref="PhantomPool"/> (the engine-only slots 4..5
	/// only): two enemies can be held at once, also with four players; with no phantom free a grab whiffs
	/// (logged once). Row 91, Nana's catch capsule (HbSub) opens her own lease (slot, sub 1) with her own phantom, so Nana holds the
	/// enemy she touched and pummels / throws it as her partner logic does (Popo's lease is unchanged). Before v2.49 no phantom
	/// is acquired, so player slots remain available.
	///
	/// The body block. Each step the enemies standing on the ground of a grounded human fighter are sent as bodies
	/// (mtb_set_bodies); the engine pushes the fighter the way Melee pushes two fighters apart (ftCommon_8007DD7C, x450 per
	/// frame per overlapping body) and reports the nudge per body, which this class applies to the enemy the opposite way.
	/// </summary>
	public static class NpcGrab
	{
		private const float Px = MeleeUnits.ToPixels;

		private sealed class Lease
		{
			public int Slot, Sub, Owner;   // native-v249: the grabber (slot, sub 1 = Nana) and the lease's id in the pool
			public int Phantom = -1;       // native-v249 (row 63): this lease's phantom slot (PhantomPool), -1 none
			public NpcGrabPolicy.Phase Phase;
			public int Npc = -1, Key;
			public uint Serial, Frame;
			public float Percent;
			public int Direction;
			public string Name;
			public int Pummels;
			/// <summary>Row 62: the throw whose shots the enemy waits for on the flying phantom (-1 = none), their item kind, the start.</summary>
			public int FollowMotion = -1, FollowShot = -1;
			public uint FollowStart;
			/// <summary>kirby-stuck: what this lease's last park came to (PhantomPool.Park no longer drops its answer).</summary>
			public PhantomLinkPolicy.ParkOutcome LastPark = PhantomLinkPolicy.ParkOutcome.NotAPhantom;
			public int LastParkCode;
		}

		/// <summary>
		/// kirby-stuck: the last lease that ended, with the identity it had (read BEFORE the lease was cleared: the old log line named the lease
		/// after clearing it and always printed "#-1"), the reason and what the park answered. The [stuck] dump (EngineDriver.Stuck.cs) prints it.
		/// </summary>
		public readonly struct ReleaseRecord
		{
			public readonly uint Tick;
			public readonly int Slot, Sub, Npc, Phantom, ParkCode;
			public readonly uint Serial;
			public readonly string Name, Why;
			public readonly PhantomLinkPolicy.ParkOutcome Park;

			public ReleaseRecord(uint tick, int slot, int sub, string name, int npc, uint serial, int phantom, string why, PhantomLinkPolicy.ParkOutcome park, int parkCode)
			{
				Tick = tick; Slot = slot; Sub = sub; Name = name; Npc = npc; Serial = serial; Phantom = phantom; Why = why; Park = park; ParkCode = parkCode;
			}

			public bool Valid => Why != null;
			public override string ToString()
				=> !Valid ? "none yet" : $"{PhantomLinkPolicy.ReleaseLine(Slot, Sub, Name, Npc, Serial, Why, Park, ParkCode, null)}";
		}

		/// <summary>The last lease that ended in this session (<see cref="ReleaseRecord.Valid"/> false before the first).</summary>
		public static ReleaseRecord LastRelease { get; private set; }

		/// <summary>Releases that went wrong (the engine refused to park the phantom) and all releases, for the log line.</summary>
		public static int Releases, DirtyReleases;

		private static Action<string> _log;   // the bridge's logger, kept for the releases that happen from places without one

		static NpcGrab()
		{
			PhantomPool.UseClock(() => Main.GameUpdateCount);
		}

		// native-v249 (row 91): one lease per (slot, sub): index slot * 2 + sub, sub 1 = Nana
		private static readonly Lease[] _leases = MakeLeases();
		private static Lease[] MakeLeases()
		{
			var a = new Lease[MeleeCore.MaxSlots * 2];
			for (int i = 0; i < a.Length; i++) a[i] = new Lease { Slot = i >> 1, Sub = i & 1, Owner = 1 + i };
			return a;
		}
		private static Lease LeaseOf(int slot, int sub) => _leases[slot * 2 + sub];
		private static readonly HashSet<(int Slot, uint Group, uint Activation)> _asked = new();
		private static readonly bool[] _engineGrabbing = new bool[MeleeCore.MaxSlots];
		private static readonly bool[] _engineGrabbingSub = new bool[MeleeCore.MaxSlots];   // native-v249 (row 91): Nana holds someone
		private static readonly MtbBody[] _bodies = new MtbBody[GrabSeamNative.MaxBodies];
		private static readonly MtbBody[] _pushed = new MtbBody[GrabSeamNative.MaxBodies];
		private static readonly MtbHitbox[] _capsules = new MtbHitbox[16];
		private static int _sentBodies;
		private static bool _bodiesClear = true;
		private static EngineSession _session;
		private static int _spawns = -1;
		private static bool _warned;
		private static uint _seq;

		/// <summary>Counters for the log line.</summary>
		public static int Catches, Holds, Pummels, Throws, Escapes, Pushes, Watchdogs;

		// ---------------------------------------------------------------- binding

		/// <summary>True when the DLL has the seam and the option is on (binds once; one log line when the DLL lacks it).</summary>
		public static bool Active(bool optionEnabled, Action<string> log)
		{
			if (!optionEnabled)
				return false;
			if (GrabSeamNative.Available)
				return true;
			if (!MeleeCore.IsLoaded)
				return false;
			if (GrabSeamNative.TryBind())
			{
				log?.Invoke($"[npc grab] on: {MeleeCore.LoadedPath} has the MTB v2.44 grab exports");
				return true;
			}
			if (!_warned)
			{
				_warned = true;
				log?.Invoke($"[npc grab] off: {GrabSeamNative.Why}. Grabs on Terraria enemies and the body block stay off until a v2.44 melee_core.dll is installed.");
			}
			return false;
		}

		/// <summary>
		/// A new world, a mode change, a select screen, the engine giving up or a mod reload (HitBridge.Reset): every held enemy is
		/// let go (its lease released, so it moves again at once), every table forgotten. No native call: the DLL or the fighters may be
		/// gone; a phantom left awake is parked by the watchdog on the next owned step, or vanishes with the next creation.
		/// </summary>
		public static void Reset()
		{
			foreach (Lease l in _leases) EndLease(l, "reset");
			_asked.Clear();
			Array.Clear(_engineGrabbing);
			Array.Clear(_engineGrabbingSub);
			_session = null;
			_spawns = -1;
			PhantomPool.Reset();   // native-v249: no phantom, nothing hidden
			_sentBodies = 0;
			_bodiesClear = true;
			Catches = Holds = Pummels = Throws = Escapes = Pushes = Watchdogs = 0;
		}

		private static void Clear(Lease l)
		{
			l.Phase = NpcGrabPolicy.Phase.Free;
			l.Npc = -1; l.Key = 0; l.Serial = 0; l.Frame = 0; l.Percent = 0f; l.Direction = 0; l.Name = null; l.Pummels = 0;
			l.FollowMotion = l.FollowShot = -1; l.FollowStart = 0;
		}

		// ---------------------------------------------------------------- queries for the bridge

		/// <summary>True while a lease holds this enemy (requested or held): not hittable, cannot hurt the fighter, not a body.</summary>
		public static bool IsHeld(int whoAmI)
		{
			foreach (Lease l in _leases)
				if (l.Phase != NpcGrabPolicy.Phase.Free && l.Npc == whoAmI)
					return true;
			return NpcSwallow.IsHeld(whoAmI);   // d2c-swallow: inside Kirby / Yoshi, in the egg, or spat as a star
		}

		/// <summary>d2c-swallow: a grab lease has a phantom (requested or held).</summary>
		internal static bool OwnsPhantom => AnyLease();

		private static bool AnyLease()
		{
			foreach (Lease l in _leases)
				if (l.Phase != NpcGrabPolicy.Phase.Free)
					return true;
			return false;
		}

		/// <summary>
		/// True while slot's fighter holds someone: an enemy through a lease, or a Melee fighter (the engine's x221B_b5 through the
		/// seam, or the grabber's own hold motions when the DLL has no seam: computed every step whatever the options, so the
		/// grab-only rule below is the same with grabs off). Then its hit_grabbed_victim_only capsules (pummels, command-grab hits)
		/// are for the held victim only (ftcoll.c:1473); otherwise they hit anyone, so the bridge must not skip them (bench finding
		/// BRIDGE_MISS 1: Luigi's side-B, Kirby's dash attack and nair...). A lease that only waits for a throw's shots (row 62) holds
		/// nobody: the throw has released the phantom.
		/// </summary>
		public static bool HoldsVictim(int slot) => HoldsVictimSub(slot, 0);

		/// <summary>native-v249 (row 91): the same for the slot's Nana (sub 1): her grab-only capsules are hers to narrow (Melee reads the
		/// attacker's OWN victim_gobj).</summary>
		public static bool HoldsVictimSub(int slot, int sub)
			=> (uint)slot < (uint)MeleeCore.MaxSlots && (uint)sub < 2u
			   && ((LeaseOf(slot, sub).Phase != NpcGrabPolicy.Phase.Free && LeaseOf(slot, sub).FollowMotion < 0) || (sub == 0 ? _engineGrabbing[slot] : _engineGrabbingSub[slot]));

		// ---------------------------------------------------------------- the catch

		/// <summary>
		/// A human fighter's catch capsule of this step (direction A of the bridge). Sweeps it against the eligible enemies like a
		/// strike and asks the engine to catch the nearest one in x (Melee's own choice, updateFighterGrabTarget). One request per
		/// activation of the capsule's group. Only the grab kinds the seam serves (the standard grab and the command grabs) open a
		/// lease: Kirby's inhale and Yoshi's egg never freeze an enemy. The phantom is created the first time an eligible enemy is
		/// really in a catch capsule, never on a whiffed grab.
		/// </summary>
		public static void TryCatch(Player p, EngineSession s, in MtbHitbox h, HitBridgeConfig cfg, Func<Player, NPC, bool> hittable, Action<string> log)
		{
			if (s?.Mesh == null)
				return;
			NoteBridge(cfg, log);
			// d2c-swallow: Kirby's inhale (16) and Yoshi's egg lay (4) are NpcSwallow's; they never open a grab lease here
			if (NpcSwallow.TryCatch(p, s, in h, cfg, hittable, log))
				return;
			if (!Active(cfg.EnableNpcGrabs, log))
				return;
			int slot = h.OwnerSlot;
			// native-v249 (row 91): Nana's catch capsule (HbSub) is her own grab (v2.49 only: before it the seam served Popo alone)
			int sub = (h.Flags & HitBridgeNative.HbSub) != 0 ? 1 : 0;
			if (sub == 1 && !GrabSeamNative.PoolAvailable)
				return;
			if ((uint)slot >= (uint)MeleeCore.MaxSlots || LeaseOf(slot, sub).Phase != NpcGrabPolicy.Phase.Free || (sub == 0 ? _engineGrabbing[slot] : _engineGrabbingSub[slot]))
				return;
			if (!GrabSeamNative.PoolAvailable && (NpcSwallow.OwnsPhantom || NpcBury.OwnsPhantom))
				return;   // before v2.49 one phantom: a swallow or a bury has it now
			var key = (slot | (sub << 4), h.Group, h.Activation);
			if (_asked.Contains(key))
				return;
			Sync(s);
			if (!TryFighter(s, slot, out MtbFighterState owner))
				return;
			// the grab kind the action armed (x1A68): only the kinds the seam serves get a lease (review B5); Nana's own state for hers
			if (GrabSeamNative.ReadGrabSub(slot, sub, out MtbGrabState gs) != 0 || gs.Exists == 0 || gs.CatchArmed == 0 || (gs.CatchKind & NpcGrabPolicy.CatchKindsServed) == 0)
				return;
			if (sub == 1)
			{
				owner.ActionState = gs.MotionId;   // her action and her place (the drain runs in her own procGrabColl)
				owner.PosX = gs.PosX;
				owner.PosY = gs.PosY;
				owner.Facing = gs.Facing;
			}
			Vector2 a = EngineDriver.UnitsToWorld(h.PrevX, h.PrevY);
			Vector2 b = EngineDriver.UnitsToWorld(h.PosX, h.PosY);
			float r = h.Radius * Px;
			float minX = Math.Min(a.X, b.X) - r, maxX = Math.Max(a.X, b.X) + r;
			float minY = Math.Min(a.Y, b.Y) - r, maxY = Math.Max(a.Y, b.Y) + r;
			float fighterX = EngineDriver.UnitsToWorld(owner.PosX, owner.PosY).X;
			NPC best = null;
			float bestDist = float.MaxValue;
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (!npc.active || npc.life <= 0 || !Eligible(npc) || !hittable(p, npc) || IsHeld(npc.whoAmI) || NpcBury.IsBuried(npc.whoAmI))
					continue;
				Rectangle rect = npc.getRect();
				if (rect.Right < minX || rect.Left > maxX || rect.Bottom < minY || rect.Top > maxY)
					continue;
				bool grounded = npc.velocity.Y == 0f;
				if ((h.Flags & (grounded ? HitBridgeNative.HbGrounded : HitBridgeNative.HbAerial)) == 0)
					continue;
				if (HitBridge.SegRectDist2(a, b, rect) > r * r)
					continue;
				float d = Math.Abs(npc.Center.X - fighterX);
				if (d < bestDist) { bestDist = d; best = npc; }
			}
			if (best == null)
				return;
			_asked.Add(key);
			Lease l = LeaseOf(slot, sub);
			int phantom = PhantomPool.Acquire(s, l.Owner, log);   // lazily: only now that an enemy is really caught (review ALTA 1); row 63: its own
			if (phantom < 0)
				return;
			var g = new MtbGrab
			{
				ApplyFrame = s.State.Frame,
				GrabberSlot = slot,
				PhantomSlot = phantom,
				ActionState = owner.ActionState,
				Group = h.Group,
				Activation = h.Activation,
				X = TileCollision.PxToUnitsX(best.Bottom.X, s.Mesh.OriginPxX),
				Y = TileCollision.PxToUnitsY(best.Bottom.Y, s.Mesh.OriginPxY),
				Percent = NpcGrabPolicy.GrabPercent(gs.CatchKind, cfg.NpcReferencePercent),   // row 61: the standard grab at 0 % (Melee's timer)
				VictimKind = GrabSeamNative.VictimNpc,
				VictimIndex = best.whoAmI,
				VictimGen = ElementalNpcIdentity.GetSerial(best),
				Seq = ++_seq,
			};
			int rc = GrabSeamNative.GrabPhantom(ref g, sub == 1 ? GrabSeamNative.FlagSub : 0u);
			if (rc != 0)
			{
				PhantomPool.Release(phantom, l.Owner);
				if (cfg.LogHits)
					log?.Invoke($"[npc grab] slot {slot}{(sub == 1 ? " (Nana)" : "")} capsule {h.Index} on {best.TypeName} #{best.whoAmI}: not queued, {GrabSeamNative.Describe(rc)}");
				return;
			}
			l.Phantom = phantom;
			l.Phase = NpcGrabPolicy.Phase.Requested;
			l.Npc = best.whoAmI; l.Serial = g.VictimGen; l.Key = NpcDamageProfile.VictimKey(best); l.Frame = s.State.Frame;
			l.Percent = g.Percent; l.Direction = owner.Facing < 0f ? 1 : -1; l.Name = best.TypeName; l.Pummels = 0;
			best.GetGlobalNPC<NpcGrabLease>().Hold(best, best.Bottom, l.Direction);
			Catches++;
			if (cfg.LogHits)
				log?.Invoke($"[npc grab] slot {slot}{(sub == 1 ? " (Nana)" : "")} capsule {h.Index} (group {h.Group}, activation {h.Activation}, action {owner.ActionState}, grab kind {gs.CatchKind}) caught {best.TypeName} #{best.whoAmI}: queued for step {g.ApplyFrame}, phantom slot {phantom}");
		}

		/// <summary>D04 and the kinds (NpcGrabPolicy) with Terraria's facts: never a boss, a miniboss, a boss part, a segment or a worm.</summary>
		public static bool Eligible(NPC npc)
			=> npc != null && npc.active
			   && NpcGrabPolicy.KindEligible(NpcDamageProfile.IsBossOrMiniboss(npc) || npc.boss, NpcDamageProfile.BossPart(npc.type), npc.realLife >= 0,
				   npc.aiStyle == NPCAIStyleID.Worm, npc.immortal, npc.dontTakeDamage, npc.friendly, npc.townNPC)
			   && NpcGrabPolicy.SizeEligible(npc.width, npc.height);

		// ---------------------------------------------------------------- after every engine step

		/// <summary>
		/// From HitBridge.AfterEngineStep, after the step: who holds a fighter (for the bridge's grab-only rule, always), the leases
		/// follow the engine (caught, held, pummelled, thrown, let go), the watchdog parks a stray phantom, the bodies pushed in this
		/// step move the enemies, and the bodies of the next step are sent.
		/// </summary>
		public static void AfterEngineStep(Player p, EngineSession s, HitBridgeConfig cfg, Action<string> log)
		{
			if (s?.Mesh == null)
				return;
			NoteBridge(cfg, log);
			Sync(s);
			bool seam = GrabSeamNative.Available || (MeleeCore.IsLoaded && GrabSeamNative.TryBind());
			// the engine's own view of who holds a fighter (review B4: whatever the options; without the seam, the grabber's motions)
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				// Grab stays on the human rule. The contact mask may also list an authorized CPU; that does not make this slot grab.
				bool human = slot == 0 ? s.HasFighter && !s.LocalDetached : s.IsHuman(slot);
				if (!human)
					_engineGrabbing[slot] = false;
				else if (seam)
					_engineGrabbing[slot] = GrabSeamNative.ReadGrab(slot, out MtbGrabState gs) == 0 && gs.Exists != 0 && gs.Grabbing != 0;
				else
					_engineGrabbing[slot] = TryFighter(s, slot, out MtbFighterState st) && NpcGrabPolicy.HoldsByMotion(st.ActionState);
				// native-v249 (row 91): Nana's own hold (v2.49's mtb_read_grab_sub; before it nobody reads her)
				_engineGrabbingSub[slot] = human && seam && GrabSeamNative.PoolAvailable
				                           && GrabSeamNative.ReadGrabSub(slot, 1, out MtbGrabState ns) == 0 && ns.Exists != 0 && ns.Grabbing != 0;
			}
			bool grabs = Active(cfg.EnableNpcGrabs, log);
			bool bodies = Active(cfg.EnableNpcBodyBlock, log);
			if (!seam)
			{
				foreach (Lease l in _leases) EndLease(l, "the seam went away");
				return;
			}
			// the human slots the engine lets grab (the contact seam's mask; review B8: not only when Contact Feedback is on)
			if (ContactSeamNative.Available || ContactSeamNative.TryBind())
				ContactFeedback.SyncSlots(s, log);
			foreach (Lease l in _leases)
			{
				if (l.Phase == NpcGrabPolicy.Phase.Free)
					continue;
				if (!grabs) { Park(l, true); EndLease(l, "grabs switched off"); continue; }
				Follow(l, l.Slot, s, cfg, log);
			}
			PhantomPool.Watchdog(cfg, log);   // review ALTA 2, for every phantom of the pool (native-v249)
			// the bodies: what this step pushed, then the next step's list
			if (_sentBodies > 0)
			{
				int n = GrabSeamNative.ReadBodies(_pushed);
				for (int i = 0; i < n && i < _pushed.Length; i++)
					ApplyPush(in _pushed[i], cfg, log);
				_sentBodies = 0;
			}
			if (bodies)
				SendBodies(p, s, cfg, log);
			else if (!_bodiesClear)
			{
				GrabSeamNative.SetBodies(_bodies, 0, 0);
				_bodiesClear = true;
			}
		}

		/// <summary>The bridge lost the player (mode end, death, detached): every held enemy is let go, the phantom parked, no bodies.</summary>
		public static void Disown()
		{
			foreach (Lease l in _leases)
				if (l.Phase != NpcGrabPolicy.Phase.Free)
				{
					Park(l, true);
					EndLease(l, "the bridge no longer owns the player");
				}
			PhantomPool.ParkAll();   // native-v249: every awake phantom of the pool
			if (!_bodiesClear && GrabSeamNative.Available)
			{
				GrabSeamNative.SetBodies(_bodies, 0, 0);
				_bodiesClear = true;
			}
		}

		/// <summary>d2c-swallow: NpcSwallow and NpcBury share this class's phantom; they sync the session first.</summary>
		internal static void SyncSession(EngineSession s) => Sync(s);

		private static void Sync(EngineSession s)
		{
			if (ReferenceEquals(_session, s) && _spawns == s.Spawns)
				return;
			// new fighters: the engine made new slots, the phantom (if any) went with the old ones, every lease is void
			foreach (Lease l in _leases) EndLease(l, "a new creation of the fighters");
			_asked.Clear();
			_session = s;
			_spawns = s.Spawns;
			PhantomPool.Sync(s);   // native-v249: the pool went with the old fighters; nothing hidden
			_sentBodies = 0;
			_bodiesClear = true;
		}

		internal static bool TryFighter(EngineSession s, int slot, out MtbFighterState st)
		{
			st = default;
			if (slot == 0)
			{
				if (!s.HasFighter || s.LocalDetached) return false;
				st = s.State;
				return true;
			}
			if (!s.HasOther(slot)) return false;
			st = s.OtherStates[slot];
			return true;
		}

		private static bool TryNpc(Lease l, out NPC npc)
		{
			npc = null;
			if ((uint)l.Npc >= (uint)Main.maxNPCs) return false;
			NPC n = Main.npc[l.Npc];
			if (!n.active || n.life <= 0 || ElementalNpcIdentity.GetSerial(n) != l.Serial) return false;
			npc = n;
			return true;
		}

		private static void Follow(Lease l, int slot, EngineSession s, HitBridgeConfig cfg, Action<string> log)
		{
			if (!TryNpc(l, out NPC npc))
			{
				// the enemy died, despawned or was recycled under the hold: the grabber lets go (CatchCut) and the phantom is parked.
				// EndLease reads the identity before it clears it and tells the release (kirby-stuck: this line used to read it afterwards).
				Park(l, true);
				EndLease(l, "the enemy is gone");
				return;
			}
			// native-v249: the lease's own grabber (Popo, or Nana: sub 1) and its own phantom of the pool
			if (l.Phantom < 0 || GrabSeamNative.ReadGrabSub(slot, l.Sub, out MtbGrabState g) != 0 || g.Exists == 0 || GrabSeamNative.ReadGrab(l.Phantom, out MtbGrabState ph) != 0 || ph.Exists == 0)
			{
				Park(l, true);
				EndLease(l, "the grabber or the phantom is gone");
				return;
			}
			var lease = npc.GetGlobalNPC<NpcGrabLease>();
			if (l.Phase == NpcGrabPolicy.Phase.Requested)
			{
				switch (NpcGrabPolicy.RequestedOutcome(ph.Held != 0, ph.PartnerSlot == slot, g.Grabbing != 0, g.PartnerSlot == l.Phantom, ph.Parked != 0,
					        unchecked(s.State.Frame - l.Frame)))
				{
					case NpcGrabPolicy.Requested.Held:
						l.Phase = NpcGrabPolicy.Phase.Held;
						l.Percent = ph.Percent;
						Holds++;
						if (cfg.LogHits) log?.Invoke($"[npc grab] slot {slot} holds {npc.TypeName} #{npc.whoAmI} (grabber action {g.MotionId}, phantom action {ph.MotionId}, timer {ph.GrabTimer:0.#})");
						break;
					case NpcGrabPolicy.Requested.DroppedSameStep:
					{
						// the engine caught the phantom but the hold ended in the same step (a hit on the grabber dropped it): the enemy
						// gets what the phantom got in that step (damage, and the launch when the engine launched it: review R2), then
						// the phantom is parked and the lease ends. The base is the percent the phantom WOKE with, not the one asked for:
						// under stamina rules the engine wakes it at 0 % (mtb_grab.c wake_at; review R3)
						float dropDelta = ph.Percent - NpcGrabPolicy.WakePercent(l.Percent, Modes.MeleeModes.AppliedRules == Modes.MatchRules.Stamina);
						int dropDamage = 0;
						if (dropDelta > 0.001f)
						{
							dropDamage = NpcDamageProfile.NormalizedDamage(npc, dropDelta, cfg, HumanBalance.Applies(s, slot));
							if (dropDamage >= 1)
								Strike(npc, dropDamage, g.Facing < 0f ? -1 : 1);
							uint dropElement = NpcGrabPolicy.ElementOf(true, NpcGrabPolicy.IsStandardThrow(g.MotionId), g.ThrowElement, CapsuleElement(slot, l.Sub));
							if (dropElement != 0)
								NpcHitEffects.Apply(npc, dropElement);
						}
						lease.Release(npc);
						bool launched = NpcGrabPolicy.IsThrown(ph.MotionId, ph.KbVelX, ph.KbVelY);
						if (launched)
						{
							NpcGrabPolicy.ThrowLaunch t = NpcGrabPolicy.LaunchOf(in g, in ph);
							if (t.FromThrowData)
								NpcMeleeLaunch.Apply(npc, t.Damage, t.Angle, t.BaseKb, t.KbGrowth, t.SetKb, t.Direction);
							else
								NpcMeleeLaunch.ApplyVelocity(npc, t.VelX, t.VelY);
							Throws++;
						}
						else
							Escapes++;
						Park(l, true);
						EndLease(l, "caught and dropped in the same step");
						if (cfg.LogHits) log?.Invoke($"[npc grab] slot {slot}: {npc.TypeName} #{npc.whoAmI} was caught and dropped in the same step (grabber action {g.MotionId}, phantom action {ph.MotionId}): {dropDelta:0.##} % = {dropDamage} damage, {(launched ? "launched as the engine launched the phantom" : "let go")}; phantom parked");
						break;
					}
					case NpcGrabPolicy.Requested.Whiff:
						EndLease(l, "not caught");
						if (cfg.LogHits) log?.Invoke($"[npc grab] slot {slot}: {npc.TypeName} #{npc.whoAmI} not caught by the engine (whiff); " + StatsLine());
						break;
					default:
						lease.Hold(npc, npc.Bottom, l.Direction);
						break;
				}
				return;
			}
			// held: the enemy follows the phantom, takes what the phantom took (with the hit's element: review B7)
			float delta = ph.Percent - l.Percent;
			if (delta > 0.001f)
			{
				l.Percent = ph.Percent;
				int damage = NpcDamageProfile.NormalizedDamage(npc, delta, cfg, HumanBalance.Applies(s, slot));
				uint element = NpcGrabPolicy.ElementOf(ph.Held == 0, NpcGrabPolicy.IsStandardThrow(g.MotionId), g.ThrowElement, CapsuleElement(slot, l.Sub));
				if (damage >= 1)
					Strike(npc, damage, g.Facing < 0f ? -1 : 1);
				if (element != 0)
					NpcHitEffects.Apply(npc, element);
				if (ph.Held != 0) { l.Pummels++; Pummels++; }
				if (cfg.LogHits)
					log?.Invoke($"[npc grab] slot {slot} -> {npc.TypeName} #{npc.whoAmI}: {delta:0.##} % on the phantom = {damage} damage, element {element} ({(ph.Held != 0 ? "held" : "thrown")}, grabber action {g.MotionId})");
			}
			// Row 62: a throw that fires shots at its victim AFTER the release (Mewtwo's ThrowF shadow balls; Fox's and Falco's ThrowB /
			// ThrowHi lasers: NpcGrabPolicy.ThrowShotKind). The phantom is not parked: it flies as Melee launched it and the enemy
			// stays on it until the throw is over and none of those shots is alive, so they hit it in the engine as in Melee (each hit
			// reaches the enemy once, as the percent delta above). Then the launch continues from the phantom's own knockback velocity
			// through NpcMeleeLaunch (the command grabs' path: the same scales, the hitstun, the flight of G15).
			if (l.FollowMotion < 0 && ph.Held == 0 && TryFighter(s, slot, out MtbFighterState thrower))
			{
				int shot = NpcGrabPolicy.ThrowShotKind(thrower.FighterKind, g.MotionId);
				if (shot >= 0)
				{
					l.FollowMotion = g.MotionId;
					l.FollowShot = shot;
					l.FollowStart = s.State.Frame;
					if (cfg.LogHits)
						log?.Invoke($"[npc grab] slot {slot} threw {npc.TypeName} #{npc.whoAmI} with a throw that shoots (grabber action {g.MotionId}, item kind {shot}): it stays on the flying phantom until the shots are over");
				}
			}
			if (l.FollowMotion >= 0)
			{
				bool shotAlive = false;
				for (int i = 0; i < s.ItemCount && !shotAlive; i++)
					shotAlive = s.Items[i].OwnerSlot == slot && s.Items[i].Kind == l.FollowShot;
				uint followed = unchecked(s.State.Frame - l.FollowStart);
				if (NpcGrabPolicy.KeepFollowingThrow(l.FollowMotion, g.MotionId, shotAlive, followed))
				{
					var (px, py) = NpcGrabPolicy.HeldFeet(TileCollision.UnitsToPxX(ph.PosX, s.Mesh.OriginPxX), TileCollision.UnitsToPxY(ph.PosY, s.Mesh.OriginPxY));
					lease.Hold(npc, new Vector2(px, py), l.Direction);
					return;
				}
				lease.Release(npc);
				NpcMeleeLaunch.ApplyVelocity(npc, ph.KbVelX, ph.KbVelY);
				Throws++;
				if (cfg.LogHits)
					log?.Invoke($"[npc grab] slot {slot}: the throw's shots are over after {followed} frames; {npc.TypeName} #{npc.whoAmI} goes on with the phantom's velocity ({ph.KbVelX:0.###}, {ph.KbVelY:0.###}) u/f");
				Park(l, true);
				EndLease(l, "the throw and its shots are over");
				return;
			}
			if (ph.Held != 0)
			{
				var (fx, fy) = NpcGrabPolicy.HeldFeet(TileCollision.UnitsToPxX(ph.PosX, s.Mesh.OriginPxX), TileCollision.UnitsToPxY(ph.PosY, s.Mesh.OriginPxY));
				l.Direction = g.Facing < 0f ? 1 : -1;
				lease.Hold(npc, new Vector2(fx, fy), l.Direction);
				return;
			}
			// let go this step: thrown (the engine launched the phantom) or cut (the timer, a hit on the grabber)
			lease.Release(npc);
			if (NpcGrabPolicy.IsThrown(ph.MotionId, ph.KbVelX, ph.KbVelY))
			{
				NpcGrabPolicy.ThrowLaunch t = NpcGrabPolicy.LaunchOf(in g, in ph);
				if (t.FromThrowData)
					NpcMeleeLaunch.Apply(npc, t.Damage, t.Angle, t.BaseKb, t.KbGrowth, t.SetKb, t.Direction);
				else
					NpcMeleeLaunch.ApplyVelocity(npc, t.VelX, t.VelY);
				Throws++;
				if (cfg.LogHits)
					log?.Invoke($"[npc grab] slot {slot} threw {npc.TypeName} #{npc.whoAmI}: " + (t.FromThrowData
						? $"ThrowData {t.Damage:0.##} %, angle {t.Angle}, bkb {t.BaseKb}, kbg {t.KbGrowth}, setkb {t.SetKb}, dir {t.Direction} (grabber action {g.MotionId})"
						: $"engine velocity ({t.VelX:0.###}, {t.VelY:0.###}) u/f (command grab, grabber action {g.MotionId}, phantom action {ph.MotionId})"));
			}
			else
			{
				Escapes++;
				if (cfg.LogHits)
					log?.Invoke($"[npc grab] slot {slot} let {npc.TypeName} #{npc.whoAmI} go (Melee's timer or a hit on the grabber; phantom action {ph.MotionId}, grabber action {g.MotionId}) after {l.Pummels} pummel(s)");
			}
			Park(l, false);
			EndLease(l, "released");
		}

		/// <summary>The element of the grabber's grab-only capsule that landed this step (the pummel, a command grab's hit), 0 when none.
		/// native-v249 (row 91): sub 1 reads Nana's capsules (HbSub) only, sub 0 Popo's only.</summary>
		private static uint CapsuleElement(int slot, int sub = 0)
		{
			int n = HitBridgeNative.ReadHitboxes(slot, _capsules);
			uint element = 0;
			float best = -1f;
			for (int i = 0; i < n && i < _capsules.Length; i++)
			{
				ref MtbHitbox h = ref _capsules[i];
				// v2.45 round 2 (review R1): the grabber's own capsules only; Nana's (HbSub) never land on the phantom Popo holds
				if ((h.Flags & HitBridgeNative.HbGrabOnly) == 0 || ((h.Flags & HitBridgeNative.HbSub) != 0) != (sub == 1) || h.Victims == 0 || h.Damage <= best)
					continue;
				best = h.Damage;
				element = h.Element;
			}
			return element;
		}

		/// <summary>The hit bridge's strike without the launch (NpcMeleeLaunch is the throw's) and without a floating number (U03).</summary>
		internal static void Strike(NPC npc, int damage, int dir)
		{
			NPC.HitModifiers mods = npc.GetIncomingStrikeModifiers(DamageClass.Default, dir);
			mods.DefenseEffectiveness *= 0f;
			NPC.HitInfo info = mods.ToHitInfo(damage, false, 0f, damageVariation: false);
			info.Damage = damage;
			info.HideCombatText = true;
			npc.StrikeNPC(info);
		}

		/// <summary>Parks this lease's phantom (force: the grabber lets go first). Nothing when it has none (native-v249: the pool's).</summary>
		private static void Park(Lease l, bool force)
		{
			l.LastPark = PhantomPool.Park(l.Phantom, force);
			l.LastParkCode = l.LastPark == PhantomLinkPolicy.ParkOutcome.Refused ? PhantomPool.LastParkCode : 0;
		}

		private static bool _logHits;

		private static void NoteBridge(HitBridgeConfig cfg, Action<string> log)
		{
			if (log != null)
				_log = log;
			_logHits = cfg != null && cfg.LogHits;
		}

		/// <summary>
		/// The one release of a lease: the enemy gets its AI and gravity back, the lease is free. Idempotent. kirby-stuck: the identity, the
		/// reason and the park's answer are kept (<see cref="LastRelease"/>) BEFORE the lease is cleared, and told: always when the engine
		/// refused the park or the grabber / phantom vanished under the hold, with LogHits otherwise.
		/// </summary>
		private static void EndLease(Lease l, string why)
		{
			if (l.Phase == NpcGrabPolicy.Phase.Free)
				return;
			var record = new ReleaseRecord(Main.GameUpdateCount, l.Slot, l.Sub, l.Name, l.Npc, l.Serial, l.Phantom, why, l.LastPark, l.LastParkCode);
			if ((uint)l.Npc < (uint)Main.maxNPCs)
				if (Main.npc[l.Npc].TryGetGlobalNPC<NpcGrabLease>(out var lease)) lease.Release(Main.npc[l.Npc]);
			PhantomPool.Release(l.Phantom, l.Owner);   // native-v249: the phantom stays made, idle, for the next lease
			l.Phantom = -1;
			Clear(l);
			l.LastPark = PhantomLinkPolicy.ParkOutcome.NotAPhantom;
			l.LastParkCode = 0;
			LastRelease = record;
			Releases++;
			bool dirty = record.Park == PhantomLinkPolicy.ParkOutcome.Refused;
			if (dirty)
				DirtyReleases++;
			if (_log != null && (dirty || _logHits || why == "the grabber or the phantom is gone"))
				_log(PhantomLinkPolicy.ReleaseLine(record.Slot, record.Sub, record.Name, record.Npc, record.Serial, why, record.Park, record.ParkCode,
					dirty ? GrabSeamNative.Describe(record.ParkCode) : null));
		}

		/// <summary>The lease of a grabber for the [stuck] dump: phase, enemy, phantom (read now, not cleared).</summary>
		public static string DescribeLease(int slot, int sub)
		{
			if ((uint)slot >= (uint)MeleeCore.MaxSlots || (uint)sub >= 2u)
				return "none";
			Lease l = LeaseOf(slot, sub);
			if (l.Phase == NpcGrabPolicy.Phase.Free)
				return "free";
			return $"{l.Phase} on {l.Name} #{l.Npc} (serial {l.Serial}), {l.Pummels} pummels, follow {l.FollowMotion}, phantom {PhantomPool.Describe(l.Phantom)}";
		}

		// ---------------------------------------------------------------- the body block

		private static void SendBodies(Player p, EngineSession s, HitBridgeConfig cfg, Action<string> log)
		{
			uint mask = 0;
			Span<(float X, float FeetY, bool Grounded)> fighters = stackalloc (float, float, bool)[MeleeCore.MaxSlots];
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				bool human = slot == 0 ? s.HasFighter && !s.LocalDetached : s.IsHuman(slot);
				fighters[slot] = (0f, 0f, false);
				if (!human || !TryFighter(s, slot, out MtbFighterState st))
					continue;
				Vector2 feet = EngineDriver.UnitsToWorld(st.PosX, st.PosY);
				fighters[slot] = (feet.X, feet.Y, st.Airborne == 0);
				mask |= 1u << slot;
			}
			int n = 0;
			for (int i = 0; i < Main.maxNPCs && n < _bodies.Length; i++)
			{
				NPC npc = Main.npc[i];
				if (!npc.active || npc.life <= 0 || !Eligible(npc) || IsHeld(npc.whoAmI) || NpcBury.IsBuried(npc.whoAmI))
					continue;
				bool near = false;
				for (int slot = 0; slot < MeleeCore.MaxSlots && !near; slot++)
					near = ((mask >> slot) & 1u) != 0 && NpcGrabPolicy.BodyEligible(npc.velocity.Y, npc.Bottom.Y, npc.Center.X, fighters[slot].FeetY, fighters[slot].X, fighters[slot].Grounded);
				if (!near)
					continue;
				_bodies[n++] = NpcGrabPolicy.Body(npc.whoAmI, ElementalNpcIdentity.GetSerial(npc),
					TileCollision.PxToUnitsX(npc.Center.X, s.Mesh.OriginPxX), TileCollision.PxToUnitsY(npc.Bottom.Y, s.Mesh.OriginPxY), npc.width, npc.height);
			}
			if (n == 0 && _bodiesClear)
				return;
			int rc = GrabSeamNative.SetBodies(_bodies, n, mask);
			if (rc != 0)
			{
				if (cfg.LogHits) log?.Invoke($"[npc grab] mtb_set_bodies({n}, mask {mask:X}): {GrabSeamNative.Describe(rc)}");
				_sentBodies = 0;
				return;
			}
			_sentBodies = n;
			_bodiesClear = n == 0;
		}

		private static void ApplyPush(in MtbBody b, HitBridgeConfig cfg, Action<string> log)
		{
			if (b.Push == 0f || (uint)b.Index >= (uint)Main.maxNPCs)
				return;
			NPC npc = Main.npc[b.Index];
			if (!npc.active || ElementalNpcIdentity.GetSerial(npc) != b.Gen || IsHeld(npc.whoAmI))
				return;
			float shift = NpcGrabPolicy.BodyShiftPx(b.Push);
			Vector2 moved = npc.position + new Vector2(shift, 0f);
			if (Collision.SolidCollision(moved, npc.width, npc.height))
				return;   // a wall at its back: the fighter still slid (Melee's push ignores walls too)
			npc.position = moved;
			Pushes++;
			if (cfg.LogHits && (Pushes & 63) == 1)
				log?.Invoke($"[npc grab] body block: {npc.TypeName} #{npc.whoAmI} pushed {shift:0.##} px (the fighter took {b.Push:0.###} u); {Pushes} pushes so far");
		}

		/// <summary>The seam's counters, for the log.</summary>
		public static string StatsLine()
		{
			if (GrabSeamNative.ReadStats(out MtbGrabStats st) != 0)
				return "stats unreadable";
			return $"engine: queued {st.Queued}, applied {st.Applied}, stale {st.Stale}, expired {st.Expired}, refused {st.Refused}/{st.RefusedSlot}, parks {st.Parks}, pushes {st.Pushes}, phantom slot {st.PhantomSlot} parked {st.PhantomParked}; " + PhantomPool.StatsLine();
		}
	}
}
