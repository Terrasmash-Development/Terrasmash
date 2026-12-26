// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Hud;

internal static class HudBossLivesTests
{
    private static int _failures;

    private static int Main()
    {
        TerrasmashSystem.Mode = TerrasmashMode.BossRush;
        BossRushSystem.StaminaMode = true;
        MeleeModes.AppliedRules = MatchRules.Stamina;
        var s = new EngineSession();
        for (int slot = 0; slot < 4; slot++)
        {
            s.Specs[slot] = new SlotSpec { Human = slot != 3 };
            Set(slot, lives: slot == 2 ? 2 : 3, hp: 150);
            MeleeCore.States[slot].Exists = 1;
        }
        s.State = MeleeCore.States[0];
        HudSystem.Step(s);
        Check("P1 with three, full HP", 0, 3, 150);
        Check("P4 on engine slot 1 with three, full HP", 1, 3, 150);
        Check("P2 on engine slot 2 has its own two", 2, 2, 150);
        Check("CPU uses native stocks in Boss Rush", 3, 1, 150);
        Set(1, 3, 73);
        HudSystem.Step(s);
        Check("damage changes HP", 1, 3, 73);
        Set(1, 2, 0, HudSlotDriver.StateEliminated);
        HudSystem.Step(s);
        Check("KO drops one life", 1, 2);
        Check("KO starts one loss animation", HudSystem.At(1)?.Stocks.LostThisFrame[2] == true);
        var waiting = HudSystem.At(1);
        MeleeModesNative.HasMatch[1] = false;
        MeleeCore.States[1] = default;
        for (int frame = 0; frame < 180; frame++)
            HudSystem.Step(s);
        Check("row holds steady during the respawn wait", 1, 2);
        Check("same panel through missing reads and one loss animation", ReferenceEquals(waiting, HudSystem.At(1))
            && waiting.Stocks.Anim[2] == 10 && !waiting.Stocks.LostThisFrame[2]);
        Set(1, 2, 150, HudSlotDriver.StateRebirth);
        MeleeCore.States[1].Exists = 1;
        HudSystem.Step(s);
        Check("respawn restores HP, keeps two lives", 1, 2, 150);
        Set(1, 3, 150);
        HudSystem.Step(s);
        Check("boss reward restores a life", 1, 3, 150);
        Set(2, 0, 0, HudSlotDriver.StateEliminated);
        HudSystem.Step(s);
        Check("out of lives shows zero", 2, 0);

        HudSystem.NewMatch();
        BossRushSystem.StaminaMode = false;
        MeleeModes.AppliedRules = MatchRules.Smash;
        Set(1, 3, 0, stocks: 4, stamina: false);
        HudSystem.Step(s);
        Check("Boss Rush Stock uses native stocks", 1, 4);
        HudSystem.NewMatch();
        TerrasmashSystem.Mode = TerrasmashMode.Stamina;
        BossRushSystem.StaminaMode = true;
        MeleeModes.AppliedRules = MatchRules.Stamina;
        Set(1, 3, 112);
        HudSystem.Step(s);
        Check("ordinary Stamina uses native stocks", 1, 1, 112);
        HudSystem.NewMatch();
        TerrasmashSystem.Mode = TerrasmashMode.Stock;
        MeleeModes.AppliedRules = MatchRules.Smash;
        Set(1, 3, 0, stocks: 4, stamina: false);
        HudSystem.Step(s);
        Check("ordinary Stock uses native stocks", 1, 4);
        // The Terrarian's start while P2 lies at 0 HP: the partners are created and the stand-in P1 leaves before the first step.
        HudSystem.NewMatch();
        TerrasmashSystem.Mode = TerrasmashMode.Stamina;
        MeleeModes.AppliedRules = MatchRules.Stamina;
        MeleeModes.CarriedSlots = 0;
        s.LocalDetached = true;
        Set(1, 3, 12);
        HudSystem.Step(s);
        Set(1, 3, 0, HudSlotDriver.StateEliminated);
        HudSystem.Step(s);
        HudSystem.Step(s);
        Check("at 0 HP the digits fly off", HudSystem.At(1)!.Panel.Explode);
        HudSystem.Creating();
        HudSystem.ReleaseLocal(joined: false);
        Set(1, 3, 150);
        HudSystem.Step(s);
        Check("the next match shows P2's number again", !HudSystem.At(1)!.Panel.Explode && HudSystem.At(1)!.Panel.DamagePercent == 150);
        // P1 joins a match that goes on: P2's panel is not made again.
        Set(1, 3, 90);
        HudSystem.Step(s);
        var going = HudSystem.At(1);
        HudSystem.Creating();
        s.LocalDetached = false;
        HudSystem.ReleaseLocal(joined: true);
        HudSystem.Step(s);
        Check("a fighter P1 joining keeps the others' panels", ReferenceEquals(going, HudSystem.At(1)));
        Console.WriteLine(_failures == 0 ? "TEST PASS Boss Rush Stamina HUD" : $"TEST FAIL Boss Rush Stamina HUD ({_failures})");
        return _failures == 0 ? 0 : 1;
    }

    private static void Set(int slot, int lives, int hp, int state = 0, int stocks = 1, bool stamina = true)
    {
        BossRushSystem.Lives[slot] = lives;
        MeleeModesNative.HasMatch[slot] = true;
        MeleeModesNative.Matches[slot] = new()
        {
            HpLeft = hp, PlayerState = state, StocksLeft = stocks, FlagsB2 = stamina ? 1 : 0,
            StaminaDead = stamina && state == HudSlotDriver.StateEliminated ? 1 : 0
        };
    }

    private static void Check(string name, int slot, int stocks, int hp = -1)
    {
        var panel = HudSystem.At(slot);
        Check($"{name}: expected {stocks} stocks / HP {hp}, got {panel?.Stocks.Stocks} / {panel?.Panel.DamagePercent}",
            panel != null && panel.Stocks.Mode == 0 && panel.Stocks.Stocks == stocks
            && (hp < 0 || panel.Stamina && panel.Panel.DamagePercent == hp)
            && Enumerable.Range(1, stocks).All(icon => !panel.Stocks.Hidden[icon]));
    }

    private static void Check(string name, bool yes)
    {
        if (yes) return;
        Console.WriteLine("FAIL " + name);
        _failures++;
    }
}
