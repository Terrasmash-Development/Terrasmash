// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The pure rules of the NPC grab (task d2b-grabs, R16 / R28; docs/D2_CONTACT_SEAM_DESIGN.md sections 5-7 and 9): which enemies a
	/// fighter may grab (D04), which engine motions mean "held", "thrown" or "let go", what a requested catch became, when the
	/// phantom must be parked, how a throw launches the NPC, and the body-block geometry the host sends the engine. Terraria-free,
	/// so the private tests (tools/damage/GrabTests.cs) exercise it.
	///
	/// User decisions: D04, grabbable up to the biggest fighter Melee can grab (giant Bowser with a Super Mushroom: his
	/// hurtboxes measured 27.2 x 25.6 u, times the mushroom's 1.8 = 49 x 46 u = 171 x 161 px at 3.5 px/u); bigger enemies,
	/// bosses, minibosses and boss parts never. D06, the hold ends with Melee's own timer (the phantom's neutral pad never mashes).
	/// D11 / R29: CPU fighters and enemies never interact (the callers gate the slot before this is asked).
	/// </summary>
	public static class NpcGrabPolicy
	{
		/// <summary>D04: the biggest body a fighter grabs, in pixels (giant Bowser's hurtbox extent, docs section 7).</summary>
		public const int MaxGrabHeightPx = 161, MaxGrabWidthPx = 171;

		/// <summary>Frames a requested catch waits for the engine's answer before the host gives up (the drain runs in the next step).</summary>
		public const uint RequestFrames = 3;

		/// <summary>
		/// Row 61 (user, 2026-10-15: "mejor 1.5 segundos", the 0 % option): the phantom of a STANDARD grab wakes at 0 %, so Melee's own
		/// escape timer runs at its 0 % value (ftCo_CapturePulled.c fn_800DA8E4: percent x x368 + x358 x (x35C - handicap) + x354 +
		/// x360 x (x364 - (is_big_loser + 1)); PlCo.dat 1.6, 8, 9, 30, 15, 4; handicap 9 -> 75 frames at 0 %, 155 at 50 %).
		/// Independent of NpcReferencePercent, which U14's sleep and NpcMeleeLaunch keep using.
		/// </summary>
		public const float StandardGrabPercent = 0f;

		/// <summary>fp->x1A68 of the standard grab (ftCo_Catch.c:115, ftCommon_8007E2D0(fp, 1, ...)).</summary>
		public const uint CatchKindStandard = 1u;

		/// <summary>
		/// The percent the phantom is asked to wake with (row 61). The standard grab: <see cref="StandardGrabPercent"/>. The command grabs
		/// (Falcon's and Ganondorf's up-B 2, the Koopa Klaw 8, Mewtwo's side-B 0x40) keep the reference percent: their hold has no
		/// percent timer (the Klaw's is ftKoopa x4C) and the NPC is launched with the engine's own velocity of the phantom, which that
		/// percent sets, so their launch stays as it was.
		/// </summary>
		public static float GrabPercent(uint catchKind, float referencePercent)
			=> catchKind == CatchKindStandard ? StandardGrabPercent : Math.Clamp(referencePercent, 0f, 999f);

		/// <summary>Row 62: Melee's ItemKind (it/forward.h) of the shots a throw fires at its victim after the release (PlFx.dat /
		/// PlFc.dat FOX_BLASTER_SHOT_ITKIND 54 / 55; It_Kind_Mewtwo_ShadowBall 112).</summary>
		public const int ItemFoxLaser = 54, ItemFalcoLaser = 55, ItemMewtwoShadowBall = 112;

		/// <summary>Row 62: the longest the enemy stays on the flying phantom after a throw (a guard; the shots live far less).</summary>
		public const uint FollowThrowMaxFrames = 300;

		/// <summary>
		/// Row 62: the item kind a throw fires at its victim AFTER the release, or -1. ftCo_Throw.c: ThrowF calls ftMt_SpecialN_Shoot
		/// (Mewtwo only: five shadow balls, ftmewtwospecialn.c LaunchShadowBall); ThrowB / ThrowHi / ThrowLw call ftFx_Throw_Anim (Fox and
		/// Falco only: blaster shots, ftfoxspecialn.c). No other fighter's throw creates an item. ThrowLw is left out: its shots land
		/// while the victim is still held (ThrownLw), which the held branch already mirrors (harness: 4 hits held, 0 after the release).
		/// FighterKind = ft/forward.h.
		/// </summary>
		public static int ThrowShotKind(int fighterKind, int grabberMotion)
		{
			bool backOrUp = grabberMotion == GrabSeamNative.MotionThrowB || grabberMotion == GrabSeamNative.MotionThrowHi;
			return fighterKind switch
			{
				16 when grabberMotion == GrabSeamNative.MotionThrowF => ItemMewtwoShadowBall,
				1 when backOrUp => ItemFoxLaser,
				22 when backOrUp => ItemFalcoLaser,
				_ => -1,
			};
		}

		/// <summary>Row 62: the enemy stays on the phantom while the grabber is still in that throw or one of its shots is alive (the shots
		/// come out during the throw, after the release), never longer than <see cref="FollowThrowMaxFrames"/>.</summary>
		public static bool KeepFollowingThrow(int throwMotion, int grabberMotion, bool shotAlive, uint elapsed)
			=> elapsed < FollowThrowMaxFrames && (grabberMotion == throwMotion || shotAlive);

		/// <summary>How far from a human fighter an enemy must stand to be sent as a body (pixels; keeps the list under the engine's cap).</summary>
		public const float BodyRangePx = 480f;

		/// <summary>"The same ground": the enemy's feet within this many pixels of the fighter's feet (half a tile).</summary>
		public const float SameGroundPx = 8f;

		/// <summary>
		/// The grab kinds (fp->x1A68, MtbGrabState.CatchKind) the seam serves: the standard grab (1), Falcon's and Ganondorf's up-B (2),
		/// Bowser's Koopa Klaw (8), Mewtwo's side-B (0x40). Kirby's inhale (16, R15) and Yoshi's egg (4, U05) are not this seam's: no
		/// lease is ever opened for them, so they never freeze an enemy.
		/// </summary>
		public const uint CatchKindsServed = 1u | 2u | 8u | 0x40u;

		public enum Phase : byte { Free, Requested, Held }

		/// <summary>What a requested catch became after a step (see <see cref="RequestedOutcome"/>).</summary>
		public enum Requested : byte { Wait, Held, DroppedSameStep, Whiff }

		/// <summary>D04 by size only. A segment, a boss, a miniboss and the untouchable kinds are refused by <see cref="KindEligible"/>.</summary>
		public static bool SizeEligible(int widthPx, int heightPx) => widthPx <= MaxGrabWidthPx && heightPx <= MaxGrabHeightPx;

		/// <summary>
		/// Never a boss, a miniboss, a boss part with its own health (NpcDamageProfile.BossPart: Skeletron's hands, Prime's arms,
		/// Golem's head and fists, Plantera's tentacles, The Hungry, the Saucer's and the ship's cannons...), a shared-health
		/// segment, any worm (aiStyle Worm: heads have realLife -1), an immortal or untouchable enemy, a friend or a townsperson.
		/// </summary>
		public static bool KindEligible(bool bossOrMiniboss, bool bossPart, bool segment, bool worm, bool immortal, bool dontTakeDamage, bool friendly, bool town)
			=> !bossOrMiniboss && !bossPart && !segment && !worm && !immortal && !dontTakeDamage && !friendly && !town;

		/// <summary>A held fighter's reaction motions: the hold proper (CapturePulled / CaptureWait / CaptureDamage), the thrown states.</summary>
		public static bool IsCapturedMotion(int m)
			=> (m >= 223 && m <= 228) || (m >= GrabSeamNative.MotionThrownF && m <= GrabSeamNative.MotionThrownLw) || m == 275
			   || (m >= 278 && m <= 287) || m == 303 || m == 304;

		/// <summary>
		/// The grabber's own motions of a standard hold (ft/kinds/ftCommon: CatchPull 213, CatchDashPull 215, CatchWait 216, CatchAttack
		/// 217, ThrowF..Lw 219..222): "holds a victim" when the seam cannot say (an older DLL), for the grab-only rule of the bridge.
		/// </summary>
		public static bool HoldsByMotion(int m)
			=> m == 213 || m == 215 || m == GrabSeamNative.MotionCatchWait || m == GrabSeamNative.MotionCatchAttack
			   || (m >= GrabSeamNative.MotionThrowF && m <= GrabSeamNative.MotionThrowLw);

		/// <summary>The engine launched the victim: a damage motion (DamageHi1..DamageFlyRoll, DamageFall) or a knockback velocity.</summary>
		public static bool IsThrown(int motion, float kbVelX, float kbVelY)
			=> (motion >= GrabSeamNative.MotionDamageHi1 && motion <= GrabSeamNative.MotionDamageFlyRoll) || motion == GrabSeamNative.MotionDamageFall
			   || kbVelX != 0f || kbVelY != 0f;

		/// <summary>The grabber is in one of the four standard throws (ftCo_Throw.c): its xDF4[0] is the throw's own ThrowData.</summary>
		public static bool IsStandardThrow(int grabberMotion) => grabberMotion >= GrabSeamNative.MotionThrowF && grabberMotion <= GrabSeamNative.MotionThrowLw;

		/// <summary>
		/// Which way the thrown enemy goes: the sign of the engine's own launch velocity of the victim (ftCo_Damage: away from the
		/// thrower's body, a back throw after the turn), or the thrower's facing when the launch is vertical.
		/// </summary>
		public static int ThrowDirection(float kbVelX, float throwerFacing)
			=> kbVelX > 1e-4f ? 1 : kbVelX < -1e-4f ? -1 : (throwerFacing < 0f ? -1 : 1);

		/// <summary>
		/// A requested catch after a step. Held: the phantom hangs from the grabber (the holder's link both ways). Whiff: the engine never
		/// took it within <see cref="RequestFrames"/> (the phantom stayed parked), or ANOTHER slot holds the phantom (two local humans
		/// asked in the same step: the first one's hold is legitimate and is never parked, review R2). DroppedSameStep: the engine woke
		/// the phantom for this grabber but the hold is already over (a hit on the grabber in the same step dropped it: ftCo_800DD168):
		/// nobody holds it and it is not parked, so it must be parked at once (after the NPC gets what the engine did to it). Wait: not yet.
		/// </summary>
		public static Requested RequestedOutcome(bool phantomHeld, bool phantomPartnerIsGrabber, bool grabberGrabbing, bool grabberPartnerIsPhantom,
		                                         bool phantomParked, uint framesWaited)
		{
			if (phantomHeld && phantomPartnerIsGrabber && grabberGrabbing && grabberPartnerIsPhantom)
				return Requested.Held;
			if (phantomHeld)
				return Requested.Whiff;   // another slot's hold: theirs, never parked by this lease
			if (!phantomParked)
				return Requested.DroppedSameStep;
			return framesWaited > RequestFrames ? Requested.Whiff : Requested.Wait;
		}

		/// <summary>
		/// The watchdog's rule (every step, after the leases): a phantom that exists, is awake and belongs to no lease must be parked
		/// (force), whatever left it like that (a hold dropped by a hit, a grabber KO'd or replaced, a lease ended for any reason).
		/// </summary>
		public static bool ShouldPark(bool phantomExists, bool phantomParked, bool anyLeaseActive) => phantomExists && !phantomParked && !anyLeaseActive;

		/// <summary>
		/// The percent the phantom wakes with (mtb_grab.c wake_at): the one the host asked for (the enemy's reference percent), except
		/// under Melee's stamina rules, where it wakes at 0 % (a percent at or past the start HP would be a stamina death). The hold's
		/// percent deltas (pummels, the release, a hold dropped in the same step) are measured from this value (review R3).
		/// </summary>
		public static float WakePercent(float requested, bool staminaRules) => staminaRules ? 0f : requested;

		/// <summary>What the host launches the NPC with (through NpcMeleeLaunch, the normal launch path).</summary>
		public readonly struct ThrowLaunch
		{
			/// <summary>True: Melee's ThrowData (damage, angle, bkb, kbg, setkb) with the direction; false: the engine's own velocity of the victim.</summary>
			public readonly bool FromThrowData;
			public readonly float Damage;
			public readonly int Angle;
			public readonly float BaseKb, KbGrowth, SetKb;
			public readonly int Direction;
			public readonly float VelX, VelY;
			public ThrowLaunch(float damage, int angle, float bkb, float kbg, float setKb, int direction)
			{
				FromThrowData = true; Damage = damage; Angle = angle; BaseKb = bkb; KbGrowth = kbg; SetKb = setKb; Direction = direction; VelX = VelY = 0f;
			}
			public ThrowLaunch(float velX, float velY)
			{
				FromThrowData = false; Damage = 0f; Angle = 0; BaseKb = KbGrowth = SetKb = 0f; Direction = velX < 0f ? -1 : 1; VelX = velX; VelY = velY;
			}
		}

		/// <summary>
		/// The launch of a thrown NPC. A standard throw uses the thrower's ThrowData (the throw's own hit, ftCo_800DDDE4 launches the
		/// victim with xDF4[0]) in the direction the engine launched the phantom; a command grab (Falcon's / Ganondorf's up-B, Bowser's
		/// Koopa Klaw, Mewtwo's side-B) has no ThrowData, so the engine's own knockback velocity of the victim stands in.
		/// </summary>
		public static ThrowLaunch LaunchOf(in MtbGrabState grabber, in MtbGrabState phantom)
		{
			if (IsStandardThrow(grabber.MotionId) && grabber.ThrowDamage > 0f)
				return new ThrowLaunch(grabber.ThrowDamage, grabber.ThrowAngle, grabber.ThrowBkb, grabber.ThrowKbg, grabber.ThrowSetKb,
					ThrowDirection(phantom.KbVelX, grabber.Facing));
			return new ThrowLaunch(phantom.KbVelX, phantom.KbVelY);
		}

		/// <summary>The element the NPC gets with a hit on the phantom: a standard throw's own (xDF4[0].element) at the release, else the
		/// grab-only capsule that landed (the pummel, a command grab's hit), else none (0 = HitElement_Normal).</summary>
		public static uint ElementOf(bool released, bool standardThrow, uint throwElement, uint capsuleElement)
			=> released && standardThrow ? throwElement : capsuleElement;

		/// <summary>Where the held enemy stands: its feet on the phantom's feet (Melee holds the victim by its hip at the hand; the host keeps the sprite upright).</summary>
		public static (float X, float Y) HeldFeet(float phantomPxX, float phantomPxY) => (phantomPxX, phantomPxY);

		/// <summary>An enemy pushed by the engine's body block moves the opposite way of the fighters' nudge (summed), in pixels.</summary>
		public static float BodyShiftPx(float push) => -push * MeleeUnits.ToPixels;

		/// <summary>
		/// A body the engine pushes against: grounded when the enemy stands still vertically on the ground of a grounded human fighter
		/// (feet within <see cref="SameGroundPx"/>) and within <see cref="BodyRangePx"/> of it.
		/// </summary>
		public static bool BodyEligible(float npcVelY, float npcFeetY, float npcCenterX, float fighterFeetY, float fighterX, bool fighterGrounded)
			=> fighterGrounded && npcVelY == 0f && Math.Abs(npcFeetY - fighterFeetY) <= SameGroundPx && Math.Abs(npcCenterX - fighterX) <= BodyRangePx;

		/// <summary>The body the engine gets, in Melee units (x centre, half width, feet).</summary>
		public static MtbBody Body(int index, uint gen, float centreUnitsX, float feetUnitsY, int widthPx, int heightPx) => new MtbBody
		{
			Index = index, Gen = gen, X = centreUnitsX, HalfWidth = widthPx * 0.5f / MeleeUnits.ToPixels, Y = feetUnitsY,
			Height = heightPx / MeleeUnits.ToPixels, Flags = GrabSeamNative.BodyGrounded, Push = 0f,
		};
	}
}
