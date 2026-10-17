// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Reflection;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ID;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Row 128 (user: "Sí que pueda Kirby tragar de eventos"): the enemy Kirby swallows is eaten WITHOUT loot (row 94) but still
	/// counts for every event as a kill would: invasion progress (Goblin Army, Frost Legion, Pirates, Martian Madness), the Frost and
	/// Pumpkin Moon points and waves, the Old One's Army, the Lunar pillars' shields, slime rain. It runs the vanilla code that a
	/// kill runs for those, never NPCLoot (see <see cref="NpcEventCreditPolicy"/> for the list and the decompiled sources), in
	/// vanilla's order: the DoDeathEvents part while the enemy is still alive, then the despawn, then checkDead's progress tail.
	///
	/// Multiplayer: the server (or the single player) owns event progress. On a client nothing here advances an event
	/// (<see cref="NpcEventCreditPolicy.MayAdvanceEvents"/>); on a server the despawn is sent to the clients (vanilla's CheckActive
	/// idiom) and the vanilla paths send their own messages (78, 101, the bolt's projectile sync). Today the swallow itself runs only in
	/// single player (HitBridge.Owns requires it); a future networked swallow must call this on the server for the NPC it owns.
	///
	/// Three of the vanilla steps are private instance methods of NPC (CheckProgressFrostMoon, CheckProgressPumpkinMoon,
	/// DoDeathEvents_AdvanceSlimeRain), bound once by reflection. A tModLoader build that renames them loses only that step and logs it once.
	/// </summary>
	public static class NpcEventCredit
	{
		/// <summary>Which event paths moved because of one swallowed enemy (for the log).</summary>
		[Flags]
		public enum Credit : byte
		{
			None = 0, Invasion = 1, FrostMoon = 2, PumpkinMoon = 4, OldOnesArmy = 8, SlimeRain = 16, PillarBolt = 32, GoblinSpot = 64,
		}

		private static Action<NPC> _frostMoon, _pumpkinMoon;
		private static Action<NPC, Player> _slimeRain;
		private static bool _bound, _warnedUnbound;
		private static string _unbound;
		private static readonly HashSet<string> _failed = new();
		private static readonly Func<float> Roll = () => Main.rand.NextFloat();

		/// <summary>The names of the vanilla methods this tModLoader build does not have (null when all were found); null before the first swallow.</summary>
		public static string Unbound => _unbound;

		/// <summary>
		/// Eats the enemy: the event credit of a kill without its loot, then it is gone (life 0, inactive; a server also tells the clients).
		/// Never throws: a step that fails is logged once and skipped, the swallow goes on (the enemy is removed in every case).
		/// </summary>
		public static Credit Consume(NPC npc, Action<string> log)
		{
			if (!NpcEventCreditPolicy.MayAdvanceEvents(Main.netMode))
			{
				Remove(npc);   // a client: its own view only; the server owns the NPC and the event
				return Credit.None;
			}
			Bind();
			if (_unbound != null && !_warnedUnbound)
			{
				_warnedUnbound = true;
				log?.Invoke($"[swallow] event credit: this tModLoader has no {_unbound}; that part of the credit is skipped");
			}
			Credit done = Credit.None;
			try { done = DeathEvents(npc, log); }   // NPCLoot -> DoDeathEvents, before active = false
			catch (Exception e) { Failed("death events", e, log); }
			Remove(npc);                            // checkDead: active = false
			try { Progress(npc, log, ref done); }   // checkDead's tail
			catch (Exception e) { Failed("progress", e, log); }
			return done;
		}

		/// <summary>Short text of a credit for the log.</summary>
		public static string Describe(Credit c) => c == Credit.None ? "no event" : c.ToString().Replace(", ", "+");

		private static void Bind()
		{
			if (_bound)
				return;
			_bound = true;
			_frostMoon = Open<Action<NPC>>("CheckProgressFrostMoon");
			_pumpkinMoon = Open<Action<NPC>>("CheckProgressPumpkinMoon");
			_slimeRain = Open<Action<NPC, Player>>("DoDeathEvents_AdvanceSlimeRain", typeof(Player));
		}

		/// <summary>An open-instance delegate over a (private) NPC method, or null when this build has no such void method.</summary>
		private static T Open<T>(string name, params Type[] parameters) where T : Delegate
		{
			MethodInfo m = typeof(NPC).GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, parameters, null);
			if (m == null || m.ReturnType != typeof(void))
			{
				_unbound = _unbound == null ? name : _unbound + ", " + name;
				return null;
			}
			return (T)Delegate.CreateDelegate(typeof(T), m);
		}

		/// <summary>NPCLoot -> DoDeathEvents, the parts that are not drops.</summary>
		private static Credit DeathEvents(NPC npc, Action<string> log)
		{
			Credit done = Credit.None;
			int type = npc.type;
			bool noEarlymode = (uint)type < (uint)NPCID.Sets.NoEarlymodeLootWhenSpawnedFromStatue.Length && NPCID.Sets.NoEarlymodeLootWhenSpawnedFromStatue[type];
			float rarity = (uint)type < (uint)NPCID.Sets.StatueSpawnedDropRarity.Length ? NPCID.Sets.StatueSpawnedDropRarity[type] : -1f;
			if (!NpcEventCreditPolicy.DeathEventsRun(npc.SpawnedFromStatue, noEarlymode, Main.hardMode, rarity, Roll, npc.AnyInteractions()))
				return done;

			if (_slimeRain != null)
			{
				int before = Main.slimeRainKillCount;
				Player closest = Main.player[Player.FindClosest(npc.position, npc.width, npc.height)];
				if (Try(() => _slimeRain(npc, closest), "slime rain", log) && Main.slimeRainKillCount != before)
					done |= Credit.SlimeRain;
			}
			if (DD2Event.Ongoing && NpcEventCreditPolicy.LeavesGoblinSpot(type) && Try(() => DD2Event.AnnounceGoblinDeath(npc), "Etherian goblin spot", log))
				done |= Credit.GoblinSpot;
			int tower = NpcEventCreditPolicy.PillarOf(type);
			if (tower >= 0 && ShieldStrength(tower) > 0)
			{
				int pillar = NPC.FindFirstNPC(tower);
				if (pillar >= 0 && Try(() => Projectile.NewProjectile(npc.GetSource_FromAI(), npc.Center.X, npc.Center.Y, 0f, 0f, ProjectileID.TowerDamageBolt, 0, 0f, Main.myPlayer, pillar),
					    "pillar shield bolt", log))
					done |= Credit.PillarBolt;
			}
			return done;
		}

		/// <summary>checkDead after "active = false": the Old One's Army, the Frost and Pumpkin Moon, then the invasion count.</summary>
		private static void Progress(NPC npc, Action<string> log, ref Credit done)
		{
			float points = NPC.totalInvasionPoints;
			if (Try(() => DD2Event.CheckProgress(npc.type), "Old One's Army", log) && NPC.totalInvasionPoints != points)
				done |= Credit.OldOnesArmy;
			points = NPC.totalInvasionPoints;
			if (_frostMoon != null && Try(() => _frostMoon(npc), "Frost Moon", log) && NPC.totalInvasionPoints != points)
				done |= Credit.FrostMoon;
			points = NPC.totalInvasionPoints;
			if (_pumpkinMoon != null && Try(() => _pumpkinMoon(npc), "Pumpkin Moon", log) && NPC.totalInvasionPoints != points)
				done |= Credit.PumpkinMoon;

			int type = npc.type;
			int group = NPC.GetNPCInvasionGroup(type);
			int slots = (uint)type < (uint)NPCID.Sets.InvasionSlotCount.Length ? NPCID.Sets.InvasionSlotCount[type] : 1;
			if (NpcEventCreditPolicy.CountsForInvasion(group, Main.invasionType, slots))
			{
				Main.invasionSize = NpcEventCreditPolicy.InvasionSizeAfter(Main.invasionSize, slots);
				done |= Credit.Invasion;
				if (Main.netMode != NetmodeID.MultiplayerClient)
					Main.ReportInvasionProgress(Main.invasionSizeStart - Main.invasionSize, Main.invasionSizeStart, group + 3, 0);
				if (Main.netMode == NetmodeID.Server)
					NetMessage.SendData(MessageID.InvasionProgressReport, -1, -1, null, Main.invasionProgress, Main.invasionProgressMax, Main.invasionProgressIcon);
			}
		}

		/// <summary>The enemy leaves the world the way NPC.CheckActive despawns it (no NPCLoot): inactive, and a server tells every client.</summary>
		private static void Remove(NPC npc)
		{
			npc.life = 0;
			npc.active = false;
			if (Main.netMode == NetmodeID.Server)
			{
				npc.netSkip = -1;
				NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
			}
		}

		/// <summary>The pillar's shield (NPC.ShieldStrengthTower*) of a pillar NPC type, as DoDeathEvents reads it.</summary>
		private static int ShieldStrength(int tower)
			=> tower == NPCID.LunarTowerSolar ? NPC.ShieldStrengthTowerSolar
			 : tower == NPCID.LunarTowerVortex ? NPC.ShieldStrengthTowerVortex
			 : tower == NPCID.LunarTowerNebula ? NPC.ShieldStrengthTowerNebula
			 : tower == NPCID.LunarTowerStardust ? NPC.ShieldStrengthTowerStardust : 0;

		/// <summary>Runs one vanilla step; an exception is logged once per step and the swallow goes on.</summary>
		private static bool Try(Action step, string what, Action<string> log)
		{
			try
			{
				step();
				return true;
			}
			catch (Exception e)
			{
				Failed(what, e, log);
				return false;
			}
		}

		private static void Failed(string what, Exception e, Action<string> log)
		{
			if (_failed.Add(what))
				log?.Invoke($"[swallow] event credit: {what} failed ({e.GetType().Name}: {e.Message}); skipped");
		}
	}
}
