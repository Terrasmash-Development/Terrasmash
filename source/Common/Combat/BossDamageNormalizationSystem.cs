// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.GameContent.Creative;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.BossRush;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Task boss-damage-norm: the Terraria side of <see cref="BossDamageNormalization"/> for mod bosses. Their progression comes from
	/// the same sources as the Boss Rush order (ModdedProgression): Boss Checklist's registrations, read through its own
	/// Mod.Call("GetBossInfoDictionary") only while it is loaded, else the bestiary order; once per world, cached per type and logged.
	/// Round 3 (research G12): the same call's miniboss entries (never normalized) and the known encounters' class names
	/// (<see cref="BossDamageNormalization.Modded"/>) resolved to NPC types once, after every mod has loaded. The life fallback
	/// divides by this world's max-life multiplier. The vanilla factors are logged once at load.
	/// </summary>
	public sealed class BossDamageNormalizationSystem : ModSystem
	{
		private static Mod _mod;
		private static Dictionary<int, ModdedProgression.Placed> _checklist;
		private static HashSet<int> _minibosses;
		private static readonly Dictionary<int, float> _progression = new();
		private static readonly Dictionary<int, BossDamageNormalization.Known> _known = new();

		public override void Load()
		{
			_mod = Mod;
			BossDamageNormalization.ProgressionOfModded = ProgressionOf;
			BossDamageNormalization.LifeMultiplier = LifeMultiplier;
			BossDamageNormalization.KnownOfType = type => _known.TryGetValue(type, out BossDamageNormalization.Known k) ? k : null;
			BossDamageNormalization.ModdedMiniboss = IsMiniboss;
		}

		public override void PostSetupContent()
		{
			_mod?.Logger.Info("[boss damage] Normalize Damage To Bosses, vanilla factors: " + BossDamageNormalization.Describe());
			_known.Clear();
			foreach (BossDamageNormalization.ModEncounter e in BossDamageNormalization.Modded)
			{
				if (!ModLoader.HasMod(e.Mod))
					continue;
				int main = -1;
				var missing = new List<string>();
				void Add(string name, BossDamageNormalization.ModRole role)
				{
					if (!ModContent.TryFind(e.Mod + "/" + name, out ModNPC npc)) { missing.Add(name); return; }
					if (main < 0) main = npc.Type;
					_known[npc.Type] = new BossDamageNormalization.Known(e, role, main);
				}
				foreach (string name in e.Bosses) Add(name, BossDamageNormalization.ModRole.Boss);
				foreach (string name in e.Parts) Add(name, BossDamageNormalization.ModRole.Part);
				_mod?.Logger.Info($"[boss damage] known encounter {e.Mod}/{e.Name}: " + (e.Skip ? "never normalized" : $"progression {e.Progression} (unless Boss Checklist says otherwise), hits {e.Hits:0.#}, reach {e.Reach}")
				                  + (missing.Count > 0 ? "; not in this version: " + string.Join(", ", missing) : ""));
			}
		}

		public override void Unload()
		{
			BossDamageNormalization.ProgressionOfModded = null;
			BossDamageNormalization.LifeMultiplier = null;
			BossDamageNormalization.KnownOfType = null;
			BossDamageNormalization.ModdedMiniboss = null;
			_checklist = null;
			_minibosses = null;
			_progression.Clear();
			_known.Clear();
			_mod = null;
		}

		public override void OnWorldLoad()
		{
			_checklist = null;
			_minibosses = null;
			_progression.Clear();
		}

		private static float ProgressionOf(int type)
		{
			if (_progression.TryGetValue(type, out float known))
				return known;
			if (_checklist == null) ReadChecklist();
			float progression = float.NaN;
			string source = null;
			if (_checklist.TryGetValue(type, out ModdedProgression.Placed placed)
			    || ModdedProgression.FromBestiaryOrder(NPCID.Sets.BossBestiaryPriority, type, BossDamageNormalization.VanillaProgressionOf, out placed))
			{
				progression = placed.Progression;
				source = placed.Source;
			}
			_progression[type] = progression;
			_mod?.Logger.Info($"[boss damage] {Lang.GetNPCNameValue(type)} (type {type}): " +
			                  (source != null ? $"progression {progression} [{source}]" : "no progression from Boss Checklist or the bestiary: the known table or its life on the vanilla ladder decides"));
			return progression;
		}

		private static bool IsMiniboss(int type)
		{
			if (_minibosses == null) ReadChecklist();
			return _minibosses.Contains(type);
		}

		private static void ReadChecklist()
		{
			_checklist = new Dictionary<int, ModdedProgression.Placed>();
			_minibosses = new HashSet<int>();
			if (_mod == null || !ModLoader.TryGetMod(ModdedProgression.BossChecklistModName, out Mod bc) || bc == null)
				return;
			try
			{
				object result = bc.Call("GetBossInfoDictionary", _mod, ModdedProgression.BossChecklistApiVersion);
				_checklist = ModdedProgression.FromBossChecklist(result);
				_minibosses = BossDamageNormalization.MinibossTypes(result);
				_mod.Logger.Info($"[boss damage] Boss Checklist: {_checklist.Count} boss NPC type(s), {_minibosses.Count} miniboss type(s) (never normalized)");
			}
			catch (Exception e)
			{
				_mod.Logger.Warn("[boss damage] Boss Checklist's GetBossInfoDictionary failed (" + e.Message + "); mod bosses go by the bestiary order, the known table or their life");
			}
		}

		/// <summary>Expert 2, Master 3 (GameModeData.EnemyMaxLifeMultiplier), Journey the slider's strength; never below 1.</summary>
		private static float LifeMultiplier()
		{
			float m = Main.GameModeInfo.EnemyMaxLifeMultiplier;
			if (Main.GameModeInfo.IsJourneyMode)
				m = CreativePowerManager.Instance.GetPower<CreativePowers.DifficultySliderPower>()?.StrengthMultiplierToGiveNPCs ?? 1f;
			return float.IsFinite(m) && m > 1f ? m : 1f;
		}
	}
}
