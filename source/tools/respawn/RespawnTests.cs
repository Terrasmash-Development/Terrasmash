// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Terrasmash;
namespace MeleeTerraria.Common.Engine {
 public struct MtbFighterState { public int Exists, ActionState; public float PosX, PosY, Facing; }
 public class CollisionMesh {}
 public static class LocalCollisionWindows { public static bool Contains(CollisionMesh m, int x, int y, int z) => true; }
 public static class TileCollision {
  public static float UnitsToPxX(float x, int o) => x + o;
  public static float UnitsToPxY(float y, int o) => o - y;
  public static float PxToUnitsX(float x, int o) => x - o;
  public static float PxToUnitsY(float y, int o) => o - y;
 }
 public static class MeleeCore {
  public const int MaxSlots = 4;
  public static MtbFighterState[] States = new MtbFighterState[4];
  public static int ReadStateSlot(int s, out MtbFighterState st) { st = States[s]; return 0; }
 }
 public static class MeleeModesNative {
  public const int StateAlive = 1, StateRebirth = 2, StateDead = 3, StateEliminated = 4;
  public struct Match { public int StaminaDead, PlayerState; }
  public static Match[] Matches = new Match[4];
  public static int Calls, LastSlot;
  public static float X, Y;
  public static int ReadSlotMatch(int s, out Match m) { m = Matches[s]; return 0; }
  public static int RespawnPercent(int s, float x, float y, float f) { Calls++; LastSlot = s; X = x; Y = y; return 0; }
 }
}
namespace MeleeTerraria.Common.Camera { public static class MeleeCameraSystem { public static void CutForRespawn() {} } }
namespace MeleeTerraria.Common.Combat {
 public static class NpcTargetWofLifecycle {
  public static bool SuppressRespawn(int s, uint f) => false;
  public static void NoteSuppressed() {}
 }
}
namespace MeleeTerraria.Common.Terrasmash {
 [Flags] public enum CellStuff : byte { Empty = 0, Tile = 1, Wall = 2, Water = 4, Lava = 8, Solid = 16, Platform = 32 }
 public interface IArenaWorld { int Width { get; } int Height { get; } double Surface { get; } int BeachDistance { get; } CellStuff At(int x, int y); bool Revealed(int x, int y); }
}
class RespawnTests {
 class World : IArenaWorld {
  public bool Floor = true;
  public int Ceiling = -1;
  public int Width => 300;
  public int Height => 200;
  public double Surface => 50;
  public int BeachDistance => 0;
  public CellStuff At(int x, int y)
  {
   if (Ceiling >= 0 && y == Ceiling) return CellStuff.Solid;
   return Floor && y >= 101 ? CellStuff.Solid : CellStuff.Empty;
  }
  public bool Revealed(int x, int y) => true;
 }
 class Room : IArenaWorld {
  public int Ceiling = int.MinValue;
  public int Width => 64;
  public int Height => 80;
  public double Surface => 40;
  public int BeachDistance => 0;
  public bool Revealed(int x, int y) => true;
  public CellStuff At(int x, int y)
  {
   if (y == 41 && x >= 18 && x <= 22) return CellStuff.Solid;
   if (y == Ceiling) return CellStuff.Solid;
   return CellStuff.Empty;
  }
 }
 static int _n;
 static void Check(bool b, string s)
 {
  _n++;
  if (!b) { Console.WriteLine("FAIL " + s); Environment.Exit(1); }
  Console.WriteLine("PASS " + s);
 }
 const int DueSteps = 181;   // the sample that is read as 0, then 180 increments: DeadSteps == RespawnDelaySteps
 const int EarlySteps = 10;
 const float DeadX = 4000f, FeetY = -1616f, NearX = 4100f, FarX = 1608f;
 static readonly Func<(float X, float Y)> Spawn = () => (X: 50f, Y: -10f);
 static void Wipe()
 {
  LocalRespawn.ResetSearch();
  MeleeModesNative.Calls = 0;
  MeleeModesNative.X = MeleeModesNative.Y = 0;
  Array.Clear(MeleeCore.States, 0, MeleeCore.States.Length);
  Array.Clear(MeleeModesNative.Matches, 0, MeleeModesNative.Matches.Length);
 }
 static void Dead(int steps, int stamina = 1)
 {
  Wipe();
  MeleeCore.States[0] = new() { Exists = 1, ActionState = 14, PosX = DeadX, PosY = FeetY, Facing = 1 };
  MeleeModesNative.Matches[0] = new() { StaminaDead = stamina };
  for (int i = 0; i < steps; i++) LocalRespawn.CountDeadStep(0, true, 1);
 }
 static void Live(int slot, float x) 
 {
  MeleeCore.States[slot] = new() { Exists = 1, ActionState = 14, PosX = x, PosY = FeetY, Facing = 1 };
  MeleeModesNative.Matches[slot] = new() { PlayerState = MeleeModesNative.StateAlive };
 }
 static int Run(World world, int ticks = 8) => RunAt(world, Spawn, ticks);
 static int RunAt(World world, Func<(float X, float Y)> platform, int ticks = 8)
 {
  int mask = 0;
  for (int t = 0; t < ticks && mask == 0; t++)
   mask = LocalRespawn.NearPartners(world, 0, 0, s => s > 0 && MeleeCore.States[s].Exists != 0, false, out _,
    (x, y) => x >= 80 && x <= 120 && y == 100, t, alonePlatform: platform);
  return mask;
 }
 static void Main()
 {
  var w = new World();
  Check(TerrasmashModes.HostPictureMode(false, true) == 1 && TerrasmashModes.HostPictureMode(false, false) == 2,
   "mode 1 when the camera limit is on, mode 2 otherwise");
  Check(TerrasmashModes.PendingHoldFrames(120) == LocalRespawn.RespawnDelaySteps + 120,
   "pending hold bound is the respawn delay plus the margin");
  Check(TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Terrasmash, false, false, true)
        && TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Terrasmash, false, true, false)
        && !TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Stock, false, true, false)
        && !TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Stamina, false, true, false)
        && !TerrasmashModes.OwesLocalRespawn(TerrasmashMode.BossRush, false, true, false)
        && !TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Time, false, true, false),
   "stamina and Percent KO owe the respawn; stock, TIME, menu stamina and Boss Rush do not");
  Check(LocalRespawn.ClockDead(0, MeleeModesNative.StateAlive, 0, true, false, false),
   "a blast or camera-limit down action starts the clock without stamina_dead");
  Check(!LocalRespawn.ClockDead(0, MeleeModesNative.StateAlive, 14, true, false, false),
   "a living action does not start the clock");
  Check(LocalRespawn.ClockDead(0, MeleeModesNative.StateAlive, 14, true, true, false),
   "a percent threshold starts the clock");
  Check(!LocalRespawn.ClockDead(0, MeleeModesNative.StateRebirth, 0, true, false, false),
   "rebirth is not a KO");
  LocalRespawn.NoteImmediate(0);
  LocalRespawn.NoteImmediate(1);
  LocalRespawn.ForgetLocal();
  Check(!LocalRespawn.ImmediatePending(0) && LocalRespawn.ImmediatePending(1), "P1 leaving drops his owed percent KO, not the others'");
  LocalRespawn.ResetSearch();
  Check(!LocalRespawn.ImmediatePending(1), "a new match owes no percent KO");

  Dead(EarlySteps);
  Live(1, FarX);
  Check(Run(w) == 0 && MeleeModesNative.Calls == 0, "no respawn before the wait");

  Dead(DueSteps);
  Live(1, FarX);
  var feet = SafeSpawnFinder.FeetPixel(100, 100);
  float oldPlatformY = 0f - SafeSpawnFinder.PlatformPixel(100, 100).Y;
  Check(Run(w) == 1 && MeleeModesNative.LastSlot == 0
        && Math.Abs(MeleeModesNative.X - feet.X) < 1f && Math.Abs(MeleeModesNative.Y - ((0f - feet.Y) + 45f)) < 1f
        && Math.Abs(MeleeModesNative.X - 50f) > 1f && Math.Abs(MeleeModesNative.Y - oldPlatformY) > 1f,
   "after the wait, a safe spot next to the living player, 45 u above that floor, not the 8-tile platform");

  Dead(DueSteps);
  Live(1, FarX);
  Live(2, NearX);
  Check(Run(w) == 1 && Math.Abs(MeleeModesNative.X - NearX) < 1f
        && Math.Abs(MeleeModesNative.Y - (FeetY + 45f)) < 1f
        && Math.Abs(MeleeModesNative.Y - (FeetY + LocalRespawn.FallbackLiftUnits)) > 1f,
   "position is the nearest living player, 45 u above their feet, when that player has no safe spot");

  Dead(DueSteps);
  w.Floor = false;
  Check(Run(w) == 1 && MeleeModesNative.Calls == 1 && Math.Abs(MeleeModesNative.X - 50f) < 1f && Math.Abs(MeleeModesNative.Y - (-10f)) < 1f
        && Math.Abs(MeleeModesNative.X - DeadX) > 1f,
   "nobody alive: world spawn platform, not the corpse, even with no floor");

  Wipe();
  MeleeCore.States[0] = new() { Exists = 1, ActionState = 14, PosX = DeadX, PosY = FeetY, Facing = 1 };
  LocalRespawn.NoteImmediate(0);
  for (int i = 0; i < EarlySteps; i++) LocalRespawn.CountDeadStep(0, LocalRespawn.ImmediatePending(0), 1);
  Live(1, FarX);
  w.Floor = true;
  Check(LocalRespawn.ImmediatePending(0) && Run(w) == 0 && MeleeModesNative.Calls == 0,
   "percent threshold does not skip the wait");
  for (int i = 0; i < DueSteps; i++) LocalRespawn.CountDeadStep(0, true, 1);
  Check(Run(w) == 1 && MeleeModesNative.LastSlot == 0, "percent threshold respawns after the wait");

  // g65b: a ceiling six tiles up (96 px). The body is five tiles (80 px). 45 u (45 px in this harness) plus the body
  // does not fit; the free lift is 16 px. The unclamped point is inside the ceiling.
  w.Ceiling = 94;
  Dead(DueSteps);
  Live(1, NearX);
  float groundPx = -FeetY;
  float freePx = groundPx - (w.Ceiling + 1) * 16f;
  float liftPx = MathF.Min(45f, freePx - SafeSpawnFinder.BodyHeight * 16f);
  float caveY = -(groundPx - liftPx);
  Check(Run(w) == 1 && Math.Abs(MeleeModesNative.X - NearX) < 1f
        && Math.Abs(MeleeModesNative.Y - caveY) < 0.2f
        && Math.Abs(MeleeModesNative.Y - (FeetY + 45f)) > 1f
        && !BodyInSolid(w, MeleeModesNative.X, MeleeModesNative.Y)
        && BodyInSolid(w, NearX, FeetY + 45f),
   "low cave: the deadline lift stays in the free air under the ceiling, not 45 u inside it");

  // Shorter than the body: the partner's feet are not clear, so the deadline must not bury the fighter there.
  w.Ceiling = 96;
  Dead(DueSteps);
  Live(1, NearX);
  Check(Run(w) == 1 && Math.Abs(MeleeModesNative.X - 50f) < 1f && Math.Abs(MeleeModesNative.Y - (-10f)) < 1f
        && BodyInSolid(w, NearX, FeetY) && BodyInSolid(w, NearX, FeetY + 45f),
   "a cave shorter than the body does not place on the partner's feet");
  w.Ceiling = -1;

  // g65c: nobody alive. A solid row through the spawn platform (50, -10) leaves less air than the body.
  // 45 u on that floor is inside the solid. The platform moves to the air above it, still at that X.
  w.Floor = true;
  w.Ceiling = 0;
  Dead(DueSteps);
  Check(Run(w) == 1 && Math.Abs(MeleeModesNative.X - 50f) < 1f && Math.Abs(MeleeModesNative.Y - 45f) < 0.2f
        && Math.Abs(MeleeModesNative.Y - (-10f)) > 1f && Math.Abs(MeleeModesNative.X - DeadX) > 1f
        && !BodyInSolid(w, MeleeModesNative.X, MeleeModesNative.Y) && BodyInSolid(w, 50f, -10f),
   "no partner, low ceiling: the body is not in the solid");

  // The body fits and the full 45 u does not. The lift is cut under the ceiling, not placed on top of it.
  float buriedPlatform = -400f;
  w.Ceiling = 20;
  Dead(DueSteps);
  float floorPx = -(buriedPlatform - SpawnHeight.PlatformUnits);
  float buriedFreePx = floorPx - (w.Ceiling + 1) * 16f;
  float bodyPx = SafeSpawnFinder.BodyHeight * 16f;
  float buriedLiftPx = MathF.Min(SpawnHeight.PlatformUnits, buriedFreePx - bodyPx);
  float clamped = -(floorPx - buriedLiftPx);
  Check(buriedFreePx + 0.05f >= bodyPx && buriedFreePx < SpawnHeight.PlatformUnits + bodyPx
        && SpawnHeight.BodyTiles == SafeSpawnFinder.BodyHeight
        && RunAt(w, () => (X: 50f, Y: buriedPlatform)) == 1
        && Math.Abs(MeleeModesNative.X - 50f) < 1f && Math.Abs(MeleeModesNative.Y - clamped) < 0.2f
        && Math.Abs(MeleeModesNative.Y - buriedPlatform) > 1f
        && !BodyInSolid(w, MeleeModesNative.X, MeleeModesNative.Y) && BodyInSolid(w, 50f, buriedPlatform),
   "no partner, ceiling above the body: the deadline lift stays in the free air under it");
  w.Ceiling = -1;

  var room = new Room();
  Check(SafeSpawnFinder.PlatformClearTiles == 10 && SafeSpawnFinder.ClearanceHeight == SafeSpawnFinder.PlatformClearTiles + SafeSpawnFinder.BodyHeight
        && SafeSpawnFinder.PlatformLiftTiles == 8 && SafeSpawnFinder.Check(room, 20, 40) == SpawnSpotVerdict.Ok,
   "open column: the air check still accepts a spot, and the platform is 10 tiles (45 u) not 8");
  room.Ceiling = 40 - (SafeSpawnFinder.PlatformLiftTiles + SafeSpawnFinder.BodyHeight);
  Check(SafeSpawnFinder.Check(room, 20, 40) == SpawnSpotVerdict.PlatformBlocked,
   "a ceiling at the old 8-tile body top blocks the spot: the air check covers the body above the 45 u platform");

  var agreed = LocalRespawn.PlatformPoint(100, 100, 0, 0);
  var agreeFeet = SafeSpawnFinder.FeetPixel(100, 100);
  float placedY = SpawnHeight.AboveGround(TileCollision.PxToUnitsY(agreeFeet.Y, 0), SpawnHeight.PlatformUnits);
  float eightY = TileCollision.PxToUnitsY(SafeSpawnFinder.PlatformPixel(100, 100).Y, 0);
  Check(Math.Abs(agreed.X - TileCollision.PxToUnitsX(agreeFeet.X, 0)) < 1e-3f
        && Math.Abs(agreed.Y - placedY) < 1e-3f && Math.Abs(agreed.Y - eightY) > 1f,
   "acceptance and placement use one height: 45 u above the feet, not the 8-tile platform");

  Console.WriteLine("RESPAWN TESTS " + _n + "/" + _n);
 }
 static bool BodyInSolid(World world, float xUnits, float yUnits)
 {
  float px = -yUnits;
  float top = px - SafeSpawnFinder.BodyHeight * 16f;
  int col = (int)MathF.Floor(xUnits / 16f);
  int rowTop = (int)MathF.Floor((top + 1e-3f) / 16f);
  int rowBot = (int)MathF.Floor((px - 1e-3f) / 16f);
  for (int dx = -1; dx <= 1; dx++)
  for (int row = rowTop; row <= rowBot; row++)
   if ((world.At(col + dx, row) & CellStuff.Solid) != 0) return true;
  return false;
 }
}
