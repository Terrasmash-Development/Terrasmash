// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// br-worms-loot (user, 2026-10-15 ~22:10: "deberas y bastante importante, que los enemigos no dejen loot ni tampoco se spawneen
	/// NPCs como el que sale del rey slime"): what a death during a Boss Rush may do to the world. Terraria-free; the hooks are in
	/// BossRushLootGuards (GlobalNPC / GlobalItem) and read these rules, so the tests judge the very predicates the game runs.
	///
	/// The root, from the decompile (product-builds/ans-grab/decomp/out_NPC_all.txt): NPC.NPCLoot (:83513) is the one place a death turns
	/// into effects. In order it runs CountKillForAchievements, the bestiary kill, CountKillForBannersAndDropThem (a kill counter, an
	/// announcement and a banner ITEM at the multiple: :83522-83530, :84485-84533), THEN asks NPCLoader.PreKill (:83531-83533, the
	/// return), and after it DoDeathEvents_BeforeLoot, NPCLoot_DropItems (the drop rules: bags, trophies, masks, relics, weapons,
	/// coins' base), NPCLoader.OnKill, DoDeathEvents (:83920: the downed flags, the meteor after the Eater / Brain, Hardmode from the
	/// Wall of Flesh, the Lunar Events after the Cultist, the Nerdy Slime that King Slime's first death spawns at :84158-84159,
	/// ViolentlySpawnNerdySlime :84278, boss potions and hearts, the "defeated" text), then the money and the hearts. The Nerdy Slime the
	/// user saw coming out of King Slime is exactly that: a town slime created at the dead King Slime's position when
	/// NPC.unlockedSlimeBlueSpawn was still false. checkDead (:82859-82891) skips NPCLoot altogether, PreKill included, when a
	/// ModNPC's SpecialOnKill returns true.
	/// A PreKill that returns false stops everything AFTER it but not the achievements, the bestiary and the banner before it (round 3,
	/// review finding 1), so during a run the death is cut off at NPCLoot itself (BossRushLootSystem: the detour calls NPCLoader.PreKill and
	/// nothing else); the run reports the kill from PreKill (NoteKill) instead of from OnKill, which a skipped NPCLoot never reaches, and
	/// checkDead's detour reports a death that never reached PreKill. Outside a run (or off single player) every predicate here is false:
	/// normal play is untouched.
	/// </summary>
	public static class RunSideEffects
	{
		/// <summary>The death is cut off at NPCLoot (and PreKill returns false): no achievements, bestiary kill, banner tally or banner item, no loot, no death events, no flags, no spawns, no mod OnKill, for ANY NPC that dies while the run is on (the scope the user asked for).</summary>
		public static bool SuppressesKill(bool running) => running;

		/// <summary>checkDead returns at once unless the NPC is active, has no life left, and is not a segment linked to another NPC (ans-grab :82859-82861).</summary>
		public static bool IsDying(bool active, int life, int realLife, int whoAmI) => active && life <= 0 && !(realLife >= 0 && realLife != whoAmI);

		/// <summary>
		/// After checkDead: the death is reported to the run when the gate is open, the NPC was dying and is gone (a boss whose CheckDead kept it
		/// alive for a phase change is not). A ModNPC whose SpecialOnKill returns true skips NPCLoot and PreKill (:82859-82891); this still counts it.
		/// </summary>
		public static bool ReportsAfterCheckDead(bool gateOpen, bool wasDying, bool stillActive) => gateOpen && wasDying && !stillActive;

		/// <summary>
		/// The Item.NewItem net: an item born from an NPC's loot or death (EntitySource_Loot / EntitySource_Death of an NPC) during a run is
		/// cancelled, whoever spawned it (this mod's heart policy, another mod's OnKill that ran before our PreKill, the banner drop).
		/// A player's death drops, a thrown item and a fisher's catch have other sources and stay.
		/// </summary>
		public static bool CancelsItem(bool running, bool lootOrDeathSource, bool sourceEntityIsNpc) => running && lootOrDeathSource && sourceEntityIsNpc;

		/// <summary>A town NPC (or town slime / pet) that appears while the run is on is removed at once: nothing in a run may move anybody in.</summary>
		public static bool CancelsTownSpawn(bool running, bool townLike) => running && townLike;

		/// <summary>The mod's own heart policy (MeleeHeartDropSystem.Consider) rolls nothing while the run is on.</summary>
		public static bool SuppressesHeartPolicy(bool running) => running;

		/// <summary>
		/// The leftovers of a finished stage: an active hostile NPC of one of the stage's family types (cores, parts, minions) near the
		/// arena that the director did not adopt and so never despawned. <paramref name="distancePx"/>: from the anchor.
		/// </summary>
		public static bool IsLeftover(bool active, bool friendlyOrTown, bool inFamily, bool adopted, float distancePx)
			=> active && !friendlyOrTown && inFamily && !adopted && distancePx <= LeftoverRadiusPx;

		/// <summary>How far from the anchor a leftover is swept (px): the whole blast-zone box and the floor around it.</summary>
		public const float LeftoverRadiusPx = 6000f;
	}

	/// <summary>
	/// The belt and braces to "does not set the world's progression flags": a ledger of named flags (Terraria's downed* /
	/// unlocked*Spawn / hardMode and the like, filled by the host), taken when the run begins; whatever differs later is put back
	/// exactly and reported. PreKill already stops every vanilla death event; this catches a mod that sets a flag from somewhere
	/// else (an AI, a projectile) when the flag is one the host can see. Mod-private flags (Calamity's DownedBossSystem) are not in
	/// it: only PreKill protects those.
	/// </summary>
	public sealed class ProgressLedger
	{
		private readonly Dictionary<string, bool> _before = new();
		private readonly List<string> _order = new();

		public int Count => _before.Count;

		public void Clear() { _before.Clear(); _order.Clear(); }

		public void Snapshot(IEnumerable<(string Name, bool Value)> flags)
		{
			Clear();
			if (flags == null)
				return;
			foreach (var (name, value) in flags)
				if (!_before.ContainsKey(name))
				{
					_before[name] = value;
					_order.Add(name);
				}
		}

		/// <summary>
		/// Compares <paramref name="now"/> with the snapshot and calls <paramref name="set"/> for each flag that changed, with the value
		/// it had; returns the names (in snapshot order). Nothing when there is no snapshot.
		/// </summary>
		public List<string> Restore(Func<string, bool> now, Action<string, bool> set)
		{
			var changed = new List<string>();
			if (_before.Count == 0 || now == null || set == null)
				return changed;
			foreach (string name in _order)
			{
				bool was = _before[name];
				if (now(name) != was)
				{
					set(name, was);
					changed.Add(name);
				}
			}
			return changed;
		}
	}
}
