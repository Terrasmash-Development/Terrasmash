// SPDX-License-Identifier: GPL-3.0-or-later
// Task ans-grab, the live tester's finding (bench/REPORT_LIVE_6770282.md: "Kirby swallow by a 1-frame down tap: never swallowed"),
// against Melee's rule, on the real engine (synthetic test, no game). Not part of the mod (tools/** is removed from its build):
// run_answers_native.py copies it next to a private copy of native-patch/harness/SwallowSeamTest and calls AnswerChecks after the
// harness's own checks.
//
// Melee (ftkirbyspecialn.c ftKb_EatWait_IASA / ftKb_SpecialAirNCaptureWait_IASA, FighterEat): Kirby swallows when B is PRESSED or
// the stick is below -specialn_y_axis_range_jump (PlKb.dat +0x78 = 0.4) on any frame of EatWait (ground) or
// SpecialAirNCaptureWait (air). The pull-in (Eat, its IASA is NULL in ftkirby.c), EatWalk*, EatTurn, EatLanding test nothing and
// nothing is buffered: a tap there is lost, as in Melee.
namespace SwallowSeamTest;

static partial class Program
{
	static void AnswerChecks(Session s)
	{
		// 1. a one-frame stick-down tap while Kirby is still pulling the victim in (before EatWait): Melee ignores it
		{
			string w = SwallowCase(s, CssKirby, HoldB, FlagSwallow, out _);
			int before = s.Api.G(0).MotionId;
			s.Step(new Native.Pad { StickY = -1f }, default);
			int toWait = StepUntil(s, () => s.Api.G(0).MotionId == KbEatWait, 60);
			int drinkAfter = StepUntil(s, () => s.Api.G(0).MotionId == KbDrink, 20);
			Check("live tap: a 1-frame stick-down tap during the pull-in (before EatWait 359) does NOT swallow (Melee: that state tests no input, nothing is buffered)",
				w.Length == 0 && before != KbEatWait && toWait > 0 && drinkAfter < 0, $"{w} tap in motion {before}; EatWait after {toWait} more frames; Drink seen {drinkAfter}");
			s.Api.PhantomPark(Phantom, 1);
		}
		// 2. the same tap in EatWait: swallows on that very frame
		{
			string w = SwallowCase(s, CssKirby, HoldB, FlagSwallow, out _);
			int inside = StepUntil(s, () => s.Api.G(0).MotionId == KbEatWait, 60);
			s.Step(new Native.Pad { StickY = -1f }, default);
			int m = s.Api.G(0).MotionId;
			Check("live tap: a 1-frame stick-down tap (y -1) in EatWait swallows at once (Drink 367)", w.Length == 0 && inside > 0 && m == KbDrink, $"{w} EatWait after {inside} frames; motion after the tap {m}");
			Say($"live tap: Kirby needs {inside} frames after the catch step to reach EatWait (the pull-in); a tap before that is lost");
			s.Api.PhantomPark(Phantom, 1);
		}
		// 3. the threshold: y -0.35 (inside 0.4) does not swallow, y -0.45 does
		{
			string w = SwallowCase(s, CssKirby, HoldB, FlagSwallow, out _);
			StepUntil(s, () => s.Api.G(0).MotionId == KbEatWait, 60);
			s.Step(new Native.Pad { StickY = -0.35f }, default);
			int soft = s.Api.G(0).MotionId;
			s.Step(new Native.Pad { StickY = -0.45f }, default);
			int hard = s.Api.G(0).MotionId;
			Check("live tap: Melee's threshold (PlKb.dat specialn_y_axis_range_jump 0.4): -0.35 keeps EatWait, -0.45 swallows", w.Length == 0 && soft == KbEatWait && hard == KbDrink, $"{w} -0.35 -> {soft}, -0.45 -> {hard}");
			s.Api.PhantomPark(Phantom, 1);
		}
	}
}
