# SPDX-License-Identifier: GPL-3.0-or-later
"""menu-ab round 2 (2026-10-23): Sol's four fixes. jobs and mutations live here so other agents can add their own blocks beside this one.

 1. Each local port keeps the device it last used. P1's keyboard stays when P2 presses its pad (InputDeviceTracker.ForPort / Assign).
 2. The prompt family drops its half-second cache when the last pad changes (PromptStyle.Invalidate).
 3. One look at the keys per frame, into a reused buffer (PromptKeyScan, PromptSampleClock).
 4. Save and exit stops Melee audio before Terraria's own steps (SaveAndExitOrder).

The glue jobs read the host files as text: each named check cuts one needle and must exit 1.
"""


def jobs(common):
    out = [("menuab2-new", "menuab2", [common], 0)]
    for check in ("port", "family", "sample", "audio", "pauseowner", "keysalloc"):
        out.append((f"menuab2-glue-{check}-control", "menuab2", [common, check], 1))
    return out


def mutations():
    tracker = "Common/Input/InputDeviceTracker.cs"
    text = "Common/UI/Prompts/PromptText.cs"
    sample = "Common/UI/Prompts/PromptInputSample.cs"
    order = "Common/Terrasmash/SaveAndExitOrder.cs"
    return [
        ("mab2-port-global", "menuab2", tracker,
         "public PromptDevice ForPort(int port) => port > 0 ? PromptDevice.Pad : Port0();",
         "public PromptDevice ForPort(int port) => port <= 0 ? Device : PromptDevice.Pad;"),
        ("mab2-assign", "menuab2", tracker,
         "int owned = _assigned[0]; // menu-ab2-owned",
         "int owned = LastPad; // menu-ab2-owned"),
        ("mab2-same-frame", "menuab2", tracker,
         "return; // P1's pad and P1's keyboard in one frame: P1's device stays",
         "{ } // P1's pad and P1's keyboard in one frame: P1's device stays"),
        ("mab2-family", "menuab2", text,
         "if (_seen == _generation && _touched != long.MinValue && now - _touched < 500)",
         "if (_touched != long.MinValue && now - _touched < 500)"),
        ("mab2-sample", "menuab2", sample,
         "if (frame == _frame) // menu-ab2-share",
         "if (frame != _frame) // menu-ab2-share"),
        ("mab2-frame", "menuab2", sample,
         "if (!_seen || frame != _gen) // menu-ab2-frame",
         "if (true) // menu-ab2-frame"),
        ("mab2-drawframe", "menuab2", sample,
         "if (!_open) // menu-ab2-drawframe",
         "if (true) // menu-ab2-drawframe"),
        ("mab2-closeframe", "menuab2", sample,
         "_open = false; // menu-ab2-closeframe",
         "_open = true; // menu-ab2-closeframe"),
        ("mab2-audio", "menuab2", order,
         "stopAudio?.Invoke(); // menu-ab2-audio\n\t\t\tstopPlaytime?.Invoke();",
         "stopPlaytime?.Invoke(); // menu-ab2-audio\n\t\t\tstopAudio?.Invoke();"),
    ]
