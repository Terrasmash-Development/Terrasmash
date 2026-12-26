// SPDX-License-Identifier: GPL-3.0-or-later
// fix-aim-labfire: Smart Cursor wants are saved once when a fighter suppresses them and handed back
// once when suppression ends. run_private.py runs this as "aimcursor-new" (exit 0). The aim-* mutations
// each drop one rule of that state machine and must exit 1.
using MeleeTerraria.Common.Systems;

static class AimCursorTests
{
	static int _failed;

	static void Test(string what, bool ok, string detail = "")
	{
		Console.WriteLine($"TEST {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " [" + detail + "]" : "")}");
		if (!ok) _failed++;
	}

	static bool Same(SmartCursorWants? got, bool mouse, bool pad)
		=> got.HasValue && got.Value.Mouse == mouse && got.Value.GamePad == pad;

	static int Main()
	{
		var idle = new SmartCursorRestore();
		Test("an idle tick writes nothing", idle.Step(false, true, true) == null && !idle.Held);
		Test("release with nothing held writes nothing", idle.Release() == null);

		var saved = new SmartCursorRestore();
		Test("the first suppress saves the wants and forces them off",
			Same(saved.Step(true, true, false), false, false) && saved.Held);
		Test("a later suppress does not overwrite the save with the forced-off wants",
			Same(saved.Step(true, false, true), false, false) && saved.Held);
		Test("the tick suppression ends hands the original wants back once",
			Same(saved.Step(false, false, false), true, false) && !saved.Held);
		Test("the next idle tick writes nothing, so a change after the hand-back stays",
			saved.Step(false, false, true) == null && !saved.Held);

		var f8 = new SmartCursorRestore();
		Test("F8's hand-back is the wants from the first suppress",
			Same(f8.Step(true, true, true), false, false)
			&& Same(f8.Step(true, false, false), false, false)
			&& Same(f8.Step(false, false, false), true, true)
			&& !f8.Held);
		Test("while F8 is up, later ticks do not write",
			f8.Step(false, false, false) == null && f8.Step(false, true, false) == null);
		Test("suppressing again saves the wants of that tick, not the earlier ones",
			Same(f8.Step(true, false, true), false, false) && f8.Held);
		Test("leaving while that suppress is on restores the new wants",
			Same(f8.Step(false, true, false), false, true) && !f8.Held);

		var pad = new SmartCursorRestore();
		Test("the gamepad want is saved when the mouse want is off",
			Same(pad.Step(true, false, true), false, false) && Same(pad.Step(false, true, true), false, true));

		var gone = new SmartCursorRestore();
		Test("leaving the world hands the save back once",
			Same(gone.Step(true, true, true), false, false) && Same(gone.Release(), true, true) && !gone.Held);
		Test("a second release writes nothing", gone.Release() == null);
		Test("a suppress after release saves the new wants",
			Same(gone.Step(true, false, true), false, false) && Same(gone.Release(), false, true));

		var open = new SmartCursorRestore();
		open.Step(true, true, false);
		Test("leaving during F8, after the one hand-back, writes nothing",
			Same(open.Step(false, false, false), true, false) && open.Release() == null && open.Step(false, false, true) == null);

		Console.WriteLine(_failed == 0 ? "TEST PASS aimcursor" : $"TEST FAIL aimcursor {_failed}");
		return _failed == 0 ? 0 : 1;
	}
}
