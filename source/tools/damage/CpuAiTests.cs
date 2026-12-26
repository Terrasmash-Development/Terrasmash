// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;

// g39-cpu-arena-port: the arena / Terrasmash / Boss Rush gate and the missing mtb_set_slot_cpu fallback.
// Terraria-free. Suite cpuai-new (run_private.py). The cpu-ai-* controls put the old rule back and must fail here.
static class CpuAiTests
{
	const int BigBattlefield = 1; // ArenaStage.BigBattlefield, FinalDestinationShape.cs
	const int FinalDestination = 0;

	static int checks, failed;
	static void Check(bool ok, string name) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	/// <summary>P1 human, P2 CPU, P3 human, P4 CPU. ExcludeTerrasmashCpus must close only the CPU ports, and only in Terrasmash.</summary>
	static TerrasmashMatchPlan CpuPlan(TerrasmashMode mode)
	{
		var plan = new TerrasmashMatchPlan { Mode = mode };
		plan.Kinds[0] = PortKind.Human;
		plan.CharKinds[0] = 1;
		plan.Kinds[1] = PortKind.Cpu;
		plan.CpuLevels[1] = 9;
		plan.CharKinds[1] = 2;
		plan.Cells[1] = 1;
		plan.PadOf[1] = 1;
		plan.Kinds[2] = PortKind.Human;
		plan.CharKinds[2] = 3;
		plan.Kinds[3] = PortKind.Cpu;
		plan.CpuLevels[3] = 4;
		plan.CharKinds[3] = 4;
		plan.Cells[3] = 3;
		plan.PadOf[3] = 3;
		return plan;
	}

	static string DummyNotice(string names, int count)
	{
		bool one = count == 1;
		return $"{names} {(one ? "joins as a CPU dummy" : "join as CPU dummies")} until the Melee AI arrives: " +
		       $"{(one ? "it stands" : "they stand")} still and {(one ? "takes" : "take")} hits.";
	}

	static int Main()
	{
		foreach (TerrasmashMode mode in new[] { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina })
		{
			Check(CpuAiGate.VersusAi(mode, true), mode + " with the export is Melee CPU AI");
			Check(CpuAiGate.LevelFor(mode, false, 9, true) == 9, mode + " level 9 is kept");
			Check(CpuAiGate.LevelFor(mode, false, 9, false) == 0, mode + " without the export stays a dummy");
			Check(CpuAiGate.VersusAiOnStage(mode, BigBattlefield, true), mode + " on Big Battlefield stays on");
			Check(CpuAiGate.VersusAiOnStage(mode, FinalDestination, true), mode + " on Final Destination stays on");
			Check(!TerrasmashModes.Arena(mode).Equals(ArenaKind.World), mode + " is an arena, not the open world");
		}

		Check(!CpuAiGate.VersusAi(TerrasmashMode.Terrasmash, true), "Terrasmash with the export is not AI");
		Check(CpuAiGate.LevelFor(TerrasmashMode.Terrasmash, false, 9, true) == 0, "Terrasmash level stays 0");
		Check(TerrasmashModes.Arena(TerrasmashMode.Terrasmash) == ArenaKind.World, "Terrasmash is the world");

		Check(TerrasmashModes.Arena(TerrasmashMode.BossRush) == ArenaKind.MapAnchor, "Boss Rush is MapAnchor, so !world would turn it on");
		Check(!CpuAiGate.VersusAi(TerrasmashMode.BossRush, true), "Boss Rush with the export is not AI");
		Check(CpuAiGate.LevelFor(TerrasmashMode.BossRush, false, 9, true) == 0, "Boss Rush level stays 0");

		Check(CpuAiGate.LevelFor(TerrasmashMode.Stock, true, 9, true) == 0, "a human port is never a CPU");
		Check(CpuAiGate.LevelFor(TerrasmashMode.Stock, false, 0, true) == 1, "a planned 0 becomes Melee's level 1");
		Check(CpuAiGate.LevelFor(TerrasmashMode.Stock, false, 12, true) == 9, "a planned level above 9 clamps to 9");
		Check(!CpuAiGate.VersusAiOnStage(TerrasmashMode.Stock, -1, true), "a negative stage is not an arena stage");

		string names = "P2 FOX";
		string ai = CpuAiGate.HandOverNotice(names, 1, true, false, TerrasmashMode.Stock, true);
		Check(ai == names + ": Melee CPU AI, levels selected in character select.", "STOCK chat names the AI: " + ai);
		string missing = CpuAiGate.HandOverNotice(names, 1, true, false, TerrasmashMode.Stock, false);
		Check(missing == DummyNotice(names, 1), "STOCK without the export uses main's dummy sentence: " + missing);
		Check(!missing.Contains("cannot create"), "the missing export does not block the match");
		string world = CpuAiGate.HandOverNotice(names, 2, true, false, TerrasmashMode.Terrasmash, true);
		Check(world == "", "Terrasmash with the export has no CPU chat: " + world);
		string worldOff = CpuAiGate.HandOverNotice(names, 1, false, true, TerrasmashMode.Terrasmash, false);
		Check(worldOff == "", "Terrasmash with the engine off still has no CPU chat: " + worldOff);
		string boss = CpuAiGate.HandOverNotice(names, 1, true, false, TerrasmashMode.BossRush, true);
		Check(boss == DummyNotice(names, 1), "Boss Rush chat stays the dummy sentence");
		string off = CpuAiGate.HandOverNotice(names, 1, false, false, TerrasmashMode.Stock, true);
		Check(off == "CPU dummies need the Melee engine (P2 FOX sits out).", "engine off: " + off);

		var rush = new TerrasmashMatchPlan { Mode = TerrasmashMode.BossRush };
		rush.Kinds[1] = PortKind.Cpu;
		rush.CpuLevels[1] = 9;
		rush.CharKinds[1] = 2;
		rush.Cells[1] = 1;
		rush.PadOf[1] = 1;
		rush.ExcludeBossRushCpus();
		Check(rush.Kinds[1] == PortKind.Closed && rush.CpuLevels[1] == 0 && rush.CharKinds[1] == -1 && rush.Cells[1] == -1 && rush.PadOf[1] == -1,
			"Boss Rush closes the CPU port");
		var stock = new TerrasmashMatchPlan { Mode = TerrasmashMode.Stock };
		stock.Kinds[1] = PortKind.Cpu;
		stock.CpuLevels[1] = 9;
		stock.ExcludeBossRushCpus();
		Check(stock.Kinds[1] == PortKind.Cpu && stock.CpuLevels[1] == 9, "STOCK keeps the CPU port");

		// g51: a Terrasmash plan never keeps a CPU slot. Arena plans (and Boss Rush, which has its own closer) do.
		foreach (TerrasmashMode arena in new[] { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush })
		{
			var kept = CpuPlan(arena);
			kept.ExcludeTerrasmashCpus();
			Check(kept.Kinds[1] == PortKind.Cpu && kept.CpuLevels[1] == 9 && kept.CharKinds[1] == 2 && kept.Cells[1] == 1 && kept.PadOf[1] == 1
				&& kept.Kinds[2] == PortKind.Human && kept.CharKinds[2] == 3,
				arena + " plan is unchanged by the Terrasmash closer");
		}
		var worldPlan = CpuPlan(TerrasmashMode.Terrasmash);
		worldPlan.ExcludeTerrasmashCpus();
		Check(worldPlan.Kinds[0] == PortKind.Human && worldPlan.CharKinds[0] == 1, "Terrasmash keeps the human on P1");
		Check(worldPlan.Kinds[1] == PortKind.Closed && worldPlan.CpuLevels[1] == 0 && worldPlan.CharKinds[1] == -1 && worldPlan.Cells[1] == -1 && worldPlan.PadOf[1] == -1,
			"Terrasmash closes the carried CPU on P2");
		Check(worldPlan.Kinds[2] == PortKind.Human && worldPlan.CharKinds[2] == 3, "Terrasmash keeps the human on P3");
		Check(worldPlan.Kinds[3] == PortKind.Closed && worldPlan.CharKinds[3] == -1, "Terrasmash closes the carried CPU on P4");
		for (int i = 0; i < 4; i++)
			Check(worldPlan.Kinds[i] != PortKind.Cpu, "Terrasmash plan port " + i + " is not a CPU slot");

		CpuFocusGate();

		Console.WriteLine($"CPU AI GATE TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static readonly TerrasmashMode[] AllModes = { TerrasmashMode.Terrasmash, TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush };

	/// <summary>
	/// cpu-focus phase A: the Experimental option "CPUs vs enemies" opens Terrasmash's CPU ports (P2-P4, Melee's Versus AI) and nothing else.
	/// Option x mode x export. Off keeps every rule above (no CPU in Terrasmash); Boss Rush and the arena modes do not follow the option.
	/// </summary>
	static void CpuFocusGate()
	{
		foreach (TerrasmashMode mode in AllModes)
			foreach (bool export in new[] { false, true })
				foreach (bool option in new[] { false, true })
				{
					bool versus = export && (mode == TerrasmashMode.Stock || mode == TerrasmashMode.Time || mode == TerrasmashMode.Stamina);
					bool world = export && option && mode == TerrasmashMode.Terrasmash;
					string at = $"{mode}, export {export}, option {option}";
					Check(CpuAiGate.TerrasmashAi(mode, export, option) == world, "the Terrasmash AI is only the world with the export and the option: " + at);
					Check(CpuAiGate.PortAi(mode, export, option) == (versus || world), "a CPU port gets the brain: " + at);
					Check(CpuAiGate.VersusAi(mode, export) == versus, "the Versus AI does not follow the option: " + at);
					int level = CpuAiGate.LevelFor(mode, false, 7, export, option);
					Check(level == (versus || world ? 7 : 0), "the created level: " + at + " -> " + level);
					Check(CpuAiGate.LevelFor(mode, true, 7, export, option) == 0, "a human port is never a CPU: " + at);
					Check(CpuAiGate.LevelFor(mode, false, 7, export) == (versus ? 7 : 0), "the old four argument form never opens the world: " + at);
					bool select = mode != TerrasmashMode.Terrasmash || option;
					Check(TerrasmashModes.AllowsCpuSelect(mode, option) == select, "the screen offers CPU: " + at);
					Check(TerrasmashModes.AllowsCpuSelect(mode) == (mode != TerrasmashMode.Terrasmash), "the one argument form is unchanged: " + at);
				}
		Check(CpuAiGate.LevelFor(TerrasmashMode.Terrasmash, false, 0, true, true) == 1 && CpuAiGate.LevelFor(TerrasmashMode.Terrasmash, false, 12, true, true) == 9
			&& CpuAiGate.LevelFor(TerrasmashMode.Terrasmash, false, 9, true, true) == 9, "Terrasmash's CPU takes the screen's level, clamped 1..9 like the arena's");
		Check(!CpuAiGate.PortAi(TerrasmashMode.BossRush, true, true) && CpuAiGate.LevelFor(TerrasmashMode.BossRush, false, 9, true, true) == 0,
			"Boss Rush never gets a CPU brain, with the option on either");

		// the chat line
		string names = "P2 FOX";
		string on = CpuAiGate.HandOverNotice(names, 1, true, false, TerrasmashMode.Terrasmash, true, true);
		Check(on == names + ": Melee CPU AI, levels selected in character select.", "Terrasmash with the option has the AI line: " + on);
		Check(CpuAiGate.HandOverNotice(names, 1, true, false, TerrasmashMode.Terrasmash, true, false) == "", "Terrasmash with the option off still has no CPU chat");
		Check(CpuAiGate.HandOverNotice(names, 1, true, false, TerrasmashMode.Terrasmash, true) == "", "the old six argument form is still empty in Terrasmash");
		Check(CpuAiGate.HandOverNotice(names, 1, false, false, TerrasmashMode.Terrasmash, true, true) == "CPU dummies need the Melee engine (P2 FOX sits out).",
			"Terrasmash with the option but the engine off: the engine sentence");
		Check(CpuAiGate.HandOverNotice(names, 1, true, false, TerrasmashMode.BossRush, true, true) == DummyNotice(names, 1), "Boss Rush with the option keeps the dummy sentence");
		Check(CpuAiGate.HandOverNotice(names, 1, true, false, TerrasmashMode.Stock, true, true) == names + ": Melee CPU AI, levels selected in character select.", "STOCK is unchanged by the option");

		// the plan keeps the CPU ports only for the option, only in Terrasmash, only with a fighter on P1
		Check(!new TerrasmashMatchPlan().TerrasmashCpus, "a new plan has the option off");
		var keep = CpuPlan(TerrasmashMode.Terrasmash);
		keep.TerrasmashCpus = true;
		keep.ExcludeTerrasmashCpus();
		Check(keep.Kinds[1] == PortKind.Cpu && keep.CpuLevels[1] == 9 && keep.CharKinds[1] == 2 && keep.Cells[1] == 1 && keep.PadOf[1] == 1
			&& keep.Kinds[3] == PortKind.Cpu && keep.CpuLevels[3] == 4 && keep.CharKinds[3] == 4 && keep.Kinds[0] == PortKind.Human && keep.Kinds[2] == PortKind.Human && keep.CharKinds[2] == 3,
			"Terrasmash with the option keeps its CPU ports, their fighters and levels, and the humans");
		var off = CpuPlan(TerrasmashMode.Terrasmash);
		off.ExcludeTerrasmashCpus();
		Check(off.Kinds[1] == PortKind.Closed && off.Kinds[3] == PortKind.Closed && off.Kinds[0] == PortKind.Human && off.Kinds[2] == PortKind.Human,
			"Terrasmash with the option off still closes them");
		var terrarian = CpuPlan(TerrasmashMode.Terrasmash);
		terrarian.TerrasmashCpus = true;
		terrarian.Role[0] = MeleeTerraria.Common.UI.Css.MatchParticipant.Terrarian;
		Check(terrarian.Port0IsTerrarian, "the plan knows P1 is the Terrarian");
		terrarian.ExcludeTerrasmashCpus();
		Check(terrarian.Kinds[1] == PortKind.Closed && terrarian.Kinds[3] == PortKind.Closed && terrarian.Kinds[2] == PortKind.Human,
			"a Terrarian P1 plays without CPUs in this phase: the CPU ports close even with the option");
		foreach (TerrasmashMode arena in new[] { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina })
		{
			var a = CpuPlan(arena);
			a.TerrasmashCpus = true;
			a.ExcludeTerrasmashCpus();
			Check(a.Kinds[1] == PortKind.Cpu && a.Kinds[3] == PortKind.Cpu, arena + " keeps its CPUs, option or not");
		}
		var rushOn = CpuPlan(TerrasmashMode.BossRush);
		rushOn.TerrasmashCpus = true;
		rushOn.ExcludeBossRushCpus();
		Check(rushOn.Kinds[1] == PortKind.Closed && rushOn.Kinds[3] == PortKind.Closed && rushOn.Kinds[0] == PortKind.Human, "Boss Rush closes its CPUs with the option on");
		rushOn.ExcludeTerrasmashCpus();
		Check(rushOn.Kinds[1] == PortKind.Closed, "and the Terrasmash closer leaves it closed");

		// the plan carries the option in its fields; an old plan has none, an edited non-bool is not trusted
		var fields = keep.ToFields();
		Check(fields.TryGetValue("terrasmashCpus", out object flag) && flag is bool b && b, "the plan writes the option to its fields");
		var back = TerrasmashMatchPlan.FromFields(fields);
		Check(back != null && back.TerrasmashCpus && back.Kinds[1] == PortKind.Cpu, "a plan from fields keeps the option and its CPU ports");
		fields.Remove("terrasmashCpus");
		var old = TerrasmashMatchPlan.FromFields(fields);
		Check(old != null && !old.TerrasmashCpus, "an old plan without the field has the option off");
		var offFields = CpuPlan(TerrasmashMode.Terrasmash).ToFields();
		Check(TerrasmashMatchPlan.FromFields(offFields) is { TerrasmashCpus: false }, "a plan written with the option off reads it off");
	}
}

namespace MeleeTerraria.Common.UI.Css
{
	// FightMusic.cs reads this constant and cpuai does not compile CssMenu.cs. Same value as CssMenu.ModeMenuSession.
	public sealed class ModeMenuSession
	{
		public const int MaxVisibleRows = 4;
	}
}
