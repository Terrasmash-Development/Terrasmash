// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Physics
{
	/// <summary>
	/// Swimming: Ultimate's buoyancy on top of Terraria's own breath.
	///
	/// Melee has no swimming at all, so the water physics come from the series itself --
	/// Brawl added swimming and Ultimate sped it up. But Ultimate's drowning rule, where
	/// the fighter sinks and dies on a timer, is far too harsh in a world made largely
	/// of water: a Terraria lake would be an instant KO.
	///
	/// So the physics are Smash's and the danger is Terraria's. The host already counts
	/// your breath and already decides when you are out of it; when that happens the
	/// fighter starts taking percent instead of losing a stock, which keeps the host's
	/// own system in charge of the thing it is good at.
	///
	///   buoyancy          0.1 units/frame^2   (Ultimate; Brawl and Smash 4 used 0.08)
	///   max rise speed    3 units/frame       (Ultimate; Brawl and Smash 4 used 1)
	///   out of breath     15% a second, from Terraria's own breath counter
	///
	/// EVIDENCE: the buoyancy figures are documented on SmashWiki. The 15% is a design
	/// choice, not an extracted value, and is listed in PARITY.md as such.
	/// </summary>
	public class WaterState
	{
		/// <summary>Upward acceleration in water, Melee/Smash units per frame squared.</summary>
		public const float Buoyancy = 0.1f;

		/// <summary>Fastest a fighter rises through water, units per frame.</summary>
		public const float MaxRiseSpeed = 3f;

		/// <summary>Percent added per second once the breath runs out.</summary>
		public const float DrowningPercentPerSecond = 15f;

		public bool InWater;
		public int Frames;              // frames spent in the water this dip
		public int DrowningFrames;      // frames spent with no breath left

		/// <summary>Percent to add this frame. Zero until the breath is gone.</summary>
		public float PercentThisFrame { get; private set; }

		/// <summary>True once the breath has run out and the fighter is taking damage.</summary>
		public bool Drowning;

		/// <summary>
		/// One frame in the water. Returns the vertical velocity after buoyancy.
		/// </summary>
		/// <param name="outOfBreath">Terraria's own verdict: Player.breath has hit zero.</param>
		public float Step(float verticalVelocity, bool outOfBreath, bool holdingUp)
		{
			Frames++;
			Drowning = outOfBreath;
			PercentThisFrame = 0f;

			if (outOfBreath)
			{
				DrowningFrames++;
				// Spread evenly rather than in a lump once a second, so the number on
				// screen climbs the way a Melee percent does.
				PercentThisFrame = DrowningPercentPerSecond / 60f;
			}
			else
			{
				DrowningFrames = 0;
			}

			// Buoyancy replaces gravity rather than adding to it: the fighter floats up
			// instead of falling slowly.
			float v = verticalVelocity + Buoyancy;
			if (holdingUp)
				v += Buoyancy;                       // kicking upward
			return Math.Min(v, MaxRiseSpeed);
		}

		public void Enter()
		{
			if (!InWater)
			{
				InWater = true;
				Frames = 0;
				DrowningFrames = 0;
				Drowning = false;
			}
		}

		public void Exit()
		{
			InWater = false;
			Frames = 0;
			DrowningFrames = 0;
			Drowning = false;
			PercentThisFrame = 0f;
		}
	}
}
