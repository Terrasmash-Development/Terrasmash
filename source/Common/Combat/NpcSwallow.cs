// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Audio;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// R15 (Kirby swallows enemies and heals), U05 (Yoshi swallows enemies and heals) and U08 (Kirby copies some enemies), task
	/// d2c-swallow, on the MTB v2.46 seam (Native.SwallowSeam.cs) over d2b's phantom victim (NpcGrab owns the phantom; this class
	/// borrows it, one interaction at a time).
	///
	/// The catch: a HUMAN fighter's catch capsule whose action armed Kirby's inhale (grab kind 16) or Yoshi's egg lay (4) meets
	/// eligible enemies (<see cref="SwallowPolicy"/>: R15, humanoid size or a demon, never a boss, a miniboss, a critter...). The
	/// nearest in x goes to the engine (mtb_grab_phantom with the swallow flag): Melee's own inhale or egg lay runs on the phantom.
	/// Kirby takes up to two more enemies of the same capsule himself (D05: three per inhale); they vanish into him at once.
	///
	/// Then this class follows the phantom after every step (<see cref="SwallowPolicy.Next"/>):
	///   Kirby inside (CaptureKirby / CaptureWaitKirby): the first enemy is pulled with the phantom, then hidden; the others hidden.
	///     Swallowed (Drink: ThrownCopyStar): every enemy disappears at Kirby's mouth without loot, coins or banner credit but with the
	///     event credit of a kill (row 128, <see cref="NpcEventCredit"/>: invasions, the Moons, the Old One's Army, the pillars); the engine's
	///     victim gives the copy the host set (U08, <see cref="SwallowTables"/>; the hats are preloaded after every creation), and
	///     all consumed enemies, including copies, heal Kirby 25 HP / -10 % each (D05, at most 3, the mode's cap) through mtb_queue_heal.
	///     Spat (ThrownKirbyStar): the enemies fly with the star; its damage capsule hits the other enemies (as Kirby's hit); they
	///     land where the star ends. Escaped (Melee's 250-frame timer, a hit on Kirby): they come out at the phantom.
	///   Yoshi inside (CaptureYoshi): the enemy is hidden and Yoshi the fighter heals once per enemy (U05: the hearts' 25 HP / -10 %).
	///     Kirby with Yoshi's hat uses this egg and does not heal (the enemy is not eaten). In the egg (YoshiEgg) it is drawn as an egg
	///     where the phantom's egg is; when the egg breaks it comes out.
	/// Whatever the engine does to the phantom's percent (the inhale's catch, the egg) becomes damage on the enemies, as in d2b.
	///
	/// R29: only human slots (the bridge's gate and the engine's human mask). Without a v2.46 DLL: off, one log line.
	/// native-v249 (row 63, MTB v2.49): each swallow takes its own phantom from <see cref="PhantomPool"/>, so a swallow, a grab and a
	/// bury of other enemies can run at the same time (before v2.49: one phantom, one interaction at a time).
	/// </summary>
	public static class NpcSwallow
	{
		private const int Max = SwallowPolicy.KirbyMaxPerInhale;

		private sealed class Lease
		{
			public int Owner, Phantom = -1;   // native-v249 (row 63): the lease's id in the pool and its own phantom slot
			public SwallowPolicy.Swallower Who;
			public NpcGrabPolicy.Phase Phase;
			public SwallowPolicy.Stage Stage;
			public readonly int[] Npc = { -1, -1, -1 };
			public readonly uint[] Serial = new uint[Max];
			public int Count;
			public uint Frame;
			public float Percent;
			public int CopyKind = SwallowTables.NoCopy;
			public uint CopyAppliedBefore;   // review R1: the engine's copy_applied when the copy was set
			public int Direction;
			public string Name;
			public int Type0;
			public int FighterKind;          // ft/forward.h: the egg's heal-on-catch is Yoshi (14), never Kirby with that hat
			public uint StarActivation;
		}

		private static readonly Lease[] _leases = { new() { Owner = 101 }, new() { Owner = 102 }, new() { Owner = 103 }, new() { Owner = 104 } };
		private static readonly HashSet<(int Slot, uint Group, uint Activation)> _asked = new();
		private static readonly HashSet<uint> _fed = new();          // U05: serials Yoshi the fighter already healed from
		private static readonly HashSet<uint> _kirbyFed = new();     // D05: serials Kirby already healed from (consumed only)
		private static readonly MtbHitbox[] _star = new MtbHitbox[16];
		private static EngineSession _session;
		private static int _spawns = -1, _preloadedKirbies = -1;
		private static bool _warned;
		private static uint _seq, _starSerial;

		/// <summary>Counters for the log.</summary>
		public static int Catches, Swallows, Copies, Heals, Spits, Escapes, Eggs;

		// ---------------------------------------------------------------- queries

		/// <summary>True while a swallow lease has the phantom (requested or held).</summary>
		public static bool OwnsPhantom
		{
			get
			{
				foreach (Lease l in _leases)
					if (l.Phase != NpcGrabPolicy.Phase.Free)
						return true;
				return false;
			}
		}

		/// <summary>True while this enemy is caught by a swallow (inside, in the egg, spat): not hittable, harmless, not a body.</summary>
		public static bool IsHeld(int whoAmI)
		{
			foreach (Lease l in _leases)
				if (l.Phase != NpcGrabPolicy.Phase.Free)
					for (int k = 0; k < l.Count; k++)
						if (l.Npc[k] == whoAmI)
							return true;
			return false;
		}

		/// <summary>R15 with Terraria's facts (SwallowPolicy for the rules).</summary>
		public static bool Eligible(NPC npc)
			=> npc != null && npc.active && npc.life > 0
			   && SwallowPolicy.KindEligible(NpcDamageProfile.IsBossOrMiniboss(npc) || npc.boss, NpcDamageProfile.BossPart(npc.type), npc.realLife >= 0,
				   npc.aiStyle == NPCAIStyleID.Worm, npc.immortal, npc.dontTakeDamage, npc.friendly, npc.townNPC,
				   NpcDamageProfile.TypeFlag(NPCID.Sets.CountsAsCritter, npc.type), NpcDamageProfile.TypeFlag(NPCID.Sets.ProjectileNPC, npc.type))
			   && SwallowPolicy.SizeEligible(npc.width, npc.height, SwallowTables.IsDemon(npc.type));

		/// <summary>Both seams bound (the grab seam's phantom and v2.46's flag, copy, heal); one log line when the DLL lacks them.</summary>
		private static bool Active(Action<string> log)
		{
			bool grab = GrabSeamNative.Available || (MeleeCore.IsLoaded && GrabSeamNative.TryBind());
			bool sw = SwallowSeamNative.Available || (MeleeCore.IsLoaded && SwallowSeamNative.TryBind());
			if (grab && sw)
				return true;
			if (!_warned && MeleeCore.IsLoaded)
			{
				_warned = true;
				log?.Invoke($"[swallow] off: {(grab ? SwallowSeamNative.Why : GrabSeamNative.Why)}. Kirby's and Yoshi's swallows, Kirby's copies from enemies and Donkey Kong's bury stay off until an MTB v2.46 melee_core.dll is installed.");
			}
			return false;
		}

		// ---------------------------------------------------------------- lifecycle

		public static void Reset()
		{
			foreach (Lease l in _leases) End(l, null, release: true);
			_asked.Clear();
			_fed.Clear();
			_kirbyFed.Clear();
			_session = null;
			_spawns = -1;
			_preloadedKirbies = -1;
			Catches = Swallows = Copies = Heals = Spits = Escapes = Eggs = 0;
		}

		/// <summary>The bridge lost the player: every caught enemy comes out where it is, the phantom is parked.</summary>
		public static void Disown()
		{
			foreach (Lease l in _leases)
				if (l.Phase != NpcGrabPolicy.Phase.Free) { PhantomPool.Park(l.Phantom, true); End(l, null, release: true); }
		}

		private static void Sync(EngineSession s)
		{
			if (ReferenceEquals(_session, s) && _spawns == s.Spawns)
				return;
			foreach (Lease l in _leases) End(l, null, release: true);
			_asked.Clear();
			_fed.Clear();
			_kirbyFed.Clear();
			_session = s;
			_spawns = s.Spawns;
			_preloadedKirbies = -1;
		}

		// ---------------------------------------------------------------- the catch

		/// <summary>
		/// From NpcGrab.TryCatch for a fighter's catch capsule: true when the action armed a swallow (Kirby's inhale, Yoshi's egg
		/// lay), whatever happened then (never a grab); false for a grab or a command grab (NpcGrab's).
		/// </summary>
		public static bool TryCatch(Player p, EngineSession s, in MtbHitbox h, HitBridgeConfig cfg, Func<Player, NPC, bool> hittable, Action<string> log)
		{
			if ((h.Flags & HitBridgeNative.HbSub) != 0)
				return false;   // native-v249: Nana's catch capsule is a grab (NpcGrab); she never swallows
			int slot = h.OwnerSlot;
			if ((uint)slot >= (uint)_leases.Length || !(GrabSeamNative.Available || (MeleeCore.IsLoaded && GrabSeamNative.TryBind())))
				return false;
			if (GrabSeamNative.ReadGrab(slot, out MtbGrabState gs) != 0 || gs.Exists == 0 || gs.CatchArmed == 0)
				return false;
			SwallowPolicy.Swallower? whoOrNull = SwallowPolicy.SwallowerOf(gs.CatchKind);
			if (whoOrNull is not SwallowPolicy.Swallower who)
				return false;
			bool on = who == SwallowPolicy.Swallower.Kirby ? cfg.EnableKirbySwallow : cfg.EnableYoshiSwallow;
			if (!on || !Active(log))
				return true;
			Sync(s);
			Lease l = _leases[slot];
			var key = (slot, h.Group, h.Activation);
			if (l.Phase != NpcGrabPolicy.Phase.Free || _asked.Contains(key))
				return true;
			if (!GrabSeamNative.PoolAvailable && (OwnsPhantom || NpcGrab.OwnsPhantom || NpcBury.OwnsPhantom))
				return true;   // before v2.49 one phantom (native-v249: the pool gives each swallow its own)
			if (!NpcGrab.TryFighter(s, slot, out MtbFighterState owner))
				return true;
			Vector2 a = EngineDriver.UnitsToWorld(h.PrevX, h.PrevY);
			Vector2 b = EngineDriver.UnitsToWorld(h.PosX, h.PosY);
			float r = h.Radius * MeleeUnits.ToPixels;
			float minX = Math.Min(a.X, b.X) - r, maxX = Math.Max(a.X, b.X) + r;
			float minY = Math.Min(a.Y, b.Y) - r, maxY = Math.Max(a.Y, b.Y) + r;
			float fighterX = EngineDriver.UnitsToWorld(owner.PosX, owner.PosY).X;
			Span<float> dist = stackalloc float[Main.maxNPCs];
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				dist[i] = -1f;
				NPC npc = Main.npc[i];
				if (!Eligible(npc) || !hittable(p, npc) || NpcGrab.IsHeld(npc.whoAmI) || NpcBury.IsBuried(npc.whoAmI))
					continue;
				Rectangle rect = npc.getRect();
				if (rect.Right < minX || rect.Left > maxX || rect.Bottom < minY || rect.Top > maxY)
					continue;
				bool grounded = npc.velocity.Y == 0f;
				if ((h.Flags & (grounded ? HitBridgeNative.HbGrounded : HitBridgeNative.HbAerial)) == 0)
					continue;
				if (HitBridge.SegRectDist2(a, b, rect) > r * r)
					continue;
				dist[i] = Math.Abs(npc.Center.X - fighterX);
			}
			Span<int> picked = stackalloc int[Max];
			int n = SwallowPolicy.PickNearest(dist, picked, SwallowPolicy.MaxPerSwallow(who));
			if (n == 0)
				return true;
			_asked.Add(key);
			NpcGrab.SyncSession(s);
			int phantom = PhantomPool.Acquire(s, l.Owner, log);
			if (phantom < 0)
				return true;
			NPC first = Main.npc[picked[0]];
			var g = new MtbGrab
			{
				ApplyFrame = s.State.Frame,
				GrabberSlot = slot,
				PhantomSlot = phantom,
				ActionState = owner.ActionState,
				Group = h.Group,
				Activation = h.Activation,
				X = TileCollision.PxToUnitsX(first.Bottom.X, s.Mesh.OriginPxX),
				Y = TileCollision.PxToUnitsY(first.Bottom.Y, s.Mesh.OriginPxY),
				Percent = Math.Clamp(cfg.NpcReferencePercent, 0f, 999f),
				VictimKind = GrabSeamNative.VictimNpc,
				VictimIndex = first.whoAmI,
				VictimGen = ElementalNpcIdentity.GetSerial(first),
				Seq = ++_seq,
			};
			int rc = GrabSeamNative.GrabPhantom(ref g, SwallowSeamNative.FlagSwallow);
			if (rc != 0)
			{
				PhantomPool.Release(phantom, l.Owner);
				if (cfg.LogHits) log?.Invoke($"[swallow] slot {slot} {who} on {first.TypeName} #{first.whoAmI}: not queued, {GrabSeamNative.Describe(rc)}");
				return true;
			}
			l.Phantom = phantom;
			int copy = SwallowTables.NoCopy;
			if (who == SwallowPolicy.Swallower.Kirby)
			{
				copy = cfg.EnableKirbyCopies ? SwallowTables.CopyOf(first.type) : SwallowTables.NoCopy;
				int crc = SwallowSeamNative.SetSwallowCopy(slot, copy);
				if (crc != 0) { if (cfg.LogHits) log?.Invoke($"[swallow] mtb_set_swallow_copy({slot}, {copy}): {SwallowSeamNative.Describe(crc)}"); copy = SwallowTables.NoCopy; }
			}
			l.Who = who;
			l.FighterKind = owner.FighterKind;
			l.Phase = NpcGrabPolicy.Phase.Requested;
			l.Stage = SwallowPolicy.Stage.Inside;
			l.Count = n;
			l.Frame = s.State.Frame;
			l.Percent = NpcGrabPolicy.WakePercent(g.Percent, Modes.MeleeModes.AppliedRules == Modes.MatchRules.Stamina);
			l.CopyKind = copy;
			l.CopyAppliedBefore = SwallowSeamNative.ReadStats(out MtbSwallowStats st0) == 0 ? st0.CopyApplied : 0u;
			l.Direction = owner.Facing < 0f ? 1 : -1;
			l.Name = first.TypeName;
			l.Type0 = first.type;
			for (int k = 0; k < n; k++)
			{
				NPC npc = Main.npc[picked[k]];
				l.Npc[k] = npc.whoAmI;
				l.Serial[k] = ElementalNpcIdentity.GetSerial(npc);
				var lease = npc.GetGlobalNPC<NpcGrabLease>();
				lease.Hold(npc, npc.Bottom, l.Direction);
				if (k > 0) lease.SetLook(npc, NpcGrabLease.Look.Hidden);   // D05: the others vanish into Kirby with the first
			}
			Catches++;
			if (cfg.LogHits)
				log?.Invoke($"[swallow] slot {slot} {who} caught {first.TypeName} #{first.whoAmI}{(n > 1 ? $" and {n - 1} more" : "")}: queued for step {g.ApplyFrame}, phantom slot {phantom}, copy {copy}");
			return true;
		}

		// ---------------------------------------------------------------- after every engine step

		/// <summary>From HitBridge.AfterEngineStep, after NpcGrab's: the hats' preload, then every swallow follows the phantom.</summary>
		public static void AfterEngineStep(Player p, EngineSession s, HitBridgeConfig cfg, Action<string> log)
		{
			if (s?.Mesh == null)
				return;
			Sync(s);
			if (!SwallowSeamNative.Available || !GrabSeamNative.Available)
			{
				foreach (Lease l in _leases) End(l, null, release: true);
				return;
			}
			Preload(s, cfg, log);
			for (int slot = 0; slot < _leases.Length; slot++)
			{
				Lease l = _leases[slot];
				if (l.Phase == NpcGrabPolicy.Phase.Free)
					continue;
				bool on = l.Who == SwallowPolicy.Swallower.Kirby ? cfg.EnableKirbySwallow : cfg.EnableYoshiSwallow;
				if (!on) { PhantomPool.Park(l.Phantom, true); End(l, "switched off", release: true); continue; }
				Follow(p, l, slot, s, cfg, log);
			}
		}

		/// <summary>U08: after a creation or a hand-over, the hats of every copy of the table for the human Kirbys (between steps).</summary>
		private static void Preload(EngineSession s, HitBridgeConfig cfg, Action<string> log)
		{
			if (!cfg.EnableKirbySwallow || !cfg.EnableKirbyCopies)
				return;
			int kirbies = 0;
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				bool human = slot == 0 ? s.HasFighter && !s.LocalDetached : s.IsHuman(slot);
				if (human && NpcGrab.TryFighter(s, slot, out MtbFighterState st) && st.FighterKind == SwallowTables.FtKirby)
					kirbies |= 1 << slot;
			}
			if (kirbies == 0 || kirbies == _preloadedKirbies)
				return;
			_preloadedKirbies = kirbies;
			int rc = SwallowSeamNative.PreloadCopies(SwallowTables.CopyMask);
			log?.Invoke(rc >= 0 ? $"[swallow] Kirby's copies from enemies: hats loaded for kinds 0x{rc:X} (asked 0x{SwallowTables.CopyMask:X})"
			                    : $"[swallow] mtb_kirby_preload_copies: {SwallowSeamNative.Describe(rc)}");
		}

		private static bool TryNpc(Lease l, int k, out NPC npc)
		{
			npc = null;
			if (k >= l.Count || (uint)l.Npc[k] >= (uint)Main.maxNPCs) return false;
			NPC n = Main.npc[l.Npc[k]];
			if (!n.active || n.life <= 0 || ElementalNpcIdentity.GetSerial(n) != l.Serial[k]) return false;
			npc = n;
			return true;
		}

		private static void Follow(Player p, Lease l, int slot, EngineSession s, HitBridgeConfig cfg, Action<string> log)
		{
			int ph = l.Phantom;   // native-v249: this swallow's own phantom
			if (!TryNpc(l, 0, out NPC first))
			{
				PhantomPool.Park(l.Phantom, true);
				End(l, "the enemy is gone", release: true);
				return;
			}
			if (ph < 0 || GrabSeamNative.ReadGrab(slot, out MtbGrabState g) != 0 || g.Exists == 0 || GrabSeamNative.ReadGrab(ph, out MtbGrabState pst) != 0 || pst.Exists == 0)
			{
				PhantomPool.Park(l.Phantom, true);
				End(l, "the swallower or the phantom is gone", release: true);
				return;
			}
			Vector2 feet = new(TileCollision.UnitsToPxX(pst.PosX, s.Mesh.OriginPxX), TileCollision.UnitsToPxY(pst.PosY, s.Mesh.OriginPxY));
			if (l.Phase == NpcGrabPolicy.Phase.Requested)
			{
				switch (NpcGrabPolicy.RequestedOutcome(pst.Held != 0, pst.PartnerSlot == slot, g.Grabbing != 0, g.PartnerSlot == ph, pst.Parked != 0,
					        unchecked(s.State.Frame - l.Frame)))
				{
					case NpcGrabPolicy.Requested.Held:
						l.Phase = NpcGrabPolicy.Phase.Held;
						l.Stage = SwallowPolicy.Stage.Inside;
						Swallows++;
						if (l.Who == SwallowPolicy.Swallower.Yoshi)
						{
							first.GetGlobalNPC<NpcGrabLease>().SetLook(first, NpcGrabLease.Look.Hidden);   // in the mouth (Yoshi, or Kirby with his egg)
							if (SwallowPolicy.HealsOnCatch(l.Who, l.FighterKind) && _fed.Add(l.Serial[0]))
								Heal(slot, l, 1, s, log, cfg, l.Serial[0]);   // U05: Yoshi the fighter, once per enemy
						}
						if (cfg.LogHits) log?.Invoke($"[swallow] slot {slot} {l.Who} has {l.Name} #{first.whoAmI} (swallower action {g.MotionId}, phantom action {pst.MotionId})");
						break;
					case NpcGrabPolicy.Requested.Whiff:
						End(l, "not caught", release: true);
						return;
					case NpcGrabPolicy.Requested.DroppedSameStep:
						PhantomPool.Park(l.Phantom, true);
						End(l, "caught and dropped in the same step", release: true);
						return;
					default:
						HoldAll(l, null, keepPlace: true);
						return;
				}
			}
			// what the engine did to the phantom's percent becomes damage on the caught enemies (the catch, the egg)
			float delta = pst.Percent - l.Percent;
			if (delta > 0.001f)
			{
				l.Percent = pst.Percent;
				for (int k = 0; k < l.Count; k++)
					if (TryNpc(l, k, out NPC npc))
					{
						int dmg = NpcDamageProfile.NormalizedDamage(npc, delta, cfg, HumanBalance.Applies(s, slot));
						if (dmg >= 1) NpcGrab.Strike(npc, dmg, -l.Direction);
					}
				if (!TryNpc(l, 0, out first))
				{
					PhantomPool.Park(l.Phantom, true);
					End(l, "the enemy died", release: true);
					return;
				}
			}
			SwallowPolicy.Stage next = SwallowPolicy.Next(l.Who, l.Stage, pst.MotionId);
			switch (next)
			{
				case SwallowPolicy.Stage.Inside:
					l.Stage = next;
					HoldAll(l, feet, keepPlace: false);
					if (pst.MotionId != SwallowPolicy.MotionCaptureKirby || l.Who == SwallowPolicy.Swallower.Yoshi)
						first.GetGlobalNPC<NpcGrabLease>().SetLook(first, NpcGrabLease.Look.Hidden);   // pulled in: gone inside
					return;
				case SwallowPolicy.Stage.Swallowed:
					Consume(l, slot, s, feet, cfg, log);
					PhantomPool.Park(l.Phantom, true);
					End(l, "swallowed", release: false);
					return;
				case SwallowPolicy.Stage.Spat:
					if (l.Stage != SwallowPolicy.Stage.Spat) { Spits++; _starSerial++; l.StarActivation = _starSerial; }
					l.Stage = next;
					HoldAll(l, feet, keepPlace: false, look: NpcGrabLease.Look.Normal, spread: true);
					StarHits(p, s, l, slot, cfg);
					return;
				case SwallowPolicy.Stage.Egg:
					if (l.Stage != SwallowPolicy.Stage.Egg) Eggs++;
					l.Stage = next;
					HoldAll(l, feet, keepPlace: false, look: NpcGrabLease.Look.Egg);
					return;
				default:
					// out: the spit star ended, the egg broke, or it got out (Melee's timer, a hit on the swallower)
					if (l.Stage == SwallowPolicy.Stage.Inside) Escapes++;
					HoldAll(l, feet, keepPlace: false, look: NpcGrabLease.Look.Normal, spread: l.Stage == SwallowPolicy.Stage.Spat);
					PhantomPool.Park(l.Phantom, true);
					End(l, "out", release: true);
					return;
			}
		}

		/// <summary>Every caught enemy at the phantom's feet (or where it is), with that look; the spat ones a little apart.</summary>
		private static void HoldAll(Lease l, Vector2? feet, bool keepPlace, NpcGrabLease.Look? look = null, bool spread = false)
		{
			for (int k = 0; k < l.Count; k++)
			{
				if (!TryNpc(l, k, out NPC npc)) continue;
				var lease = npc.GetGlobalNPC<NpcGrabLease>();
				Vector2 at = keepPlace || feet == null ? npc.Bottom : feet.Value + new Vector2(spread ? (k == 1 ? -14f : k == 2 ? 14f : 0f) : 0f, 0f);
				lease.Hold(npc, at, l.Direction);
				if (look is NpcGrabLease.Look v) lease.SetLook(npc, v);
			}
		}

		/// <summary>Kirby's spit: the star (the phantom's damage capsule) hits the other enemies as one of Kirby's hits, once each per spit.</summary>
		private static void StarHits(Player p, EngineSession s, Lease l, int slot, HitBridgeConfig cfg)
		{
			int n = HitBridgeNative.ReadPhantomHitboxes(l.Phantom, _star);
			for (int i = 0; i < n && i < _star.Length; i++)
			{
				MtbHitbox h = _star[i];
				if ((h.Flags & HitBridgeNative.HbFighters) == 0 || !(h.Damage > 0f))
					continue;
				h.OwnerSlot = slot;          // Kirby's own hit (R29: a human's), credited to him
				h.Group = 7;                 // a group of its own...
				h.Activation = l.StarActivation;   // ...and one activation per spit: each enemy once
				HitBridge.StrikeWith(p, s, in h, cfg);
			}
		}

		/// <summary>Drink: every consumed enemy disappears without loot but with a kill's event credit (row 128). Kirby heals for the ones that are gone, once per serial, at most three (D05, rows 95/98); a copy heals too.</summary>
		private static void Consume(Lease l, int slot, EngineSession s, Vector2 mouth, HitBridgeConfig cfg, Action<string> log)
		{
			Span<uint> serials = stackalloc uint[Max];
			Span<bool> gone = stackalloc bool[Max];
			int removed = 0;
			for (int k = 0; k < l.Count; k++)
			{
				if (!TryNpc(l, k, out NPC npc)) continue;
				uint serial = l.Serial[k];
				var lease = npc.GetGlobalNPC<NpcGrabLease>();
				lease.Release(npc);
				npc.Bottom = mouth;
				NpcEventCredit.Credit credit = Consumed(npc, log);
				if (cfg.LogHits)
					log?.Invoke($"[swallow] slot {slot} ate {npc.TypeName} #{npc.whoAmI}: event credit {NpcEventCredit.Describe(credit)}");
				serials[removed] = serial;
				gone[removed] = !npc.active || npc.life <= 0;
				removed++;
			}
			// review R1: the copy the engine really gave (a refused one, its hat not loaded, heals like any enemy)
			uint after = SwallowSeamNative.ReadStats(out MtbSwallowStats st) == 0 ? st.CopyApplied : l.CopyAppliedBefore;
			int copy = SwallowPolicy.EffectiveCopy(l.CopyKind, l.CopyAppliedBefore, after);
			if (copy != SwallowTables.NoCopy) Copies++;
			Span<uint> paid = stackalloc uint[Max];
			int paidN = 0;
			for (int i = 0; i < removed; i++)
				if (serials[i] != 0 && _kirbyFed.Contains(serials[i]))
					paid[paidN++] = serials[i];
			Span<uint> accepted = stackalloc uint[SwallowPolicy.KirbyMaxPerInhale];
			int healing = SwallowPolicy.KirbyHealSerials(serials.Slice(0, removed), gone.Slice(0, removed), paid.Slice(0, paidN), accepted);
			for (int i = 0; i < healing; i++)
				_kirbyFed.Add(accepted[i]);
			if (healing > 0)
				Heal(slot, l, healing, s, log, cfg, accepted[0]);
			if (cfg.LogHits)
				log?.Invoke($"[swallow] slot {slot} Kirby swallowed {removed} enem{(removed == 1 ? "y" : "ies")} ({l.Name} first): copy {copy} (asked {l.CopyKind}), {healing} heal(s)");
		}

		/// <summary>
		/// Row 94 (user: "muerte sin botín, se simula que Kirby traga todo") and row 128 (user: "Sí que pueda Kirby tragar de eventos"): the enemy
		/// is eaten, not killed. It leaves the world the way vanilla despawns an NPC (NPC.CheckActive: active = false, as ArenaCleanup and the
		/// absorbed orbs do): no NPCLoot, so no items, coins, hearts or stars, no Defender Medals or Etherian Mana, no banner progress, no kill
		/// or bestiary count, no OnKill hooks, no death sound or gore; nor does it split or spawn anything on death. But it counts for every
		/// event as a kill would (invasions, the Moons, the Old One's Army, the Lunar pillars' shields, slime rain): <see cref="NpcEventCredit"/>
		/// runs the vanilla event code of a kill, in the server's / single player's hands only. Kirby still heals for it (rows 95 / 98).
		/// </summary>
		private static NpcEventCredit.Credit Consumed(NPC npc, Action<string> log) => NpcEventCredit.Consume(npc, log);

		/// <summary>D05 / U05: the heal through the hearts' lane with this swallow's amounts (the mode picks HP or percent).</summary>
		private static void Heal(int slot, Lease l, int enemies, EngineSession s, Action<string> log, HitBridgeConfig cfg, uint sourceSerial)
		{
			if (MeleeHealingNative.Read(slot, 0, out MeleeHealingNative.State hs) != 0 || hs.Alive == 0)
				return;
			var (hp, pct) = SwallowPolicy.HealFor(l.Who, enemies);
			if (hp <= 0 || pct <= 0)
				return;
			var (lo, hi) = SwallowPolicy.HealSource(sourceSerial, l.Type0, l.Who);
			var q = new MtbHealRequest
			{
				Generation = hs.Generation, Frame = hs.Frame, Slot = slot, Life = hs.Life, SourceLo = lo, SourceHi = hi,
				SourceType = l.Who == SwallowPolicy.Swallower.Kirby ? SwallowSeamNative.HealSourceKirby : SwallowSeamNative.HealSourceYoshi,
				AmountStamina = hp, AmountPercent = pct,
			};
			int rc = SwallowSeamNative.QueueHeal(ref q);
			if (rc == SwallowSeamNative.HealQueued)
			{
				Heals++;
				MeleeLifeUpAudio.OnQueued(slot, hs.Generation, hs.Life, ((ulong)hi << 32) | lo, (int)q.SourceType);
			}
			if (cfg.LogHits)
				log?.Invoke($"[swallow] slot {slot} {l.Who} heal x{enemies} ({hp} HP / {pct} %): {(rc == SwallowSeamNative.HealQueued ? "queued" : rc == SwallowSeamNative.HealFull ? "full" : rc == SwallowSeamNative.HealDuplicate ? "already" : SwallowSeamNative.Describe(rc))}");
		}

		/// <summary>The one end of a lease (idempotent). release: the enemies get their AI and look back (a swallowed one is dead already).</summary>
		private static void End(Lease l, string why, bool release)
		{
			if (l.Phase == NpcGrabPolicy.Phase.Free)
				return;
			if (release)
				for (int k = 0; k < l.Count; k++)
					if ((uint)l.Npc[k] < (uint)Main.maxNPCs)
						if (Main.npc[l.Npc[k]].TryGetGlobalNPC<NpcGrabLease>(out var lease)) lease.Release(Main.npc[l.Npc[k]]);
			PhantomPool.Release(l.Phantom, l.Owner);   // native-v249: the phantom stays made, idle, for the next lease
			l.Phantom = -1;
			l.Phase = NpcGrabPolicy.Phase.Free;
			l.Stage = SwallowPolicy.Stage.Inside;
			l.Count = 0;
			for (int k = 0; k < Max; k++) { l.Npc[k] = -1; l.Serial[k] = 0; }
			l.Percent = 0f;
			l.CopyKind = SwallowTables.NoCopy;
			l.CopyAppliedBefore = 0;
			l.FighterKind = 0;
			l.Name = null;
			_ = why;
		}
	}
}
