// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Text.RegularExpressions;
using MeleeTerraria.Common.Engine;

// 1-tile hole bridges (2026-10-22): synthetic tests of the REAL TileCollision.Build, outside the mod (no game, no DLL).
// Scenes are the 23 shapes of the hole-research HoleGen.Scene (copied here; HoleGen is not a dependency).
// A null GapBridgeGate is off. Every build passes Options, so a leaked static gate cannot change the result.
// The nine mutants (hb-order, hb-trim, hb-width, hb-defer, hb-installed, hb-half, hb-deeper, hb-both-plat, hb-join)
// must FAIL and still print TEST.
// Exit 0 = every TEST passed. Evidence level: synthetic test. Not a run inside Terraria.
static partial class HoleBridgeTests
{
	const int W = 120, H = 70;
	const float HoleL = 60 * 16, HoleR = 61 * 16, RimY = 40 * 16;

	static int _passed, _failed;
	static string _why;

	static void Test(string what, bool ok, string detail = "")
	{
		if (ok) _passed++; else _failed++;
		Console.WriteLine($"TEST {(ok ? "PASS" : "FAIL")} {what}{(!string.IsNullOrEmpty(detail) ? " [" + detail + "]" : "")}");
	}

	static readonly string[] OneTile =
	{
		"h1d1", "h1d2", "h1d4", "h1d99", "slope1d2", "slope1d99", "half1d1", "half1d2", "half1d99",
		"hw1d99", "wall1d2", "wall1d99", "plata1d99", "platgap1",
	};

	static readonly string[] Wide = { "h2d1", "h2d2", "h2d4", "h2d99", "h3d1", "h3d2", "h3d99" };

	// HoleGen.Scene, shift 0 in every test here. 120 x 70, ground from row 40, the hole at column 60.
	static TileCell[,] Scene(string shape, int shift)
	{
		var g = new TileCell[W, H];
		int hw = 0, hd = 0;
		var m = Regex.Match(shape, @"^[a-z]+(\d+)d(\d+)$");
		if (m.Success) { hw = int.Parse(m.Groups[1].Value); hd = int.Parse(m.Groups[2].Value); }
		for (int x = 0; x < W; x++)
		{
			int wx = x + shift;
			for (int y = 40; y < H; y++) g[x, y] = TileCell.Solid;
			bool inHole = hw > 0 && wx >= 60 && wx < 60 + hw;
			if (inHole)
				for (int y = 40; y < Math.Min(H, 40 + hd); y++) g[x, y] = TileCell.Empty;
			if (shape.StartsWith("slope"))
			{
				if (wx < 56) for (int y = 36; y < 40; y++) g[x, y] = TileCell.Solid;
				else if (wx < 60)
				{
					int r = 36 + (wx - 56);
					g[x, r] = TileCell.SlopeDownLeft;
					for (int y = r + 1; y < 40; y++) g[x, y] = TileCell.Solid;
				}
			}
			if (shape.StartsWith("half") && wx == 59) g[x, 40] = TileCell.HalfBlock;
			if (shape.StartsWith("hw") && (wx == 59 || wx == 60 + hw)) g[x, 40] = TileCell.HalfBlock;
			if (shape.StartsWith("wall") && wx >= 60 + hw) for (int y = 37; y < 40; y++) g[x, y] = TileCell.Solid;
			if (shape == "platc1" && wx == 60) { for (int y = 40; y < H; y++) g[x, y] = TileCell.Empty; g[x, 40] = TileCell.Platform; }
			if (shape == "plata1d99")
			{
				if (wx == 60) for (int y = 40; y < H; y++) g[x, y] = TileCell.Empty;
				if (wx >= 57 && wx <= 63) g[x, 35] = TileCell.Platform;
			}
			if (shape == "platgap1" && wx >= 30 && wx <= 90 && wx != 60) g[x, 36] = TileCell.Platform;
		}
		return g;
	}

	static TileCell[,] RandomGrid(Random r, int w, int h)
	{
		var g = new TileCell[w, h];
		int top = h / 2;
		for (int x = 0; x < w; x++)
		{
			if (r.NextDouble() < 0.15) top = Math.Clamp(top + r.Next(-2, 3), 4, h - 4);
			for (int y = top; y < h; y++) g[x, y] = TileCell.Solid;
			double u = r.NextDouble();
			if (u < 0.22) { int d = r.Next(1, 6); for (int y = top; y < Math.Min(h, top + d); y++) g[x, y] = TileCell.Empty; }
			else if (u < 0.30) g[x, top] = TileCell.HalfBlock;
			else if (u < 0.36) g[x, top] = r.Next(2) == 0 ? TileCell.SlopeDownLeft : TileCell.SlopeDownRight;
			if (r.NextDouble() < 0.08) g[x, Math.Max(0, top - r.Next(2, 6))] = TileCell.Platform;
			if (r.NextDouble() < 0.05) { int yy = Math.Max(0, top - r.Next(2, 8)); g[x, yy] = TileCell.Solid; }
			if (r.NextDouble() < 0.03) for (int y = Math.Max(0, top - 3); y < top; y++) g[x, y] = TileCell.Solid;
		}
		return g;
	}

	static CollisionMesh Build(TileCell[,] g, bool ramps, int gap, List<(float X, float Y)> ko = null, CollisionMesh installed = null)
	{
		return TileCollision.Build(g, 0, 0, 0, 0, new TileCollision.Options
		{
			StepRamps = ramps,
			GapBridgeTiles = gap,
			KeepOut = ko ?? new List<(float X, float Y)>(),
			Installed = installed,
		}, out _why);
	}

	static float PxX(CollisionMesh m, int v) => TileCollision.UnitsToPxX(m.X(v), m.OriginPxX);
	static float PxY(CollisionMesh m, int v) => TileCollision.UnitsToPxY(m.Y(v), m.OriginPxY);

	readonly struct Region
	{
		public readonly float X0, Y0, X1, Y1, Bottom;
		public Region(float x0, float y0, float x1, float y1, float bottom) { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; Bottom = bottom; }
	}

	static List<Region> Regions(CollisionMesh m)
	{
		var list = new List<Region>();
		if (m?.RampRegions == null) return list;
		for (int i = 0; i + 4 < m.RampRegions.Length; i += 5)
			list.Add(new Region(m.RampRegions[i], m.RampRegions[i + 1], m.RampRegions[i + 2], m.RampRegions[i + 3], m.RampRegions[i + 4]));
		return list;
	}

	static bool CoversHole(Region r)
	{
		float a = MathF.Min(r.X0, r.X1), b = MathF.Max(r.X0, r.X1);
		return a <= HoleL + 2f && b >= HoleR - 2f;
	}

	// Floor chains with a vertex on each side of [left, right] and a vertex near the bridge height (6 px: the hole's own floor, 8 px under a
	// half-block rim in half1d1, is not a second island; first build-check run). One chain is one island.
	static int SpanCount(CollisionMesh m, float y, float left, float right)
	{
		int n = 0;
		var seen = new bool[m.LineCount];
		for (int l = 0; l < m.LineCount; l++)
		{
			if (seen[l] || m.Kind(l) != TileCollision.KindFloor) continue;
			int p = m.Prev0(l);
			if (p >= 0 && m.Kind(p) == TileCollision.KindFloor) continue;
			bool lo = false, hi = false, height = false;
			int e = l;
			while (true)
			{
				seen[e] = true;
				foreach (int v in new[] { m.V0(e), m.V1(e) })
				{
					float x = PxX(m, v), py = PxY(m, v);
					if (x <= left + 1.5f) lo = true;
					if (x >= right - 1.5f) hi = true;
					if (MathF.Abs(py - y) <= 6f) height = true;
				}
				int nx = m.Next0(e);
				if (nx < 0 || m.Kind(nx) != TileCollision.KindFloor || seen[nx]) break;
				e = nx;
			}
			if (lo && hi && height) n++;
		}
		return n;
	}

	static bool NearVert(CollisionMesh m, int line, float x, float y)
	{
		for (int k = 0; k < 2; k++)
		{
			int v = k == 0 ? m.V0(line) : m.V1(line);
			if (MathF.Abs(PxX(m, v) - x) <= 1.5f && MathF.Abs(PxY(m, v) - y) <= 1.5f) return true;
		}
		return false;
	}

	static bool LedgeNear(CollisionMesh m, float x, float y)
	{
		for (int l = 0; l < m.LineCount; l++)
			if ((m.Flags(l) & TileCollision.FlagLedge) != 0 && NearVert(m, l, x, y)) return true;
		return false;
	}

	static bool WallNear(CollisionMesh m, float x, float y)
	{
		for (int l = 0; l < m.LineCount; l++)
		{
			int k = m.Kind(l);
			if (k != TileCollision.KindRightWall && k != TileCollision.KindLeftWall) continue;
			if (NearVert(m, l, x, y)) return true;
		}
		return false;
	}

	static bool LedgeInBand(CollisionMesh m, float y0, float y1)
	{
		for (int l = 0; l < m.LineCount; l++)
		{
			if ((m.Flags(l) & TileCollision.FlagLedge) == 0) continue;
			float a = PxY(m, m.V0(l)), b = PxY(m, m.V1(l));
			if ((a >= y0 && a <= y1) || (b >= y0 && b <= y1)) return true;
		}
		return false;
	}

	static int FlatSpans(CollisionMesh m, float y)
	{
		int n = 0;
		for (int l = 0; l < m.LineCount; l++)
		{
			if (m.Kind(l) != TileCollision.KindFloor) continue;
			float ax = PxX(m, m.V0(l)), ay = PxY(m, m.V0(l)), bx = PxX(m, m.V1(l)), by = PxY(m, m.V1(l));
			if (MathF.Abs(ay - y) > 0.5f || MathF.Abs(by - y) > 0.5f || MathF.Abs(ay - by) > 0.5f) continue;
			if (MathF.Min(ax, bx) < HoleL && MathF.Max(ax, bx) > HoleR) n++;
		}
		return n;
	}

	// A floor whose x range covers the hole interior, at the bridge height (flat or interpolated).
	static bool LineOver(CollisionMesh m, float y, out int line)
	{
		line = -1;
		float mid = (HoleL + HoleR) * 0.5f;
		for (int l = 0; l < m.LineCount; l++)
		{
			if (m.Kind(l) != TileCollision.KindFloor) continue;
			float ax = PxX(m, m.V0(l)), ay = PxY(m, m.V0(l)), bx = PxX(m, m.V1(l)), by = PxY(m, m.V1(l));
			if (MathF.Abs(bx - ax) < 1e-3f) continue;
			float lo = MathF.Min(ax, bx), hi = MathF.Max(ax, bx);
			if (mid < lo || mid > hi) continue;
			float py = ay + (by - ay) * (mid - ax) / (bx - ax);
			if (MathF.Abs(py - y) > 1.5f) continue;
			line = l;
			return true;
		}
		return false;
	}

	static int PlatformAt(CollisionMesh m, float x, float y)
	{
		for (int l = 0; l < m.LineCount; l++)
		{
			if (m.Kind(l) != TileCollision.KindFloor || (m.Flags(l) & TileCollision.FlagPlatform) == 0) continue;
			if (NearVert(m, l, x, y)) return l;
		}
		return -1;
	}

	static bool Linked(CollisionMesh m, int a, int b)
		=> a >= 0 && b >= 0 && (m.Next0(a) == b || m.Prev0(a) == b || m.Next0(b) == a || m.Prev0(b) == a);

	// Solid ground, a 4-deep hole at column 60, and one platform rim. The cell under the platform stays solid, 16 px lower,
	// so it is not a second rim (the pass only looks dy 0, ±1).
	static TileCell[,] MixedGrid(bool platformOnLeft)
	{
		var g = new TileCell[W, H];
		for (int x = 0; x < W; x++)
			for (int y = 40; y < H; y++)
				g[x, y] = TileCell.Solid;
		for (int y = 40; y <= 43; y++)
			g[60, y] = TileCell.Empty;
		g[platformOnLeft ? 59 : 61, 40] = TileCell.Platform;
		return g;
	}

	static string Validate(CollisionMesh m)
	{
		for (int l = 0; l < m.LineCount; l++)
		{
			int k = m.Kind(l);
			float x0 = m.X(m.V0(l)), y0 = m.Y(m.V0(l)), x1 = m.X(m.V1(l)), y1 = m.Y(m.V1(l));
			if (k == TileCollision.KindFloor && !(x0 <= x1)) return $"floor {l} winds right->left";
			if (k == TileCollision.KindCeiling && !(x0 >= x1)) return $"ceiling {l} winds left->right";
			if (k == TileCollision.KindRightWall && !(y0 >= y1)) return $"right wall {l} goes up";
			if (k == TileCollision.KindLeftWall && !(y0 <= y1)) return $"left wall {l} goes down";
			int n = m.Next0(l);
			if (n >= 0 && (MathF.Abs(m.X(m.V0(n)) - x1) > 1e-3f || MathF.Abs(m.Y(m.V0(n)) - y1) > 1e-3f)) return $"line {l} -> {n} links do not touch";
			if (n >= 0 && m.Prev0(n) != l) return $"line {l} -> {n} not mutual";
			int hi = m.Flags(l), lo = m.LoFlags(l);
			if (((hi & 0x300) & ~(lo & 0x300)) != 0) return $"line {l} flags not doubled";
			float len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
			if (len < 0.01f) return $"line {l} empty";
		}
		int sum = 0;
		for (int gi = 0; gi < 5; gi++) sum += m.GroupRanges[2 * gi + 1];
		if (sum != m.LineCount) return "ranges";
		return null;
	}

	static void Scenes()
	{
		foreach (string shape in OneTile)
		{
			bool ok = true;
			string detail = "";
			var grid = Scene(shape, 0);
			foreach (bool ramps in new bool[] { false, true })
			{
				CollisionMesh m = Build(grid, ramps, 1);
				CollisionMesh again = Build(grid, ramps, 1);
				if (m == null || again == null) { ok = false; detail = $"null ramps {ramps}: {_why}"; break; }
				if (m.Hash != again.Hash) { ok = false; detail = $"unstable ramps {ramps}"; break; }
				if (m.GapBridges != 1) { ok = false; detail = $"GapBridges {m.GapBridges} ramps {ramps} {m.Summary()}"; break; }
				Region bridge = default;
				bool found = false;
				foreach (Region r in Regions(m))
					if (CoversHole(r)) { bridge = r; found = true; break; }
				if (!found) { ok = false; detail = $"no region over the hole, ramps {ramps}, regions {m.RampRegions?.Length ?? 0}"; break; }
				float left = MathF.Min(bridge.X0, bridge.X1), right = MathF.Max(bridge.X0, bridge.X1);
				float midY = (bridge.Y0 + bridge.Y1) * 0.5f;
				int spans = SpanCount(m, midY, left, right);
				if (spans != 1) { ok = false; detail = $"islands {spans} ramps {ramps} y {midY:F0}"; break; }
				if (LedgeNear(m, bridge.X0, bridge.Y0) || LedgeNear(m, bridge.X1, bridge.Y1))
				{ ok = false; detail = $"ledge on a bridge end, ramps {ramps}"; break; }
				// The rising wall of wall* meets the bridge on purpose. Every other end is a floor rim: trim removes the hole wall there.
				if (!shape.StartsWith("wall") && (WallNear(m, bridge.X0, bridge.Y0) || WallNear(m, bridge.X1, bridge.Y1)))
				{ ok = false; detail = $"wall vertex on a bridge end, ramps {ramps}"; break; }
				if (shape == "h1d1" && FlatSpans(m, RimY) != 1)
				{ ok = false; detail = $"flat lines at the rim {FlatSpans(m, RimY)} ramps {ramps}"; break; }
				if (shape.StartsWith("wall") && !LedgeInBand(m, 580f, 610f))
				{ ok = false; detail = $"wall-top ledge missing, ramps {ramps}"; break; }
				int overLine;
				float bridgeY = (bridge.Y0 + bridge.Y1) * 0.5f;
				if (!LineOver(m, bridgeY, out overLine))
				{ ok = false; detail = $"no floor over the hole interior, ramps {ramps}"; break; }
				bool wantPlat = shape == "platgap1";
				bool gotPlat = (m.Flags(overLine) & TileCollision.FlagPlatform) != 0;
				if (gotPlat != wantPlat)
				{ ok = false; detail = $"platform material {gotPlat} ramps {ramps}"; break; }
				if (wantPlat && m.Summary().IndexOf("gap bridges 1 [960,576,976,576]", StringComparison.Ordinal) < 0)
				{ ok = false; detail = m.Summary(); break; }
				string bad = Validate(m);
				if (bad != null) { ok = false; detail = bad + " ramps " + ramps; break; }
			}
			if (ok && shape == "h1d99")
			{
				ok = grid[60, 40] == TileCell.Empty;
				CollisionMesh m = Build(grid, false, 1);
				if (m == null || m.Grid == null || m.Grid[60, 40] != TileCell.Empty) ok = false;
				if (!ok) detail = "the hole tile was filled in";
				else if (m.Summary().IndexOf("gap bridges 1", StringComparison.Ordinal) < 0)
				{ ok = false; detail = m.Summary(); }
			}
			Test(shape + ": one island across the 1-tile hole, no ledge on the rims", ok, detail);
		}
	}

	static void WideHoles()
	{
		foreach (string shape in Wide)
		{
			bool ok = true;
			string detail = "";
			var grid = Scene(shape, 0);
			foreach (bool ramps in new bool[] { false, true })
			{
				CollisionMesh on = Build(grid, ramps, 1);
				CollisionMesh off = Build(grid, ramps, 0);
				if (on == null || off == null) { ok = false; detail = $"null ramps {ramps}: {_why}"; break; }
				if (on.GapBridges != 0 || on.Hash != off.Hash)
				{ ok = false; detail = $"GapBridges {on.GapBridges} hash {on.Hash == off.Hash} ramps {ramps}"; break; }
				// A 1-deep wide hole has no ledge in the base converter either (the mesh is the bridge-off mesh, checked above): the ledges
				// are asserted from depth 2 (first build-check run).
				if (!ramps && !shape.EndsWith("d1") && !LedgeNear(on, HoleL, RimY) && !LedgeNear(on, HoleL + 32f, RimY) && !LedgeNear(on, HoleL + 48f, RimY))
				{ ok = false; detail = "no ledge left on a wide hole (ramps off)"; break; }
			}
			Test(shape + ": 2+ tiles, same mesh as the bridge off, ledges stay", ok, detail);
		}
		foreach (string shape in new[] { "flat", "platc1" })
		{
			bool ok = true;
			string detail = "";
			var grid = Scene(shape, 0);
			foreach (bool ramps in new bool[] { false, true })
			{
				CollisionMesh on = Build(grid, ramps, 1);
				CollisionMesh off = Build(grid, ramps, 0);
				if (on == null || off == null || on.GapBridges != 0 || on.Hash != off.Hash)
				{ ok = false; detail = on == null ? _why : $"GapBridges {on.GapBridges} same {on?.Hash == off?.Hash} ramps {ramps}"; break; }
			}
			if (ok && shape == "platc1")
			{
				ok = grid[60, 40] == TileCell.Platform;
				CollisionMesh m = Build(grid, true, 1);
				if (m == null || m.Grid[60, 40] != TileCell.Platform) ok = false;
				if (!ok) detail = "platc1 filled the platform cell or bridged it";
			}
			Test(shape + ": no bridge, same mesh as off", ok, detail);
		}
	}

	// A 1-tile step on column 58, beside a 1-deep hole at column 60. Bridges first: the step becomes a ramp that leaves the
	// bridge, and the hole walls (a 1-tile pit) are not a ramp under it. Ramps first: the pit bridge eats the rims and GapBridges stays 0.
	static void Order()
	{
		var grid = Scene("h1d1", 0);
		grid[58, 39] = TileCell.Solid;
		CollisionMesh m = Build(grid, true, 1);
		bool ramp = false, under = false;
		if (m != null)
		{
			for (int l = 0; l < m.LineCount; l++)
			{
				if (m.Kind(l) != TileCollision.KindFloor) continue;
				float ax = PxX(m, m.V0(l)), ay = PxY(m, m.V0(l)), bx = PxX(m, m.V1(l)), by = PxY(m, m.V1(l));
				if (MathF.Abs(ay - by) < 1f) continue;
				bool lowA = MathF.Abs(ay - RimY) <= 1.5f && MathF.Abs(ax - HoleL) <= 2f && by < RimY - 4f && bx < ax;
				bool lowB = MathF.Abs(by - RimY) <= 1.5f && MathF.Abs(bx - HoleL) <= 2f && ay < RimY - 4f && ax < bx;
				if (lowA || lowB) ramp = true;
				if ((ax > HoleL + 1f && ax < HoleR - 1f && ay > RimY + 1.5f) || (bx > HoleL + 1f && bx < HoleR - 1f && by > RimY + 1.5f))
					under = true;
			}
		}
		Test("order: bridge, a ramp on the bridge, no ramp under it",
			m != null && m.GapBridges >= 1 && m.Ramps >= 1 && m.Bridges == 0 && ramp && !under,
			m == null ? _why : $"gaps {m.GapBridges} ramps {m.Ramps} pit-bridges {m.Bridges} rampOn {ramp} under {under}");
	}

	// hw1d99 asked for 2 tiles: the bridge is the 16 px between the two half blocks (y = 648), not a span from the solid
	// before the left half block (x = 944, y = 640) across that half block. The hb-deeper mutant builds the bad span.
	static void Deeper()
	{
		var grid = Scene("hw1d99", 0);
		CollisionMesh m = Build(grid, true, 2);
		bool good = false, bad = false;
		if (m != null)
		{
			foreach (Region r in Regions(m))
			{
				float x0 = MathF.Min(r.X0, r.X1), x1 = MathF.Max(r.X0, r.X1);
				float yTop = MathF.Min(r.Y0, r.Y1);
				if (MathF.Abs(r.Y0 - 648f) <= 1.5f && MathF.Abs(r.Y1 - 648f) <= 1.5f && MathF.Abs(x0 - HoleL) <= 2f && MathF.Abs(x1 - HoleR) <= 2f)
					good = true;
				if (x0 < 950f && x1 > 970f && yTop < 644f) bad = true;
			}
		}
		Test("hw1d99 N=2: 1-tile bridge from half block to half block, not over the half block",
			m != null && m.GapBridges == 1 && good && !bad,
			m == null ? _why : $"gaps {m.GapBridges} good {good} bad {bad}");
	}

	static void KeepOut()
	{
		var grid = Scene("h1d99", 0);
		float holeX = 60 * 16 + 8;
		CollisionMesh inst = Build(grid, true, 1);
		var cases = new (string Name, List<(float X, float Y)> Ko, bool Installed, int Gaps, int Deferred)[]
		{
			("nobody", new List<(float, float)>(), false, 1, 0),
			("standing on the left rim", new List<(float, float)> { (60 * 16 - 6, RimY) }, false, 1, 0),
			("standing over the hole (feet on the line)", new List<(float, float)> { (holeX, RimY) }, false, 1, 0),
			("in the hole 3 tiles down", new List<(float, float)> { (holeX, RimY + 48) }, false, 0, 1),
			("hanging 36 px under the rim beside it", new List<(float, float)> { (60 * 16 - 4, RimY + 36) }, false, 0, 1),
			("in the hole, bridge already installed", new List<(float, float)> { (holeX, RimY + 48) }, true, 1, 0),
		};
		foreach (var c in cases)
		{
			CollisionMesh m = Build(grid, true, 1, c.Ko, c.Installed ? inst : null);
			bool pass = m != null && m.GapBridges == c.Gaps && m.DeferredGaps == c.Deferred;
			string summary = m == null ? _why : m.Summary();
			if (pass && c.Gaps == 1 && c.Deferred == 0 && summary.IndexOf("gap bridges 1 [960,640,976,640]", StringComparison.Ordinal) < 0) pass = false;
			if (pass && c.Deferred > 0 && summary.IndexOf("gap bridges 0", StringComparison.Ordinal) < 0) pass = false;
			if (pass && c.Deferred > 0 && summary.IndexOf("waiting for a fighter to leave the hole [960,640,976,640]", StringComparison.Ordinal) < 0) pass = false;
			Test("keep-out " + c.Name, pass, m == null ? _why : $"gaps {m.GapBridges} deferred {m.DeferredGaps} {summary}");
		}
	}

	static void Planner()
	{
		var savedG = TileCollision.GapBridgeGate;
		var savedS = TileCollision.StepRampsGate;
		TileCollision.KeepOut.Clear();
		TileCollision.Installed = null;
		try
		{
			TileCollision.GapBridgeGate = () => 1;
			TileCollision.StepRampsGate = null;
			var grid = Scene("h1d2", 0);
			TileCell Cell(int x, int y) => x < 0 || y < 0 || x >= W || y >= H ? TileCell.Empty : grid[x, y];
			TileCell[,] Sample(int x, int y, int w, int h)
			{
				var g = new TileCell[w, h];
				for (int i = 0; i < w; i++)
				for (int j = 0; j < h; j++)
					g[i, j] = Cell(x + i, y + j);
				return g;
			}
			CollisionMesh built = Build(grid, false, 1);
			Test("planner: scene mesh built", built != null && built.GapBridges == 1 && built.DeferredGaps == 0 && built.GapBridgeTiles == 1, built == null ? _why : built.Summary());
			if (built == null) return;
			var fighters = new (int X, int Y)[] { (60, 40) };
			var partners = Array.Empty<(int X, int Y)>();
			CollisionMesh Reload(CollisionMesh mesh) => mesh;
			var planner = new WindowPlanner(new PartnerCadence(), new[] { (30, 20) });
			var i0 = new WindowPlanner.WindowInput(built, fighters, partners, 0, 0, 0);
			var r0 = planner.Step(in i0, Cell, Sample, Reload);
			Test("planner: first step adopts the spawn mesh", r0.Kind == WindowPlanner.StepKind.None && ReferenceEquals(planner.Mine, built), $"{r0.Kind} {r0.Reason} {r0.Why}");
			CollisionMesh mine = planner.Mine;
			if (mine == null) { Test("planner: mine installed", false, "null"); return; }
			var i1 = new WindowPlanner.WindowInput(mine, fighters, partners, 4, 0, 0);
			var r1 = planner.Step(in i1, Cell, Sample, Reload);
			Test("planner: poll with DeferredGaps 0 does not rebuild", r1.Kind == WindowPlanner.StepKind.None, $"{r1.Kind} {r1.Reason}");
			mine.DeferredGaps = 1;
			var i2 = new WindowPlanner.WindowInput(mine, fighters, partners, 8, 0, 0);
			var r2 = planner.Step(in i2, Cell, Sample, Reload);
			Test("planner: DeferredGaps forces a tiles rebuild", r2.Kind == WindowPlanner.StepKind.Reloaded && r2.Reason == "tiles", $"{r2.Kind} {r2.Reason} {r2.Why}");

			built.DeferredGaps = 0;
			var planner2 = new WindowPlanner(new PartnerCadence(), new[] { (30, 20) });
			var j0 = new WindowPlanner.WindowInput(built, fighters, partners, 0, 0, 0);
			var s0 = planner2.Step(in j0, Cell, Sample, Reload);
			CollisionMesh mine2 = planner2.Mine;
			Test("planner: second planner installed", s0.Kind == WindowPlanner.StepKind.None && ReferenceEquals(mine2, built), s0.Reason);
			if (mine2 == null) return;
			mine2.GapBridgeTiles = 0;
			var j1 = new WindowPlanner.WindowInput(mine2, fighters, partners, 4, 0, 0);
			var s1 = planner2.Step(in j1, Cell, Sample, Reload);
			Test("planner: GapBridgeTiles mismatch forces a tiles rebuild", s1.Kind == WindowPlanner.StepKind.Reloaded && s1.Reason == "tiles", $"{s1.Kind} {s1.Reason}");
		}
		finally
		{
			TileCollision.GapBridgeGate = savedG;
			TileCollision.StepRampsGate = savedS;
			TileCollision.KeepOut.Clear();
			TileCollision.Installed = null;
		}
	}

	static void Validity()
	{
		var rng = new Random(20261022);
		int ok = 0;
		string bad = null;
		for (int i = 0; i < 1500 && bad == null; i++)
		{
			var g = RandomGrid(rng, 120, 70);
			foreach (bool ramps in new bool[] { false, true })
			{
				CollisionMesh m = Build(g, ramps, 1);
				if (m == null) { bad = $"null grid {i} ramps {ramps}: {_why}"; break; }
				string v = Validate(m);
				if (v != null) { bad = $"grid {i} ramps {ramps}: {v}"; break; }
				ok++;
			}
		}
		Test("validity: 1500 grids x ramps on/off", bad == null && ok == 3000, bad ?? $"{ok}/3000");
	}

	// A solid rim and a platform rim is a solid floor. The two cells share a joint; the materials stay two lines, linked.
	// hb-both-plat makes the mixed bridge a platform, so it does not enter the solid. hb-join skips the other rim:
	// solid-left already shares the left cell, platform-left does not merge into the solid. platgap1 stays a platform either way.
	static void Mixed()
	{
		foreach (bool platformOnLeft in new[] { false, true })
		{
			string name = platformOnLeft ? "platform-left" : "solid-left";
			var grid = MixedGrid(platformOnLeft);
			foreach (bool ramps in new[] { false, true })
			{
				CollisionMesh m = Build(grid, ramps, 1);
				string detail = m == null ? _why : m.Summary();
				int over = -1;
				bool pass = m != null && m.GapBridges == 1 && m.DeferredGaps == 0 && LineOver(m, RimY, out over);
				if (pass && (m.Flags(over) & TileCollision.FlagPlatform) != 0) pass = false;
				float minX = 0, maxX = 0;
				if (pass)
				{
					float ax = PxX(m, m.V0(over)), bx = PxX(m, m.V1(over));
					minX = MathF.Min(ax, bx);
					maxX = MathF.Max(ax, bx);
					pass = platformOnLeft ? minX <= HoleL + 1f && maxX > HoleR + 1f : minX < HoleL - 1f && maxX >= HoleR - 1f;
				}
				int plat = pass ? PlatformAt(m, platformOnLeft ? HoleL : HoleR, RimY) : -1;
				if (pass && (plat < 0 || m.LineJoint[plat] != m.LineJoint[over] || !Linked(m, over, plat))) pass = false;
				if (pass && m.Summary().IndexOf("gap bridges 1 [960,640,976,640]", StringComparison.Ordinal) < 0) pass = false;
				if (pass)
				{
					string badMesh = Validate(m);
					if (badMesh != null) { pass = false; detail = badMesh; }
				}
				Test("mixed rims " + name + (ramps ? " ramps on" : " ramps off") + ": solid bridge, one joint, two lines",
					pass, pass ? "" : detail + $" line {over} plat {plat} x {minX:F0}..{maxX:F0}");
			}
		}
	}

	// N = 0 must hash-match TileCollisionFrozen: the pre-gap converter, reconstructed in this tree with the gap pass removed
	// (not a git blob). 3000 grids x ramps on/off = 6000. Same seed and RandomGrid as the bar the investigation records.
	static void GateOff()
	{
		var rng = new Random(20261022);
		int n = 0;
		string bad = null;
		string whyFrozen = null;
		for (int i = 0; i < 3000 && bad == null; i++)
		{
			var g = RandomGrid(rng, 60, 40);
			foreach (bool ramps in new bool[] { false, true })
			{
				CollisionMesh live = Build(g, ramps, 0);
				CollisionMesh frozen = TileCollisionFrozen.Build(g, 0, 0, 0, 0, new TileCollision.Options
				{
					StepRamps = ramps,
					GapBridgeTiles = 0,
					KeepOut = new List<(float X, float Y)>(),
					Installed = null,
				}, out whyFrozen);
				n++;
				if (live == null || frozen == null) { bad = $"null grid {i} ramps {ramps}: live {_why} frozen {whyFrozen}"; break; }
				if (live.GapBridges != 0 || live.DeferredGaps != 0 || live.Hash != frozen.Hash)
				{ bad = $"grid {i} ramps {ramps} gaps {live.GapBridges} hash {live.Hash == frozen.Hash}"; break; }
			}
		}
		Test("gate off: 6000 grids match the frozen pre-gap converter", bad == null && n == 6000, bad ?? $"{n}/6000");
		var deep = Scene("h1d99", 0);
		CollisionMesh off = Build(deep, true, 0);
		CollisionMesh on = Build(deep, true, 1);
		Test("h1d99 N=0 does not cross; N=1 does and the hashes differ",
			off != null && on != null && off.GapBridges == 0 && SpanCount(off, RimY, HoleL, HoleR) == 0
			&& on.GapBridges == 1 && SpanCount(on, RimY, HoleL, HoleR) == 1 && off.Hash != on.Hash,
			off == null || on == null ? _why : $"off gaps {off.GapBridges} spans {SpanCount(off, RimY, HoleL, HoleR)} on gaps {on.GapBridges}");
	}

	static void Cost()
	{
		var rng = new Random(5);
		var grids = new List<TileCell[,]>();
		for (int i = 0; i < 400; i++) grids.Add(RandomGrid(rng, 120, 70));
		double last = -1;
		for (int round = 0; round < 3; round++)
		{
			foreach (int gap in new[] { 0, 1 })
			{
				var sw = Stopwatch.StartNew();
				var times = new List<double>(grids.Count);
				foreach (var g in grids)
				{
					long t0 = sw.ElapsedTicks;
					Build(g, true, gap);
					times.Add((sw.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency);
				}
				times.Sort();
				double p99 = times[(int)(times.Count * 0.99)];
				Console.WriteLine($"INFO TIMING round {round} gap={gap}: mean {times.Average():F3} ms, p99 {p99:F3} ms over {times.Count} grids 120x70");
				if (round == 2 && gap == 1) last = p99;
			}
		}
		Test("cost: dense 120x70 Build p99 <= 2 ms after warmup (gap on)", last >= 0 && last <= 2.0, $"p99 {last:F3} ms");
	}

	// Sol review of the hole bridges, round 2: the lab analyser's oracle (tools/fire/labscen.py) must know the mesh installed at EVERY frame.
	// The real WindowPlanner decides, the real TileCollision.Build converts and the real MeshSlot (EngineSession's Mesh) writes the
	// "[engine] mesh installed" event; the planner's human line (LogMove) is shown to miss exactly the installs that matter. The lines are
	// compared with the fixture selftest_fire.py feeds to the oracle (one contract, two readers).
	static List<string> InstallScenario(out string problems)
	{
		var bad = new List<string>();
		var lines = new List<string>();
		uint frame = 0;
		var slot = new MeshSlot(() => lines.Add, () => frame);
		var savedG = TileCollision.GapBridgeGate;
		var savedS = TileCollision.StepRampsGate;
		try
		{
			TileCollision.GapBridgeGate = () => 1;
			TileCollision.StepRampsGate = null;
			var grid = Scene("h1d2", 0);
			TileCell Cell(int x, int y) => x < 0 || y < 0 || x >= W || y >= H ? TileCell.Empty : grid[x, y];
			TileCell[,] Sample(int x, int y, int w, int h)
			{
				var g = new TileCell[w, h];
				for (int i = 0; i < w; i++)
				for (int j = 0; j < h; j++)
					g[i, j] = Cell(x + i, y + j);
				return g;
			}
			var planner = new WindowPlanner(new PartnerCadence(), new[] { (30, 20) });
			WindowPlanner.WindowResult Tick(uint now, (int X, int Y)[] fighters, (float X, float Y)? feet, bool dirty)
			{
				frame = now;
				TileCollision.Installed = slot.Mesh;
				TileCollision.KeepOut.Clear();
				if (feet.HasValue) TileCollision.KeepOut.Add(feet.Value);
				if (dirty) planner.MarkDirty();
				var input = new WindowPlanner.WindowInput(slot.Mesh, fighters, Array.Empty<(int X, int Y)>(), now, 0, 0);
				return planner.Step(in input, Cell, Sample, mesh => { slot.Mesh = mesh; return slot.Mesh; });
			}
			bool Has(string text) => lines.Count > 0 && lines[lines.Count - 1].Contains(text, StringComparison.Ordinal);
			void Expect(bool ok, string what) { if (!ok) bad.Add(what + (lines.Count > 0 ? " (last: " + lines[lines.Count - 1] + ")" : "")); }
			// the window the streamer builds around a fighter (WindowPlanner's own size and TileCollision.ChooseWindow)
			CollisionMesh WindowAround(int fx, int fy)
			{
				TileCollision.ChooseWindow(new[] { (fx, fy) }, 0, 0, 30, 20, out int ax, out int ay);
				return TileCollision.Build(Sample(ax, ay, 30, 20), ax, ay, 0, 0, out _);
			}
			var home = new (int X, int Y)[] { (60, 40) };
			var away = new (int X, int Y)[] { (85, 40) };
			const string span = "[960,640,976,640]";

			frame = 0;
			slot.Forget();
			slot.Mesh = WindowAround(60, 40);   // the fighter's spawn
			Expect(lines.Count == 1 && Has("gap bridges 1 " + span) && Has("f=0"), "spawn writes one event with the bridge");
			var r = Tick(0, home, null, false);
			Expect(r.Kind == WindowPlanner.StepKind.None && !r.LogMove && lines.Count == 1, "adopting the spawn mesh writes no second event");
			int before = lines.Count;
			r = Tick(4, home, null, false);
			Expect(r.Kind == WindowPlanner.StepKind.None && lines.Count == before, "a poll that changes nothing writes nothing");
			// the same arrays again (a converter reload of an unchanged world) in a slot of its own: not written twice, a fresh engine (Forget) writes it
			var lines2 = new List<string>();
			var slot2 = new MeshSlot(() => lines2.Add, () => 0u);
			slot2.Mesh = WindowAround(60, 40);
			slot2.Mesh = WindowAround(60, 40);
			Expect(lines2.Count == 1 && slot2.Events == 1, "the same arrays are not written twice");
			slot2.Forget();
			slot2.Mesh = WindowAround(60, 40);
			Expect(lines2.Count == 2, "... but a fresh engine (a new spawn) writes its first mesh whatever the one before was");

			// a tile change retires the bridge (the hole becomes 2 tiles wide: the right rim and the block under it are broken):
			// WindowPlanner takes no log slot for 'tiles', so the human line never exists
			void Break() { grid[61, 40] = TileCell.Empty; grid[61, 41] = TileCell.Empty; }
			void Mend() { grid[61, 40] = TileCell.Solid; grid[61, 41] = TileCell.Solid; }
			Break();
			r = Tick(8, home, null, true);
			Expect(r.Kind == WindowPlanner.StepKind.Reloaded && r.Reason == "tiles" && !r.LogMove, $"breaking the right rim reloads as 'tiles' with NO human line ({r.Kind} {r.Reason} log {r.LogMove})");
			Expect(Has("gap bridges 0") && !Has("[960") && Has("f=8"), "... and the install event says the bridge is gone, at f=8");
			Mend();
			r = Tick(12, home, null, true);
			Expect(r.Reason == "tiles" && !r.LogMove && Has("gap bridges 1 " + span) && Has("f=12"), "mending it brings the bridge back at f=12, again with no human line");

			// window moves inside the log cadence: the second one has no line either
			r = Tick(16, away, null, false);
			Expect(r.Reason == "window" && r.LogMove && Has("gap bridges 0") && Has("f=16"), "the first window move writes a line and the event says the window has no bridge");
			r = Tick(30, home, null, false);
			Expect(r.Reason == "window" && !r.LogMove && Has("gap bridges 1 " + span) && Has("f=30"), "... the move back, still inside the cadence: the event brings the bridge back");

			// a hole with a fighter in it: the bridge waits (deferred), and is installed when he leaves
			var inHole = (60 * 16 + 8f, 40 * 16 + 24f);
			Break();
			r = Tick(44, home, inHole, true);
			Expect(Has("gap bridges 0") && Has("f=44"), "the hole is made wide again with a fighter in it");
			Mend();
			r = Tick(48, home, inHole, true);
			Expect(r.Reason == "tiles" && Has("gap bridges 0, 1 waiting for a fighter to leave the hole " + span) && Has("f=48"), "mended with the fighter inside: nothing installed, the hole is listed as waiting");
			before = lines.Count;
			r = Tick(52, home, inHole, false);
			Expect(lines.Count == before, "while he is still inside the rebuild gives the same arrays: no second event");
			r = Tick(60, home, (60 * 16 - 30f, 40 * 16f), false);
			Expect(Has("gap bridges 1 " + span) && !Has("waiting") && Has("f=60"), "he leaves: the bridge is installed at f=60");
		}
		finally
		{
			TileCollision.GapBridgeGate = savedG;
			TileCollision.StepRampsGate = savedS;
			TileCollision.KeepOut.Clear();
			TileCollision.Installed = null;
		}
		problems = string.Join(" | ", bad);
		return lines;
	}

	static void Events(string[] args)
	{
		List<string> lines = InstallScenario(out string problems);
		Test("install events: every real replacement of the mesh writes one, whatever the human line did", problems.Length == 0, problems);
		// args: [--write] fixture engineSession.cs engineDriver.cs
		bool write = args.Length > 0 && args[0] == "--write";
		int o = write ? 1 : 0;
		// one contract, two readers: tools/fire/fixtures/mesh_install_events.txt is what selftest_fire.py feeds to the oracle
		if (write && args.Length > o)
		{
			File.WriteAllText(args[o], string.Join("\n", lines) + "\n");
			Test("install events: fixture written", true, args[o]);
		}
		else if (args.Length > o && File.Exists(args[o]))
		{
			string[] want = File.ReadAllText(args[o]).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
			bool same = want.Length == lines.Count;
			for (int i = 0; same && i < want.Length; i++) same = want[i] == lines[i];
			Test("install events: the lines are the fixture the lab analyser's self-test reads", same, same ? "" : $"{lines.Count} lines vs {want.Length} in the fixture; first lines: {(lines.Count > 0 ? lines[0] : "-")}");
		}
		// the published tree leaves tools/fire out (the analyser that reads the fixture is a lab tool): nothing to compare with there
		else if (!write && args.Length > o && !Directory.Exists(Path.GetDirectoryName(Path.GetDirectoryName(args[o]))))
			Console.WriteLine("TEST SKIP install events: the published tree does not carry tools/fire, so there is no fixture to compare with");
		else
			Test("install events: the fixture is given and exists", false, args.Length > o ? args[o] : "no argument");
		// EngineSession keeps its mesh in the slot, so no assignment can skip the event; the clock is the game's
		if (args.Length >= o + 3 && File.Exists(args[o + 1]) && File.Exists(args[o + 2]))
		{
			string session = File.ReadAllText(args[o + 1]), driver = File.ReadAllText(args[o + 2]);
			Test("install events: EngineSession's Mesh is the slot's (every assignment writes) and EngineDriver gives it the game's frame",
				session.Contains("public CollisionMesh Mesh { get => Slot.Mesh; private set => Slot.Mesh = value; }", StringComparison.Ordinal)
				&& session.Contains("new MeshSlot(() => Log, () => Frame())", StringComparison.Ordinal)
				&& driver.Contains("Frame = () => Main.GameUpdateCount", StringComparison.Ordinal));
		}
		else
			Test("install events: the sources of EngineSession and EngineDriver are given", false);
	}

	static int Main(string[] args)
	{
		try
		{
			TileCollision.KeepOut.Clear();
			TileCollision.Installed = null;
			TileCollision.StepRampsGate = null;
			TileCollision.GapBridgeGate = null;
			Scenes();
			Guard("Cavities", Cavities);
			Guard("DiagInvariance", DiagInvariance);
			Guard("DiagVerdicts", DiagVerdicts);
			Guard("DiagThrottle", DiagThrottle);
			Guard("DiagFormat", DiagFormat);
			Guard("DiagProbe", DiagProbe);
			Guard("DiagWatch", DiagWatch);
			Guard("DiagHook", DiagHook);
			Guard("DiagGlue", DiagGlue);
			Mixed();
			WideHoles();
			Order();
			Deeper();
			KeepOut();
			Planner();
			Events(args);
			Validity();
			GateOff();
			Cost();
			Console.WriteLine($"TEST {(_failed == 0 ? "PASS" : "FAIL")} total {_passed} passed, {_failed} failed");
			return _failed == 0 ? 0 : 1;
		}
		catch (Exception ex)
		{
			Console.WriteLine("TEST FAIL exception: " + ex);
			return 1;
		}
	}
}
