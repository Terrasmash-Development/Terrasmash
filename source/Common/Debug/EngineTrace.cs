// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Debug
{
	/// <summary>
	/// The lab trace when the native engine drives the fighter (docs/ENGINE_IN_TML.md).
	///
	/// LabScript only calls in here behind EngineConfig.Enabled. With the switch off nothing
	/// in this file runs, its static data is never initialised, and the trace is the C# one
	/// exactly as before.
	///
	/// With the switch on, EngineDriver.PreUpdate returns before MeleeMovement runs, so the C#
	/// fields of the trace (state, vx, vy...) would be frozen. This writes the engine's own
	/// state instead: position, velocity, action_state named as libmelee names it (the name
	/// melee_truth.jsonl carries), action frame, facing and airborne.
	/// </summary>
	internal static class EngineTrace
	{
		/// <summary>
		/// libmelee's melee.Action(id).name for id 0..397 (null = not in the enum).
		/// The names live in gitignored EngineTrace.Names.g.cs (tools/gen_libmelee_names.py).
		/// Absent file: UNKNOWN_ANIMATION and one log line. The C# fallback stays on.
		/// </summary>
		private static string[] _libmelee;
		private static bool _libmeleeTried, _libmeleeLogged;
		private static string[] LibmeleeNames => LoadLibmelee();
		private static string[] LoadLibmelee()
		{
			if (_libmeleeTried)
				return _libmelee;
			_libmeleeTried = true;
			try
			{
				Type t = typeof(EngineTrace).Assembly.GetType("MeleeTerraria.Common.Debug.EngineTraceNames", false);
				System.Reflection.FieldInfo field = t?.GetField("LibmeleeNames",
					System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
				_libmelee = field?.GetValue(null) as string[];
			}
			catch (Exception)
			{
				_libmelee = null;
			}
			if (_libmelee == null || _libmelee.Length == 0)
				LogNamesMissing();
			return _libmelee;
		}
		private static void LogNamesMissing()
		{
			if (_libmeleeLogged)
				return;
			_libmeleeLogged = true;
			try
			{
				ModContent.GetInstance<global::MeleeTerraria.MeleeTerraria>()?.Logger?.Warn(
					"lab action names are missing (Common/Debug/EngineTrace.Names.g.cs). run Setup-Terrasmash.bat");
			}
			catch (Exception)
			{
			}
		}
		/// <summary>tools/compare_trace.py ACTION_TO_STATE, so "state" is comparable as is.</summary>
		private static readonly Dictionary<string, string> ToState = new()
		{
			["STANDING"] = "Wait",
			["WALK_SLOW"] = "Walk",
			["WALK_MIDDLE"] = "Walk",
			["WALK_FAST"] = "Walk",
			["DASHING"] = "Dash",
			["RUNNING"] = "Run",
			["RUN_DIRECT"] = "Run",
			["TURNING"] = "Turn",
			["TURNING_RUN"] = "Turn",
			["KNEE_BEND"] = "JumpSquat",
			["JUMPING_FORWARD"] = "Airborne",
			["JUMPING_BACKWARD"] = "Airborne",
			["JUMPING_ARIAL_FORWARD"] = "Airborne",
			["JUMPING_ARIAL_BACKWARD"] = "Airborne",
			["FALLING"] = "Airborne",
			["FALLING_FORWARD"] = "Airborne",
			["FALLING_BACKWARD"] = "Airborne",
			["LANDING"] = "Landing",
			["LANDING_SPECIAL"] = "Landing",
			["CROUCH_START"] = "Wait",
			["CROUCHING"] = "Wait",
			["CROUCH_END"] = "Wait"
		};

		public const int SettleTimeout = 600;
		private const int WaitMotionState = 14;     // ftCo_MS_Wait = libmelee STANDING
		private const int SettleWaitFrames = 10;

		private static int _spawnsAtFloor, _waitFrames, _seenSpawns = -1;
		private static bool _seenSession;
		private static readonly Stopwatch Clock = new();
		private static double _lastMs = -1;

		public static string ActionName(int id)
		{
			string[] names = LibmeleeNames;
			return names != null && id >= 0 && id < names.Length && names[id] != null
				? names[id] : "UNKNOWN_ANIMATION";
		}

		/// <summary>
		/// Right after BuildTestFloor. The collision window the engine loaded when it created the
		/// fighter predates the floor, so the player is moved past EngineDriver.ResyncMarginPx: the
		/// driver then creates the fighter again there, on a window sampled from the new tiles,
		/// facing right as the truth starts.
		/// </summary>
		public static void BeginSettle(Player p, Mod mod)
		{
			_spawnsAtFloor = EngineDriver.Session?.Spawns ?? 0;
			_waitFrames = 0;
			p.direction = 1;
			p.position.X += EngineDriver.ResyncMarginPx + 8f;
			mod.Logger.Info($"[lab] motor: suelo de prueba listo; recoloco {EngineDriver.ResyncMarginPx + 8f} px para que el "
			                + $"motor recargue la colision (spawns antes: {_spawnsAtFloor})");
		}

		/// <summary>True when the beats may start: a fighter created after the floor, in Wait for 10 frames.</summary>
		public static bool Settled(Player p, Mod mod, ref int left)
		{
			EngineSession s = EngineDriver.Session;
			bool fresh = s != null && EngineDriver.Active(p) && s.Spawns > _spawnsAtFloor;
			_waitFrames = fresh && s.State.ActionState == WaitMotionState ? _waitFrames + 1 : 0;
			if (_waitFrames >= SettleWaitFrames)
			{
				mod.Logger.Info($"[lab] motor listo en {SettleTimeout - left + 1} frames: spawns {s.Spawns}, "
				                + $"{s.Mesh?.Summary()}, accion {ActionName(s.State.ActionState)}");
				return true;
			}
			if (--left > 0)
				return false;
			mod.Logger.Warn($"[lab] motor NO listo tras {SettleTimeout} frames (activo={EngineDriver.Active(p)}, "
			                + $"spawns={s?.Spawns}, accion={(s != null ? ActionName(s.State.ActionState) : "-")}, "
			                + $"motivo={s?.FailReason ?? "-"}); los beats empiezan igual");
			return true;
		}

		/// <summary>Every frame from world entry: logs how long the frames that loaded the DLL or created a fighter took.</summary>
		public static void Tick(Mod mod)
		{
			if (!Clock.IsRunning)
				Clock.Start();
			double now = Clock.Elapsed.TotalMilliseconds;
			double dt = _lastMs < 0 ? -1 : now - _lastMs;
			_lastMs = now;
			EngineSession s = EngineDriver.Session;
			if (s == null)
				return;
			if (!_seenSession)
			{
				_seenSession = true;
				mod.Logger.Info($"[lab] motor: sesion creada; ese frame duro {dt:F1} ms (carga DLL + init + create; normal ~16.7)");
			}
			if (s.Spawns != _seenSpawns)
			{
				if (_seenSpawns >= 0)
					mod.Logger.Info($"[lab] motor: spawn #{s.Spawns}; ese frame duro {dt:F1} ms (reset + init + create)");
				_seenSpawns = s.Spawns;
			}
		}

		// ---- events the take must show (shield, fireball, grab): counted, and the first frame logged with its
		// GameUpdateCount so a frame of the video can be matched to the trace through client.log's timestamp.
		private static int _guardFrames, _fireFrames, _grabFrames, _rivalFrames;
		private static bool _guardLogged, _fireLogged, _grabLogged;

		private static void Events(string beat, in MtbFighterState st, string action, string rAction, int fireballs, EngineSession s)
		{
			var log = ModContent.GetInstance<MeleeTerraria>()?.Logger;
			if (rAction != null) _rivalFrames++;
			if (st.ActionState >= 178 && st.ActionState <= 182)
			{
				_guardFrames++;
				if (!_guardLogged) { _guardLogged = true; log?.Info($"[lab] evento ESCUDO: f={Main.GameUpdateCount} beat={beat} accion={action} escudo={st.ShieldHealth:F2}"); }
			}
			if (fireballs > 0)
			{
				_fireFrames++;
				if (!_fireLogged)
				{
					_fireLogged = true;
					MtbItemState it = s.Items[0];
					log?.Info($"[lab] evento BOLA: f={Main.GameUpdateCount} beat={beat} uid={it.Uid} kind={it.Kind} pos=({it.PosX},{it.PosY}) vel=({it.VelX},{it.VelY}) vida={it.LifeTimer} dueno={it.OwnerSlot} escala={it.Scale}");
				}
			}
			if (rAction != null && rAction.StartsWith("GRAB", System.StringComparison.Ordinal) && action.StartsWith("GRAB_", System.StringComparison.Ordinal))
			{
				_grabFrames++;
				if (!_grabLogged) { _grabLogged = true; log?.Info($"[lab] evento AGARRE: f={Main.GameUpdateCount} beat={beat} p1={action} p2={rAction}"); }
			}
		}

		/// <summary>For melee_trace.done: the fighter the engine says it created (not the one asked for).</summary>
		public static string FighterTag()
		{
			EngineSession s = EngineDriver.Session;
			return s != null && s.HasFighter
				? $"ckind={s.State.CharKind} fkind={s.State.FighterKind}"
				: "ckind=-1 fkind=-1";
		}

		public static void Summary(Mod mod)
		{
			mod.Logger.Info($"[lab] eventos: escudo {_guardFrames} frames, bola de fuego {_fireFrames} frames (max objetos {EngineDriver.Session?.MaxItemsSeen}), "
			                + $"agarre conectado {_grabFrames} frames, rival presente {_rivalFrames} frames");
			SummaryCore(mod);
		}

		private static void SummaryCore(Mod mod)
		{
			EngineSession s = EngineDriver.Session;
			if (s == null)
			{
				mod.Logger.Warn("[lab] motor: sin sesion al terminar");
				return;
			}
			mod.Logger.Info($"[lab] motor al terminar: ready={s.Ready}, pasos {s.Steps}, tarde {s.LateSteps}, "
			                + $"max {s.MaxStepMs:F3} ms, spawns {s.Spawns}, cargas {s.CollisionLoads}, "
			                + $"recuperaciones {s.ArenaRecoveries}, no finitos {s.NonFiniteSteps}, motivo {s.FailReason ?? "-"}");
		}

		/// <summary>One trace line from the engine's state. False when the engine is not driving (then the C# line is written).</summary>
		public static bool Append(StringBuilder b, Player p, MeleePlayer mp, string beat, int beatFrame)
		{
			EngineSession s = EngineDriver.Session;
			if (s == null || s.Mesh == null || !EngineDriver.Active(p))
				return false;
			MtbFighterState st = s.State;
			var c = CultureInfo.InvariantCulture;
			string action = ActionName(st.ActionState);
			string state = ToState.TryGetValue(action, out string mapped) ? mapped : action;
			bool air = st.Airborne != 0;
			float fx = TileCollision.UnitsToPxX(st.PosX, s.Mesh.OriginPxX);
			float fy = TileCollision.UnitsToPxY(st.PosY, s.Mesh.OriginPxY);
			b.Append('{');
			b.Append("\"beat\":\"").Append(beat).Append("\",");
			b.Append("\"f\":").Append(Main.GameUpdateCount).Append(',');
			b.Append("\"bf\":").Append(beatFrame).Append(',');
			b.Append("\"eng\":true,");
			// Which fighter the ENGINE says this is (mtb_read_state_slot: char_kind = CSS ckind, fighter_kind =
			// internal id). run_compare.sh checks both against the truth's fighter before comparing.
			b.Append("\"ck\":").Append(st.CharKind).Append(',');
			b.Append("\"fk\":").Append(st.FighterKind).Append(',');
			b.Append("\"state\":\"").Append(state).Append("\",");
			b.Append("\"action\":\"").Append(action).Append("\",");
			b.Append("\"as\":").Append(st.ActionState).Append(',');
			b.Append("\"aname\":\"").Append(EngineActionClips.MotionName(st.ActionState)).Append("\",");
			b.Append("\"sf\":").Append((int)st.ActionFrame).Append(',');
			b.Append("\"action_frame\":").Append(st.ActionFrame.ToString("R", c)).Append(',');
			b.Append("\"vx\":").Append((air ? st.SelfVelX : st.GroundVel).ToString("F4", c)).Append(',');
			b.Append("\"vy\":").Append(st.SelfVelY.ToString("F4", c)).Append(',');
			b.Append("\"vxg\":").Append(st.GroundVel.ToString("R", c)).Append(',');
			b.Append("\"vxa\":").Append(st.SelfVelX.ToString("R", c)).Append(',');
			b.Append("\"kbx\":").Append(st.KbVelX.ToString("R", c)).Append(',');
			b.Append("\"kby\":").Append(st.KbVelY.ToString("R", c)).Append(',');
			b.Append("\"px\":").Append((fx - p.width * 0.5f).ToString("F2", c)).Append(',');
			b.Append("\"py\":").Append((fy - p.height).ToString("F2", c)).Append(',');
			b.Append("\"ux\":").Append(st.PosX.ToString("R", c)).Append(',');
			b.Append("\"uy\":").Append(st.PosY.ToString("R", c)).Append(',');
			b.Append("\"grounded\":").Append(air ? "false" : "true").Append(',');
			b.Append("\"facing\":").Append(st.Facing.ToString("R", c)).Append(',');
			b.Append("\"jumps\":").Append(st.JumpsUsed).Append(',');
			b.Append("\"pct\":").Append(st.Percent.ToString("F1", c)).Append(',');
			b.Append("\"lag2\":").Append(st.HitlagFrames.ToString("R", c)).Append(',');
			b.Append("\"shield\":").Append(st.ShieldHealth.ToString("F2", c)).Append(',');
			b.Append("\"floor\":").Append(st.FloorLine).Append(',');
			b.Append("\"gen\":").Append(st.Generation).Append(',');
			b.Append("\"ef\":").Append(st.Frame).Append(',');
			b.Append("\"spawns\":").Append(s.Spawns).Append(',');
			b.Append("\"loads\":").Append(s.CollisionLoads).Append(',');
			b.Append("\"rec\":").Append(s.ArenaRecoveries).Append(',');
			b.Append("\"arena\":").Append(st.ArenaUsed).Append(',');
			b.Append("\"ms\":").Append(s.LastStepMs.ToString("F4", c)).Append(',');
			b.Append("\"late\":").Append(s.LateSteps).Append(',');
			b.Append("\"host\":").Append(mp.HostOwnsMovement ? "true" : "false").Append(',');
			// MTB v2 (MARIO_COMPLETE.md part B): items and the rival in slot 1.
			int fireballs = 0;
			for (int i = 0; i < s.ItemCount; i++)
				if (s.Items[i].Kind == MeleeCore.ItemKindMarioFireball) fireballs++;
			b.Append("\"items\":").Append(s.ItemCount).Append(',');
			b.Append("\"fireballs\":").Append(fireballs);
			string rAction = null;
			if (s.HasRival)
			{
				MtbFighterState r = s.RivalState;
				rAction = ActionName(r.ActionState);
				b.Append(",\"p2_ux\":").Append(r.PosX.ToString("R", c));
				b.Append(",\"p2_uy\":").Append(r.PosY.ToString("R", c));
				b.Append(",\"p2_action\":\"").Append(rAction).Append('"');
				b.Append(",\"p2_as\":").Append(r.ActionState);
				b.Append(",\"p2_pct\":").Append(r.Percent.ToString("F1", c));
				b.Append(",\"p2_dx\":").Append((r.PosX - st.PosX).ToString("R", c));
			}
			Events(beat, st, action, rAction, fireballs, s);
			b.Append("}\n");
			return true;
		}
	}
}
