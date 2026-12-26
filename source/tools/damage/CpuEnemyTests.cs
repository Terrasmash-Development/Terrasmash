// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using static MeleeTerraria.Common.Combat.InteractionPolicy;

// cpu-enemies phase 1: the policy matrices. OFF (no capture, explicit false, or not Terrasmash) reproduces today's D11 verdicts.
// ON allows combat hits for a declared CPU and still rejects targeting, heals, loot, grabs, citizens and unknown origins.
// This suite checks the pure rules (InteractionPolicy, CpuEnemyPolicy, ContactFeedback's confirm, HumanBalance). That the REAL hit bridge, with
// the option off, does exactly what it did before (calls, parameters, order, draws) is the cpubridge suite's job: it compiles HitBridge.cs and
// HitBridgeDummies.cs as they ship and compares their journal with the base's. Suite cpuenemies-new. The cpuenemies-* controls must FAIL.
static class CpuEnemyTests
{
	static int checks, failed;

	static void Check(bool ok, string name)
	{
		checks++;
		if (!ok) { failed++; Console.WriteLine("FAIL " + name); }
	}

	static bool HitOut(Operation op)
		=> op == Operation.Strike || op == Operation.Item || op == Operation.Contact || op == Operation.Projectile || op == Operation.Status;

	static bool HitIn(Operation op)
		=> op == Operation.Contact || op == Operation.Projectile || op == Operation.Status;

	static bool OldFighter(Role role) => role == Role.Human;

	static bool OldIncoming(Origin origin, Role role) => origin == Origin.Environment || role == Role.Human;

	static int Main()
	{
		CpuEnemySession.Clear();
		OffMatrix();
		Session();
		OnHits();
		Items();
		Citizens();
		Notice();
		Gates();
		Confirm();
		Balance();
		CpuEnemySession.Clear();
		ContactFeedback.StrikeConfirm = null;
		Console.WriteLine($"CPUENEMIES TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static void OffMatrix()
	{
		Check((int)Reason.Human == 0 && (int)Reason.Environment == 1 && (int)Reason.CpuAndNpc == 2
			&& (int)Reason.TerrariaNotEnvironment == 3 && (int)Reason.UnknownOrigin == 4
			&& (int)Reason.UnknownRole == 5 && (int)Reason.CpuCombat == 6 && ReasonCount == 7,
			"old reason ordinals stay, CpuCombat is last");
		Check(!CpuEnemySession.Open && !CpuEnemySession.Captured, "absent capture is off");
		var none = default(CpuEnemyPermissions);
		Check(!none.Combat && !none.Target && !none.Balance && !none.Heal && !none.Loot, "default permissions are empty");
		foreach (Role role in Enum.GetValues<Role>())
		{
			Check(MayBreakWorld(role) == (role == Role.Human), "world cutting stays human-only: " + role);
			foreach (Operation op in Enum.GetValues<Operation>())
			{
				Verdict bare = FighterAndNpc(role, op);
				Verdict empty = FighterAndNpc(role, op, none);
				bool want = OldFighter(role);
				Check(bare.Allowed == want && empty.Allowed == want, "off fighter " + role + " " + op);
				if (role == Role.Cpu)
					Check(bare.Reason == Reason.CpuAndNpc && empty.Reason == Reason.CpuAndNpc, "off cpu reason " + op);
				if (role == Role.Human)
					Check(bare.Reason == Reason.Human, "off human reason " + op);
				foreach (Origin origin in Enum.GetValues<Origin>())
				{
					Verdict on = TerrariaOnFighter(origin, role, op);
					Verdict onEmpty = TerrariaOnFighter(origin, role, op, none);
					bool incoming = OldIncoming(origin, role);
					Check(on.Allowed == incoming && onEmpty.Allowed == incoming, "off incoming " + origin + " " + role + " " + op);
				}
			}
		}
		Check(Describe(Reason.CpuAndNpc).Contains("never interact"), "off rejection text stays");
	}

	static void Session()
	{
		CpuEnemySession.Clear();
		Check(!CpuEnemySession.ForRole(Role.Cpu).AllowsFighterNpc(Operation.Strike), "cleared session does not let a CPU strike");
		CpuEnemySession.Capture(false, true);
		Check(!CpuEnemySession.Open && !CpuEnemySession.ForRole(Role.Cpu).Combat, "explicit false stays closed in Terrasmash");
		CpuEnemySession.Capture(true, false);
		Check(!CpuEnemySession.Open && !CpuEnemySession.ForRole(Role.Cpu).AllowsFighterNpc(Operation.Contact), "on outside Terrasmash stays closed");
		CpuEnemySession.Capture(true, true);
		CpuEnemyPermissions cpu = CpuEnemySession.ForRole(Role.Cpu);
		Check(CpuEnemySession.Open && cpu.Combat && cpu.Balance && !cpu.Target && !cpu.Heal && !cpu.Loot, "open session: combat and balance, not target, heal or loot");
		Check(!CpuEnemySession.ForRole(Role.Human).Combat && !CpuEnemySession.ForRole(Role.Human).Balance, "a human takes nothing from this option");
		Check(!CpuEnemySession.ForRole(Role.Unknown).Combat, "an unknown role takes nothing from this option");
		CpuEnemySession.Capture(false, true);
		Check(!CpuEnemySession.Open, "a later explicit false closes a session that was open");
		CpuEnemySession.Clear();
		Check(!CpuEnemySession.Open && !CpuEnemySession.Terrasmash, "clear forgets the capture");
	}

	static void OnHits()
	{
		var combat = new CpuEnemyPermissions(combat: true, target: false, balance: true, heal: false, loot: false);
		var targetOnly = new CpuEnemyPermissions(combat: false, target: true, balance: false, heal: false, loot: false);
		foreach (Operation op in Enum.GetValues<Operation>())
		{
			Verdict cpu = FighterAndNpc(Role.Cpu, op, combat);
			Check(cpu.Allowed == HitOut(op), "on cpu fighter op " + op);
			if (HitOut(op))
				Check(cpu.Reason == Reason.CpuCombat, "on cpu fighter reason " + op);
			else
				Check(cpu.Reason == Reason.CpuAndNpc, "on cpu fighter still rejected " + op);
			Check(FighterAndNpc(Role.Human, op, combat).Allowed && FighterAndNpc(Role.Human, op, combat).Reason == Reason.Human, "human verdict unchanged with the permission " + op);
			Check(!FighterAndNpc(Role.Unknown, op, combat).Allowed && FighterAndNpc(Role.Unknown, op, combat).Reason == Reason.UnknownRole, "unknown role stays rejected " + op);
			Check(targetOnly.AllowsFighterNpc(op) == (op == Operation.Target || op == Operation.Aim), "target permission is not combat " + op);
			foreach (Origin origin in Enum.GetValues<Origin>())
			{
				bool want = origin == Origin.Environment || (origin == Origin.Npc && HitIn(op));
				Verdict got = TerrariaOnFighter(origin, Role.Cpu, op, combat);
				Check(got.Allowed == want, "on incoming " + origin + " " + op);
				if (origin == Origin.Terrarian)
					Check(!got.Allowed && got.Reason == Reason.TerrariaNotEnvironment, "a Terrarian still does not hit a CPU " + op);
				if (origin == Origin.Unknown)
					Check(!got.Allowed && got.Reason == Reason.UnknownOrigin, "an unknown origin still does not hit a CPU " + op);
				if (origin == Origin.Environment)
					Check(got.Reason == Reason.Environment, "environment reason unchanged " + op);
			}
		}
		Check(!combat.AllowsFighterNpc(Operation.Grab) && !combat.AllowsFighterNpc(Operation.Inhale)
			&& !combat.AllowsFighterNpc(Operation.Reflect) && !combat.AllowsFighterNpc(Operation.Bodyblock)
			&& !combat.AllowsFighterNpc(Operation.Heal) && !combat.AllowsFighterNpc(Operation.Loot)
			&& !combat.AllowsFighterNpc(Operation.Target) && !combat.AllowsFighterNpc(Operation.Aim),
			"grabs, reflect, heal, loot and targeting stay closed");
		Check(combat.Balance && !targetOnly.Balance, "balance is its own flag");
	}

	static void Items()
	{
		var items = new ItemProvenance();
		object session = new object();
		var combat = new CpuEnemyPermissions(true, false, true, false, false);
		void See(int slot, Role role, bool complete = true)
		{
			items.Begin(session, 1);
			items.Observe(7, 48, slot, role);
			items.EndObserve(complete);
		}
		bool Off(int slot, Role role) => items.MayStrikeNpc(7, slot, role, true).Allowed;
		bool On(int slot, Role role) => items.MayStrikeNpc(7, slot, role, true, combat).Allowed;
		See(1, Role.Cpu);
		Check(!Off(1, Role.Cpu), "off: a CPU article cannot strike");
		Check(On(1, Role.Cpu), "on: the CPU's own article can strike");
		Check(Off(0, Role.Human) && On(0, Role.Human), "a current human capsule still strikes, off and on");
		See(0, Role.Human);
		See(-1, Role.Unknown);
		Check(Off(-1, Role.Unknown) && On(-1, Role.Unknown), "a released human article stays a human's, off and on");
		See(1, Role.Cpu);
		See(-1, Role.Unknown);
		Check(items.TryLastOwner(7, out int last, out Role lastRole) && last == 1 && lastRole == Role.Cpu,
			"a released CPU article keeps its last owner");
		Check(!Off(-1, Role.Unknown), "off: a released CPU article stays blocked");
		Check(On(-1, Role.Unknown), "on: a released CPU article uses the last owner's combat permission");
		CpuEnemySession.Capture(true, true);
		Check(CpuEnemyPolicy.PermissionForLastOwner(true, 1, Role.Cpu, Role.Cpu).AllowsFighterNpc(Operation.Item),
			"the host can resolve that owner's permission while the session is open");
		Check(!CpuEnemyPolicy.PermissionForLastOwner(true, 1, Role.Cpu, Role.Human).AllowsFighterNpc(Operation.Item),
			"a slot that no longer has that role does not lend its permission");
		Check(!CpuEnemyPolicy.PermissionForLastOwner(false, 1, Role.Cpu, Role.Cpu).AllowsFighterNpc(Operation.Item),
			"a closed session does not resolve a CPU article");
		CpuEnemySession.Clear();
		items.Begin(session, 1);
		items.EndObserve(false);
		Check(!items.TryLastOwner(7, out _, out _), "a gap does not keep a usable owner");
		Check(!Off(-1, Role.Unknown) && !On(-1, Role.Unknown), "an unread ownerless article stays blocked, off and on");
		Verdict closedGap = items.MayStrikeNpc(7, -1, Role.Unknown, true);
		Verdict openGap = items.MayStrikeNpc(7, -1, Role.Unknown, true, combat);
		Check(!closedGap.Allowed && closedGap.Reason == Reason.CpuAndNpc,
			"off: a CPU article with a read gap is still rejected as CPU-and-enemy");
		Check(!openGap.Allowed && openGap.Reason == Reason.UnknownOrigin,
			"on: a caller that already holds an open permission still refuses a gap");
	}

	static void Citizens()
	{
		Check(!CpuEnemyPolicy.NotACombatTarget(false, false, false, false, false, false, false, false), "a normal enemy is a combat target");
		Check(CpuEnemyPolicy.NotACombatTarget(true, false, false, false, false, false, false, false), "friendly excluded");
		Check(CpuEnemyPolicy.NotACombatTarget(false, true, false, false, false, false, false, false), "does not take damage excluded");
		Check(CpuEnemyPolicy.NotACombatTarget(false, false, true, false, false, false, false, false), "immortal excluded");
		Check(CpuEnemyPolicy.NotACombatTarget(false, false, false, true, false, false, false, false), "town NPC excluded");
		Check(CpuEnemyPolicy.NotACombatTarget(false, false, false, false, true, false, false, false), "acts like town excluded");
		Check(CpuEnemyPolicy.NotACombatTarget(false, false, false, false, false, true, false, false), "town pet excluded");
		Check(CpuEnemyPolicy.NotACombatTarget(false, false, false, false, false, false, true, false), "town slime excluded");
		Check(CpuEnemyPolicy.NotACombatTarget(false, false, false, false, false, false, false, true), "town child excluded");
	}

	static void Notice()
	{
		Check(CpuEnemyPolicy.RestartNotice(true, false, false) == null, "no session: changing the option says nothing");
		Check(CpuEnemyPolicy.RestartNotice(true, true, true) == null, "live matches the capture: no notice");
		Check(CpuEnemyPolicy.RestartNotice(false, false, true) == null, "both off: no notice");
		string on = CpuEnemyPolicy.RestartNotice(true, false, true);
		string off = CpuEnemyPolicy.RestartNotice(false, true, true);
		Check(on == CpuEnemyPolicy.PendingRestart && off == CpuEnemyPolicy.PendingRestart && on != null,
			"a mid-session change waits for the next Terrasmash start");
	}

	static EngineSession World()
	{
		var s = new EngineSession();
		s.Live[1] = true;
		s.Dummy[1] = true;
		s.Live[2] = true;
		s.Human[2] = true;
		return s;
	}

	// The small decisions the real bridge asks (CpuEnemyPolicy): a strike needs the combat flag; grabs and detection never follow it.
	static void Gates()
	{
		Check(!CpuEnemyPolicy.MayGrab(false) && !CpuEnemyPolicy.MayDetectCapsule(false), "grab and detection stay shut for a CPU");
		Check(CpuEnemyPolicy.MayGrab(true) && CpuEnemyPolicy.MayDetectCapsule(true), "a human's grab and detection are the old rule's");
		Check(CpuEnemyPolicy.MayDeal(false, true) && !CpuEnemyPolicy.MayDeal(false, false) && CpuEnemyPolicy.MayDeal(true, false), "a strike needs the combat flag, or a human");
		Check(!CpuEnemyPolicy.BodyMeets(false, false) && CpuEnemyPolicy.BodyMeets(false, true) && CpuEnemyPolicy.BodyMeets(true, false),
			"incoming body needs the combat flag, or a human");
	}

	// ContactFeedback: who may confirm a strike to the engine, and the contact-slot mask the bridge sends.
	static void Confirm()
	{
		EngineSession s = World();
		uint human = ContactFeedback.HumanMask(s);
		Check(!ContactFeedback.MayDetect(HitBridgeNative.OwnerFighter, 1, HitBridgeNative.HbFighters | HitBridgeNative.HbInert, human, true),
			"detection does not follow the combat confirm");
		Check(ContactFeedback.MayConfirm(HitBridgeNative.OwnerFighter, 1, HitBridgeNative.HbFighters, human, true),
			"a combat CPU confirms a strike the human mask would refuse");
		Check(!ContactFeedback.MayConfirm(HitBridgeNative.OwnerFighter, 1, HitBridgeNative.HbFighters, human, false),
			"without the combat flag the CPU confirms nothing");
		Check(!ContactFeedback.MayConfirm(HitBridgeNative.OwnerItem, 1, HitBridgeNative.HbFighters, human | 2u, true),
			"an item capsule is still not a contact confirm");
		ContactFeedback.StrikeConfirm = null;
		Check(ContactFeedback.ConfirmMask(s) == human, "no hook: the mask is the human one");
		ContactFeedback.StrikeConfirm = (session, slot) => CpuEnemySession.ForRole(RoleAt(session, slot)).AllowsFighterNpc(Operation.Strike);
		CpuEnemySession.Clear();
		Check(ContactFeedback.ConfirmMask(s) == human, "a closed session adds no slot to the mask");
		CpuEnemySession.Capture(true, true);
		Check(ContactFeedback.ConfirmMask(s) == (human | 2u), "an open session adds the CPU (slot 1) and nobody else");
		var strike = ContactFeedback.StrikeConfirm;
		ContactFeedback.StrikeConfirm = null;
		ContactFeedback.DuelSlot = (_, slot) => slot == 1;
		Check(ContactFeedback.ConfirmMask(s) == (human | 2u) && !ContactFeedback.CombatSlot(s, 1), "PvP: the CPU's shield records hits, with no permission against enemies");
		ContactFeedback.DuelSlot = (_, _) => false;
		Check(ContactFeedback.ConfirmMask(s) == human, "no PvP: the human mask");
		ContactFeedback.DuelSlot = null;
		ContactFeedback.StrikeConfirm = strike;
		CpuEnemySession.Clear();
		ContactFeedback.StrikeConfirm = null;
	}

	// HumanBalance: the PvE curve is a human's, an authorized CPU's, or a released article whose provenance already resolved it.
	static void Balance()
	{
		EngineSession s = World();
		Check(HumanBalance.Pve(s, 0, false) && HumanBalance.Pve(s, 2, false), "a human keeps the curve, with or without the flag");
		Check(!HumanBalance.Pve(s, 1, false), "a CPU without the permission has the plain curve");
		Check(HumanBalance.Pve(s, 1, true), "a CPU with the permission has the human curve");
		Check(!HumanBalance.Pve(null, 1, true), "no session: no curve");
		Check(HumanBalance.Pve(s, -1, true) && !HumanBalance.Pve(s, -1, false), "an ownerless article takes the curve only when the caller resolved it");
	}

	static Role RoleAt(EngineSession s, int slot)
		=> slot == 0 ? Role.Human : s == null ? Role.Unknown : RoleOf(slot, s.HasOther(slot), s.IsHuman(slot), s.IsDummy(slot));
}
