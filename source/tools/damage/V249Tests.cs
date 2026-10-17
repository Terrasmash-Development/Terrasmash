// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;

// native-v249 (MTB v2.49 batch; rows 115, 63, 91, 18): the host's pure rules, Terraria-free. Suite v249-new (run_private.py); the mutation
// controls v249-*-control put the old behaviour back in the real source and must fail here. The engine side is the harness
// native-patch/harness/V249Test (the real DLL, no game).
static class V249Tests
{
	static int checks, failed;
	static void Check(bool ok, string name) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	static int Main()
	{
		Layouts();
		Pool();
		Hidden();
		Shield();
		Ko();
		Console.WriteLine($"V249 TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static void Layouts()
	{
		Check(GrabSeamNative.CheckLayout() == null, "the grab seam's C# layouts (with MtbPhantomPool) match mtb.h: " + GrabSeamNative.CheckLayout());
		Check(HitBridgeNative.CheckLayout() == null, "the hit bridge's C# layouts (MtbHitStats.ShieldRecorded at 60) match mtb.h: " + HitBridgeNative.CheckLayout());
		Check(GrabSeamNative.FlagSub == 0x2 && HitBridgeNative.HiShieldOnly == 0x8 && GrabSeamNative.EngineSlots == 6, "the v2.49 constants are mtb.h's");
		// phantoms-unlimited (MTB v2.50): the pool's read and the logical bury's record
		Check(SwallowSeamNative.CheckLayout() == null, "the swallow seam's C# layouts (with MtbBuryState, 64 B) match mtb.h: " + SwallowSeamNative.CheckLayout());
		Check(SwallowSeamNative.BuryFlagLogical == 0x1 && SwallowSeamNative.LogicalMax == 200 && SwallowSeamNative.E_BURY_FULL == -82 && SwallowSeamNative.LogicalMinor == 50,
			"the v2.50 constants are mtb.h's (MTB_BURY_FLAG_LOGICAL, MTB_LBURY_MAX, MTB_E_BURY_FULL)");
	}

	// ---- row 63: the pool's slots. phantoms-unlimited (MTB v2.50): the pool is outside player_slots, named by handles 64..79
	static void Pool()
	{
		int[] pool = PhantomPoolPolicy.CandidateSlots(true), one = PhantomPoolPolicy.CandidateSlots(false);
		Check(string.Join(",", pool) == string.Join(",", Enumerable.Range(64, 16)), "v2.50: the candidates are the pool's 16 handles 64..79, in order");
		Check(string.Join(",", one) == "", "before v2.50: disabled rather than consuming a player or engine slot");
		Check(GrabSeamNative.HandleBase == 64 && GrabSeamNative.PoolCapacity == 16 && GrabSeamNative.UnlimitedMinor == 50, "the v2.50 constants are mtb.h's (MTB_PHANTOM_HANDLE_BASE, MTB_PHANTOM_POOL_MAX)");
		// how many phantoms each match can have: 16 whatever is planned (4 players hold at most 8 at once), never a slot of any kind
		foreach (var (planned, what) in new[] { (0x1, "P1 alone"), (0x3, "two fighters"), (0x7, "three fighters"), (0xF, "four fighters (the user's case: grabs used to pass through)") })
		{
			int n = 0;
			bool anySlot = false;
			foreach (int id in pool)
			{
				if (PhantomPoolPolicy.SlotFree(id, id < MeleeCore.MaxSlots && ((planned >> id) & 1) != 0)) n++;
				anySlot |= id < 16;
			}
			Check(n == 16 && !anySlot, $"{what}: 16 phantoms possible, none of them a slot (got {n})");
		}
		for (int slot = -1; slot < 16; slot++)
			Check(!PhantomPoolPolicy.SlotFree(slot, false) && !PhantomPoolPolicy.SlotFree(slot, true), $"slot {slot} (a player's, an engine-only one, or a future one) is never a phantom");
		Check(!PhantomPoolPolicy.SlotFree(80, false) && PhantomPoolPolicy.Index(64) == 0 && PhantomPoolPolicy.Index(79) == 15 && PhantomPoolPolicy.Index(4) == -1,
			"handles end at 79; the pool index of a handle");
		Check(HitBridgeNative.IsPhantomHandle(64) && HitBridgeNative.IsPhantomHandle(79) && !HitBridgeNative.IsPhantomHandle(4) && !HitBridgeNative.IsPhantomHandle(80),
			"the star's capsule read (ReadPhantomHitboxes) takes a handle, never a slot");
		Check(PhantomPoolPolicy.Count(0x3E) == 5 && PhantomPoolPolicy.Count(0) == 0, "the count of a mask");
	}

	// ---- row 63: every phantom hidden from the host's slot reads, a creation unhides them all
	static void Hidden()
	{
		MeleeCore.HiddenMask = (1 << 2) | (1 << 4) | (1 << 5);
		Check(MeleeCore.Hidden(2) && MeleeCore.Hidden(4) && MeleeCore.Hidden(5) && !MeleeCore.Hidden(1) && !MeleeCore.Hidden(3) && !MeleeCore.Hidden(0), "several phantoms hidden at once (2, 4, 5), never slot 0");
		Check(MeleeCore.HiddenSlot == 2, "HiddenSlot is the lowest hidden slot (the v2.44 API still answers)");
		Check(MeleeCore.ReadStateSlot(2, out _) == MeleeCore.E_NO_FIGHTER, "a hidden slot's state read answers E_NO_FIGHTER");
		MeleeCore.CreateFighters();
		Check(MeleeCore.HiddenMask == 0 && MeleeCore.HiddenSlot == -1, "a creation (no DLL here: E_STATE) unhides every phantom slot first");
		MeleeCore.HiddenSlot = 3;
		Check(MeleeCore.Hidden(3) && MeleeCore.HiddenMask == 8, "setting HiddenSlot hides that one slot (v2.44's wrapper and its tests)");
		MeleeCore.HiddenSlot = -1;
		Check(MeleeCore.HiddenMask == 0, "HiddenSlot = -1 unhides every slot");
	}

	// ---- row 18: one registered Terraria hit per 2 s window on a raised shield
	static void Shield()
	{
		var brain = new HitTickBrain(64) { ProtectsAllSources = true, NpcHitInvulnerabilityFrames = 120 };
		var shieldOnly = new MtbIncomingHit { Damage = 8, Flags = HitBridgeNative.HiContact | HitBridgeNative.HiShieldOnly };
		int queued = 0;
		int Queue(ref MtbIncomingHit h) { queued++; return 0; }
		// a swarm of 30 enemies on the shield in one tick: one is queued
		for (int i = 0; i < 30; i++) brain.Offer(HitSourceId.Npc(i), shieldOnly, 1, 8, 100, 5);
		var res = brain.Flush(100, Queue, default);
		Check(res.Queued && queued == 1 && res.Superseded == 29, "30 enemies on a raised shield in one tick: ONE hit is queued (29 lose the arbitration)");
		var f = brain.Resolve(new MtbHitStats { Queued = 1, Shielded = 1, ShieldRecorded = 1 }, 101);
		Check(f == HitTickBrain.Fate.ShieldHit, "the engine recorded it on the shield (shielded + shield_recorded): ShieldHit, " + f);
		Check(brain.IsNpcSpent(res.Winner.Index), "the registered hit is spent (its swing does not hit again)");
		Check(brain.IsShieldWindow(101) && brain.IsShieldWindow(160) && !brain.IsShieldWindow(161), "the shield window: 1 s (60 frames) from the hit (hotfix 2026-10-15)");
		Check(!brain.Offer(HitSourceId.Npc(40), shieldOnly, 1, 8, 150, 5), "inside the window no other enemy's shield hit is offered (no shield damage)");
		Check(!brain.Offer(HitSourceId.Projectile(7, 1, 1), shieldOnly, 1, 8, 155, 5), "nor a projectile's");
		Check(!brain.Offer(HitSourceId.Npc(41), new MtbIncomingHit { Damage = 8, Flags = HitBridgeNative.HiContact }, 1, 8, 158, 5), "nor a hit without the shield: 1 s of invulnerability");
		Check(brain.Offer(HitSourceId.Lava(), new MtbIncomingHit { Damage = 8, Flags = HitBridgeNative.HiEnvironment }, 1, 8, 200, 5), "the lava keeps its own rule (row 19: no shared window)");
		brain.DiscardCandidates();
		Check(brain.Offer(HitSourceId.Npc(42), shieldOnly, 1, 8, 161, 5), "after 1 s the next enemy's hit registers again");
		// a shield-only hit the engine dropped (no Guard shield by then): Shielded, given back, no window
		var b2 = new HitTickBrain(8) { ProtectsAllSources = true, NpcHitInvulnerabilityFrames = 120 };
		b2.Offer(HitSourceId.Npc(1), shieldOnly, 1, 8, 10, 5);
		b2.Flush(10, Queue, default);
		var f2 = b2.Resolve(new MtbHitStats { Queued = 1, Shielded = 1 }, 11);
		Check(f2 == HitTickBrain.Fate.Shielded && !b2.IsNpcSpent(1) && !b2.IsShieldWindow(11) && !b2.IsNpcProtected(11), "a dropped shield-only hit: Shielded, given back, no window");
		Check(HitBridgeLogic.ShieldTakesHit(HitBridgeLogic.KindNpc) && HitBridgeLogic.ShieldTakesHit(HitBridgeLogic.KindProjectile) && !HitBridgeLogic.ShieldTakesHit(HitBridgeLogic.KindEnvironment),
			"enemies and projectiles cost the shield; tiles and lava are blocked without a cost");
		b2.Reset();
		Check(!b2.IsShieldWindow(12), "a reset clears the shield window");
	}

	// ---- row 115: the explosion is local and cosmetic
	static void Ko()
	{
		Check(KoEffectPolicy.ShouldSpawn(false, 48, false) && KoEffectPolicy.ShouldSpawn(false, 49, false), "single player: as before, with any DLL that has the export");
		Check(!KoEffectPolicy.ShouldSpawn(true, 48, false), "networked with a DLL before v2.49: never (its explosion drew Melee's RNG)");
		Check(KoEffectPolicy.ShouldSpawn(true, 49, false), "networked with v2.49: spawned locally (isolated: it cannot change the match)");
		Check(!KoEffectPolicy.ShouldSpawn(false, 49, true) && !KoEffectPolicy.ShouldSpawn(true, 49, true), "never twice for one KO");
		var once = new KoEffectPolicy.Once();
		Check(once.TryClaim(1, 3, 500) && !once.TryClaim(1, 3, 500) && once.TryClaim(1, 4, 900) && once.TryClaim(2, 3, 500), "one explosion per replicated KO (slot, life, frame)");
	}
}
