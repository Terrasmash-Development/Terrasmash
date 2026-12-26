// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>What the rescue needs to know about the slot-0 fighter at one moment (read through <see cref="IHoleRescueEngine.Fighter"/>).</summary>
	public readonly struct HoleFighter
	{
		/// <summary>Who it is: the engine session (a token that changes with every new EngineSession), the session's spawn count and the fighter's generation.</summary>
		public readonly int Session, Spawn;
		public readonly uint Generation;
		/// <summary>The engine frame the next step will run (a command is for that frame).</summary>
		public readonly uint Frame;
		public readonly bool Exists, Detached, HasMesh;
		public readonly int Action, Kind;
		public readonly float X, Y, Percent, Hitlag;
		/// <summary>The input is held back (start countdown, menus), the fighter holds someone, someone holds it, the Wall of Flesh fight runs.</summary>
		public readonly bool Locked, Holding, Held, WallOfFlesh;

		public HoleFighter(int session, int spawn, uint generation, uint frame, bool exists, bool detached, bool hasMesh, int action, int kind,
		                   float x, float y, float percent, float hitlag, bool locked, bool holding, bool held, bool wallOfFlesh)
		{
			Session = session; Spawn = spawn; Generation = generation; Frame = frame; Exists = exists; Detached = detached; HasMesh = hasMesh;
			Action = action; Kind = kind; X = x; Y = y; Percent = percent; Hitlag = hitlag; Locked = locked; Holding = holding; Held = held; WallOfFlesh = wallOfFlesh;
		}

		/// <summary>The same fighter as <paramref name="o"/>: same session, spawn and generation.</summary>
		public bool SameAs(in HoleFighter o) => Session == o.Session && Spawn == o.Spawn && Generation == o.Generation;
	}

	/// <summary>The 1-tile hole a fighter's feet are squeezed in (from the mesh of the moment).</summary>
	public readonly struct HoleSpot
	{
		/// <summary>The hole's name (from its tile) and its tile, the walls' distance at the feet; the slot between the rims and the rim's lower surface, world px; the rim's surface under the feet + the spawn clearance, Melee units.</summary>
		public readonly int Key, TileX, TileY, GapPx;
		public readonly float X0, X1, RimPx, TargetY;
		public readonly bool Installed;
		/// <summary>
		/// Round 4 (Astra): the hole's whole rim geometry as the decision read it, world px (y down): the left and right rim heights (the bridge's surface
		/// runs from (X0, Y0) to (X1, Y1); <see cref="RimPx"/> is the lower of the two), the world x of the fighter the target was read at, and the surface
		/// under it. The target (<see cref="TargetY"/>) follows from these; HoleMeshProbe.Bridge compares ALL of them, so any change of the column, of either
		/// rim or of the surface under the fighter is a different hole and the lift stops.
		/// </summary>
		public readonly float Y0, Y1, FighterPx, SurfacePx;

		public HoleSpot(int key, int tileX, int tileY, float x0, float x1, float rimPx, float targetY, bool installed, int gapPx,
		                float y0 = float.NaN, float y1 = float.NaN, float fighterPx = float.NaN)
		{
			Key = key; TileX = tileX; TileY = tileY; X0 = x0; X1 = x1; RimPx = rimPx; TargetY = targetY; Installed = installed; GapPx = gapPx;
			Y0 = float.IsNaN(y0) ? rimPx : y0;
			Y1 = float.IsNaN(y1) ? rimPx : y1;
			FighterPx = float.IsNaN(fighterPx) ? (x0 + x1) * 0.5f : fighterPx;
			SurfacePx = x1 > x0 ? Y0 + (Y1 - Y0) * (Math.Clamp(FighterPx, x0, x1) - x0) / (x1 - x0) : Y0;
		}
	}

	/// <summary>
	/// What the current mesh says of a hole the rescue knows: gone (no hole in its column any more: filled, dug wider, out of the window), changed (a hole
	/// in the same column whose rim geometry is not the one the lift was decided on: a tile edit moved a rim), its bridge waiting, or laid.
	/// </summary>
	public enum HoleBridge : byte { Gone, Waiting, Laid, Changed }

	/// <summary>
	/// The engine and the world as the rescue sees them. EngineDriver.Hole.cs implements it on the live session; the tests (tools/damage/
	/// HoleRescueTests.cs) implement it on a scripted fake and the bench (native-patch/harness/KirbyStuckTest, mode holes) on the headless engine.
	/// </summary>
	public interface IHoleRescueEngine
	{
		/// <summary>The slot-0 fighter now.</summary>
		HoleFighter Fighter();
		/// <summary>The 1-tile hole whose slot the feet at (x, y) Melee units are squeezed in (CollisionMesh.HoleAt + StuckSurroundings), if any.</summary>
		bool SlotAt(float x, float y, out HoleSpot spot);
		/// <summary>The hole <paramref name="spot"/> in the mesh installed now (HoleMeshProbe.Bridge: the same column AND the same rim geometry, or Gone / Changed).</summary>
		HoleBridge Bridge(in HoleSpot spot);
		/// <summary>True while the fighter at x (Melee units) is still over the hole's slot (it has not left it sideways).</summary>
		bool OverSlot(in HoleSpot spot, float x);
		/// <summary>
		/// mtb_queue_wof for slot 0, frame <paramref name="frame"/>, flags 3, (0, dy): the engine's answer (MeleeCore codes). <paramref name="startAction"/> is the action
		/// the lift was decided in (the command's reserved field): the engine lets the lift go on only in it or in the fall family, the rule of
		/// <see cref="HoleRescuePolicy.LiftMayGoOn"/>.
		/// </summary>
		int QueueLift(uint frame, float dy, int startAction);
		/// <summary>Ask the streamer to rebuild around the hole (so a bridge that waited is laid now the hole is empty).</summary>
		void Rebuild(in HoleSpot spot);
		/// <summary>A name for the loaded DLL (a DLL without flag 3 is not asked again).</summary>
		string DllKey { get; }
		void Log(string line);
	}

	/// <summary>
	/// kirby-stuck, round 3 (Astra review of 3001d1b): the lifecycle of the hole rescue, shared by the game (EngineDriver.Hole.cs), the tests
	/// and the bench, so the order of the checks is the one that runs. Terraria-free.
	///
	/// <see cref="HoleRescuePolicy"/> decides WHEN to lift (squeezed in a 1-tile hole's slot, the pad asking to move, no progress for 20 steps).
	/// This class owns everything after that decision:
	///  - The lift belongs to ONE fighter: the session, spawn and generation read when it was decided. <see cref="BeforeStep"/> re-reads them
	///    right before every command (a fighter change, re-creation or resync runs earlier in the same PreUpdate) and a mismatch cancels the
	///    lift without sending anything: a command is never queued for a fighter the decision was not made for. The same goes for a fighter that
	///    was moved between two steps (an in-place respawn, a resync: the frame or the place is not where the last step left it).
	///    <see cref="AfterStep"/> does the same check after the step (the one place a new fighter is noticed without a lift: the policy is reset).
	///  - What exempts a fighter from being lifted is checked again before every command and after every step, not only at the decision:
	///    hitlag, the input lock, holding or being held, the Wall of Flesh fight, a by-design stand (StuckWatchPolicy.StandsStillByDesign), a
	///    different action. Allowed actions while lifted: the action of the decision and the fall family ftCo_MS_Fall..FallAerialB (29..34): the
	///    first command makes a grounded fighter airborne with the game's ftCo_Fall_Enter (native-patch/kirby-stuck-v2.50r3.patch), so the
	///    action DOES change to Fall on purpose. Anything else (a jump, an attack, a hit, a ledge grab) is the player or the game taking over:
	///    the lift stops.
	///  - The slot and the hole are re-validated before every command: the fighter must still be over the slot (not out sideways) and the mesh
	///    of the moment must still have THE hole: the same column, the same two rim heights and the same surface under the fighter (round 4: a
	///    rim edited by half a block keeps the old lower rim but moves the surface and so the target). A tile edit or a window move that removes
	///    or reshapes the hole stops the lift; the target is never recomputed in mid-lift.
	///  - The engine may decline a command (the native guard; see <see cref="HoleRescuePolicy.LiftMayGoOn"/>): at the start of the step it applies this
	///    same rule to the state the host checked (the action of the decision, which the command carries, or the fall family; no hitlag, no hold either
	///    way) and a command that fails it does nothing; at the displacement it also declines hitlag, a hold, or an action outside Wait + the lift
	///    family. A step whose command did not raise the fighter by half of what was asked stops the lift.
	///  - The end of a lift asks the streamer to rebuild and then WATCHES the hole: "lift done" is logged only when the mesh has the bridge laid AND
	///    the fighter is verifiably out (not back under the rim, in the hole's column) within <see cref="BridgeWatchFrames"/> steps; otherwise the
	///    line says what was seen: the bridge still waits (another fighter's feet in the hole, Nana, a CPU: the streamer's keep-out defers it),
	///    the bridge is laid but the fighter fell back in, or the hole left the mesh / changed (the window moved, a tile edit) and nothing could be
	///    verified: that is never reported as a success.
	///  - Scope: slot 0 only, the local main fighter (the one EngineDriver steps). Nana, CPUs and the local humans of slots 1..3 are never
	///    lifted; they still count as occupants for the bridge (the streamer's keep-out), which is why the bridge is verified, not assumed.
	/// Log lines: "lift requested" when decided, then exactly one of "lift done" (bridge laid, fighter out), "lifted ... the bridge still waits",
	/// "lifted ... back in the hole", "lift ended, outcome NOT verified" (the hole left the mesh), "lift ended short", "lift aborted: why"; "cannot lift"
	/// once per DLL without flag 3; "gives up on the hole" after the last attempt.
	/// </summary>
	public sealed class HoleRescueController
	{
		/// <summary>Steps after the end of a lift in which the bridge must show up in the mesh (the streamer rebuilds every 4 ticks, at once when asked).</summary>
		public const int BridgeWatchFrames = 30;

		/// <summary>A command that raised the fighter by less than this share of what it asked was declined in the step.</summary>
		public const float MinProgressShare = 0.5f;

		/// <summary>Consecutive refusals (other than "the DLL does not know the flag") before a lift stops.</summary>
		public const int MaxRefusals = 3;

		/// <summary>Between the end of a step and the start of the next one the fighter does not move: more than this (Melee units) is the host's doing.</summary>
		public const float ContinuityUnits = 0.05f;

		/// <summary>A fighter more than this far (Melee units) under the target in the hole's column is not on the rim any more (the target is the surface + the spawn's 1 u).</summary>
		public const float OnRimSlackUnits = 2.5f;

		public enum Phase : byte { Idle, Lifting, WatchingBridge }

		private readonly IHoleRescueEngine _engine;
		private HoleFighter _owner, _seen;
		private bool _haveSeen;
		private HoleSpot _spot;
		private int _startAction, _refusals, _watch;
		private uint _lastFrame;
		private float _queuedDy, _queuedFromY, _lastX, _lastY;
		private string _unsupportedFor;

		public HoleRescueController(IHoleRescueEngine engine) { _engine = engine; }

		public HoleRescuePolicy Policy { get; } = new();
		public Phase State { get; private set; }

		/// <summary>
		/// Counters for the log and the tests: commands sent, lifts aborted, lifts that ended with the bridge laid and the fighter out, lifts that ended with
		/// the bridge still waiting, with the bridge laid but the fighter back under it, and with the hole gone from the mesh (outcome not verified).
		/// </summary>
		public int Commands { get; private set; }
		public int Aborts { get; private set; }
		public int BridgesLaid { get; private set; }
		public int BridgesWaiting { get; private set; }
		public int BridgesBack { get; private set; }
		public int HolesLost { get; private set; }
		public string LastAbort { get; private set; } = "";
		public string LastLine { get; private set; } = "";
		public int Lines { get; private set; }
		/// <summary>The loaded DLL refused flag 3 (MTB_E_ARG / no export): the rescue is off for it.</summary>
		public bool Unsupported => _unsupportedFor != null && _unsupportedFor == (_engine.DllKey ?? "");

		/// <summary>The fall family the lift's own ftCo_Fall_Enter puts the fighter in (ftCo_MS_Fall..FallAerialB); the rule is <see cref="HoleRescuePolicy.IsFall"/>'s.</summary>
		public static bool IsFall(int action) => HoleRescuePolicy.IsFall(action);

		/// <summary>
		/// Why <paramref name="f"/> may not be (or go on being) lifted, or null. Used at the decision and before every command.
		/// <paramref name="startAction"/>: the action of the decision (int.MinValue = no lift yet).
		/// </summary>
		public static string Exemption(in HoleFighter f, int startAction = int.MinValue)
		{
			if (!f.Exists) return "the fighter is gone";
			if (f.Detached) return "the local fighter is detached";
			if (!f.HasMesh) return "no collision mesh";
			if (f.Hitlag > 0f) return "hitlag";
			if (f.Locked) return "the input is locked";
			if (f.Holding) return "it holds someone";
			if (f.Held) return "it is held";
			if (f.WallOfFlesh) return "the Wall of Flesh fight";
			if (StuckWatchPolicy.StandsStillByDesign(f.Action)) return $"action {f.Action} stands still by design";
			if (startAction != int.MinValue && !HoleRescuePolicy.LiftMayGoOn(startAction, f.Action)) return $"the action changed ({startAction} -> {f.Action})";   // the engine's mtbw_lift_pre_ok (the start of the step) is this rule
			return null;
		}

		private void Say(string line)
		{
			Lines++;
			LastLine = line;
			_engine.Log(line);
		}

		/// <summary>Right before the engine step: the next command of a lift, after every check.</summary>
		public void BeforeStep()
		{
			if (State != Phase.Lifting)
				return;
			HoleFighter f = _engine.Fighter();
			if (!f.SameAs(in _owner))   // hr-owner
			{
				Abort(in f, $"the fighter changed before the command (session {_owner.Session} -> {f.Session}, spawn {_owner.Spawn} -> {f.Spawn}, generation {_owner.Generation} -> {f.Generation}): nothing was sent to the new one");
				return;
			}
			if (f.Frame != _lastFrame || MathF.Abs(f.X - _lastX) > ContinuityUnits || MathF.Abs(f.Y - _lastY) > ContinuityUnits)
			{
				Abort(in f, $"the fighter was moved between two steps (frame {_lastFrame} -> {f.Frame}, ({_lastX:0.##}, {_lastY:0.##}) -> ({f.X:0.##}, {f.Y:0.##}) u: a respawn or a resync of the host): nothing was sent");
				return;
			}
			string why = Exemption(in f, _startAction) ?? SpotProblem(in f);   // hr-before
			if (why != null)
			{
				Abort(in f, why);
				return;
			}
			float dy = Policy.Peek(f.Y);
			if (dy <= 0f)
				return;
			int rc = _engine.QueueLift(f.Frame, dy, _startAction);
			if (rc >= 0)
			{
				Policy.Queued();
				Commands++;
				_refusals = 0;
				_queuedDy = dy;
				_queuedFromY = f.Y;
				return;
			}
			if (rc == MeleeCore.E_ARG || rc == MeleeCore.E_UNSUPPORTED)
			{
				// the DLL knows no flag 2: it cannot lift a grounded fighter (the native patch is not installed)
				_unsupportedFor = _engine.DllKey ?? "";
				Policy.Abort();
				State = Phase.Idle;
				Aborts++;
				LastAbort = "unsupported";
				Say($"[hole] this melee_core.dll cannot lift a fighter out of a hole ({MeleeCore.Describe(rc)}: mtb_queue_wof flags 3 need native-patch/kirby-stuck-v2.50r3.patch); nothing was moved, the rescue is off for this DLL, changing character still frees the fighter");
			}
			else if (++_refusals >= MaxRefusals)
				Abort(in f, $"the engine refused the command {_refusals} times in a row ({MeleeCore.Describe(rc)})");
		}

		/// <summary>
		/// Why the lift can not go on at the hole it was decided on, or null: the hole is not in the mesh any more, it is another hole (a rim edit moved a rim or the
		/// surface under the fighter: the target is stale), or the fighter left its slot sideways. Checked before every command and, while the lift is to go on,
		/// after every step.
		/// </summary>
		private string SpotProblem(in HoleFighter f)
		{
			HoleBridge now = _engine.Bridge(in _spot);
			if (now == HoleBridge.Gone)   // hr-gone
				return "the hole is no longer in the mesh (filled, dug wider, or out of the window): the target belongs to a hole that is not there";
			if (now == HoleBridge.Changed)   // hr-changed
				return "the hole's rim geometry changed since the decision (a rim or the surface under the fighter moved: a tile edit): the target is stale and is not recomputed";
			if (!_engine.OverSlot(in _spot, f.X))
				return "it left the slot sideways";
			return null;
		}

		/// <summary>Right after the engine step. <paramref name="demand"/>: the pad of this step asked to move and the fighter's action advanced (StuckWatchPolicy.Demands, Alive).</summary>
		public void AfterStep(bool demand)
		{
			HoleFighter f = _engine.Fighter();
			if (!_haveSeen || !f.SameAs(in _seen))
			{
				// a new fighter (fighter change, re-creation, resync, a new session): its own rescue from zero
				if (State == Phase.Lifting)
					Abort(in f, "the fighter changed during the step: nothing more is sent");
				State = Phase.Idle;
				Policy.Reset();
				_seen = f;
				_haveSeen = true;
			}
			if (!f.Exists || f.Detached || !f.HasMesh)
			{
				if (State == Phase.Lifting)
					Abort(in f, Exemption(in f) ?? "no fighter to carry");
				State = Phase.Idle;
				Policy.Reset();
				return;
			}
			if (State == Phase.Lifting)
			{
				if (_queuedDy > 0f && f.Y - _queuedFromY < _queuedDy * MinProgressShare)
				{
					Abort(in f, $"the engine did not carry it in the step (asked {_queuedDy:0.##} u, moved {f.Y - _queuedFromY:0.##} u: a state acquired inside the step)");
					return;
				}
				_queuedDy = 0f;
				string why = Exemption(in f, _startAction);   // hr-after
				// the slot and the hole after the step too, but only while the lift is to go on: a lift that has just reached the rim is finished, and the watch
				// that follows reports what the mesh shows
				if (why == null && Policy.Peek(f.Y) > 0f)
					why = SpotProblem(in f);   // hr-after-hole
				if (why != null)
				{
					Abort(in f, why);
					return;
				}
				_lastFrame = f.Frame; _lastX = f.X; _lastY = f.Y;
				if (Policy.Finish(f.Y))
				{
					if (Policy.Target - f.Y <= HoleRescuePolicy.DoneUnits)
					{
						_engine.Rebuild(in _spot);
						State = Phase.WatchingBridge;
						_watch = 0;
					}
					else
					{
						State = Phase.Idle;
						Say($"[hole] lift ended short at the hole ({_spot.TileX}, {_spot.TileY}): {HoleRescuePolicy.MaxLiftSteps} commands and still {Policy.Target - f.Y:0.##} u under the rim (y {f.Y:0.##})");
					}
				}
				return;
			}
			if (State == Phase.WatchingBridge)
				WatchBridge(in f);
			if (Unsupported)
				return;
			bool inSlot = _engine.SlotAt(f.X, f.Y, out HoleSpot spot);
			bool exempt = Exemption(in f) != null || !HoleRescuePolicy.IsEffort(f.Action);
			var sample = new HoleRescuePolicy.Sample(inSlot, exempt, demand, f.X, f.Y);
			switch (Policy.Observe(in sample, spot.Key, spot.TargetY))
			{
				case HoleRescuePolicy.Decision.Lift:
					if (State == Phase.WatchingBridge)
						FinishWatch(in f, "a new lift began");
					_owner = f;
					_spot = spot;
					_startAction = f.Action;
					_refusals = 0;
					_queuedDy = 0f;
					_lastFrame = f.Frame; _lastX = f.X; _lastY = f.Y;
					State = Phase.Lifting;
					Say($"[hole] lift requested: the fighter (kind {f.Kind}, action {f.Action}, percent {f.Percent:0.#}, spawn {f.Spawn}, generation {f.Generation}) is wedged in the 1-tile hole at tile ({spot.TileX}, {spot.TileY}) " +
					    $"({(spot.Installed ? "its bridge is laid and the fighter is under it" : "its bridge waits for the fighter to leave")}), walls {spot.GapPx} px apart, the pad asking to move for {HoleRescuePolicy.WaitFrames} steps " +
					    $"within {HoleRescuePolicy.BoxUnits:0.#} u of ({f.X:0.##}, {f.Y:0.##}) u: it will be carried up {spot.TargetY - f.Y:0.##} u to the rim with the engine's tongue displacement " +
					    $"(no re-creation: percent / stocks / HP kept; the action becomes Fall while it is carried), attempt {Policy.Attempts}, lift {Policy.Lifts}");
					break;
				case HoleRescuePolicy.Decision.GiveUp:
					Say($"[hole] gives up on the hole at tile ({spot.TileX}, {spot.TileY}): the fighter is back after {HoleRescuePolicy.MaxAttempts} lifts (something keeps it from standing on the bridge); this hole is left alone for {HoleRescuePolicy.RepeatFrames} steps, other holes are not");
					break;
			}
		}

		/// <summary>
		/// The steps after a lift: the outcome is what the mesh and the fighter show, never what was asked. Bridge laid and the fighter not back under the
		/// rim in the hole's column = done; laid but it fell back in = said; waiting for 30 steps = said; the hole gone or changed = NOT a success (the
		/// hole can leave the window or be edited; nothing about the fighter can be concluded from a hole that is not there), said as such.
		/// </summary>
		private void WatchBridge(in HoleFighter f)
		{
			HoleBridge b = _engine.Bridge(in _spot);
			bool back = _engine.OverSlot(in _spot, f.X) && f.Y < _spot.TargetY - OnRimSlackUnits;   // under the rim again, in the hole's column
			if (b == HoleBridge.Laid && !back)   // hr-watch
			{
				BridgesLaid++;
				State = Phase.Idle;
				Say($"[hole] lift done: the fighter is out of the hole at tile ({_spot.TileX}, {_spot.TileY}) (y {f.Y:0.##} u, the rim is at {_spot.TargetY - 1f:0.##} u: the target less the spawn's 1 u of clearance) and the bridge is laid ({_watch} steps after the lift)");
			}
			else if (b == HoleBridge.Laid)
			{
				BridgesBack++;
				State = Phase.Idle;
				Say($"[hole] lifted, but the fighter is back in the hole at tile ({_spot.TileX}, {_spot.TileY}) (y {f.Y:0.##} u, {_spot.TargetY - f.Y:0.##} u under where it was put): the bridge is laid now and the fighter is under it again; it will be judged again after the cool-down");
			}
			else if (b == HoleBridge.Gone || b == HoleBridge.Changed)
			{
				HolesLost++;
				State = Phase.Idle;
				Say($"[hole] lift ended, outcome NOT verified: {_watch} steps after the lift the hole at tile ({_spot.TileX}, {_spot.TileY}) is " +
				    $"{(b == HoleBridge.Gone ? "no longer in the mesh (the window moved, or a tile was edited)" : "no longer the hole it was (a rim or the surface changed: a tile edit)")}, " +
				    $"so the bridge could not be seen; the fighter is at ({f.X:0.##}, {f.Y:0.##}) u, {(back ? "under the rim it was put on, in the hole's column (it may be in the hole still)" : "not under that rim")}; nothing is claimed");
			}
			else if (++_watch >= BridgeWatchFrames)
				FinishWatch(in f, $"{BridgeWatchFrames} steps after the lift");
		}

		private void FinishWatch(in HoleFighter f, string when)
		{
			BridgesWaiting++;
			State = Phase.Idle;
			Say($"[hole] lifted, but the bridge of the hole at tile ({_spot.TileX}, {_spot.TileY}) still waits ({when}): something else occupies the hole (another fighter, Nana, a CPU) or the window has not rebuilt; the fighter (y {f.Y:0.##} u) may fall back in");
		}

		private void Abort(in HoleFighter f, string why)
		{
			Policy.Abort();
			State = Phase.Idle;
			Aborts++;
			LastAbort = why;
			_queuedDy = 0f;
			Say($"[hole] lift aborted at the hole ({_spot.TileX}, {_spot.TileY}) after {Policy.Lifts} lift(s), {Commands} command(s) so far, the fighter now at ({f.X:0.##}, {f.Y:0.##}) u: {why}");
		}

		/// <summary>A new session / mode: everything from zero (the DLL verdict stays).</summary>
		public void Reset()
		{
			State = Phase.Idle;
			Policy.Reset();
			_haveSeen = false;
			_queuedDy = 0f;
			_refusals = 0;
		}
	}
}
