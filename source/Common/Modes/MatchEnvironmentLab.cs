// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Debug;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// LAB ONLY: a scripted real-run check of the paused world and the Final Destination background, for the coordinator's
	/// lab (never the user's game: needs MELEE_LAB=1, the lab's save folder (LabPaths) and MELEE_LAB_MATCHENV=1 or =sky).
	/// It forces an arena around the player without a match (MatchEnvironmentSystem.LabArena), checks against the running
	/// game, and logs "[matchenv-lab] CHECK name PASS|FAIL detail" lines and a final DONE line in client.log:
	///  A. control, world running: the Eye of Cthulhu's night check (Main.UpdateTime IL_06A5..IL_071E) spawns it at once;
	///     forced spawn pressure spawns NPCs;
	///  B. arena forced on: hostiles inside the box are removed, outside ones and a critter stay, a hostile put in later
	///     goes within a tick; 300 ticks of the same night check spawn no Eye; spawn pressure spawns nothing; goblins,
	///     slime rain and rain are held back; a boss item cannot be used; a boss far away refuses a start;
	///  B'. EditSpawnRate alone (NPC.SpawnNPC allowed to run): no normal spawn; with slime rain on, its slimes still come
	///     (IL_0171 runs before IL_175A) - why NPC.SpawnNPC is skipped too;
	///  C. arena off: the held starts run (goblins arrive), the clock is written back; the lab then ends those events.
	///  D. (=sky) the background shows each of the 17 phases for 3 s (frame logged) for screenshots.
	/// The lab forces noon after every Main.UpdateTime (LabScript.PostUpdateTime), so the night checks are set up in
	/// PreUpdateTime, right before the clock would run.
	/// </summary>
	public class MatchEnvironmentLab : ModSystem
	{
		private static bool _checked, _on, _sky;
		private static int _tick, _pass, _fail;
		private static int _naturalSpawns;
		private static bool _pressure, _nightProbe;
		private static int _eyeSeen;
		private static int[] _inside = Array.Empty<int>(), _outside = Array.Empty<int>();
		private static int _critter = -1, _late = -1, _boss = -1;
		private static float _slimeSpawnsB2;

		private static void Log(string s) => MatchEnvironmentSystem.Log("lab: " + s);

		private static void Check(string name, bool ok, string detail)
		{
			if (ok) _pass++; else _fail++;
			MatchEnvironmentSystem.Log($"[matchenv-lab] CHECK {name} {(ok ? "PASS" : "FAIL")} {detail}");
		}

		private static bool Gate()
		{
			if (!string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB"), "1", StringComparison.Ordinal))
				return false;
			string v = Environment.GetEnvironmentVariable("MELEE_LAB_MATCHENV");
			if (v != "1" && v != "sky")
				return false;
			try
			{
				if (!LabPaths.IsLabSaveDir(Path.GetFullPath(Main.SavePath)))
					return false;
			}
			catch
			{
				return false;
			}
			_sky = v == "sky";
			return true;
		}

		public override void OnWorldLoad()
		{
			_checked = false;
			_on = false;
			_tick = 0;
			_pass = _fail = 0;
		}

		internal static bool Pressure => _on && _pressure;

		internal static void NoteSpawn(NPC npc, IEntitySource source)
		{
			if (_on && source is EntitySource_SpawnNPC)
				_naturalSpawns++;
		}

		public override void PreUpdateTime()
		{
			if (Main.dedServ || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer)
				return;
			if (!_checked)
			{
				_checked = true;
				_on = Gate();
				if (_on)
					Log($"self-test armed (sky {_sky})");
			}
			if (!_on)
				return;
			if (_nightProbe)
			{
				// what Main.UpdateTime needs to spawn the Eye at once: night, past 4860, the flag set (StartNight's roll)
				Main.dayTime = false;
				Main.time = 5000.0;
				WorldGen.spawnEye = true;
			}
		}

		public override void PostUpdateTime()
		{
			if (!_on || Main.gameMenu)
				return;
			if (_nightProbe && NPC.AnyNPCs(NPCID.EyeofCthulhu))
				_eyeSeen++;
		}

		public override void PostUpdateEverything()
		{
			if (!_on || Main.gameMenu || Main.LocalPlayer == null)
				return;
			Player p = Main.LocalPlayer;
			_tick++;
			int t = _tick;
			const int A = 120;
			try
			{
				// ---- A: control, world running
				if (t == A)
				{
					Log($"A: control (player feet tile {(int)(p.Bottom.X / 16)}, {(int)(p.Bottom.Y / 16)}; surface row {Main.worldSurface:0})");
					_eyeSeen = 0;
					_nightProbe = true;
				}
				if (t == A + 2)
				{
					_nightProbe = false;
					WorldGen.spawnEye = false;
					bool above = p.position.Y < Main.worldSurface * 16.0;
					Check("A1.eye_spawns_when_running", _eyeSeen > 0 || !above, $"eye seen on {_eyeSeen} ticks (player above surface: {above})");
					KillAll(NPCID.EyeofCthulhu);
					_naturalSpawns = 0;
					_pressure = true;
				}
				if (t == A + 302)
				{
					_pressure = false;
					Check("A2.spawns_when_running", _naturalSpawns > 0, $"{_naturalSpawns} natural spawns in 300 ticks of pressure");
					ClearHostiles(p);
				}
				// ---- B: arena on
				const int B = A + 320;
				if (t == B)
				{
					var c = p.Center;
					_inside = new[] { Spawn(c + new Vector2(200, -100), NPCID.Zombie), Spawn(c + new Vector2(-300, -200), NPCID.DemonEye),
					                  Spawn(c + new Vector2(600, -300), NPCID.Zombie), Spawn(c + new Vector2(-700, 100), NPCID.BlueSlime) };
					_outside = new[] { Spawn(c + new Vector2(2400, -100), NPCID.Zombie), Spawn(c + new Vector2(-2500, -300), NPCID.DemonEye) };
					_critter = Spawn(c + new Vector2(120, -40), NPCID.Bunny);
					// FD's blast-zone box size (109 x 73 tiles) around the player
					MatchEnvironmentSystem.LabArena = new ArenaBox(c.X - 54 * 16, c.Y - 42 * 16, c.X + 55 * 16, c.Y + 31 * 16);
					Log("B: arena forced on " + MatchEnvironmentSystem.LabArena.Value);
				}
				if (t == B + 2)
				{
					Check("B0.paused", MatchEnvironmentSystem.PauseWorld, "PauseWorld after the arena");
					int gone = 0, kept = 0;
					foreach (int i in _inside) if (i >= 0 && !Main.npc[i].active) gone++;
					foreach (int i in _outside) if (i >= 0 && Main.npc[i].active) kept++;
					bool critter = _critter >= 0 && Main.npc[_critter].active;
					Check("B1.hostiles_inside_removed", gone == _inside.Length, $"{gone}/{_inside.Length}");
					Check("B1.hostiles_outside_kept", kept == _outside.Length, $"{kept}/{_outside.Length}");
					Check("B1.critter_kept", critter, "bunny in the arena");
					_late = Spawn(p.Center + new Vector2(-150, -250), NPCID.Zombie);
				}
				if (t == B + 4)
				{
					Check("B1.late_hostile_removed", _late >= 0 && !Main.npc[_late].active, "zombie put in the arena during the match");
					_eyeSeen = 0;
					_nightProbe = true;
					_naturalSpawns = 0;
					_pressure = true;
					// event starts asked for during the match
					int inv = Main.invasionType;
					bool slime = Main.slimeRain, rain = Main.raining;
					Main.StartInvasion(InvasionID.GoblinArmy);
					Main.StartSlimeRain(false);
					Main.StartRain();
					Check("B3.goblins_held", Main.invasionType == inv, $"invasionType {Main.invasionType} (was {inv})");
					Check("B3.slime_rain_held", Main.slimeRain == slime, $"slimeRain {Main.slimeRain}");
					Check("B3.rain_held", Main.raining == rain, $"raining {Main.raining}");
					Check("B3.three_held", MatchEnvironmentSystem.World.Deferred.Count >= 3, $"{MatchEnvironmentSystem.World.Deferred.Count} held");
					var eye = new Item(ItemID.SuspiciousLookingEye);
					Check("B4.boss_item_locked", !ItemLoader.CanUseItem(eye, p), "Suspicious Looking Eye cannot be used");
					_boss = Spawn(p.Center + new Vector2(4000, -400), NPCID.KingSlime);
					string why = MatchEnvironmentSystem.StartRefusal();
					Check("B5.boss_refuses_start", why != null, why ?? "no refusal");
				}
				if (t == B + 6)
				{
					KillAll(NPCID.KingSlime);
					string why = MatchEnvironmentSystem.StartRefusal();
					Check("B5.no_boss_no_refusal", why == null, why ?? "no refusal");
				}
				if (t == B + 304)
				{
					_nightProbe = false;
					WorldGen.spawnEye = false;
					_pressure = false;
					Check("B2.no_eye_while_paused", _eyeSeen == 0 && !NPC.AnyNPCs(NPCID.EyeofCthulhu), $"eye seen on {_eyeSeen} of 300 night ticks");
					Check("B2.no_spawns_while_paused", _naturalSpawns == 0, $"{_naturalSpawns} natural spawns in 300 ticks of pressure");
					Check("B2.time_updates_skipped", MatchEnvironmentSystem.SkippedTimeUpdates >= 300, $"{MatchEnvironmentSystem.SkippedTimeUpdates} Main.UpdateTime calls skipped");
					// B': EditSpawnRate alone
					MatchEnvironmentSystem.LabLetSpawnNPCRun = true;
					_naturalSpawns = 0;
					_pressure = true;
				}
				if (t == B + 604)
				{
					Check("B6.editspawnrate_alone_blocks_pool", _naturalSpawns == 0, $"{_naturalSpawns} natural spawns with NPC.SpawnNPC running and maxSpawns 0");
					_naturalSpawns = 0;
					Main.slimeRain = true;             // directly: StartSlimeRain is held
					Main.slimeRainTime = 3600;
				}
				if (t == B + 1804)
				{
					_slimeSpawnsB2 = _naturalSpawns;
					Log($"B6: slime rain spawns with EditSpawnRate alone: {_naturalSpawns} in 1200 ticks (IL: SlimeRainSpawns IL_0171 runs before EditSpawnRate IL_175A)");
					MatchEnvironmentSystem.LabLetSpawnNPCRun = false;
					_naturalSpawns = 0;
				}
				if (t == B + 3004)
				{
					Check("B6.spawnnpc_skip_blocks_slime_rain", _naturalSpawns == 0, $"{_naturalSpawns} spawns in 1200 ticks of slime rain with NPC.SpawnNPC skipped (EditSpawnRate alone let {_slimeSpawnsB2} through)");
					Main.slimeRain = false;
					Main.slimeRainTime = 0;
					_pressure = false;
					ClearHostiles(p);
					MatchEnvironmentSystem.LabArena = null;
					Log("C: arena off");
				}
				// ---- C: arena off
				if (t == B + 3006)
				{
					Check("C1.unpaused", !MatchEnvironmentSystem.PauseWorld, "PauseWorld after the arena is gone");
					// Main.StartInvasion itself needs a player with 5+ life crystals (IL_0022..IL_0051): check that the held start RAN
					bool ran = false;
					foreach (var (kind, arg) in MatchEnvironmentSystem.LastHeldStartsRun)
						if (kind == DeferredEventKind.Invasion && arg == InvasionID.GoblinArmy)
							ran = true;
					Check("C2.goblins_start_after_match", ran, $"held starts run at the end: {MatchEnvironmentSystem.LastHeldStartsRun.Count}; invasionType now {Main.invasionType} (0 if no player has 5 life crystals)");
					Check("C2.held_cleared", MatchEnvironmentSystem.World.Deferred.Count == 0, $"{MatchEnvironmentSystem.World.Deferred.Count} left");
					// the lab ends what it started
					Main.invasionType = 0;
					Main.invasionSize = 0;
					Main.invasionDelay = 0;
					if (Main.slimeRain)
						Main.StopSlimeRain(false);
					if (Main.raining)
						Main.StopRain();
					ClearHostiles(p);
					if (!_sky)
						Done();
				}
				// ---- D: the background phases
				const int D = B + 3020, Hold = 180;
				if (_sky && t >= D)
				{
					int i = (t - D) / Hold;
					if (i < FdSchedule.Phases.Length)
					{
						FinalDestinationSkySystem.LabShow = true;
						var ph = FdSchedule.Phases[i];
						long f = FdSchedule.StartOf(ph.Number) + ph.Frames / 2 + (t - D) % Hold;
						FinalDestinationSkySystem.LabFrame = f;
						if ((t - D) % Hold == 0)
							Log($"D: sky phase {ph.Number} frame {f} for {Hold} ticks ({FdSchedule.LookAt(f, 0).A}/{FdSchedule.LookAt(f, 0).B})");
					}
					else if (i == FdSchedule.Phases.Length && (t - D) % Hold == 0)
					{
						FinalDestinationSkySystem.LabShow = false;
						FinalDestinationSkySystem.LabFrame = null;
						Check("D1.sky_cycle_shown", true, $"{FdSchedule.Phases.Length} phases shown");
						Done();
					}
				}
			}
			catch (Exception e)
			{
				Check("lab.exception", false, e.ToString());
				MatchEnvironmentSystem.LabArena = null;
				MatchEnvironmentSystem.LabLetSpawnNPCRun = false;
				_on = false;
			}
		}

		private static void Done()
		{
			MatchEnvironmentSystem.Log($"[matchenv-lab] DONE pass={_pass} fail={_fail}");
			_on = false;
		}

		private static int Spawn(Vector2 at, int type)
		{
			int i = NPC.NewNPC(Main.LocalPlayer.GetSource_Misc("MatchEnvLab"), (int)at.X, (int)at.Y, type);
			return i < Main.maxNPCs ? i : -1;
		}

		private static void KillAll(int type)
		{
			for (int i = 0; i < Main.maxNPCs; i++)
				if (Main.npc[i].active && Main.npc[i].type == type)
					Main.npc[i].active = false;
		}

		/// <summary>Removes every non-town NPC near the player (the lab's own leftovers).</summary>
		private static void ClearHostiles(Player p)
		{
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC n = Main.npc[i];
				if (n.active && !n.townNPC && !n.friendly && Vector2.Distance(n.Center, p.Center) < 4000f)
					n.active = false;
			}
		}
	}

	/// <summary>LAB ONLY: spawn pressure for the self-test and the natural-spawn counter.</summary>
	public class MatchEnvironmentLabNPC : GlobalNPC
	{
		public override void EditSpawnRate(Player player, ref int spawnRate, ref int maxSpawns)
		{
			// never stronger than the paused world: MatchEnvironmentNPC sets 0 while paused, whatever runs first
			if (MatchEnvironmentLab.Pressure && !MatchEnvironmentSystem.PauseWorld)
			{
				spawnRate = 1;
				maxSpawns = 40;
			}
		}

		public override void OnSpawn(NPC npc, IEntitySource source) => MatchEnvironmentLab.NoteSpawn(npc, source);
	}
}
