# SPDX-License-Identifier: GPL-3.0-or-later
"""fix-1226-ii: the match clock's end (TIME!). The host is TerrasmashMatch.cs's own clock code, copied for a headless build."""
import re


def host(code):
    def line(pattern):
        return re.search(pattern, code, re.MULTILINE).group(0)

    fields = "\n".join([line(r"^\t\tpublic static readonly MeleeMatchTimer Timer = new\(\);$"),
                        line(r"^\t\tpublic static bool ClockRunning => .*$"),
                        line(r"^\t\tprivate static bool .*_clockStarted.*;.*$"),
                        line(r"^\t\tpublic static void StartClock\(\) => .*$"),
                        line(r"^\t\tpublic const string TimeUpWhy = .*;$")])
    start = re.search(r"^\t\tprivate static void CountClock\(", code, re.MULTILINE).start()
    count = code[start:code.index("\n\t\t}", start) + len("\n\t\t}")]
    return ("using Terraria;\nusing Terraria.ModLoader;\nusing MeleeTerraria.Common.Engine;\n"
            "using MeleeTerraria.Common.UI.Css;\nusing MeleeTerraria.Common.UI.Results;\n"
            "namespace MeleeTerraria.Common.Terrasmash;\npublic static partial class TerrasmashSystem\n{\n"
            + fields + "\n" + count + "\n}\n")


def register(mod, work):
    source = (mod / "Common/Terrasmash/TerrasmashMatch.cs").read_text(encoding="utf-8")
    text = host(source)
    (work / "TimeUpHost.cs").write_text(text, encoding="utf-8")
    jobs = [("timeup-new", "timeup", [], 0)]
    project = (work / "timeup.csproj").read_text()
    # Each control takes one rule away again: the clock stopping by its own count, and TIME! remembered past its one frame.
    for name, before, after in (
            ("timeup-own-count-stops", "&& !_timeUpSaid;", "&& !Timer.TimeUp;"),
            ("timeup-not-latched", "_timeUp |= ", "_timeUp = ")):
        if before not in text:
            raise RuntimeError("Mutation no longer matches: " + name)
        (work / (name + ".mutant.cs")).write_text(text.replace(before, after), encoding="utf-8")
        (work / (name + ".csproj")).write_text(project.replace("TimeUpHost.cs", name + ".mutant.cs"))
        jobs.append((name + "-control", name, [], 1))
    return jobs, []
