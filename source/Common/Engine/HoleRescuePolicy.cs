// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// kirby-stuck, round 2 (the terrain squeeze): the pure rule that gets a fighter out of a 1-tile hole it is wedged in. Terraria-free
	/// (tools/damage/HoleRescueTests.cs).
	///
	/// The bench found it (native-patch/harness/KirbyStuckTest, mode terrain, seed 90302; docs in ENTREGA_KIRBY_ATORADO_20261023.md): a fighter
	/// whose ECB is wider than a 1-tile slot (16 px = 4.57 u) and is inside one cannot walk, jump or up-B out; the walls give back every move
	/// (it vibrates +-1.35 u). TileCollision's gap pass bridges such a hole, but a bridge is laid over an EMPTY hole only: while a fighter
	/// is inside (below the rim, a tile of play beside it) the bridge is deferred, and one already laid is a one-way floor the fighter is
	/// under. Either way nothing ever frees it: the user's workaround, changing character, re-creates the fighter, and the engine's spawn
	/// resolution puts it on the rim.
	///
	/// The rescue does what that re-creation does to the PLACE and nothing else (the fighter keeps its percent, stocks, HP and Kirby's copy; its
	/// action becomes Fall while it is carried, the game's own ftCo_Fall_Enter, as when it walks off a ledge): the fighter must be (1) inside a
	/// bridgeable hole's slot, below its rim (CollisionMesh.HoleAt), (2) squeezed: walls on both
	/// sides at the body heights no more than <see cref="MaxGapPx"/> apart (StuckSurroundings: a hole is open to a cavity below, and a fighter
	/// in that cavity, or walking past, has no walls), (3) not making progress: <see cref="WaitFrames"/> steps within <see cref="BoxUnits"/> of one
	/// place, (4) not held by design (hitlag, input lock, a grab, a hold, a ledge hang, down...). Then the engine's tongue displacement
	/// (mtb_queue_wof, flags 3: "leave the floor first") carries it up the slot <see cref="MaxLiftUnits"/> per step to the rim surface plus the
	/// spawn's clearance, and the streamer is told to rebuild so the bridge is laid before the fighter falls (a deferred bridge needs the
	/// fighter out of the hole). A fighter that comes back to the same hole is lifted again at most <see cref="MaxAttempts"/> times.
	///
	/// Round 3 (Astra review): standing still is not being stuck. A step counts toward the wait only when the pad asks to go somewhere
	/// (<see cref="StuckWatchPolicy.Demands"/>: the stick sideways or up, a jump button; up-B is the stick up) and the fighter is in one of the
	/// actions a fighter pressing at a wedge shows (<see cref="IsEffort"/>: walk, turn, dash, run, the jump squat, the jumps, the falls), never in
	/// a wait, a crouch, a shield, an attack or its charge, a special...; up to <see cref="IdleGraceFrames"/> steps in a row without the demand are tolerated
	/// (a re-grip of the stick), more restart the wait. The give-up is per hole and expires after <see cref="RepeatFrames"/> steps. The lifecycle
	/// around the lift (who the lift is for, what may stop it, the bridge check) is <see cref="HoleRescueController"/>.
	///
	/// Round 4 (Astra's review of the round-3 fixes): the give-up keeps an entry for EVERY hole it gave up on, each with its own expiry (a second hole's
	/// give-up used to replace the first's key); the ONE rule of the actions a lift may go on in (<see cref="LiftMayGoOn"/>: the action of the decision or the
	/// fall family) lives here and is the native guard's too; the hole's identity is its whole rim geometry (HoleMeshProbe).
	/// </summary>
	public sealed class HoleRescuePolicy
	{
		/// <summary>Steps in place inside the slot before the lift (a third of a second): a fighter dropping in or bouncing is not wedged.</summary>
		public const int WaitFrames = 20;

		/// <summary>"In place": within this many Melee units (each axis) of where the wait began; a wedge vibrates +-1.35 u.</summary>
		public const float BoxUnits = 3f;

		/// <summary>The walls of a 1-tile slot are 16 px apart; a probe in 2 px steps from the feet column reads 14 to 18. 24 leaves the margin and excludes 2 tiles.</summary>
		public const int MaxGapPx = 24;

		/// <summary>The engine's displacement command accepts up to sqrt(39.511) = 6.286 u per step (22 px, Terraria's tongue); 6 stays under it.</summary>
		public const float MaxLiftUnits = 6f;

		/// <summary>Steps the lift may take (a window is 68 tiles = 311 u = 52 steps; 24 steps = 144 u = 31 tiles are far deeper than any slot worth bridging).</summary>
		public const int MaxLiftSteps = 24;

		/// <summary>Below this much left to go (Melee units) the fighter is on the rim.</summary>
		public const float DoneUnits = 0.05f;

		/// <summary>Steps after a lift before another may begin, and the window in which the same hole counts as the same attempt.</summary>
		public const int CooldownFrames = 90, RepeatFrames = 600;

		/// <summary>How many times the same hole may lift the same fighter (the bridge is laid after the first; a fourth means something else is wrong).</summary>
		public const int MaxAttempts = 3;

		/// <summary>Steps in a row without a move demand that do not break the wait (the stick re-gripped, one input swapped for another); one more restarts it.</summary>
		public const int IdleGraceFrames = 10;

		public enum Decision : byte { None, Lift, GiveUp }

		/// <summary>True when the walls on both sides are no more than <see cref="MaxGapPx"/> apart (StuckSurroundings.Result.GapPx; -1 = open on a side).</summary>
		public static bool Squeezed(int gapPx) => gapPx >= 0 && gapPx <= MaxGapPx;

		/// <summary>
		/// The actions of a fighter that is pressing at a wedge: ftCo_MS_WalkSlow..WalkFast (15..17), Turn (18), TurnRun (19), Dash (20), Run (21),
		/// RunDirect (22), RunBrake (23), KneeBend (24, the jump squat), JumpF / JumpB / JumpAerialF / JumpAerialB (25..28), Fall.. (29..34) and
		/// FallSpecial.. (35..37): walking, turning, jumping or falling in place. Only steps in them count toward the wait. Waiting (14), crouching
		/// (39..41), landing, shielding, attacks and their charges, specials, grabs, damage, the ledge... are what the player or the game is doing
		/// on purpose (a smash charged in a slot with the stick tilted is not a wedge): they neither start nor keep the wait.
		/// </summary>
		public static bool IsEffort(int action) => action >= LiftFirst && action <= LiftLast;

		/// <summary>
		/// Round 4 (Astra): the ONE rule of which actions a lift may go on in, shared by the host (HoleRescueController.Exemption) and the engine
		/// (native-patch/kirby-stuck-v2.50r3.patch, mtbw_lift_state_ok, which receives the action of the decision in the command's reserved field).
		/// The lift family is <see cref="LiftFirst"/>..<see cref="LiftLast"/> (<see cref="IsEffort"/>), the fall family inside it is
		/// <see cref="FallFirst"/>..<see cref="FallLast"/> (<see cref="IsFall"/>: what the lift's own ftCo_Fall_Enter puts a grounded fighter in). The patch
		/// repeats the four numbers as MTBW_LIFT_FIRST / MTBW_LIFT_LAST / MTBW_FALL_FIRST / MTBW_FALL_LAST; HoleRescueTests reads the patch and fails when they
		/// differ from these, and the bench (mode holes, N-cases) proves the behaviours agree on the real engine, one case per class of state.
		/// </summary>
		public const int LiftFirst = 15, LiftLast = 37, FallFirst = 29, FallLast = 34;

		/// <summary>ftCo_MS_Fall..FallAerialB: the fall family the lift's own Fall_Enter puts the fighter in.</summary>
		public static bool IsFall(int action) => action >= FallFirst && action <= FallLast;

		/// <summary>A lift decided in <paramref name="startAction"/> may go on while the fighter is in that action or in the fall family; any other action is the player or the game taking over.</summary>
		public static bool LiftMayGoOn(int startAction, int action) => action == startAction || IsFall(action);

		public readonly struct Sample
		{
			public readonly bool InSlot, Exempt, Demand;
			public readonly float X, Y;
			public Sample(bool inSlot, bool exempt, bool demand, float x, float y) { InSlot = inSlot; Exempt = exempt; Demand = demand; X = x; Y = y; }
		}

		/// <summary>A lift is under way (the fighter is being carried up; nothing else is judged meanwhile).</summary>
		public bool Lifting { get; private set; }

		/// <summary>Steps spent in place inside the slot (the wait), lifts begun, lifts that reached the rim, and the same hole's attempts.</summary>
		public int Waited { get; private set; }
		public int Lifts { get; private set; }
		public int Completed { get; private set; }
		public int Attempts { get; private set; }

		/// <summary>
		/// How many holes the give-up remembers at once (each with its own expiry). A give-up takes at least ~350 steps to earn (20 to wait and three lifts
		/// 109 apart) and lasts <see cref="RepeatFrames"/> = 600, so two or three are ever live together: eight never evicts a live one (a ninth would
		/// replace the entry nearest to expiry).
		/// </summary>
		public const int GaveUpHoles = 8;

		/// <summary>
		/// A hole that lifted the fighter <see cref="MaxAttempts"/> times while it came back is left alone for <see cref="RepeatFrames"/> steps, counted
		/// from ITS give-up (other holes are not, and a second hole's give-up does not replace the first's: round 4, Astra). <see cref="GaveUp"/>: any hole
		/// is being left alone; <see cref="GaveUpKey"/>: the one that gave up last; <see cref="GaveUpOn"/>: this one.
		/// </summary>
		public bool GaveUp
		{
			get
			{
				for (int i = 0; i < GaveUpHoles; i++)
					if (_gaveUpLeft[i] > 0)
						return true;
				return false;
			}
		}
		public int GaveUpKey { get; private set; }

		/// <summary>How many holes are being left alone now.</summary>
		public int GaveUpActive
		{
			get
			{
				int n = 0;
				for (int i = 0; i < GaveUpHoles; i++)
					if (_gaveUpLeft[i] > 0)
						n++;
				return n;
			}
		}

		/// <summary>The hole <paramref name="holeKey"/> is being left alone (its give-up has not expired).</summary>
		public bool GaveUpOn(int holeKey)
		{
			for (int i = 0; i < GaveUpHoles; i++)
				if (_gaveUpLeft[i] > 0 && _gaveUpKey[i] == holeKey)
					return true;
			return false;
		}

		private void RememberGiveUp(int holeKey)
		{
			int slot = 0, least = int.MaxValue;
			for (int i = 0; i < GaveUpHoles; i++)
			{
				if (_gaveUpLeft[i] > 0 && _gaveUpKey[i] == holeKey) { slot = i; break; }   // the same hole again: its own entry, restarted
				if (_gaveUpLeft[i] < least) { least = _gaveUpLeft[i]; slot = i; }          // else a free entry, else the one nearest to expiry
			}
			_gaveUpKey[slot] = holeKey;
			_gaveUpLeft[slot] = RepeatFrames;
			GaveUpKey = holeKey;
		}

		private float _anchorX, _anchorY, _target;
		private const int NoKey = int.MinValue;
		private int _liftSteps, _cool, _sinceLift = int.MaxValue, _lastKey = NoKey, _idle;
		private readonly int[] _gaveUpKey = new int[GaveUpHoles], _gaveUpLeft = new int[GaveUpHoles];

		public void Reset()
		{
			Lifting = false;
			Waited = 0;
			_idle = 0;
			_cool = 0;
			_liftSteps = 0;
			Array.Clear(_gaveUpLeft);
			Array.Clear(_gaveUpKey);
			GaveUpKey = 0;
			// a new fighter (another spawn) has its own attempts; Lifts / Completed stay as the session's counters
			Attempts = 0;
			_lastKey = NoKey;
			_sinceLift = int.MaxValue;
		}

		/// <summary>The target of the lift in progress (Melee units, +Y up).</summary>
		public float Target => _target;

		/// <summary>
		/// One step (from the state after the step). <paramref name="holeKey"/>: any int that names the hole (its tile); <paramref name="targetY"/>:
		/// where the rim puts the feet (the surface plus the spawn's clearance), Melee units. Lift: the caller starts the lift now.
		/// </summary>
		public Decision Observe(in Sample s, int holeKey, float targetY)
		{
			if (_sinceLift < int.MaxValue)
				_sinceLift++;
			if (_cool > 0)
				_cool--;
			for (int i = 0; i < GaveUpHoles; i++)
				if (_gaveUpLeft[i] > 0)
					_gaveUpLeft[i]--;
			if (Lifting)
				return Decision.None;
			bool candidate = s.InSlot && !s.Exempt && _cool == 0 && !GaveUpOn(holeKey);
			if (!candidate)
			{
				Waited = 0;
				_idle = 0;
				return Decision.None;
			}
			if (!s.Demand)
			{
				// standing still is not being stuck: the step does not count, and a pause longer than a re-grip restarts the wait
				if (++_idle > IdleGraceFrames) Waited = 0;
				return Decision.None;
			}
			_idle = 0;
			if (Waited == 0 || Math.Abs(s.X - _anchorX) > BoxUnits || Math.Abs(s.Y - _anchorY) > BoxUnits)
			{
				_anchorX = s.X;
				_anchorY = s.Y;
				Waited = 0;
			}
			Waited++;
			if (Waited < WaitFrames)
				return Decision.None;
			Waited = 0;
			Attempts = holeKey == _lastKey && _sinceLift < RepeatFrames ? Attempts + 1 : 1;
			_lastKey = holeKey;
			if (Attempts > MaxAttempts)
			{
				// this hole only, and not forever: after RepeatFrames steps it is a new episode (attempt 1)
				RememberGiveUp(holeKey);
				Attempts = 0;
				_lastKey = NoKey;
				return Decision.GiveUp;
			}
			Lifts++;
			_target = targetY;
			_liftSteps = 0;
			_sinceLift = 0;
			Lifting = true;
			return Decision.Lift;
		}

		/// <summary>
		/// Before a step: how far to carry the fighter up in it (Melee units, 0 = nothing to do: no lift, or it is done). <paramref name="y"/> is
		/// the fighter's y now. Call <see cref="Queued"/> when the engine accepted the command.
		/// </summary>
		public float Peek(float y)
		{
			if (!Lifting)
				return 0f;
			float left = _target - y;
			if (left <= DoneUnits || _liftSteps >= MaxLiftSteps)
				return 0f;
			return Math.Min(MaxLiftUnits, left);
		}

		/// <summary>The engine accepted this step's command.</summary>
		public void Queued() => _liftSteps++;

		/// <summary>
		/// After a step: true when the lift just ended normally (the fighter reached the rim, or the steps ran out), so the caller asks the
		/// streamer for the rebuild. A lift that stops for any other reason is <see cref="Abort"/>.
		/// </summary>
		public bool Finish(float y)
		{
			if (!Lifting)
				return false;
			bool reached = _target - y <= DoneUnits;
			if (!reached && _liftSteps < MaxLiftSteps)
				return false;
			End();
			if (reached)
				Completed++;
			return true;
		}

		/// <summary>
		/// The lift stops for a reason of the host (the fighter changed, an exemption arrived, the slot or the hole is gone, the engine declined or
		/// refused): never counted as completed; the cool-down and the attempt stay, so the same hole is not tried again at once.
		/// </summary>
		public void Abort() { if (Lifting) End(); }

		private void End()
		{
			Lifting = false;
			_cool = CooldownFrames;
			Waited = 0;
			_idle = 0;
		}
	}
}
