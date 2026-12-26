// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Results;

namespace MeleeTerraria.Common.UI.Prompts
{
	/// <summary>
	/// controllers-screen (the user's rule, 2026-10-23): with the keyboard and the mouse, Melee's hand (the select screen's own pointing hand with
	/// P1's badge) is the mouse cursor in every Melee menu: the mode menu (its Boss Rush picker too), the Controllers screen, the character
	/// screen, the stage select, the results and the Terrasmash pause menu. It shows only once the mouse really MOVES (a click alone does not
	/// show it) and hides when a controller is used or the mouse rests (<see cref="MouseHandPolicy"/>); every change of screen or menu starts it
	/// over hidden (round 2, Sol S4). Terraria's own cursor is never drawn over those menus.
	///  - Mode menu, stage select, results: their own draw calls <see cref="DrawOver"/> last (those screens turn every other layer off).
	///  - Pause menu (a Terraria-style window that keeps the other layers): this system's own layer, added last.
	///  - Controllers screen and character screen: the hand there is P1's own (it follows the mouse); without a P1 controller it is shown
	///    only while this hand would be (or while the keyboard moves it): ControllersInput.MouseHand, CssPainter.HandHidden.
	/// </summary>
	public sealed class MenuHandSystem : ModSystem
	{
		/// <summary>The mouse hand's state, read by the Controllers screen and the character screen.</summary>
		public static readonly MouseHandPolicy Policy = new();

		private static readonly PadUseWatch Pads = new();
		private static readonly GamepadSample[] Samples = new GamepadSample[MeleeGamepads.MaxPads];
		private static LegacyGameInterfaceLayer _layer;
		private static bool _failed;

		/// <summary>The Melee screens that have a cursor, by number (<see cref="ScreenNow"/>); None: no Melee menu is up.</summary>
		public const int None = -1, Controllers = 1000, CharacterScreen = 2000, ModeMenu = 3000, StageSelect = 4000, PauseMenu = 5000, Results = 6000;

		/// <summary>The Melee screen up now, a different number for each screen and each page of a menu (the mode menu's screens, the pause menu's pages).</summary>
		public static int ScreenNow()
		{
			if (CssSystem.ControllersOpen)
				return Controllers;
			if (CssSystem.CharacterScreenOpen)
				return CharacterScreen;
			if (CssSystem.MenuOpen)
				return ModeMenu + CssSystem.MenuScreenNow;
			if (StageSelectSystem.IsOpen)
				return StageSelect;
			if (ResultsSystem.ResultsScreenUp)
				return Results;
			if (PauseMenuSystem.IsOpen)
				return PauseMenu + PauseMenuSystem.PageNow;
			return None;
		}

		public override void Unload()
		{
			Policy.Reset();
			Pads.Reset();
			_layer = null;
		}

		public override void UpdateUI(GameTime gameTime)
		{
			if (Main.dedServ)
				return;
			try
			{
				int screen = ScreenNow();
				Policy.SetScreen(screen);
				if (screen == None)
				{
					Pads.Reset();
					return;
				}
				for (int i = 0; i < Samples.Length; i++)
					Samples[i] = MeleeGamepads.IsConnected(i) ? MeleeGamepads.Get(i).Unmapped() : default;
				bool padUsed = Pads.Step(Samples);
				MouseState m = Mouse.GetState();
				Policy.Step(m.X, m.Y, padUsed, Main.hasFocus, Environment.TickCount64);
			}
			catch (Exception e)
			{
				Fail(e);
			}
		}

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			int screen = ScreenNow();
			if (Main.dedServ || screen == None || Main.inFancyUI || Main.ingameOptionsWindow)
				return;   // Terraria's own windows (settings, a mod's config) keep Terraria's cursor
			// Terraria's own cursor never shows over a Melee menu (the screens that turn every layer off already hide it; the pause menu does not)
			foreach (GameInterfaceLayer l in layers)
				if (l.Name == "Vanilla: Cursor")
					l.Active = false; // hand-vanilla-off
			if (screen < PauseMenu || screen >= Results)
				return;   // the other screens draw the hand themselves (DrawOver), last
			_layer ??= new LegacyGameInterfaceLayer("MeleeTerraria: Menu Hand", DrawLayer, InterfaceScaleType.None);
			_layer.Active = true;
			layers.Add(_layer);
		}

		private static bool DrawLayer()
		{
			DrawOver();
			return true;
		}

		/// <summary>
		/// The hand at the mouse, if it shows (<see cref="MouseHandPolicy.Visible"/>), on the screens whose cursor it is (the mode menu, the stage
		/// select, the results, the pause menu; the Controllers screen and the character screen draw P1's own hand). Called last by those screens'
		/// draws, in backbuffer pixels (InterfaceScaleType.None).
		/// </summary>
		public static void DrawOver()
		{
			int screen = ScreenNow();
			if (!Policy.Visible || screen == None || screen == Controllers || screen == CharacterScreen) // hand-only-moved
				return;
			try
			{
				PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
				float viewHeight = CssSystem.MenuOpen ? CssSystem.MenuViewNow().Height : WidescreenMath.Viewport16x9(pp.BackBufferWidth, pp.BackBufferHeight).Height;
				MenuHandPicture.Draw(CssSystem.SharedCanvas(), Policy.X, Policy.Y, MenuHandPicture.UnitFor(viewHeight), 0, 0);
			}
			catch (Exception e)
			{
				Fail(e);
			}
		}

		private static void Fail(Exception e)
		{
			if (_failed)
				return;
			_failed = true;
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[menu-hand] the menus' mouse hand failed (Terraria's cursor stays hidden in the Melee menus): " + e.Message);
		}
	}
}
