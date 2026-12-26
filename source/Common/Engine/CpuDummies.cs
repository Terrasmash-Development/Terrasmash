// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.Debug.Autotest;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// The CPU dummies on the Terraria side (docs/TERRASMASH_MODES.md, "CPU de entrenamiento"; the rules are CpuDummyRules.cs).
	/// While the match of an original mode (STOCK, TIME, STAMINA: the map anchor) is in progress, every CPU port of its plan
	/// (TerrasmashSystem.Plan, which the character screen's Start hands over) is created by EngineDriver.SpawnAt together with
	/// the local fighter, through the same EngineSession.Spawn (same "Ready" start lock, same rules, same carried life on a
	/// re-creation), and fed a neutral pad. Its numbers (percent / HP, stocks, KO, the respawn platform) are the engine's; the HUD
	/// reads them for every slot (HudSystem) and colours a CPU port grey from the published match setup.
	///
	/// Where a dummy is created: the first creation of a match puts it on Final Destination's spawn point of its slot (the user's
	/// GrNLa.dat, around the anchor), facing the stage's middle; every later creation of the same match (a resync after Terraria
	/// moved the player, a fighter change, an arena recovery) puts it back where it was, and MatchLife gives its life back.
	/// The match ends (CpuDummySystem) when every dummy is out (Melee's stock rule) or the engine ends it (Stamina), with the
	/// same TerrasmashSystem.MatchOver as the local player's own last stock. When the match is over, no creation has dummies.
	/// </summary>
	public static class CpuDummies
	{
		public static Action<string> Log = _ => { };

		/// <summary>The plan the last creation's dummies came from (a new plan = a new match: Final Destination's spawn points).</summary>
		private static TerrasmashMatchPlan _createdFor;

		/// <summary>The port (0..3) and CharacterKind of each engine slot of the last creation, -1 when the slot is not a dummy.</summary>
		private static readonly int[] _portOfSlot = { -1, -1, -1, -1 }, _kindOfSlot = { -1, -1, -1, -1 };

		/// <summary>
		/// The dummies the referee has seen OUT in the match in progress (by engine slot), kept by CpuDummySystem. A re-creation in
		/// Stamina leaves such a dummy out of the engine: mtb_set_slot_carry cannot carry a blast-zone elimination there (it ignores
		/// the stocks outside a stock match, so the game respawned the "dead" fighter: the synthetic fire run, 1 of 40 matches).
		/// </summary>
		internal static readonly bool[] OutSeen = new bool[CpuDummyRules.Ports];

		/// <summary>
		/// br-rounds-results (Boss Rush, a new round between two bosses): the next creation puts every other human of the plan back on
		/// Final Destination's spawn point of its slot instead of "where it was" (the local fighter is moved there by the caller). Taken
		/// (cleared) by that creation.
		/// </summary>
		internal static bool NextCreationAtSpawnPoints;

		/// <summary>Grey for a CPU port's stand-in marker (the HUD's own CPU colour comes from the game's files, HudMath.SlotCpu).</summary>
		public static readonly Color CpuMarkerColor = new(150, 150, 150);

		/// <summary>The plan whose CPUs are dummies now: the engine on, an original mode in progress and its anchor placed.</summary>
		public static TerrasmashMatchPlan LivePlan
			=> EngineConfig.Enabled && TerrasmashModes.Arena(TerrasmashSystem.Mode) == ArenaKind.MapAnchor && MeleeModes.AnchorActive
				? TerrasmashSystem.Plan : null;

		/// <summary>
		/// agent:fable-p2 (local multiplayer): the Terrasmash plan whose P2-P4 local humans (their own controllers) are
		/// created next to the local fighter. A CPU port on that plan is closed and not created
		/// (<see cref="TerrasmashMatchPlan.ExcludeTerrasmashCpus"/>): the engine on, Terrasmash in progress and the last
		/// Start's plan a Terrasmash one (an original mode's plan does not carry over after its match ends). No referee:
		/// Terrasmash never ends.
		/// </summary>
		public static TerrasmashMatchPlan WorldPlan
			=> EngineConfig.Enabled && TerrasmashSystem.Mode == TerrasmashMode.Terrasmash && TerrasmashSystem.Plan?.Mode == TerrasmashMode.Terrasmash
				? TerrasmashSystem.Plan : null;

		/// <summary>
		/// Terrasmash: a re-created human of slot 1..3 keeps its place only inside this box around the local fighter's new origin
		/// (units: 40 x 16 tiles, inside the smallest usual collision window minus the reload margin, EngineDriver.WindowSizes).
		/// </summary>
		public const float WorldKeepHalfWUnits = 40f * TileCollision.TilePx / MeleeUnits.ToPixels, WorldKeepHalfHUnits = 16f * TileCollision.TilePx / MeleeUnits.ToPixels;

		/// <summary>
		/// terrarian-p1: what <see cref="ForCreation"/> wrote about the last creation (its plan, and the port and fighter of each slot). The
		/// Terrarian's start computes its partners before it knows the creation will go through; when it stops before the creation (or the
		/// creation fails) the record of the creation that is really in the engine is put back, so the HUD, the pads and the referee keep
		/// reading that one.
		/// </summary>
		internal readonly struct CreationRecord
		{
			internal readonly TerrasmashMatchPlan Plan;
			internal readonly int[] Ports, Kinds;

			internal CreationRecord(TerrasmashMatchPlan plan, int[] ports, int[] kinds)
			{
				Plan = plan;
				Ports = ports;
				Kinds = kinds;
			}
		}

		/// <summary>
		/// terrarian-p1: the creation in the engine now was made for <paramref name="plan"/> (a partial rebuild publishes the same plan
		/// without the participants that did not come back), so a later re-creation keeps everybody's place instead of a new match's.
		/// </summary>
		internal static void NoteCreatedFor(TerrasmashMatchPlan plan) => _createdFor = plan;

		internal static CreationRecord SaveCreationRecord() => new(_createdFor, (int[])_portOfSlot.Clone(), (int[])_kindOfSlot.Clone());

		internal static void RestoreCreationRecord(in CreationRecord record)
		{
			_createdFor = record.Plan;
			if (record.Ports != null)
				Array.Copy(record.Ports, _portOfSlot, _portOfSlot.Length);
			if (record.Kinds != null)
				Array.Copy(record.Kinds, _kindOfSlot, _kindOfSlot.Length);
		}

		/// <summary>The port of an engine slot's dummy in the last creation, or -1.</summary>
		public static int PortOfSlot(int slot) => slot > 0 && slot < CpuDummyRules.Ports ? _portOfSlot[slot] : -1;

		/// <summary>The CharacterKinds of the dummies the creation in progress makes (EngineDriver.FighterCreating's preload), by slot.</summary>
		public static IEnumerable<(int Slot, int Kind)> CreatingKinds()
		{
			for (int s = 1; s < CpuDummyRules.Ports; s++)
				if (_kindOfSlot[s] >= 0)
					yield return (s, _kindOfSlot[s]);
		}

		private static bool[] CpuOf(TerrasmashMatchPlan plan)
		{
			var cpu = new bool[CpuDummyRules.Ports];
			for (int p = 0; p < CpuDummyRules.Ports; p++)
				cpu[p] = plan.Kinds[p] == PortKind.Cpu;
			return cpu;
		}

		/// <summary>A short name for logs and the chat: "P2 FOX".</summary>
		public static string Name(int port, int kind)
		{
			int i = MeleeRoster.IndexOfCss(kind);
			return $"P{port + 1} {(i >= 0 ? MeleeRoster.All[i].Name : "?")}";
		}

		/// <summary>
		/// HOOK (EngineDriver.SpawnAt, before EngineSession.Spawn; <paramref name="session"/> still holds the fighters about to be
		/// replaced and their collision origin): the dummies of this creation, or null when there are none.
		/// <paramref name="gather"/> is the fast anchor being placed: each extra slot then stands on the safe ground
		/// <see cref="AnchorGatherHost"/> found next to <paramref name="feetPxX"/>, <paramref name="feetPxY"/> (P1's feet),
		/// the whole body checked. A slot with no validated spot stays at its current position (already valid) and never
		/// keeps a stage or world spawn this search did not accept. A slot with neither is left out of the creation.
		/// Removing the anchor passes false. Remote players are not in this plan.
		/// </summary>
		public static SlotSpec[] ForCreation(EngineSession session, int originPxX, int originPxY, string why, bool gather = false, float feetPxX = 0f, float feetPxY = 0f)
		{
			Array.Fill(_portOfSlot, -1);
			Array.Fill(_kindOfSlot, -1);
			TerrasmashMatchPlan plan = LivePlan;
			// agent:fable-p2: Terrasmash creates the plan's local humans next to the local fighter. CPU ports are closed first.
			bool world = plan == null && (plan = WorldPlan) != null;
			if (plan == null)
			{
				if (_createdFor != null)
					Log($"[cpu] no extra fighters from this creation on ({why}): the match of the last plan is over");
				_createdFor = null;
				return null;
			}
			// Known limit: Terrasmash CPU ports are closed before the slots are built, and gather does not put them
			// back. Players on other clients are not in this plan either (AnchorGatherHost sends no packet).
			if (world)
				plan.ExcludeTerrasmashCpus();
			bool[] cpu = CpuOf(plan);
			int[] kinds = plan.CharKinds.ToArray();
			int local = CpuDummyRules.LocalPort(cpu, kinds, plan.Port0IsTerrarian);
			int[] slotOf = CpuDummyRules.SlotOfPort(cpu, kinds, local);
			int[] humanSlotOf = CpuDummyRules.HumanSlotOfPort(cpu, kinds, local);
			bool fresh = !ReferenceEquals(plan, _createdFor);
			bool atSpawnPoints = NextCreationAtSpawnPoints;   // br-rounds-results: a new round puts everybody back on the stage's spawn points
			NextCreationAtSpawnPoints = false;
			var pts = world ? null : MeleeModes.Points(out _);
			// Terrain (the anchor, no built stage): each column's own ground, then Melee's height. A built stage keeps its points.
			bool terrainGround = MeleeModes.AnchorActive && FinalDestinationWorld.Current == null;
			TerrasmashWorld arenaWorld = terrainGround ? new TerrasmashWorld() : null;
			var list = new List<SlotSpec>();
			AnchorGather.Spot[] gathered = null;
			int gatherTileX = 0;
			if (gather)
			{
				AnchorGatherHost.GatherPlan near = AnchorGatherHost.Plan(feetPxX, feetPxY, 3);
				gathered = near.Spots;
				gatherTileX = near.P1TileX;
			}
			int gatheredIndex = 0;
			for (int p = 0; p < CpuDummyRules.Ports; p++)
			{
				bool human = humanSlotOf[p] > 0;
				int s = human ? humanSlotOf[p] : slotOf[p];
				if (s <= 0)
					continue;
				_portOfSlot[s] = p;
				// br-rounds-results round 2 (review finding B) and round 3 (finding 1): a Boss Rush human that has lives left is never left out of a
				// re-creation (the run brings it back with a round; the "out" bit is a Stamina dummy's); a player with NO life left stays out, also
				// in a round's creation (atSpawnPoints only decides where the others start)
				bool bossRushHumanWithLives = human && TerrasmashSystem.Mode == TerrasmashMode.BossRush && global::MeleeTerraria.Common.BossRush.BossRushSystem.LivesOf(s) > 0;
				if (CpuDummyRules.LeavesOutOfStaminaCreation(world, fresh, OutSeen[s], MeleeModes.AnchorStamina, bossRushHumanWithLives, atSpawnPoints))
				{
					Log($"[cpu] {Name(p, kinds[p])} (engine slot {s}) is out of this Stamina match: not created again ({why})");
					continue;
				}
				SlotSpec old = session?.OtherSpec(s);
				float x = 0f, y = 0f, facing = 0f;
				string from = null;
				bool keep = !fresh && !atSpawnPoints && !global::MeleeTerraria.Common.UI.Results.ResultsSystem.SuddenDeathCreationPending && session?.Mesh != null && session.HasOther(s) && old != null && old.Dummy == !human && old.Human == human && old.CharKind == kinds[p];
				if (keep)
				{
					MtbFighterState st = session.OtherStates[s];
					facing = st.Facing < 0f ? -1f : 1f;
					// the creation puts a fighter facing * shift in front of its point (Popo: 5 u): ask for the place minus that
					(x, y) = CpuDummyRules.Reorigin(st.PosX - facing * session.OtherSpawnShift(s), st.PosY, session.Mesh.OriginPxX, session.Mesh.OriginPxY,
					                                originPxX, originPxY, MeleeUnits.ToPixels);
					from = "where it was";
					// Terrasmash: the local fighter respawned far away (the bed, the world spawn): the place is out of the new window.
					if (world && !(human && LocalCollisionWindows.IsUnion(session.Mesh) && float.IsFinite(x) && float.IsFinite(y))
					    && !CpuDummyRules.KeepsPlace(x, y, WorldKeepHalfWUnits, WorldKeepHalfHUnits))
						keep = false;
				}
				if (!keep && world)
				{
					var sp = CpuDummyRules.WorldSpawn(s, 0f, EngineDriver.SpawnLiftUnits);
					if (terrainGround)
					{
						float stageX = (originPxX + sp.X * MeleeUnits.ToPixels - MeleeModes.AnchorOriginPx.X) / MeleeUnits.ToPixels;
						var at = SpawnHeight.StageSpawn(false, (stageX, SpawnHeight.DropUnits), MeleeModes.AnchorOriginPx.X, MeleeModes.AnchorOriginPx.Y, arenaWorld);
						(x, y) = CpuDummyRules.StageToCreation(at.X, at.Y, MeleeModes.AnchorOriginPx.X, MeleeModes.AnchorOriginPx.Y, originPxX, originPxY, MeleeUnits.ToPixels);
						facing = sp.Facing;
					}
					else
						(x, y, facing) = (sp.X, sp.Y, sp.Facing);
					from = from == null ? "next to the local fighter" : "next to the local fighter again (its old place is out of the new collision window)";
				}
				else if (!keep)
				{
					var sp = CpuDummyRules.StageSpawn(pts, s);
					var at = SpawnHeight.StageSpawn(FinalDestinationWorld.Current != null, (sp.X, sp.Y), MeleeModes.AnchorOriginPx.X, MeleeModes.AnchorOriginPx.Y, arenaWorld);
					(x, y) = CpuDummyRules.StageToCreation(at.X, at.Y, MeleeModes.AnchorOriginPx.X, MeleeModes.AnchorOriginPx.Y, originPxX, originPxY, MeleeUnits.ToPixels);
					facing = sp.Facing;
					from = $"Final Destination's spawn point {s} ({at.X:0.#}, {at.Y:0.#})";
				}
				// Big Battlefield is plan.Stage, not the mode: STOCK / TIME / STAMINA stay on. Boss Rush is MapAnchor too, so !world is not the gate.
				int level = plan.Port0IsTerrarian && plan.TerrarianPvp ? 0 : CpuAiGate.LevelFor(plan.Mode, human, plan.CpuLevels[p], CpuNative.Available, plan.TerrasmashCpus);
				int brain = level;
				level = AutotestDirector.HumanBrain(p, human, level); // at-p3-director-autohuman
				if (level != brain)
					Log($"[cpu] {Name(p, kinds[p])} autotest brain level {level}");
				if (gathered != null && gatheredIndex < gathered.Length)
				{
					AnchorGather.Spot spot = gathered[gatheredIndex];
					gatheredIndex++;
					float sx = 0f, sy = 0f, sf = facing;
					if (spot.Found)
						(sx, sy, sf) = AnchorGatherHost.ToUnits(spot, gatherTileX, originPxX, originPxY);
					// The position the fighter already occupies, even when the keep path was refused. Not the stage spawn above.
					bool hasCurrent = false;
					float cx = 0f, cy = 0f, cf = facing;
					if (session?.Mesh != null && session.HasOther(s) && old != null)
					{
						MtbFighterState stNow = session.OtherStates[s];
						if (float.IsFinite(stNow.PosX) && float.IsFinite(stNow.PosY))
						{
							cf = stNow.Facing < 0f ? -1f : 1f;
							(cx, cy) = CpuDummyRules.Reorigin(stNow.PosX - cf * session.OtherSpawnShift(s), stNow.PosY, session.Mesh.OriginPxX, session.Mesh.OriginPxY,
								originPxX, originPxY, MeleeUnits.ToPixels);
							hasCurrent = float.IsFinite(cx) && float.IsFinite(cy);
						}
					}
					if (!AnchorGather.TryStand(spot.Found, sx, sy, sf, hasCurrent, cx, cy, cf, out float gx, out float gy, out float gf, out bool stayed))
					{
						Log($"[cpu] {Name(p, kinds[p])} (engine slot {s}) has no validated gather spot and no current position: not created ({why})");
						continue;
					}
					x = gx;
					y = gy;
					facing = gf;
					if (stayed)
						from = "where it already stood (no validated spot inside the blast zones)";
					else
					{
						from = "next to P1, on safe ground inside the blast zones";
						ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[modes] fast anchor gathered {Name(p, kinds[p])} to tile ({spot.X}, {spot.Y}), inside the blast zones");
					}
				}
				x = WorldBorder.InsideSides(x, originPxX, Main.maxTilesX);   // beside P1 at the edge of the world is inside its wall
				list.Add(new SlotSpec { Slot = s, CharKind = kinds[p], X = x, Y = y, Facing = facing, Dummy = !human, Human = human, Port = p, CpuLevel = level });
				_kindOfSlot[s] = kinds[p];
				Log($"[cpu] {Name(p, kinds[p])} ({(human ? $"local human on controller {plan.PadOf[p]}" : plan.Port0IsTerrarian && plan.TerrarianPvp ? $"Terrarian CPU level {plan.CpuLevels[p]}" : level > 0 ? $"CPU level {level}, Melee Versus AI" : $"CPU level {plan.CpuLevels[p]}, no AI: a dummy on a neutral pad")}) -> engine slot {s}, " +
				    $"{from}: ({x:0.##}, {y:0.##}) u, facing {(facing < 0 ? "left" : "right")} ({why}{(fresh ? ", new match" : "")})");
			}
			_createdFor = plan;
			return list.Count > 0 ? list.ToArray() : null;
		}

		/// <summary>The chat line of the character screen's hand-over for the CPU ports (English, visible).</summary>
		public static string HandOverNotice(string names, int count)
			=> CpuAiGate.HandOverNotice(names, count, EngineConfig.Enabled, EngineDriver.GaveUp, TerrasmashSystem.Mode, CpuNative.Available, TerrasmashSystem.Plan?.TerrasmashCpus == true);

		/// <summary>
		/// LAB ONLY (Common/Debug/LabScenario op "cpu"): what the character screen's Start plus the stage select's confirm do for an
		/// original mode, without the screens (the lab cannot drive them). The anchor goes where Final Destination's P1 spawn point
		/// (-60, 10) is the player's feet (StageSelectSystem's own placement, on the lab's floor instead of FD's tiles), then
		/// TerrasmashSystem.Begin with a plan whose P1 is the player's fighter and whose listed ports are CPUs, and the published match
		/// setup gets the CPU ports (HUD grey, costumes). The anchor asks for the new match's re-creation. JSON:
		/// {"op": "cpu", "mode": "stock" | "time" | "stamina", "cpus": [{"port": 1, "ckind": 2, "costume": 0}, ...]}.
		/// Returns the op log's extra fields.
		/// </summary>
		public static string LabStartMatch(Player p, System.Text.Json.JsonElement j)
		{
			string mode = j.TryGetProperty("mode", out var m) && m.ValueKind == System.Text.Json.JsonValueKind.String ? m.GetString() : "stock";
			var plan = new TerrasmashMatchPlan
			{
				Mode = mode == "stamina" ? TerrasmashMode.Stamina : mode == "time" ? TerrasmashMode.Time : TerrasmashMode.Stock,
			};
			plan.Kinds[0] = PortKind.Human;
			plan.CharKinds[0] = EngineDriver.WantedCharKind;
			var listed = new List<string>();
			if (j.TryGetProperty("cpus", out var arr) && arr.ValueKind == System.Text.Json.JsonValueKind.Array)
				foreach (var c in arr.EnumerateArray())
				{
					int port = c.TryGetProperty("port", out var pp) ? pp.GetInt32() : -1;
					int kind = c.TryGetProperty("ckind", out var kk) ? kk.GetInt32() : -1;
					if (port < 1 || port > 3 || !CpuDummyRules.Valid(kind))
						continue;
					plan.Kinds[port] = PortKind.Cpu;
					plan.CharKinds[port] = kind;
					plan.Costumes[port] = c.TryGetProperty("costume", out var cc) ? Math.Max(0, cc.GetInt32()) : 0;
					plan.CpuLevels[port] = 9;
					listed.Add(Name(port, kind));
				}
			IMeleeMatchSetup setup = MeleeMatchSetup.Current;
			for (int i = 1; i < CpuDummyRules.Ports && setup != null; i++)
				if (plan.Kinds[i] == PortKind.Cpu)
				{
					setup.SetPortKind(i, PortKind.Cpu);
					setup.SetFighter(i, plan.CharKinds[i], plan.Costumes[i]);
				}
			var (sx, sy) = CpuDummyRules.FdSpawnFallback[0];
			var feet = new Vector2(p.position.X + p.width * 0.5f, p.position.Y + p.height);
			var anchor = new Vector2(feet.X - sx * MeleeUnits.ToPixels, feet.Y);   // the feet on FD's P1 point; FD's deck on the lab's floor
			MeleeModes.PlaceAnchor(anchor);
			TerrasmashSystem.Begin(plan);   // after the anchor, as the stage select's confirm (STAMINA turns the anchor's stamina on)
			Log($"[cpu] lab: {TerrasmashModes.Name(plan.Mode)} match with CPU dummies {string.Join(", ", listed)}; anchor px ({anchor.X:0.#}, {anchor.Y:0.#})");
			return ",\"mode\":\"" + TerrasmashModes.Name(plan.Mode) + "\",\"cpus\":" + listed.Count +
			       ",\"anchor\":[" + anchor.X.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "," +
			       anchor.Y.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "]";
		}

		/// <summary>A new world forgets the last match.</summary>
		public static void Reset()
		{
			_createdFor = null;
			NextCreationAtSpawnPoints = false;
			Array.Clear(OutSeen, 0, OutSeen.Length);
			Array.Fill(_portOfSlot, -1);
			Array.Fill(_kindOfSlot, -1);
			LocalPads.Reset();
		}
	}

	/// <summary>
	/// The dummies' match: KOs and eliminations in the log, and the match end when every dummy is out (CpuDummyRules.Judge) through
	/// TerrasmashSystem.MatchOver (the GAME! notice, back to the spawn point, Final Destination and the anchor go, Terrasmash
	/// again). The local player's own last stock / HP stays the modes piece's (ModesPlayer), as before.
	/// </summary>
	public class CpuDummySystem : ModSystem
	{
		private static Action<Player, EngineSession> _afterStep;
		private static readonly CpuDummyRules.Referee _referee = new();
		private static TerrasmashMatchPlan _plan;
		private static bool _humanOutLogged;
		private static readonly int[] _lastStocks = { -1, -1, -1, -1 }, _lastState = { -1, -1, -1, -1 };
		private static readonly CpuDummyRules.SlotRead[] _reads = new CpuDummyRules.SlotRead[CpuDummyRules.Ports];

		/// <summary>The match end decided after the last step, waiting for the player's PostUpdate.</summary>
		internal static string PendingNotice, PendingWhy;

		/// <summary>
		/// agent:fable-p2: after the last step, a local HUMAN of slot 1..3 is still in the match (not eliminated), so the local
		/// player's own elimination does not end it (ModesSystem: Melee's FFA goes on; the referee ends it when one is left).
		/// </summary>
		public static bool HumansFighting { get; private set; }

		public override void PostSetupContent()
		{
			CpuDummies.Log = m => Mod.Logger.Info(m);
			// After ModesSystem.Load's MeleeModes.OnAfterStep (it reads slot 0 first).
			_afterStep = AfterStep;
			EngineDriver.AfterStep += _afterStep;
		}

		public override void Unload()
		{
			if (_afterStep != null)
				EngineDriver.AfterStep -= _afterStep;
			_afterStep = null;
			CpuDummies.Log = _ => { };
			CpuDummies.Reset();
		}

		public override void OnWorldLoad() => ResetAll();

		public override void OnWorldUnload() => ResetAll();

		private static void ResetAll()
		{
			CpuDummies.Reset();
			Forget();
			_plan = null;
		}

		/// <summary>
		/// br-rounds-results round 2 (review finding B): the Boss Rush brought this slot back (a new round, lives left): neither the referee nor
		/// the creation may keep treating it as out. AfterStep copies the referee's bit into <see cref="CpuDummies.OutSeen"/> every step, so both go.
		/// </summary>
		internal static void ForgetOut(int slot)
		{
			_referee.ClearOut(slot);
			if (slot > 0 && slot < CpuDummies.OutSeen.Length)
				CpuDummies.OutSeen[slot] = false;
		}

		private static void Forget()
		{
			_referee.Reset();
			Array.Clear(CpuDummies.OutSeen, 0, CpuDummies.OutSeen.Length);
			_humanOutLogged = false;
			HumansFighting = false;
			Array.Fill(_lastStocks, -1);
			Array.Fill(_lastState, -1);
			PendingNotice = PendingWhy = null;
		}

		/// <summary>A Sudden Death round keeps the plan but starts a fresh referee.</summary>
		internal static void ResetSuddenDeath() => Forget();

		private static void AfterStep(Player p, EngineSession s)
		{
			if (p == null || s == null || p.whoAmI != Main.myPlayer)
				return;
			TerrasmashMatchPlan plan = CpuDummies.LivePlan;
			if (plan == null || plan.Port0IsTerrarian || !MeleeModesNative.TryBind())
			{
				if (_lastState.Any(x => x >= 0) || PendingNotice != null || _plan != null)
					Forget();
				_plan = null;
				return;
			}
			if (!ReferenceEquals(_plan, plan))
			{
				Forget();   // a new match (another Start): nobody is out yet
				_plan = plan;
			}
			bool any = false;
			for (int i = 1; i < CpuDummyRules.Ports; i++)
			{
				_reads[i] = default;
				// agent:fable-p2: the local humans of slots 1..3 are participants of the same referee (Human marks them).
				if (s.IsPlanned(i) && MeleeModesNative.ReadSlotMatch(i, out var m) >= 0)
				{
					_reads[i] = Read(m);
					_reads[i].Human = s.IsHuman(i);
					Watch(i, m, s);
					any = true;
				}
				else if (CpuDummies.OutSeen[i])
				{
					// out, and left out of a Stamina re-creation (CpuDummies.ForCreation): it still counts, as out
					_reads[i] = new CpuDummyRules.SlotRead { Present = true, State = 3, Stamina = true };
					any = true;
				}
			}
			if (!any)
				return;
			// A held P1 is out of the engine but not out of the match: nothing is decided until he is back (a team without him
			// would read as beaten). Eliminations stay in the slots, so the next step after he returns sees them.
			if (s.LocalHeld)
				return;
			var human = new CpuDummyRules.SlotRead();
			if (MeleeModesNative.ReadSlotMatch(0, out var h) >= 0)
				human = Read(h);
			// boss-hits-debuffs-team: a Boss Rush in team battle (its default now) is one team against the bosses, never "Red team wins"
			// at frame 1 (the 2026-10-15 log wrote it every frame): its director referees the run, so this referee judges it without teams.
			bool refereeTeams = plan.Teams && TerrasmashModes.TeamsCanWin(plan.Mode);
			var verdict = _referee.Step(human, _reads, out string why, refereeTeams, TeamMatchSetup.TeamsOfSlots(plan), TeamMatchSetup.UsesNativeTime(plan));
			for (int i = 1; i < CpuDummyRules.Ports; i++)
				CpuDummies.OutSeen[i] = _referee.OutSeen(i);
			HumansFighting = _reads.Any(r => r.Present && r.Human && !r.Out);
			// br-rounds-results round 2: the boss rush's director referees its own run and CpuDummyPlayer drops this referee's verdicts there; with
			// the humans all on one team the team verdict came back every single step ("Red team wins": 45,000 log lines in 12 minutes in the
			// user's client.log of 23:13-23:25). The referee's bookkeeping above stays; the verdict and its log do not run in a boss rush.
			if (TerrasmashSystem.Mode == TerrasmashMode.BossRush)
				return;
			if (verdict == CpuDummyRules.Verdict.HumanOut)
			{
				if (!_humanOutLogged)
					CpuDummies.Log($"[cpu] match over: {why} (the modes piece ends it); {Standings(s, human)}");
				_humanOutLogged = true;
			}
			else if ((verdict == CpuDummyRules.Verdict.TeamOver || verdict == CpuDummyRules.Verdict.DummiesOut || verdict == CpuDummyRules.Verdict.EngineOver
			          || verdict == CpuDummyRules.Verdict.OneLeft) && PendingNotice == null)
			{
				int local = CpuDummyRules.LocalPort(CpuDummies.LivePlan.Kinds.Select(k => k == PortKind.Cpu).ToArray(), CpuDummies.LivePlan.CharKinds.ToArray(),
					CpuDummies.LivePlan.Port0IsTerrarian);
				int n = _reads.Count(r => r.Present);
				bool humansToo = _reads.Any(r => r.Present && r.Human);
				PendingNotice = $"GAME! P{Math.Max(0, local) + 1} wins: {(n == 1 ? (humansToo ? "the other player is" : "the CPU is") : humansToo ? "the others are" : "the CPUs are")} out.";
				if (verdict == CpuDummyRules.Verdict.TeamOver) PendingNotice = "GAME! " + why + ".";
				if (verdict == CpuDummyRules.Verdict.OneLeft || (verdict == CpuDummyRules.Verdict.EngineOver && human.Out))
				{
					// agent:fable-p2: the local player was out and the others fought on: the last one standing wins.
					int w = _referee.WinnerSlot;
					if (w < 0)
						for (int i = 1; i < CpuDummyRules.Ports && w < 0; i++)
							if (_reads[i].Present && !_reads[i].Out)
								w = i;
					PendingNotice = w > 0 && s.HasOther(w) ? $"GAME! {CpuDummies.Name(CpuDummies.PortOfSlot(w), s.OtherStates[w].CharKind)} wins." : "GAME! Everyone is out.";
				}
				PendingWhy = why;
				CpuDummies.Log($"[cpu] match over at engine frame {s.State.Frame}: {why}; {Standings(s, human)}");
			}
		}

		private static CpuDummyRules.SlotRead Read(in MeleeModesNative.MtbSlotMatch m) => new()
		{
			Present = true,
			State = m.PlayerState,
			Stocks = m.StocksLeft,
			Stamina = m.FlagsB2 != 0,
			StaminaDead = m.StaminaDead != 0,
			MatchOver = m.MatchOver != 0,
		};

		/// <summary>One log line per change of a dummy's stocks or state (KO, respawn platform, back in play, eliminated).</summary>
		private static void Watch(int slot, in MeleeModesNative.MtbSlotMatch m, EngineSession s)
		{
			if (m.StocksLeft != _lastStocks[slot] && _lastStocks[slot] >= 0)
				CpuDummies.Log($"[cpu] slot {slot} ({CpuDummies.Name(CpuDummies.PortOfSlot(slot), s.OtherStates[slot].CharKind)}): stocks {_lastStocks[slot]} -> {m.StocksLeft}");
			if (m.PlayerState != _lastState[slot] && _lastState[slot] >= 0)
				CpuDummies.Log($"[cpu] slot {slot}: {MeleeModesNative.DescribeState(_lastState[slot])} -> {MeleeModesNative.DescribeState(m.PlayerState)} " +
				               $"at ({s.OtherStates[slot].PosX:0.#}, {s.OtherStates[slot].PosY:0.#}) u, {(m.FlagsB2 != 0 ? $"{m.HpLeft} HP" : $"{m.DamageInt} %")}");
			_lastStocks[slot] = m.StocksLeft;
			_lastState[slot] = m.PlayerState;
		}

		private static string Standings(EngineSession s, in CpuDummyRules.SlotRead human)
		{
			var parts = new List<string> { $"slot 0 (local): {Describe(human)}" };
			for (int i = 1; i < CpuDummyRules.Ports; i++)
				if (_reads[i].Present)
					parts.Add($"slot {i} ({CpuDummies.Name(CpuDummies.PortOfSlot(i), s.OtherStates[i].CharKind)} {(_reads[i].Human ? "local human" : "CPU dummy")}): {Describe(_reads[i])}");
			return "standings: " + string.Join("; ", parts);
		}

		private static string Describe(in CpuDummyRules.SlotRead r)
			=> !r.Present ? "no read" : $"{MeleeModesNative.DescribeState(r.State)}, {r.Stocks} stock(s){(r.StaminaDead ? ", stamina KO" : "")}";
	}

	/// <summary>Ends the dummies' match in the player's PostUpdate (like ModesPlayer: never inside the engine step).</summary>
	public class CpuDummyPlayer : ModPlayer
	{
		public override void PostUpdate()
		{
			if (Player.whoAmI != Main.myPlayer || CpuDummySystem.PendingNotice == null)
				return;
			string notice = CpuDummySystem.PendingNotice, why = CpuDummySystem.PendingWhy;
			CpuDummySystem.PendingNotice = CpuDummySystem.PendingWhy = null;
			// Already over (the clock, the local player's last stock this same frame: the modes piece ends that one).
			// g16: the boss rush's director referees its own run (lives and respawns): this referee's verdicts do not end it.
			if (TerrasmashModes.Arena(TerrasmashSystem.Mode) != ArenaKind.MapAnchor || TerrasmashSystem.Mode == TerrasmashMode.BossRush
			    || (MeleeModes.JustEliminated && TerrasmashSystem.Plan?.Teams != true) || Player.dead)
				return;
			TerrasmashSystem.MatchOver(Player, notice, why);
		}
	}
}
