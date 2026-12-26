// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text;
using Microsoft.Xna.Framework;
using Terraria;
using MeleeTerraria.Common.Combat;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// kirby-stuck (user, 2026-10-23): the always-on "[stuck]" line. The player steers the fighter, its animations run and it does not
	/// move (<see cref="StuckWatchPolicy"/>); this dumps what is needed to tell a wall from a wedge in the tiles, a corpse of a grab, a
	/// jammed collision or something else, once per episode (then at 5 s, 15 s, 30 s, 60 s), whatever the hit-log option says.
	/// Position "before / after physics and collision" is read as before / after the step: the engine runs both inside it, so a
	/// non-zero velocity with an unchanged position says the collision gave the move back.
	/// </summary>
	public static partial class EngineDriver
	{
		private static readonly StuckWatchPolicy _stuck = new();
		private static int _stuckAction = int.MinValue, _stuckSpawn = -1;
		private static uint _stuckActionSteps;

		/// <summary>The suspicious episodes and reports so far, for tests and the log.</summary>
		public static int StuckEpisodes => _stuck.Episodes;

		/// <summary>From PreUpdate, right after the step: <paramref name="before"/> is the state the step started from.</summary>
		private static void ObserveStuck(in MtbPad pad, in MtbFighterState before, in MtbFighterState after)
		{
			if (_session == null || _stuckSpawn != _session.Spawns)
			{
				_stuckSpawn = _session?.Spawns ?? -1;
				_stuck.Reset();
				_stuckAction = int.MinValue;
			}
			if (after.ActionState != _stuckAction)
			{
				_stuckAction = after.ActionState;
				_stuckActionSteps = 0;
			}
			_stuckActionSteps++;
			bool locked = _session.StartLockArmed || global::MeleeTerraria.Common.UI.Css.CssMatchStart.InputLocked;
			bool holding = GrabSeamNative.Available && GrabSeamNative.ReadGrab(0, out MtbGrabState g) == 0 && g.Exists != 0 && g.Grabbing != 0;
			var sample = StuckWatchPolicy.Measure(in pad, in before, in after, locked, holding);
			// the hole rescue (EngineDriver.Hole.cs) judges the same step with the same facts: a fighter is only "stuck" in a hole while the pad
			// asks it to go somewhere and its action runs (this watch's own test), never because it stands or crouches
			ObserveHole(sample.Demands && sample.Alive, locked, holding);
			if (!_stuck.Observe(in sample))
				return;
			try { Log(StuckLine(in pad, in before, in after), chat: false); }
			catch (Exception e) { Log($"[stuck] the dump failed: {e.Message}", chat: false); }
		}

		private static string StuckLine(in MtbPad pad, in MtbFighterState before, in MtbFighterState s)
		{
			CollisionMesh mesh = _session.Mesh;
			Vector2 feet = _targetFeet;
			var b = new StringBuilder(900);
			b.Append($"[stuck] tick {Main.GameUpdateCount}, engine frame {s.Frame}, spawn {_session.Spawns}, episode {_stuck.Episodes} report {_stuck.Reports}: ");
			b.Append($"the pad asks to move and the fighter has stayed within {StuckWatchPolicy.BoxUnits:0.#} u of one place for {_stuck.Frames} steps while its action runs. ");
			b.Append($"fighter kind {s.FighterKind} (character {s.CharKind}), action {s.ActionState} frame {s.ActionFrame:0.##} ({_stuckActionSteps} steps in this action), facing {s.Facing:0}, percent {s.Percent:0.#}, jumps {s.JumpsUsed}/{s.MaxJumps}. ");
			b.Append($"pos before the step ({before.PosX:0.####}, {before.PosY:0.####}) u, after physics and collision ({s.PosX:0.####}, {s.PosY:0.####}) u = feet ({feet.X:0.#}, {feet.Y:0.#}) px; ");
			b.Append($"self vel ({s.SelfVelX:0.###}, {s.SelfVelY:0.###}), knockback vel ({s.KbVelX:0.###}, {s.KbVelY:0.###}), ground vel {s.GroundVel:0.###}; ");
			b.Append($"hitlag {s.HitlagFrames:0.#}, airborne {s.Airborne}, floor line {s.FloorLine}. ");
			b.Append($"input stick ({pad.StickX:0.##}, {pad.StickY:0.##}), c-stick ({pad.CStickX:0.##}, {pad.CStickY:0.##}), buttons 0x{pad.Buttons:X}. ");
			if (GrabSeamNative.Available && GrabSeamNative.ReadGrab(0, out MtbGrabState g) == 0)
				b.Append($"grab link: motion {g.MotionId}, grabbing {g.Grabbing}, partner {g.PartnerSlot}, held {g.Held}, catch armed {g.CatchArmed}, nudge {g.Nudge:0.###}; ");
			b.Append($"lease: {NpcGrab.DescribeLease(0, 0)}; last release: {NpcGrab.LastRelease}; {NpcGrab.Releases} releases, {NpcGrab.DirtyReleases} dirty; ");
			if (GrabSeamNative.UnlimitedAvailable && GrabSeamNative.ReadPool2(out MtbPhantomPool2 pool) >= 0)
				b.Append($"phantom pool: made 0x{pool.MadeMask:X} parked 0x{pool.ParkedMask:X} held 0x{pool.HeldMask:X}, refused parks {PhantomPool.ParkRefusals}, link fixes {PhantomPool.LinkFixes}; ");
			if (mesh != null)
			{
				b.Append($"collision: window {mesh.Width}x{mesh.Height} tiles at ({mesh.TileX}, {mesh.TileY}), {mesh.LineCount} lines, hash {mesh.Hash:X}, loads {_session.CollisionLoads}");
				var st = new uint[MeleeCoreCollision.StatCount];
				if (MeleeCoreCollision.Stats(st))
					b.Append($", squeeze loops stopped by the cap: air {st[MeleeCoreCollision.StatSqueezeCappedAir]} ground {st[MeleeCoreCollision.StatSqueezeCappedGround]}, deepest {st[MeleeCoreCollision.StatSqueezeMaxAir]}/{st[MeleeCoreCollision.StatSqueezeMaxGround]}, index lost {st[MeleeCoreCollision.StatRemapLost]}");
				b.Append("; ");
				if (mesh.Grid != null && float.IsFinite(feet.X) && float.IsFinite(feet.Y))
					b.Append($"tiles around the feet: {StuckSurroundings.Probe(feet.X, feet.Y, mesh.SolidAtPx)}.");
			}
			return b.ToString();
		}
	}
}
