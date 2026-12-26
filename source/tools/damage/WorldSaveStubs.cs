// SPDX-License-Identifier: GPL-3.0-or-later
// Headless Terraria for WorldSaveTests: only what MatchEnvironmentSystem.cs and TerrasmashWorld.cs name. The save, the load and the clock
// follow the installed tModLoader's IL (WorldFile.SetTempToOngoing / CacheSaveTime / SetTempToCache / SetOngoingToTemps, WorldGen.FinishPlayWorld,
// WorldGen.SaveAndQuitCallBack, Main.UpdateTime);
// WorldSaveTests.InstalledGame checks those facts on the installed tModLoader.dll.
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;

namespace Microsoft.Xna.Framework
{
	public struct Vector2 { public float X, Y; public Vector2(float x, float y) { X = x; Y = y; } public static Vector2 Zero => default; }
	public struct Color { public Color(int r, int g, int b) { } }
	public struct Rectangle { public int Left, Top, Right, Bottom, Width, Height; }
}

namespace Terraria.ObjectData { }

namespace Terraria.ID
{
	public enum SlopeType { Solid }
	public static class NetmodeID { public const int SinglePlayer = 0, MultiplayerClient = 1, Server = 2; }
	public static class MessageID { public const int WorldData = 7, SyncNPC = 23; }
	public static class LiquidID { public const int Lava = 1; }
	public static class DustID { public const int BlueCrystalShard = 68; }
	public static class TileID { public const int Beds = 79; public static class Sets { public static bool[] Platforms = new bool[1000], CanBeClearedDuringGeneration = new bool[1000]; } }
	public static class NPCID { public static class Sets { public static bool[] ActsLikeTownNPC = new bool[1], CountsAsCritter = new bool[1], ShouldBeCountedAsBoss = new bool[1]; public static int[] BossHeadTextures = new int[1]; } }
	public static class ItemID
	{
		public const int SuspiciousLookingEye = 1, WormFood = 2, BloodySpine = 3, SlimeCrown = 4, Abeemination = 5, DeerThing = 6, GuideVoodooDoll = 7, ClothierVoodooDoll = 8,
			QueenSlimeCrystal = 9, MechanicalEye = 10, MechanicalWorm = 11, MechanicalSkull = 12, MechdusaSummon = 13, LihzahrdPowerCell = 14, TruffleWorm = 15, EmpressButterfly = 16,
			CelestialSigil = 17, GoblinBattleStandard = 18, PirateMap = 19, SnowGlobe = 20, PumpkinMoonMedallion = 21, NaughtyPresent = 22, SolarTablet = 23, BloodMoonStarter = 24, DD2ElderCrystal = 25;
		public static class Sets { public static int[] SortingPriorityBossSpawns = new int[1]; }
	}
}

namespace Terraria
{
	public sealed class Tile
	{
		public bool HasTile, SkipLiquid, CheckingLiquid, IsActuated, HasActuator, IsHalfBlock, RedWire, BlueWire, GreenWire, YellowWire;
		public bool IsTileInvisible, IsWallInvisible, IsTileFullbright, IsWallFullbright;
		public bool HasUnactuatedTile => HasTile && !IsActuated;
		public ushort TileType, WallType;
		public short TileFrameX, TileFrameY;
		public int WallFrameX, WallFrameY, TileFrameNumber, WallFrameNumber, LiquidType;
		public byte LiquidAmount, TileColor, WallColor;
		public ID.SlopeType Slope;
	}

	public sealed class Tilemap
	{
		private Tile[,] _t = new Tile[Main.maxTilesX, Main.maxTilesY];
		public Tile this[int x, int y] => _t[x, y] ??= new Tile();
	}

	public sealed class WorldMap { public int MaxWidth, MaxHeight; public bool IsRevealed(int x, int y) => true; public bool UpdateType(int x, int y) => false; }

	public static partial class Main
	{
		public static int maxTilesX = 1200, maxTilesY = 700, spawnTileX = 500, spawnTileY = 340, myPlayer, netMode, moonPhase, sundialCooldown, moondialCooldown;
		public static int invasionType, invasionSize, maxNPCs, screenWidth = 1920, screenHeight = 1080;
		public static double worldSurface = 350, time;
		public static float ForcedMinimumZoom = 1f;
		public static uint GameUpdateCount;
		public static bool dayTime, bloodMoon, eclipse, fastForwardTimeToDawn, fastForwardTimeToDusk, raining, slimeRain, pumpkinMoon, snowMoon, gameMenu, dedServ, mapEnabled, refreshMap, updateMap;
		public static bool[] tileSolid = new bool[1000], tileSolidTop = new bool[1000], tileMergeDirt = new bool[1000], tileBlockLight = new bool[1000], tileLighted = new bool[1000], tileNoFail = new bool[1000];
		public static WorldMap Map;
		public static Tilemap tile;
		public static NPC[] npc = Array.Empty<NPC>();
		public static Player[] player = new Player[1];
		public static Player LocalPlayer => player[0];
		public static void NewText(string s, Color c) { }
		public static void StartInvasion(int t) { }
		public static void StartSlimeRain(bool a) { }
		public static void StartRain() { }
		public static void startPumpkinMoon() { }
		public static void startSnowMoon() { }

		public static void UpdateTime() { if (On_Main.UpdateTime != null) On_Main.UpdateTime(Advance); else Advance(); }

		/// <summary>Main.UpdateTime's two branches that end an event: IL_0690 (night: eclipse = false), IL_0982 (day: bloodMoon = false).</summary>
		private static void Advance()
		{
			time++;
			if (dayTime) bloodMoon = false;
			else eclipse = false;
		}
	}

	public static class WorldGen
	{
		public const int beachDistance = 100;
		public static bool InWorld(int x, int y) => x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY;
		public static void TileFrame(int x, int y, bool resetFrame, bool noBreak) { }
	}

	public sealed class Player
	{
		public string Name;
		public bool active = true;
		public int whoAmI, width = 20, height = 42, fallStart, SpawnX = -1, SpawnY = -1, ChangeSpawnCalls;
		public Vector2 position, velocity;
		/// <summary>The player file's bed in this world (spN / spI / spX / spY), null for none.</summary>
		public (int X, int Y)? File;
		public void FindSpawn() => (SpawnX, SpawnY) = File ?? (-1, -1);
		public void ChangeSpawn(int x, int y) { ChangeSpawnCalls++; File = (x, y); FindSpawn(); }
		public void RemoveSpawn() { File = null; FindSpawn(); }
		public void RemoveAllGrapplingHooks() { }
		public static bool CheckSpawn(int x, int y) => Main.tile[x, y - 1].HasTile && Main.tile[x, y - 1].TileType == ID.TileID.Beds;

		/// <summary>Player.Spawn: the bed when CheckSpawn accepts it, else the world start.</summary>
		public void Spawn()
		{
			FindSpawn();
			var (x, y) = SpawnX >= 0 && CheckSpawn(SpawnX, SpawnY) ? (SpawnX, SpawnY) : (Main.spawnTileX, Main.spawnTileY);
			StandOn(x, y);
		}
		public void StandOn(int x, int y) => position = new Vector2(x * 16 + 8 - width / 2, y * 16 - height);
		public int FeetX => (int)((position.X + width * 0.5f) / 16f);
	}

	public sealed class NPC
	{
		public static int MoonLordCountdown;
		public int whoAmI, type, lifeMax, life, rarity, realLife, width, height, netSkip, extraValue;
		public bool active, friendly, townNPC, CountsAsACritter, boss, immortal, dontTakeDamage;
		public Vector2 position;
		public string FullName => "";
		public int GetBossHeadTextureIndex() => -1;
		public static class RevengeManager { public static void CacheEnemy(NPC n) { } }
	}

	public sealed class Item { public int type; }
	public static class NetMessage { public static void SendData(int id, int a = -1, int b = -1, object c = null, int d = 0) { } }

	public static class On_Main
	{
		public delegate void orig_UpdateTime(); public delegate void hook_UpdateTime(orig_UpdateTime orig); public static hook_UpdateTime UpdateTime;
		public delegate void orig_UpdateInvasion(); public delegate void hook_UpdateInvasion(orig_UpdateInvasion orig); public static hook_UpdateInvasion UpdateInvasion;
		public delegate void orig_StartInvasion(int type); public delegate void hook_StartInvasion(orig_StartInvasion orig, int type); public static hook_StartInvasion StartInvasion;
		public delegate void orig_StartSlimeRain(bool announce); public delegate void hook_StartSlimeRain(orig_StartSlimeRain orig, bool announce); public static hook_StartSlimeRain StartSlimeRain;
		public delegate void orig_StartRain(); public delegate void hook_StartRain(orig_StartRain orig); public static hook_StartRain StartRain;
		public delegate void orig_startPumpkinMoon(); public delegate void hook_startPumpkinMoon(orig_startPumpkinMoon orig); public static hook_startPumpkinMoon startPumpkinMoon;
		public delegate void orig_startSnowMoon(); public delegate void hook_startSnowMoon(orig_startSnowMoon orig); public static hook_startSnowMoon startSnowMoon;
	}
	public static class On_NPC
	{
		public delegate void orig_SpawnNPC(); public delegate void hook_SpawnNPC(orig_SpawnNPC orig); public static hook_SpawnNPC SpawnNPC;
		public delegate void orig_SpawnOnPlayer(int p, int t); public delegate void hook_SpawnOnPlayer(orig_SpawnOnPlayer orig, int p, int t); public static hook_SpawnOnPlayer SpawnOnPlayer;
	}
}

namespace Terraria.GameContent.Events
{
	public static class DD2Event { public static bool Ongoing; public static void StartInvasion(int tier) { } }
	public static class On_DD2Event { public delegate void orig_StartInvasion(int t); public delegate void hook_StartInvasion(orig_StartInvasion orig, int t); public static hook_StartInvasion StartInvasion; }
}

namespace Terraria.IO
{
	/// <summary>The clock part of the world file: its temps, filled from Main by a save and from the file by a load.</summary>
	public static class WorldFile
	{
		private static bool _tempDayTime, _tempBloodMoon, _tempEclipse;
		private static double _tempTime;
		private static int _tempMoonPhase;
		private static (double Time, bool Day, int Moon, bool Blood, bool Eclipse)? _cached;

		/// <summary>A match that begins or ends on the game's thread just before or just after the save thread copies the clock.</summary>
		public static Action BeforeCopy, AfterCopy;

		private static void SetTempToOngoing()
		{
			BeforeCopy?.Invoke();
			_tempDayTime = Main.dayTime; _tempTime = Main.time; _tempMoonPhase = Main.moonPhase; _tempBloodMoon = Main.bloodMoon; _tempEclipse = Main.eclipse;
			AfterCopy?.Invoke();
			BeforeCopy = AfterCopy = null;
		}
		/// <summary>WorldGen.SaveAndQuitCallBack puts the clock aside; the next save takes it from there, once.</summary>
		public static void CacheSaveTime() => _cached = (Main.time, Main.dayTime, Main.moonPhase, Main.bloodMoon, Main.eclipse);
		private static void SetTempToCache() { LoadHeader(_cached.Value); _cached = null; }
		public static void SetOngoingToTemps() { Main.dayTime = _tempDayTime; Main.time = _tempTime; Main.moonPhase = _tempMoonPhase; Main.bloodMoon = _tempBloodMoon; Main.eclipse = _tempEclipse; }

		public static (double Time, bool Day, int Moon, bool Blood, bool Eclipse) Save()
		{
			if (_cached != null)
			{
				if (On_WorldFile.SetTempToCache != null) On_WorldFile.SetTempToCache(SetTempToCache); else SetTempToCache();
			}
			else if (On_WorldFile.SetTempToOngoing != null) On_WorldFile.SetTempToOngoing(SetTempToOngoing); else SetTempToOngoing();
			return (_tempTime, _tempDayTime, _tempMoonPhase, _tempBloodMoon, _tempEclipse);
		}
		public static void LoadHeader((double Time, bool Day, int Moon, bool Blood, bool Eclipse) h) => (_tempTime, _tempDayTime, _tempMoonPhase, _tempBloodMoon, _tempEclipse) = h;
	}
	public static class On_WorldFile
	{
		public delegate void orig_SetTempToOngoing(); public delegate void hook_SetTempToOngoing(orig_SetTempToOngoing orig); public static hook_SetTempToOngoing SetTempToOngoing;
		public delegate void orig_SetTempToCache(); public delegate void hook_SetTempToCache(orig_SetTempToCache orig); public static hook_SetTempToCache SetTempToCache;
	}
}

namespace Terraria.ModLoader.IO
{
	public sealed class TagCompound : Dictionary<string, object>
	{
		public int GetInt(string k) => (int)this[k];
		public long GetLong(string k) => (long)this[k];
		public string GetString(string k) => (string)this[k];
		public int[] GetIntArray(string k) => (int[])this[k];
		public TagCompound GetCompound(string k) => (TagCompound)this[k];
	}
}

namespace Terraria.ModLoader
{
	public sealed class Logger { public void Info(string s) => WorldSaveTests.LastLog = s; public void Warn(string s) => Info(s); }
	public class Mod { public Logger Logger = new(); public ModPacket GetPacket() => new(); }
	public sealed class ModPacket : BinaryWriter { public ModPacket() : base(new MemoryStream()) { } public void Send() { } }
	public class ModSystem
	{
		public Mod Mod = new();
		public virtual void Load() { }
		public virtual void Unload() { }
		public virtual void OnWorldLoad() { }
		public virtual void OnWorldUnload() { }
		public virtual void PostWorldLoad() { }
		public virtual void SaveWorldData(IO.TagCompound tag) { }
		public virtual void LoadWorldData(IO.TagCompound tag) { }
		public virtual void PreSaveAndQuit() { }
		public virtual void PreUpdateTime() { }
		public virtual void PostUpdateTime() { }
		public virtual void PostUpdateNPCs() { }
		public virtual void PostUpdateWorld() { }
		public virtual void PostUpdateEverything() { }
		public virtual void NetSend(BinaryWriter w) { }
		public virtual void NetReceive(BinaryReader r) { }
	}
	public class ModTile
	{
		public ushort Type; public float MineResist; public int MinPick, DustType;
		public virtual string Texture => null;
		public virtual void SetStaticDefaults() { }
		public virtual void Unload() { }
		public virtual bool CanKillTile(int i, int j, ref bool blockDamaged) => true;
		public virtual bool CanExplode(int i, int j) => true;
		public virtual bool CanDrop(int i, int j) => true;
		public void AddMapEntry(Color c, object name) { }
		public object CreateMapEntryName() => null;
	}
	public class ModPlayer { public Player Player; public virtual void OnEnterWorld() { } public virtual void PlayerDisconnect() { } }
	public class GlobalNPC { public virtual void EditSpawnRate(Player player, ref int spawnRate, ref int maxSpawns) { } }
	public class GlobalItem { public virtual bool CanUseItem(Item item, Player player) => true; }
	public static class NPCLoader { public static bool SavesAndLoads(NPC n) => false; }
	public static class ModContent
	{
		public static T GetInstance<T>() where T : class => null;
		public static int TileType<T>() => typeof(T).Name switch { "FinalDestinationTile" => 900, "BigBattlefieldPlatformTile" => 901, _ => 902 };
	}
}

namespace MeleeTerraria { public sealed class MeleeTerraria { public Terraria.ModLoader.Logger Logger; } }
namespace MeleeTerraria.Common.Configs { public sealed class EngineConfig { public string MeleeFilesDir; } }
namespace MeleeTerraria.Common.Camera { public static class MeleeCameraSystem { public static void CutForDiscontinuity() { } } }
namespace MeleeTerraria.Common.UI.Css { public static class CssMatchStart { public static bool InputLocked; public static int ReadyStepsLeft; } }
namespace MeleeTerraria.Common.BossRush { public static class BossRushSystem { public static bool Running, SummonWindowOpen; public static bool Protects(Terraria.NPC n) => false; } }
namespace MeleeTerraria.Common.Modes
{
	public static class MeleeModes
	{
		public const int PointBlastTopLeft = 1, PointBlastBottomRight = 2;
		public static bool AnchorActive;
		public static Vector2 AnchorOriginPx;
		public static event Action<bool> AnchorChanged;
		public static bool TryAnchorBox(int a, int b, out Rectangle r) { r = default; return false; }
		public static void SetAnchor(bool on) { AnchorActive = on; AnchorChanged?.Invoke(on); }
	}
}
namespace MeleeTerraria.Common.Terrasmash
{
	public sealed class TerrasmashMatchPlan { public bool StageTimeSet, StageDay; public TerrasmashMode Mode; }
	public static class TerrasmashSystem { public static TerrasmashMode Mode; public static TerrasmashMatchPlan Plan; }
}
namespace MeleeTerraria.Common.Engine
{
	public struct FighterState { public float PosX, PosY; }
	public sealed class CollisionMesh { public float OriginPxX, OriginPxY; }
	public sealed class EngineSession { public CollisionMesh Mesh; public FighterState State; public FighterState[] OtherStates; public bool HasOther(int slot) => false; }
	public static class EngineDriver { public static EngineSession Session; }
	public static class MeleeCore { public const int MaxSlots = 4; public const string DefaultFilesDir = ""; }
	public static class TileCollision { public static float UnitsToPxX(float x, float o) => x; public static float UnitsToPxY(float y, float o) => y; }
	public static class TileCollisionWorld { public static int NoLedgePlatformType; }
}
