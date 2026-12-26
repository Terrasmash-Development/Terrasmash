// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Microsoft.Xna.Framework
{
    public record struct Vector2(float X, float Y)
    {
        public float Length() => MathF.Sqrt(X * X + Y * Y);
        public static float DistanceSquared(Vector2 a, Vector2 b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
    }
}

namespace Terraria.Enums { public enum TileCuttingContext { AttackMelee } }
namespace Terraria.ID
{
    public static class NetmodeID { public const int SinglePlayer = 0; }
    public static class TileID { public const int Stone = 1, ClosedDoor = 2, TrapdoorClosed = 3, TallGateClosed = 4, HalfBlock = 5; }
    public static class ItemID { public const int Heart = 1, CandyApple = 2, CandyCane = 3; }
    public static class SoundID { public const int Grab = 1; }
}
namespace Terraria.Audio { public static class SoundEngine { public static void PlaySound(int id, Vector2 at) { } } }
namespace Terraria.ModLoader
{
    public class ModSystem
    {
        public virtual void Load() { }
        public virtual void Unload() { }
        public virtual void OnWorldLoad() { }
        public virtual void OnWorldUnload() { }
    }
    public class GlobalItem { public virtual bool CanPickup(Item item, Player player) => true; }
    public static class ItemLoader { public static bool CanPickup(Item item, Player player) => true; }
    public static class TileLoader
    {
        public static int OpenDoorID(Tile tile) => tile.TileType == TileID.ClosedDoor ? 5 : -1;
        public static bool CanKillTile(int x, int y, int type, ref bool damaged) => false;
    }
}

namespace Terraria
{
    public sealed class Player { public int whoAmI; public bool[] GetTileCutIgnorance(bool a, bool b) => null; }
    public sealed class Item
    {
        public int type, noGrabDelay, shimmerTime, playerIndexTheItemIsReservedFor, width, height;
        public bool active, shimmered;
        public Vector2 position, velocity, Center;
    }
    public record struct Tile(int TileType, bool Locked, bool Jammed)
    {
        public bool HasTile => TileType != 0;
        public bool HasUnactuatedTile => HasTile;
    }
    public static class Main
    {
        public const int maxTilesX = 24, maxTilesY = 24, maxItems = 0, netMode = 0;
        public static bool gameMenu;
        public static readonly Tile[,] tile = new Tile[maxTilesX, maxTilesY];
        public static readonly bool[] tileCut = new bool[8];
        public static readonly Item[] item = Array.Empty<Item>();
    }
    public static class WorldGen
    {
        public static readonly List<int> Opened = new();
        public static void Reset() { Array.Clear(Main.tile); Opened.Clear(); }
        public static void Place(int x, int y, int type, bool locked = false, bool jammed = false)
            => Main.tile[x, y] = new Tile(type, locked, jammed);
        public static bool InWorld(int x, int y, int margin = 0)
            => x >= margin && y >= margin && x < Main.maxTilesX - margin && y < Main.maxTilesY - margin;
        public static bool IsLockedDoor(int x, int y) => Main.tile[x, y].Locked;
        private static bool Open(int x, int y)
        {
            if (Main.tile[x, y].Locked || Main.tile[x, y].Jammed) return false;
            Main.tile[x, y] = default;
            Opened.Add(x);
            return true;
        }
        public static bool OpenDoor(int x, int y, int swing) => Open(x, y);
        public static bool ShiftTrapdoor(int x, int y, bool down, int mode) => Open(x, y);
        public static bool ShiftTallGate(int x, int y, bool closed, bool force) => Open(x, y);
    }
    public static class DelegateMethods
    {
        public static Enums.TileCuttingContext tilecut_0;
        public static bool[] tileCutIgnore;
        public static void CutTiles(int x, int y) { }
    }
    public static class CombinedHooks { public static bool OnPickup(Item item, Player player) => false; }
}

namespace MeleeTerraria.Common.Modes { public static class MatchEnvironmentSystem { public static bool PauseWorld; } }
namespace MeleeTerraria.Common.Physics { public static class MeleeUnits { public const float ToPixels = 3.5f; } }
namespace MeleeTerraria.Common.Engine
{
    public struct MtbFighterState
    {
        public int Exists, ActionState, Airborne;
        public uint Frame;
        public float PosX, PosY, SelfVelX, SelfVelY, GroundVel, Facing, Percent, BoxLeft, BoxRight, BoxBottom;
    }
    public struct MtbPad { public float StickX, StickY; }
    public struct MtbHitbox
    {
        public int OwnerKind, OwnerSlot, State;
        public uint Flags, Group, Activation;
        public float Damage, Radius, PrevX, PrevY, PosX, PosY;
    }
    public struct MtbHurtbox { }
    public sealed class CollisionMesh { public int OriginPxX, OriginPxY; }
    public sealed class EngineSession
    {
        public CollisionMesh Mesh = new();
        public int Spawns;
        public MtbFighterState State;
        public MtbFighterState Partner;
        public bool OtherHuman = true;
        public MtbFighterState[] OtherStates = new MtbFighterState[4];
        public MtbPad LastPad;
        public MtbPad[] OtherPads = new MtbPad[4];
        public bool HasOther(int slot) => slot == 1;
        public bool IsHuman(int slot) => slot == 1 && OtherHuman;
    }
    public static class EngineDriver
    {
        public static event Action<Player, EngineSession> AfterStep;
        public static void Step(EngineSession s)
        {
            AfterStep?.Invoke(new Player(), s);
        }
        public static bool Active(Player p) => true;
        public static Vector2 UnitsToWorld(float x, float y) => new(x, y);
    }
    public static class MeleeCore
    {
        public const int MaxSlots = 4;
        public static int ReadStateSlot(int slot, out MtbFighterState st) { st = default; return -1; }
    }
    public enum TileCell { Empty, Solid, HalfBlock, SlopeDownLeft, SlopeDownRight }
    public static class TileCollisionWorld
    {
        public static TileCell Classify(int x, int y) => !WorldGen.InWorld(x, y) || Main.tile[x, y].TileType == TileID.Stone
            ? TileCell.Solid : Main.tile[x, y].TileType == TileID.HalfBlock ? TileCell.HalfBlock : TileCell.Empty;
    }
    public static class TileCollision
    {
        public static bool IsOpen(TileCell cell) => cell == TileCell.Empty;
    }
    public static class NativeNana { public const int SubPartner = 1; }
    public static class TileCollisionStreaming
    {
        public static void MarkDirty(int x, int y) { }
        public static void ReadPartners(EngineSession s, List<(int Slot, MtbFighterState State)> into)
        {
            into.Clear();
            if (s.Partner.Exists != 0 && s.Partner.ActionState > 11) into.Add((1, s.Partner));
        }
    }
    public static class WorldInteractNative
    {
        public static bool Available => false;
        public static int CollectHeart(int slot) => 0;
    }
    public static class MeleeHealingNative { public static bool Available => false; }
}

namespace MeleeTerraria.Common.Combat
{
    using MeleeTerraria.Common.Engine;

    public sealed class DummyBody
    {
        public const int MaxCapsules = 16, FallbackWidth = 20, FallbackHeight = 42;
        public bool Live;
        public int Slot;
        public float FeetX, FeetY, BoxX, BoxY, BoxW, BoxH;
        public static bool Bodyless(in MtbFighterState st) => st.Exists == 0 || st.ActionState is >= 0 and <= 13;
        public void Clear() => Live = false;
        public void Set(int slot, in MtbFighterState st, int ox, int oy, MtbHurtbox[] hb, int n)
        {
            Live = true;
            Slot = slot;
            FeetX = st.PosX;
            FeetY = st.PosY;
            BoxX = hb == null ? st.PosX - FallbackWidth / 2f : st.BoxLeft;
            BoxY = FeetY - 32;
            BoxW = hb == null ? FallbackWidth : st.BoxRight - st.BoxLeft;
            BoxH = hb != null && st.BoxBottom > 0 ? st.BoxBottom - BoxY : 32;
        }
        public bool Touches(float x, float y, float w, float h) => false;
        public static float SegRectDist2(float ax, float ay, float bx, float by, float l, float t, float r, float b) => 0;
    }
    public static class HitBridgeNative
    {
        public const int OwnerItem = 1, OwnerFighter = 2, AllItems = -1;
        public const uint HbCatch = 1, HbInert = 2, HbFighters = 4, HbThrown = 8, HbSub = 16;
        public static bool TryBind() => false;
        public static bool Available => false;
        public static int ReadHitboxes(int slot, MtbHitbox[] hits) => 0;
        public static int ReadItemHitboxes(int items, MtbHitbox[] hits) => 0;
    }
    public static class HitBridgeVictimNative
    {
        public static bool HasHurtboxes => false;
        public static int ReadHurtboxes(int slot, MtbHurtbox[] hurt) => 0;
    }
    public static class HitBridgeLogic { public static uint OwnerKeyId(in MtbHitbox h) => 0; }
    public static class InteractionPolicy { public static bool MayBreakWorld(int role) => false; }
    public static class InteractionPolicyHost
    {
        public static void ObserveItems(EngineSession s) { }
        public static int RoleOf(EngineSession s, int slot) => 0;
        public static bool ItemMayStrike(EngineSession s, in MtbHitbox h) => false;
    }
    public static class MeleeHeartCollector
    {
        public static void Reset() { }
        public static void Collect(Player p, EngineSession s) { }
    }
    public static class MeleeHeartActors
    {
        public static bool WorldSession(out EngineSession s) { s = null; return false; }
        public static bool HostIsNative(EngineSession s, Player p) => false;
    }
    public static class HostileHeartPolicy { public static bool PickupByTouch(bool touches) => false; }
    public static class HeartParticipantGlue { public static bool IsRegistryBody(Player p) => false; }
}
