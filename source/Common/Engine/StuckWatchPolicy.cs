// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// kirby-stuck (user, 2026-10-23: "ya no me deja mover del punto en el que estoy ... podia verse sus animaciones bien, ni up B servia, y se
	/// arreglo cambiando de personaje"): the pure rule that notices a fighter the player is steering but that does not go anywhere, so the next
	/// time leaves evidence in client.log instead of a story. Terraria-free (tools/damage/KirbyStuckTests.cs).
	///
	/// A step counts as suspicious when ALL of these hold: the pad asks for a move (the stick pushed sideways or up, or a jump button); the
	/// fighter's action advances (its frame or its action changed: the engine is alive and animating); no hitlag; the input is not held back;
	/// the fighter holds nobody; and the action is not one that stands still by design (guard, a ledge hang, being held, a grab hold, down...).
	/// "Does not go anywhere" is NOT "the position never changes": a fighter jammed between two walls (the bench's wedge: found with no grab
	/// involved) is pushed ±1.35 u every other step by its own run and the collision that gives it back, so it vibrates in place. A run of
	/// suspicious steps is therefore anchored where it began and lasts while the fighter stays within <see cref="BoxUnits"/> of the anchor;
	/// going further starts a new run. <see cref="ReportFrames"/> steps in a row (1.5 s) produce ONE report, and the same episode is told
	/// again only at <see cref="RepeatFrames"/>; anything else (the pad lets go, a hitlag, a hold) ends the episode.
	/// Pressing a wall for 1.5 s reports too: the dump carries the surroundings that tell a wall from a wedge.
	/// </summary>
	public sealed class StuckWatchPolicy
	{
		/// <summary>1.5 s at 60 Hz of suspicious steps in a row before the first report.</summary>
		public const int ReportFrames = 90;

		/// <summary>The same episode is told again when it reaches these many steps (5 s, 15 s, 30 s, 60 s), never more often.</summary>
		public static readonly int[] RepeatFrames = { 300, 900, 1800, 3600 };

		/// <summary>The fighter is still "in place" while it stays this close (Melee units, each axis) to where the run began: about 10 px, a wedge's vibration is 1.35 u.</summary>
		public const float BoxUnits = 3f;

		/// <summary>The stick asks for a sideways move from this far (the walk threshold is lower; this keeps drift out), up from this far.</summary>
		public const float SideDemand = 0.55f, UpDemand = 0.7f;

		/// <summary>MtbPad.Buttons bits of the jump buttons (X, Y: melee_core's pad word).</summary>
		public const uint JumpButtons = (1u << 10) | (1u << 11);

		/// <summary>Consecutive suspicious steps of the current run (the episode's length once it was reported).</summary>
		public int Frames { get; private set; }

		/// <summary>Reports made in the current episode.</summary>
		public int Reports { get; private set; }

		/// <summary>Episodes reported since the session began.</summary>
		public int Episodes { get; private set; }

		private float _anchorX, _anchorY;

		public void Reset()
		{
			Frames = 0;
			Reports = 0;
		}

		/// <summary>True when the pad asks the fighter to go somewhere: sideways, up, or a jump button.</summary>
		public static bool Demands(in MtbPad pad)
			=> Math.Abs(pad.StickX) >= SideDemand || pad.StickY >= UpDemand || (pad.Buttons & JumpButtons) != 0;

		/// <summary>
		/// Actions in which standing still while the player pushes the stick is what Melee does (ftCo_MS_*): dead / sleeping / rebirth, the
		/// guard family, down and passive, shield break, a held or holding fighter (grab, throw, captured, thrown), a ledge hang, the appeal,
		/// being carried, the specials that hold a fighter (the captures of Yoshi, Koopa, Kirby, Mewtwo...), the entry, ice and the barrel.
		/// </summary>
		public static bool StandsStillByDesign(int action)
			=> (action >= 0 && action <= 13)        // DeadDown..RebirthWait
			|| (action >= 174 && action <= 177)    // Lift*
			|| (action >= 178 && action <= 211)    // Guard*, Down*, Passive*, ShieldBreak*, Furafura
			|| (action >= 212 && action <= 243)    // Catch*, Throw*, Capture*, Escape*, Thrown*
			|| (action >= 252 && action <= 270)    // Cliff*, Appeal*, Shouldered*
			|| (action >= 271 && action <= 304)    // captured / held by a special, Bury, Barrel
			|| (action >= 305 && action <= 340);   // warp star, hammer, mushrooms, entry, ice, master / crazy hand captures

		public readonly struct Sample
		{
			public readonly bool Demands, Alive, Hitlag, Locked, Holding;
			public readonly int Action;
			public readonly float X, Y;

			public Sample(bool demands, bool alive, bool hitlag, bool locked, bool holding, int action, float x, float y)
			{
				Demands = demands; Alive = alive; Hitlag = hitlag; Locked = locked; Holding = holding; Action = action; X = x; Y = y;
			}
		}

		/// <summary>The sample of one step from the state before it and after it. <paramref name="locked"/>: the input is held back (start countdown, menus).</summary>
		public static Sample Measure(in MtbPad pad, in MtbFighterState before, in MtbFighterState after, bool locked, bool holding)
		{
			bool alive = after.Exists != 0 && before.Exists != 0 && before.Generation == after.Generation
			             && (after.ActionState != before.ActionState || after.ActionFrame != before.ActionFrame);
			return new Sample(Demands(pad), alive, after.HitlagFrames > 0f, locked, holding, after.ActionState, after.PosX, after.PosY);
		}

		/// <summary>One step. True when this step is the one to report (the first report of an episode at <see cref="ReportFrames"/>, then at <see cref="RepeatFrames"/>).</summary>
		public bool Observe(in Sample s)
		{
			bool suspicious = s.Demands && s.Alive && !s.Hitlag && !s.Locked && !s.Holding && !StandsStillByDesign(s.Action);
			if (!suspicious)
			{
				Reset();
				return false;
			}
			if (Frames == 0 || Math.Abs(s.X - _anchorX) > BoxUnits || Math.Abs(s.Y - _anchorY) > BoxUnits)
			{
				// a run begins here: the fighter went somewhere (a walk, a jump, a fall) or this is the first suspicious step
				_anchorX = s.X;
				_anchorY = s.Y;
				Frames = 0;
				Reports = 0;   // an episode that was reported ended: the next report opens a new one
			}
			Frames++;
			int due = Reports == 0 ? ReportFrames : Reports - 1 < RepeatFrames.Length ? RepeatFrames[Reports - 1] : int.MaxValue;
			if (Frames < due)
				return false;
			if (Reports == 0)
				Episodes++;
			Reports++;
			return true;
		}
	}

	/// <summary>
	/// kirby-stuck: what the tiles around a fighter's feet look like, so one [stuck] line says a wall from a wedge from a fighter inside
	/// the rock. Pure: it reads cells through a delegate (the CollisionMesh grid in the game, a grid in the tests).
	/// </summary>
	public static class StuckSurroundings
	{
		/// <summary>How far the probes look (pixels) and the step they walk.</summary>
		public const int ReachPx = 48, StepPx = 2;

		private static readonly float[] BodyHeights = { 3f, 12f, 24f };   // one array for every probe (the hole rescue probes each step it is in a hole column)

		public readonly struct Result
		{
			/// <summary>The feet, or the point 3 px above them, are inside a solid shape.</summary>
			public readonly bool InsideSolid;
			/// <summary>Pixels from the feet column to the nearest solid at the body heights, to the left and right (ReachPx + 1 = none within reach).</summary>
			public readonly int LeftPx, RightPx;
			/// <summary>Pixels to the nearest solid above the head column (ReachPx * 2 + 1 = none).</summary>
			public readonly int CeilingPx;
			/// <summary>The gap between the two walls when both are within reach (-1 otherwise): the width a fighter would have to fit.</summary>
			public int GapPx => LeftPx <= ReachPx && RightPx <= ReachPx ? LeftPx + RightPx : -1;

			public Result(bool inside, int left, int right, int ceiling) { InsideSolid = inside; LeftPx = left; RightPx = right; CeilingPx = ceiling; }

			public override string ToString()
				=> $"inside solid {InsideSolid}, wall left {(LeftPx > ReachPx ? "none" : LeftPx + " px")}, wall right {(RightPx > ReachPx ? "none" : RightPx + " px")}, " +
				   $"gap {(GapPx < 0 ? "open" : GapPx + " px")}, ceiling {(CeilingPx > ReachPx * 2 ? "none" : CeilingPx + " px")}";
		}

		/// <summary>
		/// Probes from the feet (world pixels). <paramref name="solidAt"/> answers "is this world pixel inside a solid shape" (false outside
		/// the grid: unknown is not a wall).
		/// </summary>
		public static Result Probe(float feetPxX, float feetPxY, Func<float, float, bool> solidAt)
		{
			bool inside = solidAt(feetPxX, feetPxY - 3f) || solidAt(feetPxX, feetPxY - 12f);
			int left = ReachPx + 1, right = ReachPx + 1;
			foreach (float h in BodyHeights)   // low, middle and upper body (a 42 px player)
			{
				for (int d = 0; d <= ReachPx; d += StepPx)
					if (solidAt(feetPxX - d, feetPxY - h)) { left = Math.Min(left, d); break; }
				for (int d = 0; d <= ReachPx; d += StepPx)
					if (solidAt(feetPxX + d, feetPxY - h)) { right = Math.Min(right, d); break; }
			}
			int ceiling = ReachPx * 2 + 1;
			for (int d = 0; d <= ReachPx * 2; d += StepPx)
				if (solidAt(feetPxX, feetPxY - 42f - d)) { ceiling = d; break; }
			return new Result(inside, left, right, ceiling);
		}
	}
}
