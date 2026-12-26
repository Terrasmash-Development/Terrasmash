# SPDX-License-Identifier: GPL-3.0-or-later
"""lote A 2026-12-25: the controller around Terraria's options window. Each control puts one rule back the way it must not be; the padpause
suite (the real GamepadCapture.cs, SmashPauseMenu.cs, PadReleaseMask.cs and MeleeGamepads.cs) must fail for each of them."""


def mutations():
    capture = "Common/Input/GamepadCapture.cs"
    gamepads = "Common/Input/MeleeGamepads.cs"
    menu = "Common/Systems/SmashPauseMenu.cs"
    mask = "Common/Input/PadReleaseMask.cs"
    suite = "padpause"
    return [
        # the old read: the tick's cached sample, which stands for 100 ms while the world is paused (Start reopens the window)
        ("pp-old-poll", suite, capture, "MeleeGamepads.PollFrame(Main.GameUpdateCount); // pp-read", "MeleeGamepads.Poll(Main.GameUpdateCount); // pp-read"),
        # a fresh read that keeps the old tick (PollFresh): normal play would read the controllers twice a frame
        ("pp-stale-tick", suite, gamepads, "public static void PollFrame(ulong tick) => Read(tick, ClockMs()); // pp-frame",
         "public static void PollFrame(ulong tick) => Read(_polledTick, ClockMs()); // pp-frame"),
        # the button that closed the window reaches the fighter again: never armed, or never hidden
        ("pp-no-arm", suite, menu, "PadReleaseMask.Arm(); // pp-arm", "{ } // pp-arm"),
        ("pp-no-hide", suite, mask, "o.Buttons &= ~hidden.Buttons; // pp-hide", "// pp-hide"),
        # a button held since before the pause is dropped (a shield let go by the menu)
        ("pp-drop-held", suite, mask, "hidden.Buttons |= now.Buttons & ~last.Buttons; // pp-new", "hidden.Buttons |= now.Buttons; // pp-new"),
        # hidden for good, not until it is let go
        ("pp-forever", suite, mask, "hidden.Buttons &= now.Buttons; // pp-until-up", "// pp-until-up"),
        # the neutral samples of a lost focus count as "let go"
        ("pp-focus-lost", suite, mask, "|| !MeleeGamepads.LastPollFocused) // pp-focus", ") // pp-focus"),
        # a controller nobody reads stays armed until its fighter is back
        ("pp-lazy", suite, mask, "Filter(i, MeleeGamepads.Get(i)); // pp-step-all", "{ } // pp-step-all"),
        # fix-1225-t (O16-H2): the gate is not told who plays (a player's controller that is back opens the select screen)
        ("pp-join-seats", suite, capture, "LastPollFocused, _seatPads, players))", "LastPollFocused, null, players))"),
        ("pp-join-players", suite, capture, "LastPollFocused, _seatPads, players))", "LastPollFocused, _seatPads, 0))"),
        # fix-1225-aa: a pad that is back takes its slot only a frame later, and a short Start is lost
        ("pp-take-back", suite, capture, "ControllerSlotsSystem.TakeBackReturning(); // pp-take-back", "// pp-take-back"),
        # astra-r2: a request that waited, or a pair held, outlives the screen that answers the joins
        ("pp-echo-kept", suite, "Common/Input/ControllerSlotsSystem.cs", "Echo.Reset(); // outside-echo-reset", "// outside-echo-reset"),
        ("pp-pair-held", suite, "Common/Input/ControllerSlotsSystem.cs", "_pairWas = PairMask(); // outside-pair-held", "// outside-pair-held"),
        # astra-r2: a mapped shield's click is not hidden with its trigger
        ("pp-switch", suite, mask, "o.LeftTriggerSwitch = false; // pp-switch", "// pp-switch"),
        # what was let go inside the menu still counts as held since before it
        ("pp-stale-held", suite, menu, "PadReleaseMask.WhileOpen(); // pp-while-open", "{ } // pp-while-open"),
    ]
