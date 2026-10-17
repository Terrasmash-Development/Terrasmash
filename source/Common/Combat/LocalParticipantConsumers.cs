// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using Terraria;
using Terraria.DataStructures;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Vanilla consumer adapters (agent:kimi-p2p4). IL readers rewrite the target-facing Main.player loads of the
	/// pinned vanilla consumers (selectors, tracking, AI loops, the omitted helpers and hostile projectile AI) to
	/// the registry's identity table, and adapt active/dead eligibility reads so a native engine KO of P1 removes
	/// P1 there too (both passes of FindClosestPlayer included: the second pass admits active-only players, which
	/// is exactly the P1-native-KO escape the earlier candidates left open). Global consumers (counts, spawn,
	/// loot, saves, UI) keep Main.player; the participation count reaches them through the GetActivePlayerCount
	/// adapter, and the difficulty cohort is recorded when an encounter first scales (never re-scaled, so no heal).
	/// Everything fails closed: a pinned method missing from the host disables the module instead of half-reading.
	/// </summary>
	public static class LocalParticipantConsumers
	{
		private static readonly List<ILHook> Hooks = new();
		private static readonly List<Hook> TargetPostfixes = new();
		public static readonly List<string> PatchedMethods = new();
		/// <summary>How many times the empty-selector postfix ran. Diagnostic for the host selector oracle.</summary>
		public static int EmptyHostilePostfixHits { get; private set; }
		public static bool Ready { get; private set; }
		public static string Failure { get; private set; }
		public static int Reads { get; private set; }
		/// <summary>The difficulty cohort last recorded for the NPC currently scaling (diagnostic).</summary>
		public static int LastScaledCohort { get; private set; }
		/// <summary>How many times the scale detour ran. A join must not increment this.</summary>
		public static int ScaleStatsCalls { get; private set; }
		private static Hook _setDefaults;

		private static bool Excluded(string name) =>
			false;

		private static bool Selected(string type, string name)
		{
			if (Excluded(name)) return false;
			return type == "Terraria.NPC"
				? name.StartsWith("AI", StringComparison.Ordinal) || name.StartsWith("VanillaAI", StringComparison.Ordinal) ||
				  name.StartsWith("TargetClosest", StringComparison.Ordinal) || name == "TryTrackingTarget" ||
				  name == "SetTargetTrackingValues" || name == "GetTargetData" || name == "get_HasValidTarget" ||
				  name == "Boss_CanShootExtraAt" || name == "ShouldRunAway" || name == "FindClosestPlayer"
				: type == "Terraria.Projectile" || (type == "Terraria.Player" && name == "FindClosest");
		}

		private static bool SelectedStatic(string type, string name)
			=> !Excluded(name) && type == "Terraria.NPC" && (name == "FindClosestPlayer" ||
				name == "DespawnEncouragement_AIStyle2_FloatingEye_IsDiscouraged" ||
				name == "DespawnEncouragement_AIStyle3_Fighters_NotDiscouraged" ||
				name == "DespawnEncouragement_AIStyle3_Fighters_CanBeBusyWithAction");

		private static bool PlayerField(Instruction instruction) => instruction.OpCode == OpCodes.Ldsfld &&
			instruction.Operand is FieldReference field && field.DeclaringType.FullName == "Terraria.Main" && field.Name == "player";

		public static void Install()
		{
			Remove(); Failure = null;
			try
			{
				using var module = ModuleDefinition.ReadModule(typeof(NPC).Assembly.Location);
				foreach (var type in module.Types)
				{
					bool npc = type.FullName == "Terraria.NPC", projectile = type.FullName == "Terraria.Projectile",
						player = type.FullName == "Terraria.Player";
					foreach (var method in type.Methods)
					{
						if (!method.HasBody) continue;
						// Player.FindClosest is an instance method on this host. The old static-only test never
						// patched it, and the pin then fail-closed the whole module.
						bool playerClosest = player && method.Name == "FindClosest" && !Excluded(method.Name);
						bool instanceReader = !method.IsStatic && (((npc || projectile) && Selected(type.FullName, method.Name)) || playerClosest);
						bool staticReader = method.IsStatic && (SelectedStatic(type.FullName, method.Name) || playerClosest || projectile && !Excluded(method.Name));
						if (!instanceReader && !staticReader) continue;
						int reads = 0;
						foreach (var instruction in method.Body.Instructions) if (PlayerField(instruction)) reads++;
						if (reads == 0) continue;
						var runtimeMethod = typeof(NPC).Module.ResolveMethod(method.MetadataToken.ToInt32()) as MethodInfo;
						if (runtimeMethod == null) throw new InvalidOperationException("Cannot resolve " + method.FullName);
						bool npcReader = npc;
						bool projectileReader = projectile;
						bool playerReader = playerClosest;
						bool isStatic = method.IsStatic;
						Hooks.Add(new ILHook(runtimeMethod, il => Rewrite(il, npcReader, projectileReader, playerReader, isStatic)));
						PatchedMethods.Add(type.FullName + "." + method.Name + ":" + reads);
						Reads += reads;
					}
				}
				string[] required =
				{
					"Terraria.NPC.TargetClosest:", "Terraria.NPC.TargetClosestUpgraded:", "Terraria.NPC.TryTrackingTarget:",
					"Terraria.NPC.SetTargetTrackingValues:", "Terraria.NPC.GetTargetData:", "Terraria.NPC.get_HasValidTarget:",
					"Terraria.NPC.VanillaAI_Inner:", "Terraria.NPC.Boss_CanShootExtraAt:", "Terraria.NPC.ShouldRunAway:",
					"Terraria.NPC.DespawnEncouragement_AIStyle2_FloatingEye_IsDiscouraged:",
					"Terraria.NPC.DespawnEncouragement_AIStyle3_Fighters_NotDiscouraged:",
					"Terraria.Player.FindClosest:"
				};
				foreach (string requiredName in required)
					if (!PatchedMethods.Exists(name => name.StartsWith(requiredName, StringComparison.Ordinal)))
						throw new InvalidOperationException("Missing pinned consumer: " + requiredName);
				// On this host the parameterless FindClosestPlayer only calls FindClosestPlayer(out float).
				// Both search passes, including the active-only second pass, live in that one method.
				if (!PatchedMethods.Exists(name => name.StartsWith("Terraria.NPC.FindClosestPlayer:", StringComparison.Ordinal)))
					throw new InvalidOperationException("Missing pinned consumer: FindClosestPlayer");
				InstallEmptyTargetPostfixes();
				Ready = true;
			}
			catch (Exception error) { Remove(); Failure = error.GetType().Name + ": " + error.Message; }
		}

		private static void Rewrite(ILContext il, bool npcReader, bool projectileReader, bool playerReader, bool isStatic)
		{
			var cursor = new ILCursor(il);
			int rewritten = 0;
			while (cursor.TryGotoNext(MoveType.After, PlayerField))
			{
				if (isStatic || playerReader)
					cursor.EmitDelegate<Func<Player[], Player[]>>(original => LocalParticipantRegistry.TargetPlayers());
				else if (npcReader)
				{
					cursor.Emit(OpCodes.Ldarg_0);
					cursor.EmitDelegate<Func<Player[], NPC, Player[]>>((original, npc) =>
						npc.friendly || npc.townNPC ? original : LocalParticipantRegistry.TargetPlayers());
				}
				else if (projectileReader)
				{
					cursor.Emit(OpCodes.Ldarg_0);
					cursor.EmitDelegate<Func<Player[], Projectile, Player[]>>((original, projectile) =>
						projectile.hostile ? LocalParticipantRegistry.TargetPlayers() : original);
				}
				else
					continue;
				rewritten++;
			}
			if (rewritten == 0) throw new InvalidOperationException("Pinned consumer has no replaceable player loads: " + il.Method.FullName);
			if (npcReader && il.Method.Name.StartsWith("TargetClosest", StringComparison.Ordinal))
				ForceEmptyHostileTarget(il);
			cursor.Index = 0;
			while (cursor.TryGotoNext(MoveType.Before, instruction => instruction.OpCode == OpCodes.Ldfld &&
				instruction.Operand is FieldReference field && (field.DeclaringType.FullName == "Terraria.Entity" && field.Name == "active" ||
				field.DeclaringType.FullName == "Terraria.Player" && field.Name == "dead")))
			{
				bool deadField = ((FieldReference)cursor.Next.Operand).Name == "dead";
				cursor.Emit(OpCodes.Dup); cursor.Index++;
				if (isStatic || playerReader)
					cursor.EmitDelegate<Func<Entity, bool, bool>>((entity, original) =>
						LocalParticipantRegistry.ReadEligibility(entity, original, deadField));
				else if (npcReader)
				{
					cursor.Emit(OpCodes.Ldarg_0);
					cursor.EmitDelegate<Func<Entity, bool, NPC, bool>>((entity, original, npc) =>
						npc.friendly || npc.townNPC ? original : LocalParticipantRegistry.ReadEligibility(entity, original, deadField, npc));   // hotfix-bossrush R2: the reader's identity
				}
				else if (projectileReader)
				{
					cursor.Emit(OpCodes.Ldarg_0);
					cursor.EmitDelegate<Func<Entity, bool, Projectile, bool>>((entity, original, projectile) =>
						projectile.hostile ? LocalParticipantRegistry.ReadEligibility(entity, original, deadField) : original);
				}
			}
		}

		/// <summary>
		/// Vanilla <c>TargetClosest</c> keeps player 0 when every candidate fails active/dead.
		/// <c>SetTargetTrackingValues</c> and <c>TargetClosestUpgraded</c> also clamp an empty index to 0.
		/// Incoming branches target the <c>ret</c> itself, so the postfix has to take those labels.
		/// A live P1 or lease is left alone. Feature-off and friendly or town NPCs are left alone.
		/// </summary>
		private static void ForceEmptyHostileTarget(ILContext il)
		{
			Instruction[] rets = new ILCursor(il).Instrs.Where(instruction => instruction.OpCode == OpCodes.Ret).ToArray();
			if (rets.Length == 0)
				throw new InvalidOperationException("No ret to postfix in " + il.Method.FullName);
			foreach (Instruction ret in rets)
			{
				var cursor = new ILCursor(il);
				cursor.Goto(ret, MoveType.AfterLabel, false);
				cursor.Emit(OpCodes.Ldarg_0);
				cursor.EmitDelegate<Action<NPC>>(ClearEmptyHostileTarget);
			}
		}

		private delegate void TargetClosestBoolOrig(NPC self, bool faceTarget);
		private delegate void TargetClosestBoolHook(TargetClosestBoolOrig orig, NPC self, bool faceTarget);
		private delegate void TargetClosestUpgradedOrig(NPC self, bool faceTarget, Vector2? checkPosition);
		private delegate void TargetClosestUpgradedHook(TargetClosestUpgradedOrig orig, NPC self, bool faceTarget, Vector2? checkPosition);

		/// <summary>
		/// Outer detour, applied after the IL eligibility rewrite. The IL insert sits on the ret, but
		/// <c>SetTargetTrackingValues</c> is what writes player 0, and a label-skipped insert never saw it.
		/// <c>orig</c> is the already-rewritten body. This runs only after that body returns.
		/// </summary>
		private static void AfterTargetClosestBool(TargetClosestBoolOrig orig, NPC self, bool faceTarget)
		{
			orig(self, faceTarget);
			ClearEmptyHostileTarget(self);
		}

		private static void AfterTargetClosestUpgraded(TargetClosestUpgradedOrig orig, NPC self, bool faceTarget, Vector2? checkPosition)
		{
			orig(self, faceTarget, checkPosition);
			ClearEmptyHostileTarget(self);
		}

		private static void InstallEmptyTargetPostfixes()
		{
			const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
			MethodInfo closest = typeof(NPC).GetMethod("TargetClosest", flags, null, new[] { typeof(bool) }, null);
			MethodInfo wall = typeof(NPC).GetMethod("TargetClosest_WOF", flags, null, new[] { typeof(bool) }, null);
			MethodInfo upgraded = typeof(NPC).GetMethod("TargetClosestUpgraded", flags, null, new[] { typeof(bool), typeof(Vector2?) }, null);
			if (closest == null || wall == null || upgraded == null)
				throw new InvalidOperationException("Missing TargetClosest postfix: closest=" + (closest != null) + " wof=" + (wall != null) + " upgraded=" + (upgraded != null));
			TargetPostfixes.Add(new Hook(closest, (TargetClosestBoolHook)AfterTargetClosestBool));
			TargetPostfixes.Add(new Hook(wall, (TargetClosestBoolHook)AfterTargetClosestBool));
			TargetPostfixes.Add(new Hook(upgraded, (TargetClosestUpgradedHook)AfterTargetClosestUpgraded));
		}

		private static void ClearEmptyHostileTarget(NPC npc)
		{
			EmptyHostilePostfixHits++;
			if (!LocalParticipantRegistry.Enabled || npc == null || npc.friendly || npc.townNPC) return;
			if (LocalParticipantRegistry.IsHostileTargetIndex(npc.target, npc)) return;   // hotfix-bossrush R2: the selector's identity
			npc.target = 255;
		}

		// ---- participation count and difficulty cohort (explicit, conservative policy; see REPORT) ----

		/// <summary>The one count adapter: vanilla formulas stay vanilla, the participant count is the human roster
		/// (connected humans, temporary KO included). SP's hard-wired 1 is not the contract.</summary>
		private static int GetActivePlayerCountDetour(On_NPC.orig_GetActivePlayerCount orig)
			=> LocalParticipantRegistry.Enabled ? Math.Max(1, LocalParticipantRegistry.ParticipantCount) : orig();

		/// <summary>
		/// The first scale records the connected cohort and passes it when vanilla did not. Later calls keep that
		/// same count. This detour does not scale again by itself: a second ScaleStats still restores life to
		/// lifeMax, which is vanilla, so a late join must not cause one.
		/// </summary>
		private static void ScaleStatsDetour(On_NPC.orig_ScaleStats orig, NPC self, int? playerCountOverride,
			GameModeData gameModeData, float? strengthOverride)
		{
			ScaleStatsCalls++;
			if (LocalParticipantRegistry.Enabled && self != null)
			{
				// Identity is the NPC instance and its encounter generation, not the recycled whoAmI.
				int cohort = LocalParticipantRegistry.RecordEncounterCohort(self);
				LastScaledCohort = cohort;
				if (playerCountOverride == null)
					playerCountOverride = cohort;
			}
			orig(self, playerCountOverride, gameModeData, strengthOverride);
		}

		private delegate void SetDefaultsTrampoline(NPC self, int type, NPCSpawnParams spawnparams);
		private delegate void SetDefaultsHook(SetDefaultsTrampoline orig, NPC self, int type, NPCSpawnParams spawnparams);

		/// <summary>The slot object is about to become a different encounter. Retire before vanilla scales and heals it.</summary>
		private static void OnSetDefaults(SetDefaultsTrampoline orig, NPC self, int type, NPCSpawnParams spawnparams)
		{
			if (LocalParticipantRegistry.Enabled)
				LocalParticipantRegistry.RetireEncounterForReset(self);
			orig(self, type, spawnparams);
		}

		public static void InstallCountAdapters()
		{
			On_NPC.GetActivePlayerCount += GetActivePlayerCountDetour;
			On_NPC.ScaleStats += ScaleStatsDetour;
			if (_setDefaults == null)
			{
				var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
				var setDefaults = typeof(NPC).GetMethods(flags).FirstOrDefault(method =>
					method.Name == "SetDefaults" && method.GetParameters().Length == 2 &&
					method.GetParameters()[0].ParameterType == typeof(int));
				if (setDefaults != null)
					_setDefaults = new Hook(setDefaults, (SetDefaultsHook)OnSetDefaults);
			}
		}

		public static void RemoveCountAdapters()
		{
			On_NPC.GetActivePlayerCount -= GetActivePlayerCountDetour;
			On_NPC.ScaleStats -= ScaleStatsDetour;
			_setDefaults?.Dispose();
			_setDefaults = null;
		}

		public static void Remove()
		{
			RemoveCountAdapters();
			LocalParticipantRegistry.Reset(false); Ready = false;
			for (int i = TargetPostfixes.Count - 1; i >= 0; i--) TargetPostfixes[i].Dispose();
			TargetPostfixes.Clear();
			for (int i = Hooks.Count - 1; i >= 0; i--) Hooks[i].Dispose();
			Hooks.Clear(); PatchedMethods.Clear(); Reads = 0; LastScaledCohort = 0; ScaleStatsCalls = 0;
			EmptyHostilePostfixHits = 0;
		}
	}
}
