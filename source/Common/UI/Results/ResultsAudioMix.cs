// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Results
{
	/// <summary>Preserves Melee's relative music/voice mix with room for both FNA streams to sum without clipping.</summary>
	public static class ResultsAudioMix
	{
		public const float OriginalMusicGain = (254f / 255f) * (254f / 255f);

		// Two independent streams can each peak at full scale. Apply the same master gain to both.
		public static float Headroom(float effectsGain) => 0.5f / Math.Max(1f, effectsGain);
		public static float Music(float musicVolume, float fanfareVolume, float effectsGain)
			=> OriginalMusicGain * musicVolume * fanfareVolume * Headroom(effectsGain);
		public static float Effects(float effectsGain) => effectsGain * Headroom(effectsGain);
	}
}
