// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// How big an effects render target is (pure; tools/damage EffectsTargetTests). It holds what the layer draws, clipped
	/// to 1.5 screens, at one texel per screen pixel. A box that does not fit the graphics profile's largest texture is
	/// drawn at a lower density and stretched back: never cropped (a cropped target shows as a straight cut on screen).
	/// </summary>
	public static class EffectsTargetSize
	{
		/// <summary>Largest texture side of XNA's profiles. tModLoader runs HiDef.</summary>
		public const int HiDefMax = 4096, ReachMax = 2048;

		public static int Max(bool hiDef) => hiDef ? HiDefMax : ReachMax;

		/// <summary>
		/// The pixels needed for a box of half size hw x hh (Melee units) at <paramref name="density"/> texels per unit.
		/// <c>Scale</c> (1 when it fits) multiplies the density on both axes; it goes in steps of 1/32 so a box that grows
		/// a little every frame does not resample the effects every frame.
		/// </summary>
		public static (int W, int H, float Scale) Fit(float hw, float hh, float density, int max)
		{
			float w = hw * 2f * density, h = hh * 2f * density, side = MathF.Max(w, h), scale = 1f;
			if (MathF.Ceiling(side) + 2f > max)
				scale = MathF.Floor((max - 2) / side * 32f) / 32f;
			scale = MathF.Max(scale, 1f / 32f);
			return (Math.Clamp((int)MathF.Ceiling(w * scale) + 2, 8, max), Math.Clamp((int)MathF.Ceiling(h * scale) + 2, 8, max), scale);
		}

		/// <summary>The side to allocate for a needed side: a quarter more, in steps of 32, within the maximum.</summary>
		public static int Allocate(int need, int max) => Math.Min(max, (need + need / 4 + 31) & ~31);
	}
}
