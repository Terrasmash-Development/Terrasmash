// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Utils;
using Terraria;
using Terraria.ID;
using Terraria.Utilities;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>Read vanilla status requests from an isolated runtime copy; no host buff/stats run on a fighter.</summary>
	internal static class HitEffectSources
	{
		private static Action<Player, NPC> _npc;
		private static Action<Projectile, int> _projectile;
		private static Player[] _probe;
		private static UnifiedRandom _random;
		private static uint _effect;
		private static bool _ready, _failed;

		internal static uint Classify(int buff) => buff == BuffID.Frozen && !EnemyElementalHits.Enabled ? 2u : buff == BuffID.Confused ? 1u : 0u;
		private static void Collect(Player player, int type, int time, bool quiet, bool foodHack)
		{
			uint effect = Classify(type);
			if (effect > _effect) _effect = effect; // Ice wins if vanilla requested both; never stack host debuffs.
		}
		private static UnifiedRandom EventRandom() => _random;
		private static Player[] ProbePlayers() => _probe;

		private static MethodInfo Clone(MethodInfo method)
		{
			using var dmd = new DynamicMethodDefinition(method);
			var module = dmd.Definition.Module;
			foreach (Instruction instruction in dmd.Definition.Body.Instructions)
			{
				if (instruction.Operand is MethodReference call && call.DeclaringType.FullName == "Terraria.Player" && call.Name == "AddBuff")
				{
					instruction.OpCode = OpCodes.Call;
					instruction.Operand = module.ImportReference(typeof(HitEffectSources).GetMethod(nameof(Collect), BindingFlags.Static | BindingFlags.NonPublic));
				}
				else if (instruction.Operand is MethodReference rng && rng.DeclaringType.FullName == "Terraria.Main" && rng.Name == "get_rand")
					instruction.Operand = module.ImportReference(typeof(HitEffectSources).GetMethod(nameof(EventRandom), BindingFlags.Static | BindingFlags.NonPublic));
				else if (instruction.OpCode == OpCodes.Ldsfld && instruction.Operand is FieldReference field && field.DeclaringType.FullName == "Terraria.Main" && field.Name == "player")
				{
					instruction.OpCode = OpCodes.Call;
					instruction.Operand = module.ImportReference(typeof(HitEffectSources).GetMethod(nameof(ProbePlayers), BindingFlags.Static | BindingFlags.NonPublic));
				}
				else if (instruction.OpCode == OpCodes.Stfld || instruction.OpCode == OpCodes.Stsfld)
					throw new InvalidOperationException("Status reader contains a field write");
			}
			return dmd.Generate();
		}

		internal static uint Sample(in MtbIncomingHit hit)
		{
			if (!HitEffectsNative.Available || _failed || hit.SourceKind == HitBridgeLogic.KindEnvironment) return 0;
			try
			{
				if (!_ready)
				{
					_probe = new[] { new Player() }; // Unregistered, neutral player; no accessories, host buff flags or inventory use.
					_npc = Clone(typeof(Player).GetMethod("StatusFromNPC", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
						.CreateDelegate<Action<Player, NPC>>();
					_projectile = Clone(typeof(Projectile).GetMethod("StatusPlayer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
						.CreateDelegate<Action<Projectile, int>>();
					_ready = true;
				}
				_effect = 0;
				_random = new UnifiedRandom(unchecked((int)(hit.Seq * 0x9E3779B9u ^ hit.ApplyFrame * 0x85EBCA6Bu ^ hit.SourceGen ^ (uint)hit.VictimSlot)));
				if (hit.SourceKind == HitBridgeLogic.KindNpc && (uint)hit.SourceIndex < (uint)Main.maxNPCs)
				{
					NPC npc = Main.npc[hit.SourceIndex];
					if (npc.active) _npc(_probe[0], npc);
				}
				else if (hit.SourceKind == HitBridgeLogic.KindProjectile && (uint)hit.SourceIndex < (uint)Main.maxProjectiles)
				{
					Projectile projectile = Main.projectile[hit.SourceIndex];
					if (projectile.active && projectile.GetGlobalProjectile<HitBridgeProjectile>().Serial == hit.SourceGen)
						_projectile(projectile, 0);
				}
				return _effect;
			}
			catch (Exception)
			{
				_failed = true; // Fail closed to the existing damage path if the installed vanilla method changed.
				return 0;
			}
		}
		internal static int Apply(ref MtbIncomingHit hit)
        {
            HitBridgeNative.Stamp(ref hit);
            uint family=EnemyElementalHits.Enabled?EnemyElementalHits.Family(in hit):0;
            return family!=0?EnemyElementalHits.Apply(in hit,family):HitEffectsNative.Apply(in hit,Sample(in hit));
        }
	}
}
