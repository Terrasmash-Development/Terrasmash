# SPDX-License-Identifier: GPL-3.0-or-later
"""controllers-screen (2026-10-23): the "Controllers" screen of Melee's mode menu. The jobs and the controls live here so other agents can add
their own blocks beside this one.

 1. Slots keyed by DEVICE; A or LB + RB on a controller that holds no slot takes the LOWEST free one; P1 on the game's controller by default,
    and P1 keeps its own device once the player changed anything (round 2, Sol S3).
 2. P1's hand: an X on every taken card removes that player (P1 too); B / Circle goes back from P1 ONLY (P2-P4's B does nothing).
 3. Steam Input's copy: two entries are one controller only when facts prove it (Steam's file names the model its virtual pad wraps and
    exactly one native entry is that model); then only one of them holds a slot. No timing (round 2, Sol S1 / S2).
    With two pads of the model nothing proves it: one press on both kinds of entry is one request (astra-m2, JoinEcho).
 4. A card lights up and grows only while its controller shows input (a three-frame fade; round 2, Sol S7).
 5. The match setup follows the slots once the player set them; the select screen joins by their order.
 6. The prompts follow P1 only; the menus' mouse hand shows only after the mouse MOVES, starts over on every screen, and is the cursor of
    every Melee menu (round 2, Sol S4 / S5); Terraria's cursor never over a Melee menu.
 7. Nothing allocated per frame by the screen's steps and draws (round 2, Sol S6).
 8. controller-pictures: the shipped pictures (Assets/UI/Controllers) by family, at the largest whole scale that fits their box (kept while a lit
    card grows), centred on whole pixels, point sampled; the stand-in shapes when one is missing; each picture loaded once.

Each control puts one rule back the way it must not be; the controllers suite must fail for each. The glue the suite reads as text is
checked by cutting one needle (controllers-glue-<check>-control).
"""


def jobs(common):
    out = [("controllers-new", "controllers", [common], 0)]
    for check in ("escape", "open", "paint", "follow", "prime", "cssjoin", "noplug", "p1family", "p1device", "vanilla", "handdraw", "screen",
                  "results", "stage", "csshand", "label", "link", "pictures", "point", "credits", "unmapped", "widescreen", "xinput-rest"):
        out.append((f"controllers-glue-{check}-control", "controllers", [common, check], 1))
    return out


def mutations():
    slots = "Common/Input/ControllerSlots.cs"
    screen = "Common/UI/Css/ControllersScreen.cs"
    hand = "Common/UI/Css/MenuHand.cs"
    setup = "Common/Multiplayer/MeleeMatchSetup.cs"
    menu = "Common/UI/Css/CssMenu.cs"
    suite = "controllers"
    return [
        # B from anybody: P2-P4's B would go back (and their A would press P1's hand)
        ("ctl-b-p1-only", suite, screen, "if (i != p1)\n\t\t\t\t\t\tcontinue; // b-p1-only", "if (false)\n\t\t\t\t\t\tcontinue; // b-p1-only"),
        # the HIGHEST free slot instead of the lowest
        ("ctl-join-lowest", suite, slots, "for (int s = 0; s < Count; s++) // join-lowest", "for (int s = Count - 1; s >= 0; s--) // join-lowest"),
        # the joins of a frame by index only (a Steam copy on a lower index would take the slot from its controller's own entry)
        ("ctl-join-natives-first", suite, screen, "if (!_asks[i] || view.IdentityAt(i).IsSteamVirtual != (pass == 1)) // join-natives-first",
         "if (!_asks[i] || pass == 1) // join-natives-first"),
        # a proven copy joins anyway
        ("ctl-copy-refused", suite, slots, "if (twin >= 0 && SlotOf(view.DeviceAt(twin)) >= 0) // copy-refused", "if (false) // copy-refused"),
        # a pair proven without checking that it is the only candidate (two Xbox pads and one Steam Xbox would be "one controller")
        ("ctl-twin-exactly-one", suite, slots, "return natives == 1 && virtuals == 1 ? other : -1; // twin-exactly-one", "return other; // twin-exactly-one"),
        # astra-o1: the automatic 16:9 switch online too
        ("ctl-widescreen-online", suite, "Common/Multiplayer/WidescreenMath.cs", "=> option && netMode == 0; // widescreen-online", "=> option; // widescreen-online"),
        # astra-m5: the first read is the rest position, whatever is held then
        ("ctl-rest-held", suite, "Common/Input/ControllerProfiles.cs", "if (away > HeldAtFirst) // rest-held", "if (false) // rest-held"),
        # astra-m4: Select taught to an action still is Select
        ("ctl-own-select", suite, "Common/Input/ControllerProfiles.cs", "if (Bindings[i] == button) // own-select", "if (false) // own-select"),
        # astra-m2: one press on a pad Windows shows twice takes two slots: on the screen, in the rule, or when one of the two arrives later;
        # and a press refused for ever instead of once
        ("ctl-screen-echo", suite, screen, "asks = _echo.Step(view, edges, asks, seated); // screen-echo", "_echo.Step(view, edges, asks, seated); // screen-echo"),
        ("ctl-join-echo", suite, slots, "if (first ? playerPressed : pressed) // join-echo", "if (false) // join-echo"),
        ("ctl-join-echo-wait", suite, slots, "|| _waited[index] >= Frames ? true : null; // join-echo-wait", "|| true ? true : null; // join-echo-wait"),
        ("ctl-join-echo-ever", suite, slots, "|| _waited[index] >= Frames ? true : null; // join-echo-wait", "? true : _waited[index] >= Frames ? false : null; // join-echo-wait"),
        # P1 keeps following the game's controller after the player changed the slots (Sol S3)
        ("ctl-explicit-p1", suite, slots, "P1Auto = false; // explicit-p1", "{ } // explicit-p1"),
        ("ctl-p1-keep", suite, slots, "if (!P1Auto || StateOf(0, view) == SlotState.Connected) // p1-keep", "if (StateOf(0, view) == SlotState.Connected) // p1-keep"),
        # fix-1225-h: P1's controller comes back and the one that covered for it keeps P1
        ("ctl-p1-returns", suite, slots, "if (!P1Auto || _home.Device == 0)\n\t\t\t\treturn -1;", "if (true)\n\t\t\t\treturn -1;"),
        # fix-1225-h: a controller that was already beside P1's counts as P1's coming back
        ("ctl-p1-beside", suite, slots, "|| (was.Beside & (1 << index)) != 0)", ")"),
        # P1 removing itself keeps following the game's controller (it comes straight back)
        ("ctl-remove-p1", suite, slots, "MakeExplicit(); // remove-p1", "Explicit = true; // remove-p1"),
        # the highlight held after the input (the old 10 frames)
        ("ctl-glow-now", suite, slots, "if (since == 0) // glow-now", "if (since <= 10) // glow-now"),
        # the highlight never goes out
        ("ctl-glow-off", suite, slots, "if (since > FadeFrames) // glow-off", "if (since > 1000) // glow-off"),
        # a button is not input for the highlight
        ("ctl-glow-buttons", suite, slots, "=> s.Connected && (s.Buttons != GamepadButtons.None // glow-buttons", "=> s.Connected && (false // glow-buttons"),
        # the highlight of the INDEX instead of the slot's controller
        ("ctl-glow-own", suite, screen, "SlotGlow.ShowsInput(input.Pads[k])); // glow-own", "SlotGlow.ShowsInput(input.Pads[s])); // glow-own"),
        # the X removes nobody
        ("ctl-x-remove", suite, screen, "if (x >= 0 && Slots.Remove(x)) // x-remove", "if (false && Slots.Remove(x)) // x-remove"),
        # a step allocates again (an array per frame)
        ("ctl-alloc", suite, screen, "PadButton[] held = _held;", "PadButton[] held = new PadButton[PadDeviceTracker.Slots];"),
        # the mouse hand without a real move (any look shows it)
        ("ctl-hand-move", suite, hand, "bool moved = Math.Abs(mouseX - _anchorX) >= MovePixels || Math.Abs(mouseY - _anchorY) >= MovePixels; // hand-move",
         "bool moved = true; // hand-move"),
        # a controller's use does not hide it
        ("ctl-hand-pad", suite, hand, "if (padUsed) // hand-pad", "if (false) // hand-pad"),
        # it never hides when the mouse rests
        ("ctl-hand-idle", suite, hand, "else if (Visible && nowMs - _lastMs > IdleHideMs) // hand-idle", "else if (false) // hand-idle"),
        # it shows without the focus
        ("ctl-hand-focus", suite, hand, "Visible = false; // hand-focus", "{ } // hand-focus"),
        # a new screen keeps the hand of the last one
        ("ctl-hand-screen", suite, hand, "Reset(); // hand-screen", "{ } // hand-screen"),
        # the setup: an empty slot leaves a Human port open
        ("ctl-slots-close", suite, setup, "PortKind kind = taken || p == 0 ? PortKind.Human : port.Kind == PortKind.Human ? PortKind.Closed : port.Kind; // slots-close",
         "PortKind kind = taken || p == 0 ? PortKind.Human : port.Kind; // slots-close"),
        # a port does not follow its controller to another index
        ("ctl-slots-follow", suite, setup, "if (taken && port.XInputIndex != index) // slots-follow", "if (false) // slots-follow"),
        # a door opened HMN takes the lowest free controller again
        ("ctl-slots-open", suite, setup, "p.XInputIndex = SlotsInCharge ? Slots.IndexOf(port) // slots-open", "p.XInputIndex = false ? Slots.IndexOf(port) // slots-open"),
        # the automatic rules keep running with the slots in charge
        ("ctl-slots-refresh", suite, setup, "if (Slots != null && Slots.Version != 0)\n\t\t\t{", "if (false)\n\t\t\t{"),
        # P1 without a slot borrows a free controller
        ("ctl-slots-p0-keyboard", suite, setup, "_port0KeyboardOnly = keyboardOnly; // slots-p0-keyboard", "_port0KeyboardOnly = false; // slots-p0-keyboard"),
        # the select screen's controller never reaches the slots
        ("ctl-slots-mirror", suite, setup, "slots.Assigned(port, _ports[port].XInputIndex); // slots-mirror", "{ } // slots-mirror"),
        # a CPU port turned human by the slots
        ("ctl-slots-cpu", suite, setup, "if (port.Kind == PortKind.Cpu && (p != 0 || !changed))\n\t\t\t\t\tcontinue; // slots-cpu",
         "if (false)\n\t\t\t\t\tcontinue; // slots-cpu"),
        # both triggers are not L + R (a GameCube controller could only join with A)
        ("ctl-pair-triggers", suite, slots, "s.LeftTrigger >= PairTrigger && s.RightTrigger >= PairTrigger", "false"),
        # the row does not open the screen
        ("ctl-menu-row", suite, menu, "ControllersRequested = true; // controllers-row", "ControllersRequested = false; // controllers-row"),
        # controller-pictures: a fractional scale (blurry, uneven pixels) instead of the largest whole one
        ("ctl-pic-integer", suite, screen, "return fit >= 1f ? MathF.Floor(fit + 1e-4f) : fit; // fit-integer", "return fit; // fit-integer"),
        # the picture's corner between two pixels
        ("ctl-pic-grid", suite, screen, "=> (MathF.Round(cx - pw * scale * 0.5f), MathF.Round(cy - ph * scale * 0.5f)); // picture-grid",
         "=> (cx - pw * scale * 0.5f, cy - ph * scale * 0.5f); // picture-grid"),
        # the scale from the lit card's grown box (the picture doubles while a stick is held)
        ("ctl-pic-own-size", suite, screen, "float k = ControllerPictures.FitScale(pw, ph, areaW, areaH); // fit-own-size",
         "float k = ControllerPictures.FitScale(pw, ph, areaW * grow, areaH * grow); // fit-own-size"),
        # the pictures are never drawn (the stand-in always)
        ("ctl-pic-first", suite, screen, "if (pictures.DrawPicture(family, x, y, k, alpha)) // picture-first", "if (false) // picture-first"),
        # a picture that cannot be drawn leaves the card empty (no stand-in)
        ("ctl-pic-fallback", suite, screen, "if (pictures.DrawPicture(family, x, y, k, alpha)) // picture-first\n\t\t\t\t\t\treturn;",
         "pictures.DrawPicture(family, x, y, k, alpha); // picture-first\n\t\t\t\t\t\treturn;"),
        # two families swapped (a Switch card would show the GameCube controller)
        ("ctl-pic-family", suite, screen, '{ "generic", "xbox", "playstation", "switch", "gamecube", "keyboard" }',
         '{ "generic", "xbox", "playstation", "gamecube", "switch", "keyboard" }'),
        # a picture that did not load is asked again at every draw
        ("ctl-pic-once", suite, screen, "if (_tried[i]) // load-once", "if (_pictures[i] != null) // load-once"),
        # P1's empty card shows a controller instead of the keyboard and the mouse
        ("ctl-pic-keyboard", suite, screen, "ControllerArt.Draw(c, ControllerFamily.Keyboard, pcx, pcy, picW, picH, 200, k);",
         "ControllerArt.Draw(c, ControllerFamily.Generic, pcx, pcy, picW, picH, 200, k);"),
    ]
