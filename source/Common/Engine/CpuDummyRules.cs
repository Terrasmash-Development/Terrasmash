// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// The rules of the CPU dummies (docs/TERRASMASH_MODES.md, "CPU de entrenamiento"; user decision D-user-cpu-dummy): until the
	/// real Melee CPU AI exists, a CPU chosen on the character screen in an original mode (STOCK, TIME, STAMINA) is created as a
	/// DUMMY of its fighter: a real engine fighter in its own slot, fed a neutral pad every frame (it stands still), that takes
	/// hits, knockback, hitstun, KOs and the respawn exactly as Melee's engine does them, counts stocks / HP, and can end the match.
	///
	/// What Melee's CPU level would mean here: nothing. The level only drives Melee's CPU AI (ftCo_0A01.c, the CPU input) and the
	/// slot type CPU only changes the colour index (gm_80160854: grey shields, name tag, results) and a few "human only" checks
	/// (pause, rumble, unlock tallies); the engine creates every slot as a human on its own pad port (mtb_set_slot), so a dummy is a
	/// human slot whose controller is never touched. The level stays in the plan for the day the AI exists.
	///
	/// THIS FILE IS TERRARIA-FREE (the synthetic host compiles it as-is): which engine slot each CPU port gets, where a dummy
	/// starts (Final Destination's spawn point of its slot, Melee's facing rule), and the match-end rule (Melee's
	/// gm_GetFFAOutcome for stocks, the engine's terminate_match for stamina).
	/// </summary>
	public static class CpuDummyRules
	{
		public const int Ports = 4;

		/// <summary>
		/// A Stamina re-creation leaves out a slot the referee saw out (mtb_set_slot_carry cannot carry a blast-zone elimination there: the
		/// game would respawn the "dead" fighter). br-rounds-results round 3 (review finding 1): the one exception is a Boss Rush human with
		/// lives left (the run brings it back); a new round does NOT bring back anybody else: a player with no life left stays out whether or
		/// not the creation puts everybody on the spawn points (<paramref name="roundCreation"/> is passed on purpose and does not matter).
		/// </summary>
		public static bool LeavesOutOfStaminaCreation(bool world, bool freshMatch, bool outSeen, bool anchorStamina, bool bossRushHumanWithLives, bool roundCreation)
			=> !world && !freshMatch && outSeen && anchorStamina && !bossRushHumanWithLives;

		/// <summary>Final Destination's spawn joints 0..3, Melee units, stage origin. The same array
		/// <see cref="FinalDestinationShape.SpawnUnits"/> reads from the user's GrNLa.dat. Zeros when that file is missing.</summary>
		public static (float X, float Y)[] FdSpawnFallback => FinalDestinationShape.SpawnUnits;

		/// <summary>
		/// Stamina rules: frames the host waits for the engine's terminate_match (mtb_read_slot_match.match_over) after every dummy
		/// is out before it ends the match itself. Melee's Stamina end (fn_801B9850, MTB_END_RETAIL) comes 101 procs after the
		/// second-to-last fighter falls; this is only the safety for a DLL that never sets it.
		/// </summary>
		public const int StaminaEndFallbackFrames = 180;

		/// <summary>
		/// The port whose fighter is the LOCAL one (engine slot 0): port 0 when it is a human with a fighter, else the first human with
		/// a fighter (CssSystem.HandOver's rule); -1 when no human has one (then nothing is created: the screen refuses that start).
		/// </summary>
		public static int LocalPort(bool[] cpu, int[] charKinds, bool port0HoldsTheMatch = false)
		{
			if (cpu == null || charKinds == null || cpu.Length < Ports || charKinds.Length < Ports)
				return -1;
			// A Terrarian P1 has no CharacterKind. The flag keeps port 0 as the local slot so P2 is not promoted into it.
			if (!cpu[0] && port0HoldsTheMatch) // tp1-slot
				return 0;
			if (!cpu[0] && Valid(charKinds[0]))
				return 0;
			for (int p = 1; p < Ports; p++)
				if (!cpu[p] && Valid(charKinds[p]))
					return p;
			return -1;
		}

		/// <summary>
		/// The engine slot of every CPU port with a fighter (-1 for the others). The engine slot is the Melee port (its pad port and
		/// its HUD / colour / costume index), except that slot 0 is always the local human (EngineSession: the player is slot 0), so a
		/// CPU on port 0 takes the local human's own port number.
		/// </summary>
		public static int[] SlotOfPort(bool[] cpu, int[] charKinds, int localPort)
		{
			var slot = new[] { -1, -1, -1, -1 };
			if ((uint)localPort >= Ports || cpu == null || charKinds == null || cpu.Length < Ports || charKinds.Length < Ports)
				return slot;
			for (int p = 0; p < Ports; p++)
			{
				if (!cpu[p] || !Valid(charKinds[p]))
					continue;
				slot[p] = p == 0 ? localPort : p;
			}
			return slot;
		}

		/// <summary>The port of each engine slot (the inverse of <see cref="SlotOfPort"/>; slot 0 = the local port).</summary>
		public static int[] PortOfSlot(int[] slotOfPort, int localPort)
		{
			var port = new[] { (uint)localPort < Ports ? localPort : -1, -1, -1, -1 };
			if (slotOfPort == null || slotOfPort.Length < Ports) return port;
			for (int p = 0; p < Ports; p++)
				if (slotOfPort[p] > 0 && slotOfPort[p] < Ports)
					port[slotOfPort[p]] = p;
			return port;
		}

		/// <summary>
		/// agent:fable-p2 (local multiplayer): the engine slot of every HUMAN port with a fighter other than the local one (-1 for the
		/// others): its own port number, which never collides with <see cref="SlotOfPort"/>'s CPU slots (a CPU on port 0 takes the
		/// local port's number, and the local port is never a human port here). With no local port nothing is created.
		/// </summary>
		public static int[] HumanSlotOfPort(bool[] cpu, int[] charKinds, int localPort)
		{
			var slot = new[] { -1, -1, -1, -1 };
			if ((uint)localPort >= Ports || cpu == null || charKinds == null || cpu.Length < Ports || charKinds.Length < Ports)
				return slot;
			for (int p = 1; p < Ports; p++)
				if (p != localPort && !cpu[p] && Valid(charKinds[p]))
					slot[p] = p;
			return slot;
		}

		/// <summary>
		/// Whether engine slot <paramref name="slot"/> takes part in a run of lives (Boss Rush), so it regains lives and plays the next
		/// round: the local fighter (slot 0), and every slot the run's plan gives a local human, whether or not the engine holds its
		/// fighter now (a partner with no life left is not created again). <paramref name="liveHuman"/> is the session's own answer;
		/// <paramref name="cpu"/> and <paramref name="charKinds"/> are the plan's ports (null: no plan).
		/// </summary>
		public static bool HumanInRun(int slot, bool liveHuman, bool[] cpu, int[] charKinds, bool port0IsTerrarian)
		{
			if ((uint)slot >= Ports)
				return false;
			if (slot == 0 || liveHuman)
				return true;
			if (cpu == null || charKinds == null)
				return false;
			int[] humans = HumanSlotOfPort(cpu, charKinds, LocalPort(cpu, charKinds, port0IsTerrarian));
			return Array.IndexOf(humans, slot) >= 0;
		}

		/// <summary>
		/// Terrasmash (no arena points): where a local human of slot 1..3 stands at a creation, in the creation's units, next to the
		/// local fighter (whose feet are the collision origin: x 0, y the spawn lift): P2 8 u to the right, P3 8 u to the left, P4 16 u
		/// to the right, facing the local fighter. Final Destination's points are for the original modes (<see cref="StageSpawn"/>).
		/// </summary>
		public static (float X, float Y, float Facing) WorldSpawn(int slot, float localX, float localY)
		{
			float dx = slot switch { 1 => 8f, 2 => -8f, _ => 16f };
			return (localX + dx, localY, dx > 0f ? -1f : 1f);
		}

		/// <summary>
		/// Terrasmash: a re-creation keeps a human of slot 1..3 where it was only while that place is still inside the new collision
		/// window (<paramref name="halfW"/> / <paramref name="halfH"/> units around the local fighter, minus a margin); after the local
		/// fighter's respawn far away (the bed, the world spawn) the others are placed next to it again, or they would be out of the
		/// engine's collision and fall for ever.
		/// </summary>
		public static bool KeepsPlace(float x, float y, float halfW, float halfH)
			=> float.IsFinite(x) && float.IsFinite(y) && MathF.Abs(x) <= halfW && MathF.Abs(y) <= halfH;

		public static string TeamName(int team) => team switch { 0 => "Red", 1 => "Blue", 2 => "Green", _ => "Unknown" };
        public static int AliveTeams(SlotRead[] slots, int[] teamOfSlot, out int winner)
        {
            int mask = 0; winner = -1;
            for (int i = 0; i < Ports && i < slots.Length; i++)
                if (slots[i].Present && !slots[i].Out)
                    mask |= 1 << Math.Clamp(teamOfSlot[i], 0, 2);
            int n = 0;
            for (int t = 0; t < 3; t++) if ((mask & (1 << t)) != 0) { n++; winner = t; }
            return n;
        }

        public static bool Valid(int charKind) => charKind >= 0 && charKind <= 25;

		/// <summary>
		/// Where the dummy of engine slot <paramref name="slot"/> starts, in Final Destination's own units (stage origin): the stage's
		/// spawn joint of that slot (gmvs.c fn_8016E2BC: player i at Stage_80224E64's point i), facing by the same loop's rule for
		/// several players (spawn x &gt;= 0 faces left). <paramref name="points"/> are the user's GrNLa.dat general points (ids 0..3).
		/// </summary>
		public static (float X, float Y, float Facing) StageSpawn(MeleeModesNative.MtbStagePoint[] points, int slot)
		{
			slot = Math.Clamp(slot, 0, Ports - 1);
			(float X, float Y) at = FdSpawnFallback[slot];
			if (points != null)
				foreach (var q in points)
					if (q.Id == slot && float.IsFinite(q.X) && float.IsFinite(q.Y))
					{
						at = (q.X, q.Y);
						break;
					}
			return (at.X, at.Y, at.X >= 0f ? -1f : 1f);
		}

		/// <summary>Final Destination units (FD's (0, 0) on the anchor, world pixels) -> the creation's units (its collision origin).</summary>
		public static (float X, float Y) StageToCreation(float sx, float sy, float anchorPxX, float anchorPxY, int originPxX, int originPxY, float pxPerUnit)
			=> ((anchorPxX + sx * pxPerUnit - originPxX) / pxPerUnit, (originPxY - (anchorPxY - sy * pxPerUnit)) / pxPerUnit);

		/// <summary>A position in one creation's units -> another's (both origins in world pixels): a re-creation keeps the place.</summary>
		public static (float X, float Y) Reorigin(float ux, float uy, int fromOriginPxX, int fromOriginPxY, int toOriginPxX, int toOriginPxY, float pxPerUnit)
			=> (ux + (fromOriginPxX - toOriginPxX) / pxPerUnit, uy + (toOriginPxY - fromOriginPxY) / pxPerUnit);

		// ---------------------------------------------------------------- the match end

		/// <summary>One slot's match numbers after a step (mtb_read_slot_match), as the referee needs them.</summary>
		public struct SlotRead
		{
			public bool Present;
			/// <summary>MTB_PS_*: 0 alive, 1 dead (coming back), 2 respawn platform, 3 eliminated.</summary>
			public int State;
			public int Stocks;
			public bool Stamina;
			public bool StaminaDead;
			public bool MatchOver;
			/// <summary>agent:fable-p2: a local HUMAN player of slot 1..3 (its own controller), not a CPU dummy.</summary>
			public bool Human;

			public bool Out => Present && State == 3;
		}

		public enum Verdict
		{
			/// <summary>The match goes on.</summary>
			Playing,
			/// <summary>The local human is out and no other human fights on (Common/Modes ModesPlayer already ends the match: "GAME! No stocks left." / "Out of HP.").</summary>
			HumanOut,
			/// <summary>Every other fighter (dummy or local human) is out and the local human is not: the local human wins.</summary>
			DummiesOut,
			/// <summary>The engine ended the match itself (terminate_match: Stamina's fn_801B9850 with two or more fighters).</summary>
			EngineOver,
			TeamOver,
			/// <summary>agent:fable-p2: the local human is out and one other fighter is left (Melee's FFA end): Referee.WinnerSlot wins.</summary>
			OneLeft,
		}

		/// <summary>
		/// The match-end rule with dummies. Stocks (match_kind 1, Smash rules): Melee's gm_GetFFAOutcome, polled every frame by the VS
		/// scene: the match is over on the frame the participants with 0 stocks are all but one (the engine does not run that scene
		/// proc, so the host does it: probe P1, a 2-slot stock match never sets match_over). Stamina: the engine's own end
		/// (terminate_match, 101 procs after the second-to-last fighter falls), with <see cref="StaminaEndFallbackFrames"/> as the
		/// safety. The local human out is <see cref="Verdict.HumanOut"/> in both: the modes piece ends that match (dummies cannot fight
		/// each other, so the match would never end). <paramref name="framesAllOut"/>: frames since every dummy was out (0 = not yet).
		/// </summary>
		public static Verdict Judge(in SlotRead human, SlotRead[] dummies, int framesAllOut, out string why)
			=> Judge(human, dummies, framesAllOut, 0, out why, out _);

		/// <summary>
		/// <see cref="Judge(in SlotRead, SlotRead[], int, out string)"/> plus the local-multiplayer rule (agent:fable-p2): the local
		/// human out while another HUMAN of slots 1..3 fights on is not the end (Melee's FFA goes on without the eliminated player,
		/// gm_GetFFAOutcome); the match is over when one fighter is left (<see cref="Verdict.OneLeft"/>, <paramref name="winnerSlot"/>
		/// its slot; -1 when all fell at once), stamina through the engine's own end or <see cref="StaminaEndFallbackFrames"/>
		/// after it (<paramref name="framesOneLeft"/>). With dummies only, nothing changes: dummies cannot fight each other.
		/// </summary>
		public static Verdict Judge(in SlotRead human, SlotRead[] others, int framesAllOut, int framesOneLeft, out string why, out int winnerSlot)
		{
			why = null;
			winnerSlot = -1;
			int present = 0, outCount = 0, humansAlive = 0, lastAlive = -1;
			bool stamina = human.Stamina, over = human.MatchOver;
			if (others != null)
				for (int i = 0; i < others.Length; i++)
				{
					SlotRead d = others[i];
					if (!d.Present)
						continue;
					present++;
					outCount += d.Out ? 1 : 0;
					if (!d.Out)
					{
						lastAlive = i;
						humansAlive += d.Human ? 1 : 0;
					}
					stamina |= d.Stamina;
					over |= d.MatchOver;
				}
			if (present == 0)
				return Verdict.Playing;
			if (human.Out && humansAlive == 0)
			{
				why = stamina ? "the human is out of HP" : "the human has no stocks left";
				return Verdict.HumanOut;
			}
			if (over)
			{
				why = "the engine ended the match (terminate_match)";
				return Verdict.EngineOver;
			}
			if (human.Out)
			{
				// Local multiplayer: the local player is out, other humans fight on until one fighter is left.
				int alive = present - outCount;
				if (alive >= 2)
					return Verdict.Playing;
				if (!stamina || framesOneLeft >= StaminaEndFallbackFrames)
				{
					winnerSlot = alive == 1 ? lastAlive : -1;
					why = alive == 1 ? $"one fighter left (engine slot {winnerSlot})" : "every fighter is out";
					if (stamina)
						why += $"; the engine did not end the match in {StaminaEndFallbackFrames} frames";
					return Verdict.OneLeft;
				}
				return Verdict.Playing;
			}
			if (outCount < present)
				return Verdict.Playing;
			if (!stamina)
			{
				why = present == 1 ? (humansAlive == 0 && others != null && IsHumanOnly(others) ? "the other player has no stocks left" : "the CPU has no stocks left")
					: "the other fighters have no stocks left";
				return Verdict.DummiesOut;
			}
			if (framesAllOut >= StaminaEndFallbackFrames)
			{
				why = $"every other fighter is out and the engine did not end the match in {StaminaEndFallbackFrames} frames";
				return Verdict.DummiesOut;
			}
			return Verdict.Playing;
		}

		private static bool IsHumanOnly(SlotRead[] others)
		{
			foreach (SlotRead d in others)
				if (d.Present && !d.Human)
					return false;
			return true;
		}

		/// <summary>
		/// The referee across the steps of one match: the frames since every dummy was out, and the dummies already seen out. An
		/// eliminated player never comes back in Melee, but a re-creation in Stamina cannot carry a blast-zone elimination exactly
		/// (mtb_set_slot_carry ignores the stocks outside a stock match, so the slot reads "dead" with 1 stock afterwards, asleep
		/// for good): once out, a dummy stays out here. <see cref="Reset"/> at every new match.
		/// </summary>
		public sealed class Referee
		{
			private readonly bool[] _outSeen = new bool[Ports];

			public int AllOutFrames { get; private set; }
			public int TeamEndFrames { get; private set; }

			/// <summary>agent:fable-p2: frames since the local human was out with at most one other fighter alive (0 = not so).</summary>
			public int OneLeftFrames { get; private set; }

			/// <summary>agent:fable-p2: the engine slot that won a <see cref="Verdict.OneLeft"/> verdict (-1 = nobody).</summary>
			public int WinnerSlot { get; private set; } = -1;

			public bool OutSeen(int slot) => slot > 0 && slot < Ports && _outSeen[slot];

			/// <summary>br-rounds-results round 2: this slot plays again (the Boss Rush brought it back with its lives): the referee forgets it was out.</summary>
			public void ClearOut(int slot)
			{
				if (slot > 0 && slot < Ports)
					_outSeen[slot] = false;
			}

			public void Reset()
			{
				Array.Clear(_outSeen, 0, _outSeen.Length);
				AllOutFrames = TeamEndFrames = OneLeftFrames = 0;
				WinnerSlot = -1;
			}

			/// <summary>One step: <paramref name="dummies"/> (by engine slot, [0] unused) is updated with the sticky "out".</summary>
			public Verdict Step(in SlotRead human, SlotRead[] dummies, out string why, bool teams = false, int[] teamOfSlot = null, bool time = false)
			{
				bool any = false, all = true;
				int othersAlive = 0;
				for (int i = 1; i < Ports && dummies != null && i < dummies.Length; i++)
				{
					if (!dummies[i].Present)
						continue;
					any = true;
					if (dummies[i].Out)
						_outSeen[i] = true;
					else if (_outSeen[i])
						dummies[i].State = 3;
					all &= dummies[i].Out;
					othersAlive += dummies[i].Out ? 0 : 1;
				}
				AllOutFrames = any && all ? AllOutFrames + 1 : 0;
				OneLeftFrames = any && human.Out && othersAlive <= 1 ? OneLeftFrames + 1 : 0;
				if (time) { why = null; return Verdict.Playing; }
                if (teams)
                {
                    var slots = new SlotRead[Ports]; slots[0] = human;
                    for (int i = 1; dummies != null && i < Ports && i < dummies.Length; i++) slots[i] = dummies[i];
                    int alive = AliveTeams(slots, teamOfSlot, out int winner);
                    TeamEndFrames = alive <= 1 ? TeamEndFrames + 1 : 0;
                    bool stamina = false, over = false;
                    foreach (var r in slots) { stamina |= r.Stamina; over |= r.MatchOver; }
                    if (alive <= 1 && (!stamina || over || TeamEndFrames >= StaminaEndFallbackFrames))
                    {
                        why = winner < 0 ? "all teams are out" : TeamName(winner) + " team wins";
                        return Verdict.TeamOver;
                    }
                    why = null; return Verdict.Playing;
                }
                Verdict v = Judge(human, dummies, AllOutFrames, OneLeftFrames, out why, out int lastSlot);
                WinnerSlot = v == Verdict.OneLeft ? lastSlot : -1;
                return v;
			}
		}
	}
}
