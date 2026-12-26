# SPDX-License-Identifier: GPL-3.0-or-later
"""menu-ab 2026-10-23: this branch's own jobs and negative controls, in a file of their own (run_private.py calls jobs(...) and mutations() once each).

 1. In every menu the mod draws, ACCEPT is the button printed A on the controller in hand and BACK the one printed B (Xbox A bottom / B right, Switch A
    right / B bottom, PlayStation cross bottom / circle right, GameCube adapter A big green / B red), whatever "Controller layout" says; the fight keeps that
    layout (MenuAbTests.Maps, MenuButtonMaps.cs).
 2. The prompts name only the device used last, the keyboard and mouse or a controller (InputDeviceTracker.cs, the device-specific lines of MenuButtonHints.cs
    and the vocabularies of PromptText.cs; MenuAbTests.Lines / Devices), and a line with pictures is drawn 1.5 times bigger, centred, shrunk to fit its room
    (PromptText.Boost, IconHeight, maxWidth; MenuAbTests.Sizes).
 3. User bug on 52290ff, "no me deja iniciar start boss fight here con el control": the boss picker read a controller through the fight's layout, where the
    bottom button of an Xbox pad (printed A) went BACK. MenuInput.AddPad reads the controller's own menu map (PauseMenuTests.PickerPads).
 4. User request: "Save and exit" as the last row of the pause menu, Terraria's own Save & Exit (PauseMenuTests.SaveAndExit and the host's text checks).

jobs: (name, project, parameters, expected exit code). mutations: (name, suite, file relative to the mod's source folder, text before, text after); the suite
must FAIL (exit 1) over the mutant.
"""


def jobs(common):
    out = [("menuab-new", "menuab", [], 0)]
    # the Terraria-bound host files read as text (PauseMenuTests.Glue): each check cut out must fail
    for check in ("saveexit", "saverun", "padmenu", "maskopen", "maskarm"):
        out.append((f"menuab-glue-{check}-control", "pausemenu", ["glue", common, check], 1))
    return out


def mutations():
    maps = "Common/Input/MenuButtonMaps.cs"
    tracker = "Common/Input/InputDeviceTracker.cs"
    hints = "Common/Input/MenuButtonHints.cs"
    text = "Common/UI/Prompts/PromptText.cs"
    menu = "Common/Terrasmash/PauseMenu.cs"
    css = "Common/UI/Css/CssMenu.cs"
    return [
        # the faces of the menu map: the Switch's printed A back on the bottom button / the GameCube's B (red) not on its left / the layout's faces kept / no marker / None not Xbox
        ("mab-switch-faces", "menuab", maps, "xboxA = GameCubeButton.B;", "xboxA = GameCubeButton.A;"),
        ("mab-gc-back", "menuab", maps, "xboxB = GameCubeButton.X;", "xboxB = GameCubeButton.B;"),
        ("mab-keeps-layout", "menuab", maps, "Faces(f, out m.XboxA, out m.XboxB, out m.XboxX, out m.XboxY);", ";"),
        ("mab-mark", "menuab", maps, "m.MenuFace = (byte)f;", ";"),
        ("mab-none", "menuab", maps, "PromptFamily f = family == PromptFamily.None ? PromptFamily.Xbox : family;", "PromptFamily f = family;"),
        # the last-used device: drift counts / a 2 px jitter counts / a held button counts every frame / no hysteresis on a stick / a trigger at rest counts /
        # no pad means the pad / port 0 follows the global device again / a key and a button on one frame flip to the keyboard / the first look picks the keyboard
        ("dev-stick-drift", "menuab", tracker, "public const float StickOn = 0.6f,", "public const float StickOn = 0.1f,"),
        ("dev-mouse-jitter", "menuab", tracker, "public const int MouseMovePixels = 3;", "public const int MouseMovePixels = 1;"),
        ("dev-held", "menuab", tracker, "if (_known && (((p.Buttons & ~_buttons[i]) != GamepadButtons.None)", "if (_known && (((p.Buttons) != GamepadButtons.None)"),
        ("dev-hysteresis", "menuab", tracker, "bool stickNow = _stick[i] ? stick >= StickOff : stick >= StickOn;", "bool stickNow = stick >= StickOn;"),
        ("dev-trigger", "menuab", tracker, "TriggerOn = 0.6f;", "TriggerOn = 0.0f;"),
        ("dev-no-pad", "menuab", tracker, "if (connected < 0)\n\t\t\t{\n\t\t\t\tDevice = PromptDevice.Keyboard;", "if (connected < 0)\n\t\t\t{\n\t\t\t\tDevice = PromptDevice.Pad;"),
        ("dev-port", "menuab", tracker, "public PromptDevice ForPort(int port) => port > 0 ? PromptDevice.Pad : Port0();", "public PromptDevice ForPort(int port) => port <= 0 ? Device : PromptDevice.Pad;"),
        ("dev-both-frame", "menuab", tracker, "else if (keyboard && padActive < 0)", "else if (keyboard)"),
        ("dev-first-look", "menuab", tracker, "Device = connected >= 0 ? PromptDevice.Pad : PromptDevice.Keyboard;", "Device = PromptDevice.Keyboard;"),
        # the lines of one device: a controller line with Enter / a keyboard line with the controller's B / the layout note on a menu map / the accept word of the pad
        ("hint-pad-key", "menuab", hints, "LEFT / RIGHT: CHANGE   {Select(map)}: OK   {Back(map)}: BACK\", map),", "LEFT / RIGHT: CHANGE   {Select(map)} / ENTER: OK   {Back(map)}: BACK\", map),"),
        ("hint-kb-pad", "menuab", hints, "PromptDevice.Keyboard => \"UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   ENTER: OK   ESC: BACK\",",
         "PromptDevice.Keyboard => \"UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   ENTER: OK   ESC / B: BACK\","),
        ("hint-note-menu", "menuab", hints, "if (map.MenuFace != 0) return \"\";", ";"),
        ("hint-accept-word", "menuab", hints, "device == PromptDevice.Keyboard ? \"ENTER\" : Select(map);", "device == PromptDevice.Keyboard ? \"ENTER\" : \"A\";"),
        # the vocabularies: X and Z are no keys / a pad line reads the combined words (so it knows Enter)
        ("tok-keyboard-vocab", "menuab", text, "(\"X\", PromptKey.KeyX), (\"Z\", PromptKey.KeyZ), ", ""),
        ("tok-pad-vocab", "menuab", text, "=> device == PromptDevice.Pad ? PadWords :", "=> device == PromptDevice.Pad ? Words :"),
        # the size: no boost / the picture stays 16 px / a wide line does not shrink / the line grows down instead of from its centre / a port's own family and device lose
        ("size-boost", "menuab", text, "public const float Boost = 1.5f;", "public const float Boost = 1.0f;"),
        ("size-icon", "menuab", text, "return 16f * Math.Clamp(k, 1, 6);", "return 16f * Math.Clamp(k, 1, 1);"),
        ("size-fit", "menuab", text, "for (int round = 0; round < 6 && maxWidth > 0f", "for (int round = 0; round < 0 && maxWidth > 0f"),
        ("size-centre", "menuab", text, "top = y - (lineSize - size) * 0.5f,", "top = y,"),
        ("ctx-family", "menuab", text, "PromptFamily family = ctx?.Family ?? PromptStyle.Family;", "PromptFamily family = PromptStyle.Family;"),
        ("ctx-device", "menuab", text, "PromptDevice device = ctx?.Device ?? PromptStyle.Device;", "PromptDevice device = PromptStyle.Device;"),
        # the accept picture on a Switch pad is the printed A (the right button, Xbox B's position)
        ("pic-switch-accept", "menuab", text, "Add(PromptFamily.Switch, PromptKey.PadB, new PromptIcon(13, 0));", "Add(PromptFamily.Switch, PromptKey.PadB, new PromptIcon(14, 0));"),
        # the pause menu's Save and exit: not the last row / closes as Resume / runs the wrong job / runs twice
        ("save-last", "pausemenu", menu, "\"Melee settings\", \"Cheats\", \"Save and exit\",", "\"Melee settings\", \"Save and exit\", \"Cheats\","),
        ("save-pick", "pausemenu", menu, "Close(PauseAction.SaveAndExit, 1);", "Close(PauseAction.Resume, 1);"),
        ("save-hook", "pausemenu", menu, "PauseAction.SaveAndExit => SaveAndExit,", "PauseAction.SaveAndExit => MainScreen,"),
        ("save-twice", "pausemenu", menu, "job?.Invoke();", "job?.Invoke(); job?.Invoke();"),
        # the boss picker with a controller: it reads the fight's Nintendo layout again (the bug) / back is the wrong button
        ("picker-pad-layout", "pausemenu", css, "MeleePad pad = GamepadMapping.ToMeleePad(sample, map);", "MeleePad pad = GamepadMapping.ToMeleePad(sample, ButtonMap.Nintendo);"),
        ("picker-pad-cancel", "pausemenu", css, "Cancel |= (pad.Buttons & PadButton.B) != 0;", "Cancel |= (pad.Buttons & PadButton.A) != 0;"),
    ]
