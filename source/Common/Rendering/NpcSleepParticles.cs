using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// U14: a Zzz of <see cref="NpcSleepFx"/> as the particle record the engine would publish for Melee's own (mtb.h MtbParticle),
	/// so EffectsPainter draws it with the same formulas as every other Melee particle. Only the fields the painter reads are set;
	/// the values come from the particle recipe generated from the player's archives.
	/// </summary>
	public static class NpcSleepParticles
	{
		/// <summary>The record of <paramref name="puff"/> for the stage whose origin is (originPxX, originPxY); <paramref name="bank"/> is
		/// the efAsync bank index of EfCoData (0 in every build, but the caller reads it from the DLL's bank list).</summary>
		public static MtbParticle Make(in NpcSleepFx.Puff puff, float originPxX, float originPxY, int bank)
		{
			float x = (puff.X - originPxX) / MeleeUnits.ToPixels, y = (originPxY - puff.Y) / MeleeUnits.ToPixels;
			return new MtbParticle
			{
				PosX = x, PosY = y, PosZ = puff.Z,
				PrevX = x, PrevY = y, PrevZ = puff.Z,
				Size = puff.Size, ScaleX = 1f, ScaleY = 1f,
				Kind = NpcSleepFx.Kind,
				Prim = ((uint)puff.Alpha << 24) | NpcSleepFx.PrimRgb, Env = NpcSleepFx.Env, Mat = NpcSleepFx.Mat,
				Tex = (uint)bank | ((uint)NpcSleepFx.TexGroup << 8) | ((uint)NpcSleepFx.TexPose << 16) | ((uint)NpcSleepFx.TexPalette << 24),
				Acmp = NpcSleepFx.AlphaCompare,
				Flags = NativeEffects.PDrawn,
			};
		}
	}
}
