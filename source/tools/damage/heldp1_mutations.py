# SPDX-License-Identifier: GPL-3.0-or-later
"""lote GG: Terraria holds a fighter P1 while engine partners play. Each control takes one rule away; heldp1 must fail for each."""


def mutations():
    suite = "heldp1"
    held = "Common/Engine/EngineDriver.Held.cs"
    sel = "Common/Engine/EngineDriver.Selection.cs"
    match = "Common/Terrasmash/TerrasmashMatch.cs"
    return [
        ("gg-call", suite, "Common/Players/MeleePlayer.cs", "if (EngineConfig.Enabled && !Player.dead) EngineDriver.HoldLocal(Player);", ""),
        ("gg-mark", suite, held, "_session.LocalHeld = true;", "_session.LocalHeld = false;"),
        ("gg-step", suite, held, "StepCompanions(p);", "{ }"),
        ("gg-ui", suite, held, "&& (MeleeCursorSystem.Active", "&& false && (MeleeCursorSystem.Active"),
        ("gg-draw-step", suite, sel, "|| HeldBehindUi ", ""),
        ("gg-resync-unmoved", suite, held, "_session.LocalHeld || Vector2", "Vector2"),
        ("gg-resync-fresh", suite, held, "&& !_session.LocalHeld && HasCompanions", "&& HasCompanions"),
        ("gg-resync-unwired", suite, "Common/Engine/EngineDriver.cs", "if (!Resync(p))", "if (!SpawnAt(p, \"resync\"))"),
        ("gg-detach-clear", suite, sel, "_session.LocalHeld = false;   // HoldLocal", "// HoldLocal"),
        ("gg-rejoin-clear", suite, sel, "_session.LocalHeld = false;\n            _session.CharKind = kind;", "_session.CharKind = kind;"),
        ("gg-new-session", suite, "Common/Engine/EngineSession.cs", "LocalDetached = LocalHandOverSeen = LocalHeld = false;",
         "LocalDetached = LocalHandOverSeen = false;"),
        ("gg-life", suite, "Common/Modes/MatchLife.cs", "_slots[0] = slot0;", "{ }"),
        ("gg-life-unwired", suite, "Common/Modes/MeleeModes.cs", ", s.LocalHeld));", "));"),
        ("gg-referee", suite, "Common/Engine/CpuDummies.cs", "if (s.LocalHeld)\n", "if (false)\n"),
        ("gg-anchor", suite, match, "if (_anchorFightOver || s.LocalHeld)", "if (_anchorFightOver)"),
        ("gg-dead-time", suite, match, "if (slot == 0 && s.LocalHeld) continue;", ""),
        ("gg-time", suite, match, "&& !EngineDriver.LocalHeld)", ")"),
        ("gg-new-round", suite, "Common/BossRush/BossRushSystem.cs", "(EngineDriver.Active(p) || EngineDriver.LocalHeld)", "EngineDriver.Active(p)"),
        ("gg-hit", suite, "Common/Combat/HitBridgePlayer.cs", "if (EngineDriver.LocalHeld && ", "if (false && "),
        ("gg-pads", "panelpick", "Common/Engine/LocalPads.cs", "s.LocalDetached && !s.LocalHeld, MeleeControls", "s.LocalDetached, MeleeControls"),
    ]
