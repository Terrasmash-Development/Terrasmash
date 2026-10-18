using System;
using System.Reflection;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Finds the gitignored *.g.cs tables Setup writes next to the stubs. No compile-time reference
	/// to those classes, so the mod still builds when they are absent.
	/// </summary>
	internal static class GeneratedTables
	{
		public static bool FallbackReady = true;
		static string _log;

		public static void Missing(string which)
		{
			FallbackReady = false;
			if (_log == null)
				_log = "C# fallback engine disabled: generated fighter tables are missing (" + which + "). run Setup-Terrasmash.bat";
		}

		/// <summary>The one fallback line, or null if it was already taken or the tables are present.</summary>
		public static string ConsumeLog()
		{
			string line = _log;
			_log = null;
			return line;
		}

		public static Type Find(string fullName)
		{
			Type here = typeof(GeneratedTables).Assembly.GetType(fullName, false);
			if (here != null)
				return here;
			foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
			{
				Type t = asm.GetType(fullName, false);
				if (t != null)
					return t;
			}
			return null;
		}

		/// <summary>Touch a real emitted field, then say whether the common table loaded. Prints a SKIP line when it did not.</summary>
		public static bool TablesPresent(string label)
		{
			_ = MeleeCommon.WeightScale;
			if (FallbackReady)
				return true;
			Console.WriteLine("SKIP " + label + ": generated fighter tables are absent. TEST SKIP");
			return false;
		}
	}

	/// <summary>
	/// ftCommonData. The numbers live in the generated common table (tools/gen_common.py). Until that file
	/// exists every value is 0 and <see cref="GeneratedTables.FallbackReady"/> is false.
	/// </summary>
	public static class MeleeCommon
	{
		static readonly Type _type;

		static MeleeCommon()
		{
			_type = GeneratedTables.Find("MeleeTerraria.Common.Combat.MeleeCommonData");
			if (_type == null)
				GeneratedTables.Missing("MeleeCommon");
		}

		static object Raw(string name)
		{
			FieldInfo field = _type?.GetField(name);
			return field == null ? null : field.GetRawConstantValue();
		}

		static float F(string name) => Raw(name) is float value ? value : 0f;
		static int I(string name) => Raw(name) is int value ? value : 0;

		public static float AirDodgeSpeed => F("AirDodgeSpeed");
		public static float BuryHopVelY => F("BuryHopVelY");

		public static float StickDeadzoneX => F("StickDeadzoneX");
		public static float StickDeadzoneY => F("StickDeadzoneY");
		public static float SmashDeadzoneX => F("SmashDeadzoneX");
		public static float SmashDeadzoneY => F("SmashDeadzoneY");
		public static float AnalogShoulderDeadzone => F("AnalogShoulderDeadzone");
		public static float ZPressAnalogValue => F("ZPressAnalogValue");
		public static float ShieldPressThreshold => F("ShieldPressThreshold");
		public static int ButtonAgeLimit => I("ButtonAgeLimit");
		public static float StickVerticalAngle => F("StickVerticalAngle");
		public static float WalkStickThreshold => F("WalkStickThreshold");
		public static float TurnStickThreshold => F("TurnStickThreshold");
		public static float DashSmashStickThreshold => F("DashSmashStickThreshold");
		public static int DashSmashWindow => I("DashSmashWindow");
		public static float DashSmashFrames => F("DashSmashFrames");
		public static float DashRollFrames => F("DashRollFrames");
		public static float DashCancelFrames => F("DashCancelFrames");
		public static float FastFallThreshold => F("FastFallThreshold");
		public static int FastFallWindow => I("FastFallWindow");
		public static float CrouchThreshold => F("CrouchThreshold");
		public static float ForwardTiltThresholdX => F("ForwardTiltThresholdX");
		public static float UpTiltThresholdY => F("UpTiltThresholdY");
		public static float DownTiltThresholdY => F("DownTiltThresholdY");
		public static float UpSmashThresholdY => F("UpSmashThresholdY");
		public static float UpSmashWindow => F("UpSmashWindow");
		public static float DownSmashThresholdY => F("DownSmashThresholdY");
		public static float DownSmashWindow => F("DownSmashWindow");
		public static float AerialNeutralGateX => F("AerialNeutralGateX");
		public static float AerialNeutralGateY => F("AerialNeutralGateY");
		public static int LCancelWindow => I("LCancelWindow");
		public static float LCancelDivisor => F("LCancelDivisor");
		public static float WeightScale => F("WeightScale");
		public static float WeightOne => F("WeightOne");
		public static float KnockbackMin => F("KnockbackMin");
		public static float KnockbackCap => F("KnockbackCap");
		public static float PercentCoef => F("PercentCoef");
		public static float ProductCoef => F("ProductCoef");
		public static float SetKnockbackPercent => F("SetKnockbackPercent");
		public static float WeightCoef => F("WeightCoef");
		public static float KnockbackBias => F("KnockbackBias");
		public static float CrouchCancelMultiplier => F("CrouchCancelMultiplier");
		public static float MaxDIDegrees => F("MaxDIDegrees");
		public static float HitlagExitShieldKnockbackScale => F("HitlagExitShieldKnockbackScale");
		public static float WallBounceThreshold => F("WallBounceThreshold");
		public static float WallBounceMultiplier => F("WallBounceMultiplier");
		public static float ThrownHitboxMinSpeed => F("ThrownHitboxMinSpeed");
		public static float SpecialSideThreshold => F("SpecialSideThreshold");
		public static float SpecialUpDownThreshold => F("SpecialUpDownThreshold");
		public static float SpecialSReverseThreshold => F("SpecialSReverseThreshold");
		public static int SpecialNReverseWindow => I("SpecialNReverseWindow");
		public static float ShieldHealth => F("ShieldHealth");
		public static float ShieldHoldDecay => F("ShieldHoldDecay");
		public static float ShieldRegenPerFrame => F("ShieldRegenPerFrame");
		public static float ShieldHealthOnBreak => F("ShieldHealthOnBreak");
		public static float ShieldDamageMultiplier => F("ShieldDamageMultiplier");
		public static float ShieldGuardFlatDrain => F("ShieldGuardFlatDrain");
		public static int PowershieldWindow => I("PowershieldWindow");
		public static float ShieldHitReductionLight => F("ShieldHitReductionLight");
		public static float ShieldHitReductionHard => F("ShieldHitReductionHard");
		public static float ShieldHoldScaleLight => F("ShieldHoldScaleLight");
		public static float ShieldHoldScaleHard => F("ShieldHoldScaleHard");
		public static float RollThreshold => F("RollThreshold");
		public static int RollWindow => I("RollWindow");
		public static float SdiMinStickMagnitude => F("SdiMinStickMagnitude");
		public static int SdiStickWindow => I("SdiStickWindow");
		public static float SdiPositionScale => F("SdiPositionScale");
		public static float AsdiScale => F("AsdiScale");
		public static int StaminaPercentAlive => I("StaminaPercentAlive");
		public static int StaminaPercentDead => I("StaminaPercentDead");
		public static float ShieldDecayPerFrame => F("ShieldDecayPerFrame");

		[System.Obsolete("+0x098 is the forward-tilt X threshold (ftCo_AttackS3), not a walk threshold; the walk threshold is WalkStickThreshold. See docs/CONSTANTS.md, pending.")]
		public static float WalkThreshold => F("WalkThreshold");
	}
}
