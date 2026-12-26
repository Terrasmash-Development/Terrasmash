// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;

// g53-deerclops-ice-kb: Deerclops' ice spike (961) launches. The rubble (962) and the shadow hand (965) do not.
// Terraria-free. Suite icekb-new (run_private.py). The icekb-* controls put the old rule back in DeerclopsIceLaunch.cs
// and must FAIL here. The hook that stamps a real hit (HitBridge.OnHurtAttempt, HitBridgeDummies.OfferProjectiles)
// is the call site; this checks the decision and the knockback it produces. No game, no DLL.
static class IceKbTests
{
	static int checks, failed;
	static void Check(bool ok, string name) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	const int Rubble = 962, ShadowHand = 965, EyeFire = 101;

	static HitBridgeLogic.HitRequest Flinchless() => new()
	{
		Angle = 361, Growth = 0, BaseKb = 0, SetKb = 0, Flinchless = true, Percent = 9.85f, Kind = HitBridgeLogic.KindProjectile,
	};

	static HitBridgeLogic.HitRequest BossNormal() => new()
	{
		Angle = 361, Growth = 100, BaseKb = 20, SetKb = 0, Flinchless = false, Percent = 12f, Kind = HitBridgeLogic.KindProjectile,
	};

	static bool SameKnockback(in HitBridgeLogic.HitRequest a, in HitBridgeLogic.HitRequest b)
		=> a.Angle == b.Angle && a.Growth == b.Growth && a.BaseKb == b.BaseKb && a.SetKb == b.SetKb
		   && a.Flinchless == b.Flinchless && a.Percent == b.Percent;

	static int Main()
	{
		tables = GeneratedTables.TablesPresent("icekb: the knockback values");
		SpikeLaunches();
		OthersUnchanged();
		Console.WriteLine($"ICEKB TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	// The bug: a small spike is offered with growth 0 and base 0, so Melee knockback is 0. After the stamp the hit
	// carries angle 80, growth 100, base 20, set 0 (the boss contact's growth and base; the angle is the spike's).
	// Weight 100 makes the weight term 1, so the 0% result is the bias 18 plus the base 20.
	static bool tables; // the knockback formula's constants come from the generated table

	static void SpikeLaunches()
	{
		Check(DeerclopsIceLaunch.IsIceSpike(DeerclopsIceLaunch.IceSpike), "961 is the ice spike");
		Check(DeerclopsIceLaunch.IceSpike == 961, "the ice spike is projectile 961");

		var hit = Flinchless();
		float before = KnockbackMath.Knockback(150f, 10f, 100f, hit.BaseKb, hit.Growth, hit.SetKb);
		if (tables) Check(before == 0f, "before the stamp a flinchless spike has knockback 0 at 150% (" + before + ")");

		DeerclopsIceLaunch.Stamp(961, ref hit);
		Check(hit.Angle == 80, "the spike's angle is 80 (up and away), not 361");
		Check(hit.Growth == 100, "the spike's growth is 100, the boss contact's IncomingKnockbackGrowth");
		Check(hit.BaseKb == 20, "the spike's base knockback is 20, the boss contact's IncomingBaseKnockback");
		Check(hit.SetKb == 0, "set knockback stays 0, so the launch grows with percent");
		Check(!hit.Flinchless, "the spike is not marked flinchless");
		Check(hit.Percent == 9.85f, "the stamp does not change the damage percent");

		if (tables)
		{
			float atZero = KnockbackMath.Knockback(0f, 10f, 100f, hit.BaseKb, hit.Growth, hit.SetKb);
			float atHigh = KnockbackMath.Knockback(150f, 10f, 100f, hit.BaseKb, hit.Growth, hit.SetKb);
			Check(atZero > 0f, "at 0% the spike's knockback is greater than 0 (" + atZero + ")");
			Check(Math.Abs(atZero - 38f) < 0.25f, "at 0%, weight 100, damage 10: bias 18 + base 20 = 38 (" + atZero + ")");
			Check(atHigh > atZero, "at 150% the same hit is stronger (" + atHigh + " > " + atZero + ")");
			Check(Math.Abs(atHigh - 164f) < 0.25f, "at 150%, weight 100, damage 10: 164 (" + atHigh + ")");
			Check(atHigh > KnockbackMath.TumbleThreshold, "at 150% it is past the tumble threshold 80");
			Check(KnockbackMath.Hitstun(atHigh) > 0, "hitstun follows that knockback (" + KnockbackMath.Hitstun(atHigh) + " frames)");
		}

		var alreadyNormal = BossNormal();
		float percent = alreadyNormal.Percent;
		DeerclopsIceLaunch.Stamp(961, ref alreadyNormal);
		Check(alreadyNormal.Angle == 80 && alreadyNormal.Growth == 100 && alreadyNormal.BaseKb == 20 && alreadyNormal.SetKb == 0,
			"a spike that had already kept the normal reaction is still rewritten to 80/100/20/0");
		Check(alreadyNormal.Percent == percent, "rewriting a normal spike still keeps its percent");
	}

	static void OthersUnchanged()
	{
		Check(!DeerclopsIceLaunch.IsIceSpike(Rubble), "962, the rubble, is not the ice spike");
		Check(!DeerclopsIceLaunch.IsIceSpike(ShadowHand), "965, the shadow hand, is not the ice spike");
		Check(!DeerclopsIceLaunch.IsIceSpike(EyeFire) && !DeerclopsIceLaunch.IsIceSpike(0) && !DeerclopsIceLaunch.IsIceSpike(-1),
			"another projectile, 0 and -1 are not the ice spike");

		foreach (int type in new[] { Rubble, ShadowHand, EyeFire, 174, 81 })
		{
			var weak = Flinchless();
			var weakBefore = weak;
			DeerclopsIceLaunch.Stamp(type, ref weak);
			Check(SameKnockback(weak, weakBefore), "type " + type + " stays flinchless when it was flinchless");

			var normal = BossNormal();
			var normalBefore = normal;
			DeerclopsIceLaunch.Stamp(type, ref normal);
			Check(SameKnockback(normal, normalBefore), "type " + type + " keeps angle 361, growth 100, base 20 when that was its reaction");
		}
	}
}
