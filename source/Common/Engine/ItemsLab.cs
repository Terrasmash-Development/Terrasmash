// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// LAB ONLY (MELEE_LAB=1 and MELEE_LAB_PULL_SEED=0xXXXXXXXX; docs/ITEMS_TERRARIA.md "Ronda 3: objetos de Peach"): a rare
	/// pull is 1 in 128 in Melee, so the lab can ask for one. After every engine step, while the local fighter is a Peach
	/// standing on the ground with empty hands, the game's RNG seed is set to the given value: when the next step is her
	/// down+B pull, its first two draws are the ones the doc's table names (a Bob-omb, Mr. Saturn, the Beam Sword or one
	/// turnip face). The seeds come from the doc (the user's own PlPe.dat tables); none is written in the mod. Off by default
	/// and in every normal game: nothing is subscribed without both variables. Never throws.
	/// </summary>
	public sealed class ItemsLab : ModSystem
	{
		private const int PeachCss = 12;   // CharacterKind (CSS) of Peach, MeleeRoster
		private static uint? _seed;
		private static int _sets;

		public override void OnModLoad()
		{
			_seed = null;
			if (!string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB"), "1", StringComparison.Ordinal))
				return;
			string v = Environment.GetEnvironmentVariable("MELEE_LAB_PULL_SEED");
			if (string.IsNullOrWhiteSpace(v))
				return;
			v = v.Trim();
			if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) v = v.Substring(2);
			if (!uint.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint s))
			{
				Mod.Logger.Warn($"[lab] MELEE_LAB_PULL_SEED '{v}' is not a hex seed; ignored");
				return;
			}
			_seed = s;
			EngineDriver.AfterStep += AfterStep;
			Mod.Logger.Info($"[lab] Peach's pulls forced with seed 0x{s:X8} (MELEE_LAB_PULL_SEED)");
		}

		public override void Unload()
		{
			EngineDriver.AfterStep -= AfterStep;
			_seed = null;
		}

		private static void AfterStep(Player p, EngineSession s)
		{
			if (_seed == null || s == null || s.CharKind != PeachCss || s.State.Exists == 0 || s.State.Airborne != 0)
				return;
			for (int i = 0; i < s.ItemCount; i++)
				if (s.Items[i].OwnerSlot == 0 && s.Items[i].Held != 0)
					return;   // her hands are full: down+B throws, it does not pull
			if (NativeItems.SetRngSeedForLab(_seed.Value) == MeleeCore.OK && _sets++ == 0)
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[lab] first forced seed for Peach's pull");
		}
	}
}
