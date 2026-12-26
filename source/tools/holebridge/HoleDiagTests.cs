// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using MeleeTerraria.Common.Engine;

// 2026-10-23, Sol's "hoyos de 1 bloque, caso lava/cavidad" (INVESTIGACION_SOL_HOYOS_LAVA): the user fell into a 1-tile hole over a lava cavity and
// stayed; the code alone could not say why no bridge was there. Two halves, both on the REAL TileCollision.Build:
//  - Cavities(): the fixtures the suite lacked (a thin 1-tile floor over a cavity, over lava or water, over a shaft that leaves the window, the
//    hole at the window's edge, a platform above a rim) and the bridge decision each must give;
//  - Diag*(): the hole diagnostics (HoleDiagPolicy.cs, the hooks in the gap pass): the pass decides exactly the same with them on, a hole near a
//    fighter that is not bridged says which filter stopped it, a fighter inside a 1-tile column gets one fall-in report, and the throttle keeps
//    the log quiet.
static partial class HoleBridgeTests
{
	const int BandRow = 40;   // the thin floor: one tile of solid, with the hole through it

	// A world totalW tiles wide, H tall: solid from BandRow down, a hole of holeW tiles at column hx through the band, and under the band a cavity
	// from hx - 20 to hx + 20 (rows below the band down to cavityBottom, or to the bottom of the grid when cavityBottom >= H: the shaft leaves the window).
	static TileCell[,] ThinWorld(int totalW, int hx, int holeW, int cavityBottom)
	{
		var g = new TileCell[totalW, H];
		for (int x = 0; x < totalW; x++)
			for (int y = BandRow; y < H; y++) g[x, y] = TileCell.Solid;
		for (int x = Math.Max(0, hx - 20); x < Math.Min(totalW, hx + 20); x++)
			for (int y = BandRow + 1; y < Math.Min(H, cavityBottom); y++) g[x, y] = TileCell.Empty;
		for (int x = hx; x < hx + holeW; x++) g[x, BandRow] = TileCell.Empty;
		return g;
	}

	static TileCell[,] Window(TileCell[,] world, int x0)
	{
		var g = new TileCell[W, H];
		for (int x = 0; x < W; x++)
			for (int y = 0; y < H; y++) g[x, y] = world[x0 + x, y];
		return g;
	}

	static TileCell[,] Copy(TileCell[,] g) => (TileCell[,])g.Clone();

	static List<(float X, float Y)> Feet(params (float X, float Y)[] f) => new List<(float X, float Y)>(f);

	// feet one px under the floor line, in the middle of the hole at column 60: inside the band's slot
	static readonly (float X, float Y) InSlotFeet = (60 * 16 + 8f, BandRow * 16 + 6f);
	// standing on the left rim
	static readonly (float X, float Y) OnRimFeet = (58 * 16 + 8f, BandRow * 16);

	static float BridgeBottom(CollisionMesh m)
	{
		foreach (Region r in Regions(m))
			if (CoversHole(r)) return r.Bottom;
		return float.NaN;
	}

	static bool HasBridgeOver(CollisionMesh m, out Region bridge)
	{
		foreach (Region r in Regions(m))
			if (CoversHole(r)) { bridge = r; return true; }
		bridge = default;
		return false;
	}

	// A test that throws is one failed test with the exception named, not the end of the suite (a mutation control would otherwise stop on its first crash).
	static void Guard(string name, Action test)
	{
		try
		{
			test();
		}
		catch (Exception ex)
		{
			Test($"{name} ran to the end", false, ex.GetType().Name + ": " + ex.Message);
		}
	}

	static void Cavities()
	{
		var open = ThinWorld(W, 60, 1, 56);     // a cavity 15 rows high under the band
		var lava = ThinWorld(W, 60, 1, 56);     // the same cells: lava is not a cell (Classify reads no liquid)
		var water = ThinWorld(W, 60, 1, 56);
		var shaft = ThinWorld(W, 60, 1, H);     // the cavity leaves the bottom of the window
		var wide = ThinWorld(W, 60, 2, 56);     // a two-tile opening
		var wideShaft = ThinWorld(W, 60, 2, H);

		foreach (bool ramps in new[] { false, true })
		{
			CollisionMesh a = Build(open, ramps, 1);
			bool found = HasBridgeOver(a, out Region br);
			Test($"thin floor over an open cavity: the 1-tile hole is bridged (ramps {ramps})",
				a != null && a.GapBridges == 1 && found && MathF.Abs(MathF.Abs(br.X1 - br.X0) - 16f) < 0.01f && MathF.Abs(br.Y0 - RimY) < 0.01f && MathF.Abs(br.Y1 - RimY) < 0.01f,
				a == null ? _why : a.Summary());
			Test($"... the bridge is one chain with both rims and the bottom it found is the cavity's floor, row 56 (ramps {ramps})",
				found && SpanCount(a, RimY, HoleL, HoleR) == 1 && MathF.Abs(br.Bottom - 56 * 16f) < 0.01f, found ? $"bottom {br.Bottom}" : "no bridge");
			CollisionMesh off = Build(open, ramps, 0);
			Test($"... the band's undersides stay: the same ceilings as with the gate off (ramps {ramps})",
				a.Ceilings == off.Ceilings && off.GapBridges == 0, $"{a.Ceilings} vs {off.Ceilings}");
			Test($"... the hole stays in the tiles (ramps {ramps})", a.Grid[60, BandRow] == TileCell.Empty && a.Grid[60, BandRow + 1] == TileCell.Empty);
			string bad = Validate(a);
			Test($"... and the mesh is valid (ramps {ramps})", bad == null, bad);

			CollisionMesh l = Build(lava, ramps, 1), wtr = Build(water, ramps, 1);
			Test($"lava and water cavities: the grid is the same, so the bridge and the mesh are the same (ramps {ramps})",
				l.Hash == a.Hash && wtr.Hash == a.Hash && l.GapBridges == 1 && wtr.GapBridges == 1, $"{l.Hash:x} {wtr.Hash:x} {a.Hash:x}");

			CollisionMesh s = Build(shaft, ramps, 1);
			bool foundS = HasBridgeOver(s, out Region bs);
			Test($"thin floor over a shaft that leaves the window: bridged, no bottom needed (ramps {ramps})",
				s.GapBridges == 1 && foundS && MathF.Abs(bs.Bottom - H * 16f) < 0.01f, foundS ? $"bottom {bs.Bottom}" : s.Summary());

			CollisionMesh w2 = Build(wide, ramps, 1), w2s = Build(wideShaft, ramps, 1);
			Test($"a two-tile opening over the cavity: no bridge, the same mesh as with the gate off (ramps {ramps})",
				w2.GapBridges == 0 && w2.Hash == Build(wide, ramps, 0).Hash && w2s.GapBridges == 0 && w2s.Hash == Build(wideShaft, ramps, 0).Hash,
				$"{w2.GapBridges} {w2s.GapBridges}");
		}

		// the hole at the window's edge: outside the grid is unknown, never a rim; the same world seen from a window that holds both rims is bridged
		var world = ThinWorld(260, 130, 1, 56);
		foreach (var (x0, col, want, what) in new[]
		{
			(130, 0, 0, "in the first column"),
			(11, W - 1, 0, "in the last column"),
			(129, 1, 1, "in the second column (the left rim is the first)"),
			(12, W - 2, 1, "in the second to last column (the right rim is the last)"),
			(127, 3, 1, "inside the window"),
		})
		{
			var win = Window(world, x0);
			CollisionMesh m = Build(win, false, 1);
			Test($"the hole {what}: {(want == 1 ? "bridged" : "no bridge towards the unknown outside")}",
				m != null && m.GapBridges == want && win[col, BandRow] == TileCell.Empty, m?.Summary());
		}
		// the corner: the last column, and the cavity runs out of the bottom too
		var cornerWorld = ThinWorld(260, 130, 1, H);
		CollisionMesh corner = Build(Window(cornerWorld, 11), false, 1);
		Test("the hole in the last column over a shaft that leaves the window (the corner): no bridge", corner != null && corner.GapBridges == 0, corner?.Summary());
		CollisionMesh cornerIn = Build(Window(cornerWorld, 127), false, 1);
		Test("... moved inside the window with both rims it is bridged", cornerIn != null && cornerIn.GapBridges == 1, cornerIn?.Summary());

		// a platform right above the left rim: that floor end is not a rim (CoveredByPlatform) and the hole stays open; one several tiles away does not matter
		var covered = Copy(open);
		covered[59, BandRow - 1] = TileCell.Platform;
		CollisionMesh cov = Build(covered, false, 1);
		Test("a platform right above the left rim: no bridge (that rim is covered)", cov.GapBridges == 0 && cov.Hash == Build(covered, false, 0).Hash, cov.Summary());
		var coveredR = Copy(open);
		coveredR[61, BandRow - 1] = TileCell.Platform;
		CollisionMesh covR = Build(coveredR, false, 1);
		Test("a platform right above the right rim: no bridge either", covR.GapBridges == 0 && covR.Hash == Build(coveredR, false, 0).Hash, covR.Summary());
		var far = Copy(open);
		for (int x = 63; x <= 66; x++) far[x, BandRow - 1] = TileCell.Platform;
		CollisionMesh farm = Build(far, false, 1);
		Test("a platform two tiles to the right of the rim (not above it): the hole is still bridged", farm.GapBridges == 1, farm.Summary());
	}

	// ---------------------------------------------------------------- the diagnostics

	static List<HoleDiagBatch> Collect(TileCell[,] g, bool ramps, List<(float X, float Y)> ko, bool all, CollisionMesh installed, out CollisionMesh mesh)
	{
		var batches = new List<HoleDiagBatch>();
		var opt = new TileCollision.Options { StepRamps = ramps, GapBridgeTiles = 1, KeepOut = ko, Installed = installed, HoleDiag = b => batches.Add(b), HoleDiagAll = all };
		mesh = TileCollision.Build(g, 0, 0, 0, 0, opt, out _why);
		return batches;
	}

	static List<HoleGroup> GroupsOf(List<HoleDiagBatch> bs)
	{
		var all = new List<HoleGroup>();
		foreach (HoleDiagBatch b in bs) all.AddRange(HoleDiagFormat.Groups(b));
		return all;
	}

	static string Describe(List<HoleGroup> gs) => string.Join(" | ", gs.Select(g => $"x{g.HoleTileX} y{g.RimTileY} {g.Primary}/p{g.Phase} [{string.Join(",", g.Recs.Select(r => "p" + r.Phase + ":" + r.Why))}]"));

	// The diagnostics change nothing the pass decides: the same meshes, bit for bit, with a sink and a fighter near as without.
	static void DiagInvariance()
	{
		var scenes = new List<(string Name, TileCell[,] Grid)>();
		foreach (string shape in OneTile.Concat(Wide).Concat(new[] { "platc1" }))
			scenes.Add((shape, Scene(shape, 0)));
		scenes.Add(("thin cavity", ThinWorld(W, 60, 1, 56)));
		scenes.Add(("thin shaft", ThinWorld(W, 60, 1, H)));
		scenes.Add(("thin wide", ThinWorld(W, 60, 2, 56)));
		var kos = new[]
		{
			Feet(InSlotFeet), Feet(OnRimFeet), Feet(InSlotFeet, OnRimFeet), Feet((60 * 16 + 8f, 60 * 16f)), Feet((20f, 20f)),
		};
		int checkedBuilds = 0;
		string bad = "";
		foreach (var (name, grid) in scenes)
			foreach (bool ramps in new[] { false, true })
				foreach (var ko in kos)
					foreach (bool all in new[] { false, true })
					{
						CollisionMesh plain = Build(grid, ramps, 1, ko);
						var calls = 0;
						var opt = new TileCollision.Options { StepRamps = ramps, GapBridgeTiles = 1, KeepOut = ko, HoleDiag = _ => calls++, HoleDiagAll = all };
						CollisionMesh with = TileCollision.Build(grid, 0, 0, 0, 0, opt, out _);
						checkedBuilds++;
						if (plain.Hash != with.Hash || plain.GapBridges != with.GapBridges || plain.DeferredGaps != with.DeferredGaps
						    || plain.Summary() != with.Summary())
							bad += $"{name} ramps {ramps} ko {ko.Count} all {all}; ";
					}
		Test($"the diagnostics change no mesh: {checkedBuilds} builds (scenes x ramps x fighters x all) are bit-identical with a sink and a fighter near", bad.Length == 0, bad);
		// a throwing sink costs nothing either
		int before = TileCollision.HoleDiagErrors;
		var thrower = new TileCollision.Options { StepRamps = false, GapBridgeTiles = 1, KeepOut = Feet(InSlotFeet), HoleDiag = _ => throw new InvalidOperationException("sink"), HoleDiagAll = true };
		CollisionMesh survived = TileCollision.Build(ThinWorld(W, 60, 1, 56), 0, 0, 0, 0, thrower, out _);
		Test("a sink that throws is swallowed: the mesh is built and the error is counted",
			survived != null && TileCollision.HoleDiagErrors == before + 1 && survived.Hash == Build(ThinWorld(W, 60, 1, 56), false, 1, Feet(InSlotFeet)).Hash);
		// no fighter in the keep-out: nothing is collected, the sink is not even called
		int none = 0;
		TileCollision.Build(ThinWorld(W, 60, 1, 56), 0, 0, 0, 0, new TileCollision.Options { GapBridgeTiles = 1, StepRamps = false, KeepOut = new List<(float X, float Y)>(), HoleDiag = _ => none++, HoleDiagAll = true }, out _);
		Test("without a fighter in the keep-out the sink is never called", none == 0);
	}

	static void DiagVerdicts()
	{
		var open = ThinWorld(W, 60, 1, 56);
		// a bridged hole, a fighter on its rim: silent in an ordinary build, one "installed" verdict for the replay
		var quiet = Collect(open, false, Feet(OnRimFeet), false, null, out _);
		Test("a hole that is bridged, with a fighter on its rim: an ordinary build reports nothing", quiet.Count == 0, quiet.Count.ToString());
		var replay = Collect(open, false, Feet(OnRimFeet), true, null, out CollisionMesh installed);
		var gs = GroupsOf(replay);
		Test("... the replay reports it as installed: tile x=60, rim y=40, one tile wide, bottom the cavity's floor",
			gs.Count == 1 && gs[0].Primary == HoleWhy.Installed && gs[0].Taken && gs[0].HoleTileX == 60 && gs[0].RimTileY == 40 && gs[0].WidthTiles == 1
			&& gs[0].Recs[0].BottomRow == 112, Describe(gs));
		// a fighter inside the slot: the bridge waits
		var inside = Collect(open, false, Feet(InSlotFeet), true, null, out CollisionMesh waiting);
		var gi = GroupsOf(inside);
		Test("a fighter inside the slot while the mesh is built: the verdict is deferred (and the mesh lists the hole as waiting)",
			gi.Count == 1 && gi[0].Primary == HoleWhy.Deferred && waiting.DeferredGaps == 1 && waiting.GapBridges == 0, Describe(gi));
		// the engine already holds the bridge: kept whoever stands near it
		var held = Collect(open, false, Feet(InSlotFeet), true, installed, out CollisionMesh kept);
		var gh = GroupsOf(held);
		Test("the engine already holds the bridge and the fighter is under it: the verdict is held, the bridge stays",
			gh.Count == 1 && gh[0].Primary == HoleWhy.Held && kept.GapBridges == 1, Describe(gh));
		// far from every fighter nothing is collected
		var farAway = Collect(open, false, Feet((60 * 16f + 8, 60 * 16f + 640f), (10 * 16f, 40 * 16f)), true, null, out _);
		Test("a fighter far from the hole (sideways or more than 40 tiles under it): no verdict at all", farAway.Count == 0, farAway.Count.ToString());

		// rejections an ordinary build reports
		var covered = Copy(open);
		covered[59, BandRow - 1] = TileCell.Platform;
		var gc = GroupsOf(Collect(covered, false, Feet(OnRimFeet), false, null, out _));
		Test("a platform right above the left rim: one hole, rejected by the left rim's CoveredByPlatform (the mirror pass only adds that a floor reaches the hole)",
			gc.Count == 1 && gc[0].Primary == HoleWhy.LeftCovered && !gc[0].Taken && gc[0].Phase == 1 && gc[0].Recs.Any(r => r.Phase == 2 && r.Why == HoleWhy.LeftChain), Describe(gc));
		var coveredR = Copy(open);
		coveredR[61, BandRow - 1] = TileCell.Platform;
		var gr = GroupsOf(Collect(coveredR, false, Feet(OnRimFeet), false, null, out _));
		Test("a platform right above the right rim: rejected by the right rim's CoveredByPlatform in both passes",
			gr.Count == 1 && gr[0].Primary == HoleWhy.RightCovered && gr[0].Recs.Any(r => r.Phase == 2 && r.Why == HoleWhy.RightCovered), Describe(gr));
		// a pit two tiles wide is not a 1-tile candidate: no verdict, no line
		var wideQuiet = Collect(ThinWorld(W, 60, 2, 56), false, Feet((60 * 16f + 16f, BandRow * 16f - 1f), (59 * 16f + 8f, BandRow * 16f)), true, null, out _);
		Test("a two-tile opening with fighters at its mouth and rims: no candidate, nothing collected", wideQuiet.Count == 0, wideQuiet.Count.ToString());
		// ... and neither are a cliff, a pillar or a step beside a fighter
		var cliff = new TileCell[W, H];
		for (int x = 0; x < W; x++)
			for (int y = x < 60 ? 40 : 46; y < H; y++) cliff[x, y] = TileCell.Solid;
		var pillar = new TileCell[W, H];
		for (int x = 0; x < W; x++)
			for (int y = 40; y < H; y++) pillar[x, y] = TileCell.Solid;
		for (int y = 37; y < 40; y++) pillar[60, y] = TileCell.Solid;
		var flat = new TileCell[W, H];
		for (int x = 0; x < W; x++)
			for (int y = 40; y < H; y++) flat[x, y] = TileCell.Solid;
		// a step up with a platform over the low ground's last tile: that floor end is covered, but there is no hole beside it
		var stepPlat = new TileCell[W, H];
		for (int x = 0; x < W; x++)
			for (int y = x < 60 ? 42 : 40; y < H; y++) stepPlat[x, y] = TileCell.Solid;
		stepPlat[59, 41] = TileCell.Platform;
		int noise = 0;
		string noisy = "";
		foreach (var (g, name) in new[] { (cliff, "cliff"), (pillar, "pillar"), (flat, "flat ground"), (stepPlat, "step under a platform") })
			foreach (var feet in new[] { Feet((60 * 16f, 40 * 16f)), Feet((59 * 16f + 8f, 37 * 16f)), Feet((61 * 16f + 8f, 45 * 16f)), Feet((59 * 16f + 8f, 42 * 16f)), Feet((60 * 16f - 4f, 42 * 16f)) })
			{
				int n = Collect(g, false, feet, false, null, out _).Count;
				noise += n;
				if (n > 0) noisy += name + " ";
			}
		Test("a cliff, a pillar, a step under a platform and flat ground with a fighter beside them: an ordinary build reports nothing", noise == 0, noisy);

		// the window's edge: the rim outside the grid is unknown, and the verdict says so
		var world = ThinWorld(260, 130, 1, 56);
		var firstCol = GroupsOf(Collect(Window(world, 130), false, Feet((8f, BandRow * 16f - 1f)), false, null, out _));
		Test("the hole in the window's first column: the filter that stopped it is the window's edge",
			firstCol.Count == 1 && firstCol[0].Primary == HoleWhy.WindowEdge && firstCol[0].HoleTileX == 0, Describe(firstCol));
		var lastCol = GroupsOf(Collect(Window(world, 11), false, Feet(((W - 1) * 16f + 8f, BandRow * 16f - 1f)), false, null, out _));
		Test("the hole in the window's last column: the window's edge too (the right rim is outside)",
			lastCol.Count == 1 && lastCol[0].Primary == HoleWhy.WindowEdge && lastCol[0].HoleTileX == W - 1, Describe(lastCol));
		var inner = Collect(Window(world, 127), false, Feet((3 * 16f + 8f, BandRow * 16f - 1f)), false, null, out _);
		Test("... and in the window's interior, bridged: nothing to report", inner.Count == 0, inner.Count.ToString());
	}

	static void DiagThrottle()
	{
		var t = new HoleDiagThrottle();
		const long hole = 123456789L;
		bool first = t.Allow(hole, 1, 1000, out int lost0);
		bool again = t.Allow(hole, 1, 1000 + HoleDiagThrottle.RepeatFrames - 1, out _);
		bool later = t.Allow(hole, 1, 1000 + HoleDiagThrottle.RepeatFrames, out _);
		Test("throttle: a hole's first line is written, the same verdict again only after the repeat gap",
			first && lost0 == 0 && !again && later, $"{first} {again} {later}");
		var t2 = new HoleDiagThrottle();
		t2.Allow(hole, 1, 5000, out _);
		bool tooSoon = t2.Allow(hole, 2, 5000 + HoleDiagThrottle.ChangeGapFrames - 1, out _);
		bool changed = t2.Allow(hole, 2, 5000 + HoleDiagThrottle.ChangeGapFrames, out _);
		bool backAgain = t2.Allow(hole, 2, 5000 + HoleDiagThrottle.ChangeGapFrames + 1, out _);
		Test("throttle: a changed verdict on the same hole is written after the short gap, then it is the same verdict again",
			!tooSoon && changed && !backAgain, $"{tooSoon} {changed} {backAgain}");
		var t3 = new HoleDiagThrottle();
		int written = 0, lostSeen = 0;
		for (int i = 0; i < HoleDiagThrottle.BurstLines + 4; i++)
			if (t3.Allow(1000 + i, 1, 100 + (uint)i, out int lost)) { written++; lostSeen += lost; }
		bool afterBurst = t3.Allow(9999, 1, 100 + HoleDiagThrottle.BurstFrames + 5, out int lostLater);
		Test("throttle: at most six lines in five seconds for all holes together; the next line says how many were lost",
			written == HoleDiagThrottle.BurstLines && afterBurst && lostLater == 4 && lostSeen == 0, $"{written} lost {lostLater}");
		var t4 = new HoleDiagThrottle();
		for (int i = 0; i < HoleDiagThrottle.MaxHoles + 40; i++)
			t4.Allow(5000 + i, 1, (uint)(i * 400), out _);
		Test("throttle: the table holds at most 128 holes", t4.Holes == HoleDiagThrottle.MaxHoles, t4.Holes.ToString());
		// the oldest goes first: hole 0 was written at frame 0, so it is the one forgotten and it may be written again at once
		var t5 = new HoleDiagThrottle();
		for (int i = 0; i < HoleDiagThrottle.MaxHoles; i++)
			t5.Allow(7000 + i, 1, (uint)(i * 400), out _);
		t5.Allow(99999, 1, (uint)(HoleDiagThrottle.MaxHoles * 400), out _);
		bool oldestForgotten = t5.Allow(7000, 1, (uint)(HoleDiagThrottle.MaxHoles * 400 + 400), out _);
		bool newestRemembered = !t5.Allow(7000 + HoleDiagThrottle.MaxHoles - 1, 1, (uint)(HoleDiagThrottle.MaxHoles * 400 + 800), out _);
		Test("throttle: when the table is full the oldest hole is the one forgotten", oldestForgotten && newestRemembered, $"{oldestForgotten} {newestRemembered}");
		var t6 = new HoleDiagThrottle();
		t6.Allow(hole, 1, 90000, out _);
		Test("throttle: a clock that went back (a new world) does not freeze the line", t6.Allow(hole, 1, 50, out _));
	}

	static void DiagFormat()
	{
		var all = Enum.GetValues<TileCell>();
		var letters = new HashSet<char>(all.Select(HoleDiagFormat.CellChar));
		Test("format: every cell shape has its own letter and none is '?'", letters.Count == all.Length && !letters.Contains('?'), string.Join("", letters));
		var g = new TileCell[3, 2];
		g[0, 0] = TileCell.Solid; g[1, 0] = TileCell.Empty; g[2, 0] = TileCell.Platform; g[0, 1] = TileCell.HalfBlock; g[1, 1] = TileCell.SlopeDownLeft; g[2, 1] = TileCell.PlatformSlopeDownRight;
		string rows = HoleDiagFormat.Rows(g, 10, 20, 9, 13, 19, 22, null);
		Test("format: rows run top to bottom, '/' between them, '?' outside the window",
			rows == "?????/?#.=?/?haf?/?????", rows);
		string liquids = HoleDiagFormat.Rows(g, 10, 20, 10, 12, 20, 21, (x, y) => x == 11 && y == 21 ? 'l' : '.');
		Test("format: the liquid map has the same shape and comes from the callback", liquids == ".../.l.", liquids);

		// one golden line: the covered-rim hole, the fighter on the rim, frame 1234, no liquid and no raw data
		var covered = ThinWorld(W, 60, 1, 56);
		covered[59, BandRow - 1] = TileCell.Platform;
		var bs = Collect(covered, false, Feet(OnRimFeet), false, null, out _);
		HoleGroup hg = HoleDiagFormat.Groups(bs[0])[0];
		string line = HoleDiagFormat.HoleLine(bs[0], hg, 1234, 0, null, null);
		const string golden = "[holediag] f=1234 hole tile x=60 w=1 rim y=40 rims L(59,40)|R(61,40) verdict=no bridge: LeftCovered; " +
			"filters startRim:FAIL(LeftCovered) window:- hole:- depth:- farRim:- occupied:-; attempts p1(dy0px)=LeftCovered p2=LeftChain; " +
			"feet #0 px(936.0,640.0) tile(58,39) dx=-2 dy=-1 above the rim line; " +
			"cells x57..63 y37..46 [......./......./..=..../###.###/......./......./......./......./......./.......]";
		Test("format: the hole line, exactly", line == golden, line);
		// the same hole with a liquid map and Terraria's raw tiles, and the burst note
		string full = HoleDiagFormat.HoleLine(bs[0], hg, 77, 3, (x, y) => y > 40 ? 'l' : '.', (x, y) => "T" + x + "." + y);
		Test("format: liquid map, raw tiles and the lost-lines note are appended when there is something to say",
			full.Contains(" liquid [") && full.Contains('l') && full.Contains(" raw L(59,40)=T59.40 R(61,40)=T61.40 in(60,40)=T60.40 under(60,41)=T60.41") && full.EndsWith("; 3 line(s) lost to the burst limit"), full);
		// the bridged hole: the fixed filters all ok, occupied named
		var bridged = Collect(ThinWorld(W, 60, 1, 56), false, Feet(OnRimFeet), true, null, out _);
		string ok = HoleDiagFormat.HoleLine(bridged[0], HoleDiagFormat.Groups(bridged[0])[0], 5, 0, null, null);
		Test("format: a bridged hole lists every filter ok, the bridge and the bottom", ok.Contains("verdict=bridge installed; filters startRim:ok window:ok hole:ok depth:ok farRim:ok occupied:no; bottom first blocked row y=56;"), ok);
		var deferred = Collect(ThinWorld(W, 60, 1, 56), false, Feet(InSlotFeet), true, null, out _);
		string wait = HoleDiagFormat.HoleLine(deferred[0], HoleDiagFormat.Groups(deferred[0])[0], 5, 0, null, null);
		Test("format: a deferred hole says a fighter is inside and occupied:yes", wait.Contains("verdict=bridge deferred (a fighter is inside the slot)") && wait.Contains("occupied:yes (waits)") && wait.Contains("below the rim line"), wait);
		var open = Collect(ThinWorld(W, 60, 1, H), false, Feet(OnRimFeet), true, null, out _);
		string shaft = HoleDiagFormat.HoleLine(open[0], HoleDiagFormat.Groups(open[0])[0], 5, 0, null, null);
		Test("format: a shaft that leaves the window says the bottom is open to the window's end", shaft.Contains("bottom open to the window's end y=70"), shaft);
		// a rejected 'not deeper' verdict names the rows (built by hand: the pass reaches it only on contrived geometry)
		var hand = new HoleDiagBatch { Grid = new TileCell[W, H], TileX = 0, TileY = 0, Width = W, Height = H, Feet = Feet(OnRimFeet) };
		hand.Recs.Add(new HoleRec { Why = HoleWhy.NotDeeper, Phase = 1, Lx = 120, Ly = 80, Rx = 122, Ry = 81, Dy = 1, FloorRow = 81 });
		string deeper = HoleDiagFormat.HoleLine(hand, HoleDiagFormat.Groups(hand)[0], 9, 0, null, null);
		Test("format: a verdict of the depth filter names the first blocked row and the rim", deeper.Contains("depth:FAIL(NotDeeper first blocked y=40 rim y=40)") && deeper.Contains("p1(dy+8px)=NotDeeper"), deeper);
	}

	static void DiagProbe()
	{
		CollisionMesh open = Build(ThinWorld(W, 60, 1, 56), false, 1);
		bool inSlot = HoleFallProbe.InSlot(open, InSlotFeet.X, InSlotFeet.Y, out HoleFallProbe.Slot s);
		Test("probe: feet a little under the floor line, in the band's slot, are inside it (tile 60, rim row 40, feet row 40)",
			inSlot && s.TileX == 60 && s.RimRow == 40 && s.FeetRow == 40, $"{inSlot} {s.TileX} {s.RimRow} {s.FeetRow}");
		Test("probe: feet on the bridge (the floor line) are above it, not inside", !HoleFallProbe.InSlot(open, 60 * 16 + 8f, BandRow * 16f, out _));
		Test("probe: feet well above the rim are not inside", !HoleFallProbe.InSlot(open, 60 * 16 + 8f, BandRow * 16f - 100f, out _));
		Test("probe: feet in the cavity under the band have no walls beside them: not inside", !HoleFallProbe.InSlot(open, 60 * 16 + 8f, 45 * 16f, out _));
		Test("probe: feet inside solid ground are not in a slot", !HoleFallProbe.InSlot(open, 10 * 16 + 8f, 45 * 16f, out _));
		CollisionMesh wide = Build(ThinWorld(W, 60, 2, 56), false, 1);
		Test("probe: a two-tile opening is not a 1-tile column", !HoleFallProbe.InSlot(wide, 60 * 16 + 8f, BandRow * 16f + 6f, out _) && !HoleFallProbe.InSlot(wide, 61 * 16 + 8f, BandRow * 16f + 6f, out _));
		CollisionMesh deep = Build(Scene("h1d4", 0), false, 1);
		bool in4 = HoleFallProbe.InSlot(deep, 60 * 16 + 8f, 43 * 16f + 6f, out HoleFallProbe.Slot s4);
		Test("probe: four rows down a 1-tile shaft the rim is still row 40 (it climbs the walls)", in4 && s4.TileX == 60 && s4.RimRow == 40 && s4.FeetRow == 43, $"{in4} {s4.RimRow} {s4.FeetRow}");
		var world = ThinWorld(260, 130, 1, 56);
		CollisionMesh edge = Build(Window(world, 130), false, 1);
		Test("probe: the window's first and last column never count (a side is outside)",
			!HoleFallProbe.InSlot(edge, 8f, BandRow * 16f + 6f, out _) && !HoleFallProbe.InSlot(open, 8f, BandRow * 16f + 6f, out _) && !HoleFallProbe.InSlot(open, (W - 1) * 16 + 8f, BandRow * 16f + 6f, out _));
		Test("probe: no mesh, or a mesh without cells, answers false", !HoleFallProbe.InSlot(null, 1, 1, out _) && !HoleFallProbe.InSlot(new CollisionMesh(), 1, 1, out _));
	}

	sealed class LogCapture
	{
		public readonly List<string> Lines = new();
		public uint Frame;
		public void Install()
		{
			Lines.Clear();
			HoleDiagLog.Install(Lines.Add, () => Frame, null, null);
			TileCollision.KeepOut.Clear();
		}
		public int Count(string text) => Lines.Count(l => l.Contains(text, StringComparison.Ordinal));
	}

	static void DiagWatch()
	{
		var cap = new LogCapture();
		try
		{
			var scene = ThinWorld(W, 60, 1, 56);
			CollisionMesh bridged = Build(scene, false, 1);    // the bridge is installed in the mesh the engine holds
			cap.Install();
			var watch = HoleDiagLog.Watch;
			// 14 frames inside the slot: a fighter falling through it, no report
			for (uint f = 1; f <= HoleDiagWatch.DwellFrames - 1; f++) { cap.Frame = f; watch.Step(f, bridged, Feet(InSlotFeet)); }
			Test("watch: 14 frames inside the slot are a fall through it, not a report", cap.Lines.Count == 0 && watch.Reports == 0);
			cap.Frame = 15;
			watch.Step(15, bridged, Feet(InSlotFeet));
			Test("watch: the 15th frame writes the report: the legend, the fall-in header and the hole the replay found",
				watch.Reports == 1 && cap.Lines.Count == 3 && cap.Lines[0].StartsWith("[holediag] legend:") && cap.Lines[1].Contains("fall-in fighter #0") && cap.Lines[2].Contains("hole tile x=60"),
				string.Join("\n", cap.Lines));
			string head = cap.Lines[1], hole = cap.Lines[2];
			Test("... the header names the feet, the column, the rim, the mesh's bridge over it and the cells",
				head.Contains("feet px(968.0,646.0) tile(60,40)") && head.Contains("in a 1-tile column: rim y=40, 1 row(s) down, 15 frames inside")
				&& head.Contains("mesh: gap bridges 1, 0 waiting, gap width gate 1") && head.Contains("over this column: installed [960,640,976,640] no waiting span")
				&& head.Contains("cells x57..63 y37..44 [") && !head.Contains(" liquid ") && !head.Contains(" raw "), head);
			Test("... and the replay says the engine HOLDS the bridge the fighter is under, with every filter ok",
				hole.Contains("verdict=bridge held (the engine already has it)") && hole.Contains("filters startRim:ok window:ok hole:ok depth:ok farRim:ok occupied:no")
				&& hole.Contains("feet #0 px(968.0,646.0) tile(60,40) dx=0 dy=0 below the rim line"), hole);
			// staying inside: nothing more; leaving and coming back soon: nothing; much later: again
			for (uint f = 16; f < 60; f++) { cap.Frame = f; watch.Step(f, bridged, Feet(InSlotFeet)); }
			Test("watch: staying inside writes nothing more", cap.Lines.Count == 3 && watch.Reports == 1);
			for (uint f = 60; f < 70; f++) { cap.Frame = f; watch.Step(f, bridged, Feet(OnRimFeet)); }
			for (uint f = 70; f < 100; f++) { cap.Frame = f; watch.Step(f, bridged, Feet(InSlotFeet)); }
			Test("watch: out and back in within the repeat gap writes nothing (the throttle remembers the hole)", cap.Lines.Count == 3 && watch.Reports == 1);
			uint later = 100 + HoleDiagThrottle.RepeatFrames;
			for (uint f = later; f < later + 5; f++) { cap.Frame = f; watch.Step(f, bridged, Feet(OnRimFeet)); }
			for (uint f = later + 5; f < later + 25; f++) { cap.Frame = f; watch.Step(f, bridged, Feet(InSlotFeet)); }
			Test("watch: after the repeat gap the same hole is reported again", watch.Reports == 2 && cap.Lines.Count == 5, $"{watch.Reports} {cap.Lines.Count}");

			// two fighters, two holes: each is counted on his own
			var two = ThinWorld(W, 60, 1, 56);
			two[80, BandRow] = TileCell.Empty;
			CollisionMesh bothHoles = Build(two, false, 1);
			cap.Install();
			uint t0 = 5;
			for (uint f = 0; f < HoleDiagWatch.DwellFrames; f++) { cap.Frame = t0 + f; watch.Step(t0 + f, bothHoles, Feet(InSlotFeet, (80 * 16 + 8f, BandRow * 16f + 6f))); }
			Test("watch: two fighters in two different holes are two reports", watch.Reports == 2 && cap.Count("fall-in fighter #0") == 1 && cap.Count("fall-in fighter #1") == 1, string.Join("\n", cap.Lines));

			// a world change forgets the holes already written and the counts: the same column is reported again at once
			cap.Install();
			for (uint f = 1; f <= HoleDiagWatch.DwellFrames; f++) { cap.Frame = f; watch.Step(f, bridged, Feet(InSlotFeet)); }
			int firstReports = watch.Reports;
			HoleDiagLog.WorldChanged();
			for (uint f = 20; f < 20 + HoleDiagWatch.DwellFrames; f++) { cap.Frame = f; watch.Step(f, bridged, Feet(InSlotFeet)); }
			Test("watch: after a world change the same hole is reported again at once (the throttle and the counts are forgotten)", firstReports == 1 && watch.Reports == 1 && cap.Count("fall-in fighter #0") == 2, $"{firstReports} {watch.Reports} {cap.Count("fall-in fighter #0")}");

			// from one slot straight into another is a new count, not a continued one
			cap.Install();
			for (uint f = 0; f < 10; f++) { cap.Frame = 1 + f; watch.Step(1 + f, bothHoles, Feet(InSlotFeet)); }
			for (uint f = 10; f < 20; f++) { cap.Frame = 1 + f; watch.Step(1 + f, bothHoles, Feet((80 * 16 + 8f, BandRow * 16f + 6f))); }
			Test("watch: moving from one slot straight into another restarts the count (10 + 10 frames are no report)", watch.Reports == 0 && cap.Lines.Count == 0, string.Join("\n", cap.Lines));

			// the bridge was deferred because he was in the slot: the replay says so
			CollisionMesh deferredMesh = Build(scene, false, 1, Feet(InSlotFeet));
			cap.Install();
			for (uint f = 1; f <= HoleDiagWatch.DwellFrames; f++) { cap.Frame = f; watch.Step(f, deferredMesh, Feet(InSlotFeet)); }
			Test("watch: with the bridge waiting for him, the header lists the waiting span and the replay says deferred",
				deferredMesh.DeferredGaps == 1 && cap.Lines[1].Contains("gap bridges 0, 1 waiting") && cap.Lines[1].Contains("no installed span waiting [960,640,976,640]")
				&& cap.Count("verdict=bridge deferred (a fighter is inside the slot)") == 1 && cap.Count("occupied:yes (waits)") == 1, string.Join("\n", cap.Lines));

			// a hole nothing bridged: the platform above the left rim
			var coveredScene = Copy(scene);
			coveredScene[59, BandRow - 1] = TileCell.Platform;
			CollisionMesh coveredMesh = Build(coveredScene, false, 1);
			cap.Install();
			for (uint f = 1; f <= HoleDiagWatch.DwellFrames; f++) { cap.Frame = f; watch.Step(f, coveredMesh, Feet(InSlotFeet)); }
			Test("watch: a hole nothing bridged: the header has no span over the column and the replay names the filter that stopped it",
				cap.Lines[1].Contains("gap bridges 0") && cap.Lines[1].Contains("no installed span no waiting span") && cap.Count("verdict=no bridge: LeftCovered") == 1
				&& cap.Count("startRim:FAIL(LeftCovered)") == 1, string.Join("\n", cap.Lines));

			// a mesh built with the gap pass off: said, not guessed
			CollisionMesh gateOff = Build(scene, false, 0);
			cap.Install();
			for (uint f = 1; f <= HoleDiagWatch.DwellFrames; f++) { cap.Frame = f; watch.Step(f, gateOff, Feet(InSlotFeet)); }
			Test("watch: a mesh built with the gap pass off says so (no replay is run)", cap.Count("the mesh was built with the gap pass off") == 1 && cap.Count("hole tile x=") == 0, string.Join("\n", cap.Lines));

			// a dead-end well: a 1-tile column the gap pass has no candidate for
			var well = new TileCell[W, H];
			for (int x = 0; x < W; x++)
				for (int y = 20; y < H; y++) well[x, y] = TileCell.Solid;
			for (int y = 25; y < 35; y++) well[60, y] = TileCell.Empty;
			CollisionMesh wellMesh = Build(well, false, 1);
			cap.Install();
			var wellFeet = Feet((60 * 16 + 8f, 30 * 16f + 6f));
			for (uint f = 1; f <= HoleDiagWatch.DwellFrames; f++) { cap.Frame = f; watch.Step(f, wellMesh, wellFeet); }
			Test("watch: a well closed at the top is a column but not a hole the pass can see: the replay says it looked at nothing",
				cap.Count("fall-in fighter #0") == 1 && cap.Count("rim y=25") == 1 && cap.Count("the gap pass looked at no hole within two tiles of column x=60") == 1, string.Join("\n", cap.Lines));

			// without a sink the watch does nothing, and it never allocates a report
			HoleDiagLog.Uninstall();
			var quietCap = cap.Lines.Count;
			for (uint f = 1; f <= 40; f++) watch.Step(f, bridged, Feet(InSlotFeet));
			Test("watch: with the diagnostics off nothing is written", cap.Lines.Count == quietCap);
		}
		finally
		{
			HoleDiagLog.Uninstall();
		}
	}

	// the hook an ordinary build uses (HoleDiagLog.OnBatch): one line per hole near a fighter that was rejected, throttled, the legend once
	static void DiagHook()
	{
		var cap = new LogCapture();
		try
		{
			cap.Install();
			var covered = ThinWorld(W, 60, 1, 56);
			covered[59, BandRow - 1] = TileCell.Platform;
			var opt = new TileCollision.Options { StepRamps = false, GapBridgeTiles = 1, KeepOut = Feet(OnRimFeet) };
			cap.Frame = 100;
			TileCollision.Build(covered, 0, 0, 0, 0, opt, out _);
			Test("hook: a build that rejects a hole near a fighter writes the legend and one line for the hole",
				cap.Lines.Count == 2 && cap.Lines[0].StartsWith("[holediag] legend:") && cap.Lines[1].Contains("verdict=no bridge: LeftCovered") && cap.Lines[1].Contains("f=100"), string.Join("\n", cap.Lines));
			cap.Frame = 130;
			TileCollision.Build(covered, 0, 0, 0, 0, opt, out _);
			cap.Frame = 100 + HoleDiagThrottle.RepeatFrames - 1;
			TileCollision.Build(covered, 0, 0, 0, 0, opt, out _);
			Test("hook: the same hole in the next builds is not written again inside the repeat gap", cap.Lines.Count == 2, cap.Lines.Count.ToString());
			cap.Frame = 100 + HoleDiagThrottle.RepeatFrames;
			TileCollision.Build(covered, 0, 0, 0, 0, opt, out _);
			Test("... and is written again after it, without a second legend", cap.Lines.Count == 3 && cap.Count("legend") == 1);
			// a bridged hole and a wide pit: silence
			int before = cap.Lines.Count;
			cap.Frame = 90000;
			TileCollision.Build(ThinWorld(W, 60, 1, 56), 0, 0, 0, 0, opt, out _);
			TileCollision.Build(ThinWorld(W, 60, 2, 56), 0, 0, 0, 0, opt, out _);
			Test("hook: a bridged hole and a two-tile pit near a fighter write nothing", cap.Lines.Count == before);
			// one rejected hole and one bridged hole near the same fighter: only the rejected one is written
			var mixed = ThinWorld(W, 60, 1, 56);
			mixed[59, BandRow - 1] = TileCell.Platform;
			mixed[63, BandRow] = TileCell.Empty;
			int beforeMixed = cap.Lines.Count;
			cap.Frame = 200000;
			CollisionMesh mixedMesh = TileCollision.Build(mixed, 0, 0, 0, 0, new TileCollision.Options { StepRamps = false, GapBridgeTiles = 1, KeepOut = Feet((62 * 16f, BandRow * 16f - 1f)) }, out _);
			Test("hook: a rejected hole and a bridged one near the same fighter: only the rejected hole is written",
				mixedMesh.GapBridges == 1 && cap.Lines.Count == beforeMixed + 1 && cap.Lines[^1].Contains("hole tile x=60") && cap.Lines[^1].Contains("LeftCovered"), string.Join("\n", cap.Lines.Skip(beforeMixed)));
			// no fighter in the keep-out: silence too (the default keep-out is empty here)
			before = cap.Lines.Count;
			TileCollision.Build(covered, 0, 0, 0, 0, new TileCollision.Options { StepRamps = false, GapBridgeTiles = 1 }, out _);
			Test("hook: a build without fighters writes nothing", cap.Lines.Count == before);
			// the replay never reaches the ordinary hook, and removing the diagnostics removes it
			HoleDiagLog.Uninstall();
			Test("hook: Uninstall leaves no hook behind", TileCollision.HoleDiagHook == null && HoleDiagLog.Sink == null);
		}
		finally
		{
			HoleDiagLog.Uninstall();
			TileCollision.KeepOut.Clear();
		}
	}

	// The wiring in TileCollisionWorld.cs (embedded as text: World.cs): the diagnostics are installed with the log and the frame clock, uninstalled,
	// stepped after the keep-out is filled, and the classifier the gap pass depends on never reads a liquid.
	static void DiagGlue()
	{
		string world;
		using (var stream = typeof(HoleBridgeTests).Assembly.GetManifestResourceStream("World.cs"))
		{
			if (stream == null) { Test("glue: TileCollisionWorld.cs is embedded in the test", false); return; }
			using var reader = new StreamReader(stream);
			world = reader.ReadToEnd();
		}
		static string Between(string text, string from, string to)
		{
			int a = text.IndexOf(from, StringComparison.Ordinal);
			if (a < 0) return null;
			int b = text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
			return b < 0 ? null : text.Substring(a, b - a);
		}
		string classify = Between(world, "public static TileCell Classify(int x, int y)", "/// <summary>The cells of the window");
		Test("glue: Classify, the only reader of Terraria's tiles for the collision, never mentions a liquid (lava and water are empty cells to the gap pass)",
			classify != null && classify.Contains("HasUnactuatedTile") && !classify.Contains("iquid", StringComparison.Ordinal), classify == null ? "Classify not found" : "");
		Test("glue: Load installs the diagnostics with the mod's log and the game's frame",
			world.Contains("HoleDiagLog.Install(line => Mod.Logger.Info(line), () => Main.GameUpdateCount, HoleLiquidChar, HoleRawCell);", StringComparison.Ordinal));
		Test("glue: a world change forgets the throttle and the dwell counts",
			Between(world, "public override void OnWorldUnload()", "public static bool StepRampsWanted()")?.Contains("HoleDiagLog.WorldChanged();") == true);
		Test("glue: Unload removes them", Between(world, "public override void Unload()", "private static char HoleLiquidChar")?.Contains("HoleDiagLog.Uninstall();") == true);
		string pre = Between(world, "public override void PreUpdatePlayers()", "var input = new WindowPlanner.WindowInput");
		int lastAdd = pre == null ? -1 : pre.LastIndexOf("TileCollision.KeepOut.Add(", StringComparison.Ordinal);
		int step = pre == null ? -1 : pre.IndexOf("HoleDiagLog.Watch.Step(now, m, TileCollision.KeepOut);", StringComparison.Ordinal);
		Test("glue: the hole watch steps every tick after every fighter's feet are in the keep-out", lastAdd >= 0 && step > lastAdd, $"{lastAdd} {step}");
		string liquid = Between(world, "private static char HoleLiquidChar", "private static string HoleRawCell");
		Test("glue: the liquid letters come from the tile's own liquid type", liquid != null && liquid.Contains("LiquidID.Lava => 'l'") && liquid.Contains("LiquidID.Water => 'w'") && liquid.Contains("t.LiquidAmount == 0"));
	}
}
