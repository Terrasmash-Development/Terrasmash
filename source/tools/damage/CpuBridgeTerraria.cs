// SPDX-License-Identifier: GPL-3.0-or-later
// Test-only stand-in for the slice of Terraria / tModLoader that the real HitBridge.cs and HitBridgeDummies.cs touch (suite cpubridge).
// The mod does not compile tools/. Every effect the bridge has on Terraria lands here as a journal line (parameters and order), so the
// suite compares what the REAL bridge code did, not what a model of it would do. The same file builds against the base sources.
using System.Globalization;
using Microsoft.Xna.Framework;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace CpuBridge
{
	/// <summary>The suite's one journal: Terraria effects, mod substitutes and the native seams all append here, in call order.</summary>
	public static class Journal
	{
		public static readonly List<string> Lines = new();
		public static int Rolls;
		private static uint _lcg = 12345;

		public static void Clear()
		{
			Lines.Clear();
			Rolls = 0;
			_lcg = 12345;
		}

		public static void Add(string line) => Lines.Add(line);

		public static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

		/// <summary>The draw behind Main.DamageVar: deterministic in the ORDER of the calls, so a removed, added or moved draw changes every later number.</summary>
		public static int Roll(float dmg)
		{
			Rolls++;
			_lcg = unchecked(_lcg * 1664525u + 1013904223u);
			float frac = (_lcg >> 8) / (float)(1 << 24);
			int value = Math.Max(1, (int)Math.Round(dmg * (0.85f + 0.3f * frac)));
			Add("roll #" + Rolls + " raw=" + F(dmg) + " -> " + value);
			return value;
		}
	}
}

namespace Terraria
{
	public class Entity
	{
		public int whoAmI;
		public bool active;
		public Vector2 position, velocity;
		public int width, height;

		public Vector2 Center => new(position.X + width / 2f, position.Y + height / 2f);
		public Vector2 Bottom => new(position.X + width / 2f, position.Y + height);
	}

	public class NPC : Entity
	{
		public int type, life = 100, lifeMax = 100, damage, realLife = -1;
		public bool friendly, dontTakeDamage, immortal, townNPC, boss, noGravity;
		public float scale = 1f;
		public float[] ai = new float[4];

		public string TypeName => "npc" + type;

		public Rectangle getRect() => new((int)position.X, (int)position.Y, width, height);

		public delegate void HitInfoModifier(ref HitInfo info);

		public struct HitInfo
		{
			public int Damage;
			public bool Crit, HideCombatText;
			public float Knockback;
		}

		public struct HitModifiers
		{
			public float DefenseEffectiveness;
			public event HitInfoModifier ModifyHitInfo;

			public HitInfo ToHitInfo(float baseDamage, bool crit, float baseKnockback, bool damageVariation = false, float luck = 0f)
			{
				var info = new HitInfo { Damage = (int)baseDamage, Crit = crit, Knockback = baseKnockback };
				ModifyHitInfo?.Invoke(ref info);
				return info;
			}
		}

		public HitModifiers GetIncomingStrikeModifiers(DamageClass damageType, int direction, bool ignoreArmorDefense = false)
			=> new HitModifiers { DefenseEffectiveness = 1f };

		/// <summary>The strike itself: the journal line is what the suite reads. Life drops like Terraria's, no sound, no dust.</summary>
		public double StrikeNPC(HitInfo hit, bool fromNet = false, bool noPlayerInteraction = false)
		{
			CpuBridge.Journal.Add("strike npc#" + whoAmI + " type=" + type + " damage=" + hit.Damage + " kb=" + CpuBridge.Journal.F(hit.Knockback)
				+ " crit=" + (hit.Crit ? 1 : 0) + " hideText=" + (hit.HideCombatText ? 1 : 0) + " life " + life + "->" + Math.Max(0, life - hit.Damage));
			life -= hit.Damage;
			if (life <= 0)
				active = false;
			return hit.Damage;
		}

		public static void GetMeleeCollisionData(Rectangle victimHitbox, int npcIndex, ref int specialHitSetter, ref float damageMultiplier, ref Rectangle npcRect)
		{
		}
	}

	public class Player : Entity
	{
		public int statLife = 100, statLifeMax = 100, statLifeMax2 = 100, immuneTime;
		public bool dead, ghost, immune;
		private readonly Dictionary<Type, object> _mods = new();

		public Rectangle getRect() => new((int)position.X, (int)position.Y, width, height);

		public T GetModPlayer<T>() where T : ModPlayer, new()
		{
			if (!_mods.TryGetValue(typeof(T), out object o))
				_mods[typeof(T)] = o = new T();
			return (T)o;
		}

		public bool TryGetModPlayer<T>(out T result) where T : ModPlayer, new()
		{
			result = GetModPlayer<T>();
			return true;
		}
	}

	public class Projectile : Entity
	{
		public int type, damage, penetrate, aiStyle, extraUpdates, timeLeft = 100;
		public bool hostile, trap;
		public float rotation, scale = 1f;
		public float[] localAI = new float[3];
		public Vector2[] oldPos = new Vector2[10];
		private readonly Dictionary<Type, object> _globals = new();

		public string Name => "projectile" + type;

		/// <summary>Terraria's default test: the two rectangles overlap.</summary>
		public bool Colliding(Rectangle projHitbox, Rectangle targetHitbox) => projHitbox.Intersects(targetHitbox);

		public T GetGlobalProjectile<T>() where T : GlobalProjectile, new()
		{
			if (!_globals.TryGetValue(typeof(T), out object o))
				_globals[typeof(T)] = o = new T();
			return (T)o;
		}

		public bool TryGetGlobalProjectile<T>(out T result) where T : GlobalProjectile, new()
		{
			result = GetGlobalProjectile<T>();
			return true;
		}
	}

	public static class Main
	{
		public const int maxNPCs = 200, maxProjectiles = 1000, maxPlayers = 255;
		public static int myPlayer = 0, netMode = 0;
		public static bool dedServ;
		public static bool gameMenu, inFancyUI, ingameOptionsWindow;
		public static bool expertMode, masterMode;
		public static string SavePath = "";
		public static readonly NPC[] npc = MakeNpcs();
		public static readonly Projectile[] projectile = MakeProjectiles();
		public static readonly Player[] player = MakePlayers();

		public static Player LocalPlayer => player[myPlayer];

		public static DataStructures.GameModeData GameModeInfo;

		private static NPC[] MakeNpcs()
		{
			var a = new NPC[maxNPCs + 1];
			for (int i = 0; i < a.Length; i++)
				a[i] = new NPC { whoAmI = i };
			return a;
		}

		private static Projectile[] MakeProjectiles()
		{
			var a = new Projectile[maxProjectiles + 1];
			for (int i = 0; i < a.Length; i++)
				a[i] = new Projectile { whoAmI = i };
			return a;
		}

		private static Player[] MakePlayers()
		{
			var a = new Player[maxPlayers + 1];
			for (int i = 0; i < a.Length; i++)
				a[i] = new Player { whoAmI = i, active = i == 0, width = 20, height = 42 };
			return a;
		}

		/// <summary>The draw OfferContacts, OfferProjectiles and OfferTiles make. Journaled; the value depends on the order of the draws.</summary>
		public static int DamageVar(float dmg, float luck) => CpuBridge.Journal.Roll(dmg);

		/// <summary>Empties the world the scenarios fill (NPCs, projectiles, hooks), not the statics of the bridge.</summary>
		public static void ClearWorld()
		{
			for (int i = 0; i < npc.Length; i++)
				npc[i] = new NPC { whoAmI = i };
			for (int i = 0; i < projectile.Length; i++)
				projectile[i] = new Projectile { whoAmI = i };
			player[0] = new Player { whoAmI = 0, active = true, width = 20, height = 42 };
			Array.Clear(ID.TileID.Sets.TouchDamageImmediate);
			Collision.Reset();
			ModLoader.Hooks.Reset();
		}
	}

	public static class Collision
	{
		public struct HurtTile
		{
			public int type, x, y;
		}

		/// <summary>What the scenario puts under the dummies (type -1: nothing).</summary>
		public static HurtTile Tile = new() { type = -1 };
		public static bool Lava;

		public static void Reset()
		{
			Tile = new HurtTile { type = -1 };
			Lava = false;
		}

		public static HurtTile HurtTiles(Vector2 position, int width, int height, Player player) => Tile;

		public static bool LavaCollision(Vector2 position, int width, int height) => Lava;
	}

	public static class Utils
	{
		public static float Remap(float fromValue, float fromMin, float fromMax, float toMin, float toMax, bool clamped = true)
		{
			float t = (fromValue - fromMin) / (fromMax - fromMin);
			if (clamped)
				t = Math.Clamp(t, 0f, 1f);
			return toMin + (toMax - toMin) * t;
		}
	}
}

namespace Terraria.DataStructures
{
	public interface IEntitySource
	{
	}

	public class EntitySource_Parent : IEntitySource
	{
		public Entity Entity { get; }

		public EntitySource_Parent(Entity entity) => Entity = entity;
	}

	public struct GameModeData
	{
		public bool IsJourneyMode;
	}

	public class PlayerDeathReason
	{
		private readonly Entity _entity;

		public PlayerDeathReason(Entity entity) => _entity = entity;

		public bool TryGetCausingEntity(out Entity entity)
		{
			entity = _entity;
			return _entity != null;
		}
	}
}

namespace Terraria.GameContent.Creative
{
	public class CreativePowerManager
	{
		public static CreativePowerManager Instance = new();

		public T GetPower<T>() where T : new() => Cache<T>.Value;

		private static class Cache<T> where T : new()
		{
			public static readonly T Value = new();
		}
	}

	public static class CreativePowers
	{
		public class DifficultySliderPower
		{
			public float StrengthMultiplierToGiveNPCs = 1f;
		}
	}
}

namespace Terraria.ModLoader
{
	public class Logger
	{
		public void Info(object message) => CpuBridge.Journal.Add("log " + message);
	}

	public class Mod
	{
		public Logger Logger { get; } = new();
	}

	public class ModPlayer
	{
	}

	public class ModSystem
	{
	}

	public class DamageClass
	{
		public static readonly DamageClass Default = new();
	}

	/// <summary>The hooks of tModLoader the bridge asks. Open by default; a scenario can veto one to prove the bridge honours it.</summary>
	public static class Hooks
	{
		public static bool VetoNpc, VetoProjectile;

		public static void Reset()
		{
			VetoNpc = VetoProjectile = false;
		}
	}

	public static class NPCLoader
	{
		public static bool CanHitPlayer(NPC npc, Player target, ref int cooldownSlot)
		{
			CpuBridge.Journal.Add("hook NPCLoader.CanHitPlayer npc#" + npc.whoAmI + " player#" + target.whoAmI + " cooldown=" + cooldownSlot);
			return !Hooks.VetoNpc;
		}
	}

	public static class PlayerLoader
	{
		public static bool CanBeHitByNPC(Player player, NPC npc, ref int cooldownSlot)
		{
			CpuBridge.Journal.Add("hook PlayerLoader.CanBeHitByNPC player#" + player.whoAmI + " npc#" + npc.whoAmI);
			return true;
		}

		public static bool CanBeHitByProjectile(Player player, Projectile proj)
		{
			CpuBridge.Journal.Add("hook PlayerLoader.CanBeHitByProjectile player#" + player.whoAmI + " projectile#" + proj.whoAmI);
			return true;
		}
	}

	public static class ProjectileLoader
	{
		public static bool CanHitPlayer(Projectile proj, Player target)
		{
			CpuBridge.Journal.Add("hook ProjectileLoader.CanHitPlayer projectile#" + proj.whoAmI + " player#" + target.whoAmI);
			return !Hooks.VetoProjectile;
		}

		public static void ModifyDamageHitbox(Projectile proj, ref Rectangle hitbox)
		{
		}
	}

	public class GlobalProjectile
	{
		public virtual bool InstancePerEntity => false;

		public virtual bool? CanHitNPC(Projectile projectile, NPC target) => null;

		public virtual void ModifyHitNPC(Projectile projectile, NPC target, ref NPC.HitModifiers modifiers)
		{
		}

		public virtual void PostAI(Projectile projectile)
		{
		}

		public virtual void OnSpawn(Projectile projectile, IEntitySource source)
		{
		}

		public virtual void OnKill(Projectile projectile, int timeLeft)
		{
		}
	}

	public static class ModContent
	{
		private static readonly Dictionary<Type, object> Instances = new();

		public static T GetInstance<T>() where T : class
		{
			if (!Instances.TryGetValue(typeof(T), out object o))
				Instances[typeof(T)] = o = Activator.CreateInstance(typeof(T));
			return (T)o;
		}
	}
}

namespace Terraria.ModLoader.Config
{
	public enum ConfigScope { ClientSide }

	public abstract class ModConfig
	{
		public abstract ConfigScope Mode { get; }

		public virtual void OnLoaded()
		{
		}
	}

	public class HeaderAttribute(string name) : Attribute
	{
	}

	public class RangeAttribute : Attribute
	{
		public RangeAttribute(float min, float max)
		{
		}

		public RangeAttribute(int min, int max)
		{
		}
	}

	public class IncrementAttribute(float value) : Attribute
	{
	}
}
