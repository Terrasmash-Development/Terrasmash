// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Physics
{
	/// <summary>
	/// The single bridge between Melee's world units and Terraria's pixels.
	/// Melee and Terraria both tick at 60 fps, so only distance needs converting.
	/// Keep every Melee value in its own units and convert once, here -- mixing
	/// the two is how a port stops feeling like the original.
	/// </summary>
	public static class MeleeUnits
	{
		/// <summary>
		/// Terraria pixels per Melee world unit. The one number to tune.
		///
		/// 3.5 puts Mario at 11.98 * 3.5 = 42 pixels, which is exactly Terraria's own
		/// player height. Because every distance in the mod passes through here,
		/// changing it rescales the fighter, his walk, his jump, his knockback and the
		/// arena together -- so matching the host's character size does not need the
		/// physics retuning by hand, and every other fighter inherits the same ratio
		/// from its own model height.
		/// </summary>
		public const float ToPixels = 3.5f;

		/// <summary>
		/// Height of one sprite cell, in pixels. The renderer frames the camera so the
		/// cell covers exactly CellHeight / ToPixels Melee units, which is what keeps the
		/// drawn fighter the same size as the one the physics is moving.
		/// </summary>
		public const int CellHeight = 56;

		/// <summary>
		/// Cell width. Wider than the fighter is tall on purpose: the widest poses in the
		/// set are the throws and the ledge options, and the whole set has to share one
		/// scale or the fighter changes size when he changes action. A narrow cell makes
		/// the width the binding constraint and shrinks every standing frame to fit a
		/// pose nobody is looking at. Terraria slices a sheet by height, so width is free.
		/// </summary>
		public const int CellWidth = 64;

		/// <summary>Melee units the sprite cell spans vertically. The renderer reads this.</summary>
		public const float CellUnits = CellHeight / ToPixels;

		/// <summary>Terraria's own run speed, for reference: 3 px/tick.</summary>
		public const float TerrariaRunSpeed = 3f;

		public static float Px(float meleeUnits) => meleeUnits * ToPixels;
	}
}
