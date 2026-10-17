// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;

static class IncomingTests
{
    static int checks, failed;
    static void Check(bool ok, string name) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }
    static int Main(string[] args)
    {
        if (args.Length == 2) return ProbeShield(args[0], args[1]);
        foreach (bool shared in new[] { false, true })
        foreach (var source in new[] { HitSourceId.Npc(0), HitSourceId.Projectile(0, 1, 1), HitSourceId.Tiles(), HitSourceId.Lava() })
        {
            var brain = new HitTickBrain(8) { ProtectsAllSources = shared, NpcHitInvulnerabilityFrames = 120 };
            var hit = new MtbIncomingHit { Damage = 10 };
            Check(brain.Offer(source, hit, 1, 10, 10, 5), "first hit offered " + source);
            int calls = 0;
            int Apply(ref MtbIncomingHit h) { calls++; return 0; }
            Check(brain.Flush(10, Apply, default).Queued && calls == 1, "one queued");
            Check(brain.Resolve(new MtbHitStats { Applied = 1 }, 11) == HitTickBrain.Fate.Applied, "applied receipt");
            bool protects = source.Kind != HitBridgeLogic.KindEnvironment || (shared && source.Index == 0);
            Check(brain.IsNpcProtected(11) == protects, "row 19 starts window only for non-lava sources");
            Check(brain.Offer(HitSourceId.Lava(), hit, 1, 10, 20, 5), "row 19 lava ignores shared window");
            Check(brain.Offer(HitSourceId.Tiles(), hit, 1, 10, 20, 5) == !(shared && protects), "row 19 spikes respect shared window");
            Check(brain.IsNpcProtected(130) == protects && !brain.IsNpcProtected(131), "120 frame boundary");
            brain.Reset(); Check(!brain.IsNpcProtected(12), "reset clears protection");
        }
        // Existing shield arbitration contract: blocked sources remain reusable. This is NOT proof of row 18 shield damage.
        var b = new HitTickBrain(40);
        var h = new MtbIncomingHit { Damage = 5 };
        for (int i = 0; i < 40; i++) b.Offer(HitSourceId.Npc(i), h, 1, 5, 1, 5);
        int queued = 0;
        int Queue(ref MtbIncomingHit hit) { queued++; return 0; }
        Check(b.Flush(1, Queue, default).Queued && queued == 1, "swarm queues only one hit");
        Check(b.Resolve(new MtbHitStats { Shielded = 1 }, 2) == HitTickBrain.Fate.Shielded, "shield receipt");
        for (int i = 0; i < 40; i++) Check(!b.IsNpcSpent(i), "shield leaves source unspent " + i);
        Console.WriteLine($"INCOMING TESTS {checks - failed}/{checks}, failures {failed}");
        return failed == 0 ? 0 : 1;
    }

    // Run only against a PRIVATE copy. Demonstrates the native prerequisite for row 18; no game process.
    static int ProbeShield(string dll, string files)
    {
        if (!MeleeCore.TryLoad(dll, out var why)) throw new Exception(why);
        MeleeCore.SetVerbose(0);
        if (MeleeCore.Reset() < 0 || MeleeCore.Handshake(2) < 0 || MeleeCore.Init(files) < 0) throw new Exception(MeleeCore.LastError());
        HitBridgeNative.TryBind();
        var cells = new TileCell[100, 30];
        for (int x = 0; x < 100; x++) for (int y = 24; y < 30; y++) cells[x, y] = TileCell.Solid;
        var mesh = TileCollision.Build(cells, 1000, 300, 1050 * 16, 324 * 16, out _);
        (float health, int action, uint shielded, float percent) Trial(bool hit)
        {
            MeleeCore.LoadCollision(mesh); MeleeCore.SetSlot(0, 8, 0, 20, 1); MeleeCore.CreateFighters();
            var pads = new MtbPad[1];
            for (int i = 0; i < 240; i++) MeleeCore.StepPads(pads, 1);
            pads[0] = new MtbPad { Buttons = 0x40, TriggerL = 1 };
            for (int i = 0; i < 20; i++) MeleeCore.StepPads(pads, 1);
            MeleeCore.ReadState(out var st); HitBridgeNative.ReadStats(out var before);
            Check(ShieldRule.IsRaised(st.Exists != 0, st.FighterKind, st.ActionState, st.ShieldHealth), "probe shield is raised");
            if (hit)
            {
                // No kind flags uses the native legacy whole-shield test, eliminating geometry as an explanation.
                var request = new MtbIncomingHit { ApplyFrame = st.Frame, Damage = 10, KbAngle = 361, KbGrowth = 100,
                    BaseKb = 20, HurtHeight = -1, SourceKind = 1, SrcX = st.PosX + 10, SrcY = st.PosY + 8 };
                Check(HitBridgeNative.ApplyHit(ref request) == 0, "probe hit queued");
            }
            for (int i = 0; i < 3; i++) MeleeCore.StepPads(pads, 1);
            MeleeCore.ReadState(out st); HitBridgeNative.ReadStats(out var after);
            return (st.ShieldHealth, st.ActionState, after.Shielded - before.Shielded, st.Percent);
        }
        var baseline = Trial(false); var blocked = Trial(true);
        Console.WriteLine($"ROW18 native baseline={baseline}; with hit={blocked}");
        Check(blocked.shielded == 1 && blocked.percent == baseline.percent, "native confirms one shield block");
        Check(blocked.health < baseline.health && blocked.action == 181, "ROW18 REQUIRED shield damage and shieldstun (expected failure on current DLL)");
        Console.WriteLine($"SHIELD PREREQUISITE TESTS {checks - failed}/{checks}, failures {failed}");
        return failed == 0 ? 0 : 1;
    }
}
