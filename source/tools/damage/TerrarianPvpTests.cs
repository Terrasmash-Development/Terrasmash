// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Results;
using MeleeTerraria.Common.Input;
﻿using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;

static class TerrarianPvpTests
{
	static int checks;
	static void Check(bool ok, string name)
	{
		if (!ok) throw new Exception(name);
		checks++;
	}

	static int Accept(ref MtbIncomingHit hit) => 0;

	static int Main()
	{
		try { Run(); return 0; }
		catch (Exception e) { Console.WriteLine("TEST FAIL " + e.Message); return 1; }
	}

	static void Run()
	{
		for (int bits = 0; bits < 256; bits++)
		{
			bool Flag(int n) => (bits & (1 << n)) != 0;
			Check(TerrarianPvpPolicy.Allows(Flag(0), Flag(1), Flag(2), Flag(3), Flag(4), Flag(5), Flag(6), Flag(7))
				== ((bits & 31) == 31 && (!Flag(5) || (Flag(6) && !Flag(7)))), "permission " + bits);
		}
		Check(TerrarianPvpPolicy.Hp(float.NaN) == 0 && TerrarianPvpPolicy.Hp(-2) == 0
			&& TerrarianPvpPolicy.Hp(10) == 30 && TerrarianPvpPolicy.Hp(float.MaxValue) == 1500, "hp");
		for (int stun = 0; stun <= 60; stun++) Check(TerrarianPvpPolicy.Immunity(stun) >= Math.Max(20, stun + 15), "he can act between two hits");
		var hold = new TerrarianHold();
		Check(hold.Begin(1) && !hold.Begin(2), "one owner");
		for (int i = 0; i < 7; i++) Check(hold.Step(false, true, true) == TerrarianHold.Action.Wait, "catch");
		Check(hold.Step(false, false, true) == TerrarianHold.Action.Pummel, "pummel");
		Check(hold.Step(false, true, false) == TerrarianHold.Action.Throw, "throw");
		hold.Clear();
		Check(hold.Begin(2), "re-grab");
		for (int i = 0; i < 6; i++) hold.Struggle();
		Check(hold.Step(false, true, false) == TerrarianHold.Action.Release, "escape");
		hold.Clear();
		Check(hold.Begin(3), "CPU catch");
		for (int i = 1; i < 28; i++) hold.Step(true, false, false);
		Check(hold.Step(true, false, false) == TerrarianHold.Action.Throw, "CPU throw");
		Check(TerrarianCpuRules.Decide(9, 26, 20, 0, false, true, false, false, 1).Buttons == PadButton.Z, "CPU attempts grab");
		var life = new TerrarianStockRules(2);
		Check(life.Lose() && !life.Lose() && life.Stocks == 1, "HP and blast consume one");
		for (int i = 0; i < 59; i++) Check(!life.RespawnDue() && !life.Lose(), "held KO");
		Check(life.RespawnDue() && !life.Waiting && life.Lose() && life.Stocks == 0 && !life.RespawnDue(), "elimination");
		Check(!TerrarianStockRules.Over(6, null) && TerrarianStockRules.Over(4, null), "P2/P3 keep playing");
		Check(TerrarianStockRules.Over(6, new[] { 0, 1, 1, 2 }) && !TerrarianStockRules.Over(3, new[] { 0, 1, 1, 2 }), "teams");
		for (int winner = 0; winner < 4; winner++)
		{
			var results = Enumerable.Range(0, 4).Select(i => new ResultPlayer { Port = i, Slot = i, Present = true, Human = i == 0,
				CharKind = i == 0 ? -1 : i, Stocks = i == winner ? 1 : 0, ElimFrame = i == winner ? -1 : 500 + i }).ToArray();
			Standings.Compute(results, Standings.Rules.Stock, 504);
			Check(results[winner].Winner && results.Count(r => r.Winner) == 1, "winner " + winner);
		}
		Check(new TerrarianStockRules(2).Stocks == 2, "rematch");
		int previous = 0;
		for (int level = 1; level <= 9; level++)
		{
			int count = 0;
			for (uint i = 0; i < 600; i++)
			{
				var chase = TerrarianCpuRules.Decide(level, i, -120, 0, false, true, false, false, 1);
				Check(chase.StickX < 0, "pursuit");
				if (TerrarianCpuRules.Decide(level, i, 20, 0, false, true, false, false, 1).Buttons is PadButton.A or PadButton.Z) count++;
			}
			Check(count > previous, "attack frequency");
			previous = count;
		}
		Check(TerrarianCpuRules.Decide(9, 0, 130, -60, false, true, false, false, 1).Buttons == PadButton.X, "jump");
		Check(TerrarianCpuRules.Decide(9, 0, 80, -90, true, false, false, false, 1).Buttons == PadButton.B, "recovery");
		// A target in a hole: down only works on a platform; on solid ground the CPU walks to the way down.
		for (uint f = 0; f < 60; f++)
		{
			var hole = TerrarianCpuRules.Decide(9, f, 17, 80, false, true, false, false, 1, true, 1);
			Check(hole.StickX > 0 && hole.StickY == 0, "solid ground above the target: walks to the opening");
		}
		Check(TerrarianCpuRules.Decide(9, 0, 17, 80, false, true, false, false, 1).StickY < 0, "platform above the target: drops through");
		Check(TerrarianCpuRules.Exit(n => n >= 2, n => false, 24, 1) == 1, "opening on the right");
		Check(TerrarianCpuRules.Exit(n => n <= -3 || n >= 5, n => false, 24, 1) == -1, "the nearer opening wins");
		Check(TerrarianCpuRules.Exit(n => n == 4 || n == -4, n => false, 24, -1) == -1, "a tie goes towards the target");
		Check(TerrarianCpuRules.Exit(n => n >= 4, n => n == 2, 24, 1) == 0, "a wall ends the search");
		Check(TerrarianCpuRules.Exit(n => false, n => false, 24, 1) == 0, "no opening");
		var hang = TerrarianCpuRules.Decide(9, 0, 30, 40, true, true, true, false, 1, false, 0, true);
		Check(hang.StickY < 0 && hang.StickX == 0 && hang.Buttons == 0, "hanging above the target: lets go");
		Check(TerrarianCpuRules.Decide(9, 0, 30, -10, true, true, true, false, 1, false, 0, true).Buttons == PadButton.X, "hanging below the target: comes back up");
		Check(TerrarianCpuRules.Decide(9, 0, 60, 40, true, true, true, false, 1).Buttons == 0, "beside the wall of a hole: no jump back out");
		// The opening may be further away than the distance that started the search: walk there without turning back.
		float cpuX = 0;
		bool seek = false;
		int frames = 0;
		for (; frames < 400 && cpuX < 200; frames++)
		{
			seek = TerrarianCpuRules.SeekDown(seek, 10 - cpuX, 80);
			cpuX += TerrarianCpuRules.Decide(9, (uint)frames, 10 - cpuX, 80, false, true, false, false, 1, seek, seek ? 1 : 0, false, seek).StickX / 40f;
		}
		Check(cpuX >= 200, "a far opening is reached");
		Check(!TerrarianCpuRules.SeekDown(true, 10, 20) && !TerrarianCpuRules.SeekDown(false, 100, 80) && !TerrarianCpuRules.SeekDown(true, 500, 80), "the search ends");
		Check(TerrarianCpuRules.Decide(9, 0, -120, 80, false, true, false, false, 1, false, 0, false, true).StickY < 0, "a platform found on the way: drops through");
		int shields = 0;
		for (int level = 1; level <= 9; level++)
		{
			int count = 0;
			for (uint i = 0; i < 24000; i++)
			{
				bool up = TerrarianCpuRules.Shields(level, i, true, false, 60);
				if (up) count++;
				if (i % 24 != 0) Check(up == TerrarianCpuRules.Shields(level, i - 1, true, false, 60), "a steady shield");
				Check(!TerrarianCpuRules.Shields(level, i, false, false, 60) && !TerrarianCpuRules.Shields(level, i, true, true, 60)
					&& !TerrarianCpuRules.Shields(level, i, true, false, TerrarianCpuRules.ShieldReserve), "no shield without a threat, in the air or almost spent");
			}
			Check(count > shields && count < 24000 * 5 / 6, "shield frequency " + level);
			shields = count;
		}
		Check(shields > 24000 * 2 / 3 && TerrarianCpuRules.Shield is { StickX: 0, StickY: 0, Buttons: PadButton.R, TriggerR: > 100 }, "level 9 shield");
		for (uint i = 0; i < 24 * 40; i++)
			Check(TerrarianCpuRules.Shields(9, i, true, false, 20, true) == TerrarianCpuRules.Shields(9, i, true, false, 60) &&
				!TerrarianCpuRules.Shields(9, i, true, false, TerrarianCpuRules.ShieldReserve + TerrarianCpuRules.ShieldRefill), "a spent shield refills before it goes up again");
		foreach (int action in new[] { 0, 14, 20, 74, 92, 178, 204, 212, 216, 219, 222, 245, 246, 264, 265, 305, 341 }) Check(TerrarianPvpPolicy.CanHold(action), "holds in " + action);
		foreach (int action in new[] { 75, 91, 205, 211, 223, 239, 244, 252, 263, 266, 304, 325, 326 }) Check(!TerrarianPvpPolicy.CanHold(action), "lets go in " + action);
		var brain = new HitTickBrain(8) { ProtectsAllSources = true, NpcHitInvulnerabilityFrames = 120 };
		var id = new HitSourceId(HitBridgeLogic.KindTerrarian, 1, 17, 0);
		var hit = new MtbIncomingHit { Damage = 12, Flags = HitBridgeNative.HiShieldOnly };
		Check(brain.Offer(id, hit, 1, 40, 1, 12) && !brain.Offer(id, hit, 1, 40, 1, 12), "same tick");
		Check(brain.Flush(1, Accept, default).Queued, "queue");
		Check(brain.Resolve(new MtbHitStats { Shielded = 1, ShieldRecorded = 1 }, 2) == HitTickBrain.Fate.ShieldHit, "shield");
		Check(brain.IsSpent(id, 12, 12) && !brain.IsSpent(id, 13, 12), "cadence");
		// The Terrarian's attacks follow the enemies' rule: 1 s after a hit on the shield, 2 s after one on the body, one timer for all.
		hit.Flags = 0;
		uint next = 100;
		HitSourceId Swing() => new(HitBridgeLogic.KindTerrarian, -1, next++, 0);
		HitSourceId Shot() => new(HitBridgeLogic.KindTerrarian, 3, next++, 0);
		Check(brain.IsShieldWindow(2) && !brain.Offer(Swing(), hit, 1, 40, 61, 12) && !brain.Offer(HitSourceId.Npc(2), hit, 1, 40, 61, 12), "shield window");
		var recycled = new HitSourceId(id.Kind, 1, 18, 0);
		Check(brain.Offer(recycled, hit, 1, 40, 62, 12) && brain.Flush(62, Accept, default).Queued, "recycled");
		Check(brain.Resolve(new MtbHitStats { Applied = 1 }, 63) == HitTickBrain.Fate.Applied && brain.IsNpcProtected(63), "body");
		for (uint f = 63; f < 183; f++)
			Check(!brain.Offer(Swing(), hit, 1, 40, f, 12) && !brain.Offer(Shot(), hit, 1, 40, f, 12) && !brain.Offer(recycled, hit, 1, 40, f, 12)
				&& !brain.Offer(HitSourceId.Npc(3), hit, 1, 40, f, 12), "recovery " + f);
		Check(brain.Offer(Swing(), hit, 1, 40, 183, 12), "recovery ends");
		brain.DiscardCandidates();
		foreach (bool all in new[] { false, true })   // a CPU fighter and a human one
		{
			var enemy = new HitTickBrain(8) { ProtectsAllSources = all, NpcHitInvulnerabilityFrames = 120 };
			Check(enemy.Offer(HitSourceId.Npc(1), hit, 1, 40, 5, 12) && enemy.Flush(5, Accept, default).Queued
				&& enemy.Resolve(new MtbHitStats { Applied = 1 }, 6) == HitTickBrain.Fate.Applied, "an enemy's hit");
			Check(!enemy.Offer(Swing(), hit, 1, 40, 125, 12) && enemy.Offer(Swing(), hit, 1, 40, 126, 12), "one timer with the enemies");
			enemy.Reset();
			Check(enemy.Offer(Swing(), hit, 1, 40, 5, 12) && enemy.Flush(5, Accept, default).Queued
				&& enemy.Resolve(new MtbHitStats { Intangible = 1 }, 6) == HitTickBrain.Fate.Intangible && !enemy.IsNpcProtected(6), "a dodged hit protects nobody");
		}
		var off = new HitTickBrain(8) { NpcHitInvulnerabilityFrames = 0 };
		Check(off.Offer(Swing(), hit, 1, 40, 5, 12) && off.Flush(5, Accept, default).Queued && off.Resolve(new MtbHitStats { Applied = 1 }, 6) == HitTickBrain.Fate.Applied
			&& off.Offer(Swing(), hit, 1, 40, 6, 12), "0 frames in the settings: no window");
		brain.ClearNpcProtection();
		Check(!brain.IsShieldWindow(2) && !brain.IsNpcProtected(100), "a new life starts without either window");
		brain.Reset();
		Check(!brain.IsSpent(recycled, 4, 12), "reset");
#if TT_DIFFERENTIAL
		var old = new Before.HitTickBrain(8) { ProtectsAllSources = true, NpcHitInvulnerabilityFrames = 120 };
		var random = new Random(1225);
		for (uint frame = 0; frame < 4000; frame++)
		{
			hit.Flags = random.Next(2) == 0 ? HitBridgeNative.HiShieldOnly : 0;
			for (int j = 0; j < 4; j++)
			{
				var src = random.Next(4) switch { 0 => HitSourceId.Npc(random.Next(8)), 1 => HitSourceId.Projectile(1, frame, 1),
					2 => HitSourceId.Tiles(), _ => HitSourceId.Lava() };
				var prior = new Before.HitSourceId(src.Kind, src.Index, src.Serial, src.Penetrate);
				Check(brain.Offer(src, hit, j, 20, frame, 10) == old.Offer(prior, hit, j, 20, frame, 10), "OFF offer");
			}
			var a = brain.Flush(frame, Accept, default);
			var b = old.Flush(frame, Accept, default);
			Check(a.Queued == b.Queued && a.Winner.ToString() == b.Winner.ToString(), "OFF arbitration");
			var receipt = random.Next(3) switch { 0 => new MtbHitStats { Applied = 1 }, 1 => new MtbHitStats { Shielded = 1, ShieldRecorded = 1 },
				_ => new MtbHitStats { Intangible = 1 } };
			Check((int)brain.Resolve(receipt, frame) == (int)old.Resolve(receipt, frame), "OFF fate");
		}
		Console.WriteLine("OFF differential 4000 frames OK");
#endif
		Console.WriteLine($"TERRARIAN PVP TESTS {checks} checks, failures 0");
	}
}
