// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Mechanisms;

// traps-switches: the reach of a fighter to a lever / switch / timer / detonator (48 px from the centre of a 20 x 42 body on its feet to the
// nearest point of the whole mechanism, a clear line, the nearest one, ties by the origin) and the press rule's decision table (press, hold,
// walk into reach holding, walk out of reach holding, release, blocked, a controller change, the other jump button). run_private.py runs this as
// "mechreach-new"; the mr-* controls put one rule back and must fail. Exit 0 = every TEST passed.

static class MechReachTests
{
	static int _n, _fail;

	static void Test(string name, bool ok)
	{
		_n++;
		Console.WriteLine((ok ? "TEST PASS " : "TEST FAIL ") + name);
		if (!ok)
			_fail++;
	}

	// Feet that put the body's centre at (cx, cy).
	static MechanismTarget At(FakeGrid g, float cx, float cy) => MechanismGeometry.Find(g, cx, cy + MechanismGeometry.BodyHeight * 0.5f);

	static void Reach()
	{
		Test("the reach is 48 px and the body 20 x 42", MechanismGeometry.ReachPx == 48f && MechanismGeometry.BodyWidth == 20 && MechanismGeometry.BodyHeight == 42);
		MechanismGeometry.BodyCenter(100f, 200f, out float cx, out float cy);
		Test("the body's centre is 21 px above the feet", cx == 100f && cy == 179f);

		var g = new FakeGrid();
		g.Put(50, 50, MechanismGeometry.TileSwitch);   // pixels 800..816 x 800..816
		Test("a switch 20 px to the right is in reach", At(g, 836f, 808f).Valid);
		Test("exactly 48 px is in reach", At(g, 816f + 48f, 808f).Valid);
		Test("48.5 px is out of reach", !At(g, 816f + 48.5f, 808f).Valid);
		Test("out of reach to the left too (measured to the nearest edge)", !At(g, 800f - 48.5f, 808f).Valid && At(g, 800f - 47.5f, 808f).Valid);
		Test("a corner: 33 px on each axis (46.7 px) is in reach", At(g, 816f + 33f, 816f + 33f).Valid);
		Test("a corner: 34 px on each axis (48.1 px) is out of reach", !At(g, 816f + 34f, 816f + 34f).Valid);
		Test("standing on the mechanism finds it", At(g, 808f, 808f).Valid);
		MechanismTarget t = At(g, 836f, 808f);
		Test("the target is the switch, 1 x 1, at its tile, 20 px away", t.Kind == MechanismKind.Switch && t.X == 50 && t.Y == 50 && t.W == 1 && t.H == 1 && MathF.Abs(MathF.Sqrt(t.DistSq) - 20f) < 1e-3f);

		// A wall between the body and the switch blocks it; a platform or an actuated block does not.
		var w = new FakeGrid();
		w.Put(50, 50, MechanismGeometry.TileSwitch);
		w.Solid(52, 50);
		Test("a solid tile between them blocks the line", !At(w, 816f + 40f, 808f).Valid);
		w.Platform(52, 50);
		Test("a platform does not block the line", At(w, 816f + 40f, 808f).Valid);
		w.Tiles[(52, 50)] = new MechanismTile { InWorld = true, Active = true, Type = 1, Blocks = false };   // actuated: TileGrid reads it as not blocking
		Test("an actuated block does not block the line", At(w, 816f + 40f, 808f).Valid);
		w.Solid(51, 49);
		Test("a solid tile off the line does not block it", At(w, 816f + 40f, 808f).Valid);
		var under = new FakeGrid();
		under.Put(50, 50, MechanismGeometry.TileSwitch);
		under.Solid(50, 51);
		Test("a switch below the body is reached from above (a solid floor under it does not matter)", At(under, 808f, 808f - 30f).Valid);
		var wallSwitch = new FakeGrid();
		wallSwitch.Put(50, 50, MechanismGeometry.TileSwitch);
		wallSwitch.Solid(49, 50);
		wallSwitch.Solid(49, 51);
		Test("a switch on the face of a wall is reached from the open side", At(wallSwitch, 816f + 20f, 808f).Valid);
		Test("the same switch is not reached through the wall", !At(wallSwitch, 800f - 20f, 808f).Valid);

		// The world's edge: nothing outside the world is a target, and the line may not leave the world.
		var e = new FakeGrid();
		e.Put(0, 50, MechanismGeometry.TileSwitch);
		Test("a switch on the world's first column is found from inside", At(e, 30f, 808f).Valid);
		e.Tiles.Clear();
		Test("no mechanism, no target", !At(e, 30f, 808f).Valid);
		Test("NaN feet find nothing", !MechanismGeometry.Find(e, float.NaN, 10f).Valid);

		// The nearest wins; equal distances: the smaller origin X, then the smaller origin Y.
		var n = new FakeGrid();
		n.Put(50, 50, MechanismGeometry.TileSwitch);
		n.Put(53, 50, MechanismGeometry.TileTimer);
		MechanismTarget near = At(n, 816f + 30f, 808f);   // 30 px from the switch, 2 px from the timer (its left edge at 848)
		Test("the nearer of two is chosen", near.Valid && near.Kind == MechanismKind.Timer && near.X == 53);
		var tie = new FakeGrid();
		tie.Put(50, 50, MechanismGeometry.TileSwitch);
		tie.Put(54, 50, MechanismGeometry.TileSwitch);   // 800..816 and 864..880: centre 840 is 24 px from both
		MechanismTarget tx = At(tie, 840f, 808f);
		Test("a tie goes to the smaller origin X", tx.Valid && tx.X == 50);
		var tieY = new FakeGrid();
		tieY.Put(50, 48, MechanismGeometry.TileSwitch);
		tieY.Put(50, 52, MechanismGeometry.TileSwitch);   // 768..784 and 832..848: centre 808 is 24 px from both
		MechanismTarget ty = At(tieY, 808f, 808f);
		Test("a tie on X goes to the smaller origin Y", ty.Valid && ty.Y == 48);
		var blocked = new FakeGrid();
		blocked.Put(50, 50, MechanismGeometry.TileSwitch);
		blocked.Put(55, 50, MechanismGeometry.TileSwitch);
		blocked.Solid(51, 50);
		MechanismTarget bt = At(blocked, 816f + 20f, 808f);   // 20 px from the blocked one, 44 from the other
		Test("a nearer mechanism behind a wall loses to a farther clear one", bt.Valid && bt.X == 55);

		// The prompt and the press read the same target.
		Test("the same feet give the same target twice", At(n, 846f, 808f).SameObject(At(n, 846f, 808f)));
	}

	static MechanismPressRule.Verdict S(MechanismPressRule r, bool held, bool reach, bool blocked = false) => r.Step(held, reach, blocked);

	static bool Is(MechanismPressRule.Verdict v, bool activate, bool suppress) => v.Activate == activate && v.Suppress == suppress;

	static void Rule()
	{
		var r = new MechanismPressRule();
		Test("idle: nothing", Is(S(r, false, true), false, false));
		Test("press in reach: activate and consume", Is(S(r, true, true), true, true));
		Test("hold in reach: consumed, no second activation", Is(S(r, true, true), false, true));
		Test("hold and walk out of reach: still consumed (no late jump)", Is(S(r, true, false), false, true));
		Test("release: nothing", Is(S(r, false, false), false, false));
		Test("press out of reach: the normal button", Is(S(r, true, false), false, false));
		Test("hold and walk into reach: no activation, still the normal button", Is(S(r, true, true), false, false));
		Test("release in reach: nothing", Is(S(r, false, true), false, false));
		Test("a new press in reach: activate", Is(S(r, true, true), true, true));
		S(r, false, true);
		Test("each new press is one more activation", Is(S(r, true, true), true, true));
		S(r, false, true);

		var b = new MechanismPressRule();
		Test("press while blocked (menu, pause, respawn): nothing activated", Is(S(b, true, true, blocked: true), false, false));
		Test("unblocked while still held: no stored activation", Is(S(b, true, true), false, false));
		S(b, false, true);
		Test("after the release a press works again", Is(S(b, true, true), true, true));
		Test("consumed press stays consumed while a menu opens over it", Is(S(b, true, true, blocked: true), false, true));
		Test("release under the menu: nothing", Is(S(b, false, true, blocked: true), false, false));

		var c = new MechanismPressRule();
		S(c, true, false);   // jumping
		c.RequireRelease();  // a controller or layout change while the button is held
		Test("a controller change while held is no new press", Is(S(c, true, true), false, false));
		S(c, false, true);
		Test("after the release it is", Is(S(c, true, true), true, true));
		var e = new MechanismPressRule();
		S(e, false, true);   // the old controller: released
		e.RequireRelease();  // P2 switches to another controller whose left button is already down
		Test("a new controller whose button is already down is no new press", Is(S(e, true, true), false, false));
		S(e, false, true);
		Test("its first real press is", Is(S(e, true, true), true, true));
		var d = new MechanismPressRule();
		d.RequireRelease();
		Test("a change while released does not eat the next press", Is(S(d, false, true), false, false) && Is(S(d, true, true), true, true));
		d.Reset();
		Test("reset forgets the consumed press", !d.Consuming);

		// The other jump button stays: only the physical left button leaves the sample.
		var s = new GamepadSample { Connected = true, Buttons = GamepadButtons.X | GamepadButtons.Y | GamepadButtons.A, LeftX = 0.5f };
		GamepadSample o = MechanismButtons.Without(s, GamepadButtons.X);
		Test("the strip takes the left button only (top jump, A and the stick stay)", !o.Held(GamepadButtons.X) && o.Held(GamepadButtons.Y) && o.Held(GamepadButtons.A) && o.LeftX == 0.5f);
	}

	static int Main()
	{
		Reach();
		Rule();
		Console.WriteLine($"mechreach: {_n - _fail}/{_n} TEST passed");
		return _fail == 0 ? 0 : 1;
	}
}
