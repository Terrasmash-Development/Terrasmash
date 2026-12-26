# SPDX-License-Identifier: GPL-3.0-or-later
"""S18-H1 (2026-12-25): the edge of the world. The suite runs the real TileCollisionWorld.Classify (extracted into ClassifyHost.cs) against
Terraria's real Player.BordersMovement; the first control puts the old edge back (solid only outside the world) and must fail."""
import re

WORLD = "Common/Engine/TileCollisionWorld.cs"


def classify_host(code):
    field = re.search(r"^\t\tpublic static int NoLedgePlatformType = -1;", code, re.MULTILINE).group(0)
    start = re.search(r"^\t\tpublic static TileCell Classify\(", code, re.MULTILINE).start()
    method = code[start:code.index("\n\t\t}", start) + len("\n\t\t}")]
    return ("using Terraria;\nusing Terraria.ID;\nnamespace MeleeTerraria.Common.Engine;\n"
            "public static class TileCollisionWorld\n{\n" + field + "\n" + method + "\n}\n")


def spawn_host(code):
    start = re.search(r"^\t\tpublic static \(float X, float Y, float Facing\) WorldSpawn\(", code, re.MULTILINE).start()
    method = code[start:code.index("\n\t\t}", start) + len("\n\t\t}")]
    return "namespace MeleeTerraria.Common.Engine;\npublic static class CpuDummyRules\n{\n" + method + "\n}\n"


def register(mod, work):
    rules = (mod / "Common/Engine/CpuDummyRules.cs").read_text(encoding="utf-8")
    (work / "SpawnHost.cs").write_text(spawn_host(rules), encoding="utf-8")
    (work / "ClassifyHost.cs").write_text(classify_host((mod / WORLD).read_text(encoding="utf-8")), encoding="utf-8")
    jobs = [("worldedge-new", "worldedge",
             [(mod / "Common/Engine/CpuDummies.cs").as_posix(), (mod / "Common/Engine/EngineDriver.cs").as_posix()], 0)]
    mutations = [
        ("worldedge-old-edge", "worldedge", "Common/Engine/WorldBorder.cs",
         "=> x < WestTiles || x >= maxTilesX - EastTiles || y < TopTiles || y >= maxTilesY - BottomTiles;",
         "=> x < 0 || x >= maxTilesX || y < 0 || y >= maxTilesY;"),
        ("worldedge-low-top", "worldedge", "Common/Engine/WorldBorder.cs", "TopTiles = 45", "TopTiles = 41"),
        ("worldedge-dummy-in-wall", "worldedge", "Common/Engine/WorldBorder.cs",
         "return (Math.Clamp(px, min, max) - originPxX) / MeleeUnits.ToPixels;", "return ux;"),
        ("worldedge-born-in-ceiling", "worldedge", "Common/Engine/WorldBorder.cs",
         "=> Math.Max(feetY, TopTiles * TilePx + HeadroomPx);", "=> feetY;"),
    ]
    return jobs, mutations
