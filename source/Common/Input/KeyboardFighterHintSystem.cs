// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Debug;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Results;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// Port 1 with no controller and keyboard fighter controls off: one on-screen line per match, not a chat line.
	/// Character select, the stage select, results, the fighter panel, chat and the settings menu leave it hidden.
	/// </summary>
	public class KeyboardFighterHintSystem : ModSystem
	{
		private static KeyboardFighter.Latch _latch;
		private static bool _visible;
		private static LegacyGameInterfaceLayer _layer;

		public override void OnWorldLoad() => Reset();

		public override void OnWorldUnload() => Reset();

		public override void Unload() => Reset();

		private static void Reset()
		{
			KeyboardFighter.ResetMatches();
			_latch = default;
			_visible = false;
		}

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			if (Main.dedServ || Main.gameMenu)
				return;
			if (!Update())
				return;
			_layer ??= new LegacyGameInterfaceLayer("MeleeTerraria: Keyboard Fighter Hint", Draw, InterfaceScaleType.None);
			layers.Add(_layer);
		}

		/// <summary>The overlay is up. Steps the once-per-match latch from the fight on screen right now.</summary>
		private static bool Update()
		{
			ControlsConfig cfg = ControlsConfig.Get;
			if (cfg != null)
				KeyboardFighter.Publish(cfg.KeyboardMeleeFighter);
			bool fight = MatchModeSystem.MatchActive && !LabScript.Driving && !ScreenUp();
			int pad = MeleeMatchSetup.ResolveLocalPad(MeleeMatchSetup.Current, MeleeControls.PreferredControllerIndex);
			_visible = _latch.Step(KeyboardFighter.MatchId, KeyboardFighter.ShowHint(KeyboardFighter.Enabled, pad >= 0, fight));
			return _visible;
		}

		/// <summary>A screen the player is driving with the keyboard or the mouse. The hint waits.</summary>
		private static bool ScreenUp()
			=> CssSystem.IsOpen || CssMatchStart.ScreenOpen || StageSelectSystem.IsOpen || ResultsSystem.Active
			   || CharacterSelectSystem.IsOpen || Main.ingameOptionsWindow || Main.inFancyUI
			   || Main.drawingPlayerChat || Main.playerInventory || PauseMenuSystem.Busy;

		// g76: drawn on the screen. Never Main.NewText.
		private static bool Draw()
		{
			try
			{
				Utils.DrawBorderString(Main.spriteBatch, KeyboardFighter.HintText,
					new Vector2(Main.screenWidth * 0.5f, 56f), Color.White, 0.85f, 0.5f, 0f);
			}
			catch (Exception) { }
			return true;
		}
	}
}
