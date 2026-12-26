// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Moves;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.Debug.Autotest;

namespace MeleeTerraria.Common.Debug
{
	/// <summary>
	/// A scripted test run, played by the mod itself.
	///
	/// The alternative is driving the game's window with synthetic mouse and keyboard
	/// events, which takes over the machine and cannot run while anyone is using it. This
	/// feeds the same simulation the same inputs from inside, frame by frame, and writes
	/// one line of state per frame to melee_trace.jsonl. The trace is the evidence: it
	/// shows a jump that really took four frames of jumpsquat and a forward smash whose
	/// hitbox really appeared on frame 12, in the running game, with Terraria's own
	/// collision underneath.
	///
	/// It replaces the input, not the simulation. Every rule it exercises is the one a
	/// player's controller would reach.
	///
	/// Run it with:  MELEE_LAB=1 MELEE_SCRIPT=1
	/// </summary>
	public class LabScript : ModSystem
	{
		/// <summary>
		/// One scripted input, held for a number of frames.
		///
		/// One field per key of tools/beats.json that tools/melee_trace.py presses on the
		/// real controller, and nothing else. tools/gen_script.py checks this constructor's
		/// parameters against the keys melee_trace.py reads and refuses to generate
		/// LabBeats if they differ: the grab beat was once a rest here and a grab in Melee,
		/// and every beat after it compared two different games. The key-by-key table is
		/// docs/ORACLE_INPUTS.md.
		///
		/// There is deliberately no smash field. Melee has no smash flag: both games derive
		/// it from the stick timers (MeleeInputState.SmashX), so a beat is a smash because
		/// its stick leaves a centred stick past the threshold, not because it says so.
		/// </summary>
		public readonly struct Beat
		{
			public readonly string Label;
			public readonly int Frames;
			public readonly float StickX, StickY;
			public readonly float CStickX, CStickY;
			public readonly bool Jump, Attack, Special, Grab, Shield;

			public Beat(string label, int frames, float stickX = 0f, float stickY = 0f,
			            float cStickX = 0f, float cStickY = 0f,
			            bool jump = false, bool attack = false, bool special = false,
			            bool grab = false, bool shield = false)
			{
				Label = label; Frames = frames;
				StickX = stickX; StickY = stickY;
				CStickX = cStickX; CStickY = cStickY;
				Jump = jump; Attack = attack; Special = special; Grab = grab;
				Shield = shield;
			}
		}

		/// <summary>True while the script owns the fighter's input.</summary>
		public static bool Driving { get; private set; }

		public static float StickX { get; private set; }
		public static float StickY { get; private set; }
		public static float CStickX { get; private set; }
		public static float CStickY { get; private set; }
		public static bool Jump { get; private set; }
		public static bool Attack { get; private set; }
		public static bool Special { get; private set; }

		/// <summary>Z: MeleeInputState turns it into shoulder plus A, as Melee does.</summary>
		public static bool Grab { get; private set; }

		/// <summary>
		/// Always false. Beats carry no smash flag any more (see <see cref="Beat"/>), and
		/// the one reference left, MeleeMovement.ReadSmashInput, is never called: the
		/// movement asks MeleeInputState.SmashX, which reads the stick the pad delivers.
		/// Kept only so that file still compiles; delete it together with that method.
		/// </summary>
		[Obsolete("Smash comes from the stick timers (MeleeInputState.SmashX), in the mod as in Melee.")]
		public static bool SmashInput => false;

		/// <summary>Shield button, which is also roll, dodge, grab and tech.</summary>
		public static bool Shield { get; private set; }

		/// <summary>Label of the beat being played, written into the trace.</summary>
		public static string Beats { get; private set; } = "idle";

		private static string TracePath
			=> Path.Combine(Main.SavePath, "melee_trace.jsonl");

		/// <summary>
		/// Written once the run is complete.
		///
		/// Without it the only way to know a take had finished was to guess how long it
		/// would need and sleep. Half the test rounds in this project were lost reading
		/// a trace that was still being written and concluding the moveset was broken.
		/// A take now says when it is done.
		/// </summary>
		private static string DonePath
			=> Path.Combine(Main.SavePath, "melee_trace.done");

		private readonly List<Beat> _script = new();
		private int _beat, _beatFrame, _settle = 90;
		private bool _enabled, _done, _worldKnown, _keepWorld;
		private StringBuilder _buffer;
		private int _sinceFlush;
		private bool _ranOnce;
		// Engine switch on only (docs/ENGINE_IN_TML.md): frames left to wait for the engine's
		// fighter to stand on the test floor. Always 0 with UseMeleeEngine off.
		private int _engineSettle;

		// The fighter (docs/FIGHTERS_ORACLE.md section 8). tools/run_compare.sh exports MELEE_FIGHTER (the truth's
		// "character") and MELEE_FIGHTER_CKIND (its CSS ckind from fighter_ids.json). Engine on: the lab creates
		// THAT fighter. Engine off (the C# engine plays Mario only): it refuses any other one and plays nothing.
		// melee_trace.done says what was played; without the variable it is Mario, as before.
		private string _fighter = "MARIO", _refused, _refusedName;
		private int _fighterCk = EngineSession.MarioCharKind;

		// LAB ONLY, renderer oracle and video (docs/RENDERER_3D.md part 2).
		//   Day is FORCED in every lab run (user's request): MELEE_LAB=1 and the save folder is the lab's
		//   (MELEE_LAB_ROOT) -> noon every tick, in PostUpdateTime. Never the user's world. Engine untouched.
		// Off unless the variable is set:
		//   MELEE_LAB_ZOOM=z     Main.GameZoomTarget = z (no system input); MELEE_LAB_ZOOM2=z2 switches to z2 live
		//                        from the "shield" beat until the "grab" beat (the live zoom-change oracle);
		//   MELEE_LAB_SHOTS=dir  in-game PNG captures (render target + composed screen) at fixed beats.
		private bool _labDay;
		private float _labZoom, _labZoom2;
		private bool _zoomPhase2;
		private string _shotsDir;
		//   MELEE_LAB_LIGHT=1    (with MELEE_LAB_SHOTS, lab world only) the LIGHTING TOUR after the last beat: see TourStep.
		private bool _lightTour, _tourDone;
		private int _tourScene = -1, _tourSceneFrame;
		private Point _room;
		private static readonly (string Label, int Frame, string Name)[] Shots =
		{
			("rest", 20, "wait"), ("run", 4, "dash"), ("fsmash-wait", 9, "fsmash"), ("usmash-wait", 8, "usmash"),
			("shield", 25, "shield"), ("rollF", 10, "roll"), ("neutralb-wait", 14, "neutralb"), ("sideb-wait", 9, "sideb"),
			("upb-wait", 6, "upb"), ("downb-wait", 20, "downb"),
		};

		public override void OnModLoad()
		{
			// Read the environment directly rather than asking LabSystem: tModLoader does
			// not promise an order between two ModSystems, so LabSystem.LabMode can still
			// be false here. That is exactly what happened on the first run -- the game
			// loaded fine, the script simply never armed and left no trace to explain it.
			_enabled = string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB"), "1",
			                         StringComparison.Ordinal)
			           && string.Equals(Environment.GetEnvironmentVariable("MELEE_SCRIPT"), "1",
			                            StringComparison.Ordinal);

			Mod.Logger.Info(_enabled
				? "MELEE_SCRIPT=1: lab script armed"
				: "lab script off");

			if (!_enabled)
				return;

			_buffer = new StringBuilder();
			BuildScript();   // first: a scenario file (MELEE_SCENARIO) replaces the beats and may name the fighter
			ReadFighter();
			ReadLabView();
			Mod.Logger.Info($"lab script: {_script.Count} beats loaded, trace -> {TracePath}");
		}

		private void ReadLabView()
		{
			var c = CultureInfo.InvariantCulture;
			_labDay = IsLabWorldFolder();
			_labZoom = float.TryParse(Environment.GetEnvironmentVariable("MELEE_LAB_ZOOM"), NumberStyles.Float, c, out float z) ? Math.Clamp(z, 1f, 2f) : 0f;
			_labZoom2 = float.TryParse(Environment.GetEnvironmentVariable("MELEE_LAB_ZOOM2"), NumberStyles.Float, c, out float z2) ? Math.Clamp(z2, 1f, 2f) : 0f;
			string dir = Environment.GetEnvironmentVariable("MELEE_LAB_SHOTS");
			_shotsDir = !string.IsNullOrWhiteSpace(dir) && Path.IsPathRooted(dir) ? dir : null;
			_lightTour = _shotsDir != null && _labDay
			             && string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB_LIGHT"), "1", StringComparison.Ordinal);
			Mod.Logger.Info($"[lab] vista: dia {_labDay}, zoom {_labZoom}, zoom2 {_labZoom2}, capturas {_shotsDir ?? "no"}, recorrido de luz {_lightTour}");
		}

		/// <summary>
		/// One question per world. While a lab autotest is running, the script keeps driving and leaves the floor,
		/// immunity, and hostile clear to the world that was loaded.
		/// </summary>
		private void EnsureWorld()
		{
			if (_worldKnown)
				return;
			if (string.IsNullOrEmpty(Main.SavePath))
				return;
			string save;
			try { save = Path.GetFullPath(Main.SavePath); }
			catch
			{
				_worldKnown = true;
				_keepWorld = false;
				return;
			}
			_keepWorld = AutotestDirector.WorldRun(
				Environment.GetEnvironmentVariable("MELEE_LAB"),
				Environment.GetEnvironmentVariable("MELEE_AUTOTEST"),
				save);
			_worldKnown = true;
		}

		/// <summary>True only for the lab: MELEE_LAB=1 AND the save folder is under MELEE_LAB_ROOT.</summary>
		private static bool IsLabWorldFolder()
		{
			if (!string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB"), "1", StringComparison.Ordinal))
				return false;
			try { return global::MeleeTerraria.Common.Debug.LabPaths.IsLabSaveDir(Path.GetFullPath(Main.SavePath)); }
			catch { return false; }
		}

		/// <summary>
		/// "Dia forzado en el laboratorio (peticion del usuario)": every lab run, script or not, right after Terraria
		/// advances the clock, so it never reaches the night. Time of day does not reach melee_core.dll.
		/// </summary>
		public override void PostUpdateTime()
		{
			if (Main.dedServ || Main.gameMenu)
				return;
			if (!_labDayChecked)
			{
				_labDayChecked = true;
				_labDayForced = IsLabWorldFolder();
				Mod.Logger.Info("[lab] dia forzado en el laboratorio (peticion del usuario): " + _labDayForced);
			}
			if (!_labDayForced)
				return;
			Main.dayTime = true;
			Main.time = 27000.0;   // noon (a day is 54000 ticks)
		}
		private static bool _labDayChecked, _labDayForced;

		/// <summary>LAB ONLY: the time of day and the camera zoom of the take (never input, never the user's world).</summary>
		private void ApplyLabView()
		{
			if (_labZoom > 0f)
				Main.GameZoomTarget = _zoomPhase2 && _labZoom2 > 0f ? _labZoom2 : _labZoom;
		}

		/// <summary>MELEE_FIGHTER / MELEE_FIGHTER_CKIND, checked. Anything odd is a refusal, never a silent Mario.</summary>
		private void ReadFighter()
		{
			_fighter = "MARIO"; _fighterCk = EngineSession.MarioCharKind; _refused = null; _refusedName = null;
			string want = Environment.GetEnvironmentVariable("MELEE_FIGHTER");
			string ck = Environment.GetEnvironmentVariable("MELEE_FIGHTER_CKIND");
			if (string.IsNullOrEmpty(want) && LabScenario.Active && LabScenario.FighterName != null)   // the scenario file names its fighter
			{
				want = LabScenario.FighterName;
				ck = LabScenario.FighterCkind.ToString(CultureInfo.InvariantCulture);
			}
			if (string.IsNullOrEmpty(want))
			{
				Mod.Logger.Info("[lab] luchador: MARIO (MELEE_FIGHTER no esta puesto)");
				return;
			}
			bool nameOk = want.Length <= 32;
			foreach (char ch in want)
				nameOk &= (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_';
			_refusedName = nameOk ? want : "INVALIDO";
			if (!nameOk)
				_refused = $"MELEE_FIGHTER '{want}' is not a fighter name (UPPERCASE, digits and _)";
			else if (want == "MARIO" && string.IsNullOrEmpty(ck))
				_fighter = want;
			else if (!int.TryParse(ck, NumberStyles.None, CultureInfo.InvariantCulture, out int k) || k > 32)
				_refused = $"MELEE_FIGHTER={want} without a valid MELEE_FIGHTER_CKIND ('{ck}')";
			else if (want == "MARIO" && k != EngineSession.MarioCharKind)
				_refused = $"MELEE_FIGHTER=MARIO with MELEE_FIGHTER_CKIND={k} (Mario is {EngineSession.MarioCharKind})";
			else
			{
				_fighter = want;
				_fighterCk = k;
			}
			if (_refused != null)
				Mod.Logger.Error("[lab] " + _refused + ": will not play anything");
			else
				Mod.Logger.Info($"[lab] luchador pedido: {_fighter} (ckind {_fighterCk}, MELEE_FIGHTER)");
		}

		/// <summary>
		/// The run comes from tools/beats.json, generated into LabBeats by
		/// tools/gen_script.py. Real Melee is given the same file by
		/// tools/melee_trace.py, so the two traces can actually be compared.
		/// </summary>
		private void BuildScript()
		{
			_script.AddRange(LabBeats.All);
			// FIRE TESTS (docs/LAB_FIRE_TESTS.md): MELEE_SCENARIO=<json> replaces these beats and adds ops + a probe. Without it: no change.
			LabScenario.TryLoad(Mod, _script);
		}

		public override void PostUpdatePlayers()
		{
			if (!_enabled || _done || Main.dedServ || Main.gameMenu)
				return;

			Player p = Main.LocalPlayer;
			if (p == null || !p.active)
				return;

			EnsureWorld();
			var mp = p.GetModPlayer<MeleePlayer>();
			ApplyLabView();
			if (EngineConfig.Enabled)
				EngineTrace.Tick(Mod);

			// Get the select screen out of the way and make sure a fighter is chosen,
			// so the run starts from a known state rather than whatever was saved.
			if (_settle > 0)
			{
				_settle--;
				if (_settle == 0)
				{
					if (_refused == null && _fighter != "MARIO" && !EngineConfig.Enabled)
					{
						_refusedName = _fighter;
						_refused = $"MELEE_FIGHTER={_fighter}, and the engine is off (UseMeleeEngine): the C# engine only plays Mario";
					}
					if (_refused != null)
					{
						Mod.Logger.Error("[lab] NOT PLAYING: " + _refused);
						Main.NewText("Melee lab: " + _refused, new Microsoft.Xna.Framework.Color(255, 120, 120));
						Finish();
						return;
					}
					// Only Mario's sprites exist: with the engine on, another fighter is drawn with them (substitute).
					mp.SelectedFighterName = "Mario";
					mp.MeleeModeActive = true;
					mp.Percent = 0f;
					mp.Stocks = 4;
					mp.Movement.Reset();
					CharacterSelectSystem.Close();
					LabScenario.ApplyConfig(Mod);   // fire tests: in-memory config of the scenario (rules are read by the next creation)
					if (!_keepWorld) // at-p3-director-floor
						BuildTestFloor(p);
					Driving = true;
					if (EngineConfig.Enabled)
					{
						// BeginSettle re-creates the fighter on the floor, and that spawn reads this ckind.
						EngineDriver.LabCharKind = _fighterCk;
						if (EngineDriver.Session != null)
							EngineDriver.Session.CharKind = _fighterCk;
						Mod.Logger.Info($"[lab] motor: el luchador sera {_fighter} (ckind {_fighterCk})");
						ConfigureLabRival();
						EngineTrace.BeginSettle(p, Mod);
						_engineSettle = EngineTrace.SettleTimeout;
					}
				}
				return;
			}

			// Engine on: the truth starts from STANDING, so the beats wait for the engine's fighter
			// to be re-created on the test floor and standing (EngineTrace.Settled).
			if (_engineSettle > 0)
			{
				p.immune = true;
				p.immuneTime = 2;
				p.immuneNoBlink = true;   // lab: no blink (Melee never blinks a fighter); see FighterDrawLayer
				if (!EngineTrace.Settled(p, Mod, ref _engineSettle))
					return;
				_engineSettle = 0;
			}

			if (!_ranOnce)
			{
				_ranOnce = true;
				Mod.Logger.Info($"lab script running: beat 0 of {_script.Count}");
			}

			if (_beat >= _script.Count)
			{
				// LAB ONLY (MELEE_LAB_LIGHT=1): the lighting tour runs AFTER the last beat and BEFORE melee_trace.done.
				// The trace is written only during beats, so it is the same with or without the tour.
				if (_lightTour && !_tourDone && IsLabWorldFolder() && !TourStep(p))
					return;
				Finish();
				return;
			}

			// Keep the world off the test subject.
			//
			// The first scripted run spent 427 of its frames being launched by Terraria
			// zombies, which read as "the fighter floats in the air doing nothing" and
			// sent me looking for a bug in the movement code that was not there. A take
			// has to measure the thing it is measuring; the showcase-video skill makes
			// the same point about restoring the world before every take.
			if (!_keepWorld && !LabScenario.Mortal)   // fire tests with damage (mortal): the player is NOT made immune, or Terraria's Hurt would never run
			{
				p.immune = true;
				p.immuneTime = 2;
				p.immuneNoBlink = true;   // the take used to blink every frame: immune with blink is Terraria's i-frame flash
			}
			if (!_keepWorld && Main.GameUpdateCount % 30 == 0 && !LabScenario.KeepHostiles)
				ClearHostiles(p);

			Beat b = _script[_beat];
			StickX = b.StickX; StickY = b.StickY;
			CStickX = b.CStickX; CStickY = b.CStickY;
			Jump = b.Jump; Attack = b.Attack; Special = b.Special; Grab = b.Grab;
			Shield = b.Shield;
			Beats = b.Label;
			if (b.Label == "shield") _zoomPhase2 = true;
			else if (b.Label == "grab") _zoomPhase2 = false;
			if (_shotsDir != null)
				foreach (var (label, frame, name) in Shots)
					if (b.Label == label && _beatFrame == frame && (label != "rest" || _beat == 0))
						FighterRenderer.RequestCapture(_shotsDir, _fighter.ToLowerInvariant() + "_" + name);

			LabScenario.BeforeRecord(Mod, p, mp, _beat, _beatFrame, b.Label);   // fire tests: ops due at this frame
			Record(p, mp);
			LabScenario.AfterRecord(Mod, p, mp, _beat, b.Label);                // fire tests: the probe row of this frame

			if (++_beatFrame >= b.Frames)
			{
				_beatFrame = 0;
				_beat++;
			}
		}

		/// <summary>
		/// LAB ONLY. MELEE_LAB_RIVAL=1 creates slot 1 (a Mario on a neutral pad) with the fighter, at the
		/// position the old truth had it (Game_20261009T014726.slp: P1 starts at x = -60, P2 stands at
		/// x = 60, facing left): +120 u. MELEE_LAB_RIVAL_DX / MELEE_LAB_RIVAL_FACING override it. Without
		/// the variable nothing changes (EngineDriver.LabRivalDxUnits stays null).
		/// </summary>
		private void ConfigureLabRival()
		{
			EngineDriver.LabRivalDxUnits = null;
			if (LabScenario.Active && LabScenario.RivalDx.HasValue)
			{
				EngineDriver.LabRivalDxUnits = LabScenario.RivalDx;
				EngineDriver.LabRivalFacing = LabScenario.RivalFacing;
				EngineDriver.LabRivalCharKind = LabScenario.RivalCkind;
				Mod.Logger.Info($"[lab] rival in slot 1 from the scenario: dx {LabScenario.RivalDx} u, facing {LabScenario.RivalFacing}, ckind {LabScenario.RivalCkind}");
				return;
			}
			if (!string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB_RIVAL"), "1", StringComparison.Ordinal))
			{
				Mod.Logger.Info("[lab] sin rival (MELEE_LAB_RIVAL no es 1)");
				return;
			}
			float dx = 120f, facing = -1f;
			if (float.TryParse(Environment.GetEnvironmentVariable("MELEE_LAB_RIVAL_DX"), NumberStyles.Float, CultureInfo.InvariantCulture, out float d)) dx = d;
			if (float.TryParse(Environment.GetEnvironmentVariable("MELEE_LAB_RIVAL_FACING"), NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) facing = f;
			EngineDriver.LabRivalDxUnits = dx;
			EngineDriver.LabRivalFacing = facing;
			Mod.Logger.Info($"[lab] rival en el slot 1: dx {dx} u, facing {facing} (MELEE_LAB_RIVAL=1)");
		}

		/// <summary>
		/// Lays a long flat floor under the test subject.
		///
		/// Terraria's terrain is not flat, and a 30-frame walk beat can wander off a
		/// ledge. When it does, the fighter is airborne while the comparison thinks it
		/// is walking, and the whole beat becomes noise -- the same way Mario walking
		/// off Final Destination ruined the Melee side of the measurement. A match
		/// needs a stage, so the test makes one.
		/// </summary>
		private static void BuildTestFloor(Player p)
		{
			try { BuildTestFloorCore(p); }
			catch (Exception e) { ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn(
				"test floor failed: " + e.Message); }
		}

		private static void BuildTestFloorCore(Player p)
		{
			int cx = (int)(p.Center.X / 16f);
			int cy = (int)((p.position.Y + p.height) / 16f);

			// Clamp to the world, and never let a failure here take the whole run with
			// it: a floor that could not be built is a worse take, not a dead one.
			int x0 = Math.Max(1, cx - 120), x1 = Math.Min(Main.maxTilesX - 2, cx + 120);
			int yTop = Math.Max(1, cy - 24), yBot = Math.Min(Main.maxTilesY - 2, cy + 2);

			for (int x = x0; x <= x1; x++)
			{
				for (int y = cy; y <= yBot; y++)
				{
					// Tilemap's indexer returns a struct by value, so the tile has to be
					// taken into a local before it can be written through.
					Terraria.Tile t = Main.tile[x, y];
					t.ClearEverything();
					t.TileType = TileID.GrayBrick;
					t.HasTile = true;
				}
				// And clear the headroom, so a full hop is a full hop.
				for (int y = yTop; y < cy; y++)
				{
					Terraria.Tile air = Main.tile[x, y];
					air.ClearEverything();
				}
			}
			Terraria.WorldGen.RangeFrame(x0, yTop, x1, yBot);
			p.position.Y = cy * 16f - p.height;
			p.velocity = Microsoft.Xna.Framework.Vector2.Zero;
		}

		// ---------------------------------------------------------------- LAB ONLY: lighting tour
		// docs/RENDERER_3D.md "Iluminacion". Needs MELEE_LAB=1, MELEE_LAB_ROOT, MELEE_LAB_SHOTS
		// and MELEE_LAB_LIGHT=1: NEVER the user's world. After the beats: day outdoors; a closed brick room with
		// background walls around the fighter (dark even at the forced noon: walls stop the sky light, 4 tiles of brick
		// stop the light from outside); a blue torch on the right; a torch on the left; potions and debuffs; light
		// potions. Each scene captures the three Lighting modes (FighterRenderer.LabLightingOverride), 10 frames apart.
		// Neutral pad all along (Driving stays true: no keyboard reaches the engine).
		private static readonly (string Scene, int Settle)[] TourScenes =
		{
			("dia", 40), ("oscuro", 120), ("azul", 90), ("antorcha", 90), ("buffs", 60), ("brillo", 60),
		};
		private static readonly EngineConfig.LightingKind[] TourModes =
		{
			EngineConfig.LightingKind.Melee, EngineConfig.LightingKind.Terraria, EngineConfig.LightingKind.Mixed,
		};
		private const int TourModeGap = 10;
		private const int RoomHalfW = 12, RoomH = 14, RoomShell = 4;
		/// <summary>Drawing-only and movement buffs/debuffs: none of them may show on the fighter.</summary>
		private static readonly int[] TourVisualBuffs =
		{
			BuffID.Invisibility, BuffID.Swiftness, BuffID.Ironskin, BuffID.Gravitation, BuffID.Featherfall, BuffID.Hunter,
			BuffID.Frozen, BuffID.Webbed, BuffID.Stoned, BuffID.Electrified, BuffID.Poisoned,
		};

		/// <summary>One frame of the tour. False while it is still running.</summary>
		private bool TourStep(Player p)
		{
			p.immune = true;
			p.immuneTime = 2;
			p.immuneNoBlink = true;
			if (Main.GameUpdateCount % 30 == 0)
				ClearHostiles(p);
			StickX = StickY = CStickX = CStickY = 0f;
			Jump = Attack = Special = Grab = Shield = false;
			Beats = "luz";
			if (_tourScene < 0 || _tourSceneFrame >= TourScenes[_tourScene].Settle + TourModes.Length * TourModeGap)
			{
				_tourScene++;
				_tourSceneFrame = 0;
				if (_tourScene >= TourScenes.Length)
				{
					FighterRenderer.LabLightingOverride = null;
					_tourDone = true;
					Mod.Logger.Info("[luz] recorrido de iluminacion terminado");
					return true;
				}
				SetupTourScene(p, TourScenes[_tourScene].Scene);
			}
			int k = _tourSceneFrame - TourScenes[_tourScene].Settle;
			if (k >= 0)
			{
				int m = k / TourModeGap;
				FighterRenderer.LabLightingOverride = TourModes[m];
				if (k % TourModeGap == TourModeGap - 2)
					FighterRenderer.RequestCapture(_shotsDir, $"{_fighter.ToLowerInvariant()}_luz_{TourScenes[_tourScene].Scene}_{TourModes[m].ToString().ToLowerInvariant()}");
			}
			_tourSceneFrame++;
			return false;
		}

		private void SetupTourScene(Player p, string scene)
		{
			int fx = (int)(p.Center.X / 16f), fy = (int)((p.position.Y + p.height + 2f) / 16f);   // fy: first floor row
			switch (scene)
			{
				case "oscuro":
					_room = new Point(fx, fy);
					BuildDarkRoom(fx, fy);
					break;
				case "azul":
					SetTorch(_room.X + 4, _room.Y - 3, 1);       // blue torch, right
					break;
				case "antorcha":
					Terraria.Tile old = Main.tile[_room.X + 4, _room.Y - 3];
					old.HasTile = false;
					SetTorch(_room.X - 4, _room.Y - 3, 0);       // plain torch, left
					break;
				case "buffs":
					foreach (int b in TourVisualBuffs)
						p.AddBuff(b, 3600);
					break;
				case "brillo":
					p.AddBuff(BuffID.Shine, 3600);
					p.AddBuff(BuffID.NightOwl, 3600);
					break;
			}
			var active = new List<string>();
			for (int i = 0; i < p.buffType.Length; i++)
				if (p.buffType[i] > 0 && p.buffTime[i] > 0)
					active.Add(p.buffType[i].ToString(CultureInfo.InvariantCulture));
			Mod.Logger.Info($"[luz] escena '{scene}': pies en el tile ({fx}, {fy}), sala en ({_room.X}, {_room.Y}), buffs [{string.Join(",", active)}], " +
			                $"invis {p.invis}, frozen {p.frozen}, webbed {p.webbed}, stoned {p.stoned}, gravDir {p.gravDir}");
		}

		/// <summary>LAB ONLY: a closed room of gray brick, 4 tiles thick, background walls inside.</summary>
		private static void BuildDarkRoom(int fx, int fy)
		{
			int x0 = Math.Max(1, fx - RoomHalfW - RoomShell), x1 = Math.Min(Main.maxTilesX - 2, fx + RoomHalfW + RoomShell);
			int yTop = Math.Max(1, fy - RoomH - RoomShell), yBot = Math.Min(Main.maxTilesY - 2, fy + 6);
			for (int x = x0; x <= x1; x++)
			for (int y = yTop; y <= yBot; y++)
			{
				bool inside = x >= fx - RoomHalfW && x <= fx + RoomHalfW && y >= fy - RoomH && y < fy;
				Terraria.Tile t = Main.tile[x, y];
				t.ClearEverything();
				t.WallType = WallID.GrayBrick;
				if (!inside)
				{
					t.TileType = TileID.GrayBrick;
					t.HasTile = true;
				}
			}
			Terraria.WorldGen.RangeFrame(x0, yTop, x1, yBot);
		}

		/// <summary>LAB ONLY: a lit torch tile (style 0 = torch, 1 = blue torch) on the room's back wall.</summary>
		private static void SetTorch(int x, int y, int style)
		{
			Terraria.Tile t = Main.tile[x, y];
			t.HasTile = true;
			t.TileType = TileID.Torches;
			t.TileFrameX = 0;
			t.TileFrameY = (short)(22 * style);
		}

		/// <summary>Removes hostile NPCs near the test subject so a take stays clean.</summary>
		private static void ClearHostiles(Player p)
		{
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (!npc.active || npc.friendly || npc.townNPC) continue;
				if (Vector2.Distance(npc.Center, p.Center) > 1400f) continue;
				npc.active = false;
			}
		}

		private void Record(Player p, MeleePlayer mp)
		{
			// Engine on: the C# movement fields no longer update, so the line comes from the engine.
			if (EngineConfig.Enabled && EngineTrace.Append(_buffer, p, mp, Beats, _beatFrame))
			{
				if (++_sinceFlush >= 120)
				{
					_sinceFlush = 0;
					Flush();
				}
				return;
			}

			var c = CultureInfo.InvariantCulture;
			_buffer.Append('{');
			_buffer.Append("\"beat\":\"").Append(Beats).Append("\",");
			_buffer.Append("\"f\":").Append(Main.GameUpdateCount).Append(',');
			_buffer.Append("\"bf\":").Append(_beatFrame).Append(',');
			_buffer.Append("\"state\":\"").Append(mp.Movement.State).Append("\",");
			_buffer.Append("\"sf\":").Append(mp.Movement.StateFrames).Append(',');
			_buffer.Append("\"vx\":").Append(mp.Movement.VX.ToString("F4", c)).Append(',');
			_buffer.Append("\"vy\":").Append(mp.Movement.VY.ToString("F4", c)).Append(',');
			_buffer.Append("\"px\":").Append(p.position.X.ToString("F2", c)).Append(',');
			_buffer.Append("\"py\":").Append(p.position.Y.ToString("F2", c)).Append(',');
			_buffer.Append("\"grounded\":")
			       .Append(Collision.SolidCollision(p.position + new Microsoft.Xna.Framework.Vector2(0f, 1f),
			                                        p.width, p.height) ? "true" : "false").Append(',');
			_buffer.Append("\"jumps\":").Append(mp.Movement.JumpsUsed).Append(',');
			_buffer.Append("\"ff\":").Append(mp.Movement.FastFalling ? "true" : "false").Append(',');
			_buffer.Append("\"lag\":").Append(mp.Movement.LandingLagFrames).Append(',');
			_buffer.Append("\"atk\":\"")
			       .Append(mp.Attack.Active ? mp.Attack.Current.Name : "-").Append("\",");
			_buffer.Append("\"af\":").Append(mp.Attack.Frame).Append(',');
			_buffer.Append("\"hb\":").Append(mp.Attack.LiveThisFrame.Count).Append(',');
			_buffer.Append("\"clip\":\"").Append(mp.AnimClipName).Append("\",");
			_buffer.Append("\"cell\":").Append(mp.AnimFrame).Append(',');
			_buffer.Append("\"pct\":").Append(mp.Percent.ToString("F1", c)).Append(',');
			_buffer.Append("\"def\":\"").Append(mp.Defense.Current).Append("\",");
			_buffer.Append("\"deff\":").Append(mp.Defense.Frame).Append(',');
			_buffer.Append("\"intan\":").Append(mp.Defense.Intangible ? "true" : "false").Append(',');
			_buffer.Append("\"shield\":").Append(mp.Defense.ShieldHealth.ToString("F2", c)).Append(',');
			_buffer.Append("\"chg\":").Append(mp.Attack.Charge.ToString("F2", c)).Append(',');
			_buffer.Append("\"stun\":").Append(mp.HitstunFrames).Append(',');
			_buffer.Append("\"lag2\":").Append(mp.HitlagFrames).Append(',');
			_buffer.Append("\"launched\":").Append(mp.IsLaunched ? "true" : "false").Append(',');
			_buffer.Append("\"host\":").Append(mp.HostOwnsMovement ? "true" : "false").Append(',');
			// The frame the live hitboxes belong to. Attack.Frame has already advanced by
			// the time this runs, so reporting it directly puts every hitbox one frame late.
			_buffer.Append("\"hbf\":").Append(mp.Attack.LiveFrame);
			_buffer.Append("}\n");

			// Flush often. The buffer used to hold 60 KB, which is most of a run, so
			// reading the trace while the game was still playing found either nothing
			// or a truncated file -- and a truncated trace reads as "half the moveset
			// never ran", which sent me looking for input bugs twice.
			if (++_sinceFlush >= 120)
			{
				_sinceFlush = 0;
				Flush();
			}
		}

		private void Flush()
		{
			if (_buffer == null || _buffer.Length == 0)
				return;
			try
			{
				File.AppendAllText(TracePath, _buffer.ToString());
			}
			catch (Exception e)
			{
				// Swallowing this silently cost a whole test round: the run looked like
				// it had never happened.
				Mod.Logger.Warn("lab trace write failed: " + e.Message);
			}
			_buffer.Clear();
		}

		private void Finish()
		{
			_done = true;
			Driving = false;
			StickX = StickY = CStickX = CStickY = 0f;
			Jump = Attack = Special = Grab = Shield = false;
			Flush();
			LabScenario.Finish(Mod);
			if (EngineConfig.Enabled)
				EngineTrace.Summary(Mod);
			FighterRenderer.LogStats("fin del guion");
			// Line 2: what was played. run_compare.sh refuses to compare when it is not the truth's fighter.
			string who = _refused != null
				? $"fighter=NONE refused={_refusedName} engine={(EngineConfig.Enabled ? 1 : 0)}"
				: EngineConfig.Enabled
					? $"fighter={_fighter} {EngineTrace.FighterTag()} engine=1"
					: "fighter=MARIO ckind=-1 fkind=-1 engine=0";
			Mod.Logger.Info("[lab] melee_trace.done: " + who);
			try { File.WriteAllText(DonePath, _script.Count + "\n" + who + "\n"); } catch { }
		}

		public override void OnWorldLoad()
		{
			_worldKnown = false;
			_keepWorld = false;
			if (!_enabled)
				return;
			// Start each run from an empty trace: an oracle that answers with yesterday's
			// data is worse than no oracle at all.
			try { if (File.Exists(TracePath)) File.Delete(TracePath); } catch { }
			try { if (File.Exists(DonePath)) File.Delete(DonePath); } catch { }
			LabScenario.Reset();
			_beat = 0; _beatFrame = 0; _settle = 90; _done = false; _engineSettle = 0; _zoomPhase2 = false;
			_tourDone = false; _tourScene = -1; _tourSceneFrame = 0; FighterRenderer.LabLightingOverride = null;
			_buffer?.Clear();
		}
	}
}
