// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using ReLogic.Utilities;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Systems
{
	/// <summary>
	/// Silences Terraria's player sounds during a match.
	///
	/// Terraria grunts, splashes and swings whenever the player does anything, and none
	/// of it belongs to a Smash match -- the jump "oof" in particular fires on every
	/// short hop and immediately breaks the illusion. These are muted at the source,
	/// which also leaves room for Melee's own audio once it is extracted.
	///
	/// Only the PLAYER's own sounds go. The world keeps its own: an enemy's noise is
	/// information the player needs, and muting everything would make the mod feel
	/// broken rather than focused.
	///
	/// Melee's audio lives in .ssm files on the disc as DSP ADPCM, and the subaction
	/// scripts already carry the SFX ids to trigger it with -- Mario's fireball is
	/// 180007. Extracting and converting them is its own pipeline step; until then this
	/// class only removes, it does not add.
	/// </summary>
	public class MatchAudioSystem : ModSystem
	{
		public override void Load()
		{
			if (Main.dedServ)
				return;

			// tModLoader's detour namespace. Filtering here catches every caller,
			// including Terraria's own update code, which no ModPlayer hook reaches.
			On_SoundEngine.PlaySound_refSoundStyle_Nullable1_SoundUpdateCallback += Filter;
		}

		public override void Unload()
		{
			if (Main.dedServ)
				return;
			On_SoundEngine.PlaySound_refSoundStyle_Nullable1_SoundUpdateCallback -= Filter;
		}

		private static SlotId Filter(
			On_SoundEngine.orig_PlaySound_refSoundStyle_Nullable1_SoundUpdateCallback orig,
			ref SoundStyle style, Vector2? position, SoundUpdateCallback callback)
		{
			if (Muted(style))
				return SlotId.Invalid;
			return orig(ref style, position, callback);
		}

		private static bool Muted(SoundStyle style)
		{
			if (!MatchModeSystem.MatchActive)
				return false;

			// Swinging, digging and placing: the match blocks item use anyway, so any of
			// these that still escape are leftovers.
			return style.IsTheSameAs(SoundID.Item1)      // generic swing
			       || style.IsTheSameAs(SoundID.Dig)
			       || style.IsTheSameAs(SoundID.Tink)
			       || style.IsTheSameAs(SoundID.Splash)
			       || style.IsTheSameAs(SoundID.DoubleJump)
			       || style.IsTheSameAs(SoundID.Run)
			       || style.IsTheSameAs(SoundID.PlayerHit)
			       || style.IsTheSameAs(SoundID.PlayerKilled)
			       || style.IsTheSameAs(SoundID.Grab);
		}
	}
}
