// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Mechanisms;

// traps-switches: the four pieces of a lever (132) or a detonator (411) are one object, whose origin is the tile Wiring.HitSwitch would
// normalise them to, on or off; a switch (136) and a timer (144) are their own tile; a pressed detonator is not available; a piece whose
// origin is not the same kind of tile is not a mechanism; the prompt's target and the press's are the same object. run_private.py runs this as
// "mechmultitile-new"; the mt-* controls put one rule back and must fail. Exit 0 = every TEST passed.

static class MechMultitileTests
{
	static int _n, _fail;

	static void Test(string name, bool ok)
	{
		_n++;
		Console.WriteLine((ok ? "TEST PASS " : "TEST FAIL ") + name);
		if (!ok)
			_fail++;
	}

	// Wiring.HitSwitch's own arithmetic for 132 / 411 (Terraria.Wiring.HitSwitch.cs:127-136), as the reference.
	static (int, int) Vanilla(int i, int j, int frameX, int frameY)
	{
		int num4 = frameX / 18 * -1;
		int num5 = frameY / 18 * -1;
		num4 %= 4;
		if (num4 < -1)
			num4 += 2;
		return (num4 + i, num5 + j);
	}

	static int Main()
	{
		Test("the kinds: 132 lever, 136 switch, 144 timer, 411 detonator, anything else none",
			MechanismGeometry.KindOf(132) == MechanismKind.Lever && MechanismGeometry.KindOf(136) == MechanismKind.Switch
			&& MechanismGeometry.KindOf(144) == MechanismKind.Timer && MechanismGeometry.KindOf(411) == MechanismKind.Detonator
			&& MechanismGeometry.KindOf(135) == MechanismKind.None && MechanismGeometry.KindOf(0) == MechanismKind.None
			&& MechanismGeometry.KindOf(443) == MechanismKind.None);
		Test("each kind maps back to its tile", MechanismGeometry.TypeOf(MechanismKind.Lever) == 132 && MechanismGeometry.TypeOf(MechanismKind.Switch) == 136
			&& MechanismGeometry.TypeOf(MechanismKind.Timer) == 144 && MechanismGeometry.TypeOf(MechanismKind.Detonator) == 411);

		// Every piece of every state, against Wiring.HitSwitch's own normalisation.
		bool all = true;
		foreach (MechanismKind k in new[] { MechanismKind.Lever, MechanismKind.Detonator })
			for (int fx = 0; fx <= 54; fx += 18)
				for (int fy = 0; fy <= 18; fy += 18)
				{
					int i = 40 + fx / 18 % 2, j = 30 + fy / 18;
					MechanismGeometry.Normalise(k, i, j, fx, fy, out int ox, out int oy, out int w, out int h);
					all &= (ox, oy) == Vanilla(i, j, fx, fy) && (ox, oy) == (40, 30) && w == 2 && h == 2;
				}
		Test("all eight frames of a lever and of a detonator (off and on) normalise to the one origin HitSwitch uses", all);
		MechanismGeometry.Normalise(MechanismKind.Lever, 41, 31, 54, 18, out int lx, out int ly, out _, out _);
		Test("the lower right piece of a lever that is on: origin up and left", lx == 40 && ly == 30);
		MechanismGeometry.Normalise(MechanismKind.Switch, 41, 31, 18, 18, out int sx, out int sy, out int sw, out int sh);
		MechanismGeometry.Normalise(MechanismKind.Timer, 41, 31, 36, 0, out int tx, out int ty, out int tw, out int th);
		Test("a switch and a timer are their own tile, 1 x 1, whatever the frame", sx == 41 && sy == 31 && sw == 1 && sh == 1 && tx == 41 && ty == 31 && tw == 1 && th == 1);

		Test("a detonator with its plunger up is available", MechanismGeometry.Available(MechanismKind.Detonator, 0) && MechanismGeometry.Available(MechanismKind.Detonator, 18));
		Test("a pressed detonator is not (frameX >= 36)", !MechanismGeometry.Available(MechanismKind.Detonator, 36) && !MechanismGeometry.Available(MechanismKind.Detonator, 54));
		Test("levers, switches and timers are available on and off", MechanismGeometry.Available(MechanismKind.Lever, 54) && MechanismGeometry.Available(MechanismKind.Switch, 0)
			&& MechanismGeometry.Available(MechanismKind.Timer, 36));

		// Find: the four pieces are one target, the distance is to the whole 32 x 32 rectangle.
		var g = new FakeGrid();
		g.Big(50, 50, MechanismGeometry.TileLever, on: true);   // 800..832 x 800..832
		MechanismTarget t = MechanismGeometry.Find(g, 860f, 816f + 21f);   // body centre (860, 816): 28 px right of the lever's right edge
		Test("a lever is one 2 x 2 target at its origin", t.Valid && t.Kind == MechanismKind.Lever && t.X == 50 && t.Y == 50 && t.W == 2 && t.H == 2);
		Test("its distance is to the whole object (28 px from the right piece)", MathF.Abs(MathF.Sqrt(t.DistSq) - 28f) < 1e-3f);
		MechanismTarget far = MechanismGeometry.Find(g, 832f + 47f, 816f + 21f);
		Test("reach to the whole object: 47 px from its right edge is in reach", far.Valid && far.X == 50);
		var d = new FakeGrid();
		d.Big(50, 50, MechanismGeometry.TileDetonator);
		Test("a detonator is found while up", MechanismGeometry.Find(d, 860f, 837f).Valid);
		d.Big(50, 50, MechanismGeometry.TileDetonator, on: true);
		Test("a pressed detonator is not a target", !MechanismGeometry.Find(d, 860f, 837f).Valid);

		// A lever piece whose origin is something else is not a lever (a broken frame, another tile).
		var bad = new FakeGrid();
		bad.Put(51, 50, MechanismGeometry.TileLever, 18, 0);   // a right piece with no left piece
		Test("a lone right piece whose origin is empty is not a target", !MechanismGeometry.Find(bad, 860f, 816f + 21f).Valid);
		bad.Put(50, 50, MechanismGeometry.TileSwitch);
		MechanismTarget sw2 = MechanismGeometry.Find(bad, 860f, 816f + 21f);
		Test("... nor when its origin is another mechanism (that one is found as itself)", sw2.Valid && sw2.Kind == MechanismKind.Switch && sw2.W == 1);

		// Two levers side by side are two objects; the nearer one wins and each piece points at its own lever.
		var two = new FakeGrid();
		two.Big(50, 50, MechanismGeometry.TileLever);
		two.Big(52, 50, MechanismGeometry.TileLever, on: true);
		MechanismTarget left = MechanismGeometry.Find(two, 790f, 837f), right = MechanismGeometry.Find(two, 876f, 837f);
		Test("two adjacent levers: from the left the left one, from the right the right one", left.Valid && left.X == 50 && right.Valid && right.X == 52);
		Test("the prompt and the press read the same object", MechanismGeometry.Find(two, 876f, 837f).SameObject(right) && !left.SameObject(right));

		Console.WriteLine($"mechmultitile: {_n - _fail}/{_n} TEST passed");
		return _fail == 0 ? 0 : 1;
	}
}
