using System;
using Terraria.ID;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Row 128 (user, 2026-10-15: "Sí que pueda Kirby tragar de eventos"): an enemy Kirby swallows counts for every event exactly as
	/// a kill would, but drops nothing. The pure facts of that credit, read from the decompiled tModLoader 1.4.4.9 (NPC.checkDead,
	/// NPC.NPCLoot -> DoDeathEvents; scripts in product-builds/ans-grab/scripts). The game-bound side is <see cref="NpcEventCredit"/>;
	/// the private tests (tools/damage/SwallowTests.cs, fixtures generated from the decompiled code) exercise this file.
	///
	/// What vanilla runs for a kill and what is done here:
	///   checkDead, after NPCLoot and "active = false": DD2Event.CheckProgress(type), CheckProgressFrostMoon(), CheckProgressPumpkinMoon(),
	///     then the invasion count (GetNPCInvasionGroup == Main.invasionType: invasionSize -= InvasionSlotCount, clamped at 0, the
	///     progress bar, message 78). Called as they are (the first three) or repeated here (the count, only public members): no loot.
	///   NPCLoot -> DoDeathEvents: slime rain's kill count (called as it is), Etherian goblin deaths for the Dark Mage's raise
	///     (DD2Event.AnnounceGoblinDeath), and the Lunar Events' shield bolt (projectile 629 flies to the pillar; its Kill lowers the
	///     shield). Everything else of NPCLoot (items, Defender Medal / Etherian Mana drops, coins, hearts, banners, bestiary, OnKill
	///     hooks, the death sound) is NOT done.
	/// </summary>
	public static class NpcEventCreditPolicy
	{
		/// <summary>Terraria.ID.NetmodeID values (kept as numbers so this file needs no game types besides the NPC ids).</summary>
		public const int NetModeSinglePlayer = 0, NetModeClient = 1, NetModeServer = 2;

		/// <summary>
		/// The server (or the single player) owns event progress: every vanilla path above is guarded by "Main.netMode != 1" or sends
		/// the result to the clients (message 78, 101). A client must never advance it from its own swallow.
		/// </summary>
		public static bool MayAdvanceEvents(int netMode) => netMode != NetModeClient;

		/// <summary>
		/// DoDeathEvents' tower groups: the Lunar pillar (LunarTowerSolar 517, Vortex 422, Nebula 507, Stardust 493) whose shield the death
		/// of this enemy hits, or -1. The lists are the decompiled case labels, not "every creature of the pillar": the Alien Larva (428),
		/// the small Star Cell / Flow Invader / Twinkle (406, 408, 410) and the Milkyway Weaver's body and tail (403, 404) do not hit
		/// the shield; the Crawltipede's body and tail (413, 414) do.
		/// </summary>
		public static int PillarOf(int npcType)
		{
			switch (npcType)
			{
				case NPCID.SolarCrawltipedeHead: case NPCID.SolarCrawltipedeBody: case NPCID.SolarCrawltipedeTail: case NPCID.SolarDrakomire:
				case NPCID.SolarDrakomireRider: case NPCID.SolarSroller: case NPCID.SolarCorite: case NPCID.SolarSolenian: case NPCID.SolarSpearman:
					return NPCID.LunarTowerSolar;
				case NPCID.VortexRifleman: case NPCID.VortexHornetQueen: case NPCID.VortexHornet: case NPCID.VortexSoldier:
					return NPCID.LunarTowerVortex;
				case NPCID.NebulaBrain: case NPCID.NebulaHeadcrab: case NPCID.NebulaBeast: case NPCID.NebulaSoldier:
					return NPCID.LunarTowerNebula;
				case NPCID.StardustWormHead: case NPCID.StardustCellBig: case NPCID.StardustJellyfishBig: case NPCID.StardustSpiderBig: case NPCID.StardustSoldier:
					return NPCID.LunarTowerStardust;
				default:
					return -1;
			}
		}

		/// <summary>DoDeathEvents' Old One's Army case: the Etherian Goblins (T1-T3) leave a "dead goblin spot" the Dark Mage raises from.</summary>
		public static bool LeavesGoblinSpot(int npcType) => npcType >= NPCID.DD2GoblinT1 && npcType <= NPCID.DD2GoblinT3;

		/// <summary>
		/// NPCLoot returns before DoDeathEvents for some statue-spawned enemies (no early-mode loot; the statues' drop rarity roll, or nobody
		/// ever hit it): their death advances none of the DoDeathEvents. <paramref name="roll"/> is asked only when vanilla asks it
		/// (a statue spawn with a rarity), so the random stream is the same.
		/// </summary>
		public static bool DeathEventsRun(bool spawnedFromStatue, bool noEarlymodeLootFromStatue, bool hardMode, float statueDropRarity,
		                                 Func<float> roll, bool anyInteractions)
		{
			if (!spawnedFromStatue)
				return true;
			if (noEarlymodeLootFromStatue && !hardMode)
				return false;
			if (statueDropRarity != -1f && (roll() >= statueDropRarity || !anyInteractions))
				return false;
			return true;
		}

		/// <summary>
		/// checkDead's invasion count: the enemy belongs to the invasion that is on (GetNPCInvasionGroup > 0 and == Main.invasionType; the
		/// Frost Moon -2, the Pumpkin Moon -1 and the Old One's Army -3 groups never match) and is worth at least one slot
		/// (NPCID.Sets.InvasionSlotCount: the Pirate Captain 5, the Martian Saucer core and the Pirate ship 10, the Goblin Summoner 10;
		/// the Shadowflame Apparition and the Tesla Turret 0).
		/// </summary>
		public static bool CountsForInvasion(int group, int invasionType, int slotCount) => group > 0 && group == invasionType && slotCount > 0;

		/// <summary>checkDead: "Main.invasionSize -= slots; if (Main.invasionSize &lt; 0) Main.invasionSize = 0".</summary>
		public static int InvasionSizeAfter(int invasionSize, int slotCount) => Math.Max(0, invasionSize - slotCount);
	}
}
