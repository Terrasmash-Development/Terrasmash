// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.Systems
{
	/// <summary>
	/// Esc opens the game's own settings menu (IngameOptions, the "Settings" page of the inventory) while the player is a
	/// Melee fighter, the way Start pauses a Melee match. D-user-lockout-now.
	///
	/// Terraria's Inventory key (Esc) normally opens the inventory, which the match closes the next frame
	/// (MatchModeSystem), so Esc did nothing. Now:
	///  - Esc (keyboard) with nothing else open: IngameOptions.Open(). In single player the menu pauses the game
	///    (Main.CanPauseGame), so the engine does not step while it is open.
	///  - Esc again, or the menu's own "Close Menu": Terraria closes it (Main.DoUpdate_WhilePaused -> Player.ToggleInv ->
	///    IngameOptions.Close). IngameOptions.Close() reopens the inventory (Main.playerInventory = true); UpdateAutopause
	///    and TerrariaLockoutPlayer.PostUpdate close it again at once, so the match carries on with or without the
	///    "Autopause" setting.
	///  - The controller's Inventory button (Y, or B in some layouts) is a Melee button (X/Y jump, B special): swallowed,
	///    it opens nothing. The controller's Start (Terraria's full-map button) opens the menu instead, and closes it
	///    again while it is open. With "Direct Controller Input" on, Terraria reads no controller during a match
	///    (GamepadCapture, agent w1-multiplayer); Start reaches the MapFull trigger only because
	///    GamepadCapture.ForwardStart writes it there. With the menu open the capture is off and Terraria reads Start
	///    itself.
	///  - While another window is open (the full map, an NPC chat, a sign, the inventory, the menu itself...) Esc keeps
	///    its vanilla job of closing it. While typing in the chat, Terraria's chat handles Esc.
	///  - While the Melee select screen is up, and after it closes until Esc and Start have both been let go, neither
	///    opens the menu: the Start that starts the match is not a pause.
	/// With the engine switched off (or Melee mode off) nothing here runs and Esc is Terraria's again.
	/// </summary>
	public class SmashPauseMenuPlayer : ModPlayer
	{
		/// <summary>
		/// The Melee select screen (Common/UI/Css, CssMatchStart.ScreenOpen) was open on some frame and the keys that open
		/// this menu have not all been let go since. The Start (or Esc) that starts the match on that screen is still held
		/// on the frame the screen closes, and GamepadCapture.ForwardStart turns that Start into a fresh MapFull press: the
		/// match would begin with Terraria's settings on screen (VERIFY_css_impl.md B1). Until Start and Esc are both up,
		/// neither opens the menu. Set by <see cref="SmashPauseMenuSystem"/> on every update tick the screen is open.
		/// </summary>
		internal static bool HeldSinceSelectScreen;

		/// <summary>Terraria's triggers for the two menu keys: Esc (Inventory) and the controller's Start (MapFull).</summary>
		private static bool MenuKeysHeld => PlayerInput.Triggers.Current.Inventory || PlayerInput.Triggers.Current.MapFull;

		/// <summary>True while a menu key press must be ignored: the select screen is up, or a key held since it closed.</summary>
		private static bool WaitingForRelease()
		{
			if (CssMatchStart.ScreenOpen)
			{
				HeldSinceSelectScreen = true;
				return true;
			}
			if (!HeldSinceSelectScreen)
				return false;
			if (MenuKeysHeld)
				return true;
			HeldSinceSelectScreen = false;               // both keys up: the next press is a real one
			return false;
		}

		/// <summary>
		/// SetControls runs right before Player.Update checks controlInv / releaseInventory and calls ToggleInv. Keeping
		/// controlInv and clearing releaseInventory makes Terraria skip ToggleInv and keep the latch closed until the key
		/// is let go, exactly as after a vanilla press.
		/// </summary>
		public override void SetControls()
		{
			if (!TerrariaLockout.Blocks(Player) || TerrariaLockout.Typing)
				return;
			if (WaitingForRelease())
			{
				if (Player.controlInv)
					Player.releaseInventory = false;     // held since the select screen: no inventory, no menu
				return;
			}
			if (!Player.controlInv || !Player.releaseInventory)
				return;
			if (TerrariaLockout.HostWindowOpen(Player))
				return;                                  // vanilla closes that window

			Player.releaseInventory = false;             // no inventory, and no repeat while held
			if (!TerrariaLockout.FromGamepad("Inventory"))
				IngameOptions.Open();
		}

		/// <summary>The controller's Start (Terraria's MapFull trigger) opens the menu. The map itself is blocked by the lockout.</summary>
		public override void ProcessTriggers(TriggersSet triggersSet)
		{
			if (!TerrariaLockout.Blocks(Player) || TerrariaLockout.Typing || TerrariaLockout.HostWindowOpen(Player))
				return;
			if (WaitingForRelease())
				return;
			if (PlayerInput.Triggers.JustPressed.MapFull && TerrariaLockout.FromGamepad("MapFull"))
				IngameOptions.Open();
		}

		/// <summary>
		/// Single player, every frame the game is paused (Main.DoUpdate: CanPauseGame -> DoUpdate_WhilePaused -> this ->
		/// return, so no player update and no PostUpdateEverything run on these frames):
		///  - Start closes the menu again (Esc and the menu's own buttons are Terraria's);
		///  - once the menu is closed, whoever closed it, the inventory IngameOptions.Close() went back to is closed too.
		///    Without this, with the "Autopause" setting on, an open inventory keeps the game paused (CanPauseGame:
		///    autoPause && playerInventory) behind a hidden inventory layer until Esc is pressed again;
		///  - the projectile interactions stay blocked while paused (Main.DoUpdate keeps counting them down).
		/// </summary>
		public override void UpdateAutopause()
		{
			if (!TerrariaLockout.Blocks(Player))
				return;
			TerrariaLockout.BlockProjectileInteractions();
			if (Main.ingameOptionsWindow && PlayerInput.Triggers.JustPressed.MapFull && TerrariaLockout.FromGamepad("MapFull"))
				IngameOptions.Close();
			if (!Main.ingameOptionsWindow)
				TerrariaLockout.CloseHostWindows(Player);
		}
	}

	/// <summary>
	/// Watches the Melee select screen on every update tick, paused or not: ModSystem.UpdateUI runs from
	/// Main.UpdateUIStates (Main.DoUpdate IL_052d), unconditionally and before the pause check, the same place the select
	/// screen updates itself. Any tick it is open arms <see cref="SmashPauseMenuPlayer.HeldSinceSelectScreen"/>, so the tick
	/// it closes is covered whichever system updates first: the previous tick already saw it open. The latch is released
	/// by the player hooks once Esc and Start are both up (they run after this tick's PlayerInput.UpdateInput, so they see
	/// the keys as they are now).
	///
	/// The settings window closes on a PRESS, so the button is still down on the fighter's next step. <see cref="PadReleaseMask"/> hides it
	/// until it is let go; the world does not wait.
	/// </summary>
	public class SmashPauseMenuSystem : ModSystem
	{
		private static bool _windowWasOpen;

		public override void Unload()
		{
			_windowWasOpen = false;
			PadReleaseMask.Reset();
		}

		public override void UpdateUI(GameTime gameTime)
		{
			if (CssMatchStart.ScreenOpen)
				SmashPauseMenuPlayer.HeldSinceSelectScreen = true;
			bool open = Main.ingameOptionsWindow;
			if (_windowWasOpen && !open && TerrariaLockout.Blocks(Main.LocalPlayer))
				PadReleaseMask.Arm(); // pp-arm
			else if (open)
				PadReleaseMask.WhileOpen(); // pp-while-open
			_windowWasOpen = open;
		}

		public override void OnWorldUnload()
		{
			SmashPauseMenuPlayer.HeldSinceSelectScreen = false;
			_windowWasOpen = false;
			PadReleaseMask.Reset();
		}
	}
}
