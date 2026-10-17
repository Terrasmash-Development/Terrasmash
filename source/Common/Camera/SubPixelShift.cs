// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// The sub-pixel shift of Main.GameViewMatrix (docs/RENDER_BUGS.md, "Arreglo (ronda tras la verificacion)", P2-2). XNA only, no
	/// Terraria, so a synthetic host runs the very code the mod runs. SpriteViewMatrix.Rebuild (IL of tModLoader.dll) builds
	///   _zoomMatrix                     = T(-translation) * S(zoom)
	///   _transformationMatrix           = T(1/256) * effects * _zoomMatrix
	///   _normalizedTransformationMatrix = Invert(effects) * _zoomMatrix * ortho
	/// and every caller subtracts the WHOLE-pixel Main.screenPosition itself. The world (TransformationMatrix: tiles, walls, NPCs,
	/// projectiles, players, the fighter) is moved by the fraction Terraria's truncation dropped. What Terraria draws with
	/// ZoomMatrix (combat text, health bars and every InterfaceScaleType.Game layer, chat and emote bubbles, entity markers, the
	/// breath bubbles, Utils.ToScreenPosition) must move the same, or it trembles up to `zoom` pixels against the world; so must
	/// NormalizedTransformationmatrix (other mods' vertex trails). ZoomMatrix's callers flip their own positions under reversed
	/// gravity (the effects matrix is not in ZoomMatrix; DoDraw's combat text tests gravDir == -1), so its shift flips with them.
	/// </summary>
	public static class SubPixelShift
	{
		/// <summary>TransformationMatrix: the fraction in world pixels, before the effects (gravity flip) and the zoom.</summary>
		public static Matrix World(Matrix transformation, Vector2 sub)
			=> Matrix.CreateTranslation(-sub.X, -sub.Y, 0f) * transformation;

		/// <summary>ZoomMatrix: the same world fraction, in the (already flipped) coordinates its callers pass.</summary>
		public static Matrix Zoom(Matrix zoomMatrix, Vector2 sub, SpriteEffects effects)
		{
			float x = (effects & SpriteEffects.FlipHorizontally) != 0 ? -sub.X : sub.X;
			float y = (effects & SpriteEffects.FlipVertically) != 0 ? -sub.Y : sub.Y;
			return Matrix.CreateTranslation(-x, -y, 0f) * zoomMatrix;
		}

		/// <summary>NormalizedTransformationmatrix: as the world (its Invert(effects) is the same flip for these involutions).</summary>
		public static Matrix Normalized(Matrix normalized, Vector2 sub)
			=> Matrix.CreateTranslation(-sub.X, -sub.Y, 0f) * normalized;
	}
}
