# SPDX-License-Identifier: GPL-3.0-or-later
"""Diagnostics 2026-10-23: this branch's own jobs and negative controls, in a file of their own so that merging other tasks' lists into run_private.py
cannot collide with them. run_private.py calls jobs(...) and mutations() once each.

 1. Double cursor of the Terrarian (CursorDiagPolicy / CursorDiagSystem, suite cursordiag): the always-on, throttled "[cursor]" line.
 2. Holes (HoleDiagPolicy.cs and the hooks in TileCollision's gap pass, the holebridge suite): the "[holediag]" lines, the Cavities fixtures.
 3. Suites that were red on the integration, fixed on the right side: stage (10d, 10p: stale fixture), keydefaults (the personal debug binds are in the
    tree now), quietchat (the personal debug tools' chat lines). Their extra controls are here.

jobs: (name, project, parameters, expected exit code).
mutations: (name, suite, file relative to the mod's source folder, text before, text after); the suite must FAIL (exit 1) over the mutant.
Text read from a file that was compiled in is matched in the file as the runner reads it (newlines already normalised to \\n).
"""

HB = "holebridge/holebridge"
TC = "Common/Engine/TileCollision.cs"
HP = "Common/Engine/HoleDiagPolicy.cs"
WORLD = "Common/Engine/TileCollisionWorld.cs"
CP = "Common/Input/CursorDiagPolicy.cs"
CS = "Common/Input/CursorDiagSystem.cs"


def jobs(common):
    return [
        ("cursordiag-new", "cursordiag", [], 0),
        # keydefaults / quietchat: the new controls (the old "control" ones stay in run_private.py)
        ("keydefaults-control-debug", "keydefaults/KeyDefaultTests", [common, "control-debug"], 1),
        ("quietchat-control-debug", "quietchat", [common, "control-debug"], 1),
        ("quietchat-control-debug-elsewhere", "quietchat", [common, "control-debug-elsewhere"], 1),
    ]


def mutations():
    return [
        # ---- cursor: who gets a line, when, how often, what the second mark is
        ("cd-active", "cursordiag", CP, "bool active = s.Terrarian && s.UsingGamepad;   // cd-active", "bool active = s.UsingGamepad;   // cd-active"),
        ("cd-pad", "cursordiag", CP, "bool active = s.Terrarian && s.UsingGamepad;   // cd-active", "bool active = s.Terrarian;   // cd-active"),
        ("cd-gap", "cursordiag", CP, "if (gap >= MinGapMs && !SameState(in s, in _last))   // cd-gap", "if (!SameState(in s, in _last))   // cd-gap"),
        ("cd-heartbeat-never", "cursordiag", CP, "else if (s.SecondMark && gap >= HeartbeatMs)   // cd-heartbeat", "else if (false)   // cd-heartbeat"),
        ("cd-heartbeat-spam", "cursordiag", CP, "else if (s.SecondMark && gap >= HeartbeatMs)   // cd-heartbeat", "else if (s.SecondMark && gap >= 1)   // cd-heartbeat"),
        ("cd-heartbeat-single", "cursordiag", CP, "else if (s.SecondMark && gap >= HeartbeatMs)   // cd-heartbeat", "else if (gap >= HeartbeatMs)   // cd-heartbeat"),
        ("cd-second-distance", "cursordiag", CP, "public bool SecondMark => SmartCursorUsed && Distance >= 1f;   // cd-second", "public bool SecondMark => SmartCursorUsed;   // cd-second"),
        ("cd-second-smart", "cursordiag", CP, "public bool SecondMark => SmartCursorUsed && Distance >= 1f;   // cd-second", "public bool SecondMark => Distance >= 1f;   // cd-second"),
        ("cd-second-strict", "cursordiag", CP, "public bool SecondMark => SmartCursorUsed && Distance >= 1f;   // cd-second", "public bool SecondMark => SmartCursorUsed && Distance > 1f;   // cd-second"),
        ("cd-move", "cursordiag", CP,
         "else if (gap >= MouseMoveGapMs && (Math.Abs(s.MouseX - _last.MouseX) >= MouseMovePx || Math.Abs(s.MouseY - _last.MouseY) >= MouseMovePx))   // cd-move",
         "else if (false)   // cd-move"),
        ("cd-move-x", "cursordiag", CP,
         "else if (gap >= MouseMoveGapMs && (Math.Abs(s.MouseX - _last.MouseX) >= MouseMovePx || Math.Abs(s.MouseY - _last.MouseY) >= MouseMovePx))   // cd-move",
         "else if (gap >= MouseMoveGapMs && Math.Abs(s.MouseX - _last.MouseX) >= MouseMovePx)   // cd-move"),
        ("cd-move-rate", "cursordiag", CP,
         "else if (gap >= MouseMoveGapMs && (Math.Abs(s.MouseX - _last.MouseX) >= MouseMovePx || Math.Abs(s.MouseY - _last.MouseY) >= MouseMovePx))   // cd-move",
         "else if (Math.Abs(s.MouseX - _last.MouseX) >= MouseMovePx || Math.Abs(s.MouseY - _last.MouseY) >= MouseMovePx)   // cd-move"),
        ("cd-leave", "cursordiag", CP, "if (nowMs - _lastMs < MinGapMs)   // cd-leave", "if (true)   // cd-leave"),
        ("cd-leave-gap", "cursordiag", CP, "if (nowMs - _lastMs < MinGapMs)   // cd-leave", "if (false)   // cd-leave"),
        ("cd-quiet-never", "cursordiag", CP, "else if (gap >= QuietBeatMs)   // cd-quiet", "else if (false)   // cd-quiet"),
        ("cd-quiet-spam", "cursordiag", CP, "else if (gap >= QuietBeatMs)   // cd-quiet", "else if (gap >= 1)   // cd-quiet"),
        ("cd-enter-gap", "cursordiag", CP, "if (_haveLast && nowMs - _lastMs < MinGapMs)   // cd-enter-gap", "if (false)   // cd-enter-gap"),
        ("cd-zoom", "cursordiag", CP, "&& MathF.Abs(a.Zoom - b.Zoom) < ZoomEpsilon && MathF.Abs(a.UiScale - b.UiScale) < ZoomEpsilon", "&& MathF.Abs(a.Zoom - b.Zoom) < 1000f && MathF.Abs(a.UiScale - b.UiScale) < ZoomEpsilon"),
        ("cd-menu", "cursordiag", CP, "&& a.Inventory == b.Inventory && a.FancyUi == b.FancyUi && a.OptionsWindow == b.OptionsWindow;", ";"),
        ("cd-marks", "cursordiag", CP, "sb.Append(\" marks=17@(\")", "sb.Append(\" marks=1@(\")"),
        ("cd-glue-layer", "cursordiag", CS, "if (layers[i].Name == CursorLayer)", "if (layers[i].Name == \"Vanilla: Interface Logic 1\")"),
        ("cd-glue-smart", "cursordiag", CS, "var smart = PlayerInput.smartSelectPointer.GetPointerPosition();", "var smart = new Microsoft.Xna.Framework.Vector2(0f, 0f);"),
        ("cd-glue-write", "cursordiag", CS, "_snap.MouseX = Main.mouseX;", "_snap.MouseX = Main.mouseX; Main.mouseX = 0;"),
        ("cd-glue-terrarian", "cursordiag", CS, "_snap.Terrarian = p.TryGetModPlayer(out MeleePlayer mp) && mp.TerrarianSelected;", "_snap.Terrarian = true;"),
        ("cd-glue-alloc", "cursordiag", CS, "layers.Insert(i, _layer);", "layers.Insert(i, new LegacyGameInterfaceLayer(\"x\", Sample, InterfaceScaleType.UI));"),
        ("cd-glue-log", "cursordiag", CS, "_mod?.Logger.Info(CursorDiagFormat.Line(in _snap, reason, Main.GameUpdateCount));", ";"),

        # ---- holes: the pass's verdicts
        ("hd-slot1", HB, TC, "bool slot1 = hd != null && (!FreeSq(qx, y) || !FreeSq(qx + 1, y));", "bool slot1 = hd != null;"),
        ("hd-slot2", HB, TC, "bool slot2 = hd != null && (!FreeSq(x - 1, y) || !FreeSq(x - 2, y));", "bool slot2 = hd != null;"),
        ("hd-taken", HB, TC, "hd.Taken(tag == 8 ? 1 : 2, x0, y0, x1, y1, bottom, fresh, deferGap && keepOut.Count > 0 && fresh && Occupied(x0, y0, x1, y1, bottom));", ";"),
        ("hd-occupied", HB, TC, "bottom, fresh, deferGap && keepOut.Count > 0", "bottom, fresh, false && keepOut.Count > 0"),
        ("hd-fresh", HB, TC, "bottom, fresh, deferGap && keepOut.Count > 0", "bottom, true, deferGap && keepOut.Count > 0"),
        ("hd-near-below", HB, TC, "NearBelowPx = 40 * 16;", "NearBelowPx = 0;"),
        ("hd-near-side", HB, TC, "public const float NearSidePx = 3 * 16,", "public const float NearSidePx = 0,"),
        ("hd-near-above", HB, TC, "NearAbovePx = 6 * 16,", "NearAbovePx = 0,"),
        ("hd-flush-all", HB, TC, "if (_batch.Recs.Count == 0 || (!_all && !_rejected))", "if (_batch.Recs.Count == 0)"),
        ("hd-rejected", HB, TC, "_rejected = true;", ";"),
        ("hd-maxrecs", HB, TC, "public const int MaxRecs = 64;", "public const int MaxRecs = 0;"),
        ("hd-edge-right", HB, TC, "(qx >= 2 * w ? HoleWhy.WindowEdge : HoleWhy.NoRightFloor)", "HoleWhy.NoRightFloor"),
        ("hd-edge-left", HB, TC, "x <= 0 ? HoleWhy.WindowEdge : HoleWhy.NoLeftFace", "HoleWhy.NoLeftFace"),
        ("hd-used", HB, TC, " && WallAt2(inAt, qx, y, KindLeftWall) && !usedRight.Contains(Pt(qx, y)))", " && WallAt2(inAt, qx, y, KindLeftWall))"),
        ("hd-covered-left", HB, TC, "if (hd != null && FreeSq(x, y) && FreeSq(x + 1, y)) hd.Note(HoleWhy.LeftCovered, 1, x, y, x + 2, y, 0, 0);", ";"),
        ("hd-covered-right", HB, TC,
         ": usedRight.Contains(Pt(qx, yq)) ? HoleWhy.RightUsed : HoleWhy.RightCovered, 1, x, y, qx, yq, dy, holeFloor);",
         ": HoleWhy.RightChain, 1, x, y, qx, yq, dy, holeFloor);"),
        ("hd-unplausible-covered", HB, TC, "if (hd != null && FreeSq(x, y) && FreeSq(x + 1, y)) hd.Note(HoleWhy.LeftCovered, 1, x, y, x + 2, y, 0, 0);",
         "if (hd != null) hd.Note(HoleWhy.LeftCovered, 1, x, y, x + 2, y, 0, 0);"),
        ("hd-unplausible-nodrop", HB, TC, "if (hd != null && FreeSq(x, y) && FreeSq(x + 1, y)) hd.Note(HoleWhy.LeftNoDrop, 1, x, y, x + 2, y, 0, 0);",
         "if (hd != null) hd.Note(HoleWhy.LeftNoDrop, 1, x, y, x + 2, y, 0, 0);"),
        ("hd-pass-unchanged", HB, TC, "made2.Add((x0, y0, x1, y1, plat, cellL, cellR, key, bottom));", "if (hd == null) made2.Add((x0, y0, x1, y1, plat, cellL, cellR, key, bottom));"),
        # ---- holes: the policy
        ("hd-repeat", HB, HP, "if (known.Outcome == outcome ? age < RepeatFrames : age < ChangeGapFrames)", "if (known.Outcome == outcome ? false : age < ChangeGapFrames)"),
        ("hd-change", HB, HP, "if (known.Outcome == outcome ? age < RepeatFrames : age < ChangeGapFrames)", "if (known.Outcome == outcome ? age < RepeatFrames : age < RepeatFrames)"),
        ("hd-change-soon", HB, HP, "if (known.Outcome == outcome ? age < RepeatFrames : age < ChangeGapFrames)", "if (known.Outcome == outcome ? age < RepeatFrames : false)"),
        ("hd-burst", HB, HP, "if (frame >= oldest && frame - oldest < BurstFrames)", "if (false)"),
        ("hd-burst-lost", HB, HP, "suppressed = _lost;", "suppressed = 0;"),
        ("hd-evict", HB, HP, "_holes.Remove(oldestKey);   // hd-evict", ";   // hd-evict"),
        ("hd-evict-newest", HB, HP, "if (!any || kv.Value.Last < oldest)", "if (!any || kv.Value.Last >= oldest)"),
        ("hd-dwell", HB, HP, "if (_frames[f] != DwellFrames)   // hd-dwell", "if (_frames[f] < 1)   // hd-dwell"),
        ("hd-dwell-restart", HB, HP, "_frames[f] = key == _key[f] ? _frames[f] + 1 : 1;", "_frames[f] = _frames[f] + 1;"),
        ("hd-climb", HB, HP, "while (r - 1 >= 0 && !Blocked(g[i, r - 1]) && Blocked(g[i - 1, r - 1]) && Blocked(g[i + 1, r - 1]))   // hd-climb", "while (false)   // hd-climb"),
        ("hd-sides", HB, HP, "if (Blocked(g[i, j]) || !Blocked(g[i - 1, j]) || !Blocked(g[i + 1, j]))", "if (Blocked(g[i, j]))"),
        ("hd-feet", HB, HP, "ty = (int)MathF.Floor((fy - 1f) / TileCollision.TilePx);\n\t\t\tint i = tx - m.TileX", "ty = (int)MathF.Floor(fy / TileCollision.TilePx);\n\t\t\tint i = tx - m.TileX"),
        ("hd-primary", HB, HP, "if (r.Phase != firstPass)", "if (false)"),
        ("hd-merge", HB, HP, "if (have.Lx == r.Lx && have.Ly == r.Ly && have.Rx == r.Rx)", "if (have.Lx == r.Lx && have.Ly == r.Ly && have.Rx == r.Rx && have.Recs[0].Phase == r.Phase)"),
        ("hd-filters", HB, HP, "int fail = g.Taken ? 5 : Slot(g.Primary, g.Phase);", "int fail = 5;"),
        ("hd-throttle-wired", HB, HP, "if (!Throttle.Allow(g.Key, (int)g.Primary, frame, out int suppressed))", "int suppressed = 0;\n\t\t\t\tif (false)"),
        ("hd-legend", HB, HP, "if (!_legend)\n\t\t\t{\n\t\t\t\t_legend = true;", "if (false)\n\t\t\t{\n\t\t\t\t_legend = true;"),
        ("hd-taken-silent", HB, HP, "if (g.Taken && !batch.All)", "if (false)"),
        ("hd-install-hook", HB, HP, "TileCollision.HoleDiagHook = OnBatch;", ";"),
        ("hd-uninstall", HB, HP, "TileCollision.HoleDiagHook = null;", ";"),
        ("hd-replay-all", HB, HP, "HoleDiagAll = true,", "HoleDiagAll = false,"),
        ("hd-replay-installed", HB, HP, "Installed = mesh,", "Installed = null,"),
        ("hd-span", HB, HP, "if (px >= a - 1f && px <= z + 1f)", "if (false)"),
        ("hd-bottom-open", HB, HP, "row >= 2 * b.Height ? \"open to the window's end y=\"", "row >= 20 * b.Height ? \"open to the window's end y=\""),
        # ---- holes: the wiring in the streamer
        ("hd-world", HB, HP, "public static void WorldChanged() { Throttle.Reset(); Watch.Reset(); }   // hd-world", "public static void WorldChanged() { }   // hd-world"),
        ("hd-glue-world", HB, WORLD, "HoleDiagLog.WorldChanged();", ";"),
        ("hd-glue-install", HB, WORLD, "HoleDiagLog.Install(line => Mod.Logger.Info(line), () => Main.GameUpdateCount, HoleLiquidChar, HoleRawCell);", ";"),
        ("hd-glue-uninstall", HB, WORLD, "HoleDiagLog.Uninstall();", ";"),
        ("hd-glue-step", HB, WORLD, "HoleDiagLog.Watch.Step(now, m, TileCollision.KeepOut);", ";"),
        ("hd-glue-order", HB, WORLD, "TileCollision.KeepOut.Clear();\n\t\t\tTileCollision.KeepOut.Add(", "TileCollision.KeepOut.Clear();\n\t\t\tHoleDiagLog.Watch.Step(now, m, TileCollision.KeepOut);\n\t\t\tTileCollision.KeepOut.Add("),
        ("hd-glue-liquid", HB, WORLD, "\t\t\tTile t = Main.tile[x, y];\n\t\t\tif (!t.HasUnactuatedTile)\n\t\t\t\treturn TileCell.Empty;",
         "\t\t\tTile t = Main.tile[x, y];\n\t\t\tif (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava)\n\t\t\t\treturn TileCell.Solid;\n\t\t\tif (!t.HasUnactuatedTile)\n\t\t\t\treturn TileCell.Empty;"),
        # ---- stage (10d / 10d2 / 10p): the clamp of the view and the origin of the picture
        ("stage-clamp-void", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "ViewTileY = Math.Clamp(ViewTileY, -tilesH * 0.25f, Math.Max(-tilesH * 0.25f, World.Height - tilesH * 0.75f));",
         "ViewTileY = Math.Clamp(ViewTileY, 0f, Math.Max(0f, World.Height - tilesH * 0.75f));"),
        ("stage-clamp-wide", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "ViewTileY = Math.Clamp(ViewTileY, -tilesH * 0.25f, Math.Max(-tilesH * 0.25f, World.Height - tilesH * 0.75f));",
         "ViewTileY = Math.Clamp(ViewTileY, -tilesH * 100f, Math.Max(-tilesH * 100f, World.Height + tilesH * 100f));"),
    ]
