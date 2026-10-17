// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ID;
using MeleeTerraria.Common.Combat;
using C = MeleeTerraria.Common.Combat.NpcDamageNormalization.Category;

class WormTests
{
	static int checks, failures;
	static void Check(bool ok, string name) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL " + name); } }
	static void Reset() { NpcDamageProfile.Reset(); for (int i = 0; i < Terraria.Main.maxNPCs; i++) Terraria.Main.npc[i] = new NPC { whoAmI = i }; }
	static NPC Spawn(int index, int type, int hp) => Terraria.Main.npc[index] = new NPC { whoAmI = index, active = true, type = type, lifeMax = hp };
	static void Link(NPC first, NPC next) { first.ai[0] = next.whoAmI; next.ai[1] = first.whoAmI; }
	static void Notify(NPC npc) => typeof(NpcDamageProfile).GetMethod("OnSpawn")?.Invoke(null, new object[] { npc });
	static int Main()
	{
		Reset();
		NPC root = Spawn(0, 0, 80000); root.boss = true;
		NPC body = Spawn(7, 0, 300); body.realLife = 0;
		NPC untouched = Spawn(6, 0, 300); untouched.realLife = 0;
		NpcDamageProfile.Snapshot(); int key = NpcDamageProfile.VictimKey(body);
		var activation = new HashSet<int> { key };
		Check(key == NpcDamageProfile.VictimKey(root), "shared root at slot zero");
		root.active = false; NpcDamageProfile.Snapshot();
		Check(NpcDamageProfile.VictimKey(body) == key, "dead root identity");
		Check(NpcDamageProfile.LifeMax(body) == 80000, "dead root life budget");
		Check(NpcDamageProfile.Category(body) == C.Boss, "dead root category");
		Check(!activation.Add(NpcDamageProfile.VictimKey(body)), "activation still dedupes after root death");
		root.active = true; root.lifeMax = 45; root.boss = false; Notify(root); NpcDamageProfile.Snapshot();
		Check(NpcDamageProfile.VictimKey(root) != key, "reused root slot new lifetime");
		Check(NpcDamageProfile.VictimKey(body) == key, "old body does not join reused root");
		Check(NpcDamageProfile.LifeMax(body) == 80000, "old budget survives reused root");
		Check(NpcDamageProfile.Category(body) == C.Boss, "old category survives reused root");
		Check(NpcDamageProfile.VictimKey(untouched) == key && NpcDamageProfile.LifeMax(untouched) == 80000,
			"snapshot binds even a segment not struck before root reuse");
		Check(NpcDamageProfile.LifeMax(root) == 45, "new root own budget");
		NPC root2 = Spawn(9, 0, 120000); root2.boss = true; body.realLife = 9;
		Check(NpcDamageProfile.LifeMax(body) == 120000, "explicit realLife change rebinds");
		Check(NpcDamageProfile.VictimKey(body) == NpcDamageProfile.VictimKey(root2), "explicit realLife change key");
		root2.lifeMax = 153000;
		Check(NpcDamageProfile.LifeMax(body) == 153000, "active root scaling update");

		Reset();
		NPC head = Spawn(0, NPCID.EaterofWorldsHead, 100);
		NPC a = Spawn(11, NPCID.EaterofWorldsBody, 150);
		NPC cut = Spawn(5, NPCID.EaterofWorldsBody, 150);
		NPC b = Spawn(19, NPCID.EaterofWorldsBody, 150);
		NPC tail = Spawn(3, NPCID.EaterofWorldsTail, 100);
		Link(head, a); Link(a, cut); Link(cut, b); Link(b, tail);
		NpcDamageProfile.Snapshot(); key = NpcDamageProfile.VictimKey(head);
		Check(NpcDamageProfile.LifeMax(b) == 650, "nonadjacent full chain budget");
		Check(NpcDamageProfile.VictimKey(tail) == key, "tail and head same chain");
		NPC otherHead = Spawn(2, NPCID.EaterofWorldsHead, 200);
		NPC otherTail = Spawn(8, NPCID.EaterofWorldsTail, 300); Link(otherHead, otherTail);
		NpcDamageProfile.Snapshot(); int otherKey = NpcDamageProfile.VictimKey(otherHead);
		Check(otherKey != key, "second Eater distinct key");
		Check(NpcDamageProfile.LifeMax(head) == 650, "second spawn does not inflate first");
		Check(NpcDamageProfile.LifeMax(otherHead) == 500, "second spawn own budget");
		activation = new HashSet<int>();
		Check(activation.Add(key) && activation.Add(otherKey), "AOE can hit both Eaters");
		Check(!activation.Add(NpcDamageProfile.VictimKey(otherTail)), "AOE dedupes second Eater segments");
		cut.active = false; a.type = NPCID.EaterofWorldsTail; a.ai[0] = 0;
		b.type = NPCID.EaterofWorldsHead; b.ai[1] = 0;
		NpcDamageProfile.Snapshot(); int branchKey = NpcDamageProfile.VictimKey(b);
		Check(NpcDamageProfile.VictimKey(head) == key, "original branch stable identity");
		Check(branchKey != key && branchKey != otherKey, "split branch new distinct identity");
		Check(NpcDamageProfile.LifeMax(head) == 250, "original branch partitioned budget");
		Check(NpcDamageProfile.LifeMax(b) == 250, "new branch partitioned budget");
		Check(NpcDamageProfile.LifeMax(otherHead) == 500, "split does not affect another worm");
		activation = new HashSet<int>();
		Check(activation.Add(key) && activation.Add(branchKey), "AOE hits both split worms");
		Check(!activation.Add(NpcDamageProfile.VictimKey(tail)), "new branch tail deduped");
		NpcDamageProfile.Snapshot();
		Check(NpcDamageProfile.VictimKey(b) == branchKey, "split branch stable next snapshot");
		head.active = false; NpcDamageProfile.Snapshot();
		Check(NpcDamageProfile.VictimKey(a) == key, "Eater head death stable key before AI conversion");
		Check(NpcDamageProfile.LifeMax(a) == 250, "Eater head death stable budget");
		a.type = NPCID.EaterofWorldsHead; NpcDamageProfile.Snapshot();
		Check(NpcDamageProfile.VictimKey(a) == key, "Eater body-to-head conversion retains lifetime");
		Check(NpcDamageProfile.Category(a) == C.Boss, "converted Eater remains boss");
		a.active = false; NpcDamageProfile.Snapshot();
		a.active = true; a.lifeMax = 65; Notify(a); NpcDamageProfile.Snapshot();
		Check(NpcDamageProfile.VictimKey(a) != key, "same object respawn new Eater identity");
		Check(NpcDamageProfile.LifeMax(a) == 65, "same object respawn resets Eater budget");
		Check(NpcDamageProfile.LifeMax(b) == 250, "respawn does not inflate surviving branch");
		// A new branch can occupy lower slots than the original head. Slot order must not choose its identity.
		Reset(); head = Spawn(19, NPCID.EaterofWorldsHead, 100);
		a = Spawn(11, NPCID.EaterofWorldsBody, 150); cut = Spawn(5, NPCID.EaterofWorldsBody, 150);
		b = Spawn(2, NPCID.EaterofWorldsBody, 150); tail = Spawn(0, NPCID.EaterofWorldsTail, 100);
		Link(head, a); Link(a, cut); Link(cut, b); Link(b, tail); NpcDamageProfile.Snapshot(); key = NpcDamageProfile.VictimKey(head);
		cut.active = false; a.type = NPCID.EaterofWorldsTail; b.type = NPCID.EaterofWorldsHead;
		NpcDamageProfile.Snapshot();
		Check(NpcDamageProfile.VictimKey(head) == key, "original head keeps key regardless of slot order");
		Check(NpcDamageProfile.VictimKey(b) != key, "lower-slot split head gets new key");
		Check(NpcDamageProfile.LifeMax(head) == 250 && NpcDamageProfile.LifeMax(b) == 250, "reversed split budgets independent");
		Console.WriteLine($"WORM TESTS {checks - failures}/{checks}, failures {failures}");
		return failures == 0 ? 0 : 1;
	}
}
