// SPDX-License-Identifier: GPL-3.0-or-later
// Synthetic Terraria surface for NpcHitEffects: only what Apply touches. BuffID values are Terraria's (checked against tModLoader.dll).
namespace Terraria
{
	public class NPC
	{
		public Microsoft.Xna.Framework.Vector2 position, velocity;
		public Microsoft.Xna.Framework.Vector2 Top => position;
		public bool noGravity;
		public bool HasBuff(int type) => Added.Any(a => a.Type == type);
		public int type, whoAmI, realLife = -1, life = 100, direction = 1, height = 42;
		public bool active = true, friendly, townNPC, dontTakeDamage, immortal, boss;
		public bool[] buffImmune = new bool[400];
		public List<(int Type, int Time)> Added = new();
		public void AddBuff(int type, int time) => Added.Add((type, time));
		// boss-hits-debuffs-team: what BossBurnNpc touches (Terraria's damage-over-time step) and the instant kill it may end with
		public int lifeMax = 1000, lifeRegen, Kills;
		public bool onFire, onFire2, shadowFlame;
		public Microsoft.Xna.Framework.Rectangle Hitbox => default;
		public void StrikeInstantKill() { Kills++; life = 0; }
		private readonly Dictionary<Type, object> _globals = new();
		// tModLoader's per-entity instance of a GlobalNPC (InstancePerEntity): the same object every time for one NPC.
		public T GetGlobalNPC<T>() where T : class, new()
		{
			if (!_globals.TryGetValue(typeof(T), out object g)) _globals[typeof(T)] = g = new T();
			return (T)g;
		}
	}
	public static class Main { public static NPC[] npc = new NPC[200]; public static uint GameUpdateCount; public static int netMode; }
	// boss-hits-debuffs-team: Terraria's floating numbers, recorded (the burn shows its damage as Terraria's own burn does: dot numbers)
	public static class CombatText
	{
		public static Microsoft.Xna.Framework.Color LifeRegenNegative;
		public static List<int> Shown = new();
		public static int NewText(Microsoft.Xna.Framework.Rectangle location, Microsoft.Xna.Framework.Color color, int amount, bool dramatic = false, bool dot = false)
		{
			Shown.Add(dot ? amount : -amount);
			return 0;
		}
	}
}
namespace Terraria.ID
{
	public static class BuffID { public const int Confused = 31, OnFire = 24, CursedInferno = 39, ShadowFlame = 153; }
	public static class NetmodeID { public const int SinglePlayer = 0, MultiplayerClient = 1, Server = 2; }
}
namespace MeleeTerraria.Common.Combat
{
	// Stand-in for NpcDamageProfile (its real worm/boss rules have their own tests): a boss flag (the root's too, as the real
	// IsBossOrMiniboss reads the shared-health root's boss flag) and the realLife root.
	internal static class NpcDamageProfile
	{
		public static bool BossPart(int type) => type == 99;
		public static bool IsBossOrMiniboss(Terraria.NPC npc) => npc.boss || (npc.realLife >= 0 && Terraria.Main.npc[npc.realLife]?.boss == true);
		public static Terraria.NPC Root(Terraria.NPC npc) => npc.realLife >= 0 ? Terraria.Main.npc[npc.realLife] : npc;
		// boss-hits-debuffs-team: the conversion's stand-in (the real one is checked by damage.csproj's BossBurn block): 0.3 % of the max
		// life per Melee point (the boss scale 3 / reference 10 / 100 hits of the defaults), rounded like NpcDamageNormalization; recorded.
		public static List<(Terraria.NPC Npc, float Melee, bool Human)> Calls = new();
		public static int NormalizedDamage(Terraria.NPC npc, float meleeDamage, HitBridgeConfig cfg, bool human = true)
		{
			Calls.Add((npc, meleeDamage, human));
			return meleeDamage <= 0 ? 0 : Math.Max(1, (int)Math.Round(npc.lifeMax * meleeDamage * 0.003, MidpointRounding.AwayFromZero));
		}
	}
	public class HitBridgeConfig { public static HitBridgeConfig Instance = new(); }
}

namespace Terraria.ModLoader
{
	public static class ModContent { public static int BuffType<T>() => 300; }
}
namespace MeleeTerraria.Common.Combat { public class Stunned { } }

namespace Microsoft.Xna.Framework
{
	public struct Vector2
	{
		public float X, Y;
		public Vector2(float x, float y) { X = x; Y = y; }
		public static Vector2 Zero => default;
		public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X-b.X,a.Y-b.Y);
		public static Vector2 operator *(Vector2 a, float b) => new(a.X*b,a.Y*b);
	}
	public struct Color { public static Color White => default; }
	public struct Rectangle { public int X, Y, Width, Height; }
}
namespace Microsoft.Xna.Framework.Graphics
{
	public enum SpriteEffects { None }
	public class Texture2D { public Microsoft.Xna.Framework.Vector2 Size() => new(32,32); }
	public class SpriteBatch
	{
		public int Draws;   // the status icons drawn over NPCs (row 78 round 2: must stay 0)
		public void Draw(Texture2D t, Microsoft.Xna.Framework.Vector2 p, object r, Microsoft.Xna.Framework.Color c,
			float rotation, Microsoft.Xna.Framework.Vector2 origin, float scale, SpriteEffects effects, float depth) { Draws++; }
	}
}
namespace Terraria.GameContent
{
	public static class TextureAssets
	{
		public class Asset { public Microsoft.Xna.Framework.Graphics.Texture2D Value = new(); }
		public static Asset[] Buff = new Asset[400];
	}
}
namespace Terraria.ModLoader
{
	public class GlobalNPC
	{
		public virtual bool InstancePerEntity => false;
		public virtual bool PreAI(Terraria.NPC npc) => true;
		public virtual void PostAI(Terraria.NPC npc) { }
		public virtual void PostDraw(Terraria.NPC npc, Microsoft.Xna.Framework.Graphics.SpriteBatch b,
			Microsoft.Xna.Framework.Vector2 p, Microsoft.Xna.Framework.Color c) { }
		// boss-hits-debuffs-team: the two hooks of Terraria's damage-over-time update (NPC.UpdateNPC: ResetEffects, then UpdateLifeRegen
		// inside UpdateNPC_BuffApplyDOTs, which returns before it while the NPC takes no damage)
		public virtual void ResetEffects(Terraria.NPC npc) { }
		public virtual void UpdateLifeRegen(Terraria.NPC npc, ref int damage) { }
		// tModLoader's GlobalType.Clone: a memberwise copy unless the global overrides it
		public virtual GlobalNPC Clone(Terraria.NPC from, Terraria.NPC to) => (GlobalNPC)MemberwiseClone();
	}
}
