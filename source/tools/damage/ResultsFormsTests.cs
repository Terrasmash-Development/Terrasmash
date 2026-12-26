// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Results;

internal static class ResultsFormsTests
{
    private static int _failures;

    private static int Main()
    {
        var p2Plan = new TerrasmashMatchPlan
        {
            Kinds = new[] { PortKind.Human, PortKind.Human, PortKind.Closed, PortKind.Closed },
            CharKinds = new[] { 8, 18, -1, -1 }
        };
        var s = new EngineSession { State = Fighter(0) };
        CpuDummies.Ports[1] = 1;
        s.OtherStates[1] = Fighter(7);
        MeleeModesNative.Matches[0].StocksLeft = 1;
        MeleeModesNative.Matches[1].StocksLeft = 2;
        ResultsSystem.Step(p2Plan, s);
        var p2 = ResultsSystem.Results();
        Standings.Compute(p2, Standings.Rules.Stock, 1);
        Require("P2 wins with more stocks", p2[1].Winner);
        Check("P2 wins after transforming to Sheik", p2[1], "Sheik", "Sk", 0x7C850);
        s.OtherStates[1] = Fighter(19);
        Check("P2's final snapshot can be newer than the last observation", ResultsSystem.Results()[1], "Zelda", "Zd", 0x7C851);

        var plan = new TerrasmashMatchPlan
        {
            Kinds = new[] { PortKind.Cpu, PortKind.Human, PortKind.Human, PortKind.Human },
            CharKinds = new[] { 18, 19, 8, 19 }
        };
        CpuDummies.Ports[1] = 3;
        s.State = Fighter(19);             // local P2: Sheik to Zelda
        s.OtherStates[1] = Fighter(19);    // slot 1 is P4: Sheik to Zelda
        s.OtherStates[2] = Fighter(7);     // slot 2 is P1: Zelda to Sheik
        s.OtherStates[3] = Fighter(19);    // slot 3 is P3: ignore a form for a non-transforming fighter
        for (int i = 0; i < 4; i++) MeleeModesNative.Matches[i].StocksLeft = 2;
        ResultsSystem.Step(plan, s);
        var results = ResultsSystem.Results();
        Check("P1 CPU in Sheik form before KO", results[0], "Sheik", "Sk", 0x7C850);
        Check("remapped local P2 in Zelda form", results[1], "Zelda", "Zd", 0x7C851);
        Check("P4 in Zelda form on slot 1", results[3], "Zelda", "Zd", 0x7C851);
        Require("P3 stays Mario", results[2].Present && results[2].CharKind == 8);

        s.OtherStates[2] = default;
        MeleeModesNative.Matches[2].StocksLeft = 0;
        MeleeModesNative.Matches[2].PlayerState = MeleeModesNative.StateEliminated;
        ResultsSystem.Step(plan, s);
        results = ResultsSystem.Results();
        Require("P1's engine slot was removed", results[0].Slot == -1);
        Check("eliminated P1 retains last form", results[0], "Sheik", "Sk", 0x7C850);

        // A new plan with no valid form yet starts from its own picks.
        plan = new TerrasmashMatchPlan { Kinds = plan.Kinds, CharKinds = plan.CharKinds };
        s.OtherStates[1] = Fighter(0);
        ResultsSystem.Step(plan, s);
        Check("new match clears P4's old form", ResultsSystem.Results()[3], "Sheik", "Sk", 0x7C850);

        Require("Sudden Death starts after a tie", ResultsSystem.StartSuddenDeath());
        s.OtherStates[1] = Fighter(19);
        MeleeModesNative.Matches[0].StocksLeft = MeleeModesNative.Matches[3].StocksLeft = 0;
        ResultsSystem.Step(plan, s);
        var settled = ResultsSystem.FlowPlayers();
        Require("Sudden Death ends with P4 as winner", settled.Length == 4 && settled[3].Winner);
        if (settled.Length == 4)
            Check("Sudden Death winner's last form", settled[3], "Zelda", "Zd", 0x7C851);

        Console.WriteLine(_failures == 0 ? "TEST PASS results forms by port" : $"TEST FAIL results forms by port ({_failures})");
        return _failures == 0 ? 0 : 1;
    }

    private static MtbFighterState Fighter(int kind) => new() { Exists = 1, FighterKind = kind };

    private static void Check(string label, ResultPlayer player, string name, string code, int voice)
    {
        int idx = MeleeRoster.IndexOfCss(player.CharKind);
        Require($"{label}: expected {name}/{code}/{voice:X}, got CSS {player.CharKind}",
            player.Present && idx >= 0 && MeleeRoster.All[idx].Display == name
            && MeleeRoster.CodeOfCss(player.CharKind) == code && MatchEndTiming.NameVoice(player.CharKind) == voice);
    }

    private static void Require(string label, bool yes)
    {
        if (yes) return;
        Console.WriteLine("FAIL " + label);
        _failures++;
    }
}
