// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// The original modes' match environment in Terraria (user decision D-user-original-mode-env; docs/TERRASMASH_MODES.md,
	/// "Entorno de los modos originales"). While a STOCK / TIME / STAMINA match is on (TerrasmashSystem.Mode has a map
	/// anchor and the anchor is placed; Terrasmash is never touched):
	///  - the clock stops: Main.UpdateTime is not run (it advances Main.time by Main.dayRate at IL_038F..IL_03A0 and, every
	///    tick, rolls rain / slime rain (IL_01FA..IL_034B), runs the Lunatic Cultist, party, lantern night, sandstorm, Old
	///    One's Army and credits clocks (IL_03A5..IL_03C8), counts the Moon Lord down (IL_04BD), spawns the Eye of Cthulhu
	///    (IL_06A5..IL_071E), the mechanical bosses (IL_0734..IL_0863) and Deerclops (IL_0873..IL_093F) at night, drops the
	///    meteor (HandleMeteorFall), starts the next day / night (UpdateTime_StartDay: eclipse, goblins, pirates...;
	///    UpdateTime_StartNight: blood moon, Eye and mechanical boss flags, lantern night) and moves town NPCs in), so
	///    nothing time-driven happens; the clock is saved at the start and written back exactly at the end (a world save
	///    during the match writes the real clock too: SaveRealClock);
	///  - no NPC spawns: NPC.SpawnNPC is not run (it spawns the slime rain's slimes at IL_0171, BEFORE the tModLoader
	///    spawn-rate hook at IL_175A, so EditSpawnRate alone cannot stop them), plus maxSpawns = 0 in EditSpawnRate for any
	///    other caller (the vanilla and modded spawn pool, NPCLoader.ChooseSpawn at IL_2942, sits behind the
	///    nearbyActiveNPCs &gt;= maxSpawns gate at IL_1786..IL_1799);
	///  - invasions in progress are paused (Main.UpdateInvasion is not run) and every event start is held back until the
	///    match ends (Main.StartInvasion, StartSlimeRain, StartRain, startPumpkinMoon, startSnowMoon, DD2Event.StartInvasion:
	///    a Martian Probe that escapes, a server request, another mod), and boss / event items cannot be used meanwhile
	///    (not consumed);
	///  - the stage is clean: hostile NPCs inside the blast-zone box are despawned as vanilla despawns a far NPC (never a
	///    town NPC, boss, rare or protected one: ArenaCleanup), at the start and whenever one enters during the match.
	/// The match cannot start while a boss fight is on (StartRefusal, asked by the stage select's confirm).
	/// Multiplayer: the server owns it (the original modes are host-wide): clients report their match
	/// (<see cref="MatchEnvironmentNet"/>) and the server's state reaches every client with the world data (NetSend).
	/// </summary>
	public class MatchEnvironmentSystem : ModSystem
	{
		internal static readonly MatchEnvironmentAuthority Authority = new();
		internal static readonly PausedWorld World = new();
		private static Mod _mod;
		private static bool _flushing;

		/// <summary>The paused world is applied on this side (single player, or the server).</summary>
		public static bool PauseWorld => World.Active;

		/// <summary>The server's state as a client sees it (world data).</summary>
		public static bool MirroredActive { get; internal set; }

		/// <summary>The clock is not advanced on this side.</summary>
		public static bool TimeFrozen => PauseWorld || (Main.netMode == NetmodeID.MultiplayerClient && MirroredActive);

		/// <summary>Boss and event items are locked (any side that knows a match is on).</summary>
		public static bool EventItemsLocked => PauseWorld || MirroredActive;

		/// <summary>The local player is in an original-mode match (client or single player).</summary>
		public static bool LocalMatch { get; private set; }

		/// <summary>Frames since GO of the local match (-1 = no match; the countdown frames stay at 0).</summary>
		public static long LocalMatchFrame { get; private set; } = -1;

		/// <summary>A number of this match (its anchor), for the background's pseudo-random parts.</summary>
		public static int LocalMatchSeed { get; private set; }

		/// <summary>Hostile NPCs removed from arenas since the world was loaded.</summary>
		public static int Despawned { get; private set; }

		/// <summary>Main.UpdateTime calls skipped since the world was loaded (this side).</summary>
		public static long SkippedTimeUpdates { get; private set; }

		/// <summary>NPC.SpawnNPC calls skipped since the world was loaded (single player / server).</summary>
		public static long SkippedSpawnCycles { get; private set; }

		/// <summary>The held event starts the last match end ran (for the lab and the log).</summary>
		public static IReadOnlyList<(DeferredEventKind Kind, int Arg)> LastHeldStartsRun { get; private set; } = Array.Empty<(DeferredEventKind, int)>();

		/// <summary>LAB ONLY (MatchEnvironmentLab): lets NPC.SpawnNPC run while paused, to test EditSpawnRate on its own.</summary>
		internal static bool LabLetSpawnNPCRun;

		/// <summary>LAB ONLY: an arena forced on without a match (MatchEnvironmentLab).</summary>
		internal static ArenaBox? LabArena;

		public static void Log(string s) => _mod?.Logger.Info("[matchenv] " + s);

		public override void Load()
		{
			_mod = Mod;
			On_Main.UpdateTime += SkipUpdateTime;
			On_NPC.SpawnNPC += SkipSpawnNPC;
			On_NPC.SpawnOnPlayer += SkipSpawnOnPlayer;
			On_Main.UpdateInvasion += SkipUpdateInvasion;
			On_Main.StartInvasion += HoldInvasion;
			On_Main.StartSlimeRain += HoldSlimeRain;
			On_Main.StartRain += HoldRain;
			On_Main.startPumpkinMoon += HoldPumpkinMoon;
			On_Main.startSnowMoon += HoldFrostMoon;
			On_DD2Event.StartInvasion += HoldOldOnesArmy;
			On_WorldFile.SetTempToOngoing += SaveRealClock;
			On_WorldFile.SetTempToCache += SaveRealClockFromCache;
			if (TempTime == null || TempDayTime == null)
				Log("WorldFile._tempTime / _tempDayTime not found: a world saved during a match keeps the match's clock");
		}

		public override void Unload()
		{
			On_Main.UpdateTime -= SkipUpdateTime;
			On_NPC.SpawnNPC -= SkipSpawnNPC;
			On_NPC.SpawnOnPlayer -= SkipSpawnOnPlayer;
			On_Main.UpdateInvasion -= SkipUpdateInvasion;
			On_Main.StartInvasion -= HoldInvasion;
			On_Main.StartSlimeRain -= HoldSlimeRain;
			On_Main.StartRain -= HoldRain;
			On_Main.startPumpkinMoon -= HoldPumpkinMoon;
			On_Main.startSnowMoon -= HoldFrostMoon;
			On_DD2Event.StartInvasion -= HoldOldOnesArmy;
			On_WorldFile.SetTempToOngoing -= SaveRealClock;
			On_WorldFile.SetTempToCache -= SaveRealClockFromCache;
			ResetAll();
			_mod = null;
		}

		public override void OnWorldLoad() => ResetAll();

		public override void OnWorldUnload() => ResetAll();

		private static void ResetAll()
		{
			World.Forget();
			Authority.Clear();
			MirroredActive = false;
			LocalMatch = false;
			LocalMatchFrame = -1;
			Despawned = 0;
			SkippedTimeUpdates = 0;
			SkippedSpawnCycles = 0;
			LabArena = null;
			LabLetSpawnNPCRun = false;
		}

		/// <summary>Leaving the world mid-match: the clock goes back and the held event starts run, so the saved world is the unpaused one.</summary>
		public override void PreSaveAndQuit()
		{
			if (PauseWorld)
				End("save and quit");
		}

		// ---------------------------------------------------------------- the local match (client / single player)

		/// <summary>The local player's original-mode match and its blast-zone box (world pixels).</summary>
		internal static bool LocalMatchWanted(out ArenaBox box)
		{
			box = default;
			bool original = TerrasmashModes.Arena(TerrasmashSystem.Mode) == ArenaKind.MapAnchor;
			if (!MatchEnvironmentRules.LocalMatchWantsEnvironment(original, MeleeModes.AnchorActive, !Main.gameMenu && !Main.dedServ))
				return false;
			if (MeleeModes.TryAnchorBox(MeleeModes.PointBlastTopLeft, MeleeModes.PointBlastBottomRight, out Rectangle r) && r.Width > 0 && r.Height > 0)
			{
				box = new ArenaBox(r.Left, r.Top, r.Right, r.Bottom);
				return true;
			}
			// Final Destination's blast zones around the anchor (FinalDestinationShape: x -246..246 u, y 188..-140 u)
			Vector2 o = MeleeModes.AnchorOriginPx;
			float k = MeleeUnits.ToPixels;
			box = new ArenaBox(o.X + FinalDestinationShape.BlastLeftUnits * k, o.Y - FinalDestinationShape.BlastTopUnits * k,
			                   o.X + FinalDestinationShape.BlastRightUnits * k, o.Y - FinalDestinationShape.BlastBottomUnits * k);
			return true;
		}

		/// <summary>Every world tick, before Main.UpdateTime: the match state turns the pause on or off right before the clock would move.</summary>
		public override void PreUpdateTime()
		{
			if (Main.gameMenu)
				return;
			if (Main.netMode != NetmodeID.Server)
			{
				bool want = LocalMatchWanted(out ArenaBox box);
				if (LabArena.HasValue)
				{
					want = true;
					box = LabArena.Value;
				}
				if (Main.netMode == NetmodeID.SinglePlayer)
					Authority.SetLocal(want, box);
				else if (want != LocalMatch)
					MatchEnvironmentNet.SendClientState(Mod, want, box);
				if (want && !LocalMatch)
					LocalMatchSeed = (int)(box.Left * 0.37f + box.Top * 1.3f);
				LocalMatch = want;
			}
			if (Main.netMode == NetmodeID.MultiplayerClient)
				return;
			if (Authority.Active && !PauseWorld)
				Begin();
			else if (!Authority.Active && PauseWorld)
				End(Main.netMode == NetmodeID.Server ? "no client is in an original match any more" : "the match is over");
			if (PauseWorld)
				World.Tick();
		}

		/// <summary>The background's match clock: counts from GO (the countdown frames stay at frame 0).</summary>
		public override void PostUpdateEverything()
		{
			if (Main.dedServ)
				return;
			if (!LocalMatch)
			{
				LocalMatchFrame = -1;
				return;
			}
			if (LocalMatchFrame < 0)
				LocalMatchFrame = 0;
			if (MatchEnvironmentRules.MatchClockRuns(true, UI.Css.CssMatchStart.InputLocked, UI.Css.CssMatchStart.ReadyStepsLeft))
				LocalMatchFrame++;
		}

		/// <summary>After the NPCs moved: a hostile that came into an arena this tick leaves before it is drawn.</summary>
		public override void PostUpdateNPCs()
		{
			if (PauseWorld)
				CleanArenas(null);
		}

		// ---------------------------------------------------------------- start / end

		private static void Begin()
		{
			WorldClock now = ReadClock();
			World.Begin(now);
			// g63: noon or midnight over the live clock. Saved stays the real one (End writes it back). Boss Rush does not
			// ask (StageTimeSet stays false): NightRules pins midnight itself, after this, in PostUpdateTime.
			ApplyStageTime(now);
			int removed = CleanArenas("the match starts");
			var boxes = new List<string>();
			foreach (var b in Authority.Boxes)
				boxes.Add(b.ToString());
			Log($"on: world paused at {now}; invasion {Main.invasionType} (size {Main.invasionSize}), rain {Main.raining}, slime rain {Main.slimeRain}, " +
			    $"blood moon {Main.bloodMoon}, eclipse {Main.eclipse}, pumpkin moon {Main.pumpkinMoon}, frost moon {Main.snowMoon}, Old One's Army {DD2Event.Ongoing}; " +
			    $"{removed} hostile NPCs removed; arenas {string.Join(", ", boxes)}");
			if (Main.netMode == NetmodeID.Server)
				NetMessage.SendData(MessageID.WorldData);
		}

		/// <summary>g63: a new match confirmed while the world is already paused (the real clock is already in <see cref="PausedWorld.Saved"/>).
		/// A first match is not paused yet: <see cref="Begin"/> applies the time on the next tick, after it saves the clock.</summary>
		internal static void ApplyStageTimeIfPaused()
		{
			if (PauseWorld)
				ApplyStageTime(World.Saved);
		}

		private static void ApplyStageTime(WorldClock saved)
		{
			TerrasmashMatchPlan plan = TerrasmashSystem.Plan;
			if (plan == null)
				return;
			WorldClock? live = StageTimeOfDay.LiveClock(plan.StageTimeSet, plan.Mode, plan.StageDay, saved);
			if (live == null)
				return;
			WriteClock(live.Value);
			Log($"stage time of day: {(live.Value.DayTime ? "day" : "night")} at {live.Value.Time:0.##} (saved clock {saved} returns at the end)");
		}

		internal static void End(string why)
		{
			WorldClock before = ReadClock();
			long paused = World.PausedTicks;
			if (!World.End(out WorldClock restore, out var starts))
				return;
			WriteClock(restore);
			Log($"off ({why}): {paused} ticks paused; clock {(before.Equals(restore) ? "unchanged" : $"written back from {before}")} = {restore}; " +
			    $"{starts.Count} held event starts run now");
			LastHeldStartsRun = starts;
			_flushing = true;
			try
			{
				foreach (var (kind, arg) in starts)
				{
					Log($"held start runs now: {kind} {arg}");
					RunStart(kind, arg);
				}
			}
			catch (Exception e)
			{
				Log("a held start failed: " + e.Message);
			}
			finally
			{
				_flushing = false;
			}
			if (Main.netMode == NetmodeID.Server)
				NetMessage.SendData(MessageID.WorldData);
		}

		private static void RunStart(DeferredEventKind kind, int arg)
		{
			switch (kind)
			{
				case DeferredEventKind.Invasion: Main.StartInvasion(arg); break;
				case DeferredEventKind.SlimeRain: Main.StartSlimeRain(arg != 0); break;
				case DeferredEventKind.Rain: Main.StartRain(); break;
				case DeferredEventKind.PumpkinMoon: Main.startPumpkinMoon(); break;
				case DeferredEventKind.FrostMoon: Main.startSnowMoon(); break;
				case DeferredEventKind.OldOnesArmy: DD2Event.StartInvasion(arg); break;
			}
		}

		internal static WorldClock ReadClock() => new()
		{
			Time = Main.time,
			DayTime = Main.dayTime,
			MoonPhase = Main.moonPhase,
			FastForwardToDawn = Main.fastForwardTimeToDawn,
			FastForwardToDusk = Main.fastForwardTimeToDusk,
			SundialCooldown = Main.sundialCooldown,
			MoondialCooldown = Main.moondialCooldown,
		};

		internal static void WriteClock(WorldClock c)
		{
			Main.time = c.Time;
			Main.dayTime = c.DayTime;
			Main.moonPhase = c.MoonPhase;
			Main.fastForwardTimeToDawn = c.FastForwardToDawn;
			Main.fastForwardTimeToDusk = c.FastForwardToDusk;
			Main.sundialCooldown = c.SundialCooldown;
			Main.moondialCooldown = c.MoondialCooldown;
		}

		// ---------------------------------------------------------------- the clean stage

		internal static NpcFacts Facts(NPC n) => new()
		{
			WhoAmI = n.whoAmI,
			Active = n.active,
			Friendly = n.friendly,
			TownNPC = n.townNPC,
			ActsLikeTownNPC = NPCID.Sets.ActsLikeTownNPC[n.type],
			Critter = NPCID.Sets.CountsAsCritter[n.type] || n.CountsAsACritter,
			Boss = n.boss,
			CountsAsBoss = NPCID.Sets.ShouldBeCountedAsBoss[n.type],
			HasBossHead = n.GetBossHeadTextureIndex() >= 0 || NPCID.Sets.BossHeadTextures[n.type] >= 0,
			Immortal = n.immortal,
			DontTakeDamage = n.dontTakeDamage,
			LifeMax = n.lifeMax,
			Rarity = n.rarity,
			RealLife = n.realLife,
			X = n.position.X,
			Y = n.position.Y,
			Width = n.width,
			Height = n.height,
			Name = n.FullName,
		};

		internal static List<NpcFacts> AllNpcFacts()
		{
			var list = new List<NpcFacts>();
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC n = Main.npc[i];
				if (n != null && n.active)
					list.Add(Facts(n));
			}
			return list;
		}

		/// <summary>Despawns the hostile NPCs inside every arena box; returns how many.</summary>
		internal static int CleanArenas(string why)
		{
			var boxes = new List<ArenaBox>(Authority.Boxes);
			if (boxes.Count == 0)
				return 0;
			List<int> pick = ArenaCleanup.Pick(AllNpcFacts(), boxes);
			int removed = 0;
			foreach (int i in pick)
			{
				NPC n = Main.npc[i];
				if (NPCLoader.SavesAndLoads(n)) continue;
				if (BossRush.BossRushSystem.Protects(n)) continue;   // g16: the boss rush stage's own minions and parts stay
				if (why != null || pick.Count <= 3)
					Log($"arena cleaned{(why != null ? " (" + why + ")" : "")}: {n.FullName} (type {n.type}, #{i}) at ({n.position.X:0}, {n.position.Y:0})");
				Despawn(n);
				removed++;
			}
			Despawned += removed;
			return removed;
		}

		/// <summary>Vanilla's despawn of an NPC that is too far away (NPC.CheckActive IL_033F..IL_0393): no loot, no kill;
		/// the coins it picked up are cached and come back with a later NPC, as vanilla does.</summary>
		private static void Despawn(NPC n)
		{
			if (NPCLoader.SavesAndLoads(n))
				return;
			n.active = false;
			if (Main.netMode == NetmodeID.Server)
			{
				n.netSkip = -1;
				n.life = 0;
				NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, n.whoAmI);
			}
			if (n.extraValue > 0)
				NPC.RevengeManager.CacheEnemy(n);
		}

		/// <summary>
		/// Why an original match cannot start now (English, for the stage select), or null: a boss fight is on somewhere in
		/// the world, or the Moon Lord is about to come (ArenaCleanup.StartRefusal). Never refused in Terrasmash.
		/// </summary>
		public static string StartRefusal()
		{
			if (Main.gameMenu)
				return null;
			return ArenaCleanup.StartRefusal(AllNpcFacts(), NPC.MoonLordCountdown);
		}

		// ---------------------------------------------------------------- detours

		private static void SkipUpdateTime(On_Main.orig_UpdateTime orig)
		{
			if (TimeFrozen && !Main.gameMenu)
			{
				SkippedTimeUpdates++;
				return;
			}
			orig();
		}

		private static readonly FieldInfo TempTime = typeof(WorldFile).GetField("_tempTime", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
		private static readonly FieldInfo TempDayTime = typeof(WorldFile).GetField("_tempDayTime", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

		/// <summary>
		/// A save during a match (the autosave, on its own thread) copies Main's clock into WorldFile's temps, and those go to the file. The
		/// match's noon or midnight must not: a game closed before the next save would load with it, and Main.UpdateTime ends an eclipse at
		/// night and a blood moon by day. The file gets the real clock, so the load has nothing to repair (a clock written at PostWorldLoad
		/// is lost: WorldGen.FinishPlayWorld runs WorldFile.SetOngoingToTemps after it).
		/// </summary>
		private static void SaveRealClock(On_WorldFile.orig_SetTempToOngoing orig) => CopyWithRealClock(() => orig());

		/// <summary>
		/// The same for the save on the way out, which copies the clock WorldGen.SaveAndQuitCallBack put aside (WorldFile.CacheSaveTime). The usual
		/// exits have run PreSaveAndQuit by then and the clock is already the real one; accepting a Steam invitation (Main.OpenPlayerSelect) has not.
		/// </summary>
		private static void SaveRealClockFromCache(On_WorldFile.orig_SetTempToCache orig) => CopyWithRealClock(() => orig());

		private static void CopyWithRealClock(Action copy)
		{
			WorldClock? real = World.RealClock;   // read before and after: the match may begin or end on the game's thread meanwhile
			copy();
			real ??= World.RealClock;
			if (real == null)
				return;
			TempTime?.SetValue(null, real.Value.Time);
			TempDayTime?.SetValue(null, real.Value.DayTime);
		}

		private static void SkipSpawnNPC(On_NPC.orig_SpawnNPC orig)
		{
			if (PauseWorld && !LabLetSpawnNPCRun)
			{
				SkippedSpawnCycles++;
				return;
			}
			orig();
		}

		// Tile breaks, fishing, altars and slime-rain deaths bypass the natural spawn cycle.
		private static void SkipSpawnOnPlayer(On_NPC.orig_SpawnOnPlayer orig, int player, int type)
		{
			if (EventItemsLocked && !BossRush.BossRushSystem.SummonWindowOpen)   // g16: the boss rush director's own summons go through
				return;
			orig(player, type);
		}

		private static void SkipUpdateInvasion(On_Main.orig_UpdateInvasion orig)
		{
			if (PauseWorld)
				return;
			orig();
		}

		/// <summary>True when the start is held back (paused world, not the end-of-match replay).</summary>
		private static bool Hold(DeferredEventKind kind, int arg)
		{
			if (!PauseWorld || _flushing)
				return false;
			if (World.Deferred.Add(kind, arg))
				Log($"held back until the match ends: {kind} {arg}");
			return true;
		}

		private static void HoldInvasion(On_Main.orig_StartInvasion orig, int type)
		{
			if (!Hold(DeferredEventKind.Invasion, type))
				orig(type);
		}

		private static void HoldSlimeRain(On_Main.orig_StartSlimeRain orig, bool announce)
		{
			if (!Hold(DeferredEventKind.SlimeRain, announce ? 1 : 0))
				orig(announce);
		}

		private static void HoldRain(On_Main.orig_StartRain orig)
		{
			if (!Hold(DeferredEventKind.Rain, 0))
				orig();
		}

		private static void HoldPumpkinMoon(On_Main.orig_startPumpkinMoon orig)
		{
			if (!Hold(DeferredEventKind.PumpkinMoon, 0))
				orig();
		}

		private static void HoldFrostMoon(On_Main.orig_startSnowMoon orig)
		{
			if (!Hold(DeferredEventKind.FrostMoon, 0))
				orig();
		}

		private static void HoldOldOnesArmy(On_DD2Event.orig_StartInvasion orig, int tier)
		{
			if (!Hold(DeferredEventKind.OldOnesArmy, tier))
				orig(tier);
		}

		// ---------------------------------------------------------------- multiplayer state for clients

		public override void NetSend(BinaryWriter writer)
		{
			writer.Write((byte)1);              // format
			writer.Write(PauseWorld);
		}

		public override void NetReceive(BinaryReader reader)
		{
			byte format = reader.ReadByte();
			bool active = reader.ReadBoolean();
			if (format == 1)
				MirroredActive = active;
		}
	}

	/// <summary>No natural spawn of any NPC while the world is paused, also for callers of the spawn hook other than NPC.SpawnNPC.</summary>
	public class MatchEnvironmentNPC : GlobalNPC
	{
		public override void EditSpawnRate(Player player, ref int spawnRate, ref int maxSpawns)
		{
			if (MatchEnvironmentSystem.PauseWorld)
				maxSpawns = 0;
		}
	}

	/// <summary>Boss summons and event items wait until the match is over (they are not used, so not consumed).</summary>
	public class MatchEnvironmentItem : GlobalItem
	{
		private static uint _lastSaid;

		/// <summary>Vanilla boss and event items (tModLoader's ItemID constants), on top of ItemID.Sets.SortingPriorityBossSpawns.</summary>
		private static readonly HashSet<int> VanillaEventItems = new()
		{
			ItemID.SuspiciousLookingEye, ItemID.WormFood, ItemID.BloodySpine, ItemID.SlimeCrown, ItemID.Abeemination, ItemID.DeerThing,
			ItemID.GuideVoodooDoll, ItemID.ClothierVoodooDoll, ItemID.QueenSlimeCrystal, ItemID.MechanicalEye, ItemID.MechanicalWorm,
			ItemID.MechanicalSkull, ItemID.MechdusaSummon, ItemID.LihzahrdPowerCell, ItemID.TruffleWorm, ItemID.EmpressButterfly,
			ItemID.CelestialSigil, ItemID.GoblinBattleStandard, ItemID.PirateMap, ItemID.SnowGlobe, ItemID.PumpkinMoonMedallion,
			ItemID.NaughtyPresent, ItemID.SolarTablet, ItemID.BloodMoonStarter, ItemID.DD2ElderCrystal,
		};

		public static bool IsBossOrEventItem(int type) =>
			type > 0 && (VanillaEventItems.Contains(type) || (type < ItemID.Sets.SortingPriorityBossSpawns.Length && ItemID.Sets.SortingPriorityBossSpawns[type] >= 0));

		public override bool CanUseItem(Item item, Player player)
		{
			if (!MatchEnvironmentSystem.EventItemsLocked || !IsBossOrEventItem(item.type))
				return true;
			if (player.whoAmI == Main.myPlayer && Main.GameUpdateCount - _lastSaid > 120)
			{
				_lastSaid = Main.GameUpdateCount;
				Main.NewText("The world is paused for a Smash match: boss and event items can be used when it ends.", new Color(150, 200, 255));
			}
			return false;
		}
	}

	/// <summary>A client leaving ends its match for the world (server).</summary>
	public class MatchEnvironmentPlayer : ModPlayer
	{
		public override void PlayerDisconnect()
		{
			if (Main.netMode == NetmodeID.Server && MatchEnvironmentSystem.Authority.RemoveClient(Player.whoAmI))
				MatchEnvironmentSystem.Log($"player {Player.whoAmI} left: its original match no longer pauses the world");
		}
	}

	/// <summary>
	/// Client -&gt; server reports of an original match (the server owns the paused world). Needs one line in the Mod class:
	/// <c>public override void HandlePacket(BinaryReader reader, int whoAmI) =&gt; Common.Modes.MatchEnvironmentNet.HandlePacket(reader, whoAmI);</c>
	/// (the engine's matches are single player today, so nothing is sent yet).
	/// </summary>
	public static class MatchEnvironmentNet
	{
		public const byte MsgClientMatch = 41;

		public static void SendClientState(Mod mod, bool on, ArenaBox box)
		{
			if (Main.netMode != NetmodeID.MultiplayerClient)
				return;
			ModPacket p = mod.GetPacket();
			p.Write(MsgClientMatch);
			p.Write(on);
			p.Write(box.Left);
			p.Write(box.Top);
			p.Write(box.Right);
			p.Write(box.Bottom);
			p.Send();
		}

		/// <summary>Reads one packet of this piece; false when the message is not one of ours (the reader is left as it was).</summary>
		public static bool HandlePacket(BinaryReader reader, int whoAmI)
		{
			long at = reader.BaseStream.Position;
			byte msg = reader.ReadByte();
			if (msg != MsgClientMatch)
			{
				reader.BaseStream.Position = at;
				return false;
			}
			bool on = reader.ReadBoolean();
			var box = new ArenaBox(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
			if (Main.netMode == NetmodeID.Server && MatchEnvironmentSystem.Authority.SetClient(whoAmI, on, box))
				MatchEnvironmentSystem.Log($"player {whoAmI} {(on ? "started" : "ended")} an original match: the world is {(MatchEnvironmentSystem.Authority.Active ? "paused" : "running")}");
			return true;
		}
	}
}
