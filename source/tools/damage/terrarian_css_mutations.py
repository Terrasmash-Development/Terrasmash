# SPDX-License-Identifier: GPL-3.0-or-later
"""terrarian-p1 (the Terrarian in the character screen, phase 1). Each control puts one rule back the way it must not be (the bug a
review found, or the rule removed) in the real source; the terrarian-css suite must fail for each of them."""


def mutations():
    pick = "Common/UI/Css/TerrarianPick.cs"
    start = "Common/UI/Css/TerrarianStart.cs"
    pads = "Common/Input/TerrarianPads.cs"
    ident = "Common/Input/PadIdentity.cs"
    devices = "Common/Input/PadDevices.cs"
    gamepads = "Common/Input/MeleeGamepads.cs"
    session = "Common/UI/Css/CssSession.cs"
    grid = "Common/UI/Css/CssGrid.cs"
    match = "Common/UI/Css/CssMatchStart.cs"
    rules = "Common/Engine/CpuDummyRules.cs"
    cssstart = "Common/UI/Css/CssStart.cs"
    suite = "terrarian-css"
    return [
        # P2-P4 (and a CPU P1) may rest a token on the Terrarian: the user's rule "que P2 a P4 no puedan elegir al Terrariano"
        ("tp1-owner", suite, pick, "public static bool OwnerMay(int port, PortKind kind) => port == 0 && kind == PortKind.Human; // tp1-owner",
         "public static bool OwnerMay(int port, PortKind kind) => kind == PortKind.Human; // tp1-owner"),
        # the Terrarian in Boss Rush (review 1: its referee needs a local fighter) and the other modes
        ("tp1-mode", suite, pick, "public static bool ModeAllows(TerrasmashMode mode, bool pvp = false) => mode == TerrasmashMode.Terrasmash || (pvp && mode == TerrasmashMode.Stock); // tp1-mode",
         "public static bool ModeAllows(TerrasmashMode mode, bool pvp = false) => mode == TerrasmashMode.Terrasmash || (pvp && mode == TerrasmashMode.Stock) || mode == TerrasmashMode.BossRush; // tp1-mode"),
        # a plan (old, edited, another mode) keeps the Terrarian anywhere
        ("tp1-clean", suite, pick, "if (OwnerMay(port, kinds[port]) && ModeAllows(mode, pvp)) // tp1-clean", "if (true) // tp1-clean"),
        # review 1: opening without a resumed plan ignores the saved Terrarian
        ("tp1-open", suite, pick, "if (terrarianSelected && ModeAllows(mode, pvp)) // tp1-open", "if (false) // tp1-open"),
        # Ready does not hold the Terrarian / holds him only with the fighters' pad lock (review 1: the engine's start lock leaves it off)
        ("tp1-ready-hold", suite, pick, "=> terrarianSelected && readyPhase; // tp1-ready-hold", "=> false && readyPhase; // tp1-ready-hold"),
        ("tp1-ready-flag", suite, match, "TerrarianHeld = countdownReady; // tp1-ready-flag", "TerrarianHeld = countdownReady && !nativeLockArmed; // tp1-ready-flag"),
        # the random corner may roll the Terrarian
        ("tp1-random", suite, session, "Place(hand, token, Random(Cells.Length), randomCorner: true); // tp1-random",
         "Place(hand, token, Random(Cells.Length + 1), randomCorner: true); // tp1-random"),
        ("tp1-random-empty", suite, session, "Place(hand, hand, Random(Cells.Length), randomCorner: true); // tp1-random",
         "Place(hand, hand, Random(Cells.Length + 1), randomCorner: true); // tp1-random"),
        # review 1, the mirror finding: a duplicate pad's echo acts (places its door's token: a partner copying P1)
        ("tp1-mirror", suite, session, "if (p.Index > 0 && !p.Used) // tp1-mirror", "if (false) // tp1-mirror"),
        # review 1: the cell out of the hand's reach (a hit box the normal left limit cannot reach)
        ("tp1-cell", suite, grid, "new CssBox(left, doc.Hit.Left, doc.Hit.Top, doc.Hit.Bottom), // tp1-cell", "new CssBox(left, doc.Hit.Left - 3f, doc.Hit.Top, doc.Hit.Bottom), // tp1-cell"),
        # "slot 0 reads port 0": without the Terrarian's mark P2 is promoted into slot 0
        ("tp1-slot", suite, rules, "if (!cpu[0] && port0HoldsTheMatch) // tp1-slot", "if (false) // tp1-slot"),
        # review 1: closed doors resume on cell 0
        ("tp1-resume", suite, cssstart, "var cells = new[] { -1, -1, -1, -1 };   // a closed door, or no plan: no fighter (never cell 0)",
         "var cells = new int[CssSession.PortCount];"),
        # review 2: a start with partners ends the arena first (cannot be undone if the creation then fails)
        ("tp1-arena", suite, start, "if (host.ArenaLive) // tp1-arena", "if (false) // tp1-arena"),
        # reviews 1 and 2: a creation / partner / detach failure still publishes
        ("tp1-create", suite, start, "if (creation != PartnerCreation.Created) // tp1-create", "if (false) // tp1-create"),
        # a creation that never touched the engine is dropped as if it had (the previous engine state would be torn down for nothing)
        ("tp1-not-started", suite, start, "if (creation == PartnerCreation.NotStarted) // tp1-not-started", "if (false) // tp1-not-started"),
        ("tp1-missing", suite, start, "if (missing != 0) // tp1-missing", "if (false) // tp1-missing"),
        ("tp1-detach", suite, start, "else if (!host.DetachLocal()) // tp1-detach", "else if (!host.DetachLocal() && false) // tp1-detach"),
        # review 1: publishing before the creation (the first version's order)
        ("tp1-publish-early", suite, start, "string failure = null;", "string failure = null; host.Publish(plan, true);"),
        # review 2: Terraria's gamepad input keeps reading every controller while partners play / reads none at all
        ("tp1-filter", suite, pads, "=> inWorld && terrarianSelected && partnersPlay; // tp1-filter", "=> false && partnersPlay; // tp1-filter"),
        # review 3, H1: under the filter Terraria reads the real devices again (FNA's first connected one: a third pad, a partner's)
        ("tp1-vanilla", suite, pads, "return fnaIndex == 0 && p1Pad >= 0 && p1Connected ? VanillaSource.P1 : VanillaSource.None; // tp1-vanilla",
         "return VanillaSource.Real; // tp1-vanilla"),
        ("tp1-fallback", suite, pads, "=> filterActive && !filterInstalled; // tp1-fallback", "=> false; // tp1-fallback"),
        # review 3, H2: the fallback decided after the options window / Direct Controller Input exceptions (the first version's order)
        ("tp1-fallback-first", suite, pads,
         "if (BlockAllVanillaPads(filterActive, filterInstalled)) // tp1-fallback-first\n\t\t\t\treturn true;\n\t\t\tif (!anyConnected || optionsOpen || fancyUi || !direct)\n\t\t\t\treturn false;",
         "if (!anyConnected || optionsOpen || fancyUi || !direct)\n\t\t\t\treturn false;\n\t\t\tif (BlockAllVanillaPads(filterActive, filterInstalled)) // tp1-fallback-first\n\t\t\t\treturn true;"),
        # review 4, R4-2: "the mod's reader sees no controller" decided before the fallback (round 3's order)
        ("tp1-fallback-anyconnected", suite, pads, "if (dedServ || gameMenu)\n\t\t\t\treturn false;\n\t\t\t// Before",
         "if (dedServ || gameMenu || !anyConnected)\n\t\t\t\treturn false;\n\t\t\t// Before"),
        # review 6 / round 7, the device identity: two known identities count as the same / Steam's file not used for a virtual pad
        ("tp1-same-identity", suite, ident, "public bool SameAs(in PadIdentity o) => Known && o.Known && SameIds(o); // tp1-same-identity",
         "public bool SameAs(in PadIdentity o) => Known && o.Known; // tp1-same-identity"),
        ("tp1-steam-real", suite, ident, "&& (real.VendorId != 0 || real.ProductId != 0)) // tp1-steam-real", "&& false) // tp1-steam-real"),
        # ... the device tracker: no break after a stall / alt-tab (R6-2), an unknown identity kept across changes of the list (the strict
        # rule), a known one kept after a break whatever its identity / dropped although it is the same, Steam's copy as another device,
        # no move to the new index on a switch of reader (R6-1), the reader's wait taken as "every controller left"
        ("tp1-break", suite, devices, "bool brk = !_seen || _missed || nowMs - _lastMs > ContinuityGapMs || nowMs < _lastMs; // tp1-break",
         "bool brk = !_seen; // tp1-break"),
        ("tp1-unknown-strict", suite, devices, "else if (!brk && generation == _listGeneration[i]) // tp1-unknown-strict", "else if (true) // tp1-unknown-strict"),
        ("tp1-same-device", suite, devices, "if (now.SameAs(before)) // tp1-same-device", "if (true) // tp1-same-device"),
        ("tp1-same-device-kept", suite, devices, "if (now.SameAs(before)) // tp1-same-device", "if (false) // tp1-same-device"),
        # review 7 / round 8: the identity asked only after a break (R7-1), a failed answer after a break kept, Steam's copy offered to
        # another player's hold (R7-3), half an identity taken as known, the Steam file's loose parse, cache, partial read and error (R7-2, R7-4)
        ("tp1-ask-always", suite, devices, "PadIdentity now = Ask(identifier, route, i); // tp1-ask-always",
         "PadIdentity now = wasHere && !brk ? before : Ask(identifier, route, i); // tp1-ask-always"),
        ("tp1-unverified", suite, devices, "else if (!brk) // tp1-unverified", "else if (true) // tp1-unverified"),
        ("tp1-copy", suite, pads, "if (((taken | holding) & (1 << j)) != 0 && Copies(view, held, i, j)) // tp1-copy", "if (false) // tp1-copy"),
        ("tp1-known", suite, ident, "=> RealVendorId != 0 && RealProductId != 0; // tp1-known", "=> RealVendorId != 0 || RealProductId != 0; // tp1-known"),
        ("tp1-parse-complete", suite, ident, "if (slot >= 0 && sound && vid >= 1 && vid <= 0xFFFF && pid >= 1 && pid <= 0xFFFF && !slots.ContainsKey(slot)) // tp1-parse-complete",
         "if (slot >= 0 && !slots.ContainsKey(slot)) // tp1-parse-complete"),
        ("tp1-parse-header", suite, ident, "if (line.StartsWith(\"[\", StringComparison.Ordinal)) // tp1-parse-header",
         "if (line.StartsWith(\"[slot \", StringComparison.OrdinalIgnoreCase) && line.EndsWith(\"]\", StringComparison.Ordinal) && int.TryParse(line.Substring(6, line.Length - 7).Trim(), out _)) // tp1-parse-header"),
        ("tp1-steam-stamp", suite, ident, "if (_have && stamp == _stamp && length == _length) // tp1-steam-stamp", "if (_have) // tp1-steam-stamp"),
        ("tp1-steam-partial", suite, ident, "if (bytes == null || bytes.Length != length || !_stat(out DateTime after, out long lengthAfter) || after != stamp || lengthAfter != length) // tp1-steam-partial",
         "if (bytes == null) // tp1-steam-partial"),
        ("tp1-steam-error", suite, ident, "Forget(); // tp1-steam-error", "// tp1-steam-error"),
        ("tp1-rekey", suite, devices, "if (kindNow == 1 && kindBefore == 1) // tp1-rekey", "if (false) // tp1-rekey"),
        ("tp1-waiting", suite, gamepads, "waiting = Source is SystemGamepadSource system && system.Waiting; // tp1-waiting", "waiting = false; // tp1-waiting"),
        # ... the strict rule's generation: each change of the controller list missed
        ("tp1-gen-missed", suite, devices, "|| _missed // tp1-gen-missed", "|| false // tp1-gen-missed"),
        ("tp1-gen-route", suite, devices, "|| route != _route // tp1-gen-route", "|| false // tp1-gen-route"),
        ("tp1-gen-mask", suite, devices, "|| mask != _mask // tp1-gen-mask", "|| false // tp1-gen-mask"),
        ("tp1-gen-gap", suite, devices, "|| nowMs - _lastMs > UnobservedGapMs || nowMs < _lastMs; // tp1-gen-gap", "|| false; // tp1-gen-gap"),
        # ... the Start links a device nobody used / one device linked to two players
        ("tp1-used", suite, gamepads, "return _devices.Used(device) ? device : 0; // tp1-used", "return device; // tp1-used"),
        ("tp1-one-device", suite, pads, "if (d != 0 && _device[q] == d) // tp1-one-device", "if (false) // tp1-one-device"),
        # ... the explicit link: with two players lost (R6-1, step 6), for a keyboard P1, on a controller another player holds, without
        # the hold, the hold reaching the game
        ("tp1-relink-one", suite, pads, "if (lost != 0 && (lost & (lost - 1)) == 0) // tp1-relink-one", "if (lost != 0) // tp1-relink-one"),
        ("tp1-relink-keyboard", suite, pads, "if (_withController[p] && IndexOf(p, view) < 0) // tp1-relink-keyboard",
         "if (_plays[p] && IndexOf(p, view) < 0) // tp1-relink-keyboard"),
        ("tp1-relink-partner", suite, pads, "if (d == 0 || (taken & (1 << i)) != 0 // tp1-relink-partner", "if (d == 0 // tp1-relink-partner"),
        ("tp1-relink-hold", suite, pads, "if (candidate != 0 && ++_holdTicks >= HoldTicks) // tp1-relink-hold", "if (candidate != 0) // tp1-relink-hold"),
        # astra-m1: a controller with a saved mapping has no LB / its own buttons are not kept
        ("tp1-relink-mapped", suite, pads, "if (own.ActionMapped || gameCube) // tp1-relink-mapped", "if (false) // tp1-relink-mapped"),
        # astra-r2: L + Z links like L + R / the letters shown say what the controller is
        ("tp1-relink-z", suite, pads, "held &= ~Gesture; // tp1-relink-z", "// tp1-relink-z"),
        ("tp1-relink-letters", suite, pads, "if (own.ActionMapped || gameCube) // tp1-relink-mapped", "if (own.ActionMapped || own.Labels == FaceLabels.GameCube) // tp1-relink-mapped"),
        ("tp1-relink-own", suite, pads, "GamepadSample own = pad.Unmapped();\n\t\t\tGamepadButtons held", "GamepadSample own = pad;\n\t\t\tGamepadButtons held"),
        ("tp1-mute", suite, pads, "=> port >= 0 && port < Ports && _muted[port] ? -1 : IndexOf(port, view); // tp1-mute", "=> IndexOf(port, view); // tp1-mute"),
        # review 4, R4-3: a partial rebuild reported as a full one / the plan keeps naming who did not come back / identity not checked
        ("tp1-partial", suite, start, "if (lostFighterMatch == 0) // tp1-partial", "if (lostFighterMatch >= 0) // tp1-partial"),
        ("tp1-partial-partners", suite, start, "h.PublishWithout(lostPartners); // tp1-partial-partners", "// tp1-partial-partners"),
        ("tp1-same-participant", suite, start, "if (after == null || slot >= after.Length || !before[slot].SameParticipant(after[slot])) // tp1-same-participant",
         "if (after == null || slot >= after.Length || !after[slot].Live) // tp1-same-participant"),
        # review 1: the reserved controller is the last one the fighter read (stale)
        ("tp1-pad", suite, pads, "=> slot0Detached ? p1Assigned : fighterRead; // tp1-pad", "=> fighterRead; // tp1-pad"),
        # review 3, H3: a failed start rebuilds from what the attempt left (fresh lives, the attempt's fighters) / a lost partner set
        # leaves the old plan published
        ("tp1-put-back", suite, start, "h.PutBackBefore(); // tp1-put-back-fighter", "// tp1-put-back-fighter"),
        ("tp1-put-back-partners", suite, start, "h.PutBackBefore(); // tp1-put-back-partners", "// tp1-put-back-partners"),
        ("tp1-alone", suite, start, "h.PublishTerrarianAlone(); // tp1-alone", "// tp1-alone"),
        # review 3, H4 and H3: with slot 0 out the partners' percent KO / their life is skipped
        ("tp1-percent", suite, "Common/Modes/MatchLife.cs", "if (percentRules) // tp1-percent", "if (false) // tp1-percent"),
        ("tp1-keep-partners", suite, "Common/Modes/MatchLife.cs", "keepPartnersLife?.Invoke(); // tp1-keep-partners", "// tp1-keep-partners"),
        ("tp1-keep-slot0", suite, "Common/Modes/MatchLife.cs", "_slots[0] = hasSlot0 ? new SlotLife { Valid = true, Sm = slot0, Percent = percent0 } : default;",
         "_slots[0] = new SlotLife { Valid = true, Sm = slot0, Percent = percent0 };"),
    ]
