// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Moves;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Turns Terraria's controls into Melee's defensive options.
	///
	/// Melee's layout has a shoulder for shield and Z for grab. Terraria has neither
	/// spare, so the mapping reuses the one button a Smash player already associates
	/// with shielding -- and keeps every option reachable from it, the same way Melee
	/// does: shield alone, shield plus a direction is a roll, shield plus down is a spot
	/// dodge, shield in the air is an air dodge, shield plus attack is a grab.
	///
	/// So the combinations are Melee's; only the physical button differs, and that is
	/// listed in PARITY.md.
	///
	///   shield            hold Down + Use Tile        (the same chord that L-cancels)
	///   roll              shield + left or right
	///   spot dodge        shield + down
	///   air dodge         shield while airborne
	///   grab              shield + attack
	///   crouch            down, on the ground, alone
	///   tech              shield within 20 frames of hitting the ground in hitstun
	/// </summary>
	public static class DefenseInput
	{
		/// <summary>Frames before touchdown in which a shield press techs.</summary>
		public const int TechWindow = 20;

		/// <summary>
		/// Shielding, which in Melee is simply the shoulder being past its threshold.
		/// It is its own button now rather than a chord borrowed from Terraria.
		/// </summary>
		public static bool ShieldHeld(Input.MeleeInputState input)
			=> input.Trigger >= MeleeCommon.ShieldPressThreshold
			   || input.IsHeld(Input.PadButton.LR);

		/// <summary>
		/// Picks the defensive option from the stick, exactly as Melee does: the shield
		/// button is one button and the stick decides which of the five it becomes.
		/// Returns null when nothing should start.
		/// </summary>
		public static string Pick(Input.MeleeInputState input, bool grounded, bool attackPressed)
		{
			// Shield plus attack is a grab, and Z already presses both.
			if (attackPressed)
				return "Grab";

			if (!grounded)
				return "AirDodge";

			float ax = Math.Abs(input.X);
			if (ax >= MeleeCommon.RollThreshold && ax > Math.Abs(input.Y))
				return input.X > 0f ? "RollForward" : "RollBack";

			// Down is what asks for a spot dodge. Returning it as the fallback made
			// simply holding shield roll into a dodge every time -- the trace caught it:
			// the shield beat spent 47 of its 50 frames in SpotDodge.
			if (input.Y <= -MeleeCommon.CrouchThreshold)
				return "SpotDodge";

			return null;      // plain shield
		}

		/// <summary>Which roll the stick means, given which way the fighter faces.</summary>
		public static string ResolveRoll(string name, float stickX, int facing)
		{
			if (name != "RollForward" && name != "RollBack")
				return name;
			bool forward = Math.Sign(stickX) == facing;
			return forward ? "RollForward" : "RollBack";
		}

		/// <summary>Which tech the situation calls for.</summary>
		public static string PickTech(Vector2 stick, bool ceiling, bool wall)
		{
			if (ceiling) return "TechCeiling";
			if (wall) return "TechWall";
			if (Math.Abs(stick.X) > 0.3f)
				return stick.X > 0f ? "TechForward" : "TechBack";
			return "TechInPlace";
		}
	}
}
