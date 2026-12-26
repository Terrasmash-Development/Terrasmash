# SPDX-License-Identifier: GPL-3.0-or-later
"""graves-1225: the Terrarian of a visit only, and the life after the panel's hand-over. Each control takes one rule away; terravisit must fail."""


def mutations():
    suite = "terravisit"
    visit = "Common/Players/TerrarianVisit.cs"
    pick = "Common/Players/MeleePlayer.Selection.cs"
    player = "Common/Players/MeleePlayer.cs"
    driver = "Common/Engine/EngineDriver.cs"
    return [
        ("tv-multiplayer", suite, visit, "Active = !singlePlayer && !chosen;", "Active = false;"),
        ("tv-back", suite, visit, "terrarian && !Active;\n\t\t\tActive", "terrarian;\n\t\t\tActive"),
        ("tv-saved", suite, visit, "Saved(bool terrarian) => terrarian && !Active;", "Saved(bool terrarian) => terrarian;"),
        ("tv-pick", suite, pick, "if (!EngineDriver.FightersPlayHere) return; // tv-pick", ""),
        ("tv-chosen", suite, pick, "if (EngineDriver.FightersPlayHere) _visit.Chosen(); // tv-chosen", ""),
        ("tv-chosen-mp", suite, pick, "if (EngineDriver.FightersPlayHere) _visit.Chosen();", "_visit.Chosen();"),
        ("tv-begin", suite, pick, "_visit.Begin();", ""),
        ("tv-save-unwired", suite, player, "_visit.Saved(TerrarianSelected); // tv-save", "TerrarianSelected;"),
        ("tv-enter-unwired", suite, player, "TerrarianSelected = _visit.Enter(TerrarianSelected, Main.netMode == NetmodeID.SinglePlayer); // tv-enter", ""),
        ("tv-tell-early", suite, player, "_tellMultiplayer && !Terraria.Main.gameMenu && ", "_tellMultiplayer && "),
        ("tv-tell-lost", suite, player, "_tellMultiplayer = _visit.Active; // tv-tell-later", "_tellMultiplayer = false; // tv-tell-later"),
        ("tv-engine-unwired", suite, player, "if (EngineDriver.NeverPlayed && StandInForTheEngine()) // tv-engine", "if (false)"),
        ("tv-played", suite, driver, "=> _gaveUp && !_playedHere;", "=> _gaveUp;"),
        ("tv-other-fighter", suite, driver, "_playedHere = false;   // another fighter: his files may be the ones missing", "{ }"),
        ("tv-panel", suite, "Common/UI/CharacterSelectState.cs", " || !EngineDriver.FightersPlayHere)", ")"),
        ("tv-rejoin-life", suite, "Common/Engine/EngineDriver.Selection.cs", "_session.LocalHandOverSeen = false; // rj-done", ""),
    ]
