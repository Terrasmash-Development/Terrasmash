// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	/// <summary>Origin and click switches for one GameCube controller connection.</summary>
	internal sealed class GameCubeUsbPad
	{
		private bool _centered;
		private float _x, _y, _cx, _cy;

		internal static bool IsMayflashPc(int vendor, int product)
			=> vendor == 0x0079 && product is 0x1843 or 0x1844;

		internal static bool IsMayflashGameCube(int vendor, int product)
			=> IsMayflashPc(vendor, product) || vendor == 0x0079 && product == 0x1846;

		internal const int MayflashLeftClick = 4, MayflashRightClick = 5;

		public void Apply(ref GamepadSample sample, bool leftClick, bool rightClick)
		{
			if (!_centered)
			{
				_x = Rest(sample.LeftX);
				_y = Rest(sample.LeftY);
				_cx = Rest(sample.RightX);
				_cy = Rest(sample.RightY);
				_centered = true;
			}
			sample.LeftX = Units(sample.LeftX, _x);
			sample.LeftY = Units(sample.LeftY, _y);
			sample.RightX = Units(sample.RightX, _cx);
			sample.RightY = Units(sample.RightY, _cy);
			sample.GameCubeStickUnits = true;
			sample.HasTriggerSwitches = true;
			sample.LeftTriggerSwitch = leftClick;
			sample.RightTriggerSwitch = rightClick;
		}

		/// <summary>A stick held during the first reading is not its rest position: real ones rest within a few units of the middle.</summary>
		private static float Rest(float axis) => MathF.Abs(axis) <= 0.25f ? axis : 0f;

		private static float Units(float axis, float center)
			=> Math.Clamp(MathF.Round((axis - center) * 128f), -80f, 80f) / 80f;
	}
}
