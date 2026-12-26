// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Systems
{
	public readonly struct SmartCursorWants
	{
		public readonly bool Mouse;
		public readonly bool GamePad;

		public SmartCursorWants(bool mouse, bool gamePad)
		{
			Mouse = mouse;
			GamePad = gamePad;
		}

		public static SmartCursorWants ForcedOff => new SmartCursorWants(false, false);
	}

	/// <summary>
	/// Save Terraria's Smart Cursor wants on the first tick a fighter suppresses them, and hand them
	/// back on the tick that suppression ends (F8's interface cursor, the Terrarian, leaving the world).
	/// A later tick that is not suppressing does not write them again, so a change made after the
	/// hand-back stays. Forcing them off does not overwrite the saved wants.
	/// </summary>
	public sealed class SmartCursorRestore
	{
		public bool Held { get; private set; }
		private bool _mouse, _gamePad;

		public SmartCursorWants? Step(bool suppress, bool mouse, bool gamePad)
		{
			if (suppress)
			{
				if (!Held) // aim-once
				{
					_mouse = mouse;
					_gamePad = gamePad;
					Held = true; // aim-save
				}
				return SmartCursorWants.ForcedOff; // aim-force
			}
			if (!Held)
				return null; // aim-idle
			Held = false; // aim-handback
			return new SmartCursorWants(_mouse, _gamePad); // aim-restore
		}

		public SmartCursorWants? Release()
		{
			if (!Held)
				return null; // aim-release-empty
			Held = false;
			return new SmartCursorWants(_mouse, _gamePad); // aim-exit
		}
	}
}
