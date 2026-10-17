// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// U12 (task d2c-swallow): Donkey Kong's side-B buries an enemy, with Melee's own bury, mound and timer, on the MTB v2.46 seam
	/// (mtb_bury_phantom) over d2b's phantom (NpcGrab owns it; one interaction at a time).
	///
	/// A HUMAN fighter's capsule with HitElement_Ground (9: Donkey Kong's grounded side-B, measured) hits an enemy standing on the
	/// ground (<see cref="SwallowPolicy.BuryTrigger"/>; never a boss or a miniboss, up to giant Bowser's size). The bridge strikes it
	/// as always (the damage) but does not launch it: this class asks the engine to bury the phantom at the enemy's feet. The engine
	/// wakes the phantom just above them, lets it land on its floor line and runs ftCo_800C0D0C unchanged (Bury, the mound effect
	/// 1095, the grab timer 95 + 0.7 x percent frames). Meanwhile the enemy is frozen and drawn sunk to its waist (behind the tiles);
	/// when the phantom comes out of the ground the enemy is let go with BuryJump's hop. A hit with knockback 80 or more (Melee's tumble
	/// threshold) digs it out at once (the bridge then launches it normally); a weaker hit only damages it. A buried enemy cannot
	/// hurt anyone (MeleePlayer.CanBeHitByNPC). A busy phantom (or a refused request): the old behaviour, the bridge launches it at
	/// once. No floor in the engine's collision or a stale capsule (the engine parks the phantom again): the enemy gets the very
	/// launch the bridge skipped for the bury, a few frames late (review R1). Without a v2.46 DLL: off (NpcSwallow logs it once).
	/// native-v249 (row 63, MTB v2.49): several buries at once, each with its own phantom from <see cref="PhantomPool"/> (one lease per
	/// buried enemy); no phantom free: launched as before (logged once). Before v2.49: one bury at a time (one phantom).
	/// phantoms-unlimited (MTB v2.50, mtb.h "phantoms-unlimited (v2.50)" 2; the user: "no tener ese maximo de 2"): the bury is LOGICAL:
	/// the engine keeps a record per buried enemy (mtb_bury_phantom with MTB_BURY_FLAG_LOGICAL; mtb_read_buries) that runs
	/// ftCo_Bury.c's timer, its BuryWait and its BuryJump and draws Melee's mound, with NO fighter at all, so every eligible enemy can
	/// be buried at once (up to Main.maxNPCs records). The host follows the records exactly as it followed the phantom's motion
	/// (294 / 295 in the ground, 296 out, no floor / stale: the skipped launch). Before v2.50: no bury (the hit launches as before).
	/// </summary>
	public static class NpcBury
	{
		/// <summary>Frames a requested bury may take to reach Bury (the phantom's fall to its floor; the engine gives up after 12).</summary>
		public const uint MaxFallFrames = 20;

		/// <summary>native-v249 (row 63): buries at the same time (the leases are the host's). phantoms-unlimited (v2.50): one per enemy
		/// the engine can keep a logical record for (MTB_LBURY_MAX = Main.maxNPCs).</summary>
		public const int MaxBuries = SwallowSeamNative.LogicalMax;

		private sealed class Lease
		{
			public int Owner;
			public int Npc = -1, Slot = -1, Phase;   // phase 0 free, 1 requested (falling), 2 in the ground
			public uint Serial, Frame;
			public Vector2 Feet;
			public string Name;
			// review R1: the launch the bridge skipped for this bury (NpcMeleeLaunch.Apply's arguments), given back if the engine gives up
			public float LDamage, LBkb, LKbg, LSetKb;
			public int LAngle, LDir;
		}

		private static readonly Lease[] _leases = MakeLeases();
		private static Lease[] MakeLeases()
		{
			var a = new Lease[MaxBuries];
			for (int i = 0; i < a.Length; i++) a[i] = new Lease { Owner = 201 + i };
			return a;
		}
		private static readonly MtbBuryState[] _records = new MtbBuryState[MaxBuries];
		private static int _nrecords;
		private static uint _seq;
		private static bool _toldOld;

		/// <summary>Counters for the log.</summary>
		public static int Buries, DugOut, NoFloor;

		/// <summary>True while a bury holds a phantom. phantoms-unlimited (v2.50): a logical bury holds none, so never.</summary>
		public static bool OwnsPhantom => false;

		/// <summary>True while this enemy is (being) buried: frozen, drawn sunk, harmless.</summary>
		public static bool IsBuried(int whoAmI) => LeaseOf(whoAmI) != null;

		private static Lease LeaseOf(int whoAmI)
		{
			foreach (Lease l in _leases) if (l.Phase != 0 && l.Npc == whoAmI) return l;
			return null;
		}

		/// <summary>U12's kinds and size with Terraria's facts (SwallowPolicy for the rules).</summary>
		public static bool Eligible(NPC npc)
			=> npc != null && npc.active && npc.life > 0
			   && SwallowPolicy.BuryEligible(NpcDamageProfile.IsBossOrMiniboss(npc) || npc.boss, NpcDamageProfile.BossPart(npc.type), npc.realLife >= 0,
				   npc.aiStyle == NPCAIStyleID.Worm, npc.immortal, npc.dontTakeDamage, npc.friendly, npc.townNPC, npc.width, npc.height);

		public static void Reset()
		{
			foreach (Lease l in _leases) End(l, release: true);
			Buries = DugOut = NoFloor = 0;
			_nrecords = 0;
		}

		/// <summary>The bridge lost the player: the enemies come out where they are, their records are dropped.</summary>
		public static void Disown()
		{
			foreach (Lease l in _leases)
				if (l.Phase != 0) End(l, release: true);
		}

		/// <summary>
		/// From HitBridge.Strike, after the damage: true when this hit buries the enemy (the bridge must not launch it). The caller
		/// has checked the element, the ground and the human owner (<see cref="SwallowPolicy.BuryTrigger"/>).
		/// </summary>
		public static bool TryBegin(EngineSession s, NPC npc, in MtbHitbox h, int ownerMotion, int launchAngle, int launchDir, HitBridgeConfig cfg, Action<string> log)
		{
			if (!cfg.EnableDkBury || s?.Mesh == null || !Eligible(npc))
				return false;
			if (!(SwallowSeamNative.Available || (MeleeCore.IsLoaded && SwallowSeamNative.TryBind())))
				return false;
			if (!SwallowSeamNative.LogicalAvailable)
			{
				if (!_toldOld)
				{
					_toldOld = true;
					log?.Invoke("[bury] this melee_core.dll has no logical bury (MTB before v2.50): Donkey Kong's side-B launches enemies as before");
				}
				return false;
			}
			if (IsBuried(npc.whoAmI))
				return false;
			Lease l = null;
			foreach (Lease x in _leases) if (x.Phase == 0) { l = x; break; }
			if (l == null)
			{
				if (cfg.LogHits) log?.Invoke($"[bury] {npc.TypeName} #{npc.whoAmI}: {MaxBuries} enemies are buried already, launched as before");
				return false;
			}
			var b = new MtbBury
			{
				ApplyFrame = s.State.Frame,
				AttackerSlot = h.OwnerSlot,
				ActionState = ownerMotion,
				Group = h.Group,
				Activation = h.Activation,
				X = TileCollision.PxToUnitsX(npc.Bottom.X, s.Mesh.OriginPxX),
				Y = TileCollision.PxToUnitsY(npc.Bottom.Y, s.Mesh.OriginPxY),
				Percent = NpcGrabPolicy.WakePercent(Math.Clamp(cfg.NpcReferencePercent, 0f, 999f), Modes.MeleeModes.AppliedRules == Modes.MatchRules.Stamina),
				Damage = Math.Clamp(h.Damage, 0f, 999f),
				VictimKind = GrabSeamNative.VictimNpc,
				VictimIndex = npc.whoAmI,
				VictimGen = ElementalNpcIdentity.GetSerial(npc),
				Seq = ++_seq,
			};
			int rc = SwallowSeamNative.BuryLogical(ref b);   // phantoms-unlimited: no phantom, a logical record of this enemy
			if (rc != 0)
			{
				if (cfg.LogHits) log?.Invoke($"[bury] {npc.TypeName} #{npc.whoAmI}: not queued, {SwallowSeamNative.Describe(rc)}; launched as before");
				return false;
			}
			l.Npc = npc.whoAmI;
			l.Serial = b.VictimGen;
			l.Slot = h.OwnerSlot;
			l.Phase = 1;
			l.Frame = s.State.Frame;
			l.Feet = npc.Bottom;
			l.Name = npc.TypeName;
			l.LDamage = h.Damage; l.LAngle = launchAngle; l.LBkb = h.BaseKb; l.LKbg = h.KbGrowth; l.LSetKb = h.SetKb; l.LDir = launchDir;
			var lease = npc.GetGlobalNPC<NpcGrabLease>();
			lease.Hold(npc, l.Feet, 0);
			lease.SetLook(npc, NpcGrabLease.Look.Buried, SwallowPolicy.BurySinkPx(npc.height));   // into the ground at once (Melee's hitlag, then Bury)
			if (cfg.LogHits) log?.Invoke($"[bury] slot {l.Slot} buries {npc.TypeName} #{npc.whoAmI}: queued for step {b.ApplyFrame} ({b.Percent:0.#} % + {b.Damage:0.#} %), logical (no phantom)");
			return true;
		}

		/// <summary>From HitBridge.Strike: a hit on the buried enemy. True when it digs it out (the caller then launches it normally).</summary>
		public static bool HitWhileBuried(NPC npc, float npcKnockback, HitBridgeConfig cfg, Action<string> log)
		{
			Lease l = LeaseOf(npc.whoAmI);
			if (l == null || !SwallowPolicy.DigsOut(npcKnockback))
				return false;
			End(l, release: true);
			DugOut++;
			if (cfg.LogHits) log?.Invoke($"[bury] {npc.TypeName} #{npc.whoAmI} dug out by a strong hit (knockback {npcKnockback:0.#})");
			return true;
		}

		/// <summary>From HitBridge.AfterEngineStep, after NpcGrab's: every buried enemy follows its own record.</summary>
		public static void AfterEngineStep(EngineSession s, HitBridgeConfig cfg, Action<string> log)
		{
			bool any = false;
			foreach (Lease l in _leases) any |= l.Phase != 0;
			if (!any)
				return;
			int n = SwallowSeamNative.ReadBuries(_records);
			_nrecords = n < 0 ? 0 : Math.Min(n, _records.Length);
			foreach (Lease l in _leases)
				if (l.Phase != 0)
					Follow(l, s, cfg, log);
		}

		private static bool TryRecord(Lease l, out MtbBuryState r)
		{
			for (int i = 0; i < _nrecords; i++)
				if (_records[i].VictimIndex == l.Npc && _records[i].VictimGen == l.Serial) { r = _records[i]; return true; }
			r = default;
			return false;
		}

		private static void Follow(Lease l, EngineSession s, HitBridgeConfig cfg, Action<string> log)
		{
			if (s?.Mesh == null || !cfg.EnableDkBury || !SwallowSeamNative.Available || !SwallowSeamNative.LogicalAvailable)
			{
				End(l, release: true);
				return;
			}
			if ((uint)l.Npc >= (uint)Main.maxNPCs || !Main.npc[l.Npc].active || Main.npc[l.Npc].life <= 0 || ElementalNpcIdentity.GetSerial(Main.npc[l.Npc]) != l.Serial)
			{
				End(l, release: false);
				return;
			}
			NPC npc = Main.npc[l.Npc];
			var lease = npc.GetGlobalNPC<NpcGrabLease>();
			// the record shows what v2.46's phantom showed: its motion (294 / 295 in the ground, 296 out) and "parked" when the engine
			// gave up (no floor, a stale capsule) or the record is gone
			bool found = TryRecord(l, out MtbBuryState r);
			bool gaveUp = SwallowPolicy.LogicalGaveUp(found, found ? r.State : 0);
			int motion = found ? r.MotionId : 0;
			switch (SwallowPolicy.FollowBury(l.Phase == 2, SwallowPolicy.InTheGround(motion), gaveUp, unchecked(s.State.Frame - l.Frame), MaxFallFrames))
			{
				case SwallowPolicy.BuryStep.InGround:
					l.Phase = 2;
					Buries++;
					if (cfg.LogHits) log?.Invoke($"[bury] {l.Name} #{l.Npc} is in the ground (logical, motion {motion}, timer {r.Timer:0.#})");
					break;
				case SwallowPolicy.BuryStep.GiveUpAndLaunch:
				{
					// no floor under it in the engine's collision, or the capsule was stale: the hit's own launch, which the bridge skipped
					NoFloor++;
					float d = l.LDamage, bkb = l.LBkb, kbg = l.LKbg, setKb = l.LSetKb;
					int angle = l.LAngle, dir = l.LDir;
					int state = found ? r.State : 0;
					End(l, release: true);
					NpcMeleeLaunch.Apply(npc, d, angle, bkb, kbg, setKb, dir);
					if (cfg.LogHits) log?.Invoke($"[bury] {npc.TypeName} #{npc.whoAmI}: the engine could not bury it (record state {state}); launched as the hit would have");
					return;
				}
				case SwallowPolicy.BuryStep.Out:
					// Melee's timer ended: out of the ground with BuryJump's hop
					End(l, release: true);
					NpcMeleeLaunch.ApplyVelocity(npc, 0f, SwallowPolicy.BuryHopVelY);
					if (cfg.LogHits) log?.Invoke($"[bury] {npc.TypeName} #{npc.whoAmI} comes out of the ground (logical, motion {motion})");
					return;
			}
			lease.Hold(npc, l.Feet, 0);
			lease.SetLook(npc, NpcGrabLease.Look.Buried, SwallowPolicy.BurySinkPx(npc.height));
		}

		/// <summary>The one end of a lease (idempotent): the engine drops the record and its mound; release: the enemy gets its AI and look back.</summary>
		private static void End(Lease l, bool release)
		{
			if (l.Phase == 0)
				return;
			if (release && (uint)l.Npc < (uint)Main.maxNPCs)
				if (Main.npc[l.Npc].TryGetGlobalNPC<NpcGrabLease>(out var lease)) lease.Release(Main.npc[l.Npc]);
			if (SwallowSeamNative.LogicalAvailable)
				SwallowSeamNative.ReleaseBury(l.Npc, l.Serial);   // phantoms-unlimited: MTB_E_ARG when the engine dropped it already
			l.Phase = 0;
			l.Npc = -1;
			l.Slot = -1;
			l.Serial = 0;
			l.Name = null;
		}
	}
}
