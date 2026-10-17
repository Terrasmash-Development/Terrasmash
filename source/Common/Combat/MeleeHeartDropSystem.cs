// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.LootSimulation;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Replaces vanilla heart spawns while a Melee session is authoritative.
	/// Mana stars and every other loot call stay on the original NewItem sites.
	/// The vanilla 1/6 branch still consumes its RNG and then its heart NewItem is swallowed,
	/// so this policy's single Next(3) is the only heart roll.
	/// </summary>
	public sealed class MeleeHeartDropSystem : ModSystem
	{
		private static readonly Guid ExpectedMvid = new("033e87cd-cefe-4dc6-a1fb-e14aa938bbb2");
		private ILHook _common, _special;
		private Hook _simulator;
		private static int _simulation;
		private static bool _loaded;
		private static Action<string> _warn;

		public static int SuppressedSites { get; private set; }
		public static int HeartRolls { get; private set; }
		public static int HeartSpawns { get; private set; }
		public static bool Installed => _loaded && SuppressedSites > 0;

		/// <summary>Lab injection. Production leaves this null and uses Main.rand after vanilla loot.</summary>
		public static Func<int, int> RngOverride { get; set; }

		private delegate int NewItemFn(IEntitySource source, int x, int y, int width, int height, int type, int stack, bool noBroadcast, int prefix, bool noGrabDelay, bool reverseLookup);
		private delegate bool SimOrig(LootSimulator self, int npcNetId, int timesMultiplier, out string outputText);
		private delegate bool SimHook(SimOrig orig, LootSimulator self, int npcNetId, int timesMultiplier, out string outputText);

		public override void Load()
		{
			try
			{
				_loaded = false;
				SuppressedSites = 0;
				_warn = message => Mod.Logger.Warn(message);
				if (typeof(NPC).Module.ModuleVersionId != ExpectedMvid)
					throw new InvalidOperationException("Unsupported Terraria loot assembly");
				MethodInfo common = typeof(NPC).GetMethod("NPCLoot_DropCommonLifeAndMana", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
				MethodInfo special = typeof(NPC).GetMethod("NPCLoot_DropHeals", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
				if (common == null || special == null) throw new MissingMethodException("Vanilla heart loot methods are missing");
				_common = new ILHook(common, SuppressHeartSites);
				_special = new ILHook(special, SuppressHeartSites);
				if (SuppressedSites < 1) throw new InvalidOperationException("No vanilla heart NewItem site matched");
				On_NPC.NPCLoot += AfterLoot;
				MethodInfo sim = typeof(LootSimulator).GetMethod("TryGettingLootFor", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				if (sim != null) _simulator = new Hook(sim, (SimHook)DuringSimulation);
				_loaded = true;
			}
			catch (Exception e)
			{
				UnloadHooks();
				Mod.Logger.Warn("[healing] Heart policy disabled: " + e.Message);
			}
		}

		public override void Unload()
		{
			On_NPC.NPCLoot -= AfterLoot;
			UnloadHooks();
			RngOverride = null;
			_warn = null;
		}

		private void UnloadHooks()
		{
			_common?.Dispose();
			_special?.Dispose();
			_simulator?.Dispose();
			_common = _special = null;
			_simulator = null;
			_loaded = false;
			_simulation = 0;
		}

		private static bool DuringSimulation(SimOrig orig, LootSimulator self, int npcNetId, int timesMultiplier, out string outputText)
		{
			_simulation++;
			try { return orig(self, npcNetId, timesMultiplier, out outputText); }
			finally { _simulation--; }
		}

		private static void AfterLoot(On_NPC.orig_NPCLoot orig, NPC self)
		{
			orig(self);
			try { Consider(self); }
			catch (Exception e) { _warn?.Invoke("[healing] Heart policy skipped a death: " + e.Message); }
		}

		/// <summary>Single-player Melee session only. Clients, servers and the loot simulator keep vanilla hearts.</summary>
		public static bool Authoritative
			=> _simulation == 0 && Installed && Main.netMode == NetmodeID.SinglePlayer && !Main.gameMenu
				&& MeleeHeartActors.WorldSession(out _);

		public static void Consider(NPC npc)
		{
			if (npc == null || !Authoritative) return;
			if (BossRush.RunSideEffects.SuppressesHeartPolicy(BossRush.BossRushSystem.Running)) return;   // br-worms-loot: a Boss Rush leaves no hearts behind
			HostileHeartIdentity id = npc.GetGlobalNPC<HostileHeartIdentity>();
			if (id == null) return;
			HostileHeartPolicy.Decision decision = HostileHeartPolicy.Decide(
				id.AlreadyDecidedThisLife, IsHostile(npc), SomeoneNeeds(), NextBound, ModContent.GetInstance<Common.Configs.EngineConfig>().HeartDropDenominator);
			if (!decision.Commit) return;
			id.Commit(decision.Rolled, decision.Drop);
			if (decision.Rolled) HeartRolls++;
			if (!decision.Drop) return;
			Item.NewItem(npc.GetSource_Loot(), (int)npc.position.X, (int)npc.position.Y, npc.width, npc.height,
				HostileHeartPolicy.HeartItemId, 1, false, 0, false, false);
			HeartSpawns++;
		}

		private static int NextBound(int bound)
			=> RngOverride != null ? RngOverride(bound) : Main.rand.Next(bound);

		private static bool IsHostile(NPC npc)
		{
			int type = npc.type;
			return HostileHeartPolicy.IsHostile(
				npc.friendly,
				npc.townNPC,
				InSet(NPCID.Sets.CountsAsCritter, type),
				type == NPCID.TargetDummy,
				InSet(NPCID.Sets.ProjectileNPC, type),
				_simulation != 0);
		}

		private static bool InSet(bool[] set, int type) => set != null && (uint)type < (uint)set.Length && set[type];

		private static bool SomeoneNeeds()
		{
			if (!MeleeHeartActors.WorldSession(out EngineSession session)) return false;
			Span<HostileHeartPolicy.HumanNeed> people = stackalloc HostileHeartPolicy.HumanNeed[8];
			int count = 0;
			for (int slot = 0; slot < MeleeCore.MaxSlots && count < people.Length; slot++)
			{
				if (!MeleeHeartActors.Connected(session, slot)) continue;
				if (MeleeHealingNative.Read(slot, 0, out MeleeHealingNative.State hp) < 0) continue;
				int percent = 0;
				bool percentAllowed = true;
				if (MeleeModesNative.ReadSlotMatch(slot, out MeleeModesNative.MtbSlotMatch match) >= 0)
					percent = match.DamageInt;
				people[count++] = HostileHeartPolicy.Melee(true, hp.Alive != 0, hp.UsesHp != 0, hp.HpLeft, hp.HpMax, percent, percentAllowed);
			}
			for (int i = 0; i < Main.maxPlayers && count < people.Length; i++)
			{
				Player player = Main.player[i];
				if (player == null || !player.active || HeartParticipantGlue.IsRegistryBody(player)) continue;
				if (i == Main.myPlayer && MeleeHeartActors.HostIsNative(session, player)) continue;
				people[count++] = HostileHeartPolicy.Terrarian(true, !player.dead, player.statLife, player.statLifeMax2);
			}
			return HostileHeartPolicy.AnyoneNeeds(people[..count]);
		}

		private static void SuppressHeartSites(ILContext il)
		{
			var cursor = new ILCursor(il);
			while (cursor.TryGotoNext(MoveType.Before, IsHeartNewItem))
			{
				cursor.Remove();
				cursor.EmitDelegate<NewItemFn>(SuppressOrKeep);
				SuppressedSites++;
			}
		}

		private static bool IsHeartNewItem(Instruction instruction)
		{
			if (instruction.OpCode != OpCodes.Call || instruction.Operand is not MethodReference method || method.Name != "NewItem")
				return false;
			Instruction type = instruction.Previous;
			for (int i = 0; i < 5 && type != null; i++) type = type.Previous;
			if (type == null) return false;
			int immediate = type.OpCode == OpCodes.Ldc_I4_S || type.OpCode == OpCodes.Ldc_I4 ? Convert.ToInt32(type.Operand) : int.MinValue;
			return HostileHeartPolicy.ShouldReplaceNewItem(method.FullName, immediate);
		}

		private static int SuppressOrKeep(IEntitySource source, int x, int y, int width, int height, int type, int stack, bool noBroadcast, int prefix, bool noGrabDelay, bool reverseLookup)
		{
			if (type == HostileHeartPolicy.HeartItemId && Authoritative) return 0;
			return Item.NewItem(source, x, y, width, height, type, stack, noBroadcast, prefix, noGrabDelay, reverseLookup);
		}
	}
}
