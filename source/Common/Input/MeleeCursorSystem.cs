// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;
using MeleeTerraria.Common.Systems;

namespace MeleeTerraria.Common.Input
{
	/// <summary>Temporary UI ownership without giving Terraria the fighter's gameplay controls.</summary>
	public class MeleeCursorSystem : ModSystem
	{
		public static ModKeybind ToggleCursor;
		private static bool _enabled;
		public static bool Active => _enabled && MatchModeSystem.MatchActive;

		public override void Load()
			=> ToggleCursor = KeybindLoader.RegisterKeybind(Mod, "MeleeUICursor", Keys.F8);

		public override void Unload() { ToggleCursor = null; _enabled = false; }
		public override void OnWorldUnload() => _enabled = false;
		public static void Release() => _enabled = false;

		// UpdateUI also runs while Terraria is paused; ProcessTriggers does not.
		public override void UpdateUI(GameTime gameTime)
		{
			if (!MatchModeSystem.MatchActive) { _enabled = false; return; }
			if (!Main.hasFocus || TerrariaLockout.Typing || ToggleCursor == null) return;
			bool pressed = ToggleCursor.JustPressed;
			// Existing profiles can lack newly registered defaults. Respect every assigned binding.
			if (ToggleCursor.GetAssignedKeys(InputMode.Keyboard).Count == 0)
				pressed |= Main.keyState.IsKeyDown(Keys.F8) && !Main.oldKeyState.IsKeyDown(Keys.F8);
			if (pressed) _enabled = !_enabled;
		}
	}
}
