// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// g72: a Melee step of 4-8 ms fits one 16.67 ms frame at 60 Hz. A late step is logged by the host.
	/// The engine stops only for a broken guest: one step longer than <see cref="StuckFrames"/> frames,
	/// or at least <see cref="SustainedOverFrame"/> of the last <see cref="WindowFrames"/> steps over one frame.
	/// The first steps after a spawn (the host's warmup) are not judged.
	/// </summary>
	public sealed class StepWatch
	{
		public const double FrameMs = 1000.0 / 60.0;

		/// <summary>Above this a step is late. 4-8 ms is inside one frame, so it is not late.</summary>
		public const double LateMs = 8.0;

		/// <summary>Longer than four frames: one step past <see cref="StuckMs"/> is a stuck engine.</summary>
		public const int StuckFrames = 4;

		public const double StuckMs = FrameMs * StuckFrames;

		/// <summary>Same window as EngineSession.NonFiniteWindowFrames: 3 seconds at 60 Hz.</summary>
		public const int WindowFrames = 180;

		/// <summary>Half of <see cref="WindowFrames"/>: about 1.5 s of steps that each missed the frame.</summary>
		public const int SustainedOverFrame = 90;

		private readonly byte[] _over = new byte[WindowFrames];
		private int _cursor;

		public int Samples;
		public int OverFrameInWindow;
		public int LateInARow;

		public void Reset()
		{
			Array.Clear(_over, 0, _over.Length);
			_cursor = 0;
			Samples = 0;
			OverFrameInWindow = 0;
			LateInARow = 0;
		}

		/// <summary>
		/// Records one measured step. <paramref name="stepsSinceSpawn"/> counts from 1.
		/// Warmup steps (<paramref name="stepsSinceSpawn"/> &lt;= <paramref name="warmupSteps"/>) never stop the engine.
		/// </summary>
		public bool Observe(double stepMs, int stepsSinceSpawn, int warmupSteps, out bool late)
		{
			late = false;
			if (stepsSinceSpawn <= warmupSteps)
			{
				LateInARow = 0;
				return false;
			}
			bool over = stepMs > FrameMs;
			if (Samples < WindowFrames)
				Samples++;
			else
				OverFrameInWindow -= _over[_cursor];
			_over[_cursor] = over ? (byte)1 : (byte)0;
			OverFrameInWindow += _over[_cursor];
			_cursor = (_cursor + 1) % WindowFrames;
			late = stepMs > LateMs;
			if (late)
				LateInARow++;
			else
				LateInARow = 0;
			bool stop = stepMs > StuckMs || (Samples >= WindowFrames && OverFrameInWindow >= SustainedOverFrame); // g72-stop
			return stop;
		}
	}

	/// <summary>
	/// One re-creation request reopens a dead engine. The signal is consumed once
	/// (<see cref="BeginReentry"/>); a second give-up waits for another request.
	/// A live engine does not re-enter. Removing the anchor while the engine is alive is not a re-entry.
	/// A mode with a match end cancels a pending re-entry and ends that run
	/// (<see cref="EndScreenCancelsReentry"/>). The next explicit request re-enters once.
	/// The fighter of a re-entry spends that request's one automatic try (<see cref="NoteSpawn"/>):
	/// a give-up right after it, including the first judged step, does not ask again.
	/// A session that lives through that step clears the try (<see cref="NoteLiveStep"/>).
	/// </summary>
	public static class EngineReenter
	{
		public enum RecreatePath
		{
			None = 0,
			FreshMatch = 1,
			PlaceAnchor = 2,
			RemoveAnchor = 3,
			ToggleAnchor = 4,
			BossRushKnockOut = 5,
			BossRushRegain = 6,
			BossRushNewRound = 7,
			BossRushReferee = 8,
		}

		public static bool Should(bool gaveUp, bool freshMatchPending)
		{
			return gaveUp && freshMatchPending; // g72-reenter
		}

		/// <summary>Every path that asks for a fighter also opens a dead engine. A live engine stays up.</summary>
		public static bool Opens(bool gaveUp, RecreatePath path)
			=> Should(gaveUp, path != RecreatePath.None);

		/// <summary>
		/// Boss Rush, Stock, Time and Stamina show a match end. A give-up there ends the run
		/// and drops a re-entry that was already requested. TERRASMASH! has no match end.
		/// </summary>
		public static bool EndScreenCancelsReentry(bool hasMatchEnd) => hasMatchEnd; // g72c-end

		/// <summary>
		/// Drops the two request bits when <see cref="EndScreenCancelsReentry"/> is true.
		/// The caller then shows the safe end screen. An explicit request sets the bits again later.
		/// </summary>
		public static bool CancelPending(bool hasMatchEnd, ref bool recreatePending, ref bool freshMatchPending)
		{
			if (!EndScreenCancelsReentry(hasMatchEnd))
				return false;
			recreatePending = false;
			freshMatchPending = false;
			return true;
		}

		/// <summary>The driver consumed the signal and is starting the DLL again.</summary>
		public static void BeginReentry(ref bool gaveUp, ref bool reentering)
		{
			reentering = true;
			gaveUp = false;
		}

		/// <summary>
		/// The new session's fighter was created. A re-entry's fighter spends that request's one automatic try.
		/// A give-up of that try, including the first judged step, does not ask again.
		/// <see cref="NoteLiveStep"/> clears it once the session has lived past warmup.
		/// </summary>
		public static void NoteSpawn(ref bool reentering, ref bool attemptSpent)
		{
			if (reentering)
				attemptSpent = true; // g72c-spent
			reentering = false;
		}

		/// <summary>
		/// The step returned with the engine alive. Past warmup, the spent try is over: a later give-up
		/// is a new stop, and the next explicit request may re-enter once. The caller must not invoke
		/// this on the step that gave up, so that step, the first judged one included, still sees the bit.
		/// </summary>
		public static void NoteLiveStep(ref bool attemptSpent, int stepsSinceSpawn, int warmupSteps)
		{
			if (stepsSinceSpawn > warmupSteps)
				attemptSpent = false; // g72d-lived
		}

		/// <summary>
		/// Sudden Death asked for a session that has not been created yet. In flight only while that
		/// request is still armed. A give-up before BeforeCreateFighters cancels it and leaves the notice
		/// empty: that is not in flight, so the safe end screen opens and the caller clears the pending flag.
		/// </summary>
		public static bool SuddenDeathReentryInFlight(bool creationPending, bool noticeEmpty, bool freshMatchPending, bool endScreenCancelled)
			=> creationPending && noticeEmpty && freshMatchPending && !endScreenCancelled; // g72d-sd-flight

		/// <summary>The engine stopped. A re-entry that was in progress does not try again by itself.</summary>
		public static void NoteGiveUp(ref bool gaveUp, ref bool reentering)
		{
			gaveUp = true;
			reentering = false;
		}

		/// <summary>
		/// True when this give-up is the re-entry's try: still starting, or the fighter was already created.
		/// The caller writes <see cref="FailedReentryNotice"/> and does not ask again by itself.
		/// </summary>
		public static bool AttemptFailed(bool wasReentering, bool attemptSpent)
			=> wasReentering || attemptSpent;

		/// <summary>
		/// The referee's automatic request. One per explicit request: a spent try, a notice already up,
		/// or an end screen that took the give-up, all refuse.
		/// </summary>
		public static bool RefereeMayRequest(bool gaveUp, bool noticeEmpty, bool attemptSpent, bool endScreenCancelled)
			=> gaveUp && noticeEmpty && !attemptSpent && !endScreenCancelled; // g72c-referee

		/// <summary>On screen after the one automatic try failed. Not the chat.</summary>
		public static string FailedReentryNotice(string reason)
			=> "The Melee engine could not start again (" + reason + "). Leave the world and come back, or wait for the next explicit request.";
	}
}
