// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

// rename-terrasmash: player-facing "TERRASMASH!" is "Terrasmash". Suite modename-new (run_private.py).
// Five controls put the old text back into the name, the refusal, the restart notice, the combat reason
// or the menu label. Each must fail here (exit 1). The menu label is cut from Melee's own letters, which
// are mixed case and have no '!' and no capital H, so "TERRASMASH!" cannot be composed and the label stays
// "Terrasmash". Mode comparisons stay on TerrasmashMode, not on the label.
static class ModeNameTests
{
	static int checks, failed;

	static void Check(bool ok, string name)
	{
		checks++;
		if (!ok)
		{
			failed++;
			Console.WriteLine("FAIL " + name);
		}
	}

	// The letters CssMenuLabel cuts from SourceLabels, before any disc file is opened.
	static bool Spellable(string word)
	{
		var bank = new HashSet<char>();
		foreach (var row in CssMenuLabel.SourceLabels)
			foreach (char c in row.Text)
				bank.Add(c);
		if (string.IsNullOrEmpty(word))
			return false;
		foreach (char c in word)
			if (c != ' ' && !bank.Contains(c))
				return false;
		return true;
	}

	static int Main()
	{
		string name = TerrasmashModes.Name(TerrasmashMode.Terrasmash);
		Check(name == "Terrasmash", "the mode name shown to the player is Terrasmash");
		Check(name == CssMenuLabel.Word, "the menu label and the mode name are the same word");
		Check(Spellable(CssMenuLabel.Word), "Terrasmash can be composed from Melee's menu letters");
		Check(!Spellable("TERRASMASH!"), "the old bang form is not in the menu letter bank");
		Check(TerrasmashModes.Name(TerrasmashMode.Stock) == "STOCK", "STOCK's name is unchanged");
		Check(TerrasmashModes.Name(TerrasmashMode.Time) == "TIME", "TIME's name is unchanged");
		Check(TerrasmashModes.Name(TerrasmashMode.Stamina) == "STAMINA", "STAMINA's name is unchanged");
		Check(TerrasmashModes.Name(TerrasmashMode.BossRush) == "BOSS RUSH", "BOSS RUSH's name is unchanged");
		Check(TerrasmashModes.TerrasmashOnlyAllowed(TerrasmashMode.Terrasmash), "the mode still matches by the enum, not by the label");
		Check(!TerrasmashModes.TerrasmashOnlyAllowed(TerrasmashMode.Stock), "Stock is still not the Terrasmash-only mode");
		Check(TerrasmashModes.TerrasmashOnlyRefusal(TerrasmashMode.Terrasmash) == null, "Terrasmash itself is not refused");
		foreach (TerrasmashMode mode in new[] { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush })
		{
			string why = TerrasmashModes.TerrasmashOnlyRefusal(mode);
			Check(why == "only in Terrasmash mode", mode + ": the refusal names Terrasmash");
			Check(why != null && why.IndexOf("TERRASMASH!", System.StringComparison.Ordinal) < 0, mode + ": the refusal has no old bang text");
		}
		Check(CpuEnemyPolicy.PendingRestart == "It will apply when Terrasmash is restarted.", "the restart notice names Terrasmash");
		Check(CpuEnemyPolicy.PendingRestart.IndexOf("TERRASMASH!", System.StringComparison.Ordinal) < 0, "the restart notice has no old bang text");
		string described = InteractionPolicy.Describe(InteractionPolicy.Reason.CpuCombat);
		Check(described == "Terrasmash: an authorized CPU and a Terraria enemy may hit each other", "the combat reason names Terrasmash");
		Check(described.IndexOf("TERRASMASH!", System.StringComparison.Ordinal) < 0, "the combat reason has no old bang text");
		Console.WriteLine($"MODENAME TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}
}
