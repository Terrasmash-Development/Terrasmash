# SPDX-License-Identifier: GPL-3.0-or-later
"""css-start-ready: START with a human door left without a fighter (finding 1), with P1 as CPU / NA (finding 2), and the rule that only a door somebody used can hold the start back (a pad that is merely connected, or that repeats another pad, is not a player). Each control puts one rule back and the css suite must fail."""


def mutations():
    session = "Common/UI/Css/CssSession.cs"
    css_input = "Common/UI/Css/CssInput.cs"
    human = "if (h.Kind == PortKind.Human && h.Joined && !h.HasFighter) // css-start-human"
    used = "if (!p.Used && (pressed != PadButton.None || dx != 0f || dy != 0f || f.PointerMoved) && !Mirrored(p.Index)) // css-start-used"
    join = "if (byPlayer) door.Used = true; // css-start-join"
    cycle = "door.Used = true;   // css-start-cycle: a hand set the door to HMN"
    return [
        # finding 1: a human door that is here and has no fighter no longer holds Start back (the old rule: any human with a fighter was enough)
        ("css-start-human", "css", session, human, "if (false) // css-start-human"),
        # a human door WITHOUT a hand (its controller was never joined or is gone) blocks too
        ("css-start-hand", "css", session, human, "if (h.Kind == PortKind.Human && !h.HasFighter) // css-start-human"),
        # a CPU door without a fighter blocks too (a CPU never kept the banner off)
        ("css-start-cpu", "css", session, human, "if (h.Kind != PortKind.Closed && h.Joined && !h.HasFighter) // css-start-human"),
        # a connected pad nobody touched blocks (the first version of this task: every Human door with a hand counted)
        ("css-start-idle", "css", session, human, "if (h.Kind == PortKind.Human && h.HasHand && !h.HasFighter) // css-start-human"),
        # the touch is never recorded: a pad that pressed a button or moved its hand never holds the start back
        ("css-start-used", "css", session, used, "if (false) // css-start-used"),
        # every frame of a connected pad counts as a touch (the press, dead-zone and mirror tests dropped): an untouched pad is a player
        ("css-start-used-always", "css", session, used, "if (!p.Used) p.Used = true; // css-start-used"),
        # a join never records the player (a press, the Z split) / a plug-in alone records one
        ("css-start-join-never", "css", session, join, "// css-start-join"),
        ("css-start-join-plug", "css", session, join, "door.Used = true; // css-start-join"),
        # a hand that sets a door to HMN with the tab does not make it used
        ("css-start-cycle", "css", session, cycle, "// css-start-cycle"),
        # the mirror test: a duplicate pad (Steam Input) that repeats the real pad counts as a player (the second version of this task)
        ("css-start-mirror-off", "css", session, " && !Mirrored(p.Index)) // css-start-used", ") // css-start-used"),
        # ... only when it repeats the very same frame (a duplicate that lags a frame or two is a player)
        ("css-start-mirror-window", "css", session, "private const int MirrorWindow = 3; // css-start-mirror-window", "private const int MirrorWindow = 1; // css-start-mirror-window"),
        # ... every other pad counts as a mirror (a second REAL pad that moves on its own never becomes a player)
        ("css-start-mirror-all", "css", session, "if (other.Valid && other.Same(me)) // css-start-mirror", "if (other.Valid) // css-start-mirror"),
        # ... compared on the merged frame (keyboard keys included) instead of the controller's own state
        ("css-start-mirror-merged", "css", session,
         "new PadState { Valid = true, Held = g.PadHeld, X = g.PadStickX, Y = g.PadStickY } // css-start-mirror-pad",
         "new PadState { Valid = true, Held = g.Held, X = g.StickX, Y = g.StickY } // css-start-mirror-pad"),
        # a different controller behind the door does not clear the use / a join forgets the pad it joined with (the host's next SetHand then clears it)
        ("css-start-pad", "css", session, "p.Used = false; // css-start-pad", "p.Used = p.Used; // css-start-pad"),
        ("css-start-join-pad", "css", session, "door.LastPad = padIndex; // css-start-join-pad", "// css-start-join-pad"),
        # back from the stage select: a human that held a fighter at the opening is not counted as used
        ("css-start-resume", "css", session, "p.Used = kind == PortKind.Human && p.TokenPlaced; // css-start-resume", "p.Used = false; // css-start-resume"),
        # CssHost's plug-in / press decision (CssInput.FreePadAction): a plug-in counts as a press / a press counts as a plug-in
        ("css-start-plug-as-press", "css", css_input,
         "return free && plugged && multiplayerAllowed ? FreePadJoin.Plugged : FreePadJoin.None; // css-start-plug",
         "return free && plugged && multiplayerAllowed ? FreePadJoin.Pressed : FreePadJoin.None; // css-start-plug"),
        ("css-start-press-as-plug", "css", css_input, "return FreePadJoin.Pressed; // css-start-press", "return FreePadJoin.Plugged; // css-start-press"),
        # finding 2: P1 as CPU or NA starts again, and the first human with a fighter takes the local slot
        ("css-start-p1", "css", session,
         "if (Ports[0].Kind != PortKind.Human || !Ports[0].HasFighter) // css-start-p1",
         "if (false) // css-start-p1"),
        # the guard too wide: a lone P1 (human, with a fighter) is refused unless P2 has a fighter as well
        ("css-start-p1-wide", "css", session,
         "if (Ports[0].Kind != PortKind.Human || !Ports[0].HasFighter) // css-start-p1",
         "if (Ports[0].Kind != PortKind.Human || !Ports[0].HasFighter || !Ports[1].HasFighter) // css-start-p1"),
    ]
