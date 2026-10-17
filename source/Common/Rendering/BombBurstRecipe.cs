// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// Host-side bomb visuals, matching the real tModLoader 1.4.4.9 projectile type 28 block
	/// (20 smoke, 10 fast torches, 10 slow torches, 4 smoke gores). Torch dust lights itself.
	/// This recipe does not add a world light and does not touch tiles or combat.
	/// The 22 px box is centered on the article: top-left is the center minus 11, which is where
	/// type 28's Resize(22, 22) leaves Entity.position. Gore velocity starts at zero, is multiplied
	/// by 0.4, then each component is shifted by ±1. Order measured in that binary: (+1,+1), (-1,+1), (+1,-1), (-1,-1).
	/// </summary>
	public interface IBombBurstSink
	{
		void SpawnDust(float left, float top, int width, int height, int type, int alpha, float scale, float velocityScale, bool noGravity);
		/// <summary>Host returns Main.rand.Next(61, 64), the three smoke gore ids.</summary>
		int NextGoreType();
		void SpawnGore(float x, float y, int type, float scale, float velocityScale, float addX, float addY);
		void VanillaExplosionSound(float centerX, float centerY);
	}

	public static class BombBurstRecipe
	{
		public const int Box = 22;
		public const float HalfBox = 11f;
		public const int SmokeCount = 20;
		public const int SmokeType = 31;
		public const int SmokeAlpha = 100;
		public const float SmokeScale = 1.5f;
		public const float SmokeVelocityScale = 1.4f;
		public const int TorchCount = 10;
		public const int TorchType = 6;
		public const float TorchFastScale = 2.5f;
		public const float TorchFastVelocityScale = 5f;
		public const float TorchSlowScale = 1.5f;
		public const float TorchSlowVelocityScale = 3f;
		public const int GoreCount = 4;
		public const float GoreScale = 1f;
		public const float GoreVelocityScale = 0.4f;
		public const int GoreTypeMin = 61;
		public const int GoreTypeExclusiveMax = 64;

		public static readonly (float X, float Y)[] GoreOffset =
		{
			(1f, 1f), (-1f, 1f), (1f, -1f), (-1f, -1f),
		};

		public static void Emit(IBombBurstSink sink, float centerX, float centerY, bool vanillaSound)
		{
			float left = centerX - HalfBox;
			float top = centerY - HalfBox;
			for (int i = 0; i < SmokeCount; i++)
				sink.SpawnDust(left, top, Box, Box, SmokeType, SmokeAlpha, SmokeScale, SmokeVelocityScale, noGravity: false);
			for (int i = 0; i < TorchCount; i++)
				sink.SpawnDust(left, top, Box, Box, TorchType, 0, TorchFastScale, TorchFastVelocityScale, noGravity: true);
			for (int i = 0; i < TorchCount; i++)
				sink.SpawnDust(left, top, Box, Box, TorchType, 0, TorchSlowScale, TorchSlowVelocityScale, noGravity: false);
			for (int i = 0; i < GoreCount; i++)
			{
				int type = sink.NextGoreType();
				(float x, float y) = GoreOffset[i];
				sink.SpawnGore(left, top, type, GoreScale, GoreVelocityScale, x, y);
			}
			if (vanillaSound)
				sink.VanillaExplosionSound(centerX, centerY);
		}
	}
}
