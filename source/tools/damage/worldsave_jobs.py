# SPDX-License-Identifier: GPL-3.0-or-later
"""A world saved during a match and a game closed before the next save (WorldSaveTests.cs): the file's clock and the beds. Each mutation
puts one rule back and the suite must exit 1."""

ENV = "Common/Modes/MatchEnvironmentSystem.cs"
BUILD = "Common/Terrasmash/FinalDestinationBuild.cs"
WORLD = "Common/Terrasmash/TerrasmashWorld.cs"


def jobs():
    return [("worldsave-new", "worldsave", [], 0)]


def mutations():
    return [
        ("worldsave-match-clock", "worldsave", ENV, "On_WorldFile.SetTempToOngoing += SaveRealClock;", ""),
        ("worldsave-cached-clock", "worldsave", ENV, "On_WorldFile.SetTempToCache += SaveRealClockFromCache;", ""),
        ("worldsave-no-daytime", "worldsave", ENV, "TempDayTime?.SetValue(null, real.Value.DayTime);", ""),
        ("worldsave-read-after", "worldsave", ENV, "WorldClock? real = World.RealClock;", "WorldClock? real = null;"),
        ("worldsave-read-before", "worldsave", ENV, "real ??= World.RealClock;", ""),
        ("worldsave-journal-bed", "worldsave", WORLD, "ArenaSpawnRestore.ForEntering(CaptureReturn(p), job.Spawn)", "job.Spawn"),
        ("worldsave-journal-first", "worldsave", BUILD, "=> own.Bed || !journal.Known || journal.Bed ? own : journal;", "=> journal.Known ? journal : own;"),
    ]
