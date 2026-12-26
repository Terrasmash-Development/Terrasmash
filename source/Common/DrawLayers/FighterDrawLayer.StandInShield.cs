// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Rendering;

namespace MeleeTerraria.Common.DrawLayers
{
	/// <summary>
	/// The stand-in shield: a plain see-through disc in the port's colour, drawn only while Melee's own shield effect is not
	/// (<see cref="EffectsRenderer.DrawsMeleeShields"/>: the effects are not converted, or they failed), so a raised shield is never
	/// invisible. Every number here is this mod's own, picked by eye. None is a measurement of the game, and none is meant to match it.
	/// </summary>
	public partial class FighterDrawLayer
	{
		private const float StandInShieldBaseUnits = 4f;         // made up: the radius left when the shield is about to break
		private const float StandInShieldUnitsPerHealth = 0.1f;  // made up: what each point of shield health adds to it
		private const float StandInShieldMaxUnits = 12f;         // made up: never wider than this
		private const float StandInShieldCentreUnits = 7f;       // made up: the disc's centre above the feet, the same for every fighter
		private const float StandInShieldOpacity = 0.45f;        // made up
		private const int StandInShieldTexture = 64;
		private static Texture2D _standInShield;

		/// <summary>The disc's radius in Melee units: it shrinks as the shield's health goes down.</summary>
		internal static float StandInShieldRadius(float health)
			=> health > 0f ? Math.Min(StandInShieldMaxUnits, StandInShieldBaseUnits + StandInShieldUnitsPerHealth * health) : 0f;

		/// <summary>Every fighter with its shield up. <paramref name="localFeet"/>: slot 0's feet on the screen; null while it is not in the match.</summary>
		private static void DrawStandInShields(ref PlayerDrawSet draw, EngineSession s, Vector2? localFeet)
		{
			if (EffectsRenderer.DrawsMeleeShields)
				return;
			if (localFeet.HasValue)
				DrawStandInShield(ref draw, s.State, localFeet.Value, MarkerColour(0, null));
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
			{
				if (!s.HasOther(slot))
					continue;
				MtbFighterState st = s.OtherStates[slot];
				Vector2 feet = EngineDriver.UnitsToWorld(st.PosX, st.PosY) - Main.screenPosition;
				DrawStandInShield(ref draw, st, feet, MarkerColour(slot, s.IsDummy(slot) ? CpuDummies.CpuMarkerColor : null));
			}
		}

		private static void DrawStandInShield(ref PlayerDrawSet draw, in MtbFighterState st, Vector2 feet, Color colour)
		{
			if (!ShieldRule.IsRaised(true, st.FighterKind, st.ActionState, st.ShieldHealth))
				return;
			Texture2D disc = StandInShieldDisc();
			if (disc == null)
				return;
			float diameter = 2f * StandInShieldRadius(st.ShieldHealth) * MeleeUnits.ToPixels;
			var centre = new Vector2(feet.X, feet.Y - StandInShieldCentreUnits * MeleeUnits.ToPixels);
			draw.DrawDataCache.Add(new DrawData(disc, centre, null, colour * StandInShieldOpacity, 0f, new Vector2(StandInShieldTexture * 0.5f), diameter / StandInShieldTexture, SpriteEffects.None));
		}

		/// <summary>A flat white disc with a soft edge, made once.</summary>
		private static Texture2D StandInShieldDisc()
		{
			if (_standInShield != null && !_standInShield.IsDisposed)
				return _standInShield;
			if (Main.dedServ || Main.instance?.GraphicsDevice == null)
				return null;
			var data = new Color[StandInShieldTexture * StandInShieldTexture];
			float r = StandInShieldTexture * 0.5f;
			for (int i = 0; i < data.Length; i++)
			{
				float dx = i % StandInShieldTexture + 0.5f - r, dy = i / StandInShieldTexture + 0.5f - r;
				data[i] = Color.White * Math.Clamp(r - MathF.Sqrt(dx * dx + dy * dy), 0f, 1f);
			}
			_standInShield = new Texture2D(Main.instance.GraphicsDevice, StandInShieldTexture, StandInShieldTexture);
			_standInShield.SetData(data);
			return _standInShield;
		}
	}
}
