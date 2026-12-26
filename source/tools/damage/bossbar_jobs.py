# SPDX-License-Identifier: GPL-3.0-or-later
"""S18-H2 (2026-12-25): the percent panels must not cover Terraria's boss life bar, and stay at Melee's place without one."""


def register(mod, work):
    jobs = [("bossbar-new", "bossbar", [(mod / "Common/UI/Hud/HudSystem.cs").as_posix()], 0)]
    clearance = "Common/UI/Hud/BossBarClearance.cs"
    mutations = [
        ("bossbar-not-noted", "bossbar", clearance, "_clearTopPx = top;", "_clearTopPx += 0f;"),
        ("bossbar-never-forgotten", "bossbar", clearance,
         "private static void ForgetBar() => _clearTopPx = float.PositiveInfinity;", "private static void ForgetBar() { }"),
        ("bossbar-panels-not-raised", "bossbar", "Common/UI/Hud/HudPainter.cs",
         "var panels = new Proj(v, l, panelLift);", "var panels = new Proj(v, l);"),
        ("bossbar-invasion-ignored", "bossbar", "Common/UI/Hud/HudPainter.cs",
         "return PanelLift(l, v, players, placement, clearTopPx);", "return 0f;"),
    ]
    return jobs, mutations
