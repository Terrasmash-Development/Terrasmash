// SPDX-License-Identifier: GPL-3.0-or-later
// Synthetic host: production AutoAimSystem is linked unchanged. No game executable or user profile is opened.
// cpu-focus phase A: the production CPU glue (AutoAimSystem.CpuFocus.cs) names the engine's state struct; here it is the harness' State.
global using MtbFighterState = MeleeTerraria.Common.Engine.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
namespace Terraria.DataStructures { public interface IEntitySource { } public class EntitySource_Parent : IEntitySource { public object Entity; } }
namespace Microsoft.Xna.Framework
{
    public struct Vector2(float x, float y)
    {
        public float X = x, Y = y;
        public static Vector2 Zero => new();
        public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.X + b.X, a.Y + b.Y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X - b.X, a.Y - b.Y);
        public float Length() => MathF.Sqrt(X * X + Y * Y);
        public static Vector2 operator *(Vector2 a, float b) => new(a.X * b, a.Y * b);
        public static Vector2 operator /(Vector2 a, float b) => new(a.X / b, a.Y / b);
        public static Vector2 Transform(Vector2 a, Matrix m) => a;
    }
    public struct Matrix { }
    public class GameTime { }
    public struct Rectangle(int x, int y, int width, int height) { public int X = x, Y = y, Width = width, Height = height; }
    // FNA's Color arithmetic (constructors clamp and truncate; operator * truncates each channel).
    public struct Color
    {
        public byte R, G, B, A;
        public Color(int r, int g, int b) : this(r, g, b, 255) { }
        public Color(int r, int g, int b, int a) { R = (byte)Math.Clamp(r, 0, 255); G = (byte)Math.Clamp(g, 0, 255); B = (byte)Math.Clamp(b, 0, 255); A = (byte)Math.Clamp(a, 0, 255); }
        public Color(float r, float g, float b, float a) { R = (byte)Math.Clamp(r * 255f, 0f, 255f); G = (byte)Math.Clamp(g * 255f, 0f, 255f); B = (byte)Math.Clamp(b * 255f, 0f, 255f); A = (byte)Math.Clamp(a * 255f, 0f, 255f); }
        public static Color operator *(Color c, float s) => new((int)(c.R * s), (int)(c.G * s), (int)(c.B * s), (int)(c.A * s));
        public static Color Black => new(0, 0, 0);
        public static Color White => new(255, 255, 255);
        // FNA's Color.Lerp: the amount is clamped to 0..1, every channel is MathHelper.Lerp truncated to int (checked against the shipped FNA.dll
        // for the four port tints in tests-r3b/lerp-probe).
        public static Color Lerp(Color value1, Color value2, float amount)
        {
            amount = MathHelper.Clamp(amount, 0, 1);
            return new((int)MathHelper.Lerp(value1.R, value2.R, amount), (int)MathHelper.Lerp(value1.G, value2.G, amount),
                (int)MathHelper.Lerp(value1.B, value2.B, amount), (int)MathHelper.Lerp(value1.A, value2.A, amount));
        }
    }
    public static class MathHelper
    {
        public const float TwoPi = (float)(Math.PI * 2.0), Pi = (float)Math.PI;
        public static float Clamp(float value, float min, float max) => value > max ? max : value < min ? min : value;
        public static float Lerp(float value1, float value2, float amount) => value1 + (value2 - value1) * amount;
    }
}
namespace Microsoft.Xna.Framework.Graphics
{
    public enum SpriteEffects { None }
    // Vanilla Images/UI/LockOn_Cursor is 40x28: fill frame (0,0,40,12) and outline frame (0,16,40,12), all opaque pixels white.
    public class Texture2D { public int Width = 40, Height = 28; }
    public class SpriteBatch
    {
        public readonly List<(Vector2 Position, Color Color, Vector2 Scale, Texture2D Texture, Rectangle Rect, float Angle, Vector2 Origin)> Lines = new();
        public void Draw(Texture2D tex, Vector2 from, Rectangle rect, Color color, float angle, Vector2 origin, Vector2 scale, SpriteEffects effects, float depth)
            => Lines.Add((from, color, scale, tex, rect, angle, origin));
    }
}
namespace Microsoft.Xna.Framework.Input
{
    public enum Keys { O, U, P, F1, F2, F3 }
    public class KeyboardState(params Keys[] held) { public bool IsKeyDown(Keys key) => held.Contains(key); }
}
namespace Terraria
{
    public class NPC
    {
        private readonly Dictionary<Type, Terraria.ModLoader.GlobalNPC> globals = new();
        public T GetGlobalNPC<T>() where T : Terraria.ModLoader.GlobalNPC, new()
        {
            if (MissingGlobals || MissingGrabLease && typeof(T) == typeof(MeleeTerraria.Common.Combat.NpcGrabLease)) throw new KeyNotFoundException(typeof(T).FullName);
            if (!globals.TryGetValue(typeof(T), out var value)) globals[typeof(T)] = value = new T();
            return (T)value;
        }
        public bool MissingGlobals, MissingGrabLease;
        public bool TryGetGlobalNPC<T>(out T result) where T : Terraria.ModLoader.GlobalNPC, new()
        { if (MissingGlobals || MissingGrabLease && typeof(T) == typeof(MeleeTerraria.Common.Combat.NpcGrabLease)) { result = null; return false; } result = GetGlobalNPC<T>(); return true; }
        public int type, whoAmI, width = 16, height = 16, life = 100, lifeMax = 100, realLife = -1;
        public bool active, friendly, townNPC, boss, immortal, dontTakeDamage, chaseable = true;
        // cpu-focus phase A: Terraria's own critter flag (a get-only property there); the harness sets it to build a critter that CanBeChasedBy would still accept.
        public bool CountsAsACritter;
        public int BossHead = -1;
        public Vector2 position;
        public Vector2 Center => position + new Vector2(width / 2f, height / 2f);
        public bool CanBeChasedBy() => active && life > 0 && lifeMax > 5 && !friendly && !immortal && !dontTakeDamage && chaseable;
        public int GetBossHeadTextureIndex() => BossHead;
    }
    // R21: a Terraria character with its own ModPlayer instances (tModLoader creates one per Player object).
    public class Player
    {
        private readonly Dictionary<Type, Terraria.ModLoader.ModPlayer> mods = new();
        public T GetModPlayer<T>() where T : Terraria.ModLoader.ModPlayer, new()
        {
            if (!mods.TryGetValue(typeof(T), out var value)) mods[typeof(T)] = value = new T();
            return (T)value;
        }
    }
    public static class Main
    {
        public static Player LocalPlayer = new();
        public const int maxNPCs = 200;
        public static NPC[] npc = Enumerable.Range(0, 200).Select(i => new NPC { whoAmI = i }).ToArray();
        public static bool gameMenu, drawingPlayerChat, editSign, editChest, blockInput, hideUI, hasFocus = true;
        public static int netMode, screenWidth = 1920, screenHeight = 1080;
        public static KeyboardState keyState = new();
        public static Vector2 screenPosition;
        public static View GameViewMatrix = new();
        public static SpriteBatch spriteBatch = new();
        // Obstacle ranking (AutoAimSystem.Obstacles): an empty world, so a blocked LOS ranks as one obstacle.
        public static uint GameUpdateCount;
        public static int maxTilesX = 8400, maxTilesY = 2400;
        public static TileMap tile = new();
        public static bool[] tileSolid = new bool[1], tileSolidTop = new bool[1];
        // U20: the vanilla lock-on yellow (Main.cs) and the draw clock.
        public static Color OurFavoriteColor = new(255, 231, 69);
        public static float GlobalTimeWrappedHourly;
        // ANS R3: this client's chat log. Main.NewText only writes it (no packet, no other player), so the harness records every call.
        public static readonly List<(string Text, Color Color)> Chat = new();
        public static void NewText(string newText, Color color) => Chat.Add((newText, color));
    }
    public struct Tile { public bool HasUnactuatedTile; public ushort TileType; }
    public class TileMap { public Tile this[int x, int y] => default; }
    public class View { public Matrix TransformationMatrix; public Vector2 Zoom = new(1, 1); }
    public static class Collision
    {
        public static readonly HashSet<int> Blocked = new();
        public static int Rays;
        public static bool CanHitLine(Vector2 a, int w, int h, Vector2 b, int nw, int nh) { Rays++; return !Blocked.Contains((int)b.X); }
    }
    public static class Utils
    {
        public static readonly List<(string Text, Vector2 Position, Color Color)> Labels = new();
        public static Vector2 DrawBorderString(SpriteBatch sb, string text, Vector2 at, Color color, float scale = 1f, float anchorx = 0f, float anchory = 0f, int maxCharactersDisplayed = -1)
        { Labels.Add((text, at, color)); return default; }
        // R21 review L2: the hint's allocation-free call. Records the anchor point and the origin it was centred with.
        public static Vector2 LastLabelOrigin;
        public static void DrawBorderStringFourWay(SpriteBatch sb, ReLogic.Graphics.DynamicSpriteFont font, string text, float x, float y,
            Color textColor, Color borderColor, Vector2 origin, float scale = 1f)
        { Labels.Add((text, new Vector2(x, y), textColor)); LastLabelOrigin = origin; }
        // Same maths as the Terraria.Utils helpers the lock-on drawing uses.
        public static Vector2 Size(this Rectangle r) => new(r.Width, r.Height);
        public static Color MultiplyRGBA(this Color first, Color second)
            => new((byte)((float)(first.R * second.R) / 255f), (byte)((float)(first.G * second.G) / 255f), (byte)((float)(first.B * second.B) / 255f), (byte)((float)(first.A * second.A) / 255f));
        public static Vector2 RotatedBy(this Vector2 spinningpoint, double radians, Vector2 center = default)
        {
            float cos = (float)Math.Cos(radians), sin = (float)Math.Sin(radians);
            Vector2 v = spinningpoint - center, result = center;
            result.X += v.X * cos - v.Y * sin;
            result.Y += v.X * sin + v.Y * cos;
            return result;
        }
    }
}
namespace Terraria.GameContent
{
    public class Asset<T> where T : new() { public T Value = new(); }
    public static class TextureAssets { public static Asset<Texture2D> MagicPixel = new(), LockOnCursor = new(); }
    public static class FontAssets { public static Asset<ReLogic.Graphics.DynamicSpriteFont> MouseText = new(); }
}
namespace ReLogic.Graphics
{
    // 10 px per character, 22 px high; counts its calls so the harness can see the hint measured once.
    public class DynamicSpriteFont
    {
        public int Measures;
        public Vector2 MeasureString(string text) { Measures++; return new(text.Length * 10f, 22f); }
    }
}
namespace Terraria.Localization
{
    // The part of tModLoader's LocalizedText the mod uses: the text and Format (string.Format over the port number).
    public class LocalizedText(string key, string value, bool fromHjson)
    {
        public readonly string Key = key, Value = value;
        public readonly bool FromHjson = fromHjson;
        public string Format(object arg0) => string.Format(Value, arg0);
    }
}
namespace Terraria.GameInput
{
    public enum InputMode { Keyboard }
}
namespace Terraria.ID
{
    public static class NetmodeID { public const int SinglePlayer = 0; }
    public static class NPCID
    {
        public const int Mothron = 10, Paladin = 11, WyvernHead = 12, IceGolem = 13, SandElemental = 14,
            GoblinSummoner = 15, PirateCaptain = 16, PirateShip = 17, PirateShipCannon = 18,
            MartianSaucerCore = 19, BloodNautilus = 20, BigMimicCorruption = 21, BigMimicCrimson = 22,
            BigMimicHallow = 23, DD2DarkMageT1 = 24, DD2DarkMageT3 = 25, DD2OgreT2 = 26, DD2OgreT3 = 27, DungeonGuardian = 28;
        // cpu-focus phase A: the target dummy (the real id is 488).
        public const int TargetDummy = 488;
        public static class Sets { public static bool[] ShouldBeCountedAsBoss = new bool[600]; public static int[] BossHeadTextures = Enumerable.Repeat(-1, 600).ToArray();   // cpu-focus phase A: 600 so the target dummy's id (488) is a valid index, as in Terraria
            // cpu-focus phase A: the citizen lists the hit bridge's exclusion reads.
            public static bool[] ActsLikeTownNPC = new bool[200], IsTownPet = new bool[200], IsTownSlime = new bool[200], IsTownChild = new bool[200], CountsAsCritter = new bool[200]; }
    }
}
namespace Terraria.ModLoader
{
    public class GlobalNPC
    {
        public virtual bool InstancePerEntity => false;
        public virtual void OnSpawn(Terraria.NPC npc, Terraria.DataStructures.IEntitySource source) { }
    }
    // ANS R3: GetLocalization("A.B") is the text "Mods.MeleeTerraria.A.B" of the mod's real en-US hjson (the file the .tmod ships, parsed by the real
    // Hjson reader and flattened like tModLoader's loader); the code's default text applies only when the hjson lacks the key (FromHjson false).
    public class Mod
    {
        public static readonly List<Terraria.Localization.LocalizedText> Texts = new();
        private static readonly Lazy<Dictionary<string, string>> English = new(() =>
        {
            string file = System.Reflection.CustomAttributeExtensions.GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>(typeof(Mod).Assembly)
                .First(a => a.Key == "EnglishHjson").Value;
            var all = new Dictionary<string, string>();
            Flatten("Mods.MeleeTerraria", (Hjson.JsonObject)Hjson.HjsonValue.Load(file), all);
            return all;
        });
        private static void Flatten(string prefix, Hjson.JsonObject node, Dictionary<string, string> into)
        {
            foreach (var entry in node)
            {
                if (entry.Value is Hjson.JsonObject child) Flatten(prefix + "." + entry.Key, child, into);
                else into[prefix + "." + entry.Key] = entry.Value.ToValue()?.ToString() ?? "";
            }
        }
        public Terraria.Localization.LocalizedText GetLocalization(string key, Func<string> makeDefaultValue = null)
        {
            string full = "Mods.MeleeTerraria." + key;
            bool found = English.Value.TryGetValue(full, out string value);
            var text = new Terraria.Localization.LocalizedText(full, found ? value : makeDefaultValue?.Invoke() ?? full, found);
            Texts.Add(text);
            return text;
        }
    }
    public class ModPlayer
    {
        public virtual void SaveData(IO.TagCompound tag) { }
        public virtual void LoadData(IO.TagCompound tag) { }
    }
    public class ModSystem
    {
        public Mod Mod = new();
        public virtual void Load() { } public virtual void Unload() { } public virtual void OnWorldUnload() { }
        public virtual void ModifyInterfaceLayers(List<Terraria.UI.GameInterfaceLayer> layers) { }
        public virtual void UpdateUI(GameTime gameTime) { }
    }
    public class ModKeybind(string key)
    {
        public List<string> Assigned = new() { key }; public bool Current;
        public List<string> GetAssignedKeys(Terraria.GameInput.InputMode mode) => Assigned;
    }
    public static class KeybindLoader
    {
        public static readonly Dictionary<string, ModKeybind> Binds = new();
        public static ModKeybind RegisterKeybind(Mod mod, string name, Keys key) => Binds[name] = new(key.ToString());
    }
    public static class ModContent { public static T GetInstance<T>() where T : new() => Instance<T>.Value; }
    public static class Instance<T> where T : new() { public static T Value = new(); }
}
namespace Terraria.ModLoader.IO
{
    // The part of tModLoader's TagCompound the saves use: key -> value, ContainsKey, GetInt.
    public class TagCompound : Dictionary<string, object> { public int GetInt(string key) => (int)this[key]; }
}
namespace Terraria.UI
{
    public enum InterfaceScaleType { None }
    public class GameInterfaceLayer { public string Name; }
    public class LegacyGameInterfaceLayer : GameInterfaceLayer
    {
        public Func<bool> Draw;
        public LegacyGameInterfaceLayer(string name, Func<bool> draw, InterfaceScaleType scale) { Name = name; Draw = draw; }
    }
}
namespace MeleeTerraria.Common.Configs
{
    public class EngineConfig
    {
        public static bool Enabled = true;
        public bool ShowAutoAimMarker = true;
        public Input.GamepadButtons AutoAimToggleButton = Input.GamepadButtons.DPadDown;
        public Input.GamepadButtons AutoAimLeftButton = Input.GamepadButtons.DPadLeft;
        public Input.GamepadButtons AutoAimRightButton = Input.GamepadButtons.DPadRight;
    }
}
namespace MeleeTerraria.Common.Input
{
    public static class MeleeControls { public static bool ControllersDirect = true; public static int LastControllerIndex; }
    public static class MeleeGamepads
    {
        public static bool LastPollFocused = true;
        public static readonly GamepadSample[] Pads = Enumerable.Range(0, 4).Select(_ => new GamepadSample { Connected = true }).ToArray();
        public static GamepadSample Get(int index) => Pads[index];
    }
    public static class MeleeCursorSystem { public static bool Active; }
}
namespace MeleeTerraria.Common.Engine
{
    public class Mesh { public int OriginPxX = 1000, OriginPxY = 1000; }
    public struct State { public int Exists, CharKind, ActionState; public float PosX, PosY, Facing; }
    // cpu-focus phase A: the fields of the engine's item record the article guard reads.
    public struct MtbItemState { public uint Uid; public int Kind, OwnerSlot, Held; }
    // cpu-focus phase A: the optional v2.20 export that names the fighter holding an article (the harness picks the answer).
    public static class NativeItems { public static int Holder = -1; public static bool Has = true; public static int HolderOf(uint uid, int unknown) => Has ? Holder : unknown; }
    public class EngineSession
    {
        public Mesh Mesh = new(); public int Spawns; public State State; public State[] OtherStates = new State[4];
        // cpu-focus phase A: the item snapshot of the last step (the CPU aim's article guard reads it); the real list holds at most 64.
        public readonly MtbItemState[] Items = new MtbItemState[64];
        public int ItemCount;
        public bool LocalDetached, HasFighter = true, Ready = true;
        public bool HasOther(int slot) => OtherStates[slot].Exists == 1;
        // R21/R29 tests: a slot can be planned as a CPU dummy instead of a local human.
        public readonly bool[] Cpu = new bool[4];
        public bool IsHuman(int slot) => !Cpu[slot];
        public bool IsDummy(int slot) => Cpu[slot];
    }
    public static class EngineDriver
    {
        public static EngineSession Session;
        public static Vector2 UnitsToWorld(float x, float y) => new(Session.Mesh.OriginPxX + x * 3.5f, Session.Mesh.OriginPxY - y * 3.5f);
    }
    public static class LocalPads
    {
        public static readonly int[] Controllers = { 0, 1, 2, 3 };
        public static int ControllerOfSlot(int slot) => Controllers[slot];
    }
    public static class NativeAutoAim
    {
        public static bool Available = true;
        public static readonly (bool Enabled, float X, float Y)[] Targets = new (bool, float, float)[4];
        public static int Set(int slot, bool enabled, float x = 0, float y = 0) { Targets[slot] = (enabled, x, y); return 0; }
    }
    // R21 turn wire: the optional v2.45 export. Absent (Available false), Set does nothing, like the real binding.
    public static class NativeArticleTurn
    {
        public static bool Available = true;
        public static readonly bool[] On = new bool[4];
        public static int Sent;
        public static int Set(int slot, bool enabled) { if (!Available) return -1; On[slot] = enabled; Sent++; return 0; }
    }
}
namespace MeleeTerraria.Common.Combat
{
    // R21 turn wire: the one General - Hit Bridge option the aim reads.
    public class HitBridgeConfig { public bool TurnTowardTargetWhenFiring = true; }
}
namespace MeleeTerraria.Common.Combat
{
    // G4 (R29) host adapter, reduced to its Aim question over the linked Terraria-free InteractionPolicy (same RoleOf rule).
    // The real local player is Main.LocalPlayer unless the test marks it as an ephemeral identity.
    public static class LocalParticipantRegistry
    {
        public static bool LocalIsEphemeral;
        public static bool IsRealLocal(Terraria.Player player) => player != null && ReferenceEquals(player, Terraria.Main.LocalPlayer) && !LocalIsEphemeral;
    }
    public static class InteractionPolicyHost
    {
        public static bool MeetsNpcs(Engine.EngineSession s, int slot, InteractionPolicy.Operation op)
            => InteractionPolicy.FighterAndNpc(slot == 0 ? InteractionPolicy.Role.Human : s == null ? InteractionPolicy.Role.Unknown
                : InteractionPolicy.RoleOf(slot, s.HasOther(slot), s.IsHuman(slot), s.IsDummy(slot)), op).Allowed;
    }
}
namespace MeleeTerraria.Common.Modes { public static class MatchEnvironmentSystem { public static bool TimeFrozen; } }
namespace MeleeTerraria.Common.Physics { public static class MeleeUnits { public const float ToPixels = 3.5f; } }
namespace MeleeTerraria.Common.Debug
{
    public static class LabSystem { public static bool AcceptsRealInput = true; }
    public static class LabScript { public static bool Driving; }
}
namespace MeleeTerraria.Common.UI.Css { public static class CssMatchStart { public static bool InputLocked; } }
namespace MeleeTerraria.Common.UI.Hud
{
    public static class HudSystem { public static int[] Map = { 2, 0, 3, 1 }; public static int PortOf(int slot) => Map[slot]; }
}
namespace MeleeTerraria.Common.Combat
{
    // G18: the look AutoAimSystem reads. The mod's NpcGrabLease is not in this project. View starts Normal (free, grabbed,
    // star, buried). A test sets Hidden or Egg for a swallow; Release puts it back, which is when the enemy can be marked again.
    public class NpcGrabLease : Terraria.ModLoader.GlobalNPC
    {
        public enum Look : byte { Normal, Hidden, Egg, Buried }
        public Look View { get; set; }
        public void Release(Terraria.NPC npc) { View = Look.Normal; }
    }
}
namespace MeleeTerraria.Common.BossRush
{
    // AutoAimSystem already calls this gate (paused world off, a running boss rush still aims). Same predicate as BossFleeRules.AutoAimWorldGate.
    public static class AutoAimWorldGate
    {
        public static bool Allows(bool timeFrozen, bool bossRushRunning) => !timeFrozen || bossRushRunning;
    }
    public static class BossRushSystem { public static bool Running; }
}

// autoaim-self: Info lines are kept (the "[autoaim] Pn Auto Aim: ON|OFF" log of every aim change is checked by the Transitions suite).
namespace MeleeTerraria { public class MeleeTerraria { public TestLogger Logger = new(); } public class TestLogger { public readonly List<string> Infos = new(); public void Warn(string message) { } public void Info(string message) => Infos.Add(message); } }
