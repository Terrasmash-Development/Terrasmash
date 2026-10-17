// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;

// g55c: Solar Flare / Solar Goop are projectile NPCs. They were hostile deaths (hearts for every nearby fighter)
// and they died inside the 12-frame swing wind-up, so the contact never opened. Suite solar-new (run_private.py).
// The controls put the old predicate back and must fail here.
static class SolarTests
{
	static int checks, failed;
	static void Check(bool ok, string name) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	static int Main()
	{
		Hearts();
		Touch();
		Swing();
		Console.WriteLine($"SOLAR TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static void Hearts()
	{
		Check(!HostileHeartPolicy.IsHostile(false, false, false, false, projectileNpc: true, false),
			"a projectile NPC (Solar Flare, Solar Goop) is not a heart death");
		Check(HostileHeartPolicy.IsHostile(false, false, false, false, projectileNpc: false, false),
			"a real hostile still is");
		Check(!HostileHeartPolicy.IsHostile(true, false, false, false, false, false), "a friendly never");
		Check(!HostileHeartPolicy.IsHostile(false, true, false, false, false, false), "a town NPC never");
		Check(!HostileHeartPolicy.IsHostile(false, false, true, false, false, false), "a critter never");
		Check(!HostileHeartPolicy.IsHostile(false, false, false, true, false, false), "a target dummy never");
		Check(!HostileHeartPolicy.IsHostile(false, false, false, false, false, true), "a synthetic death never");

		var shot = HostileHeartPolicy.Decide(false,
			HostileHeartPolicy.IsHostile(false, false, false, false, projectileNpc: true, false),
			someoneNeeds: true, _ => 0);
		Check(shot.Commit && !shot.Rolled && !shot.Drop, "the winning roll still drops no heart for a projectile NPC");

		var zombie = HostileHeartPolicy.Decide(false,
			HostileHeartPolicy.IsHostile(false, false, false, false, projectileNpc: false, false),
			someoneNeeds: true, _ => 0);
		Check(zombie.Commit && zombie.Rolled && zombie.Drop, "a real hostile still drops on roll 0");
		var miss = HostileHeartPolicy.Decide(false, true, true, _ => 1);
		Check(miss.Commit && miss.Rolled && !miss.Drop, "roll 1 still misses");
		var again = HostileHeartPolicy.Decide(true, true, true, _ => 0);
		Check(!again.Commit && !again.Drop, "the same life does not drop a second heart");
	}

	static void Touch()
	{
		Check(HostileHeartPolicy.PickupByTouch(true), "a body that touches the heart may take it");
		Check(!HostileHeartPolicy.PickupByTouch(false), "grab range is not a touch, so the heart stays put");
	}

	/// <summary>Solar Goop lives 5 frames on the ground. The wind-up is 12. One of those lives never reaches Active.</summary>
	static void Swing()
	{
		int phase = SwingRule.Idle, frame = 0;
		for (int i = 0; i < 5; i++)
			SwingRule.Advance(ref phase, ref frame, true, true, false, false, instant: false);
		Check(phase == SwingRule.Startup, "five frames of a normal wind-up are still Startup (a goop would already be gone)");

		phase = SwingRule.Idle; frame = 0;
		for (int i = 0; i < DummySwing.StartupFrames; i++)
			SwingRule.Advance(ref phase, ref frame, true, true, false, false, instant: false);
		Check(phase == SwingRule.Startup, "a normal enemy is still winding up after StartupFrames steps");
		SwingRule.Advance(ref phase, ref frame, true, true, false, false, instant: false);
		Check(phase == SwingRule.Active, "the next step is Active, and only then can it hurt");

		phase = SwingRule.Idle; frame = 0;
		SwingRule.Advance(ref phase, ref frame, true, true, false, false, instant: true);
		Check(phase == SwingRule.Active && frame == 0, "a projectile NPC is Active on the first frame in range");

		phase = SwingRule.Startup; frame = 4;
		SwingRule.Advance(ref phase, ref frame, true, true, false, false, instant: true);
		Check(phase == SwingRule.Active && frame == 0, "a projectile NPC already winding up opens now");

		phase = SwingRule.Idle; frame = 0;
		SwingRule.Advance(ref phase, ref frame, false, true, false, false, instant: true);
		Check(phase == SwingRule.Idle, "a projectile NPC out of range does not swing");

		phase = SwingRule.Idle; frame = 0;
		SwingRule.Advance(ref phase, ref frame, true, false, false, false, instant: true);
		Check(phase == SwingRule.Idle, "a projectile NPC that cannot start (no damage taken) still waits");

		phase = SwingRule.Recovery; frame = 3;
		SwingRule.Advance(ref phase, ref frame, true, true, false, false, instant: true);
		Check(phase == SwingRule.Recovery, "instant does not cut a recovery short");

		phase = SwingRule.Active; frame = 0;
		for (int i = 0; i < 8; i++)
			SwingRule.Advance(ref phase, ref frame, true, true, false, false, instant: true);
		Check(phase == SwingRule.Active, "a shot stays Active while it is in range (five frames would already be Recovery)");

		phase = SwingRule.Active; frame = 4;
		SwingRule.Advance(ref phase, ref frame, false, true, false, false, instant: true);
		Check(phase == SwingRule.Idle && frame == 0, "a shot that has left range drops to Idle, so the next pass can hit");

		// Player collision reads the phase from the previous tick, then the NPC moves, then the swing steps.
		// Fighter 20 px wide, Burning Sphere 16 px, opened at the 24 px margin. 5 px/frame never overlaps during a 5-frame Active.
		Check(ShotOverlaps(5, 16), "Burning Sphere (5 px/frame, 16 px) overlaps while the shot is Active");
		Check(ShotOverlaps(6, 16), "Chaos Ball / Water Sphere (6 px/frame) overlaps while Active");
		Check(ShotOverlaps(7, 16), "Vile Spit (7 px/frame) overlaps while Active");
		Check(ShotOverlaps(8, 26), "Ancient Light (8 px/frame, 26 px) overlaps while Active");
		Check(!WindupOverlaps(5, 16), "a normal enemy at the same 5 px/frame is still winding up when the sphere would have overlapped");
	}

	/// <summary>One approach along X. Collision uses the position before this tick's move; the swing steps after the move.</summary>
	static bool ShotOverlaps(int speed, int npcW) => Approach(speed, npcW, instant: true);

	static bool WindupOverlaps(int speed, int npcW) => Approach(speed, npcW, instant: false);

	static bool Approach(int speed, int npcW, bool instant)
	{
		float x = 20f + 30f;   // fighter width 20, start 30 px past touching, outside the 24 px margin
		int phase = SwingRule.Idle, frame = 0;
		for (int tick = 0; tick < 40; tick++)
		{
			bool overlap = x < 20f && x + npcW > 0f;
			if (phase == SwingRule.Active && overlap)
				return true;
			x -= speed;
			bool inRange = DummySwing.InRange(x, 10f, npcW, 16f, 0f, 0f, 20f, 42f);
			SwingRule.Advance(ref phase, ref frame, inRange, true, false, false, instant);
		}
		return false;
	}
}
