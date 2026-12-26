// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// Applies <see cref="CheatModePolicy"/> to the live General - Cheats page when the match mode changes.
	/// A clear writes every flag off and saves through the same <c>ModConfig.SaveChanges</c> the pause page and the
	/// fight-music option use. Coming back to Terrasmash does not turn a cheat on. The page itself stays free of the
	/// match: this is the only place that saves a mode switch.
	/// </summary>
	internal static class CheatSession
	{
		/// <summary>Called after the new mode is already stored. No change, or a page that is not loaded, does nothing.</summary>
		internal static void OnModeChanged(TerrasmashMode from, TerrasmashMode to)
		{
			CheatsConfig cfg = CheatsConfig.Get;
			if (cfg == null)
				return;
			var now = new CheatFlags(cfg.InfiniteAirJumps, cfg.ImmuneToEverything, cfg.RespectBossEnrage, cfg.NoEnemyLoot);
			CheatFlags next = CheatModePolicy.After(from, to, now);
			if (next.Same(now))
				return;
			cfg.InfiniteAirJumps = next.InfiniteAirJumps;
			cfg.ImmuneToEverything = next.ImmuneToEverything;
			cfg.RespectBossEnrage = next.RespectBossEnrage;
			cfg.NoEnemyLoot = next.NoEnemyLoot;
			try
			{
				cfg.SaveChanges(null, null, true, false);
			}
			catch (Exception e)
			{
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[cheats] could not save the cheats turned off: " + e.Message);
			}
			if (now.Any && !next.Any)
				Notice();
			if (EngineDriver.Session != null)
				InfiniteAirJumps.Sync(EngineDriver.Session);
		}

		static void Notice()
		{
			if (Main.dedServ || Main.gameMenu)
				return;
			string text = "Cheats were turned off.";
			var loc = ModContent.GetInstance<MeleeTerraria>()?.GetLocalization("Cheats.TurnedOff", () => "Cheats were turned off.");
			if (loc != null && !string.IsNullOrEmpty(loc.Value))
				text = loc.Value;
			Main.NewText(text, new Color(255, 200, 120));
		}
	}
}
