# SPDX-License-Identifier: GPL-3.0-or-later
"""nintendo-letters (2026-10-23): Nintendo and GameCube controllers keep their own letters whatever Controller layout says, through
Steam Input too. Each control puts one rule back the way it must not be; the padfaces suite must fail for each of them."""


def mutations():
    faces = "Common/Input/PadFaces.cs"
    mapping = "Common/Input/GamepadMapping.cs"
    gamepads = "Common/Input/MeleeGamepads.cs"
    suite = "padfaces"
    return [
        # the layout applied to every controller again (the bug the user reported)
        ("pf-for-labels", suite, mapping, ": layout.ForLabels(s.Labels); // pf-for-labels", ": layout; // pf-for-labels"),
        # the explicit GameCube/Dolphin and Custom layouts overridden for Nintendo and GameCube controllers
        ("pf-explicit", suite, mapping, "if (Explicit) // pf-explicit", "if (false) // pf-explicit"),
        # Sol's review: a Custom whose buttons equal Nintendo or Xbox loses its explicit character (taken for that preset)
        ("pf-custom", suite, mapping, "ControllerPreset.Custom => Chosen(custom), // pf-custom", "ControllerPreset.Custom => custom, // pf-custom"),
        # letters turned into positions without the X/Y swap
        ("pf-swap", suite, faces,
         "FaceDelivery.NintendoLabels => Swap(Swap(buttons, GamepadButtons.A, GamepadButtons.B), GamepadButtons.X, GamepadButtons.Y), // pf-swap",
         "FaceDelivery.NintendoLabels => Swap(buttons, GamepadButtons.A, GamepadButtons.B), // pf-swap"),
        # Steam's Nintendo button layout read the wrong way round
        ("pf-steam-layout", suite, faces, "return steamNintendoLayout // pf-steam-layout", "return !steamNintendoLayout // pf-steam-layout"),
        # a GameCube adapter (Nintendo's vendor) taken for a Nintendo controller
        ("pf-gamecube-first", suite, faces, "FaceLabels labels = id.IsGameCube ? FaceLabels.GameCube // pf-gamecube-first",
         "FaceLabels labels = false ? FaceLabels.GameCube // pf-gamecube-first"),
        # the emergency switch ignored
        ("pf-own-letters", suite, faces, "if (!ownLetters) // pf-own-letters", "if (false) // pf-own-letters"),
        # SDL's by-letter pads taken as by position
        ("pf-nso", suite, faces, "if (id.RealVendorId == 0x057E && (id.RealProductId == 0x2019 || id.RealProductId == 0x201E)) // pf-nso", "if (false) // pf-nso"),
        # Sol's review: SDL's NES and Famicom (HVC) pads taken as by position
        ("pf-nes", suite, faces, "if (id.RealVendorId == 0x057E && (id.RealProductId == 0x2006 || id.RealProductId == 0x2007) && id.NoSticks) // pf-nes",
         "if (false) // pf-nes"),
        ("pf-mayflash", suite, faces, "if (id.RealVendorId == 0x0079 && id.RealProductId == 0x1844) // pf-mayflash", "if (false) // pf-mayflash"),
        # the reader never applies a controller's profile
        ("pf-apply", suite, gamepads, "if (_pads[i].Connected && PadFaces.Apply(ref _pads[i], i, _devices.DeviceAt(i), _devices.IdentityAt(i))) // pf-apply",
         "if (false) // pf-apply"),
    ]
