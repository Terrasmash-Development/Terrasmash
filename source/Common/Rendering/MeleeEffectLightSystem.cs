// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// One host-world light per listed effect model of the engine's effect list (EffectLightCatalog: Fire Fox / Fire Bird flames,
	/// Kirby's fire dash, the burst of Pikachu's Thunder), at the body the effect is attached to, tinted like the effect.
	/// Read from PostUpdateEverything, once per tick, from the same pure effects channel EffectsRenderer reads when it draws
	/// (NativeEffects.ReadEffects): the light lasts exactly as long as the effect model and never outside the action, and
	/// nothing is remembered between ticks. Same guards as MeleeProjectileLightSystem, plus the condition EffectsRenderer
	/// draws under, so there is no light for an effect that is not on screen. EngineConfig.ProjectileLights and
	/// ProjectileLightScale apply to these lights too.
	/// </summary>
	public sealed class MeleeEffectLightSystem : ModSystem
	{
		/// <summary>Same lift as the character light: state positions are feet, the torso is about 6 Melee units above.</summary>
		const float TorsoUnits = 6f;

		readonly EffectLightPlanner _planner = new();
		readonly List<EffectSample> _samples = new();
		readonly OwnerAnchor[] _owners = new OwnerAnchor[MeleeCore.MaxSlots];
		readonly List<EffectLightRequest> _lights = new();
		// efAsync bank index -> file stem ("EfFxData"). The index is the position in efAsync_DatEntries, so it never changes.
		readonly Dictionary<int, string> _stems = new();
		readonly MtbFxBank[] _banks = new MtbFxBank[64];
		MtbEffect[] _effects = new MtbEffect[64];

		public override void PostUpdateEverything()
		{
			if (Main.dedServ || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer
				|| Main.instance?.GraphicsDevice == null)
				return;
			EngineSession session = EngineDriver.Session;
			Player local = Main.LocalPlayer;
			if (session?.Mesh == null || !session.Ready || !session.HasFighter || EngineDriver.GaveUp
				|| local == null || !local.active || !EngineConfig.Enabled)
				return;
			// EffectsRenderer.ShouldDraw: the effects are on screen only under this condition.
			if (!(local.GetModPlayer<MeleePlayer>().MeleeModeActive && EngineDriver.Active(local)) && !EngineDriver.CompanionsOnly)
				return;
			EngineConfig cfg = ModContent.GetInstance<EngineConfig>();
			bool lightsOn = cfg == null || cfg.ProjectileLights;
			if (!lightsOn || !NativeEffects.TryBind())
				return;
			float scale = cfg == null ? 1f : cfg.ProjectileLightScale;

			int n = NativeEffects.ReadEffects(_effects);
			if (n < 0)
				return;
			if (n > _effects.Length)
			{
				_effects = new MtbEffect[n + 32];
				n = NativeEffects.ReadEffects(_effects);
				if (n < 0)
					return;
			}
			if (n > _effects.Length) n = _effects.Length;

			_samples.Clear();
			bool banksRead = false;
			for (int i = 0; i < n; i++)
			{
				MtbEffect e = _effects[i];
				if (e.Bank < 0 || e.Model < 0)
					continue; // no geometry: nothing is drawn, nothing to light
				if (!_stems.TryGetValue(e.Bank, out string stem))
				{
					if (!banksRead)
					{
						banksRead = true;
						ReadStems();
					}
					if (!_stems.TryGetValue(e.Bank, out stem))
						continue;
				}
				_samples.Add(new EffectSample
				{
					Uid = e.Uid, Bank = stem, Model = e.Model, OwnerSlot = e.OwnerSlot,
					Hidden = (e.Flags & NativeEffects.ERootHidden) != 0,
				});
			}
			if (_samples.Count == 0)
				return;

			for (int slot = 0; slot < _owners.Length; slot++)
			{
				MtbFighterState st = slot == 0 ? session.State : session.OtherStates[slot];
				bool live = (slot == 0 ? session.HasFighter : session.HasOther(slot)) && st.Exists != 0;
				_owners[slot] = new OwnerAnchor { Valid = live, PosX = st.PosX, PosY = st.PosY };
			}

			_planner.Observe(_samples, _owners, lightsOn, scale, _lights);
			for (int i = 0; i < _lights.Count; i++)
			{
				EffectLightRequest light = _lights[i];
				Vector2 world = EngineDriver.UnitsToWorld(light.PosX, light.PosY + TorsoUnits);
				if (!ProjectileLightPlanner.InsideMap(world.X, world.Y, Main.maxTilesX, Main.maxTilesY))
					continue;
				Lighting.AddLight(world, light.R, light.G, light.B);
			}
		}

		void ReadStems()
		{
			int nb = NativeEffects.ReadBanks(_banks);
			for (int i = 0; i < Math.Min(nb, _banks.Length); i++)
			{
				int index = _banks[i].Index;
				if (!_stems.ContainsKey(index))
					_stems[index] = _banks[i].Stem;
			}
		}
	}
}
