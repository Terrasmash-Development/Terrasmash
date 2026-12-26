# SPDX-License-Identifier: GPL-3.0-or-later
"""fix-1225-t (O16-H2, H3, H4, H6): friends' controllers around the select screen (CssSlotsTests.cs). Each control puts one rule back the way it
was, or the way it must not be; the cssslots suite must fail for each. The game's lines the suite reads as text are checked by cutting them."""


def jobs(common):
    out = [("cssslots-new", "cssslots", [common], 0)]
    for check in ("join", "back", "player", "save", "load", "players", "seats"):
        out.append((f"cssslots-glue-{check}-control", "cssslots", [common, check], 1))
    return out


def mutations():
    slots = "Common/Input/ControllerSlots.cs"
    gate = "Common/Input/ControllerJoinGate.cs"
    setup = "Common/Multiplayer/MeleeMatchSetup.cs"
    host = "Common/UI/Css/CssHost.cs"
    inputs = "Common/UI/Css/CssInput.cs"
    session = "Common/UI/Css/CssSession.cs"
    suite = "cssslots"
    return [
        # H2: a player's controller that is back is taken for a new one (its Start opens the select screen)
        ("cs-gate-seat", suite, gate, "_pending &= ~pad; // join-seat", "{ } // join-seat"),
        ("cs-gate-players", suite, gate, "_pending &= ~players; // join-players", "// join-players"),
        # H2: back in its slot only by the lowest free one, or P1's own never given back by the ports
        ("cs-slot-returns", suite, slots, "slot = s; // slot-returns", "{ } // slot-returns"),
        ("cs-own-pad", suite, setup, "if (own >= 0) // own-pad-back", "if (false) // own-pad-back"),
        # a blip counts as a new player (it opens the door P1 closed)
        ("cs-same-player", suite, slots, "player = _player[slot]; // same-player", "player = 0; // same-player"),
        # H3: the answer "already in" is thrown away (a player behind an NA door cannot join again)
        ("cs-reopen", suite, host, "OpenDoor(s, slot, k); // slots-reopen", "{ } // slots-reopen"),
        # H3: controllers 4 to 7 with a slot are never asked
        ("cs-free-eight", suite, inputs, "freeMask = connectedMask & ~used; // free-every-pad", "freeMask = connectedMask & 0xF & ~used; // free-every-pad"),
        # H3: P1's click cannot open the door of a slot's controller
        ("cs-tab-slot", suite, session, "(door.PadConnected || door.PadWaiting) && HumanPads); // tab-slot-pad", "door.PadConnected && HumanPads); // tab-slot-pad"),
        # H4: a slot under a CPU door is given
        ("cs-cpu-door", suite, slots, "int skip = cpuDoors; // css-cpu-door", "int skip = 0; // css-cpu-door"),
        # H6: any change of the slots applies every slot to its door
        ("cs-own-change", suite, setup, "|| player != _slotPlayer[p]; // slots-own-change", "|| player != _slotPlayer[p] || slots.Version != 0; // slots-own-change"),
        # the first join through the slots takes the place of a player of the automatic ports
        ("cs-adopt", suite, slots, "Adopt(view, hands); // css-adopt", "{ } // css-adopt"),
        # a friend becomes P1's second hand
        ("cs-keyboard-p1", suite, slots, "skip |= 1; // css-keyboard-p1", "{ } // css-keyboard-p1"),
        # a friend takes the slot of a player whose controller is back
        ("cs-reserved", suite, slots, "skip |= 1 << back; // css-reserved", "{ } // css-reserved"),
        # a cancelled screen leaves its joins in the slots, or undoes the Controllers screen's
        ("cs-restore", suite, setup, "Slots?.Load(s.Slots); // restore-slots", "// restore-slots"),
        ("cs-settle", suite, slots, "=> _settled = Version; // slots-settle", "{ } // slots-settle"),
        # a refused controller is told nothing
        ("cs-says", suite, host, "s.Say(why); // join-says", "// join-says"),
        ("cs-closed-says", suite, session, "Say(ClosedDoorNotice(hand.Index)); // closed-door-says", "{ } // closed-door-says"),
        # fix-1225-aa: LB + RB only with the slots in charge; the screen reads over the frame's read
        ("cs-pair", suite, host, "_freeAction[k] = CssInput.FreePadJoin.Pressed; // css-pair", "{ } // css-pair"),
        # astra-m2: one press on a pad Windows shows twice opens two doors
        ("cs-echo", suite, host, "asks = _echo.Step(MeleeGamepads.Devices, edges, asks, playing); // css-echo", "_echo.Step(MeleeGamepads.Devices, edges, asks, playing); // css-echo"),
        # astra-m4: the screen reads a set up controller's fight actions; or closes with its pause button held
        ("cs-own-buttons", suite, host, "ToMeleePad(MeleeGamepads.Get(k).Unmapped(), MapOf(k))", "ToMeleePad(MeleeGamepads.Get(k), MapOf(k))"),
        ("cs-mapped-pause", suite, host, "((pad.Buttons | pad.Unmapped().Buttons) & watched)", "(pad.Unmapped().Buttons & watched)"),
        ("cs-same-read", suite, host, "if (MeleeGamepads.Reads == _readSeen) // css-same-read", "if (true) // css-same-read"),
        # fix-1225-aa: the keyboard player's placeholder index is the friend's on the screen; and it is not given back afterwards
        ("cs-screen-p1", suite, setup, "_ports[0].XInputIndex = -1; // screen-keyboard-p1", "{ } // screen-keyboard-p1"),
        ("cs-screen-back", suite, setup, "_ports[0].XInputIndex = IndexForPort0(0, friends); // screen-p1-back", "{ } // screen-p1-back"),
        # fix-1225-aa round 3: a pad plugged in opens a door by itself for a keyboard P1; the start leaves it in no hand; the snapshot and the
        # door put back to HMN give P1 the friend's index again
        ("cs-plug-waits", suite, host, "continue; // css-plug-waits", "{ } // css-plug-waits"),
        ("cs-start-p1", suite, host, "s.SetHand(0, k); // start-p1-pad", "{ } // start-p1-pad"),
        ("cs-restore-p1", suite, setup, "_ports[0].XInputIndex = IndexForPort0(joined); // restore-p1-joined", "{ } // restore-p1-joined"),
        ("cs-screen-again", suite, setup, "return -1; // screen-keyboard-again", "{ } // screen-keyboard-again"),
        # int-1225-b: a keyboard P1 gets the pad of a friend set to NA or CPU, or Steam's copy of P2's; the press is forgotten; or, alone, he loses
        # the pad he pressed A on
        ("cs-friends-pad", suite, setup, "if ((friends & (1 << k)) == 0) // p1-not-a-friends", "if (true) // p1-not-a-friends"),
        ("cs-pad-asked", suite, host, "_asked |= 1 << k; // pad-asked", "{ } // pad-asked"),
        ("cs-start-friends", suite, host, "mine.ScreenClosed(FriendsPads()); // start-friends", "mine.ScreenClosed(); // start-friends"),
        ("cs-p1-alone", suite, setup, "return alone && pressed >= 0 ? pressed : free; // p1-alone", "return free; // p1-alone"),
        # fix-1225-ee H4: a screen opened with no plan forgets the last Start's costumes, or leaves equal fighters in the same one
        ("cs-costume-back", suite, host, "cell >= 0 && cell == _startCell[i] ? _startCostume[i] : 0); // h4-costume", "0); // h4-costume"),
        ("cs-costume-open", suite, session, "SettleCostumes(); // h4-settle", "{ } // h4-settle"),
        # fix-1225-ee H6: the Sheik rule reads the frame before for the ports after the one that pressed Start
        ("cs-sheik-frame", suite, session, "HeldAtStart[i] = _heldNow[i]; // h6-held", "HeldAtStart[i] = Ports[i].Present ? Ports[i].PrevHeld : PadButton.None; // h6-held"),
    ]
