using MeleeTerraria.Common.Combat;
using Terraria.ID;

// g84: FullMeleeKnockbackWithAnchor defaults on (HitBridgeConfig; BalanceTests and ConfigTests cover that
// value). This suite passes the option off and on explicitly. Off, a stock anchor does not change the hit.
// On, and only while that anchor is the live stock match, an ordinary NPC uses the normal reaction
// (base 20, growth 100, set 0), which scales with percent. The request starts as HitBridge.OnHurtAttempt
// fills it: IncomingAngle 361, IncomingKnockbackGrowth 100, IncomingBaseKnockback 20. ApplyReaction keeps
// those for Normal and rewrites Light to angle 361, growth 100, set 5, base 0.
// Suite anchorkb-new. anchor-kb-smash drops the promotion; anchor-kb-promote ignores the option. Both must FAIL.
static class AnchorKbTests
{
	static int checks, failed;
	static bool tables; // the knockback formula's constants come from the generated table
	static void Check(bool ok, string name) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	const int Angle = 361, Growth = 100, BaseKb = 20;

	static int Main()
	{
		tables = GeneratedTables.TablesPresent("anchorkb: how knockback grows with percent");
		var pillars = PillarEnemies();
		Check(pillars.Count == 22, "the shield fight is the 22 pillar enemies (" + pillars.Count + ")");
		foreach (int type in pillars)
			Ordinary(type, "pillar " + type, pillar: true);
		Ordinary(NPCID.Zombie, "zombie", pillar: false);
		foreach (int tower in new[] { NPCID.LunarTowerSolar, NPCID.LunarTowerVortex, NPCID.LunarTowerNebula, NPCID.LunarTowerStardust })
		{
			Check(NpcEventCreditPolicy.PillarOf(tower) < 0, "tower " + tower + " is not one of the 22");
			Ordinary(tower, "tower " + tower + " as an ordinary enemy", pillar: false);
			Boss(tower);
		}
		ConfiguredNormalScales();
		Console.WriteLine($"ANCHOR KB TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static List<int> PillarEnemies()
	{
		var list = new List<int>();
		for (int type = 0; type <= 700; type++)
			if (NpcEventCreditPolicy.PillarOf(type) > 0) list.Add(type);
		return list;
	}

	// optionEnabled is FullMeleeKnockbackWithAnchor. anchor is the placed stock anchor. OptionActs folds both.
	static bool Acts(bool option, bool anchor, bool stamina = false, bool live = true)
		=> SmashKnockbackPolicy.OptionActs(option, anchor, stamina, SmashKnockbackPolicy.AppliedSmash, live);

	// Ordinary contact: not a boss, not a miniboss, not on the normal-type list. That is the bucket
	// IncomingHitReactions.ForNpc uses for these enemies unless a boss flag says otherwise.
	static void Ordinary(int type, string name, bool pillar)
	{
		bool offOpen = Acts(false, false);
		bool offAnchor = Acts(false, true);
		Check(!offOpen && !offAnchor, name + ": option off does not act with or without the anchor");
		int open = Reaction(offOpen, IncomingKnockbackChoice.Legacy);
		int anchored = Reaction(offAnchor, IncomingKnockbackChoice.Legacy);
		var openHit = Apply(open);
		var anchoredHit = Apply(anchored);
		Check(open == anchored && Same(openHit, anchoredHit), name + ": option off, same knockback with and without the anchor");
		Check(open == (int)HitBridgeLogic.IncomingReaction.Light, name + ": option off, Legacy stays light");
		Check(anchoredHit.Angle == 361 && anchoredHit.Growth == 100 && anchoredHit.SetKb == 5 && anchoredHit.BaseKb == 0 && !anchoredHit.Flinchless,
			pillar ? "pillar enemy stays the light reaction (" + type + ")" : name + ": uses the predetermined light reaction");
		Check(!(anchoredHit.SetKb == 0 && anchoredHit.BaseKb == BaseKb), name + ": option off does not keep the scaling base");

		bool onLive = Acts(true, true);
		Check(onLive, name + ": option on and a live stock anchor acts");
		int promoted = Reaction(onLive, IncomingKnockbackChoice.Legacy);
		var promotedHit = Apply(promoted);
		Check(promoted == (int)HitBridgeLogic.IncomingReaction.Normal, name + ": option on uses the normal reaction");
		Check(promotedHit.Angle == Angle && promotedHit.Growth == Growth && promotedHit.BaseKb == BaseKb && promotedHit.SetKb == 0 && !promotedHit.Flinchless,
			pillar ? "pillar enemy uses the normal reaction (" + type + ")" : name + ": option on keeps base " + BaseKb + " and growth " + Growth);

		foreach (IncomingKnockbackChoice choice in Enum.GetValues<IncomingKnockbackChoice>())
		{
			int away = Reaction(offOpen, choice);
			int here = Reaction(offAnchor, choice);
			Check(away == here && Same(Apply(away), Apply(here)), name + ": choice " + choice + " is the same with and without the anchor when the option is off");
			Check(Reaction(onLive, choice) == (int)HitBridgeLogic.IncomingReaction.Normal, name + ": choice " + choice + " becomes Normal when the option and the anchor are on");
		}
		Check(Reaction(offAnchor, IncomingKnockbackChoice.Light, normalOverride: true) == (int)HitBridgeLogic.IncomingReaction.Normal,
			name + ": the normal-type list still forces the scaling reaction");
		Check(SmashKnockbackPolicy.NpcReaction(true, false, false) == SmashKnockbackPolicy.ReactionLight
			&& SmashKnockbackPolicy.NpcReaction(true, false, true) == SmashKnockbackPolicy.ReactionNormal,
			name + ": NpcReaction promotes only when the option acts");
	}

	static void Boss(int tower)
	{
		int open = IncomingKnockbackPolicy.Npc(true, true, false, false, false, IncomingKnockbackChoice.Legacy, IncomingKnockbackChoice.Legacy, IncomingKnockbackChoice.Legacy);
		int anchored = IncomingKnockbackPolicy.Npc(true, true, false, false, true, IncomingKnockbackChoice.Legacy, IncomingKnockbackChoice.Legacy, IncomingKnockbackChoice.Legacy);
		var hit = Apply(open);
		Check(open == anchored && open == (int)HitBridgeLogic.IncomingReaction.Normal && Same(hit, Apply(anchored)),
			"tower " + tower + " boss reaction is unchanged when the anchor option acts");
		Check(hit.Angle == Angle && hit.Growth == Growth && hit.BaseKb == BaseKb && hit.SetKb == 0 && !hit.Flinchless,
			"tower " + tower + " boss Legacy keeps base " + BaseKb + " and growth " + Growth);
	}

	static void ConfiguredNormalScales()
	{
		bool off = Acts(false, true);
		bool on = Acts(true, true);
		int open = Reaction(false, IncomingKnockbackChoice.Normal);
		int anchoredOff = Reaction(off, IncomingKnockbackChoice.Normal);
		var hit = Apply(anchoredOff);
		Check(!off && open == anchoredOff && open == (int)HitBridgeLogic.IncomingReaction.Normal && Same(hit, Apply(open)),
			"an explicit Normal choice is the same with and without the anchor when the option is off");
		Check(hit.SetKb == 0 && hit.BaseKb == BaseKb && hit.Growth == Growth, "Normal keeps the configured base and growth");
		float atZero = KnockbackMath.Knockback(0f, 10f, 100f, hit.BaseKb, hit.Growth, hit.SetKb);
		float atHigh = KnockbackMath.Knockback(150f, 10f, 100f, hit.BaseKb, hit.Growth, hit.SetKb);
		if (tables) Check(atHigh > atZero, "that reaction still scales with percent (" + atZero + " at 0%, " + atHigh + " at 150%)");
		var light = Apply((int)HitBridgeLogic.IncomingReaction.Light);
		float lightZero = KnockbackMath.Knockback(0f, 10f, 100f, light.BaseKb, light.Growth, light.SetKb);
		float lightHigh = KnockbackMath.Knockback(150f, 10f, 100f, light.BaseKb, light.Growth, light.SetKb);
		if (tables) Check(lightZero == lightHigh && lightHigh < atHigh, "the predetermined light reaction does not grow with percent (" + lightHigh + ")");
		Check(Reaction(on, IncomingKnockbackChoice.Legacy) == open && Same(Apply(Reaction(on, IncomingKnockbackChoice.Legacy)), hit),
			"option on with a live anchor makes Legacy the same normal reaction");
		Check(Acts(true, true, stamina: true) == false, "a stamina anchor is not the stock flag");
		Check(Reaction(Acts(true, true, stamina: true), IncomingKnockbackChoice.Legacy) == (int)HitBridgeLogic.IncomingReaction.Light,
			"option on with a stamina anchor stays the light reaction");
		Check(!Acts(true, false) && Reaction(Acts(true, false), IncomingKnockbackChoice.Legacy) == (int)HitBridgeLogic.IncomingReaction.Light,
			"option on without a live anchor does not promote");
		Check(!Acts(true, true, live: false), "option on in a menu is not live");
		Check(Reaction(false, IncomingKnockbackChoice.Legacy) == Reaction(off, IncomingKnockbackChoice.Legacy),
			"stock and no-anchor Legacy match when the option is off, which is also what a stamina anchor already did");
	}

	static int Reaction(bool smash, IncomingKnockbackChoice choice, bool normalOverride = false)
		=> IncomingKnockbackPolicy.Npc(true, false, false, normalOverride, smash, choice, IncomingKnockbackChoice.Legacy, IncomingKnockbackChoice.Legacy);

	static HitBridgeLogic.HitRequest Apply(int reaction)
	{
		var request = new HitBridgeLogic.HitRequest
		{
			Angle = Angle, Growth = Growth, BaseKb = BaseKb, SetKb = 0, Flinchless = false, Percent = 12f, Kind = HitBridgeLogic.KindNpc,
		};
		HitBridgeLogic.ApplyReaction(ref request, (HitBridgeLogic.IncomingReaction)reaction);
		return request;
	}

	static bool Same(in HitBridgeLogic.HitRequest a, in HitBridgeLogic.HitRequest b)
		=> a.Angle == b.Angle && a.Growth == b.Growth && a.BaseKb == b.BaseKb && a.SetKb == b.SetKb
		   && a.Flinchless == b.Flinchless && a.Percent == b.Percent;
}
