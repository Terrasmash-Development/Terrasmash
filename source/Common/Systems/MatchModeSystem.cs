// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Systems
{
	/// <summary>
	/// Turns Terraria's own game off while a match is on.
	///
	/// A Smash match has a percent, a stock count and nothing else on screen. Terraria's
	/// hearts contradict the percent, its hotbar invites you to swap to a pickaxe, and its
	/// inventory pauses the fight. None of it belongs in the match, so all of it is hidden
	/// and item use is refused.
	///
	/// Hidden, not deleted: the moment the match ends, or Terraria takes the player back
	/// for a mount or a death, every layer returns. The host's own systems stay alive --
	/// the mod only stops DRAWING them.
	///
	/// A match needs the native engine (EngineConfig.UseMeleeEngine): with it switched off the
	/// player is Terraria's again, HUD, items and sounds included (D-user-terraria-lockout). The
	/// rest of the lockout (mounts, hooks, teleports, tiles, NPCs, keys) is TerrariaLockout; Esc
	/// opening the settings menu is SmashPauseMenuPlayer.
	/// </summary>
	public class MatchModeSystem : ModSystem
	{
		/// <summary>Vanilla interface layers a match has no use for.</summary>
		private static readonly HashSet<string> Hidden = new()
		{
			"Vanilla: Inventory",
			"Vanilla: Hotbar",
			"Vanilla: Resource Bars",     // hearts and mana
			"Vanilla: Info Accessories Bar",
			"Vanilla: Builder Accessories Bar",
			"Vanilla: Map / Minimap",
			"Vanilla: Crafting Window",
			"Vanilla: Inventory Item Lines",
			"Vanilla: Hair Window",
			"Vanilla: Death Text",
			"Vanilla: Sign Tile Bubble",
			"Vanilla: Ruler",
			"Vanilla: Interface Logic 1",
			"Vanilla: Interface Logic 2",
			"Vanilla: Interface Logic 3",
			"Vanilla: Interface Logic 4",

			// The gamepad layer: the virtual cursor, the lock-on ring and the radial
			// menus. With a controller plugged in Terraria draws these rings right on
			// top of the fighter, and in a Smash match there is nothing to aim at.
			"Vanilla: Cursor",
			"Vanilla: Smart Cursor Targets",
			"Vanilla: Gamepad Lock On",
			"Vanilla: Interact Item Icon",
			"Vanilla: Hotbar Radial Menus",
			"Vanilla: Mouse Over",
			"Vanilla: Wire Selection",
			"Vanilla: Laser Ruler",
			"Vanilla: Tile Grid Option",
		};

		/// <summary>
		/// Hidden layers a menu cannot do without. While the settings menu (Esc, SmashPauseMenuPlayer), a fancy UI
		/// (mod configuration, achievements...) or the character select panel (default key Y) is open they stay on: the cursor
		/// (DrawInterface_36_Cursor) and the per-frame interface logic that resets the mouse text and draws pending
		/// tooltips (Interface Logic 1-4).
		/// </summary>
		private static readonly HashSet<string> NeededByMenus = new()
		{
			"Vanilla: Cursor",
			"Vanilla: Interface Logic 1",
			"Vanilla: Interface Logic 2",
			"Vanilla: Interface Logic 3",
			"Vanilla: Interface Logic 4",
		};

		/// <summary>
		/// True while the local player is in a match and the host has not taken over. A match needs the native engine:
		/// with UseMeleeEngine off this is false and Terraria's HUD, items and sounds are back.
		/// </summary>
		public static bool MatchActive
		{
			get
			{
				if (Main.dedServ || Main.gameMenu)
					return false;
				Player p = Main.LocalPlayer;
				if (p == null || !p.active)
					return false;
				if (!EngineConfig.Enabled)
					return false;
				var mp = p.GetModPlayer<MeleePlayer>();
				return mp.MeleeModeActive && !mp.HostOwnsMovement;
			}
		}

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			if (!MatchActive)
				return;
			// Terraria owns the complete interface while its settings or a submenu is open.
			if (Main.ingameOptionsWindow || Main.inFancyUI || Input.MeleeCursorSystem.Active)
				return;

			bool menuOpen = Main.ingameOptionsWindow || Main.inFancyUI || CharacterSelectSystem.IsOpen;
			foreach (GameInterfaceLayer layer in layers)
				if (Hidden.Contains(layer.Name) && !(menuOpen && NeededByMenus.Contains(layer.Name)))
					layer.Active = false;
		}

		private static readonly SmartCursorRestore SmartCursor = new SmartCursorRestore();

		private static void ApplySmartCursor(SmartCursorWants? wants)
		{
			if (!wants.HasValue)
				return;
			Main.SmartCursorWanted_Mouse = wants.Value.Mouse;
			Main.SmartCursorWanted_GamePad = wants.Value.GamePad;
		}

		public override void PostUpdateEverything()
		{
			// F8's UI cursor ends when the fighter is gone. GamepadCapture already stops
			// when MatchActive is false, unless a screen still holds the controllers;
			// those holds belong to the open screen and stay.
			if (!MatchActive)
				Input.MeleeCursorSystem.Release();

			// Save the Smart Cursor wants on the first suppressed tick and hand them back
			// the tick suppression ends (F8, the Terrarian, or the match ending). This runs
			// before the return: returning first used to leave them forced off.
			bool suppress = MatchActive && !Input.MeleeCursorSystem.Active;
			ApplySmartCursor(SmartCursor.Step(suppress, Main.SmartCursorWanted_Mouse, Main.SmartCursorWanted_GamePad));
			if (!suppress)
				return;

			// Opening the inventory in the middle of a match freezes the fight and shows
			// a grid of pickaxes. Close it the frame it opens.
			if (Main.playerInventory)
			{
				Main.playerInventory = false;
				Main.InGuideCraftMenu = false;
				Main.InReforgeMenu = false;

			}
			Main.mapFullscreen = false;
		}

		public override void OnWorldUnload()
		{
			ApplySmartCursor(SmartCursor.Release());
			Input.MeleeCursorSystem.Release();
		}

		public override void Unload()
		{
			ApplySmartCursor(SmartCursor.Release());
		}
	}

	/// <summary>
	/// Items are not part of a match. Nothing swings, nothing gets placed, nothing drops. Every quick key (heal, mana,
	/// buff, mount, grapple) asks this too (Player.ItemCheck_CheckCanUse -> CombinedHooks.CanUseItem).
	///
	/// Same gate as the rest of the lockout (TerrariaLockout.Blocks): the local player, the native engine on, Melee mode
	/// on. It holds while Terraria owns the player for a mount, a rope or a hook that were already there, so nothing new
	/// can be used from them either; getting off does not use an item.
	/// </summary>
	public class MatchItemPlayer : ModPlayer
	{
		private bool Blocking => TerrariaLockout.Blocks(Player);

		public override bool CanUseItem(Item item) => !Blocking;

		public override bool ShiftClickSlot(Item[] inventory, int context, int slot)
			=> Blocking || base.ShiftClickSlot(inventory, context, slot);

		public override bool CanBeHitByNPC(NPC npc, ref int cooldownSlot)
			=> true;   // NPCs still hit: that is where percent comes from

		public override void PostUpdate()
		{
			if (!Blocking)
				return;

			// Attack and special are bound to the use-item buttons, so the held item must
			// never actually swing. Clearing the animation each frame is enough and keeps
			// the inventory itself untouched.
			Player.itemAnimation = 0;
			Player.itemTime = 0;
			Player.reuseDelay = 0;
		}
	}
}
