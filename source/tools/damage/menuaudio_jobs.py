# SPDX-License-Identifier: GPL-3.0-or-later
"""Melee menu audio on the paused screens and across audio sessions (MeleeAudioSystem.cs). Each mutation puts one
rule back and the suite must exit 1."""

SYSTEM = "Common/Audio/MeleeAudioSystem.cs"


def jobs():
    return [("menuaudio-new", "menuaudio", [], 0)]


def mutations():
    return [
        ("menuaudio-held-silent", "menuaudio", SYSTEM,
         "if (!Main.dedServ && (MenuPaused || HeldOverFight)) SafePump(true);",
         "if (!Main.dedServ && MenuPaused) SafePump(true);"),
        ("menuaudio-always-mix", "menuaudio", SYSTEM,
         "bool mix = MenuPaused || _heldTicks > 0;",
         "bool mix = true;"),
        ("menuaudio-no-expiry", "menuaudio", SYSTEM,
         "_uiTick - _menuSounds.Peek().Tick > MaxSoundAge",
         "false"),
        ("menuaudio-generation-only", "menuaudio", SYSTEM,
         "ReferenceEquals(session, _failedSession) && fs.Generation == _failedGeneration",
         "fs.Generation == _failedGeneration"),
        ("menuaudio-retry-always", "menuaudio", SYSTEM,
         "return; // this session's init already failed",
         "{ } // this session's init already failed"),
        ("menuaudio-stale-session", "menuaudio", SYSTEM,
         "if (_menuSession != null && _menuSession.Ready && !MeleeCore.CallsOpen)",
         "if (false)"),
        ("menuaudio-retry-start", "menuaudio", SYSTEM,
         "if (_menuSession != null && _menuSession.Ready && !MeleeCore.CallsOpen)",
         "if (_menuSession != null && !MeleeCore.CallsOpen)"),
    ]
