// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>What the engine held before a Terrarian start: what a creation that fails must give back (EngineDriver).</summary>
	public enum TerrarianStartBefore
	{
		/// <summary>P1 played a Melee fighter (or had not created one yet).</summary>
		Fighter,
		/// <summary>The engine had given up in this world: the C# fighter played.</summary>
		GaveUp,
		/// <summary>P1 was the Terrarian with no engine fighter.</summary>
		TerrarianAlone,
		/// <summary>P1 was the Terrarian next to engine partners (slot 0 detached).</summary>
		TerrarianWithPartners,
	}

	/// <summary>What a creation of the partners did.</summary>
	public enum PartnerCreation
	{
		/// <summary>The partners and slot 0's stand-in exist.</summary>
		Created,
		/// <summary>It stopped before the engine was touched (no collision for the place, no partner to create): nothing changed.</summary>
		NotStarted,
		/// <summary>The engine was initialised again and the creation failed: the fighters it held before are gone.</summary>
		Failed,
	}

	public enum TerrarianStartOutcome
	{
		/// <summary>Published: P1 is the Terrarian, the partners (if any) exist, the countdown follows.</summary>
		Started,
		/// <summary>Refused before anything changed.</summary>
		Refused,
		/// <summary>The creation began and failed: its plan was not published and the previous state was given back (or, if a rebuild was partial, the previous plan without who did not come back).</summary>
		Failed,
	}

	/// <summary>The host of the transaction: the engine, the world and the publication. CssSystem's adapter in the game, a fake in the tests.</summary>
	public interface ITerrarianStartHost
	{
		/// <summary>Null when the local player can start (in the world, alive); else why not (client.log).</summary>
		string PlayerProblem();

		/// <summary>An arena is up: an original mode's match with its anchor (and maybe Final Destination or a Boss Rush), or key G's anchor.</summary>
		bool ArenaLive { get; }

		/// <summary>What the engine holds now (read before anything else runs).</summary>
		TerrarianStartBefore Before { get; }

		/// <summary>
		/// Null when the engine can create the partners now; else the screen's notice and the detail. May load the DLL and start a
		/// session (a fresh process); a refusal leaves the engine as it was.
		/// </summary>
		string PrepareEngine(out string detail);

		/// <summary>Creates the plan's partners with a stand-in in slot 0, the plan staged (not published); the detail when it did not.</summary>
		PartnerCreation CreatePartners(TerrasmashMatchPlan plan, out string detail);

		/// <summary>The planned partners the creation does not hold (bit = engine slot), 0 when all are there.</summary>
		int MissingPartners(TerrasmashMatchPlan plan);

		/// <summary>Takes slot 0's stand-in out (mtb_replace_slot(0, -1)). False when the DLL refuses.</summary>
		bool DetachLocal();

		/// <summary>
		/// After a creation that did not go through: what the attempt changed goes and <paramref name="before"/> comes back. With
		/// <paramref name="touched"/> false the engine was not touched (only what the prepare did is undone, e.g. a give-up taken back).
		/// Says what happened.
		/// </summary>
		string DropFailedCreation(TerrarianStartBefore before, string why, bool touched);

		/// <summary>Publishes the start: the plan, P1 as the Terrarian, the match setup, the screen's last plan. Cannot fail.</summary>
		void Publish(TerrasmashMatchPlan plan, bool partners);
	}

	/// <summary>
	/// The engine's side of giving the match that was up back after a Terrarian start failed (EngineDriver in the game, a fake engine
	/// in the tests). One DLL holds one match: a creation re-initialises it, so the fighters it held cannot be kept alive next to an
	/// attempt. They are REBUILT exactly as a resync rebuilds them: the same fighters and partners, where they were, with their lives
	/// (stocks, damage or HP, KO state: MatchLife's carry); what no re-creation keeps (an action in progress, speed, items) is lost.
	/// </summary>
	public interface ITerrarianUndoHost
	{
		/// <summary>The engine held fighters before the Start (P1's fighter, or partners next to the Terrarian).</summary>
		bool HadFighters { get; }

		/// <summary>The half-made session goes (the stand-in in slot 0 and the partners the attempt created).</summary>
		void DropAttempt();

		/// <summary>What the C# side knew before the Start comes back: the fighters' specs, places and states, their lives (the next
		/// creation is not a new match) and the creation record of the plan that was up.</summary>
		void PutBackBefore();

		/// <summary>
		/// P1's fighter and the published plan's partners created again where they were, with their lives. -1: the engine failed (it gave
		/// up). Else the engine slots 1..3 of the match that was up that did NOT come back as the same participant (bits; 0 = all of them:
		/// <see cref="TerrarianStart.MissingAfterRebuild"/>): EngineSession.Spawn accepts a creation with a slot refused, so it is checked.
		/// </summary>
		int RebuildFighterMatch();

		/// <summary>
		/// The published plan's partners created again next to the Terrarian where they were, with their lives, slot 0 out. -1: failed
		/// (nothing came back, or slot 0 could not be taken out). Else the slots that did not come back (bits; 0 = all of them).
		/// </summary>
		int RebuildPartners();

		/// <summary>
		/// The published plan becomes the same plan without the participants of these engine slots (a partial rebuild), so the plan names
		/// exactly the fighters that exist.
		/// </summary>
		void PublishWithout(int missingSlots);

		void GiveUpAgain(string why);

		/// <summary>No engine session any more.</summary>
		void ReleaseEngine();

		/// <summary>The published plan becomes the same plan without partners (P1 the Terrarian alone), so plan and engine agree.</summary>
		void PublishTerrarianAlone();
	}

	/// <summary>One engine slot 1..3 as a rebuild must give it back: the participant it held (Astra review 4, R4-3).</summary>
	public readonly struct SlotView
	{
		public readonly bool Live, Human, Dummy;
		public readonly int Kind, Port;

		public SlotView(bool live, int kind, bool human, bool dummy, int port)
		{
			Live = live;
			Kind = kind;
			Human = human;
			Dummy = dummy;
			Port = port;
		}

		public bool SameParticipant(in SlotView o) => Live && o.Live && Kind == o.Kind && Human == o.Human && Dummy == o.Dummy && Port == o.Port;
	}

	/// <summary>
	/// terrarian-p1, the character screen's Start with P1 on the Terrarian (DISENO_TERRARIANO_PVP_ASTRA "Confirmar el inicio aplica una
	/// sola transaccion"; Astra reviews 1 and 2, transaction findings). Terraria-free, so the order is tested with a fake host.
	///
	/// The order is the guarantee: everything that can be checked is checked before anything changes; the partners are created
	/// BEFORE anything is published (the plan is only staged for that creation); a planned partner that is not there or a slot 0 that
	/// does not leave is a failure; only a complete creation is published. So:
	///  - nothing is published (plan, mode, match setup, the saved selection, the screen's last plan, the countdown) unless the start
	///    goes through;
	///  - the match that was up is never ended for a start that then fails: with partners, a start is refused while an arena is up
	///    (its creation needs the anchor gone, and ending the arena first cannot be undone: Final Destination, a Boss Rush run);
	///  - a failure after the creation began (the DLL re-initialises, so the previous engine fighters are gone whatever is done) gives
	///    the previous state back from the plan that was never replaced (<see cref="ITerrarianStartHost.DropFailedCreation"/>).
	/// Every Start is a new match: the partners are always created again (a fresh life), never reused from an earlier Start, so a
	/// door closed since then is not left in the engine and the new stage, teams, colours and rules always apply.
	/// Alone (no partner) there is no engine step at all: the start is published and the engine session is released.
	/// </summary>
	public static class TerrarianStart
	{
		public const string NoticePlayer = "P1 MUST BE IN THE WORLD AND ALIVE TO START";
		public const string NoticeArena = "END THE ARENA FIGHT FIRST";
		public const string NoticeEngineOff = "TURN ON THE MELEE ENGINE FOR THE PARTNERS";
		public const string NoticeEngineStart = "THE MELEE ENGINE COULD NOT START";
		public const string NoticeNoDetach = "THIS ENGINE DLL CANNOT HOST THE PARTNERS";
		public const string NoticeFailed = "THE PARTNERS COULD NOT BE CREATED";

		/// <summary>The plan's P1 is the Terrarian (a sanitized plan: CssStart.PlanOf, TerrasmashMatchPlan.SanitizeTerrarian).</summary>
		public static bool IsHost(TerrasmashMatchPlan plan)
			=> plan != null && plan.Kinds[0] == PortKind.Human && plan.Role[0] == MatchParticipant.Terrarian;

		/// <summary>
		/// The engine slot of every partner by port (-1 for none): the plan's P2-P4 humans with a fighter, each in its own port's slot.
		/// P1 keeps engine slot 0 (CpuDummyRules.LocalPort with the Terrarian), so P2 is never moved into the slot that reads P1's input.
		/// </summary>
		public static int[] PartnerSlots(TerrasmashMatchPlan plan)
		{
			var none = new[] { -1, -1, -1, -1 };
			if (plan == null)
				return none;
			var cpu = new bool[CpuDummyRules.Ports];
			var kinds = new int[CpuDummyRules.Ports];
			for (int i = 0; i < CpuDummyRules.Ports; i++)
			{
				cpu[i] = plan.Kinds[i] == PortKind.Cpu;
				kinds[i] = plan.Kinds[i] == PortKind.Closed ? -1 : plan.CharKinds[i];
			}
			int local = CpuDummyRules.LocalPort(cpu, kinds, plan.Port0IsTerrarian);
			if (local < 0) return none;
			var slots = CpuDummyRules.HumanSlotOfPort(cpu, kinds, local);
			if (plan.Port0IsTerrarian && plan.TerrarianPvp)
			{
				var bots = CpuDummyRules.SlotOfPort(cpu, kinds, local);
				for (int i = 1; i < slots.Length; i++)
					if (bots[i] > 0) slots[i] = bots[i];
			}
			return slots;
		}

		public static bool HasPartners(TerrasmashMatchPlan plan)
		{
			foreach (int slot in PartnerSlots(plan))
				if (slot > 0)
					return true;
			return false;
		}

		/// <summary>
		/// The plan the Terrarian plays alone: <paramref name="plan"/> with every partner's door closed (no fighter, no controller). What
		/// is published when the partners of the match that was up cannot be rebuilt, so the plan never lists partners that do not exist.
		/// </summary>
		public static TerrasmashMatchPlan AlonePlan(TerrasmashMatchPlan plan) => PlanWithout(plan, 0b1110);

		/// <summary>
		/// A copy of <paramref name="plan"/> with the ports of <paramref name="portMask"/> closed (no fighter, no controller). Everything
		/// else is kept, the controllers confirmed at the Start included (PadOf: the Terrarian's own one, TerrarianPads.ConfirmedP1Pad).
		/// </summary>
		public static TerrasmashMatchPlan PlanWithout(TerrasmashMatchPlan plan, int portMask)
		{
			TerrasmashMatchPlan copy = plan == null ? null : TerrasmashMatchPlan.FromFields(plan.ToFields());
			if (copy == null)
				return null;
			copy.DirectInput = plan.DirectInput;
			Array.Copy(plan.PadOf, copy.PadOf, TerrasmashMatchPlan.PortCount);
			for (int i = 0; i < TerrasmashMatchPlan.PortCount; i++)
			{
				if ((portMask & (1 << i)) == 0)
					continue;
				copy.Kinds[i] = PortKind.Closed;
				copy.Role[i] = MatchParticipant.None;
				copy.Cells[i] = copy.CharKinds[i] = copy.PadOf[i] = -1;
			}
			return copy;
		}

		/// <summary>
		/// The engine slots 1..3 that held a participant before (<paramref name="before"/>) and do not hold the same one after the rebuild
		/// (<paramref name="after"/>: same fighter, human or CPU, port), as bits. 0: everybody is back.
		/// </summary>
		public static int MissingAfterRebuild(SlotView[] before, SlotView[] after)
		{
			int missing = 0;
			for (int slot = 1; before != null && slot < before.Length && slot < 4; slot++)
			{
				if (!before[slot].Live)
					continue;
				if (after == null || slot >= after.Length || !before[slot].SameParticipant(after[slot])) // tp1-same-participant
					missing |= 1 << slot;
			}
			return missing;
		}

		/// <summary>The slots of a mask, for the log: "slots 1, 3".</summary>
		public static string Slots(int mask)
		{
			var list = new System.Collections.Generic.List<string>();
			for (int s = 0; s < 4; s++)
				if ((mask & (1 << s)) != 0)
					list.Add(s.ToString());
			return (list.Count == 1 ? "slot " : "slots ") + string.Join(", ", list);
		}

		/// <summary>
		/// Gives the state from before a failed Terrarian start back (Astra review 3, H3). <paramref name="touched"/> false: the creation
		/// stopped before the engine (only a give-up the prepare took back is given up again). Touched: the attempt goes, then
		///  - P1 a fighter: the fighter and the plan's partners are rebuilt where they were with their lives (nothing before: nothing to do,
		///    the next tick creates P1's fighter as it would have); if the engine fails even then, it gives up, as for any failed creation;
		///  - a give-up: given up again;
		///  - the Terrarian with partners: the partners are rebuilt where they were with their lives; if that fails, P1 stays the Terrarian
		///    alone and the published plan says so (never a plan with partners that do not exist);
		///  - the Terrarian alone: no session.
		/// Says what happened (client.log).
		/// </summary>
		public static string Undo(ITerrarianUndoHost h, TerrarianStartBefore before, string why, bool touched)
		{
			if (!touched)
			{
				if (before == TerrarianStartBefore.GaveUp)
				{
					h.GiveUpAgain(why);
					return "the engine was not touched; it gave up again, as before the Start";
				}
				return "the engine was not touched";
			}
			h.DropAttempt();
			switch (before)
			{
				case TerrarianStartBefore.Fighter:
					if (!h.HadFighters)
						return "no fighter before the Start: the next tick creates P1's fighter as it would have";
					h.PutBackBefore(); // tp1-put-back-fighter
					int lostFighterMatch = h.RebuildFighterMatch();
					if (lostFighterMatch < 0)
						return "P1's fighter could not be rebuilt: the engine gave up, as for any failed creation (the next Start tries it again)";
					if (lostFighterMatch == 0) // tp1-partial
						return "P1's fighter and the partners rebuilt where they were, with their lives";
					// Astra review 4, R4-3: a partial rebuild is no recovery. What came back plays on; the plan stops naming who did not.
					h.PublishWithout(lostFighterMatch);
					return "PARTIAL: P1's fighter rebuilt, but " + Slots(lostFighterMatch) + " did not come back; the published plan no longer names them";
				case TerrarianStartBefore.GaveUp:
					h.GiveUpAgain(why);
					return "the engine gave up again, as before the Start (the C# fighter goes on)";
				case TerrarianStartBefore.TerrarianWithPartners:
					h.PutBackBefore(); // tp1-put-back-partners
					int lostPartners = h.RebuildPartners();
					if (lostPartners == 0)
						return "the partners rebuilt where they were, with their lives";
					if (lostPartners > 0)
					{
						h.PublishWithout(lostPartners); // tp1-partial-partners
						return "PARTIAL: " + Slots(lostPartners) + " did not come back next to the Terrarian; the published plan no longer names them";
					}
					h.ReleaseEngine();
					h.PublishTerrarianAlone(); // tp1-alone
					return "the partners could not be rebuilt: P1 is the Terrarian alone and the published plan says so";
				default:
					h.ReleaseEngine();
					return "no engine session, as before the Start";
			}
		}

		/// <summary>Runs the start. <paramref name="notice"/> is the screen's line (null when started); <paramref name="detail"/> goes to client.log.</summary>
		public static TerrarianStartOutcome Run(ITerrarianStartHost host, TerrasmashMatchPlan plan, out string notice, out string detail)
		{
			notice = detail = null;
			if (!IsHost(plan))
			{
				detail = "P1 is not the Terrarian in this plan";
				notice = NoticePlayer;
				return TerrarianStartOutcome.Refused;
			}
			string player = host.PlayerProblem();
			if (player != null)
			{
				detail = player;
				notice = NoticePlayer;
				return TerrarianStartOutcome.Refused;
			}
			if (!HasPartners(plan))
			{
				host.Publish(plan, false);
				detail = "P1 is the Terrarian, alone";
				return TerrarianStartOutcome.Started;
			}
			if (host.ArenaLive) // tp1-arena
			{
				detail = "an arena is up; ending it first could not be undone if the partners then failed";
				notice = NoticeArena;
				return TerrarianStartOutcome.Refused;
			}
			TerrarianStartBefore before = host.Before;
			string engine = host.PrepareEngine(out string engineDetail);
			if (engine != null)
			{
				detail = engineDetail ?? engine;
				notice = engine;
				return TerrarianStartOutcome.Refused;
			}
			string failure = null;
			PartnerCreation creation = host.CreatePartners(plan, out string created);
			if (creation == PartnerCreation.NotStarted) // tp1-not-started
			{
				string undone = host.DropFailedCreation(before, created ?? "the creation could not start", touched: false);
				detail = (created ?? "the creation could not start") + "; " + undone;
				notice = NoticeFailed;
				return TerrarianStartOutcome.Refused;
			}
			if (creation != PartnerCreation.Created) // tp1-create
				failure = created ?? "the creation failed";
			else
			{
				int missing = host.MissingPartners(plan);
				if (missing != 0) // tp1-missing
					failure = "planned partners missing after the creation (engine slots mask " + missing + ")";
				else if (!host.DetachLocal()) // tp1-detach
					failure = "slot 0's stand-in could not be taken out (mtb_replace_slot refused)";
			}
			if (failure != null)
			{
				string back = host.DropFailedCreation(before, failure, touched: true);
				detail = failure + "; " + back;
				notice = NoticeFailed;
				return TerrarianStartOutcome.Failed;
			}
			host.Publish(plan, true); // tp1-publish
			detail = "P1 is the Terrarian, with partners";
			return TerrarianStartOutcome.Started;
		}
	}
}
