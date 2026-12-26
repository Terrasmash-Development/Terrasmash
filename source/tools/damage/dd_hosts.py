# SPDX-License-Identifier: GPL-3.0-or-later
"""Lot DD (2026-12-25): code of the mod that needs Terraria's statics, cut out of its file so a suite compiles and runs the real text."""
import re


def _braced(code, start):
    """code[start:] up to the brace that closes the first one opened there."""
    depth = 0
    for i in range(code.index("{", start), len(code)):
        depth += {"{": 1, "}": -1}.get(code[i], 0)
        if depth == 0:
            return code[start:i + 1]
    raise RuntimeError("Unbalanced braces")


def camreach_host(code):
    """CameraLimitSystem.TryViews: the two pictures the camera-limit KO compares."""
    start = re.search(r"^\t\tprivate static bool TryViews\(", code, re.MULTILINE).start()
    return ("using System;\nusing Terraria;\nnamespace MeleeTerraria.Common.Camera;\n"
            "static partial class CamReachHost\n{\n" + _braced(code, start) + "\n}\n")


def magsep_host(code):
    """MagnifierSystem.DrawLayer's placement of the bubbles on the host view (and what it calls to keep them apart)."""
    layer = code.index("private static bool DrawLayer()")
    block = _braced(code, code.index("if (HostVisibility.UsesHostView)", layer))
    apart = re.search(r"^\t\tprivate static void SeparateBubbles\(", code, re.MULTILINE)
    return ("using System;\nusing Microsoft.Xna.Framework;\nusing Microsoft.Xna.Framework.Graphics;\nusing Terraria;\n"
            "using MeleeTerraria.Common.Multiplayer;\nnamespace MeleeTerraria.Common.UI.Hud;\nstatic partial class MagSepHost\n{\n"
            "static void Place()\n{\n" + block[block.index("{") + 1:block.rindex("}")] + "\n}\n"
            + (_braced(code, apart.start()) if apart else "") + "\n}\n")
