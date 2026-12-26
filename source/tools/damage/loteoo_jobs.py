# SPDX-License-Identifier: GPL-3.0-or-later
"""S21 lote OO: the glue methods of the small pending faults, copied from the sources for a headless build, plus their controls."""
import re

FILES = {
    "css": "Common/UI/Css/CssSystem.cs",
    "results": "Common/UI/Results/ResultsSystem.cs",
    "match": "Common/Terrasmash/TerrasmashMatch.cs",
}


def method(code, signature):
    start = re.search(r"^\t\t" + re.escape(signature), code, re.MULTILINE).start()
    end = re.compile(r"^\t\t\}\r?$", re.MULTILINE).search(code, start).end()
    return code[start:end].replace("\r", "")


def host(sources):
    css = method(sources["css"], "private static void CutCountdown()")
    results = method(sources["results"], "internal static void NewMatch()")
    match = "\n".join(method(sources["match"], s) for s in (
        "private static void LatchNumbers(", "private static void WatchEngineSwitch(", "private static void EndForEngineOff("))
    return ("namespace LoteOo;\nusing MeleeTerraria.Common.Terrasmash;\n"
            "public static partial class CssHost\n{\n" + css + "\n}\n"
            "public static partial class ResultsHost\n{\n" + results + "\n}\n"
            "public static partial class MatchHost\n{\n" + match + "\n}\n")


def register(mod, work):
    sources = {key: (mod / path).read_text(encoding="utf-8") for key, path in FILES.items()}
    text = host(sources)
    (work / "LoteOoHost.cs").write_text(text, encoding="utf-8")
    jobs = [("loteoo-new", "loteoo", [mod.as_posix()], 0)]
    project = (work / "loteoo.csproj").read_text()
    # Each control takes one fix away again.
    for name, before, after in (
            ("loteoo-clock-not-armed", "TerrasmashSystem.StartClock(); // oo1-clock", "{ }"),
            ("loteoo-sudden-death-kept", "SuddenDeath.Reset();", ""),
            ("loteoo-numbers-not-latched", "MatchNumbers.Latch(", "if (false) MatchNumbers.Latch("),
            ("loteoo-engine-off-ignored", "EndForEngineOff(Main.LocalPlayer); // oo5-off", "{ }"),
            ("loteoo-arena-kept", "FinishMatch(p, why); // oo5-arena", "{ }")):
        if before not in text:
            raise RuntimeError("Mutation no longer matches: " + name)
        (work / (name + ".mutant.cs")).write_text(text.replace(before, after), encoding="utf-8")
        (work / (name + ".csproj")).write_text(project.replace('"LoteOoHost.cs"', '"' + name + '.mutant.cs"'))
        jobs.append((name + "-control", name, [mod.as_posix()], 1))
    return jobs, []
