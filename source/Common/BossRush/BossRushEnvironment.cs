// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Threading;
using Terraria;
using Terraria.IO;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// Round 2 of br-worms-loot (G15): the Terraria side of <see cref="BossEnvironment"/>. BossRushSystem.AiInOwnedContext enters the lie of
	/// an owned boss before its AI and leaves it in the finally; the world as the lie sees it is the local player's zone flags and the
	/// statics Main.worldSurface, Main.maxTilesX and NPC.empressRageMode. The statics are also read by the autosave thread
	/// (WorldFile.SaveWorld_Version2 loops to Main.maxTilesX and writes Main.worldSurface; the log shows "Saving world data" on a thread
	/// pool thread while the game runs), so a lie that touches them first takes a hold (<see cref="WorldStaticsHold"/>) that a save waits
	/// for and that is refused while a save runs. The player's zone flags are not part of the world file and need no hold.
	/// </summary>
	internal sealed class LiveEnvironment : IEnvironmentWorld
	{
		public static readonly LiveEnvironment Instance = new();

		private static Player Target => Main.LocalPlayer;

		public ArenaZones Zones
		{
			get
			{
				Player p = Target;
				ArenaZones z = ArenaZones.None;
				if (p.ZoneCorrupt) z |= ArenaZones.Corrupt;
				if (p.ZoneCrimson) z |= ArenaZones.Crimson;
				if (p.ZoneJungle) z |= ArenaZones.Jungle;
				if (p.ZoneLihzhardTemple) z |= ArenaZones.Temple;
				if (p.ZoneDesert) z |= ArenaZones.Desert;
				if (p.ZoneDungeon) z |= ArenaZones.Dungeon;
				return z;
			}
			set
			{
				Player p = Target;
				p.ZoneCorrupt = (value & ArenaZones.Corrupt) != 0;
				p.ZoneCrimson = (value & ArenaZones.Crimson) != 0;
				p.ZoneJungle = (value & ArenaZones.Jungle) != 0;
				p.ZoneLihzhardTemple = (value & ArenaZones.Temple) != 0;
				p.ZoneDesert = (value & ArenaZones.Desert) != 0;
				p.ZoneDungeon = (value & ArenaZones.Dungeon) != 0;
			}
		}

		public double WorldSurface { get => Main.worldSurface; set => Main.worldSurface = value; }
		public int TilesX { get => Main.maxTilesX; set => Main.maxTilesX = value; }
		public int TilesY => Main.maxTilesY;
		public bool Remix => Main.remixWorld;
		public bool EmpressRageMode { get => NPC.empressRageMode; set => NPC.empressRageMode = value; }
		/// <summary>The decisions about the hour (Main.IsItDay, NPC.ShouldEmpressBeEnraged) are answered for the night: <see cref="TimeAsk"/>, read by the detours in BossHere.</summary>
		public bool NightDecisions { get => TimeAsk.Shown; set => TimeAsk.Shown = value; }
		public float PlayerX => Target.position.X;
		public bool TryHoldGlobals() => WorldStaticsHold.TryEnter();
		public void ReleaseGlobals() => WorldStaticsHold.Exit();
	}

	/// <summary>The Terraria side of <see cref="StaticsHold"/>: one hold for the game, and the detour of WorldFile.SaveWorld.</summary>
	internal static class WorldStaticsHold
	{
		public static readonly StaticsHold Hold = new();

		/// <summary>How long a save waits for a lie in flight (ms): a lie lasts one NPC's AI, so this is far more than needed.</summary>
		public const int MaxWaitMs = 3000;

		public static bool TryEnter() => Hold.TryEnter();

		public static void Exit() => Hold.Exit();

		/// <summary>
		/// The detour of WorldFile.SaveWorld(bool, bool): the world is saved only when no lie is in place (StaticsHold.RunSave). If a lie
		/// outlasts the wait the save is skipped and logged; the next autosave tries again (a Save and Exit never calls this from inside an AI).
		/// </summary>
		public static void Save(On_WorldFile.orig_SaveWorld_bool_bool orig, bool useCloudSaving, bool resetTime)
		{
			if (!Hold.RunSave(() => orig(useCloudSaving, resetTime), MaxWaitMs))
				BossRushSystem.Log($"world save skipped: a boss environment lie was still in place after {MaxWaitMs} ms (the file is never written under a lie); the next save tries again");
		}
	}

	public sealed class BossRushEnvironmentSystem : ModSystem
	{
		public override void Load() => On_WorldFile.SaveWorld_bool_bool += WorldStaticsHold.Save;

		public override void Unload() => On_WorldFile.SaveWorld_bool_bool -= WorldStaticsHold.Save;
	}

	internal static class BossRushEnvironment
	{
		private static readonly Dictionary<int, EnvironmentLie> Cache = new();

		/// <summary>The lie for this NPC's type: the vanilla table, else the Calamity class table; cached per type (the types are fixed for a session).</summary>
		public static EnvironmentLie LieFor(NPC n)
		{
			if (Cache.TryGetValue(n.type, out EnvironmentLie lie))
				return lie;
			lie = BossEnvironment.ForVanilla(n.type);
			if (lie.IsNone && n.ModNPC != null)
				lie = BossEnvironment.ForMod(n.ModNPC.Mod?.Name, n.ModNPC.Name);
			Cache[n.type] = lie;
			return lie;
		}

		/// <summary>The AI-field edits (Skeletron / Prime day mode off, the Empress's rage bit off): kept, not restored.</summary>
		public static void Prepare(NPC n, in EnvironmentLie lie)
		{
			float ai1 = n.ai[1], ai3 = n.ai[3];
			if (BossEnvironment.Prepare(in lie, ref ai1, ref ai3))
			{
				n.ai[1] = ai1;
				n.ai[3] = ai3;
				n.netUpdate = true;
				BossRushSystem.Log($"{n.TypeName} (type {n.type}): its day / rage mode is cleared before its AI (ai[1] {ai1}, ai[3] {ai3}): it fights as at night");
			}
		}

		public static void Enter(in EnvironmentLie lie, ref EnvironmentSaved saved) => BossEnvironment.Enter(LiveEnvironment.Instance, in lie, ref saved);

		public static void Exit(ref EnvironmentSaved saved) => BossEnvironment.Exit(LiveEnvironment.Instance, ref saved);
	}
}
