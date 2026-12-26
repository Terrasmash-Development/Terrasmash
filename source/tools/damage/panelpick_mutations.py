# SPDX-License-Identifier: GPL-3.0-or-later
"""lote FF: the Y panel's pick while engine partners play (S20-H1, S20-H2). Each control puts one rule back the way it must not be; the
panelpick suite must fail for each of them."""


def mutations():
    pick = "Common/Players/MeleePlayer.Selection.cs"
    pads = "Common/Engine/LocalPads.cs"
    suite = "panelpick"
    return [
        # S20-H1 as it was: the panel links no controller
        ("fp-no-link", suite, pick, "LocalPads.LinkPanelTerrarian(MeleeMatchSetup.Current, TerrasmashSystem.Plan); // tp1-panel-link", "{ } // tp1-panel-link"),
        # linked, but the plan alone says who is a Terrarian match: the links are never read
        ("fp-plan-only", suite, pads, "=> plan != null && (plan.Port0IsTerrarian || ReferenceEquals(plan, _panelPlan)); // tp1-panel-match",
         "=> plan != null && plan.Port0IsTerrarian; // tp1-panel-match"),
        # picking the Terrarian again takes the fighter's old controller back from the one linked since
        ("fp-again", suite, pick, "if (wasFighter) // tp1-panel-again", "if (true) // tp1-panel-again"),
        # the local fighter's own port counted as a partner
        ("fp-local", suite, pads, "plays[p] = p == 0 || (p != local && plan.Kinds[p] == PortKind.Human && plan.CharKinds[p] >= 0); // tp1-panel-local",
         "plays[p] = p == 0 || (plan.Kinds[p] == PortKind.Human && plan.CharKinds[p] >= 0); // tp1-panel-local"),
        # a partner whose controller is gone at the pick can never link one again
        ("fp-gone", suite, pads, "withController[p] = indices[p] >= 0 || (p > 0 && plan.PadOf[p] >= 0); // tp1-panel-gone",
         "withController[p] = indices[p] >= 0; // tp1-panel-gone"),
        # S20-H2 as it was: the mount stays and Terraria keeps the player
        ("fp-mounted", suite, pick, "Player.mount.Dismount(Player); // fp-dismount", "// fp-dismount"),
        # round 2: each other thing Terraria lets go of, not let go
        ("fp-hooks", suite, pick, "Player.RemoveAllGrapplingHooks(); // fp-hooks", "// fp-hooks"),
        ("fp-rope", suite, pick, "Player.pulley = false; // fp-rope", "// fp-rope"),
        ("fp-bed", suite, pick, "Player.sleeping.StopSleeping(Player); // fp-bed", "// fp-bed"),
        ("fp-chair", suite, pick, "Player.sitting.SitUp(Player); // fp-chair", "// fp-chair"),
        # a fighter picked over a Terrarian that Terraria keeps, next to partners
        ("fp-dead", suite, pick, "Player.dead // fp-dead", "false // fp-dead"),
        ("fp-shimmer", suite, pick, "|| Player.shimmering || Player.HasBuff(BuffID.Shimmer) // fp-shimmer", "// fp-shimmer"),
        ("fp-tongue", suite, pick, "|| Player.tongued || Player.HasBuff(BuffID.TheTongue); // fp-tongue", "; // fp-tongue"),
        # the lab's picks and the screen's hand-over skip the panel's button
        ("fp-wait", suite, pick, "if (PickWaits) return; // fp-wait", "// fp-wait"),
        # the panel's button picks without asking
        ("fp-button", suite, "Common/UI/CharacterSelectState.cs", ".PickWaits) // fp-button", ".TerrarianSelected && false) // fp-button"),
        # the character screen's fighter Start goes ahead over a Terrarian that Terraria keeps
        ("fp-start", suite, "Common/UI/Css/CssSystem.cs", ".PickWaits) // fp-start", ".TerrarianSelected && false) // fp-start"),
        # a new way for Terraria to hold the player, with no rule for it
        ("fp-new-state", suite, "Common/Players/MeleePlayer.cs", "|| Player.pulley\n", "|| Player.pulley || Player.webbed\n"),
    ]
