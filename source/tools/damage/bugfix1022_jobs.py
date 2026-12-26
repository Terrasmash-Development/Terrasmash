# SPDX-License-Identifier: GPL-3.0-or-later
"""Bug review 2026-10-22 (findings 3 and 6): this task's jobs and negative controls, in a file of their own so that merging other
tasks' lists into run_private.py cannot collide with them. run_private.py calls jobs(...) and mutations() once each.

jobs: (name, project, parameters, expected exit code). mutations: (name, suite, file relative to the mod's source folder, text before,
text after); the text is replaced in a private copy, the suite is built over it and the run is EXPECTED TO FAIL (exit 1).
"""


def jobs(common, dll=None, files=None):
    # finding 3 (NativePath): the pure suite, every branch with fake Windows calls and once with the real ones
    # (finding 6 lives in the css suite: CssTeamTests.DirectInputOff, with its controls below)
    out = [("bugfix1022-new", "bugfix1022", [], 0)]
    if dll and files:   # the real melee_core.dll started from accented folders (junctions to the extracted files)
        out.append(("nonascii-native", "nonascii", [str(dll), str(files)], 0))
    return out


def mutations():
    core = "Common/Engine/MeleeCore.cs"
    css = "Common/UI/Css/CssSession.cs"
    return [
        # the 8.3 short name never asked for: an accented path can only go as ANSI or be refused
        ("nativepath-no-short", "bugfix1022", core, "string shortPath = Try(shortName, path);", "string shortPath = null;"),
        # a half-shortened path (still accented) handed to the DLL as if it were ASCII
        ("nativepath-short-nonascii", "bugfix1022", core,
         "if (!string.IsNullOrEmpty(shortPath) && IsAscii(shortPath))", "if (!string.IsNullOrEmpty(shortPath))"),
        # the old rule back: any non-ASCII path refused at once, no short name, no ANSI form
        ("nativepath-old-rule", "bugfix1022", core,
         "if (IsAscii(path))\n\t\t\t\treturn Fit(Via.Plain, Encoding.ASCII.GetBytes(path), path, maxBytes);\n",
         "if (IsAscii(path))\n\t\t\t\treturn Fit(Via.Plain, Encoding.ASCII.GetBytes(path), path, maxBytes);\n\t\t\treturn Refuse(\"non-ASCII\", GiveUpReason);\n"),
        # a missing folder reported as an accent problem
        ("nativepath-missing-folder", "bugfix1022", core, "if (!Try(folderExists, path))", "if (false)"),
        # the generic chat line back: the player is not told why
        ("nativepath-generic-notice", "bugfix1022", core,
         "and the system code page cannot hold them (\" + path + \"): \" + MoveAdvice, GiveUpReason);",
         "and the system code page cannot hold them (\" + path + \"): \" + MoveAdvice, \"melee_core.dll could not start\");"),
        # a path over the DLL's limit passed anyway
        ("nativepath-no-limit", "bugfix1022", core, "if (bytes.Length > maxBytes)", "if (false)"),
        # finding 6, in the css suite: with Direct Controller Input off no door but P1's becomes a player. Each control takes one rule away.
        ("directinput-no-rule", "css", css, "bool noPads = d > 0 && want == PortKind.Human && !HumanPads;", "bool noPads = false;"),
        ("directinput-closes-cpu", "css", css, "bool noPads = d > 0 && want == PortKind.Human && !HumanPads;", "bool noPads = d > 0 && !HumanPads;"),
        ("directinput-join", "css", css, "if (!HumanPads)", "if (false)"),
        ("directinput-tab", "css", css, "bool canBeHuman = door.Index == 0 || ((door.PadConnected || door.PadWaiting) && HumanPads);", "bool canBeHuman = door.Index == 0 || door.PadConnected;"),
        ("directinput-no-notice", "css", css, "if (refusedPads)", "if (false)"),
    ]
