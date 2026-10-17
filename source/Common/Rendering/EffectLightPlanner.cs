// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// One effect model of the engine's effect list (MtbEffect), with the file stem of its bank. Hidden: the root joint is hidden.
	/// OwnerSlot is the fighter slot the effect is attached to, -1 for none.
	/// </summary>
	public struct EffectSample
	{
		public uint Uid;
		public string Bank;
		public int Model;
		public int OwnerSlot;
		public bool Hidden;
	}

	/// <summary>Where one fighter slot's body is this tick, in Melee units (feet). Valid: the slot has a live body.</summary>
	public struct OwnerAnchor
	{
		public bool Valid;
		public float PosX;
		public float PosY;
	}

	/// <summary>One world light for this tick. Position is the owner's feet in Melee units. The host lifts it, converts and tests the map.</summary>
	public struct EffectLightRequest
	{
		public uint Uid;
		public int OwnerSlot;
		public float PosX;
		public float PosY;
		public float R, G, B;
	}

	/// <summary>
	/// The effect models that get a host world light. Same idea as ProjectileLightCatalog, for effects that are not an article:
	/// a body attack's fire or lightning, drawn by the effects channel (EfXxData banks), with no item to classify.
	/// Bank files are the efAsync_DatEntries of the decomp; model numbers are the index of the effect in that bank's table
	/// (gfx id % 1000). Every other effect, and every model not listed here, is None: no generic light.
	/// </summary>
	public static class EffectLightCatalog
	{
		public const string FoxBank = "EfFxData";
		public const string KirbyBank = "EfKbData";
		public const string PikachuBank = "EfPkData";

		/// <summary>
		/// Fire Fox / Fire Bird in flight: efSync 1164 (ftFx_SpecialHi_CreateLaunchGFX) is efAlt 0x48C, efLib_Create_Attach(0xBBC),
		/// bank 3 model 4, on the hip joint. Falco's up-B runs the same code and the same bank.
		/// </summary>
		public const int FireFoxFlameModel = 4;

		/// <summary>
		/// Fire Fox / Fire Bird charge: efSync 1163 (ftFx_SpecialHi_CreateChargeGFX) is efAlt 0x48B, efLib_Create_Attach(0xBBB), bank 3
		/// model 3, on the trans joint. Its art is pale yellow-white streaks, not an orange flame, but the user wants the whole up-B
		/// to glow like fire, so it takes the same hue as the flight.
		/// </summary>
		public const int FireFoxChargeModel = 3;

		/// <summary>
		/// Kirby's dash attack flames: the AttackDash script of PlKb.dat spawns gfx 1173 (efAlt 0x495, efLib_Create_Attach_Scale(0x138B)),
		/// bank 5 model 3, a flame model with orange textures. Only that script spawns it.
		/// </summary>
		public const int KirbyFireDashModel = 3;

		/// <summary>
		/// The electric halo Pikachu's Thunder puts on him when the bolt strikes him: efAsync 1216 (efSync 0x4C0, efLib_Create_Attach(0x1B58)),
		/// bank 7 model 0 on his top joint, spawned in ftPk_SpecialLwLoop0 / ftPk_SpecialAirLwLoop0 when ftPk_SpecialLw_8012765C finds the
		/// bolt on him. The explosion where the bolt lands on a platform or the floor instead is NOT in the effects list: it is a particle
		/// generator (it_80272AC4: efSync 0x40C = efLib_CreateGenerator(0x19), common bank), lit by the Thunder article rows of
		/// ProjectileLightCatalog at the strike point.
		/// </summary>
		public const int PikachuThunderBlastModel = 0;

		public static bool TryClassify(string bank, int model, out LightColor light)
		{
			light = default;
			if (bank == null)
				return false;
			if ((model == FireFoxFlameModel || model == FireFoxChargeModel) && bank == FoxBank)
				light = LightHues.FireOrange;
			else if (model == KirbyFireDashModel && bank == KirbyBank)
				light = LightHues.FireOrange;
			else if (model == PikachuThunderBlastModel && bank == PikachuBank)
				light = LightHues.ElectricYellow;
			else
				return false;
			return true;
		}
	}

	/// <summary>
	/// One light per owner slot and per hue per call, at the owner's body, for as long as the engine keeps the
	/// effect: stateless, so a reset, a rematch or a despawn leaves nothing behind. The call is made once per game tick, not
	/// from draw, so several viewports cannot double it. A hidden effect, an effect with no owner, and an owner with no live
	/// body contribute nothing.
	/// </summary>
	public sealed class EffectLightPlanner
	{
		readonly HashSet<(int Slot, float R, float G, float B)> _lit = new();

		public void Observe(IReadOnlyList<EffectSample> effects, IReadOnlyList<OwnerAnchor> owners, bool lightsOn, float scale,
			List<EffectLightRequest> lights)
		{
			lights.Clear();
			_lit.Clear();
			float resolved = ProjectileLightPlanner.ResolveScale(scale);
			if (!lightsOn || resolved <= 0f || effects == null || owners == null)
				return;
			for (int i = 0; i < effects.Count; i++)
			{
				EffectSample e = effects[i];
				if (e.Hidden || e.OwnerSlot < 0 || e.OwnerSlot >= owners.Count)
					continue;
				OwnerAnchor owner = owners[e.OwnerSlot];
				if (!owner.Valid || !float.IsFinite(owner.PosX) || !float.IsFinite(owner.PosY))
					continue;
				if (!EffectLightCatalog.TryClassify(e.Bank, e.Model, out LightColor hue))
					continue;
				if (!_lit.Add((e.OwnerSlot, hue.R, hue.G, hue.B)))
					continue; // one light per owner and hue: Fire Fox's charge and flight overlapping never stack
				lights.Add(new EffectLightRequest
				{
					Uid = e.Uid, OwnerSlot = e.OwnerSlot, PosX = owner.PosX, PosY = owner.PosY,
					R = hue.R * ProjectileLightCatalog.PeakMagnitude * resolved,
					G = hue.G * ProjectileLightCatalog.PeakMagnitude * resolved,
					B = hue.B * ProjectileLightCatalog.PeakMagnitude * resolved,
				});
			}
		}
	}
}
