// SPDX-License-Identifier: GPL-3.0-or-later
// Test-only substitutes for the mod classes the real HitBridge.cs / HitBridgeDummies.cs call but the suite does not compile (they need Terraria's
// NPC / Player internals, the engine DLL or the game's UI). Each one journals its call with its parameters, in call order, and returns a value
// that depends on those parameters: a bridge that passes a different flag, skips a call or reorders two changes the journal. The same file
// builds against the base sources, whose journal is the golden file the OFF journals of the new code must equal.
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Players;
using CpuBridge;

namespace MeleeTerraria
{
	public class MeleeTerraria : Terraria.ModLoader.Mod
	{
	}
}

namespace MeleeTerraria.Common.Players
{
	public class MeleePlayer : Terraria.ModLoader.ModPlayer
	{
		public GrabState Grab = new();
		public bool MeleeModeActive = true;
		public bool HostOwnsMovement, HostOwnsMovementExceptTongue;
	}
}

namespace MeleeTerraria.Common.Configs
{
	public static class CheatsConfig
	{
		public static bool Immune;
	}
}

namespace MeleeTerraria.Common.Terrasmash
{
	public static class TerrasmashSystem
	{
		public static TerrasmashMode Mode = TerrasmashMode.Terrasmash;
	}
}

namespace MeleeTerraria.Common.Engine
{
	/// <summary>Stand-in for EngineSession: the same role rules as the real one (HasOther / IsHuman / IsDummy / IsPlanned), scripted state.</summary>
	public sealed class EngineSession
	{
		public const int MaxItems = 64;
		public int Spawns;
		public bool HasFighter = true, LocalDetached;
		public CollisionMesh Mesh = new() { OriginPxX = 0, OriginPxY = 1000 };
		public MtbFighterState State;
		public readonly MtbFighterState[] OtherStates = new MtbFighterState[4];
		public readonly MtbItemState[] Items = new MtbItemState[MaxItems];
		public int ItemCount;
		public readonly bool[] Live = new bool[4];
		public readonly bool[] Human = new bool[4];
		public readonly bool[] Dummy = new bool[4];

		public bool HasOther(int slot) => slot > 0 && slot < 4 && Live[slot];

		public bool IsDummy(int slot) => HasOther(slot) && Dummy[slot];

		public bool IsHuman(int slot) => HasOther(slot) && Human[slot];

		public bool IsPlanned(int slot) => IsDummy(slot) || IsHuman(slot);
	}

	public static class EngineDriver
	{
		public static EngineSession Session { get; set; }
		public static bool CompanionsOnly;

		public static bool Active(Player p) => Session != null;

		/// <summary>The real formula: Melee units to Terraria pixels around the mesh origin.</summary>
		public static Vector2 UnitsToWorld(float ux, float uy)
			=> new(TileCollision.UnitsToPxX(ux, Session.Mesh.OriginPxX), TileCollision.UnitsToPxY(uy, Session.Mesh.OriginPxY));
	}
}

namespace MeleeTerraria.Common.Combat
{
	public class GrabState
	{
		public int Target = -1;
	}

	public static class NpcGrab
	{
		public static readonly HashSet<int> Held = new();

		public static void TryCatch(Player p, EngineSession s, in MtbHitbox h, HitBridgeConfig cfg, Func<Player, NPC, bool> hittable, Action<string> log)
			=> Journal.Add("NpcGrab.TryCatch slot=" + h.OwnerSlot + " kind=" + h.OwnerKind + " flags=" + h.Flags + " group=" + h.Group + " act=" + h.Activation);

		public static bool IsHeld(int whoAmI) => Held.Contains(whoAmI);

		public static bool HoldsVictimSub(int slot, int sub) => false;

		public static void AfterEngineStep(Player p, EngineSession s, HitBridgeConfig cfg, Action<string> log) { }

		public static void Disown() => Journal.Add("NpcGrab.Disown");

		public static void Reset()
		{
			Held.Clear();
			Journal.Add("NpcGrab.Reset");
		}
	}

	public static class NpcBury
	{
		public static bool TryBegin(EngineSession s, NPC npc, in MtbHitbox h, int ownerMotion, int launchAngle, int launchDir, HitBridgeConfig cfg, Action<string> log)
		{
			Journal.Add("NpcBury.TryBegin npc#" + npc.whoAmI + " slot=" + h.OwnerSlot + " motion=" + ownerMotion + " angle=" + launchAngle + " dir=" + launchDir);
			return false;
		}

		public static readonly HashSet<int> Buried = new();

		public static bool IsBuried(int whoAmI) => Buried.Contains(whoAmI);

		public static bool HitWhileBuried(NPC npc, float npcKnockback, HitBridgeConfig cfg, Action<string> log) => true;

		public static void AfterEngineStep(EngineSession s, HitBridgeConfig cfg, Action<string> log) { }

		public static void Disown() => Journal.Add("NpcBury.Disown");

		public static void Reset() => Journal.Add("NpcBury.Reset");
	}

	public static class NpcSwallow
	{
		public static void AfterEngineStep(Player p, EngineSession s, HitBridgeConfig cfg, Action<string> log) { }

		public static void Disown() => Journal.Add("NpcSwallow.Disown");

		public static void Reset() => Journal.Add("NpcSwallow.Reset");
	}

	public static class DeflectBridge
	{
		public static void AfterEngineStep(EngineSession s, HitBridgeConfig cfg, Action<string> log, bool slotsSynced)
			=> Journal.Add("DeflectBridge.AfterEngineStep slotsSynced=" + (slotsSynced ? 1 : 0));

		public static uint CounteredOf(int slot) => 0;

		public static void Disown() => Journal.Add("DeflectBridge.Disown");

		public static void ProjectilePostAI(Projectile projectile, HitBridgeProjectile source)
		{
		}

		public static void Reset() => Journal.Add("DeflectBridge.Reset");
	}

	public static class DeflectFacts
	{
		public static DeflectPolicy.Deflect Classify(Projectile p) => DeflectPolicy.Deflect.None;

		public static DeflectPolicy.Deflect Classify(NPC npc) => DeflectPolicy.Deflect.None;

		/// <summary>The scenario can mark an NPC type as a projectile-NPC (a contact shot).</summary>
		public static readonly HashSet<int> ProjectileNpcTypes = new();

		public static bool IsProjectileNpc(NPC npc) => ProjectileNpcTypes.Contains(npc.type);
	}

	public static class HitBridgeLava
	{
		public static bool Native => false;

		public static void AfterEngineStep(Player p, EngineSession s, HitBridgeConfig cfg) { }

		public static void Disown() => Journal.Add("HitBridgeLava.Disown");
	}

	/// <summary>
	/// The native queue (mtb_apply_hit) and the effects behind it: every Terraria hit the bridge hands the engine arrives here, with all the
	/// fields the DLL would read. This is where the suite sees an incoming hit, not at a permission.
	/// </summary>
	public static class HitEffectSources
	{
		/// <summary>The engine's counters per victim slot: a queued hit counts as applied at once.</summary>
		public static readonly uint[] Queued = new uint[4];

		/// <summary>nanahits: takes the hit instead (its fake engine, or the real mtb_apply_hit). Null in every other suite.</summary>
		public static Func<MtbIncomingHit, int> Forward;

		internal static int Apply(ref MtbIncomingHit hit)
		{
			Journal.Add("applyhit victim=" + hit.VictimSlot + " dmg=" + Journal.F(hit.Damage) + " kb=" + hit.KbAngle + "/" + hit.KbGrowth + "/" + hit.SetKb + "/" + hit.BaseKb
				+ " element=" + hit.Element + " src=" + Journal.F(hit.SrcX) + "," + Journal.F(hit.SrcY) + " vel=" + Journal.F(hit.SrcVelX) + "," + Journal.F(hit.SrcVelY)
				+ " flags=" + hit.Flags + " kind=" + hit.SourceKind + " index=" + hit.SourceIndex + " gen=" + hit.SourceGen + " frame=" + hit.ApplyFrame + " seq=" + hit.Seq);
			if (Forward != null)
				return Forward(hit);
			if ((uint)hit.VictimSlot < (uint)Queued.Length)
				Queued[hit.VictimSlot]++;
			return 0;
		}
	}

	public static class NpcHitEffects
	{
		internal const uint ElementFire = 1;

		internal static void Apply(NPC npc, uint element, int itemKind = -1, bool confusion = false, float npcPercent = 5f, bool human = true)
			=> Journal.Add("NpcHitEffects.Apply npc#" + npc.whoAmI + " element=" + element + " itemKind=" + itemKind + " confusion=" + (confusion ? 1 : 0)
				+ " percent=" + Journal.F(npcPercent) + " human=" + (human ? 1 : 0));
	}

	public static class NpcMeleeLaunch
	{
		public static void Apply(NPC npc, float damage, int angle, float bkb, float kbg, float setKb, int direction)
			=> Journal.Add("NpcMeleeLaunch.Apply npc#" + npc.whoAmI + " damage=" + Journal.F(damage) + " angle=" + angle + " kb=" + Journal.F(bkb) + "/" + Journal.F(kbg) + "/" + Journal.F(setKb) + " dir=" + direction);
	}

	public static class ItemsNpcNote
	{
		public static void AfterStrike(in MtbHitbox h, NPC npc, Vector2 hitPos)
			=> Journal.Add("ItemsNpcNote.AfterStrike npc#" + npc.whoAmI + " owner=" + h.OwnerKind + ":" + h.OwnerSlot + " uid=" + h.ItemUid);
	}

	public static class NpcMotion
	{
		public static bool TryLastStep(NPC npc, out Vector2 step)
		{
			step = Vector2.Zero;
			return false;
		}

		public static bool TryStep(NPC npc, out Vector2 step)
		{
			step = Vector2.Zero;
			return false;
		}

		public static void Update()
		{
		}
	}

	public static class ElementalNpcIdentity
	{
		public static uint GetSerial(NPC npc) => (uint)(5000 + npc.whoAmI);
	}

	public static class LocalParticipantRegistry
	{
		/// <summary>nanahits: the Player published for a slot. None in every other suite.</summary>
		public static Func<int, Player> Published;

		public static Player IdentityForSlot(int slot) => Published?.Invoke(slot);
	}

	public static class InteractionSpawn
	{
		public static InteractionPolicy.Spawn Of(IEntitySource source, out Projectile parent)
		{
			parent = null;
			return InteractionPolicy.Spawn.Other;
		}
	}

	/// <summary>The enemies' swing state of the local fighter. The scenarios only need it idle.</summary>
	public static class NpcSwing
	{
		public const int StartupFrames = DummySwing.StartupFrames;
		public const int ActiveFrames = DummySwing.ActiveFrames;
		public const int RecoveryFrames = DummySwing.RecoveryFrames;
		public const float EngageMargin = DummySwing.EngageMargin;

		public enum Phase { Idle, Startup, Active, Recovery }

		public static Phase PhaseOf(int whoAmI) => Phase.Idle;

		public static bool SweptNow(int whoAmI) => false;
	}

	/// <summary>The damage conversion. It records what the bridge asked and whether it asked for the human curve; the number carries that flag.</summary>
	public static class NpcDamageProfile
	{
		public static void Reset()
		{
		}

		public static void Snapshot()
		{
		}

		public static int VictimKey(NPC npc) => npc.whoAmI;

		public static bool TypeFlag(bool[] set, int type) => set != null && type >= 0 && type < set.Length && set[type];

		public static bool AnyDamageScale(HitBridgeConfig cfg) => true;

		public static int NormalizedDamage(NPC npc, float percent, HitBridgeConfig cfg, bool human)
		{
			int value = Math.Max(1, (int)Math.Round(percent * (human ? 2f : 1f)));
			Journal.Add("NpcDamageProfile.NormalizedDamage npc#" + npc.whoAmI + " percent=" + Journal.F(percent) + " human=" + (human ? 1 : 0) + " -> " + value);
			return value;
		}

		public static NPC Root(NPC npc) => npc;

		public static bool IsBossOrMiniboss(NPC npc) => npc.boss;
	}

	/// <summary>The reaction of an incoming hit. Light (the humanoid reaction) only for the human curve, so the flag reaches the applied hit.</summary>
	public static class IncomingHitReactions
	{
		public static bool BossOrMiniboss(NPC npc) => npc.boss;

		public static HitBridgeLogic.IncomingReaction ForNpc(NPC npc, HitBridgeConfig cfg, bool human = true)
		{
			Journal.Add("IncomingHitReactions.ForNpc npc#" + npc.whoAmI + " human=" + (human ? 1 : 0));
			return human ? HitBridgeLogic.IncomingReaction.Light : HitBridgeLogic.IncomingReaction.Normal;
		}

		public static HitBridgeLogic.IncomingReaction ForContactShot(int width, int height, float scale, HitBridgeConfig cfg, bool human = true)
		{
			Journal.Add("IncomingHitReactions.ForContactShot human=" + (human ? 1 : 0));
			return human ? HitBridgeLogic.IncomingReaction.Light : HitBridgeLogic.IncomingReaction.Normal;
		}

		public static HitBridgeLogic.IncomingReaction ForProjectile(Projectile projectile, int damage, HitBridgeConfig cfg, bool human = true)
		{
			Journal.Add("IncomingHitReactions.ForProjectile projectile#" + projectile.whoAmI + " damage=" + damage + " human=" + (human ? 1 : 0));
			return human ? HitBridgeLogic.IncomingReaction.Light : HitBridgeLogic.IncomingReaction.Normal;
		}
	}
}

// These fixtures have no local Terrarian. Fail immediately if an NPC-only scenario
// reaches the player strike path. The separate PvP suite drives the on/off policy.
namespace MeleeTerraria.Common.Combat
{
	internal static class TerrarianDuel
	{
		public static bool Active => false;
		public static bool Allows(Player p, EngineSession s, int slot) => false;
	}
	internal static class TerrarianGrab
	{
		public static void Cancel() { }
		public static void Step(Player p, EngineSession s) { }
		public static bool Owns(int slot) => false;
		public static bool InHand(Player p, Projectile shot) => false;
	}
	public static partial class HitBridge
	{
		private static void ResolvePlayerAttacks() { }
		private static void TryStrikePlayer(Player p, EngineSession s, in MtbHitbox h)
			=> throw new System.InvalidOperationException("Unexpected Terrarian hit");
	}
	public static partial class HitBridgeDummies
	{
		internal static void PlayerShot(Projectile shot, HitBridgeProjectile source) { }
		internal static bool HeldBack(Projectile shot, HitBridgeProjectile source) => false;
	}
}
