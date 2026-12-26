// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Mechanisms;

// traps-switches: pressure plates are triggered by each fighter's own body. P1's Collision.SwitchTiles call used Terraria's oldPosition, set to
// position just before the call, so a fighter the engine moves never "entered" a plate; it now gets the fighter's previous body. P2-P4 (human or
// CPU) run their own call with their own history. A new life, a KO or a teleport starts the history again (no entry by appearing). Weighted
// plates: entry and exit per fighter into PressurePlateHelper's shared occupancy (first in and last out pulse, as Terraria). run_private.py runs
// this as "mechplates-new"; the mp-* controls put one rule back and must fail. Exit 0 = every TEST passed.

static class MechPlatesTests
{
	static int _n, _fail;

	static void Test(string name, bool ok)
	{
		_n++;
		Console.WriteLine((ok ? "TEST PASS " : "TEST FAIL ") + name);
		if (!ok)
			_fail++;
	}

	const int W = MechanismGeometry.BodyWidth, H = MechanismGeometry.BodyHeight;

	// A plate at tile (50, 50): its top 4 px band is y 812..816; a body standing on the floor below it has its feet at y = 816.
	const int PI = 50, PJ = 50;

	/// <summary>Walks one slot's feet along the steps; counts how often Terraria's entry rule fires with the history's oldPosition.</summary>
	static int Walk(FighterStepHistory h, int slot, int life, IEnumerable<(float X, float Y)> feet)
	{
		int hits = 0;
		foreach (var (fx, fy) in feet)
		{
			FighterStepHistory.BodyFromFeet(fx, fy, out float x, out float y);
			h.Advance(slot, x, y, life, out float ox, out float oy);
			if (PlateRules.NormalPlateEnters(PI, PJ, x, y, ox, oy, W, H))
				hits++;
		}
		return hits;
	}

	static IEnumerable<(float, float)> WalkAcross(float from, float to, float step, float feetY = 816f)
	{
		for (float x = from; x <= to; x += step)
			yield return (x, feetY);
	}

	sealed class Plates : IPlateGrid
	{
		public readonly HashSet<(int, int)> Weighted = new();
		public bool IsWeightedPlate(int x, int y) => Weighted.Contains((x, y));
	}

	/// <summary>PressurePlateHelper's table: a plate's occupants; a pulse on the first in and on the last out.</summary>
	sealed class Table
	{
		public readonly Dictionary<(int, int), HashSet<int>> On = new();
		public int Pulses;

		public void Into(int x, int y, int who)
		{
			if (!On.TryGetValue((x, y), out var set))
			{
				On[(x, y)] = set = new HashSet<int>();
				Pulses++;
			}
			set.Add(who);
		}

		public void Away(int x, int y, int who)
		{
			if (!On.TryGetValue((x, y), out var set))
				return;
			set.Remove(who);
			if (set.Count == 0)
			{
				On.Remove((x, y));
				Pulses++;
			}
		}
	}

	sealed class Occ : IPlateOccupancy
	{
		public Table T;
		public int Who;
		public int Enters, Leaves;
		public void Enter(int x, int y) { Enters++; T.Into(x, y, Who); }
		public void Leave(int x, int y) { Leaves++; T.Away(x, y, Who); }
	}

	static int Main()
	{
		// P1's bug, by the numbers: Terraria's own oldPosition equals position at the call.
		FighterStepHistory.BodyFromFeet(808f, 816f, out float onX, out float onY);
		FighterStepHistory.BodyFromFeet(780f, 816f, out float offX, out float offY);
		Test("the body is 20 x 42 on the feet", onX == 798f && onY == 774f);
		Test("Terraria's own call for P1 (old = position) never enters a plate", !PlateRules.NormalPlateEnters(PI, PJ, onX, onY, onX, onY, W, H));
		Test("with the fighter's previous body it does", PlateRules.NormalPlateEnters(PI, PJ, onX, onY, offX, offY, W, H));

		var h = new FighterStepHistory();
		Test("P1 walking across a plate presses it once", Walk(h, 0, 1, WalkAcross(700f, 900f, 4f)) == 1);
		var h2 = new FighterStepHistory();
		Walk(h2, 0, 1, new[] { (808f, 816f) });
		Test("standing on it (three ticks, a pixel of drift) does not press it again", Walk(h2, 0, 1, new[] { (808f, 816f), (808.5f, 816f), (809f, 816f) }) == 0);
		Test("walking off it presses nothing", Walk(h2, 0, 1, WalkAcross(810f, 900f, 6f)) == 0);
		Test("walking back onto it presses it again", Walk(h2, 0, 1, new[] { (870f, 816f), (850f, 816f), (830f, 816f), (812f, 816f) }) == 1);
		Test("falling onto it from above presses it", Walk(new FighterStepHistory(), 1, 1, new[] { (808f, 760f), (808f, 780f), (808f, 800f), (808f, 816f) }) == 1);

		// Every slot has its own history: P2's and P3's walks do not see each other or P1.
		var all = new FighterStepHistory();
		Walk(all, 0, 1, new[] { (808f, 816f) });
		int p2 = Walk(all, 1, 1, WalkAcross(700f, 900f, 5f));
		int p3 = Walk(all, 2, 1, new[] { (900f, 816f), (860f, 816f), (840f, 816f), (820f, 816f), (800f, 816f) });
		Test("P2 walking across presses it once while P1 stands on it", p2 == 1);
		Test("P3 walking the other way presses it once", p3 == 1);
		Test("P1 standing there still has not pressed it again", Walk(all, 0, 1, new[] { (808f, 816f) }) == 0);

		// No entry by appearing: the first step, a new life, a teleport.
		var fresh = new FighterStepHistory();
		Test("the first step on a plate (no history) presses nothing", Walk(fresh, 3, 1, new[] { (808f, 816f) }) == 0);
		var life = new FighterStepHistory();
		Walk(life, 1, 1, new[] { (780f, 816f) });
		Test("a respawn (new life) onto the plate presses nothing", Walk(life, 1, 2, new[] { (808f, 816f) }) == 0);
		var tele = new FighterStepHistory();
		Walk(tele, 1, 1, new[] { (300f, 816f) });
		Test("a teleport onto the plate presses nothing", Walk(tele, 1, 1, new[] { (808f, 816f) }) == 0);
		var tele2 = new FighterStepHistory();
		Walk(tele2, 1, 1, new[] { (808f - 60f, 816f) });
		Test("a fast dash of 60 px onto it still counts as a walk", Walk(tele2, 1, 1, new[] { (808f, 816f) }) == 1);
		var forget = new FighterStepHistory();
		Walk(forget, 2, 1, new[] { (780f, 816f) });
		forget.Forget(2);
		Test("a KO (forgotten) then on the plate presses nothing", !forget.Has(2) && Walk(forget, 2, 1, new[] { (808f, 816f) }) == 0);
		Test("out-of-range slots keep no history", !forget.Advance(4, 1f, 1f, 1, out float sx, out float sy) && sx == 1f && sy == 1f && !forget.Has(-1));

		// Who runs which call.
		Test("P1's own call is rewritten only while the engine owns the local player, for a player (objType 1)",
			PlateRules.SubstituteOld(true, true, 1) && !PlateRules.SubstituteOld(false, true, 1) && !PlateRules.SubstituteOld(true, false, 1)
			&& !PlateRules.SubstituteOld(true, true, 2) && !PlateRules.SubstituteOld(true, true, 4));
		Test("the fighters are players for Terraria's plate filters (objType 1)", PlateRules.ObjTypePlayer == 1);
		Test("slots 1..3 run their own call while planned and with a body; slot 0 never (Terraria's own call)",
			PlateRules.RunsForSlot(1, true, false) && PlateRules.RunsForSlot(2, true, false) && PlateRules.RunsForSlot(3, true, false)
			&& !PlateRules.RunsForSlot(0, true, false) && !PlateRules.RunsForSlot(1, false, false) && !PlateRules.RunsForSlot(2, true, true) && !PlateRules.RunsForSlot(4, true, false));

		// Weighted plates: two fighters on one plate, first in and last out pulse once each.
		var plates = new Plates();
		plates.Weighted.Add((PI, PJ));
		var table = new Table();
		var a = new Occ { T = table, Who = 254 };
		var b = new Occ { T = table, Who = 253 };
		void Step(Occ o, FighterStepHistory hist, int slot, float fx, float fy)
		{
			FighterStepHistory.BodyFromFeet(fx, fy, out float x, out float y);
			bool have = hist.Advance(slot, x, y, 1, out float ox, out float oy);
			PlateRules.WeightedTransitions(plates, o, x, y, ox, oy, have, W, H);
		}
		var wh = new FighterStepHistory();
		Step(a, wh, 1, 780f, 816f);
		Test("weighted: off the plate, nothing", a.Enters == 0 && table.Pulses == 0);
		Step(a, wh, 1, 800f, 816f);
		Test("weighted: P2 steps on, the plate pulses once", a.Enters == 1 && table.Pulses == 1);
		Step(a, wh, 1, 804f, 816f);
		Test("weighted: moving on it does not pulse", a.Enters == 1 && table.Pulses == 1);
		Step(b, wh, 2, 830f, 816f);
		Step(b, wh, 2, 815f, 816f);
		Test("weighted: P3 steps on too, no second pulse (already pressed)", b.Enters == 1 && table.Pulses == 1);
		Step(a, wh, 1, 760f, 816f);
		Test("weighted: P2 leaves, P3 still on it: no pulse", a.Leaves == 1 && table.Pulses == 1);
		Step(b, wh, 2, 850f, 816f);
		Test("weighted: the last one leaves, the plate pulses again", b.Leaves == 1 && table.Pulses == 2);
		var first = new FighterStepHistory();
		var c = new Occ { T = new Table(), Who = 252 };
		FighterStepHistory.BodyFromFeet(808f, 816f, out float cx, out float cy);
		PlateRules.WeightedTransitions(plates, c, cx, cy, cx, cy, false, W, H);
		Test("weighted: appearing on a plate holds it (like Terraria's first update) so leaving later releases it", c.Enters == 1);
		var far = new Occ { T = new Table(), Who = 251 };
		FighterStepHistory.BodyFromFeet(808f, 700f, out float fx2, out float fy2);
		PlateRules.WeightedTransitions(plates, far, fx2, fy2, fx2, fy2, true, W, H);
		Test("weighted: a body in the air above it holds nothing", far.Enters == 0 && far.Leaves == 0);

		Console.WriteLine($"mechplates: {_n - _fail}/{_n} TEST passed");
		return _fail == 0 ? 0 : 1;
	}
}
