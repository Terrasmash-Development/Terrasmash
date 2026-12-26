// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Css
{
	public enum CountdownPhase
	{
		Off,
		/// <summary>The "Ready" graphic with its gauge; fighters exist but take no input.</summary>
		Ready,
		/// <summary>"GO!": input is on.</summary>
		Go,
		Done,
	}

	/// <summary>What happened in one frame of the countdown.</summary>
	[Flags]
	public enum CountdownCue
	{
		None = 0,
		/// <summary>Ready's first frame: the start voice (<see cref="CssCountdown.StartVoice"/>).</summary>
		StartVoice = 1,
		/// <summary>Ready finished: fighters take input from now on (the game's fn_8016B7F8: ftLib_EnableAllInput).</summary>
		InputOn = 2,
		/// <summary>GO's frame 10: the GO voice (<see cref="CssCountdown.GoVoice"/>).</summary>
		GoVoice = 4,
		/// <summary>GO finished: the damage HUD shows (the game's fn_8016B784: hud_enabled = 1).</summary>
		HudOn = 8,
	}

	/// <summary>
	/// Melee's match start, as a frame timeline (docs/CSS_MATCH_START.md 2.1, read in the decomp's if_2F6E.c / if_2F72.c
	/// and gmvs.c): gm_Scene_Vs_OnEnter shows status element 3 ("Ready" and its gauge) with the callbacks fn_8016B7B4
	/// (first frame) and fn_8016B7F8 (when its animation ends). Element 3 plays sound 0x7C85D at its frame 0.
	/// fn_8016B7F8 turns every fighter's input on and shows element 4 ("GO!"), which plays 0x7C857 at its frame 10 and,
	/// when its animation ends, calls fn_8016B784 (the HUD appears). An element lasts until its joint animation ends:
	/// in the user's IfAll.usd (ScInfCnt_scene_models 3 and 4) that is 85 frames for Ready and 40 for GO, the defaults
	/// here; tools/css_convert writes the measured numbers to css_layout.json and the mod reads them from there.
	///
	/// Melee's start is "Ready" with a gauge, then "GO!" (the big 3-2-1 numbers are Brawl's): this is that.
	/// Terraria-free.
	/// </summary>
	public sealed class CssCountdown
	{
		public const int DefaultReadyFrames = 85, DefaultGoFrames = 40;
		public const int StartVoice = 0x7C85D, GoVoice = 0x7C857;

		/// <summary>The GO element plays its voice at this frame of its animation.</summary>
		public const int GoVoiceFrame = 10;

		public int ReadyFrames = DefaultReadyFrames;
		public int GoFrames = DefaultGoFrames;

		public CountdownPhase Phase { get; private set; } = CountdownPhase.Off;

		/// <summary>Frame inside the current phase (0 = its first frame).</summary>
		public int PhaseFrame { get; private set; }

		/// <summary>Frames since <see cref="Start"/>.</summary>
		public int Total { get; private set; }

		/// <summary>True from the first Ready frame until Ready ends: the fighters must get neutral pads.</summary>
		public bool InputLocked => Phase == CountdownPhase.Ready;

		/// <summary>False until GO ends.</summary>
		public bool HudVisible => Phase == CountdownPhase.Done || Phase == CountdownPhase.Off;

		public bool Running => Phase == CountdownPhase.Ready || Phase == CountdownPhase.Go;

		/// <summary>0..1, how full Ready's gauge is (1 at its first frame, 0 at its last).</summary>
		public float Gauge => Phase == CountdownPhase.Ready && ReadyFrames > 1
			? 1f - Math.Clamp(PhaseFrame / (float)(ReadyFrames - 1), 0f, 1f)
			: Phase == CountdownPhase.Ready ? 1f : 0f;

		public void Start()
		{
			Phase = CountdownPhase.Ready;
			PhaseFrame = -1;
			Total = -1;
		}

		public void Stop()
		{
			Phase = CountdownPhase.Off;
			PhaseFrame = 0;
		}

		/// <summary>Stops the countdown; true when it had not reached the input-on frame yet (whatever GO would have started has not).</summary>
		public bool Cut()
		{
			bool early = Phase == CountdownPhase.Ready;
			Stop();
			return early;
		}

		/// <summary>Advances one frame (call once per game tick, 60 Hz) and returns what happened on it.</summary>
		public CountdownCue Step()
		{
			if (!Running)
				return CountdownCue.None;
			Total++;
			PhaseFrame++;
			var cue = CountdownCue.None;
			if (Phase == CountdownPhase.Ready)
			{
				if (PhaseFrame == 0)
					cue |= CountdownCue.StartVoice;
				if (PhaseFrame >= ReadyFrames)
				{
					Phase = CountdownPhase.Go;
					PhaseFrame = 0;
					cue |= CountdownCue.InputOn;
				}
			}
			if (Phase == CountdownPhase.Go)
			{
				if (PhaseFrame == GoVoiceFrame)
					cue |= CountdownCue.GoVoice;
				if (PhaseFrame >= GoFrames)
				{
					Phase = CountdownPhase.Done;
					cue |= CountdownCue.HudOn;
				}
			}
			return cue;
		}
	}
}
