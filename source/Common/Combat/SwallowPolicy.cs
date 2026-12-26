// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The pure rules of R15 (Kirby swallows and heals), U05 (Yoshi swallows and heals), U08 (Kirby's copies from enemies: the
	/// table is <see cref="SwallowTables"/>) and U12 (Donkey Kong's side-B buries enemies), task d2c-swallow. Phase 2 plays them
	/// on the MTB v2.46 seam (Native.SwallowSeam.cs) through <see cref="NpcSwallow"/> and <see cref="NpcBury"/>; the grab seam
	/// itself still never opens a GRAB lease for Kirby's inhale or Yoshi's egg (NpcGrabPolicy.CatchKindsServed): those are the
	/// swallow's. Terraria-free, so the private tests (tools/damage/SwallowTests.cs) exercise it.
	///
	/// User decisions: R15 (verbatim) "solo normales, slimes, zombies, ninguno de tamaño más grande que humanoide, pero también
	/// demonios"; D05: Kirby heals 25 HP under stamina rules and -10 % under percent rules per enemy swallowed, up to 3 enemies
	/// per inhale, capped as the mode caps it; U05: Yoshi heals with the ratio of the hearts (mtb_heal.c mtbi_queue_heart: 25 HP
	/// under stamina rules, 10 % otherwise); U08: an enemy that gives a copy also heals; U12: never a boss or a miniboss;
	/// R29: only human fighters interact with enemies (the callers gate the slot).
	/// </summary>
	public static class SwallowPolicy
	{
		/// <summary>
		/// R15 "no bigger than a humanoid", in pixels (the NPC's hitbox after its scale). The Terraria player is 20 x 42; Melee's
		/// humanoids are Mario 31 x 49 and Kirby 39 x 47 (D2_CONTACT_SEAM_DESIGN.md section 7, 3.5 px/u). 48 x 56 keeps every walking
		/// humanoid (zombies and skeletons 18 x 40, demons 28 x 48, lunar soldiers 22 x 56) and the slimes up to the Mother Slime
		/// (45 x 30), and leaves out the big ones (Rainbow Slime 60 x 42, Drakin 42 x 58, Clown 34 x 78, Yeti 38 x 78).
		/// </summary>
		public const int MaxSwallowWidthPx = 48, MaxSwallowHeightPx = 56;

		/// <summary>D05: enemies one inhale of Kirby can hold (the engine holds one, the host the others).</summary>
		public const int KirbyMaxPerInhale = 3;

		/// <summary>Yoshi's egg lay holds one victim (ftyoshispecialn.c, one victim_gobj).</summary>
		public const int YoshiMaxPerSwallow = 1;

		/// <summary>D05: Kirby's heal per enemy: 25 HP under stamina rules, 10 % under percent rules.</summary>
		public const int KirbyHealHp = 25, KirbyHealPercent = 10;

		/// <summary>The hearts' heal (U05 "el mismo ratio que ... los corazones"): native mtb_heal.c, mtbi_queue_heart, "Player_GetMoreFlagsBit2(q->slot) ? 25 : 10".</summary>
		public const int HeartHealHp = 25, HeartHealPercent = 10;

		/// <summary>The grab kinds (fp->x1A68, MtbGrabState.CatchKind) of the two swallows: Kirby's inhale (ftCommon_8007E2D0(fp, 16, ...), ftkirbyspecialn.c:355) and Yoshi's egg lay (4, ftyoshispecialn.c:142).</summary>
		public const uint CatchKindKirby = 16u, CatchKindYoshi = 4u;

		/// <summary>HitElement_Ground (lb/forward.h): the element of Donkey Kong's grounded side-B capsules (probe: action 379, 5 %, angle 270, element 9).</summary>
		public const uint ElementGround = 9u;

		public enum Swallower : byte { Kirby, Yoshi }

		/// <summary>
		/// What may be swallowed: the grab's kinds (never a boss, a miniboss, a boss part, a segment, a worm, an immortal or
		/// untouchable enemy, a friend or a townsperson), and never a critter (not an enemy: R15 says "enemigos") or a
		/// projectile-like NPC (Burning Sphere, Chaos Ball, Vile Spit...: NPCID.Sets.ProjectileNPC).
		/// </summary>
		public static bool KindEligible(bool bossOrMiniboss, bool bossPart, bool segment, bool worm, bool immortal, bool dontTakeDamage, bool friendly,
		                                bool town, bool critter, bool projectileNpc)
			=> NpcGrabPolicy.KindEligible(bossOrMiniboss, bossPart, segment, worm, immortal, dontTakeDamage, friendly, town) && !critter && !projectileNpc;

		/// <summary>R15 by size: a humanoid at most, except the demons the user named (<see cref="SwallowTables.IsDemon"/>).</summary>
		public static bool SizeEligible(int widthPx, int heightPx, bool demon)
			=> demon || (widthPx <= MaxSwallowWidthPx && heightPx <= MaxSwallowHeightPx);

		/// <summary>The most enemies one swallow holds.</summary>
		public static int MaxPerSwallow(Swallower who) => who == Swallower.Kirby ? KirbyMaxPerInhale : YoshiMaxPerSwallow;

		/// <summary>The heal of one swallowed enemy: (HP under stamina rules, percent under percent rules).</summary>
		public static (int Hp, int Percent) HealPerEnemy(Swallower who)
			=> who == Swallower.Kirby ? (KirbyHealHp, KirbyHealPercent) : (HeartHealHp, HeartHealPercent);

		/// <summary>
		/// The heal of one swallow: per consumed enemy (including copies, row 95), at most <see cref="MaxPerSwallow"/> of them.
		/// What the native heal lane receives (phase 2, mtb_queue_heal); the engine applies the one its rules use.
		/// </summary>
		public static (int Hp, int Percent) HealFor(Swallower who, int healingEnemies)
		{
			int n = Math.Clamp(healingEnemies, 0, MaxPerSwallow(who));
			var (hp, pct) = HealPerEnemy(who);
			return (hp * n, pct * n);
		}

		/// <summary>Stamina after a heal, capped by the mode (D05 "tope del modo"): never above the start HP, nothing for a dead fighter.</summary>
		public static int StaminaAfter(int hpLeft, int hpMax, int healHp)
			=> hpLeft <= 0 || hpMax <= 0 ? hpLeft : Math.Min(hpMax, hpLeft + Math.Max(0, healHp));

		/// <summary>Percent after a heal, capped by the mode: never below 0 %.</summary>
		public static float PercentAfter(float percent, int healPercent)
			=> Math.Max(0f, percent - Math.Max(0, healPercent));

		/// <summary>R29: only a living human fighter swallows, heals or buries; CPU fighters never interact with enemies.</summary>
		public static bool MayInteract(bool human, bool alive) => human && alive;

		/// <summary>
		/// The enemies one catch takes, nearest first in x (Melee's own choice for the engine's victim, updateFighterGrabTarget;
		/// the host adds the next ones, D05): writes up to <paramref name="max"/> indices of <paramref name="distances"/> into
		/// <paramref name="picked"/> and returns how many. A negative or non-finite distance means "not a candidate". Ties: the lower index.
		/// </summary>
		public static int PickNearest(ReadOnlySpan<float> distances, Span<int> picked, int max)
		{
			int n = 0;
			max = Math.Min(max, picked.Length);
			while (n < max)
			{
				int best = -1;
				for (int i = 0; i < distances.Length; i++)
				{
					float d = distances[i];
					if (!float.IsFinite(d) || d < 0f || Contains(picked, n, i))
						continue;
					if (best < 0 || d < distances[best])
						best = i;
				}
				if (best < 0)
					break;
				picked[n++] = best;
			}
			return n;
		}

		private static bool Contains(Span<int> picked, int n, int i)
		{
			for (int k = 0; k < n; k++)
				if (picked[k] == i)
					return true;
			return false;
		}

		// ---------------------------------------------------------------- U12, Donkey Kong's bury

		/// <summary>
		/// Melee buries a fighter hit by a HitElement_Ground capsule while it stands on the ground (ftCo_Bury.c ftCo_800C0CB8, called
		/// from the damage reaction ftCo_8008EC90 when the hit has knockback). The host's "on the ground" is the bridge's (no vertical speed).
		/// </summary>
		public static bool BuryTrigger(uint element, bool npcGrounded, bool human) => human && npcGrounded && element == ElementGround;

		/// <summary>U12: never a boss or a miniboss (nor what the grab never takes: boss parts, segments, worms...); as big as the grab takes (D04: giant Bowser).</summary>
		public static bool BuryEligible(bool bossOrMiniboss, bool bossPart, bool segment, bool worm, bool immortal, bool dontTakeDamage, bool friendly, bool town,
		                                int widthPx, int heightPx)
			=> NpcGrabPolicy.KindEligible(bossOrMiniboss, bossPart, segment, worm, immortal, dontTakeDamage, friendly, town)
			   && NpcGrabPolicy.SizeEligible(widthPx, heightPx);

		static float _buryBase, _buryHandicapStep, _buryHandicapRef, _buryRankStep, _buryRankRef, _buryPerPercent, _buryDecrement;
		static bool _buryReady;

		/// <summary>
		/// Coefficients of <see cref="BuryFrames"/>, from the data-root file tools/gen_combat_data.py writes.
		/// A zero decrement, or any non-finite coefficient, leaves the formula unloaded.
		/// </summary>
		public static void SetBury(float buryBase, float handicapStep, float handicapRef, float rankStep, float rankRef, float perPercent, float decrement)
		{
			_buryReady = false;
			if (decrement == 0f || !float.IsFinite(decrement) || !float.IsFinite(buryBase) || !float.IsFinite(handicapStep)
			    || !float.IsFinite(handicapRef) || !float.IsFinite(rankStep) || !float.IsFinite(rankRef) || !float.IsFinite(perPercent))
				return;
			_buryBase = buryBase;
			_buryHandicapStep = handicapStep;
			_buryHandicapRef = handicapRef;
			_buryRankStep = rankStep;
			_buryRankRef = rankRef;
			_buryPerPercent = perPercent;
			_buryDecrement = decrement;
			_buryReady = true;
		}

		/// <summary>
		/// How long a bury lasts, in frames, before the jump-out, without mashing. The live game follows the engine's bury
		/// timer. This method is the same shape for the test host: a percent term, a handicap term, a base, and a rank term,
		/// divided by the per-frame decrement. Until <see cref="SetBury"/> has loaded coefficients, the result is 0.
		/// </summary>
		public static float BuryFrames(float percent, int handicap = 9, int rank = 0)
		{
			if (!_buryReady)
				return 0f;
			return (Math.Max(0f, percent) * _buryPerPercent + _buryHandicapStep * (_buryHandicapRef - handicap) + _buryBase
			        + _buryRankStep * (_buryRankRef - (rank + 1))) / _buryDecrement;
		}

		// ---------------------------------------------------------------- phase 2: following the phantom (the engine's motions)

		/// <summary>The swallower an armed grab kind belongs to, or null (a grab, a command grab: NpcGrab's).</summary>
		public static Swallower? SwallowerOf(uint catchKind)
			=> (catchKind & CatchKindKirby) != 0 ? Swallower.Kirby : (catchKind & CatchKindYoshi) != 0 ? Swallower.Yoshi : null;

		/// <summary>
		/// The host's stand-in for "not standing on a floor". Melee's own test is the floor contact; a Terraria flyer
		/// (<c>noTileCollide</c>, the enchanted sword's AI) is in the air even on a frame whose vertical speed is 0.
		/// </summary>
		public static bool NpcAirborne(float velY, bool noTileCollide)
			=> noTileCollide || velY != 0f;

		/// <summary>
		/// Whether this catch capsule may take the enemy. Kirby inhale: either the grounded bit or the aerial bit is enough.
		/// Melee's SpecialNLoop outer wind (the reach in front of the mouth; subaction hitbox 0, Hit Grounded on, Hit Aerial off)
		/// would otherwise skip every flyer, because the host used to require the aerial bit whenever <see cref="NpcAirborne"/>
		/// was true. A standing enemy still overlaps that same wind. Yoshi's egg keeps Melee's split. A capsule with neither bit hits nobody.
		/// The bits are the bridge's (HbGrounded, HbAerial); this method does not name them so the private tests can pass the values.
		/// </summary>
		public static bool CatchCapsuleHits(Swallower who, uint hitFlags, bool npcAirborne, uint groundedBit, uint aerialBit)
		{
			if ((hitFlags & (groundedBit | aerialBit)) == 0)
				return false;
			if (who == Swallower.Kirby)
				return true;
			uint need = npcAirborne ? aerialBit : groundedBit;
			return (hitFlags & need) != 0;
		}

		/// <summary>Where a swallow stands, read from the phantom's motion after a step (task report section 3, harness SwallowSeamTest).</summary>
		public enum Stage : byte { Inside, Swallowed, Spat, Egg, Out }

		/// <summary>
		/// The next stage of a held swallow. Kirby: CaptureKirby 288 / CaptureWaitKirby 289 = inside; leaving them for ThrownCopyStar 291
		/// (Drink: it lasts specialn_frames_in_swallow_star, 10 frames, so a step always sees it) = swallowed; for ThrownKirbyStar 290 =
		/// spat (A); anything else = it got out (Melee's timer: CaptureCut 229, a hit on Kirby, Kirby KO'd). A spat star stays Spat
		/// while it flies (290), then Out. Yoshi: CaptureYoshi 276 = inside (swallowed), YoshiEgg 277 = the egg, anything after the egg
		/// or instead of it = Out.
		/// </summary>
		public static Stage Next(Swallower who, Stage now, int phantomMotion)
		{
			if (who == Swallower.Kirby)
			{
				if (now == Stage.Spat)
					return phantomMotion == MotionThrownKirbyStar ? Stage.Spat : Stage.Out;
				if (phantomMotion == MotionCaptureKirby || phantomMotion == MotionCaptureWaitKirby)
					return Stage.Inside;
				if (phantomMotion == MotionThrownCopyStar)
					return Stage.Swallowed;
				return phantomMotion == MotionThrownKirbyStar ? Stage.Spat : Stage.Out;
			}
			if (phantomMotion == MotionCaptureYoshi && now == Stage.Inside)
				return Stage.Inside;
			return phantomMotion == MotionYoshiEgg ? Stage.Egg : Stage.Out;
		}

		/// <summary>ft/kinds/ftCommon/forward.h (enum order), measured by the engine probe and the harness.</summary>
		public const int MotionCaptureYoshi = 276, MotionYoshiEgg = 277, MotionCaptureKirby = 288, MotionCaptureWaitKirby = 289,
			MotionThrownKirbyStar = 290, MotionThrownCopyStar = 291, MotionThrownKirby = 292, MotionBury = 294, MotionBuryWait = 295;

		/// <summary>The phantom is in Melee's bury (Bury 294 or BuryWait 295); leaving them is the moment it comes out.</summary>
		public static bool InTheGround(int phantomMotion) => phantomMotion == MotionBury || phantomMotion == MotionBuryWait;

		/// <summary>Rows 95/98: every consumed enemy heals, whether or not it gave a copy.</summary>
		public static int KirbyHealingCount(int consumed) => Math.Clamp(consumed, 0, KirbyMaxPerInhale);

		/// <summary>
		/// U05's heal on the catch (the enemy is still alive, in the mouth) is Yoshi the fighter only
		/// (<see cref="SwallowTables.FtYoshi"/>). Kirby heals in <see cref="KirbyHealSerials"/> once the enemy is gone.
		/// Kirby wearing Yoshi's hat still lays the egg (catch kind 4, so <see cref="Next"/> keeps <see cref="Swallower.Yoshi"/>)
		/// and that egg does not heal: the enemy comes back.
		/// </summary>
		public static bool HealsOnCatch(Swallower who, int fighterKind)
			=> who == Swallower.Yoshi && fighterKind == SwallowTables.FtYoshi;

		/// <summary>
		/// D05 / rows 95 and 98: which enemies of this inhale Kirby may heal for. In order, a serial is accepted when it
		/// is gone, not zero, not in <paramref name="alreadyPaid"/>, and not already present earlier in this call (a repeat,
		/// even when that earlier one was not accepted). At most <see cref="KirbyMaxPerInhale"/>, and at most
		/// <paramref name="accepted"/>'s length. Returns how many were written.
		/// A living enemy (spat, escaped, still in the egg), a serial of 0, a serial already healed, and a repeat in this inhale are refused.
		/// </summary>
		public static int KirbyHealSerials(ReadOnlySpan<uint> serials, ReadOnlySpan<bool> gone, ReadOnlySpan<uint> alreadyPaid, Span<uint> accepted)
		{
			int n = 0;
			int count = Math.Min(serials.Length, gone.Length);
			for (int i = 0; i < count && n < KirbyMaxPerInhale && n < accepted.Length; i++)
			{
				uint serial = serials[i];
				if (!gone[i] || serial == 0 || Contains(alreadyPaid, serial) || Contains(accepted.Slice(0, n), serial) || Contains(serials.Slice(0, i), serial))
					continue;
				accepted[n++] = serial;
			}
			return n;
		}

		private static bool Contains(ReadOnlySpan<uint> values, uint serial)
		{
			for (int i = 0; i < values.Length; i++)
				if (values[i] == serial)
					return true;
			return false;
		}


		/// <summary>
		/// U12, "a strong hit digs it out": Melee's tumble threshold, knockback 80 (a hit that would send a standing fighter tumbling);
		/// a weaker hit only damages the buried enemy, which stays in the ground until Melee's timer.
		/// </summary>
		public const float BuryDigOutKnockback = 80f;

		public static bool DigsOut(float npcKnockback) => npcKnockback >= BuryDigOutKnockback;

		/// <summary>
		/// Review R1 (low): the copy Kirby really took from a swallow. The engine counts every copy it gave (MtbSwallowStats.copy_applied);
		/// a copy the host set but the engine refused (its hat data not loaded: Melee's rule, no new copy) is no copy, so that enemy heals.
		/// </summary>
		public static int EffectiveCopy(int copySet, uint copyAppliedBefore, uint copyAppliedAfter)
			=> copySet >= 0 && copyAppliedAfter != copyAppliedBefore ? copySet : -1;

		/// <summary>What the host does with a bury after a step.</summary>
		public enum BuryStep : byte { Wait, InGround, GiveUpAndLaunch, Out }

		/// <summary>
		/// The bury after a step. Not yet in the ground: in it now (Bury / BuryWait) = InGround; the phantom parked again (no floor under
		/// the victim in the engine's collision, or the capsule went stale) or too long falling = GiveUpAndLaunch (review R1: the bridge
		/// skipped the hit's launch for the bury, so the enemy gets that launch now); else Wait. In the ground: still = Wait; out = Out.
		/// </summary>
		public static BuryStep FollowBury(bool buried, bool inGround, bool phantomParked, uint framesWaited, uint maxFallFrames)
			=> buried ? (inGround ? BuryStep.Wait : BuryStep.Out)
			   : inGround ? BuryStep.InGround
			   : phantomParked || framesWaited > maxFallFrames ? BuryStep.GiveUpAndLaunch : BuryStep.Wait;

		/// <summary>phantoms-unlimited (MTB v2.50): the logical bury record's states (mtb.h MTB_LBURY_NO_FLOOR 6, MTB_LBURY_STALE 7).</summary>
		public const int LogicalNoFloor = 6, LogicalStale = 7;

		/// <summary>
		/// phantoms-unlimited (MTB v2.50): a logical record in v2.46's phantom terms for <see cref="FollowBury"/>: the engine gave up
		/// (no floor, a stale capsule) or dropped it (no record) = the phantom parked again. Its MotionId is the phantom's motion
		/// (294 / 295 in the ground, 296 out, 0 before or after), read through <see cref="InTheGround"/>.
		/// </summary>
		public static bool LogicalGaveUp(bool found, int state) => !found || state == LogicalNoFloor || state == LogicalStale;

		/// <summary>BuryJump's upward speed (PlCo.dat x618, u per frame): the hop of an enemy when it comes out.</summary>
		public static float BuryHopVelY => MeleeCommon.BuryHopVelY;

		/// <summary>How deep an enemy is drawn while buried: half its height (Melee's buried fighters show from the waist up).</summary>
		public const float BurySinkFraction = 0.5f;

		public static float BurySinkPx(int npcHeightPx) => MathF.Round(Math.Max(0, npcHeightPx) * BurySinkFraction);

		/// <summary>The receipt key of a swallow heal: the enemy's serial (one heal per enemy: Yoshi's "once per enemy") and its type.</summary>
		public static (uint Lo, uint Hi) HealSource(uint npcSerial, int npcType, Swallower who)
			=> (npcSerial, ((uint)(who == Swallower.Kirby ? 1 : 2) << 24) | ((uint)npcType & 0xFFFFFFu));
	}
}
