// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// action_state (fp->motion_id, the ID Slippi records) -> name of the sprite sheet to draw.
	///
	/// Source of the names: the decomp's enums, transcribed in order --
	///   0..340   ftCommon_MotionState (ftCo_MS_*), ~/melee-pc/src/melee/ft/kinds/ftCommon/forward.h
	///   341..350 Mario's own states (ftMr_MS_*, starting at ftCo_MS_Count), .../ft/kinds/ftMario/forward.h
	/// Checked against real Melee: the .slp of the jumps records 14 Wait, 24 KneeBend, 25 JumpF and
	/// 42 Landing, and mtb_create_fighter leaves 322 Entry (ENGINE_API.md).
	///
	/// The sheet names are the figatree animation names of PlMr*.dat that tools/render_sheets.py
	/// rendered (Common/Fighters/MarioClips.cs). Most motion states share their animation's name; the
	/// rest go through <see cref="Substitutes"/>, which follows the substitutions the C# engine already
	/// makes in MeleeAnimMap (Dash -> Run, jumpsquat -> Squat). Those are drawing substitutions only:
	/// the engine still runs the real state.
	///
	/// Terraria-free: tools/engine_bench tests it.
	/// </summary>
	public static class EngineActionClips
	{
		public static readonly string[] MotionNames =
		{
			// 0
			"DeadDown", "DeadLeft", "DeadRight", "DeadUp", "DeadUpStar", "DeadUpStarIce", "DeadUpFall",
			"DeadUpFallHitCamera", "DeadUpFallHitCameraFlat", "DeadUpFallIce", "DeadUpFallHitCameraIce",
			// 11
			"Sleep", "Rebirth", "RebirthWait", "Wait", "WalkSlow", "WalkMiddle", "WalkFast", "Turn", "TurnRun",
			// 20
			"Dash", "Run", "RunDirect", "RunBrake", "KneeBend", "JumpF", "JumpB", "JumpAerialF", "JumpAerialB",
			// 29
			"Fall", "FallF", "FallB", "FallAerial", "FallAerialF", "FallAerialB", "FallSpecial", "FallSpecialF",
			"FallSpecialB", "DamageFall",
			// 39
			"Squat", "SquatWait", "SquatRv", "Landing", "LandingFallSpecial",
			// 44
			"Attack11", "Attack12", "Attack13", "Attack100Start", "Attack100Loop", "Attack100End", "AttackDash",
			// 51
			"AttackS3Hi", "AttackS3HiS", "AttackS3S", "AttackS3LwS", "AttackS3Lw", "AttackHi3", "AttackLw3",
			// 58
			"AttackS4Hi", "AttackS4HiS", "AttackS4S", "AttackS4LwS", "AttackS4Lw", "AttackHi4", "AttackLw4",
			// 65
			"AttackAirN", "AttackAirF", "AttackAirB", "AttackAirHi", "AttackAirLw",
			// 70
			"LandingAirN", "LandingAirF", "LandingAirB", "LandingAirHi", "LandingAirLw",
			// 75
			"DamageHi1", "DamageHi2", "DamageHi3", "DamageN1", "DamageN2", "DamageN3", "DamageLw1", "DamageLw2",
			"DamageLw3", "DamageAir1", "DamageAir2", "DamageAir3",
			// 87
			"DamageFlyHi", "DamageFlyN", "DamageFlyLw", "DamageFlyTop", "DamageFlyRoll",
			// 92
			"LightGet", "HeavyGet", "LightThrowF", "LightThrowB", "LightThrowHi", "LightThrowLw", "LightThrowDash",
			"LightThrowDrop", "LightThrowAirF", "LightThrowAirB", "LightThrowAirHi", "LightThrowAirLw",
			// 104
			"HeavyThrowF", "HeavyThrowB", "HeavyThrowHi", "HeavyThrowLw", "LightThrowF4", "LightThrowB4",
			"LightThrowHi4", "LightThrowLw4", "LightThrowAirF4", "LightThrowAirB4", "LightThrowAirHi4",
			"LightThrowAirLw4", "HeavyThrowF4", "HeavyThrowB4", "HeavyThrowHi4", "HeavyThrowLw4",
			// 120
			"SwordSwing1", "SwordSwing3", "SwordSwing4", "SwordSwingDash", "BatSwing1", "BatSwing3", "BatSwing4",
			"BatSwingDash", "ParasolSwing1", "ParasolSwing3", "ParasolSwing4", "ParasolSwingDash",
			"HarisenSwing1", "HarisenSwing3", "HarisenSwing4", "HarisenSwingDash", "StarRodSwing1",
			"StarRodSwing3", "StarRodSwing4", "StarRodSwingDash", "LipstickSwing1", "LipstickSwing3",
			"LipstickSwing4", "LipstickSwingDash",
			// 144
			"ItemParasolOpen", "ItemParasolFall", "ItemParasolFallSpecial", "ItemParasolDamageFall",
			"LGunShoot", "LGunShootAir", "LGunShootEmpty", "LGunShootAirEmpty", "FireFlowerShoot",
			"FireFlowerShootAir", "ItemScrew", "ItemScrewAir", "DamageScrew", "DamageScrewAir",
			// 158
			"ItemScopeStart", "ItemScopeRapid", "ItemScopeFire", "ItemScopeEnd", "ItemScopeAirStart",
			"ItemScopeAirRapid", "ItemScopeAirFire", "ItemScopeAirEnd", "ItemScopeStartEmpty",
			"ItemScopeRapidEmpty", "ItemScopeFireEmpty", "ItemScopeEndEmpty", "ItemScopeAirStartEmpty",
			"ItemScopeAirRapidEmpty", "ItemScopeAirFireEmpty", "ItemScopeAirEndEmpty",
			// 174
			"LiftWait", "LiftWalk1", "LiftWalk2", "LiftTurn", "GuardOn", "Guard", "GuardOff", "GuardSetOff",
			"GuardReflect",
			// 183
			"DownBoundU", "DownWaitU", "DownDamageU", "DownStandU", "DownAttackU", "DownFowardU", "DownBackU",
			"DownSpotU", "DownBoundD", "DownWaitD", "DownDamageD", "DownStandD", "DownAttackD", "DownFowardD",
			"DownBackD", "DownSpotD",
			// 199
			"Passive", "PassiveStandF", "PassiveStandB", "PassiveWall", "PassiveWallJump", "PassiveCeil",
			// 205
			"ShieldBreakFly", "ShieldBreakFall", "ShieldBreakDownU", "ShieldBreakDownD", "ShieldBreakStandU",
			"ShieldBreakStandD", "Furafura",
			// 212
			"Catch", "CatchPull", "CatchDash", "CatchDashPull", "CatchWait", "CatchAttack", "CatchCut",
			"ThrowF", "ThrowB", "ThrowHi", "ThrowLw",
			// 223
			"CapturePulledHi", "CaptureWaitHi", "CaptureDamageHi", "CapturePulledLw", "CaptureWaitLw",
			"CaptureDamageLw", "CaptureCut", "CaptureJump", "CaptureNeck", "CaptureFoot",
			// 233
			"EscapeF", "EscapeB", "EscapeN", "EscapeAir", "ReboundStop", "Rebound",
			// 239
			"ThrownF", "ThrownB", "ThrownHi", "ThrownLw", "ThrownlwWomen", "Pass", "Ottotto", "OttottoWait",
			// 247
			"FlyReflectWall", "FlyReflectCeil", "StopWall", "StopCeil", "MissFoot",
			// 252
			"CliffCatch", "CliffWait", "CliffClimbSlow", "CliffClimbQuick", "CliffAttackSlow",
			"CliffAttackQuick", "CliffEscapeSlow", "CliffEscapeQuick", "CliffJumpSlow1", "CliffJumpSlow2",
			"CliffJumpQuick1", "CliffJumpQuick2",
			// 264
			"AppealSR", "AppealSL", "ShoulderedWait", "ShoulderedWalkSlow", "ShoulderedWalkMiddle",
			"ShoulderedWalkFast", "ShoulderedTurn",
			// 271
			"ThrownFF", "ThrownFB", "ThrownFHi", "ThrownFLw", "CaptureCaptain", "CaptureYoshi", "YoshiEgg",
			"CaptureKoopa", "CaptureDamageKoopa", "CaptureWaitKoopa", "ThrownKoopaF", "ThrownKoopaB",
			"CaptureKoopaAir", "CaptureDamageKoopaAir", "CaptureWaitKoopaAir", "ThrownKoopaAirF",
			"ThrownKoopaAirB", "CaptureKirby", "CaptureWaitKirby", "ThrownKirbyStar", "ThrownCopyStar",
			"ThrownKirby", "BarrelWait",
			// 294
			"Bury", "BuryWait", "BuryJump", "DamageSong", "DamageSongWait", "DamageSongRv", "DamageBind",
			"CaptureMewtwo", "CaptureMewtwoAir", "ThrownMewtwo", "ThrownMewtwoAir", "WarpStarJump",
			"WarpStarFall",
			// 307
			"HammerWait", "HammerWalk", "HammerTurn", "HammerKneeBend", "HammerFall", "HammerJump",
			"HammerLanding", "KinokoGiantStart", "KinokoGiantStartAir", "KinokoGiantEnd", "KinokoGiantEndAir",
			"KinokoSmallStart", "KinokoSmallStartAir", "KinokoSmallEnd", "KinokoSmallEndAir",
			// 322
			"Entry", "EntryStart", "EntryEnd", "DamageIce", "DamageIceJump", "CaptureMasterHand",
			"CaptureDamageMasterHand", "CaptureWaitMasterHand", "ThrownMasterHand", "CaptureKirbyYoshi",
			"KirbyYoshiEgg", "CaptureLeadead", "CaptureLikelike", "DownReflect", "CaptureCrazyHand",
			"CaptureDamageCrazyHand", "CaptureWaitCrazyHand", "ThrownCrazyHand", "Barrel",
			// 341: ftCo_MS_Count, where Mario's own states begin
			"Mario.AppealSR", "Mario.AppealSL", "SpecialN", "SpecialAirN", "SpecialS", "SpecialAirS",
			"SpecialHi", "SpecialAirHi", "SpecialLw", "SpecialAirLw",
		};

		public const int CommonCount = 341;   // ftCo_MS_Count

		/// <summary>States whose animation has a different name, or was not rendered: what to draw instead.</summary>
		public static readonly Dictionary<string, string> Substitutes = new()
		{
			{ "Wait", "Wait1" },
			{ "Dash", "Run" },                 // as MeleeAnimMap: MoveState.Dash -> Run
			{ "RunDirect", "Run" },
			{ "KneeBend", "Squat" },           // as MeleeAnimMap.JumpSquat
			{ "FallF", "Fall" }, { "FallB", "Fall" },
			{ "FallAerialF", "FallAerial" }, { "FallAerialB", "FallAerial" },
			{ "FallSpecialF", "FallSpecial" }, { "FallSpecialB", "FallSpecial" },
			{ "LandingFallSpecial", "Landing" },
			{ "AttackS3Hi", "AttackS3S" }, { "AttackS3HiS", "AttackS3S" },
			{ "AttackS3LwS", "AttackS3S" }, { "AttackS3Lw", "AttackS3S" },
			{ "AttackS4Hi", "AttackS4S" }, { "AttackS4HiS", "AttackS4S" },
			{ "AttackS4LwS", "AttackS4S" }, { "AttackS4Lw", "AttackS4S" },
			{ "DamageHi2", "DamageHi1" }, { "DamageHi3", "DamageHi1" },
			{ "DamageLw2", "DamageLw1" }, { "DamageLw3", "DamageLw1" },
			{ "DamageAir2", "DamageAir1" }, { "DamageAir3", "DamageAir1" },
			{ "GuardSetOff", "Guard" }, { "GuardReflect", "Guard" },
			{ "CatchPull", "Catch" }, { "CatchDashPull", "CatchDash" },
			{ "SpecialAirN", "SpecialN" }, { "SpecialAirS", "SpecialS" },
			{ "SpecialAirHi", "SpecialHi" }, { "SpecialAirLw", "SpecialLw" },
		};

		public static string MotionName(int actionState)
			=> actionState >= 0 && actionState < MotionNames.Length ? MotionNames[actionState] : null;

		/// <summary>
		/// The sheet to draw for an action state. hasClip says which sheets exist for this fighter;
		/// a state with no sheet at all falls back to Fall in the air and Wait1 on the ground.
		/// The second value says whether the name came from a substitution.
		/// </summary>
		public static (string Clip, bool Substituted) ClipFor(int actionState, bool airborne, Func<string, bool> hasClip)
		{
			string name = MotionName(actionState);
			if (name != null && hasClip(name))
				return (name, false);
			if (name != null && Substitutes.TryGetValue(name, out string sub) && hasClip(sub))
				return (sub, true);
			string fallback = airborne ? "Fall" : "Wait1";
			return hasClip(fallback) ? (fallback, true) : (null, true);
		}
	}
}
