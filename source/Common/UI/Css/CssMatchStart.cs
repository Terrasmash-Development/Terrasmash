// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// Plays a Melee sound by its id, for the select screen and the match start. The audio piece (Common/Audio, agent
	/// w1-sounds) registers itself in <see cref="CssMatchStart.Sound"/> when it can play the user's .ssm banks; until then
	/// the screen logs each id once and uses Terraria's menu clicks for its four menu sounds.
	/// </summary>
	public interface ICssSoundSink
	{
		/// <summary>A sound as the screen asks for it: lbAudioAx_800237A8(id, 0x7F, 0x40), or lbAudioAx_80023870 with the
		/// 4th argument <paramref name="arg"/> (0 when there is none). Voices (0x7535.., 0x7C85D, 0x7C857) come here too.</summary>
		void PlaySound(int id, int arg);

		/// <summary>lbAudioAx_80024030(which): 0 back, 1 forward, 2 move, 3 error (sound ids 0xAC, 0xAD, 0xAE, 0xAF).</summary>
		void PlayMenuSound(int which);
	}

	/// <summary>
	/// The select screen and the match start, as other pieces see them (docs/CSS_MATCH_START.md, "Implementation" and
	/// "Attempt 2" sections): hooks to read, events to subscribe to, and the sound sink to register. Terraria-free.
	/// </summary>
	public static class CssMatchStart
	{
		/// <summary>The four menu sound ids of lbAudioAx_80024030 (its table: back, forward, move, error).</summary>
		public static int MenuSoundId(int which) => which switch { 0 => 0xAC, 1 => 0xAD, 2 => 0xAE, 3 => 0xAF, _ => -1 };

		/// <summary>The audio piece sets this. Null: ids are logged once and the menu sounds use Terraria's clicks.</summary>
		public static ICssSoundSink Sound;

		/// <summary>
		/// True while the select screen is up, including the frames after Start or BACK while the buttons that closed it
		/// are still held (the world stays paused until they are released). The arena-anchor key must ignore presses then.
		/// </summary>
		public static bool ScreenOpen { get; internal set; }

		/// <summary>
		/// True during "Ready": the fighters must get NEUTRAL pads (the game turns input on only when Ready ends, its
		/// fn_8016B7F8). HOOK 1, for Common/Input/MeleeControls.Read: return a neutral pad while this is true.
		/// </summary>
		public static bool InputLocked { get; internal set; }

		/// <summary>
		/// terrarian-p1: true while the countdown is in its Ready phase, for the Terrarian (MeleePlayer.SetControls / PostUpdateRunSpeeds
		/// hold him: TerrarianPick.HoldDuringReady). Not <see cref="InputLocked"/>: that one stays false while the engine's start lock is
		/// armed (the fighters' real pads reach the engine then), and the Terrarian has no engine lock.
		/// </summary>
		public static bool TerrarianHeld { get; internal set; }

		/// <summary>Writes both locks from the countdown's Ready phase and whether the engine's start lock is armed.</summary>
		internal static void SetPadLock(bool countdownReady, bool nativeLockArmed)
		{
			TerrarianHeld = countdownReady; // tp1-ready-flag
			InputLocked = countdownReady && !nativeLockArmed;
		}

		/// <summary>
		/// During "Ready": the engine steps left until the countdown's "GO" tick (the frame of this tick included), else 0.
		/// EngineDriver asks the match start's creation for this start lock (mtb_set_start_lock, docs/ENGINE_READY_INPUT.md),
		/// so the engine turns the input on at the same tick <see cref="InputLocked"/> would end; while that lock is armed
		/// InputLocked stays false and the real pads reach the engine, as in Melee VS.
		/// </summary>
		public static int ReadyStepsLeft { get; internal set; }

		/// <summary>False from Start until "GO!" ends (the game's fn_8016B784). HOOK 2, for Common/UI/MeleeHUD.Draw: draw
		/// nothing while this is false.</summary>
		public static bool HudVisible { get; internal set; } = true;

		/// <summary>The mode picked on the screen at the last Start (Terrasmash by default).</summary>
		public static TerrasmashMode Rules { get; internal set; } = TerrasmashModes.Default;

		/// <summary>Who plays, as the last Start handed it over (port order).</summary>
		public static IReadOnlyList<CssParticipant> LastPlan { get; internal set; } = Array.Empty<CssParticipant>();

		/// <summary>The whole plan of the last Start (mode, ports, fighters, the anchor once the stage select added it).</summary>
		public static TerrasmashMatchPlan LastMatchPlan { get; internal set; }

		/// <summary>Raised at Start with the mode picked (after the screen applied it through TerrasmashSystem).</summary>
		public static event Action<TerrasmashMode> RulesChosen;

		/// <summary>
		/// Raised at Start: every Start is a NEW match, so the fighter must be created again even when it is the same
		/// fighter (EngineDriver.SelectFighter re-creates only when the fighter changes, and MeleeModes.SetMode waits for
		/// the next creation). The damage-modes piece is subscribed already (Common/Modes/SelectScreenLink.cs, BY NAME
		/// through reflection, like <see cref="ScreenOpen"/>: do not rename either) and calls MeleeModes.RequestRecreate(),
		/// served by EngineDriver's hook H2 of docs/DAMAGE_MODES.md. The argument says why.
		/// </summary>
		public static event Action<string> FighterRecreateRequested;

		internal static bool HasRecreateHandler => FighterRecreateRequested != null;

		internal static void RaiseRulesChosen(TerrasmashMode rules) => RulesChosen?.Invoke(rules);

		internal static void RaiseRecreate(string why) => FighterRecreateRequested?.Invoke(why);
	}
}
