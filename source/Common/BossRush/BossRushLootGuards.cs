// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Modes;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// br-worms-loot: nothing a Boss Rush kills may leave anything behind in the world (the rules: <see cref="RunSideEffects"/>, the
	/// root cause and the decompile lines are in its summary). While a run is on, the death is cut off at NPC.NPCLoot itself
	/// (<see cref="BossRushLootSystem"/>: only NPCLoader.PreKill is still called) and this GlobalNPC's PreKill returns false, which also
	/// stops the loot and the death events when NPCLoot is reached some other way. The kill itself still counts for the run: PreKill reports it
	/// to the director (the BossRushNpc.OnKill that did it before is never reached by a skipped NPCLoot). A town NPC that appears during a run
	/// is removed. Outside a run both hooks do nothing at all.
	/// </summary>
	public sealed class BossRushLootNpc : GlobalNPC
	{
		public override bool PreKill(NPC npc)
		{
			if (!RunSideEffects.SuppressesKill(BossRushLootGuards.GateOpen))
				return true;
			BossRushSystem.NoteKill(npc);
			BossRushLootGuards.CountSuppressedKill(npc);
			return false;
		}

		public override void OnSpawn(NPC npc, IEntitySource source)
		{
			if (!RunSideEffects.CancelsTownSpawn(BossRushLootGuards.GateOpen, BossRushLootGuards.IsTownLike(npc)))
				return;
			npc.active = false;
			BossRushLootGuards.CountTownSpawn(npc);
		}
	}

	/// <summary>
	/// Round 3 (review findings 1 and 4): <c>NPC.NPCLoot</c> runs achievements, the bestiary kill, the banner tally (a counter, a yellow
	/// announcement and a banner ITEM at the multiple) BEFORE it asks PreKill (ans-grab out_NPC_all.txt:83522-83533), and a ModNPC whose
	/// SpecialOnKill returns true skips NPCLoot, PreKill included (:82859-82891). A PreKill that returns false therefore stops the drops and
	/// the death events but not those, so during a run the death is cut off at NPCLoot itself: nothing of vanilla's pipeline runs, but
	/// <c>NPCLoader.PreKill</c> is still called, so every GlobalNPC.PreKill sees the death (ours reports it to the director; another task's
	/// death detection keeps working; the loop in tModLoader calls every GlobalNPC even after one returned false, and ModNPC.PreKill only when
	/// all returned true, so a mod's own PreKill does not run). <c>checkDead</c> is wrapped to report a death that never reached PreKill.
	/// Outside a run (or off single player) both detours call the original and nothing else.
	/// </summary>
	public sealed class BossRushLootSystem : ModSystem
	{
		public override void Load()
		{
			On_NPC.NPCLoot += NpcLoot;
			On_NPC.checkDead += CheckDead;
		}

		public override void Unload()
		{
			On_NPC.NPCLoot -= NpcLoot;
			On_NPC.checkDead -= CheckDead;
		}

		private static void NpcLoot(On_NPC.orig_NPCLoot orig, NPC self)
		{
			if (!RunSideEffects.SuppressesKill(BossRushLootGuards.GateOpen))
			{
				orig(self);
				return;
			}
			NPCLoader.PreKill(self);   // every GlobalNPC.PreKill runs; ours reports the kill and returns false
		}

		private static void CheckDead(On_NPC.orig_checkDead orig, NPC self)
		{
			bool gate = BossRushLootGuards.GateOpen;
			bool dying = gate && RunSideEffects.IsDying(self.active, self.life, self.realLife, self.whoAmI);
			orig(self);
			if (RunSideEffects.ReportsAfterCheckDead(gate, dying, self.active))
				BossRushSystem.NoteKill(self);   // idempotent: a death that went another way (SpecialOnKill == true) still counts for the run
		}
	}

	/// <summary>
	/// The net under PreKill: an item born from an NPC's loot or death during a run is cancelled (a mod whose OnKill ran before our
	/// PreKill, the heart policy, a banner). Items from a player's death, from throwing or fishing have other sources and stay.
	/// </summary>
	public sealed class BossRushLootItem : GlobalItem
	{
		public override void OnSpawn(Item item, IEntitySource source)
		{
			if (!BossRushLootGuards.GateOpen)
				return;
			Entity entity = source is EntitySource_Loot loot ? loot.Entity : source is EntitySource_Death death ? death.Entity : null;
			if (!RunSideEffects.CancelsItem(true, source is EntitySource_Loot || source is EntitySource_Death, entity is NPC))
				return;
			int type = item.type, stack = item.stack;
			item.TurnToAir();
			item.active = false;
			BossRushLootGuards.CountCancelledItem(type, stack);
		}
	}

	/// <summary>The run's side-effect guards the host drives (Begin / Tick / StageBegins / RunEnds / Reset) and the counters the log reports.</summary>
	internal static class BossRushLootGuards
	{
		/// <summary>
		/// Round 3 (review finding 6): the gate of every guard. SCOPE, on purpose: while a Boss Rush runs (single player only: the director, the
		/// summons and the sweep are single player), EVERY NPC death is cut off at NPCLoot, not only the stage's bosses, parts and minions:
		/// the user asked that "los enemigos no dejen loot ni se spawneen NPCs" and a run pauses the world and cleans the arena, so a death in it is
		/// always the run's. A death the director does not track is not a stage win (EncounterDirector.NoteKill ignores unknown keys).
		/// </summary>
		public static bool GateOpen => BossRushSystem.Running && Main.netMode == NetmodeID.SinglePlayer;

		private static readonly ProgressLedger Ledger = new();
		private static BossStage _stage;
		private static int _suppressedKills, _cancelledItems, _townSpawns, _restored;
		private static long _saidAt = -1000;

		private static (string Name, Func<bool> Get, Action<bool> Set)[] _flags;
		private static Dictionary<string, (Func<bool> Get, Action<bool> Set)> _map;

		private static void Log(string s) => BossRushSystem.Log(s);

		/// <summary>The vanilla world flags a boss death can set (NPC.DoDeathEvents :83920-84160 and the like), read and written by name.</summary>
		private static (string Name, Func<bool> Get, Action<bool> Set)[] Flags() => _flags ??= new (string Name, Func<bool> Get, Action<bool> Set)[]
		{
			("downedSlimeKing", () => NPC.downedSlimeKing, v => NPC.downedSlimeKing = v),
			("downedBoss1", () => NPC.downedBoss1, v => NPC.downedBoss1 = v),
			("downedBoss2", () => NPC.downedBoss2, v => NPC.downedBoss2 = v),
			("downedBoss3", () => NPC.downedBoss3, v => NPC.downedBoss3 = v),
			("downedQueenBee", () => NPC.downedQueenBee, v => NPC.downedQueenBee = v),
			("downedMechBoss1", () => NPC.downedMechBoss1, v => NPC.downedMechBoss1 = v),
			("downedMechBoss2", () => NPC.downedMechBoss2, v => NPC.downedMechBoss2 = v),
			("downedMechBoss3", () => NPC.downedMechBoss3, v => NPC.downedMechBoss3 = v),
			("downedMechBossAny", () => NPC.downedMechBossAny, v => NPC.downedMechBossAny = v),
			("downedPlantBoss", () => NPC.downedPlantBoss, v => NPC.downedPlantBoss = v),
			("downedGolemBoss", () => NPC.downedGolemBoss, v => NPC.downedGolemBoss = v),
			("downedFishron", () => NPC.downedFishron, v => NPC.downedFishron = v),
			("downedAncientCultist", () => NPC.downedAncientCultist, v => NPC.downedAncientCultist = v),
			("downedMoonlord", () => NPC.downedMoonlord, v => NPC.downedMoonlord = v),
			("downedEmpressOfLight", () => NPC.downedEmpressOfLight, v => NPC.downedEmpressOfLight = v),
			("downedQueenSlime", () => NPC.downedQueenSlime, v => NPC.downedQueenSlime = v),
			("downedDeerclops", () => NPC.downedDeerclops, v => NPC.downedDeerclops = v),
			("downedClown", () => NPC.downedClown, v => NPC.downedClown = v),
			("downedGoblins", () => NPC.downedGoblins, v => NPC.downedGoblins = v),
			("downedFrost", () => NPC.downedFrost, v => NPC.downedFrost = v),
			("downedPirates", () => NPC.downedPirates, v => NPC.downedPirates = v),
			("downedMartians", () => NPC.downedMartians, v => NPC.downedMartians = v),
			("downedHalloweenKing", () => NPC.downedHalloweenKing, v => NPC.downedHalloweenKing = v),
			("downedHalloweenTree", () => NPC.downedHalloweenTree, v => NPC.downedHalloweenTree = v),
			("downedChristmasIceQueen", () => NPC.downedChristmasIceQueen, v => NPC.downedChristmasIceQueen = v),
			("downedChristmasSantank", () => NPC.downedChristmasSantank, v => NPC.downedChristmasSantank = v),
			("downedChristmasTree", () => NPC.downedChristmasTree, v => NPC.downedChristmasTree = v),
			("downedTowerSolar", () => NPC.downedTowerSolar, v => NPC.downedTowerSolar = v),
			("downedTowerVortex", () => NPC.downedTowerVortex, v => NPC.downedTowerVortex = v),
			("downedTowerNebula", () => NPC.downedTowerNebula, v => NPC.downedTowerNebula = v),
			("downedTowerStardust", () => NPC.downedTowerStardust, v => NPC.downedTowerStardust = v),
			("TowerActiveSolar", () => NPC.TowerActiveSolar, v => NPC.TowerActiveSolar = v),
			("TowerActiveVortex", () => NPC.TowerActiveVortex, v => NPC.TowerActiveVortex = v),
			("TowerActiveNebula", () => NPC.TowerActiveNebula, v => NPC.TowerActiveNebula = v),
			("TowerActiveStardust", () => NPC.TowerActiveStardust, v => NPC.TowerActiveStardust = v),
			("LunarApocalypseIsUp", () => NPC.LunarApocalypseIsUp, v => NPC.LunarApocalypseIsUp = v),
			("unlockedSlimeBlueSpawn", () => NPC.unlockedSlimeBlueSpawn, v => NPC.unlockedSlimeBlueSpawn = v),
			("unlockedSlimeGreenSpawn", () => NPC.unlockedSlimeGreenSpawn, v => NPC.unlockedSlimeGreenSpawn = v),
			("unlockedSlimeOldSpawn", () => NPC.unlockedSlimeOldSpawn, v => NPC.unlockedSlimeOldSpawn = v),
			("unlockedSlimePurpleSpawn", () => NPC.unlockedSlimePurpleSpawn, v => NPC.unlockedSlimePurpleSpawn = v),
			("unlockedSlimeRainbowSpawn", () => NPC.unlockedSlimeRainbowSpawn, v => NPC.unlockedSlimeRainbowSpawn = v),
			("unlockedSlimeRedSpawn", () => NPC.unlockedSlimeRedSpawn, v => NPC.unlockedSlimeRedSpawn = v),
			("unlockedSlimeYellowSpawn", () => NPC.unlockedSlimeYellowSpawn, v => NPC.unlockedSlimeYellowSpawn = v),
			("unlockedSlimeCopperSpawn", () => NPC.unlockedSlimeCopperSpawn, v => NPC.unlockedSlimeCopperSpawn = v),
			("hardMode", () => Main.hardMode, v => Main.hardMode = v),
			("spawnMeteor", () => WorldGen.spawnMeteor, v => WorldGen.spawnMeteor = v),
		};

		public static bool IsTownLike(NPC npc)
		{
			if (npc == null)
				return false;
			int t = npc.type;
			return npc.townNPC || npc.isLikeATownNPC || Flag(NPCID.Sets.ActsLikeTownNPC, t) || Flag(NPCID.Sets.IsTownPet, t)
			       || Flag(NPCID.Sets.IsTownSlime, t) || Flag(NPCID.Sets.IsTownChild, t);
		}

		private static bool Flag(bool[] set, int type) => (uint)type < (uint)set.Length && set[type];

		/// <summary>BossRushSystem.BeginRun: the world's flags as the run found them.</summary>
		public static void RunBegins()
		{
			_suppressedKills = _cancelledItems = _townSpawns = _restored = 0;
			_stage = null;
			var snapshot = new List<(string, bool)>();
			foreach (var f in Flags())
				snapshot.Add((f.Name, f.Get()));
			Ledger.Snapshot(snapshot);
		}

		/// <summary>Every world tick of a run (PostUpdateNPCs): a flag that changed is put back exactly.</summary>
		public static void Tick()
		{
			if (Ledger.Count == 0)
				return;
			RestoreFlags("during the run");
		}

		private static void RestoreFlags(string when)
		{
			if (_map == null)
			{
				_map = new Dictionary<string, (Func<bool> Get, Action<bool> Set)>();
				foreach (var f in Flags())
					_map[f.Name] = (f.Get, f.Set);
			}
			List<string> changed = Ledger.Restore(n => _map[n].Get(), (n, v) => _map[n].Set(v));
			if (changed.Count > 0)
			{
				_restored += changed.Count;
				Log($"world flags changed {when} and were put back exactly: {string.Join(", ", changed)} (PreKill should have kept them from changing: another mod set them)");
			}
		}

		/// <summary>A new stage begins (BossRushSystem.Execute, StageBegin): the finished one's leftovers go.</summary>
		public static void StageBegins(BossStage next)
		{
			SweepLeftovers(_stage, "the next stage begins");
			_stage = next;
		}

		/// <summary>The run ends (RunEnded): the last stage's leftovers go and the flags are checked once more.</summary>
		public static void RunEnds(string why)
		{
			SweepLeftovers(_stage, "the run ended: " + why);
			if (Ledger.Count > 0)
				RestoreFlags("by the end of the run");
			Log($"run side effects: {_suppressedKills} death(s) without loot or death events, {_cancelledItems} loot item(s) cancelled, {_townSpawns} town NPC spawn(s) removed, {_restored} world flag(s) put back");
			Ledger.Clear();
			_stage = null;
		}

		public static void Reset()
		{
			Ledger.Clear();
			_stage = null;
		}

		/// <summary>
		/// The finished stage's family (cores, parts, minions) that the director never adopted and so never despawned, near the arena:
		/// removed the way vanilla's far despawn does it (active = false: no loot, no kill count).
		/// </summary>
		private static void SweepLeftovers(BossStage stage, string why)
		{
			if (stage == null || Main.netMode != NetmodeID.SinglePlayer || !MeleeModes.AnchorActive)
				return;
			Vector2 origin = MeleeModes.AnchorOriginPx;
			int removed = 0;
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC n = Main.npc[i];
				if (n == null || !n.active)
					continue;
				bool leftover = RunSideEffects.IsLeftover(true, n.friendly || IsTownLike(n), stage.InFamily(n.type), BossRushSystem.Owns(n), Vector2.Distance(n.Center, origin));
				if (!leftover || NPCLoader.SavesAndLoads(n))
					continue;
				n.active = false;
				removed++;
			}
			if (removed > 0)
				Log($"stage {stage.Id}: {removed} leftover NPC(s) of its family removed without loot ({why})");
		}

		public static void CountSuppressedKill(NPC npc)
		{
			_suppressedKills++;
			if (Main.GameUpdateCount - _saidAt >= 30)
			{
				_saidAt = Main.GameUpdateCount;
				Log($"death of {npc.FullName} (type {npc.type}): no loot, no death events, no world flags ({_suppressedKills} so far)");
			}
		}

		public static void CountTownSpawn(NPC npc)
		{
			_townSpawns++;
			Log($"town NPC {npc.FullName} (type {npc.type}) appeared during the run and was removed");
		}

		public static void CountCancelledItem(int type, int stack)
		{
			_cancelledItems++;
			if (Main.GameUpdateCount - _saidAt >= 30)
			{
				_saidAt = Main.GameUpdateCount;
				Log($"loot item {type} x{stack} from an NPC cancelled ({_cancelledItems} so far)");
			}
		}
	}
}
