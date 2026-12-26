// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Text.RegularExpressions;
using MeleeTerraria.Common.Engine;

// Nana fix (2026-10-22, user report: in Terrasmash Nana disappears when she goes off screen): synthetic tests of the REAL
// Terraria-free LocalCollisionWindows.cs + TileCollision.cs, run outside the mod (no game, no DLL). They check who the engine's
// local collision covers when a slot has a partner fighter (the Ice Climbers' Nana) and the priority rule: the partners' rings never
// shrink a main's ring while their 8 x 8 support fits, a partner that does not fit at all returns null (the caller builds the mains
// alone), and without partners the union is byte for byte the old one. "glue <TileCollisionWorld.cs> <EngineDriver.cs>" checks, as
// text, that the streamer and EngineDriver's reload pass the partners (the Terraria side cannot run here).
// Grok review (2026-10-22): the streamer's decision lives in WindowPlanner (Terraria-free), and "Planner" below RUNS it for hundreds of
// ticks on synthetic ground: the box cap, the lead of the local ring, the retry cadence, the log gate and timing assertions.
// run_private.py runs all three, and the mutants, which must FAIL. Exit code 0 = every TEST passed. Evidence level: synthetic test.
static class NanaCoverTests
{
	static int _passed, _failed;

	static void Test(string what, bool ok, string detail = "")
	{
		if (ok) _passed++; else _failed++;
		Console.WriteLine($"TEST {(ok ? "PASS" : "FAIL")} {what}{(!string.IsNullOrEmpty(detail) ? " [" + detail + "]" : "")}");
	}

	const int G = 200;   // the floor's top row: y >= G is solid ground

	static TileCell Flat(int x, int y) => y >= G ? TileCell.Solid : TileCell.Empty;

	/// <summary>Flat ground, plus a checkerboard of single blocks (four lines each) 5..59 tiles to either side of x = cx: no 30-ring around cx fits the mesh caps, its 8 x 8 support does.</summary>
	static Func<int, int, TileCell> Busy(int cx) => (x, y) =>
	{
		if (y >= G) return TileCell.Solid;
		int d = Math.Abs(x - cx);
		return d >= 5 && d < 60 && y >= G - 34 && ((x + y) & 1) == 0 ? TileCell.Solid : TileCell.Empty;
	};

	/// <summary>True when the mesh has a floor line under the feet of a fighter standing on tile (tx, ty) (feet at the tile's top, its middle).</summary>
	static bool FloorUnder(CollisionMesh m, int tx, int ty)
	{
		float ux = TileCollision.PxToUnitsX(tx * TileCollision.TilePx + 8, m.OriginPxX), uy = TileCollision.PxToUnitsY(ty * TileCollision.TilePx, m.OriginPxY);
		for (int l = 0; l < m.LineCount; l++)
		{
			if (m.Kind(l) != TileCollision.KindFloor) continue;
			float x0 = m.X(m.V0(l)), y0 = m.Y(m.V0(l)), x1 = m.X(m.V1(l)), y1 = m.Y(m.V1(l));
			if (ux < MathF.Min(x0, x1) - 0.01f || ux > MathF.Max(x0, x1) + 0.01f || x0 == x1) continue;
			float y = y0 + (y1 - y0) * (ux - x0) / (x1 - x0);
			if (MathF.Abs(y - uy) < 0.05f) return true;
		}
		return false;
	}

	/// <summary>The ring a fighter got: the largest half width r (of 60, 30, 15, 7, 4) whose whole row through the feet is covered.</summary>
	static int Ring(CollisionMesh m, (int X, int Y) f)
	{
		foreach (int r in new[] { 60, 30, 15, 7, 4 })
			if (LocalCollisionWindows.Contains(m, f.X - r, f.Y, 0) && LocalCollisionWindows.Contains(m, f.X + r - 1, f.Y, 0))
				return r;
		return 0;
	}

	/// <summary>The union before the Nana fix, copied verbatim (agent:nana-collision): the no-partner path must equal it.</summary>
	static CollisionMesh OldBuild((int X, int Y)[] fighters, Func<int, int, TileCell> sample, int originX, int originY, out bool[,] maskOut, out string why)
	{
		why = null;
		maskOut = null;
		for (int radius = 60; radius >= 4; radius = radius == 4 ? 0 : Math.Max(4, radius / 2))
		{
			int rx = radius, ry = Math.Max(4, radius * 34 / 60);
			int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
			foreach (var f in fighters) { x0 = Math.Min(x0, f.X - rx); y0 = Math.Min(y0, f.Y - ry); x1 = Math.Max(x1, f.X + rx - 1); y1 = Math.Max(y1, f.Y + ry - 1); }
			int w = x1 - x0 + 1, h = y1 - y0 + 1;
			if ((long)w * h > LocalCollisionWindows.MaxBoundingTiles) { why = "local fighter union exceeds bounding tile cap"; continue; }
			var grid = new TileCell[w, h]; var mask = new bool[w, h]; int count = 0;
			foreach (var f in fighters)
			for (int x = f.X - rx; x < f.X + rx; x++)
			for (int y = f.Y - ry; y < f.Y + ry; y++)
				if (!mask[x - x0, y - y0]) { mask[x - x0, y - y0] = true; count++; }
			if (count > LocalCollisionWindows.MaxSampledTiles) { why = "local fighter union exceeds the sampled tile cap"; continue; }   // (Grok review: the reason was empty here; the only change to the no-partner path)
			for (int i = 0; i < w; i++)
			for (int j = 0; j < h; j++)
				if (mask[i, j]) grid[i, j] = sample(x0 + i, y0 + j);
			CollisionMesh m = TileCollision.Build(grid, x0, y0, originX, originY, out why);
			if (m == null) continue;
			maskOut = mask;
			return m;
		}
		return null;
	}

	static void SameAsOld(string what, (int X, int Y)[] fighters, Func<int, int, TileCell> sample)
	{
		CollisionMesh o = OldBuild(fighters, sample, 0, 0, out bool[,] mask, out string whyOld);
		CollisionMesh n = LocalCollisionWindows.Build(fighters, sample, 0, 0, out string whyNew);
		bool same = (o == null) == (n == null) && whyOld == whyNew;
		if (same && o != null)
		{
			same = o.TileX == n.TileX && o.TileY == n.TileY && o.Width == n.Width && o.Height == n.Height && TileCollision.HashOf(o) == TileCollision.HashOf(n);
			for (int i = 0; same && i < o.Width; i++)
			for (int j = 0; same && j < o.Height; j++)
				same = mask[i, j] == LocalCollisionWindows.Contains(n, o.TileX + i, o.TileY + j, 0);
		}
		Test("no partners = the old union: " + what, same,
			o == null ? $"both null: {o == null && n == null} ({whyOld} / {whyNew})" : $"window {n?.Width}x{n?.Height} at ({n?.TileX},{n?.TileY}), {n?.LineCount} lines");
	}

	static int Unit()
	{
		// 1. The partner rule: alive, finite, not Dead* / Sleep (ActionState 0..11).
		Test("partner rule: an existing Nana standing (Wait 14) is covered", LocalCollisionWindows.CoversPartner(1, 14, 10f, 5f));
		Test("partner rule: the respawn platform (Rebirth 12) is covered", LocalCollisionWindows.CoversPartner(1, 12, 10f, 5f));
		Test("partner rule: no Nana (exists 0) is not", !LocalCollisionWindows.CoversPartner(0, 14, 10f, 5f));
		Test("partner rule: Dead* (0..10) and Sleep (11) are not",
			!LocalCollisionWindows.CoversPartner(1, 0, 10f, 5f) && !LocalCollisionWindows.CoversPartner(1, 4, 10f, 5f) && !LocalCollisionWindows.CoversPartner(1, 11, 10f, 5f));
		Test("partner rule: a non-finite position is not",
			!LocalCollisionWindows.CoversPartner(1, 14, float.NaN, 5f) && !LocalCollisionWindows.CoversPartner(1, 14, 10f, float.PositiveInfinity));

		// 2. Nana beside Popo (the usual case): one shared ring, both feet deep inside it, the floor under both.
		var popo = (X: 1000, Y: G);
		var near = (X: 1003, Y: G);
		CollisionMesh m = LocalCollisionWindows.Build(new[] { popo }, new[] { near }, Flat, 0, 0, out string why);
		Test("Nana beside Popo: built", m != null, why);
		if (m != null)
		{
			Test("Nana beside Popo: both inside with the streamer's margin 3, full rings", LocalCollisionWindows.Contains(m, popo.X, popo.Y, 3) && LocalCollisionWindows.Contains(m, near.X, near.Y, 3)
			     && Ring(m, popo) == 60 && Ring(m, near) == 60, $"rings {Ring(m, popo)} / {Ring(m, near)}");
			Test("Nana beside Popo: a floor line under both", FloorUnder(m, popo.X, popo.Y) && FloorUnder(m, near.X, near.Y));
			Test("Nana beside Popo: the union box is barely wider than one 120 x 68 window", m.Width == 123 && m.Height == 68, $"{m.Width}x{m.Height}");
		}

		// 3. The bug's case: Nana off screen, far from Popo's window (300 tiles: Popo's single window is 120 wide). Before the fix she was
		// outside the collision; now she has a ring of her own.
		var far = (X: 1300, Y: G);
		var sw = Stopwatch.StartNew();
		m = LocalCollisionWindows.Build(new[] { popo }, new[] { far }, Flat, 0, 0, out why);
		double farMs = sw.Elapsed.TotalMilliseconds;
		Test("Nana 300 tiles away on flat ground: built", m != null, why);
		if (m != null)
		{
			Test("Nana 300 tiles away: her feet are covered (margin 3) and she has a floor line", LocalCollisionWindows.Contains(m, far.X, far.Y, 3) && FloorUnder(m, far.X, far.Y));
			Test("Nana 300 tiles away: Popo keeps his full ring and his floor", Ring(m, popo) == 60 && FloorUnder(m, popo.X, popo.Y), $"ring {Ring(m, popo)}");
			Test("Nana 300 tiles away: her own full ring too (flat ground fits)", Ring(m, far) == 60, $"ring {Ring(m, far)}");
			Test("Nana 300 tiles away: nothing sampled between them (two rings, not one box)", !LocalCollisionWindows.Contains(m, 1150, G, 0));
			Console.WriteLine($"INFO 300-tile union: {m.Width}x{m.Height} box, {m.LineCount} lines, {farMs:F1} ms");
		}
		// Far apart in both axes (a knockback flight): the box grows, the rings stay.
		var flown = (X: 1500, Y: G - 200);
		sw.Restart();
		m = LocalCollisionWindows.Build(new[] { popo }, new[] { flown }, (x, y) => y >= G || (y >= G - 200 && x >= 1450 && x < 1560 && y >= G - 200 && y < G - 197) ? TileCell.Solid : TileCell.Empty, 0, 0, out why);
		double flownMs = sw.Elapsed.TotalMilliseconds;
		Test("Nana 500 tiles across and 200 up, on a ledge: built, both covered with a floor", m != null && LocalCollisionWindows.Contains(m, flown.X, flown.Y, 3) && FloorUnder(m, flown.X, flown.Y)
		     && Ring(m, popo) == 60 && FloorUnder(m, popo.X, popo.Y), m == null ? why : $"{m.Width}x{m.Height} box, {flownMs:F1} ms");
		// Grok review: the time is asserted, not only printed (the measured 2.3 ms and 8.4 ms; the limits leave room for a slow machine and
		// still catch a box ten times larger, which is what a missing cap costs)
		Test("Nana 300 tiles away: built within 150 ms", farMs < 150, $"{farMs:F1} ms");
		Test("Nana 500 tiles across and 200 up: built within 400 ms", flownMs < 400, $"{flownMs:F1} ms");

		// 4. Priority: complex terrain around a distant Nana. With her ring of the same size nothing fits until 15; the old rule (both
		// as equal fighters) shrinks Popo to 15 too. The new rule keeps Popo at 60 and gives Nana her 8 x 8 support.
		var busy = Busy(far.X);
		m = LocalCollisionWindows.Build(new[] { popo }, new[] { far }, busy, 0, 0, out why);
		Test("busy terrain around Nana: built", m != null, why);
		if (m != null)
		{
			Test("busy terrain: Popo keeps his full 60 ring and his floor", Ring(m, popo) == 60 && FloorUnder(m, popo.X, popo.Y), $"ring {Ring(m, popo)}");
			Test("busy terrain: Nana keeps her 8 x 8 support (margin 3) and her floor", LocalCollisionWindows.Contains(m, far.X, far.Y, 3) && FloorUnder(m, far.X, far.Y));
			Test("busy terrain: only the support (her outer ring is the price)", Ring(m, far) == 4, $"ring {Ring(m, far)}");
		}
		CollisionMesh equal = LocalCollisionWindows.Build(new[] { popo, far }, busy, 0, 0, out why);
		Test("busy terrain, control: as two equal fighters (no priority) Popo's ring shrinks below 60", equal != null && Ring(equal, popo) < 60, equal == null ? why : $"ring {Ring(equal, popo)}");

		// 5. Four Ice Climbers, every Popo and Nana apart: 8 rings over the tile cap. The mains keep 60 and every Nana her support,
		// which is allowed on top of the cap (SupportTiles each).
		var mains = new[] { (X: 0, Y: G), (X: 600, Y: G), (X: 1200, Y: G), (X: 1800, Y: G) };
		var partners = new[] { (X: 200, Y: G), (X: 800, Y: G), (X: 1400, Y: G), (X: 2000, Y: G) };
		m = LocalCollisionWindows.Build(mains, partners, Flat, 0, 0, out why);
		Test("4 Ice Climbers apart: built", m != null, why);
		if (m != null)
		{
			bool ok = true;
			foreach (var f in mains) ok &= Ring(m, f) == 60 && FloorUnder(m, f.X, f.Y);
			Test("4 Ice Climbers apart: every Popo keeps his full ring", ok);
			ok = true;
			foreach (var f in partners) ok &= LocalCollisionWindows.Contains(m, f.X, f.Y, 3) && FloorUnder(m, f.X, f.Y);
			Test("4 Ice Climbers apart: every Nana is covered with her floor", ok);
		}

		// 6. A partner the union cannot hold (beyond the bounding cap at every ring size): null, and the caller's mains-only window
		// (one main: TileCollision.ChooseWindow + Build, as TileCollisionStreaming) still covers Popo. The partner never costs his floor.
		var lost = (X: popo.X, Y: G + 600000);
		m = LocalCollisionWindows.Build(new[] { popo }, new[] { lost }, Flat, 0, 0, out why);
		Test("partner past the bounding cap: null (the caller builds the mains alone)", m == null, why);
		bool all = TileCollision.ChooseWindow(new[] { popo }, 0, 0, 120, 68, out int ax, out int ay);
		var g = new TileCell[120, 68];
		for (int i = 0; i < 120; i++) for (int j = 0; j < 68; j++) g[i, j] = Flat(ax + i, ay + j);
		CollisionMesh alone = TileCollision.Build(g, ax, ay, 0, 0, out why);
		Test("partner past the bounding cap: the mains-only window covers Popo with his floor", all && alone != null && LocalCollisionWindows.Contains(alone, popo.X, popo.Y, 3) && FloorUnder(alone, popo.X, popo.Y), why);
		m = LocalCollisionWindows.Build(new[] { popo, (X: 1300, Y: G) }, new[] { lost }, Flat, 0, 0, out why);
		Test("partner past the bounding cap with two mains: null too (then the mains' own union)", m == null, why);

		// 7. Without partners the union is exactly the old one (same windows, masks, arrays and reasons).
		SameAsOld("two mains apart, flat", new[] { popo, far }, Flat);
		SameAsOld("two mains apart, busy terrain (shrinks to 15)", new[] { popo, far }, busy);
		SameAsOld("four mains apart, flat", mains, Flat);
		SameAsOld("five mains apart (over the tile cap at 60)", new[] { (0, G), (400, G), (800, G), (1200, G), (1600, G) }, Flat);
		SameAsOld("bounding cap at every size", new[] { popo, lost }, Flat);
		m = LocalCollisionWindows.Build(new[] { popo, far }, Array.Empty<(int X, int Y)>(), busy, 0, 0, out _);
		Test("an empty partner list = the mains' union", m != null && equal != null && TileCollision.HashOf(m) == TileCollision.HashOf(equal) && m.TileX == equal.TileX && m.Width == equal.Width);

		Planner();

		Console.WriteLine($"SUMMARY passed {_passed} failed {_failed}");
		return _failed == 0 ? 0 : 1;
	}

	// ---------------------------------------------------------------- Grok review: the box cap, and the streamer's brain run for many ticks

	/// <summary>A synthetic session: the installed mesh, the planner over flat ground, and what the streamer would count.</summary>
	sealed class Sim
	{
		public readonly WindowPlanner Planner;
		public readonly PartnerCadence Cadence = new();
		public CollisionMesh Installed;
		public int Reloads, Tried, FirstLeftOut, Logged, Failed;
		public double WorstStepMs;
		public Func<int, int, TileCell> World = Flat;

		public Sim()
		{
			Planner = new WindowPlanner(Cadence, new[] { (120, 68), (60, 34), (30, 20), (24, 16), (16, 16) });
		}

		public TileCell[,] Rect(int x, int y, int w, int h)
		{
			var g = new TileCell[w, h];
			for (int i = 0; i < w; i++) for (int j = 0; j < h; j++) g[i, j] = World(x + i, y + j);
			return g;
		}

		/// <summary>The creation mesh EngineDriver builds around the spawn (a rectangle, not a union).</summary>
		public void Spawn((int X, int Y) f)
		{
			TileCollision.ChooseWindow(new[] { f }, 0, 0, 120, 68, out int ax, out int ay);
			Installed = TileCollision.Build(Rect(ax, ay, 120, 68), ax, ay, 0, 0, out _);
		}
	}

	static void Planner()
	{
		// --- the box cap: a Nana thousands of tiles away is left out at once, not built for tens of milliseconds
		var popo = (X: 1000, Y: G);
		var nana3000 = (X: 4000, Y: G - 1000);
		Func<int, int, TileCell> flat = Flat;
		LocalCollisionWindows.Build(new[] { popo }, new[] { (X: 1003, Y: G) }, flat, 0, 0, out _);   // warm-up (JIT)
		var sw = Stopwatch.StartNew();
		CollisionMesh far = LocalCollisionWindows.Build(new[] { popo }, new[] { nana3000 }, flat, 0, 0, out string why);
		double capMs = sw.Elapsed.TotalMilliseconds;
		Test("Nana 3000 tiles across and 1000 up (a 3.3 M cell box, under the old 4 M cap): left out (null) with a reason", far == null && !string.IsNullOrEmpty(why), why);
		Test("... and refused within 25 ms, without walking the box", capMs < 25, $"{capMs:F2} ms");
		var edge = (X: 1000 + 480, Y: G - 160);   // ~620 x 228 box: under the cap
		CollisionMesh ok = LocalCollisionWindows.Build(new[] { popo }, new[] { edge }, flat, 0, 0, out why);
		Test("a Nana inside the cap's box (about 600 x 230) is still covered", ok != null && LocalCollisionWindows.Contains(ok, edge.X, edge.Y, 3), why);
		Test("the cap is a few hundred thousand cells, near the measured boxes (not the old 4 M)", LocalCollisionWindows.MaxPartnerBoundingTiles >= 200_000 && LocalCollisionWindows.MaxPartnerBoundingTiles <= 400_000);
		Test("the old cap stays for the mains alone", LocalCollisionWindows.MaxBoundingTiles == 4 * 1024 * 1024);

		// --- the lead of the local ring (ClampLead and the union)
		Test("lead clamp: a 120 x 68 ring keeps the window margin (24 across, 17 down) of the fighter",
			LocalCollisionWindows.ClampLead(500, 60, 24) == 36 && LocalCollisionWindows.ClampLead(-500, 60, 24) == -35
			&& LocalCollisionWindows.ClampLead(500, 34, 17) == 17 && LocalCollisionWindows.ClampLead(-500, 34, 17) == -16);
		Test("lead clamp: the 8 x 8 ring keeps the streamer's 3 tiles (no lead beyond 1)", LocalCollisionWindows.ClampLead(500, 4, 2) == 1 && LocalCollisionWindows.ClampLead(-500, 4, 2) == 0);
		Test("lead clamp: a small lead passes unchanged", LocalCollisionWindows.ClampLead(5, 60, 24) == 5 && LocalCollisionWindows.ClampLead(-5, 34, 17) == -5);
		var nearNana = (X: 1003, Y: G);
		CollisionMesh led = LocalCollisionWindows.Build(new[] { popo }, new[] { nearNana }, flat, 0, 0, out why, 0, -17);
		Test("a union with a lead of 17 up: Popo's ring is centred 16 tiles above him (clamped to the window margin; the box grows upward)", led != null && led.Height == 68 + 16 && LocalCollisionWindows.Contains(led, popo.X, popo.Y, 3), led == null ? why : $"{led.Width}x{led.Height}");
		CollisionMesh noLead = LocalCollisionWindows.Build(new[] { popo }, new[] { nearNana }, flat, 0, 0, out _, 0, 0);
		CollisionMesh alone = LocalCollisionWindows.Build(new[] { popo, (X: 1300, Y: G) }, Array.Empty<(int X, int Y)>(), flat, 0, 0, out _, 17, -17);
		CollisionMesh aloneNoLead = LocalCollisionWindows.Build(new[] { popo, (X: 1300, Y: G) }, Array.Empty<(int X, int Y)>(), flat, 0, 0, out _);
		Test("no partners: the lead changes nothing (the old union exactly)", alone != null && aloneNoLead != null && TileCollision.HashOf(alone) == TileCollision.HashOf(aloneNoLead) && alone.Width == aloneNoLead.Width && alone.Height == aloneNoLead.Height);
		Test("a union with no lead is the old shared ring", noLead != null && noLead.Height == 68);

		// --- the cadence and the log gate (units)
		var cad = new PartnerCadence();
		Test("cadence: no partners = nothing to try, and a left-out flag is cleared", !cad.MayTry(0, 5));
		Test("cadence: partners are tried the first time", cad.MayTry(1, 10));
		Test("cadence: a failure is a first left-out", cad.Note(false, 10) == PartnerCadence.Outcome.FirstLeftOut && cad.LeftOut);
		Test("cadence: not again before 60 ticks", !cad.MayTry(1, 11) && !cad.MayTry(1, 69) && cad.MayTry(1, 70));
		Test("cadence: the next failure is not a first (one warning per run of failures)", cad.Note(false, 70) == PartnerCadence.Outcome.StillOut && cad.TimesLeftOut == 2);
		Test("cadence: a success after a failure is 'back again'", cad.Note(true, 130) == PartnerCadence.Outcome.BackAgain && !cad.LeftOut);
		Test("cadence: a success with nothing before is plain covered", cad.Note(true, 131) == PartnerCadence.Outcome.Covered);
		var gate = new MoveLogGate();
		int lines = 0, heldTotal = 0, held;
		for (uint t = 0; t < 600; t++)
			if (gate.Take(t, out held)) { lines++; heldTotal += held; }
		Test("log gate: 600 moves in 600 ticks write 10 lines (one per 60 ticks) and report 59 held back at each", lines == 10 && heldTotal == 9 * 59, $"{lines} lines, {heldTotal} held");

		// --- the planner, run for many ticks on flat ground (this is what the streamer does every tick)
		// A. Popo walks 0.44 tiles per tick while Nana stands 400 tiles away: both always covered with a floor, and the build count stays small.
		{
			var sim = new Sim();
			var nana = (X: 1400, Y: G);
			sim.Spawn(popo);
			int uncovered = 0, steps = 0;
			double px = popo.X;
			var armed = false;
			for (uint t = 1; t <= 600; t++)
			{
				px += 0.44;
				var f = (X: (int)px, Y: G);
				SimStep(sim, t, new[] { f }, new[] { nana });
				steps++;
				bool popoOk = LocalCollisionWindows.Contains(sim.Installed, f.X, f.Y, 1) && FloorUnder(sim.Installed, f.X, f.Y);
				bool nanaOk = LocalCollisionWindows.Contains(sim.Installed, nana.X, nana.Y, 1) && FloorUnder(sim.Installed, nana.X, nana.Y);
				if (t > 2) armed = true;
				if (armed && !(popoOk && nanaOk)) uncovered++;
			}
			Test("A. Popo walks, Nana 400 tiles away: both covered with a floor on every one of 600 ticks", uncovered == 0, $"{uncovered} ticks without; {sim.Reloads} reloads");
			Test("A. ... with a handful of window moves, not one per tick", sim.Reloads > 0 && sim.Reloads < 60, $"{sim.Reloads}");
			Test("A. ... every step within 150 ms", sim.WorstStepMs < 150, $"worst {sim.WorstStepMs:F1} ms");
			Test("A. ... and the move lines are gated (a line at most every 60 ticks)", sim.Logged <= 11, $"{sim.Logged}");
		}

		// B. Nana too far to fit (3000 x 1000 away) and the world changing every tick (a rebuild wanted at each tick): the partners are tried once
		// per 60 ticks, never more, Popo keeps his floor, and no step takes long.
		{
			var sim = new Sim();
			sim.Spawn(popo);
			int uncovered = 0;
			for (uint t = 1; t <= 600; t++)
			{
				SimStep(sim, t, new[] { popo }, new[] { nana3000 }, dirty: true);
				if (t > 1 && !(LocalCollisionWindows.Contains(sim.Installed, popo.X, popo.Y, 1) && FloorUnder(sim.Installed, popo.X, popo.Y))) uncovered++;
			}
			Test("B. Nana too far: Popo keeps his floor on every tick", uncovered == 0, $"{uncovered}");
			Test("B. ... the partners are tried at most once per 60 ticks (600 ticks: at most 11 tries)", sim.Tried >= 1 && sim.Tried <= 11, $"{sim.Tried} tries, {sim.Reloads} reloads");
			Test("B. ... one warning for the whole run of failures", sim.FirstLeftOut == 1, $"{sim.FirstLeftOut}");
			Test("B. ... no step takes more than 100 ms (the 3.3 M cell box is never walked)", sim.WorstStepMs < 100, $"worst {sim.WorstStepMs:F1} ms");
		}

		// C. A hard vertical throw of Popo with Nana beside him: 4.5 tiles per tick up (about 20 u per frame). The ring leads with him, so the
		// next position is inside the installed window on every tick (a union that did not lead lost the floor for a frame).
		foreach (bool lead in new[] { true, false })
		{
			var sim = new Sim();
			sim.Spawn(popo);
			int escapes = 0;
			double py = G;
			for (uint t = 1; t <= 120; t++)
			{
				var f = (X: popo.X, Y: (int)py);
				var n = (X: popo.X + 3, Y: (int)py);
				int leadY = lead ? -135 : 0;   // the streamer: -vy * k * LeadFrames, with vy up
				SimStep(sim, t, new[] { f }, new[] { n }, leadY: leadY);
				py -= 4.5;   // the engine step after the planner
				if (t > 2 && !LocalCollisionWindows.Contains(sim.Installed, f.X, (int)py, 0)) escapes++;
			}
			if (lead)
				Test("C. a 4.5 tile/tick throw with Nana beside him: the next position is always inside the window (the ring leads)", escapes == 0, $"{escapes} escapes");
			else
				Test("C. control: without the lead the same throw leaves the window for a frame", escapes > 0, $"{escapes} escapes");
		}
		// ... and Popo alone (the rectangular window with its lead) behaves the same, so the union is no worse than a lone Popo
		{
			var sim = new Sim();
			sim.Spawn(popo);
			int escapes = 0;
			double py = G;
			for (uint t = 1; t <= 120; t++)
			{
				var f = (X: popo.X, Y: (int)py);
				SimStep(sim, t, new[] { f }, Array.Empty<(int X, int Y)>(), leadY: -135);
				py -= 4.5;
				if (t > 2 && !LocalCollisionWindows.Contains(sim.Installed, f.X, (int)py, 0)) escapes++;
			}
			Test("C. Popo alone, same throw: no escape either (the reference the union matches)", escapes == 0, $"{escapes} escapes");
		}

		// D. Nana on her 8 x 8 support only (busy terrain) and hit hard: the window is re-centred often, but the lines are gated.
		{
			var sim = new Sim { World = Busy(1300) };
			sim.Spawn(popo);
			var nana = (X: 1300, Y: G);
			double nx = nana.X;
			for (uint t = 1; t <= 300; t++)
			{
				nx += 2;   // 2 tiles per tick: about 9 u per frame
				SimStep(sim, t, new[] { popo }, new[] { ((int)nx, G) });
			}
			Test("D. Nana flung along busy ground: many window moves, a bounded number of log lines", sim.Reloads > 20 && sim.Logged <= 6, $"{sim.Reloads} reloads, {sim.Logged} lines");
		}
	}

	/// <summary>One tick of the simulation: the planner, and the installed mesh kept in step with what it reloaded.</summary>
	static void SimStep(Sim sim, uint now, (int X, int Y)[] fighters, (int X, int Y)[] partners, int leadX = 0, int leadY = 0, bool dirty = false)
	{
		if (dirty) sim.Planner.MarkDirty();
		CollisionMesh installedNow = null;
		var input = new WindowPlanner.WindowInput(sim.Installed, fighters, partners, now, leadX, leadY);
		var sw = Stopwatch.StartNew();
		var r = sim.Planner.Step(in input, sim.World, sim.Rect, mesh => installedNow = mesh);
		sim.WorstStepMs = Math.Max(sim.WorstStepMs, sw.Elapsed.TotalMilliseconds);
		if (r.Kind == WindowPlanner.StepKind.Reloaded) { sim.Installed = installedNow; sim.Reloads++; }
		if (r.Kind == WindowPlanner.StepKind.BuildFailed) sim.Failed++;
		if (r.PartnersTried) { sim.Tried++; if (r.PartnerOutcome == PartnerCadence.Outcome.FirstLeftOut) sim.FirstLeftOut++; }
		if (r.LogMove) sim.Logged++;
	}

	static string Squash(string s) => Regex.Replace(s, @"\s+", " ");

	/// <summary>The Terraria side, as text: the streamer and EngineDriver's reload pass the partners to the window and the keep-out.</summary>
	static int Glue(string streamerPath, string driverPath, string plannerPath)
	{
		string t = Squash(File.ReadAllText(streamerPath)), d = Squash(File.ReadAllText(driverPath)), p = Squash(File.ReadAllText(plannerPath));
		Test("glue: the streamer reads the partners every tick", t.Contains("ReadPartners(s, _partnerStates);"));
		Test("glue: the partners' feet are in the keep-out",
			t.Contains("foreach (var (_, ps) in _partnerStates) TileCollision.KeepOut.Add((TileCollision.UnitsToPxX(ps.PosX, m.OriginPxX), TileCollision.UnitsToPxY(ps.PosY, m.OriginPxY)));"));
		Test("glue: the streamer hands every partner and the lead to the planner, and installs what it builds",
			t.Contains("var input = new WindowPlanner.WindowInput(m, _fighters.Current(), _partners.Current(), now, leadX, leadY);")
			&& t.Contains("Planner.Step(in input, TileCollisionWorld.Classify, TileCollisionWorld.Sample, mesh => s.ReloadCollision(mesh) ? s.Mesh : null);"));
		Test("glue: the partners move the window like the mains",
			p.Contains("foreach (var (fx, fy) in partners) near |= !LocalCollisionWindows.Contains(m, fx, fy, 3);")
			&& p.Contains("foreach (var (fx, fy) in partners) out0 |= !LocalCollisionWindows.Contains(m, fx, fy, 1);"));
		Test("glue: the planner builds the mains with the partners first, with the lead",
			p.Contains("mesh = LocalCollisionWindows.Build(span, partners, classify, m.OriginPxX, m.OriginPxY, out why, input.LeadX, input.LeadY);"));
		Test("glue: then the mains alone when the partners do not fit", p.Contains("if (mesh == null && span.Length > 1) mesh = LocalCollisionWindows.Build(span, classify,"));
		Test("glue: the planner asks the cadence before it tries the partners", p.Contains("bool tryPartners = Cadence.MayTry(input.Partners.Length, now);"));
		Test("glue: the stale 'Nana is not exposed by the DLL' comment is gone", !t.Contains("Nana is not exposed by the DLL"));
		Test("glue: EngineDriver's reload reads the partners", d.Contains("TileCollisionStreaming.ReadPartners(_session, ReloadPartners);"));
		Test("glue: EngineDriver's reload obeys the same retry cadence", d.Contains("TileCollisionStreaming.Cadence.MayTry(ReloadPartners.Count, Main.GameUpdateCount)")
			&& d.Contains("TileCollisionStreaming.Cadence.Note(withPartners != null, Main.GameUpdateCount)"));
		Test("glue: EngineDriver's reload builds them, else the mains as before",
			d.Contains("withPartners = LocalCollisionWindows.Build(fighters.ToArray(), partners, TileCollisionWorld.Classify, old.OriginPxX, old.OriginPxY, out string partnerWhy);")
			&& d.Contains("if (withPartners != null) mesh = withPartners; else if (fighters.Count > 1) mesh = LocalCollisionWindows.Build(fighters.ToArray(),"));
		Console.WriteLine($"SUMMARY passed {_passed} failed {_failed}");
		return _failed == 0 ? 0 : 1;
	}

	static int Main(string[] args)
	{
		try
		{
			return args.Length == 4 && args[0] == "glue" ? Glue(args[1], args[2], args[3]) : Unit();
		}
		catch (Exception e)
		{
			Console.WriteLine("TEST FAIL exception: " + e);
			return 1;
		}
	}
}
