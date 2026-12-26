# SPDX-License-Identifier: GPL-3.0-or-later
"""S18-H3 (2026-12-25): in teams the results' background takes the winning team's colour, not the port's. The suite draws the real
ResultsPainter after the real ResultsFlow; the colour and canvas types are extracted from the mod into CssResultsHost.cs."""
import re


def block(code, pattern):
    start = re.search(pattern, code, re.MULTILINE).start()
    return code[start:code.index("\n\t}", start) + len("\n\t}")]


def register(mod, work):
    painter = (mod / "Common/UI/Css/CssPainter.cs").read_text(encoding="utf-8")
    types = [block(painter, r"^\tpublic readonly struct CssColor\b"), block(painter, r"^\tpublic interface ICssCanvas\b")]
    (work / "CssResultsHost.cs").write_text("using System;\nnamespace MeleeTerraria.Common.UI.Css\n{\n" + "\n".join(types) + "\n}\n",
                                            encoding="utf-8")
    jobs = [("resultsteam-new", "resultsteam", [], 0)]
    painted = "Common/UI/Results/ResultsPainter.cs"
    mutations = [
        ("resultsteam-port-colour", "resultsteam", painted,
         "return f.Teams ? TeamColor(win.Team) : PortColor(win.Port, !win.Human);", "return PortColor(win.Port, !win.Human);"),
        ("resultsteam-boss-rush-as-team", "resultsteam", "Common/UI/Results/ResultsFlow.cs",
         "Teams = teams && bossRush == null;", "Teams = teams;"),
    ]
    return jobs, mutations
