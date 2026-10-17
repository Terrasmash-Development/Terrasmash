// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Fighters
{
	/// <summary>
	/// One rendered animation. The sheet is a vertical strip of Frames cells with no
	/// padding, which is the layout Terraria slices by texture height / frame count.
	/// </summary>
	public readonly struct AnimClip
	{
		/// <summary>Melee's action name, which is also the sheet's file name.</summary>
		public readonly string Name;

		/// <summary>Cells in the rendered sheet.</summary>
		public readonly int Frames;

		/// <summary>Length of the Melee animation the sheet was sampled from, in frames.</summary>
		public readonly int SourceFrames;

		public AnimClip(string name, int frames, int sourceFrames)
		{
			Name = name; Frames = frames; SourceFrames = sourceFrames;
		}

		/// <summary>Real frames each cell is held for, to play back at Melee's own speed.</summary>
		public float FramesPerCell => Frames <= 0 ? 1f : (float)SourceFrames / Frames;
	}

	/// <summary>
	/// Which Melee action a given movement state should be drawn as.
	///
	/// These are Melee's own action names, so this table is the same for all 26 fighters.
	/// That is the single reason adding another fighter needs no new animation code: dump
	/// its PlXx.dat, render the same action list, and this resolver already fits.
	/// </summary>
	public static class MeleeAnimMap
	{
		public const string Idle = "Wait1";
		public const string Walk = "WalkMiddle";
		public const string Run = "Run";
		public const string JumpSquat = "Squat";
		public const string Jump = "JumpF";
		public const string Fall = "Fall";
		public const string Land = "Landing";
		public const string Hurt = "DamageN1";
		public const string Shield = "Guard";
		public const string Grab = "CatchWait";

		/// <summary>The clip for a movement state. Airborne splits on whether we are rising.</summary>
		public static string ForState(MoveState state, bool rising) => state switch
		{
			MoveState.Walk => Walk,
			MoveState.Dash => Run,
			MoveState.Run => Run,
			MoveState.Turn => Idle,
			MoveState.JumpSquat => JumpSquat,
			MoveState.Airborne => rising ? Jump : Fall,
			MoveState.Landing => Land,
			_ => Idle,
		};

		public const string FlyN = "DamageFlyN";
		public const string FlyHi = "DamageFlyHi";
		public const string FlyLw = "DamageFlyLw";
		public const string FlyTop = "DamageFlyTop";
		public const string FlyRoll = "DamageFlyRoll";
		public const string DamageFall = "DamageFall";

		/// <summary>
		/// Which fly animation a launch uses. Melee splits the launched state into
		/// DamageFlyN / Hi / Lw / Top by the trajectory, so a spike and an uppercut do not
		/// read the same. The thresholds here are the obvious quadrant split; Melee's exact
		/// boundaries are not extracted, and that is noted in PARITY.md.
		/// </summary>
		public static string ForLaunch(float vx, float vy)
		{
			float ax = System.MathF.Abs(vx);
			if (vy > ax * 2f) return FlyTop;      // almost straight up
			if (vy > ax * 0.5f) return FlyHi;     // upward
			if (vy < -ax * 0.5f) return FlyLw;    // downward, a spike
			return FlyN;                          // mostly sideways
		}

		/// <summary>States whose clip loops rather than playing once.</summary>
		public static bool Loops(string clip)
			=> clip == Idle || clip == Walk || clip == Run || clip == Fall || clip == Shield
			   || clip == FlyN || clip == FlyHi || clip == FlyLw || clip == FlyTop
			   || clip == FlyRoll || clip == DamageFall;
	}
}
