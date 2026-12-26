// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Terraria;
using MeleeTerraria.Common.Combat;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// kirby-stuck, rounds 2 to 4: the host side of the hole rescue. A fighter wedged in a 1-tile hole (inside the slot of a hole the gap
	/// pass bridges, below its rim, walls closing on both sides, the pad asking to move and the fighter not going anywhere for a third of a
	/// second) is carried up to the rim by the engine's tongue displacement (mtb_queue_wof, flags 3 = displacement + "leave the floor first",
	/// native-patch/kirby-stuck-v2.50r3.patch; the command's Reserved field names the action the lift was decided in, and the engine declines
	/// the displacement in any other action but the fall family: the controller's own rule), 6 u a step, and the streamer is asked to rebuild
	/// so the bridge is laid before the fighter
	/// comes down. It is NOT a re-creation: the fighter keeps its percent, stocks, HP, Kirby's copy...; its action becomes Fall while it is
	/// carried (the patch's ftCo_Fall_Enter). The lifecycle (who a lift is for, what stops it, the bridge check, the lines) is the shared
	/// <see cref="HoleRescueController"/>; the mesh queries are <see cref="HoleMeshProbe"/>'s; this file only reads the live session for them.
	/// Scope (declared, not accidental): slot 0, the local main fighter that EngineDriver steps, single player (EngineDriver.Applies). Nana,
	/// CPUs and the local humans of slots 1..3 are never lifted; they count as occupants of a hole for the bridge, which is why the end of a
	/// lift is verified against the installed mesh instead of assumed. Not online: the driver is off outside single player.
	/// </summary>
	public static partial class EngineDriver
	{
		/// <summary>mtb_queue_wof flags of the rescue: 1 = Tongue displacement, 2 = leave the floor first and re-seat the collision data.</summary>
		public const uint HoleLiftFlags = 3u;

		private static readonly HoleRescueController _hole = new(new LiveHoleEngine());
		private static EngineSession _holeSessionRef;
		private static int _holeSessionToken;
		private static bool _holeLocked, _holeHolding, _holeHeld;

		/// <summary>Lifts begun and completed this session, for the log and the tests.</summary>
		public static int HoleLifts => _hole.Policy.Lifts;
		public static int HoleLiftsCompleted => _hole.Policy.Completed;

		/// <summary>
		/// From PreUpdate, right before the step and after any fighter change / re-creation / resync of this tick: the next command of a lift.
		/// The controller re-reads who the fighter is and whether it may still be lifted before it queues anything.
		/// </summary>
		private static void HoleBeforeStep()
		{
			if (_hole.State != HoleRescueController.Phase.Lifting)
				return;
			_holeLocked = _session != null && (_session.StartLockArmed || global::MeleeTerraria.Common.UI.Css.CssMatchStart.InputLocked);
			ReadHoleGrab();
			_hole.BeforeStep();
		}

		/// <summary>
		/// From ObserveStuck, right after the step, with the facts the stuck watch read for the same step. <paramref name="demand"/>: the pad
		/// asked to move and the fighter's action advanced (the stuck watch's own test).
		/// </summary>
		private static void ObserveHole(bool demand, bool locked, bool holding)
		{
			CollisionMesh mesh = _session?.Mesh;
			bool holes = mesh != null && (mesh.GapRegions != null || mesh.DeferredGapRegions != null);
			_holeLocked = locked;
			if (holes || _hole.State != HoleRescueController.Phase.Idle)
				ReadHoleGrab();
			else
				_holeHolding = _holeHeld = false;
			_holeHolding |= holding;
			_hole.AfterStep(demand);
		}

		private static void ReadHoleGrab()
		{
			_holeHolding = _holeHeld = false;
			if (GrabSeamNative.Available && GrabSeamNative.ReadGrab(0, out MtbGrabState g) == 0 && g.Exists != 0)
			{
				_holeHolding = g.Grabbing != 0;
				_holeHeld = g.Held != 0;
			}
		}

		/// <summary><see cref="IHoleRescueEngine"/> on the live session (slot 0, the installed mesh, the streamer).</summary>
		private sealed class LiveHoleEngine : IHoleRescueEngine
		{
			public HoleFighter Fighter()
			{
				EngineSession s = _session;
				if (!ReferenceEquals(s, _holeSessionRef))
				{
					_holeSessionRef = s;
					_holeSessionToken++;
				}
				if (s == null)
					return new HoleFighter(_holeSessionToken, -1, 0, 0, false, false, false, -1, -1, 0f, 0f, 0f, 0f, false, false, false, false);
				MtbFighterState st = s.State;
				return new HoleFighter(_holeSessionToken, s.Spawns, st.Generation, st.Frame, st.Exists != 0, s.LocalDetached, s.Mesh?.Grid != null,
				                       st.ActionState, st.FighterKind, st.PosX, st.PosY, st.Percent, st.HitlagFrames,
				                       _holeLocked, _holeHolding, _holeHeld, LocalParticipantSystem.WallOfFleshFight());
			}

			// the mesh queries are HoleMeshProbe's (Terraria-free: the tests and the bench run the same code): the slot test, the hole's identity (the column,
			// both rim heights, the surface under the fighter) and the sideways test
			public bool SlotAt(float x, float y, out HoleSpot spot) => HoleMeshProbe.SlotAt(_session?.Mesh, x, y, EngineSession.SpawnClearanceUnits, out spot);

			public HoleBridge Bridge(in HoleSpot spot) => HoleMeshProbe.Bridge(_session?.Mesh, in spot);

			public bool OverSlot(in HoleSpot spot, float x) => HoleMeshProbe.OverSlot(_session?.Mesh, in spot, x);

			public int QueueLift(uint frame, float dy, int startAction)
			{
				// Reserved carries the action the lift was decided in: the engine lets it go on only in that action or in the fall family (HoleRescuePolicy.LiftMayGoOn)
				var command = new NpcTargetWofCommand { Size = 32, Slot = 0, Frame = frame, Flags = HoleLiftFlags, Dx = 0f, Dy = dy, Reserved = (uint)startAction };
				return NpcTargetWofNative.Available ? NpcTargetWofNative.Queue(in command) : MeleeCore.E_UNSUPPORTED;
			}

			// the bridge of a hole that waited for the fighter is laid on the streamer's next tick, before the fighter has come down
			public void Rebuild(in HoleSpot spot) => TileCollisionStreaming.MarkDirty(spot.TileX, spot.TileY);

			public string DllKey => MeleeCore.LoadedPath ?? "";

			public void Log(string line) => EngineDriver.Log($"{line} (tick {Main.GameUpdateCount}, engine frame {_session?.State.Frame ?? 0})", chat: false);
		}
	}
}
