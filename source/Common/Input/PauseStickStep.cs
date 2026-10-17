// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// Left stick to one pause-menu step, without Terraria's cone. Pure: no Terraria, FNA or XNA types, so a test
	/// project can compile this file alone.
	///
	/// Coordinates are already Terraria's <c>GamepadThumbstickLeft</c>: +Y is down, and the profile's invert was applied
	/// when the stick was stored (PlayerInput.cs:832, multiply by (1, -1) then by ToDirectionInt(invert) * -1).
	/// GamePadInput emits a vertical thumbstick button only when the normalised stick clears a cone of 0.6 (0.4 in
	/// gamepad-UI mode) and the raw axis beats the profile dead zone (PlayerInput.cs:844-847 and 878-882). A stick that
	/// is merely more vertical than horizontal never becomes Down, and the same tilt becomes Left or Right.
	/// The navigator travels only when that component is exactly -1 or +1 (UILinkPointNavigator.cs:250-257).
	///
	/// Decide replaces the cone: vertical wins when |Y| &gt;= |X| and |Y| is strictly past the dead zone (the same
	/// <c>&gt;</c> as the <c>ble.un</c> on LeftThumbstickDeadzoneY). A stick that is more horizontal than vertical is
	/// not a step, so the caller leaves Terraria's Left/Right alone and the sliders still move.
	/// </summary>
	public static class PauseStickStep
	{
		public readonly struct Decision
		{
			public readonly bool Up;
			public readonly bool Down;

			/// <summary>This frame's Left and Right came from the same tilt and must not change column.</summary>
			public readonly bool ClearHorizontal;

			public bool Vertical => Up || Down;

			public Decision(bool up, bool down)
			{
				Up = up;
				Down = down;
				ClearHorizontal = up || down;
			}
		}

		/// <param name="x">Stick X in Terraria space (right positive).</param>
		/// <param name="y">Stick Y in Terraria space (down positive).</param>
		/// <param name="deadzoneY">The active profile's LeftThumbstickDeadzoneY.</param>
		public static Decision Decide(float x, float y, float deadzoneY)
		{
			if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(deadzoneY))
				return default;
			float ax = MathF.Abs(x);
			float ay = MathF.Abs(y);
			// |Y| >= |X|: equal counts as vertical, so a 45 degree push still steps. |X| > |Y|: not our step.
			if (ay < ax || ay <= deadzoneY)
				return default;
			if (y > 0f)
				return new Decision(up: false, down: true);
			if (y < 0f)
				return new Decision(up: true, down: false);
			return default;
		}
	}
}
