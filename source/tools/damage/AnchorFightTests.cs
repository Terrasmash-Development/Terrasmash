// SPDX-License-Identifier: GPL-3.0-or-later
// R09: AnchorFightRules on synthetic snapshots (who ends the anchor's fight, with and without teams). One team alone against the world is a
// cooperative party (CssSession.Ready lets TERRASMASH start with one): it has nobody to beat, so it plays until every player is out.
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Terrasmash;
using Verdict = MeleeTerraria.Common.Terrasmash.AnchorFightRules.Verdict;

static class AnchorFightTests
{
	static int _checks, _failed;

	static void Check(bool ok, string what)
	{
		_checks++;
		if (ok) return;
		_failed++;
		Console.WriteLine("FAIL " + what);
	}

	/// <summary>One letter per engine slot: H/C a human/CPU standing, h/c one that is out, - nobody.</summary>
	static CpuDummyRules.SlotRead[] Slots(string s)
	{
		var r = new CpuDummyRules.SlotRead[4];
		for (int i = 0; i < s.Length; i++)
			if (s[i] != '-')
				r[i] = new CpuDummyRules.SlotRead { Present = true, Human = char.ToLowerInvariant(s[i]) == 'h',
					State = char.IsUpper(s[i]) ? 0 : 3, Stocks = char.IsUpper(s[i]) ? 3 : 0 };
		return r;
	}

	static void Case(string slots, int[] teams, Verdict want, bool endsAlone, bool endsWithBoss, string what)
	{
		Verdict v = AnchorFightRules.Judge(Slots(slots), teams, out string why, out _);
		Check(v == want, $"{what}: {slots} is {v}, wanted {want} ({why})");
		Check(AnchorFightRules.Ends(v, false) == endsAlone, $"{what}: ends without a boss = {!endsAlone}");
		Check(AnchorFightRules.Ends(v, true) == endsWithBoss, $"{what}: ends with a boss = {!endsWithBoss}");
	}

	static int Main()
	{
		Check(Slots("Hh")[0].Out == false && Slots("Hh")[1].Out, "the fixture's standing and out slots read as such");
		int[] red = { 0, 0, 0, 0 }, versus = { 0, 1, 0, 1 }, absentBlue = { 0, 0, 1, 2 };

		// The bug: a cooperative party on one team. The fight was over on its first step.
		Case("HH", red, Verdict.Playing, false, false, "two players, one team");
		Case("HHHH", red, Verdict.Playing, false, false, "four players, one team");
		Case("H", red, Verdict.Playing, false, false, "one player with teams on");
		Case("HC", red, Verdict.Playing, false, false, "a player and a CPU ally");
		Case("Hh", red, Verdict.Playing, false, false, "one team, a partner is out");
		Case("HH", absentBlue, Verdict.Playing, false, false, "the other teams' slots are empty");
		Case("hh", red, Verdict.AllOut, true, true, "one team, everybody is out");
		Case("hC", red, Verdict.AllOut, true, true, "only the CPU ally stands");

		// Two teams: unchanged.
		Case("HH", versus, Verdict.Playing, false, false, "red against blue");
		Case("Hh", versus, Verdict.LastStanding, true, false, "blue is out");
		Case("hHhH", versus, Verdict.LastStanding, true, false, "red is out, two against two");
		Case("HHhH", versus, Verdict.Playing, false, false, "one red is out, two against two");
		Case("hh", versus, Verdict.AllOut, true, true, "both teams are out");

		// Free for all: unchanged.
		Case("H", null, Verdict.Playing, false, false, "alone");
		Case("HH", null, Verdict.Playing, false, false, "two players");
		Case("Hh", null, Verdict.LastStanding, true, false, "two players, one is out");
		Case("HhC", null, Verdict.Playing, false, false, "a player and a CPU left");
		Case("hC", null, Verdict.AllOut, true, true, "the player is out, a CPU stands");

		Console.WriteLine(_failed == 0 ? $"TEST PASS anchorfight {_checks} checks" : $"TEST FAIL anchorfight {_failed}/{_checks}");
		return _failed == 0 ? 0 : 1;
	}
}
