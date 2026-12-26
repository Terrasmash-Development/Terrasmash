// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

// terrarian-p1 (suite terrarian-css, run_private.py). The Terrarian in the character screen, phase 1: the real CssSession, CssGrid,
// CssPainter, CssStart, CssMatchStart, TerrasmashMatchPlan, CpuDummyRules, TerrarianPick, TerrarianStart (the start's transaction,
// driven through a fake host that records every call and can fail at each step) and TerrarianPads (whose controller is whose). No
// Terraria, no engine. The controls tp1-* (terrarian_css_mutations.py) each break one rule in the real source and must make this fail.
// With a path argument (the mod's Common folder) it also checks a few lines of the glue no suite compiles (EngineDriver, CssSystem).
static class TerrarianCssTests
{
	static int checks, failed;

	static void Check(bool ok, string name)
	{
		if (NeedsData.Skip(name)) return;
		checks++;
		if (!ok)
		{
			failed++;
			Console.WriteLine("FAIL " + name);
		}
	}

	static int Main(string[] args)
	{
		Grid();
		Rules();
		Session();
		Mirror();
		Plans();
		TerrasmashCpuPlans();
		Slots();
		Transaction();
		Undo();
		Lives();
		Pads();
		Devices();
		ReadyHold();
		Paint();
		if (args.Length > 0)
			Glue(args[0]);
		Console.WriteLine(failed == 0
			? $"TERRARIAN CSS TESTS passed ({checks})"
			: $"TERRARIAN CSS TESTS failed {failed}/{checks}");
		return failed == 0 ? 0 : 1;
	}

	// ------------------------------------------------------------------ the screen, driven frame by frame

	const int Mario = 1, Luigi = 2, Fox = 10, Roy = 24;
	static readonly TerrasmashMode[] Modes = { TerrasmashMode.Terrasmash, TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush };

	/// <summary>The screen with P1 (keyboard + pad 0) and, as given, P2-P4 human doors on pads 1..3. Cells -1 = no fighter.</summary>
	static CssSession Screen(TerrasmashMode mode, int p1Cell = -1, int[] others = null, bool used = true)
	{
		var s = new CssSession { Rules = mode, CpuSupported = true, HumanPads = true, Random = n => n - 1 };
		s.InitPort(0, PortKind.Human, 0, true, p1Cell);
		for (int i = 1; i < CssSession.PortCount; i++)
		{
			int cell = others != null && i - 1 < others.Length ? others[i - 1] : int.MinValue;
			PortKind kind = cell == int.MinValue ? PortKind.Closed : PortKind.Human;
			s.InitPort(i, kind, i, true, kind == PortKind.Closed ? -1 : cell);
			if (kind == PortKind.Human && used)
				s.Ports[i].Used = true;
		}
		s.Open();
		return s;
	}

	static CssPadFrame Pad(PadButton held = PadButton.None, int sx = 0, int sy = 0)
		=> new() { Present = true, Held = held, PadHeld = held, StickX = sx, StickY = sy, PadStickX = sx, PadStickY = sy };

	/// <summary>One frame: <paramref name="frames"/> by port (missing = not present).</summary>
	static void Step(CssSession s, params (int Port, CssPadFrame Frame)[] frames)
	{
		var input = new CssPadFrame[CssSession.PortCount];
		foreach (var (port, f) in frames)
			input[port] = f;
		s.Step(input);
	}

	/// <summary>The hand of <paramref name="port"/> to (x, y), then one frame with A pressed (released first).</summary>
	static void PressAt(CssSession s, int port, float x, float y, PadButton b = PadButton.A)
	{
		s.Ports[port].CursorX = x;
		s.Ports[port].CursorY = y;
		Step(s, (port, Pad()));
		s.Ports[port].CursorX = x;
		s.Ports[port].CursorY = y;
		Step(s, (port, Pad(b)));
	}

	static bool ErrorSound(CssSession s)
	{
		foreach (CssEvent e in s.Events)
			if (e.Kind == CssEventKind.MenuSound && e.Id == 3)
				return true;
		return false;
	}

	/// <summary>Where a hand rests for its held token to be on the Terrarian cell: the normal left limit, the top row.</summary>
	const float CellHandX = -35f, CellHandY = 18.5f;

	static (float X, float Y) HandOver(int cell)
	{
		CssCell c = CssGrid.Cells[cell];
		return ((c.Hit.Left + c.Hit.Right) * 0.5f - CssGeometry.HeldTokenDx, (c.Hit.Top + c.Hit.Bottom) * 0.5f - CssGeometry.HeldTokenDy);
	}

	static (float X, float Y) Centre(CssBox b) => ((b.Left + b.Right) * 0.5f, (b.Top + b.Bottom) * 0.5f);

	// ------------------------------------------------------------------ grid and geometry

	static void Grid()
	{
		Check(CssGrid.Count == 25 && CssGrid.Cells.Length == 25, "the portraits stay 25");
		bool indexed = true;
		for (int i = 0; i < CssGrid.Cells.Length; i++)
			indexed &= CssGrid.Cells[i].Index == i && !TerrarianPick.IsCell(i);
		Check(indexed, "portrait i keeps index i and none of them is the Terrarian");
		Check(CssGrid.Terrarian.Index == TerrarianPick.CellIndex && CssGrid.Terrarian.Roster == null && TerrarianPick.CellIndex == 25,
			"the Terrarian is cell 25, with no roster name");
		CssBox hit = CssGrid.Terrarian.Hit, draw = CssGrid.Terrarian.DrawBox;
		bool overlaps = false;
		foreach (CssCell c in CssGrid.Cells)
			overlaps |= c.Hit.Left < hit.Right && hit.Left < c.Hit.Right && c.Hit.Bottom < hit.Top && hit.Bottom < c.Hit.Top;
		foreach (CssBox r in CssGrid.RandomCorners)
			overlaps |= r.Left < hit.Right && hit.Left < r.Right && r.Bottom < hit.Top && hit.Bottom < r.Top;
		Check(!overlaps, "the Terrarian's hit box covers no portrait and no random corner");
		Check(CssGrid.HitTest(-27.2f, 16.5f) == 0 && CssGrid.HitTest(-34.9f, 16.5f) == 25 && CssGrid.HitTest(-30.5f, 16.5f) == 25
			&& CssGrid.HitTest(-34.9f, 9f) == -1, "hit test: Dr. Mario stays 0, the side cell is 25, the middle row has no side cell");
		float half43 = CssGeometry.HalfHeight * 4f / 3f;
		Check(draw.Left > -half43 && draw.Right <= CssGrid.Cells[0].DrawLeft + 0.001f && draw.Top < CssGeometry.HalfHeight && draw.Bottom > -CssGeometry.HalfHeight,
			$"the Terrarian quad is inside the 4:3 view (half width {half43:0.00}) and ends where Dr. Mario's begins");
		Check(hit.Left > -half43, "the Terrarian hit box is inside the 4:3 view");
		Check(CssGeometry.CursorMinX == -35f && CssGeometry.ClampCursorX(-60f) == -35f, "the hand keeps Melee's left limit (-35): it never leaves the screen");
		// The hand pushed fully left on the top row: the held token lands on the Terrarian.
		float tx = CssGeometry.ClampCursorX(-60f) + CssGeometry.HeldTokenDx, ty = CellHandY + CssGeometry.HeldTokenDy;
		Check(hit.Contains(tx, ty), $"at the hand's left limit the held token ({tx:0.0}, {ty:0.0}) is on the Terrarian");
		// The mouse pointing at the middle of the quad: the fingertip there, the token on the cell.
		var (px, py) = Centre(draw);
		float cx = CssGeometry.ClampCursorX(px - CssSession.FingertipDx), cy = CssGeometry.ClampCursorY(py - CssSession.FingertipDy);
		Check(hit.Contains(cx + CssGeometry.HeldTokenDx, cy + CssGeometry.HeldTokenDy), "the mouse on the Terrarian's picture puts the token on it");
		// A stick held left from P1's panel reaches the cell in a few seconds.
		var s = Screen(TerrasmashMode.Terrasmash);
		s.Ports[0].CursorX = CssGeometry.CursorStartX(0);
		s.Ports[0].CursorY = CellHandY;
		for (int f = 0; f < 120; f++)
			Step(s, (0, Pad(PadButton.None, -80, 0)));
		Step(s, (0, Pad(PadButton.A)));
		Check(s.Ports[0].IsTerrarian, "the stick held left on the top row, then A: P1 is the Terrarian");
	}

	// ------------------------------------------------------------------ who may be the Terrarian, and where

	static void Rules()
	{
		foreach (TerrasmashMode m in Modes)
			for (int port = 0; port < 4; port++)
				foreach (PortKind k in new[] { PortKind.Human, PortKind.Cpu, PortKind.Closed })
				{
					bool want = port == 0 && k == PortKind.Human && m == TerrasmashMode.Terrasmash;
					Check(TerrarianPick.MayLand(port, k, 25, m) == want, $"MayLand P{port + 1} {k} {m} == {want}");
					Check(TerrarianPick.MayLand(port, k, Mario, m), $"a portrait is always allowed (P{port + 1} {k} {m})");
				}
		Check(TerrarianPick.RefuseReason(1, PortKind.Human, TerrasmashMode.Terrasmash) == TerrarianPick.OwnerReason
			&& TerrarianPick.RefuseReason(0, PortKind.Cpu, TerrasmashMode.Terrasmash) == TerrarianPick.OwnerReason
			&& TerrarianPick.RefuseReason(0, PortKind.Human, TerrasmashMode.Stock) == TerrarianPick.ModeReason, "the refusal says who (owner) before what (mode)");
		Check(TerrarianPick.ShowRefusal(true, false) && !TerrarianPick.ShowRefusal(true, true) && !TerrarianPick.ShowRefusal(false, false),
			"the cell greys for an incompatible token only while no eligible one is over it");
		Check(TerrarianPick.OpenCell(true, true, Fox, TerrasmashMode.Terrasmash) == 25, "a saved Terrarian opens on the Terrarian (Terrasmash)");
		Check(TerrarianPick.OpenCell(true, false, -1, TerrasmashMode.Terrasmash) == 25, "a saved Terrarian opens on it also without an earlier Start (fresh process)");
		Check(TerrarianPick.OpenCell(true, true, Fox, TerrasmashMode.Stock) == Fox && TerrarianPick.OpenCell(true, true, Fox, TerrasmashMode.BossRush) == Fox,
			"a mode without the Terrarian opens on the last fighter");
		Check(TerrarianPick.OpenCell(false, true, Fox, TerrasmashMode.Terrasmash) == Fox && TerrarianPick.OpenCell(false, false, Fox, TerrasmashMode.Terrasmash) == -1,
			"a fighter P1 opens as before (the last fighter, none on a first visit)");
	}

	static void Session()
	{
		// P1 picks the Terrarian in Terrasmash and may start alone.
		var s = Screen(TerrasmashMode.Terrasmash);
		PressAt(s, 0, CellHandX, CellHandY);
		Check(s.Ports[0].IsTerrarian && s.Ports[0].HasFighter && !ErrorSound(s), "P1 places its token on the Terrarian");
		Check(s.Ready, "P1 alone as the Terrarian is ready to fight (Terrasmash)");
		bool named = false;
		foreach (CssEvent e in s.Events)
			named |= e.Kind == CssEventKind.Sound && e.Arg == 25 + 0x8A;
		Check(!named, "no announcer call for the Terrarian (it has none)");

		// The other modes refuse it and the token stays where it was.
		foreach (TerrasmashMode m in Modes)
		{
			if (m == TerrasmashMode.Terrasmash)
				continue;
			var o = Screen(m, p1Cell: Mario);
			PressAt(o, 0, CellHandX, CellHandY);
			Check(o.Ports[0].Cell == Mario && o.Ports[0].HasFighter && ErrorSound(o) && o.Notice == TerrarianPick.ModeReason,
				$"{m}: P1 is refused, keeps Mario, the reason shows");
		}

		// P2-P4 can never pick it with their own hand: refused, and the fighter they had stays.
		for (int port = 1; port < 4; port++)
		{
			var p = Screen(TerrasmashMode.Terrasmash, p1Cell: Mario, others: new[] { Luigi, Fox, Roy });
			int before = p.Ports[port].Cell;
			PressAt(p, port, CellHandX, CellHandY);
			Check(p.Ports[port].Cell == before && p.Ports[port].HasFighter && !p.Ports[port].IsTerrarian && ErrorSound(p) && p.Notice == TerrarianPick.OwnerReason,
				$"P{port + 1}'s A on the Terrarian is refused; its fighter stays");
		}
		// P2's token in P1's hand: the token's owner decides, not the hand.
		var carry = Screen(TerrasmashMode.Terrasmash, p1Cell: Mario, others: new[] { Luigi });
		carry.Ports[0].Carrying = 1;
		carry.Ports[1].CarriedBy = 0;
		carry.Ports[1].TokenPlaced = false;
		carry.Ports[0].CursorX = CellHandX;
		carry.Ports[0].CursorY = CellHandY;
		Step(carry, (0, Pad()));
		Check(carry.Ports[1].Cell == Luigi && carry.Notice == TerrarianPick.OwnerReason, "P2's token hovering the Terrarian keeps P2's fighter, and the reason shows");
		carry.Ports[0].CursorX = CellHandX;
		carry.Ports[0].CursorY = CellHandY;
		Step(carry, (0, Pad(PadButton.A)));
		Check(carry.Ports[1].Cell == Luigi && !carry.Ports[1].IsTerrarian && !carry.Ports[1].TokenPlaced && carry.Ports[0].Carrying == 1 && ErrorSound(carry),
			"P1's hand cannot drop P2's token on the Terrarian: refused, still in the hand");

		// A random corner never gives the Terrarian, to P1 either.
		var r = Screen(TerrasmashMode.Terrasmash);
		var (rx, ry) = Centre(CssGrid.RandomCorners[0]);
		PressAt(r, 0, rx - CssGeometry.HeldTokenDx, ry - CssGeometry.HeldTokenDy);
		Check(r.Ports[0].HasFighter && r.Ports[0].Cell == 24 && !r.Ports[0].IsTerrarian, "the random corner's highest roll is the last portrait (Roy), never the Terrarian");
		var placed = Screen(TerrasmashMode.Terrasmash, p1Cell: Mario);
		PressAt(placed, 0, rx - CssGeometry.HeldTokenDx, ry - CssGeometry.HeldTokenDy);
		Check(placed.Ports[0].Cell == 24 && !placed.Ports[0].IsTerrarian, "an empty hand's A on the random corner (token placed on Mario): Roy, never the Terrarian");

		// A mode change sends P1's Terrarian home; P1 then has to pick.
		var mc = Screen(TerrasmashMode.Terrasmash, p1Cell: TerrarianPick.CellIndex);
		Check(mc.Ports[0].IsTerrarian && mc.Ready, "P1 opens on the Terrarian in Terrasmash");
		mc.SetRules(TerrasmashMode.Stock);
		Check(!mc.Ports[0].HasFighter && !mc.Ready && mc.Notice == TerrarianPick.ModeReason, "Stock sends the Terrarian home and says why");
		// A screen opened in a mode without the Terrarian (an old or edited resume) never keeps it.
		var bad = Screen(TerrasmashMode.BossRush, p1Cell: TerrarianPick.CellIndex);
		Check(!bad.Ports[0].HasFighter, "Boss Rush opens without the Terrarian");
		var p2 = Screen(TerrasmashMode.Terrasmash, p1Cell: Mario, others: new[] { TerrarianPick.CellIndex });
		Check(!p2.Ports[1].HasFighter && p2.Ports[0].Cell == Mario, "a screen opened with the Terrarian on P2 clears P2 only");

		// P1's door set to NA (Terrasmash has no CPU) takes the token home.
		var na = Screen(TerrasmashMode.Terrasmash, p1Cell: TerrarianPick.CellIndex);
		var (tx, ty) = Centre(CssGeometry.KindTabHit[0]);
		PressAt(na, 0, tx, ty);
		Check(na.Ports[0].Kind == PortKind.Closed && !na.Ports[0].HasFighter, "P1 to NA: no Terrarian left on the screen");

		// A CPU P1 never keeps it in the plan (Clean).
		var kinds = new[] { PortKind.Cpu, PortKind.Closed, PortKind.Closed, PortKind.Closed };
		var cells = new[] { 25, -1, -1, -1 };
		var chars = new[] { -1, -1, -1, -1 };
		var role = new[] { MatchParticipant.Terrarian, MatchParticipant.None, MatchParticipant.None, MatchParticipant.None };
		TerrarianPick.Clean(0, kinds, cells, chars, role, TerrasmashMode.Terrasmash);
		Check(role[0] == MatchParticipant.None && cells[0] == -1, "a CPU P1 loses the Terrarian in the plan");

		// Ready with partners: a partner who is here must pick; a partner with a fighter plays; teams stay cooperative in Terrasmash.
		var w = Screen(TerrasmashMode.Terrasmash, p1Cell: TerrarianPick.CellIndex, others: new[] { -1 });
		Check(!w.Ready && w.BlockedReason == CssSession.PickFighterReason(1), "a P2 who is here without a fighter holds the start (" + w.BlockedReason + ")");
		var both = Screen(TerrasmashMode.Terrasmash, p1Cell: TerrarianPick.CellIndex, others: new[] { Fox });
		Check(both.Ready, "P1 Terrarian + P2 Fox: ready");
		both.ToggleTeams(0);
		Check(both.Teams && both.Ready, "team battle in Terrasmash does not ask for two teams with the Terrarian");
		var idle = Screen(TerrasmashMode.Terrasmash, p1Cell: TerrarianPick.CellIndex, others: new[] { -1 }, used: false);
		Check(idle.Ready, "an untouched pad (no fighter) does not hold the Terrarian's start");
	}

	// ------------------------------------------------------------------ duplicate (mirror) and idle pads

	static void Mirror()
	{
		// P2 is a Steam Input duplicate of P1's pad: every frame it shows exactly what P1 shows.
		var s = Screen(TerrasmashMode.Terrasmash, others: new[] { -1 }, used: false);
		for (int f = 0; f < 30; f++)
			Step(s, (0, Pad(PadButton.None, 0, 80)), (1, Pad(PadButton.None, 0, 80)));   // both hands up over the top row
		int under = CssGrid.HitTest(s.Ports[1].CursorX + CssGeometry.HeldTokenDx, s.Ports[1].CursorY + CssGeometry.HeldTokenDy);
		Check(under >= 0 && under < 25 && CssGrid.HitTest(s.Ports[0].CursorX + CssGeometry.HeldTokenDx, s.Ports[0].CursorY + CssGeometry.HeldTokenDy) >= 0,
			"the duplicate's hand did move up with P1's, over a portrait (" + under + ")");
		Step(s, (0, Pad()), (1, Pad()));
		Check(!s.Ports[1].Used && s.Ports[1].Carrying < 0 && s.Ports[1].CarriedBy < 0, "the duplicate's hand over the portraits does not pick its token up");
		Step(s, (0, Pad(PadButton.A)), (1, Pad(PadButton.A)));
		Check(!s.Ports[1].HasFighter && !s.Ports[1].Used, "the duplicate's A over a portrait does not give P2 a fighter");
		Check(s.Ports[0].HasFighter, "P1's own A did pick");
		TerrasmashMatchPlan plan = CssStart.PlanOf(s);
		Check(!TerrarianStart.HasPartners(plan) && plan.Kinds[1] == PortKind.Human && plan.CharKinds[1] < 0, "the duplicate is no partner in the plan");
		// The same with P1 on the Terrarian: the duplicate stays out, so it never drives a fighter next to the Terrarian.
		var t = Screen(TerrasmashMode.Terrasmash, p1Cell: TerrarianPick.CellIndex, others: new[] { -1 }, used: false);
		var (fx, fy) = HandOver(Fox);
		t.Ports[1].CursorX = fx;
		t.Ports[1].CursorY = fy;
		Step(t, (0, Pad()), (1, Pad()));
		t.Ports[1].CursorX = fx;
		t.Ports[1].CursorY = fy;
		Step(t, (0, Pad(PadButton.A)), (1, Pad(PadButton.A)));
		Check(!t.Ports[1].HasFighter && t.Ready && !TerrarianStart.HasPartners(CssStart.PlanOf(t)), "P1 Terrarian: the duplicate's echo of A picks nothing, the start stays P1 alone");
		// A real P2 acts on its first touch.
		var real = Screen(TerrasmashMode.Terrasmash, p1Cell: TerrarianPick.CellIndex, others: new[] { -1 }, used: false);
		real.Ports[1].CursorX = fx;
		real.Ports[1].CursorY = fy;
		Step(real, (1, Pad()));
		real.Ports[1].CursorX = fx;
		real.Ports[1].CursorY = fy;
		Step(real, (1, Pad(PadButton.A)));
		Check(real.Ports[1].Used && real.Ports[1].Cell == Fox, "a real P2's first A picks Fox at once");
		Check(TerrarianStart.PartnerSlots(CssStart.PlanOf(real))[1] == 1, "that P2 is a partner in its own slot");
	}

	// ------------------------------------------------------------------ the plan

	static void Plans()
	{
		var s = Screen(TerrasmashMode.Terrasmash, p1Cell: TerrarianPick.CellIndex, others: new[] { Fox, -1, Roy });
		TerrasmashMatchPlan plan = CssStart.PlanOf(s);
		Check(plan.Role[0] == MatchParticipant.Terrarian && plan.CharKinds[0] == -1 && plan.Cells[0] == 25 && plan.Port0IsTerrarian,
			"the plan's P1 is the Terrarian: no CharacterKind, cell 25");
		Check(plan.Role[1] == MatchParticipant.MeleeFighter && plan.CharKinds[1] >= 0 && plan.Role[2] == MatchParticipant.None && plan.Role[3] == MatchParticipant.MeleeFighter,
			"the partners are Melee fighters, a door without a pick is nobody");
		Check(plan.Participants == 3 && TerrarianStart.IsHost(plan), "three participants, P1 the Terrarian host");
		var list = CssStart.Plan(s);
		Check(list.Count == 3 && list[0].Role == MatchParticipant.Terrarian && list[0].Roster == null && list[0].CharKind == -1, "the hand-over list has the Terrarian with no roster");

		// Round trip, and old / edited fields.
		TerrasmashMatchPlan back = TerrasmashMatchPlan.FromFields(plan.ToFields());
		Check(back != null && back.Role[0] == MatchParticipant.Terrarian && back.Cells[0] == 25 && back.Role[1] == MatchParticipant.MeleeFighter, "the role survives the fields");
		var fields = plan.ToFields();
		fields.Remove("role");
		TerrasmashMatchPlan old = TerrasmashMatchPlan.FromFields(fields);
		Check(old.Role[1] == MatchParticipant.MeleeFighter && old.Role[2] == MatchParticipant.None, "an old plan without roles reads them from its fighters");
		var edited = plan.ToFields();
		((int[])edited["role"])[1] = (int)MatchParticipant.Terrarian;
		((int[])edited["cells"])[1] = 25;
		TerrasmashMatchPlan e = TerrasmashMatchPlan.FromFields(edited);
		Check(e.Role[1] == MatchParticipant.None && e.Cells[1] == -1 && e.CharKinds[1] == -1 && e.Role[0] == MatchParticipant.Terrarian, "an edited plan cannot give P2 the Terrarian");
		var stock = plan.ToFields();
		stock["mode"] = (int)TerrasmashMode.Stock;
		Check(TerrasmashMatchPlan.FromFields(stock).Role[0] == MatchParticipant.None, "a Stock plan cannot keep the Terrarian");

		// Resume cells: closed doors (and no plan) are -1, never cell 0; the Terrarian comes back only where it may.
		int[] cells = CssStart.ResumeCells(plan);
		Check(cells[0] == 25 && cells[1] == plan.Cells[1] && cells[2] == -1 && cells[3] == plan.Cells[3], "resume: the Terrarian, Fox, nothing, Roy");
		var closed = new TerrasmashMatchPlan { Mode = TerrasmashMode.Terrasmash };
		closed.Kinds[0] = PortKind.Human;
		int[] none = CssStart.ResumeCells(closed);
		int[] noPlan = CssStart.ResumeCells(null);
		Check(none[1] == -1 && none[2] == -1 && none[3] == -1 && noPlan[0] == -1 && noPlan[3] == -1, "resume: a closed door or no plan is -1, not Dr. Mario");

		// BossRushHere from a Terrarian plan never brings the Terrarian into a Boss Rush.
		TerrasmashMatchPlan here = TerrasmashMatchPlan.BossRushHere(plan, null, 10, 10, 8, Mario);
		Check(here.Role[0] != MatchParticipant.Terrarian && here.CharKinds[0] == 8, "boss fight here: P1 is no Terrarian there (the saved fighter, if the host allowed it)");
	}

	// ------------------------------------------------------------------ cpu-focus phase A: the real plan builder with the Experimental option

	/// <summary>The screen with P1 and, per door P2-P4, a kind, a fighter cell and a CPU level. option / export as the host sets them when the screen opens.</summary>
	static CssSession CpuScreen(TerrasmashMode mode, bool option, bool export, int p1Cell, params (PortKind Kind, int Cell, int Level)[] others)
	{
		var s = new CssSession { Rules = mode, CpuSupported = export, HumanPads = true, TerrasmashCpus = option, Random = n => n - 1 };
		s.InitPort(0, PortKind.Human, 0, true, p1Cell);
		for (int i = 1; i < CssSession.PortCount; i++)
		{
			var (kind, cell, level) = i - 1 < others.Length ? others[i - 1] : (PortKind.Closed, -1, 1);
			s.InitPort(i, kind, i, true, kind == PortKind.Closed ? -1 : cell);
			if (kind == PortKind.Cpu)
				s.Ports[i].CpuLevel = level;
			if (kind == PortKind.Human)
				s.Ports[i].Used = true;
		}
		s.Open();
		return s;
	}

	static void TerrasmashCpuPlans()
	{
		var cpus = new (PortKind, int, int)[] { (PortKind.Cpu, Roy, 7), (PortKind.Human, Luigi, 1), (PortKind.Cpu, Fox, 3) };

		// option on + the export: the plan keeps the CPU ports, their fighters and levels, and says why
		var s = CpuScreen(TerrasmashMode.Terrasmash, true, true, Mario, cpus);
		TerrasmashMatchPlan plan = CssStart.PlanOf(s);
		Check(plan.TerrasmashCpus && plan.Mode == TerrasmashMode.Terrasmash, "Terrasmash + option + export: the plan carries the option");
		Check(plan.Kinds[1] == PortKind.Cpu && plan.CpuLevels[1] == 7 && plan.CharKinds[1] >= 0 && plan.Role[1] == MatchParticipant.MeleeFighter,
			"P2 is a CPU of level 7 with a fighter: " + plan.Kinds[1] + " " + plan.CpuLevels[1] + " " + plan.CharKinds[1]);
		Check(plan.Kinds[2] == PortKind.Human && plan.CpuLevels[2] == 0 && plan.Kinds[3] == PortKind.Cpu && plan.CpuLevels[3] == 3 && plan.CharKinds[3] >= 0,
			"P3 stays a human (no level), P4 is a CPU of level 3");
		Check(plan.Participants == 4 && plan.PadOf[1] == -1 && plan.PadOf[3] == -1 && plan.PadOf[2] == 2, "four participants, a CPU has no controller, the human keeps its own");
		var list = CssStart.Plan(s);
		Check(list.Count == 4 && list[1].Kind == PortKind.Cpu && list[1].CpuLevel == 7 && list[3].Kind == PortKind.Cpu && list[3].CpuLevel == 3 && list[2].Kind == PortKind.Human,
			"the hand-over list names the CPUs and their levels: " + list.Count);
		TerrasmashMatchPlan fromFields = TerrasmashMatchPlan.FromFields(plan.ToFields());
		Check(fromFields != null && fromFields.TerrasmashCpus && fromFields.Kinds[1] == PortKind.Cpu && fromFields.CpuLevels[3] == 3, "the plan keeps CPUs and the option through its fields");
		fromFields.ExcludeTerrasmashCpus();
		Check(fromFields.Kinds[1] == PortKind.Cpu && fromFields.Kinds[3] == PortKind.Cpu, "and the closer the match starter runs leaves them");

		// option off, or no CPU export: the screen closed them on opening; a CPU forced in later is closed by the plan too
		foreach (var (option, export) in new[] { (false, true), (true, false), (false, false) })
		{
			string at = $"option {option}, export {export}";
			var off = CpuScreen(TerrasmashMode.Terrasmash, option, export, Mario, cpus);
			Check(off.Ports[1].Kind == PortKind.Closed && off.Ports[3].Kind == PortKind.Closed && off.Ports[2].Kind == PortKind.Human, "the screen closed the carried CPUs (" + at + ")");
			TerrasmashMatchPlan offPlan = CssStart.PlanOf(off);
			Check(!offPlan.TerrasmashCpus && offPlan.Kinds[1] == PortKind.Closed && offPlan.Kinds[3] == PortKind.Closed && offPlan.Kinds[2] == PortKind.Human, "the plan has no CPU (" + at + ")");
			off.Ports[1].Kind = PortKind.Cpu;   // not reachable from the screen; the plan must hold on its own
			off.Ports[1].CpuLevel = 9;
			TerrasmashMatchPlan forced = CssStart.PlanOf(off);
			Check(forced.Kinds[1] == PortKind.Closed && forced.CpuLevels[1] == 0 && forced.CharKinds[1] == -1 && CssStart.Plan(off).TrueForAll(x => x.Kind != PortKind.Cpu),
				"a CPU forced in with the option shut is closed by the plan and left out of the hand-over (" + at + ")");
		}

		// other modes
		var stock = CpuScreen(TerrasmashMode.Stock, true, true, Mario, cpus);
		TerrasmashMatchPlan stockPlan = CssStart.PlanOf(stock);
		Check(!stockPlan.TerrasmashCpus && stockPlan.Kinds[1] == PortKind.Cpu && stockPlan.Kinds[3] == PortKind.Cpu, "STOCK keeps its CPUs and does not carry the Terrasmash option");
		var rush = CpuScreen(TerrasmashMode.BossRush, true, true, Mario, cpus);
		TerrasmashMatchPlan rushPlan = CssStart.PlanOf(rush);
		Check(!rushPlan.TerrasmashCpus && rushPlan.Kinds[1] == PortKind.Closed && rushPlan.Kinds[3] == PortKind.Closed && rushPlan.Kinds[2] == PortKind.Human,
			"Boss Rush stays without CPUs, with the option on");
		Check(CssStart.Plan(rush).TrueForAll(x => x.Kind != PortKind.Cpu), "and its hand-over has none");

		// PvP off: the screen refuses, and a plan built anyway closes them
		var t = CpuScreen(TerrasmashMode.Terrasmash, true, true, TerrarianPick.CellIndex, cpus);
		Check(!t.Ready && t.BlockedReason == CssSession.TerrarianWithCpuReason, "the Terrarian on P1 with CPUs: Start refused with the reason: " + t.BlockedReason);
		TerrasmashMatchPlan tPlan = CssStart.PlanOf(t);
		Check(tPlan.Port0IsTerrarian && tPlan.Kinds[1] == PortKind.Closed && tPlan.Kinds[3] == PortKind.Closed && tPlan.Kinds[2] == PortKind.Human,
			"a plan built for the Terrarian anyway closes the CPU ports and keeps the human guest");
		t.TerrarianPvp = true;
		t.TerrasmashCpus = false;
		var duel = CssStart.PlanOf(t);
		Check(t.Ready && t.CpuHasBrain && duel.TerrarianPvp && !duel.TerrasmashCpus, "PvP alone permits CPU");
		Check(TerrarianStart.PartnerSlots(duel).SequenceEqual(new[] { -1, 1, 2, 3 }), "mixed CPU and guest ports");
		Check(duel.Kinds[1] == PortKind.Cpu && duel.CpuLevels[1] == 7 && duel.CpuLevels[3] == 3, "levels retained");
		t.SetRules(TerrasmashMode.Stock);
		Check(t.Ready && t.Ports[0].IsTerrarian && CssStart.PlanOf(t).Port0IsTerrarian, "Stock duel");
		var replay = TerrasmashMatchPlan.FromFields(CssStart.PlanOf(t).ToFields());
		Check(replay.TerrarianPvp && CssStart.ResumeCells(replay)[0] == TerrarianPick.CellIndex && replay.CpuLevels[1] == 7, "Stock rematch");
		var solo = CpuScreen(TerrasmashMode.Terrasmash, false, true, TerrarianPick.CellIndex);
		solo.TerrarianPvp = true;
		solo.SetRules(TerrasmashMode.Stock);
		Check(!solo.Ready && solo.Ports[0].IsTerrarian, "Stock needs opponent");
		solo.SetRules(TerrasmashMode.Time);
		Check(!solo.Ports[0].IsTerrarian, "Time still unavailable");
		var enable = Screen(TerrasmashMode.Stock, Mario);
		enable.SavePvp = on => on;
		PressAt(enable, 0, CellHandX, CellHandY);
		Check(enable.OfferPvp && !enable.TerrarianPvp, "offer PvP after Stock refusal");
		Check(enable.Marquee == CssSession.PvpHint, "the refusal in Stock says how to turn PvP on: " + enable.Marquee);
		PressAt(enable, 0, CellHandX, CellHandY, PadButton.X);
		PressAt(enable, 0, CellHandX, CellHandY);
		Check(enable.Ports[0].IsTerrarian && enable.TerrarianPvp, "X unlocks Stock in place");
		var coop = Screen(TerrasmashMode.Terrasmash, TerrarianPick.CellIndex);
		coop.SavePvp = on => on;
		Check(coop.Marquee == CssSession.PvpHint, "the Terrarian alone: the offer shows");
		coop.Say("another notice");
		Check(coop.Marquee == "another notice", "a passing notice is not hidden by the offer");
		PressAt(coop, 0, CssGeometry.RulesCenterX, CssGeometry.RulesCenterY);
		Check(coop.DuelCpu && coop.TerrasmashCpusOpen, "click on prompt opens CPU doors");
		PressAt(coop, 0, CellHandX, CellHandY, PadButton.X);
		Check(!coop.TerrarianPvp && coop.Ports[0].IsTerrarian && coop.Marquee == "Terrarian PvP OFF", "X takes PvP back in Terrasmash: " + coop.Marquee);
		PressAt(coop, 0, CellHandX, CellHandY, PadButton.X);
		Check(coop.TerrarianPvp, "and X turns it on again");
		PressAt(enable, 0, CellHandX, CellHandY, PadButton.X);
		Check(enable.TerrarianPvp && enable.Ports[0].IsTerrarian, "in Stock X leaves it on: the Terrarian needs it");
		var tOff = CpuScreen(TerrasmashMode.Terrasmash, false, true, TerrarianPick.CellIndex, (PortKind.Human, Luigi, 1));
		Check(tOff.Ready && CssStart.PlanOf(tOff).Kinds[1] == PortKind.Human, "the Terrarian with a human guest and the option off: as before");

		// P2-P4 can never be the Terrarian, CPU included
		var p2 = CpuScreen(TerrasmashMode.Terrasmash, true, true, Mario, (PortKind.Cpu, TerrarianPick.CellIndex, 5));
		Check(p2.Ports[1].Cell != TerrarianPick.CellIndex || !p2.Ports[1].HasFighter || !TerrarianPick.MayLand(1, PortKind.Cpu, TerrarianPick.CellIndex, TerrasmashMode.Terrasmash),
			"a CPU may not rest on the Terrarian cell");
		Check(!TerrarianPick.MayLand(1, PortKind.Cpu, TerrarianPick.CellIndex, TerrasmashMode.Terrasmash) && !TerrarianPick.MayLand(2, PortKind.Human, TerrarianPick.CellIndex, TerrasmashMode.Terrasmash),
			"only the human P1 token may land on the Terrarian, with the option on too");
	}

	// ------------------------------------------------------------------ engine slots: P1 keeps slot 0

	static void Slots()
	{
		bool[] cpu = { false, false, false, false };
		int[] kinds = { -1, 10, 2, 24 };
		Check(CpuDummyRules.LocalPort(cpu, kinds, port0HoldsTheMatch: true) == 0, "the Terrarian P1 keeps the local port (slot 0)");
		Check(CpuDummyRules.LocalPort(cpu, kinds) == 1, "control: without the mark P2 would be promoted into slot 0 (it would read P1's input)");
		int[] humans = CpuDummyRules.HumanSlotOfPort(cpu, kinds, 0);
		Check(humans[0] == -1 && humans[1] == 1 && humans[2] == 2 && humans[3] == 3, "P2-P4 are created in slots 1..3, their own ports");
		var plan = new TerrasmashMatchPlan { Mode = TerrasmashMode.Terrasmash };
		plan.Kinds[0] = PortKind.Human;
		plan.Role[0] = MatchParticipant.Terrarian;
		plan.Cells[0] = 25;
		for (int i = 1; i < 4; i++)
		{
			plan.Kinds[i] = PortKind.Human;
			plan.CharKinds[i] = kinds[i];
			plan.Role[i] = MatchParticipant.MeleeFighter;
		}
		int[] slots = TerrarianStart.PartnerSlots(plan);
		Check(slots[0] == -1 && slots[1] == 1 && slots[2] == 2 && slots[3] == 3, "partner slots: P2..P4 -> 1..3, slot 0 for nobody");
		plan.Kinds[2] = PortKind.Closed;
		plan.CharKinds[2] = -1;
		slots = TerrarianStart.PartnerSlots(plan);
		Check(slots[1] == 1 && slots[2] == -1 && slots[3] == 3, "P3's door closed: P3 is not created, P4 keeps slot 3");
		var alone = new TerrasmashMatchPlan { Mode = TerrasmashMode.Terrasmash };
		alone.Kinds[0] = PortKind.Human;
		alone.Role[0] = MatchParticipant.Terrarian;
		Check(!TerrarianStart.HasPartners(alone) && TerrarianStart.IsHost(alone), "the Terrarian alone has no partner");
		var fighterPlan = new TerrasmashMatchPlan { Mode = TerrasmashMode.Terrasmash };
		fighterPlan.Kinds[0] = PortKind.Human;
		fighterPlan.CharKinds[0] = 8;
		fighterPlan.Role[0] = MatchParticipant.MeleeFighter;
		Check(!TerrarianStart.IsHost(fighterPlan), "a fighter P1 is not the Terrarian's start");
	}

	// ------------------------------------------------------------------ the start's transaction, with a fake engine

	sealed class FakeHost : ITerrarianStartHost
	{
		public readonly List<string> Calls = new();
		public string Player, Engine, CreateFail;
		public PartnerCreation CreateResult = PartnerCreation.Created;
		public bool DroppedTouched;
		public int Missing;
		public bool Arena, DetachFails;
		public TerrarianStartBefore BeforeNow = TerrarianStartBefore.Fighter, Dropped = (TerrarianStartBefore)(-1);
		public int Publishes;
		public bool PublishedPartners;

		public string PlayerProblem() { Calls.Add("player"); return Player; }
		public bool ArenaLive { get { Calls.Add("arena"); return Arena; } }
		public TerrarianStartBefore Before { get { Calls.Add("before"); return BeforeNow; } }

		public string PrepareEngine(out string detail)
		{
			Calls.Add("prepare");
			detail = Engine == null ? null : "detail: " + Engine;
			BeforeNow = TerrarianStartBefore.Fighter;   // a prepare after a give-up re-enters: the state it reports changes
			return Engine;
		}

		public PartnerCreation CreatePartners(TerrasmashMatchPlan plan, out string detail)
		{
			Calls.Add("create");
			detail = CreateFail;
			return CreateResult;
		}

		public int MissingPartners(TerrasmashMatchPlan plan) { Calls.Add("missing"); return Missing; }
		public bool DetachLocal() { Calls.Add("detach"); return !DetachFails; }

		public string DropFailedCreation(TerrarianStartBefore before, string why, bool touched)
		{
			Calls.Add("drop");
			Dropped = before;
			DroppedTouched = touched;
			return "given back";
		}

		public void Publish(TerrasmashMatchPlan plan, bool partners)
		{
			Calls.Add("publish");
			Publishes++;
			PublishedPartners = partners;
		}

		public string Order => string.Join(",", Calls);
	}

	static TerrasmashMatchPlan HostPlan(bool partners)
	{
		var plan = new TerrasmashMatchPlan { Mode = TerrasmashMode.Terrasmash };
		plan.Kinds[0] = PortKind.Human;
		plan.Role[0] = MatchParticipant.Terrarian;
		plan.Cells[0] = 25;
		if (partners)
		{
			plan.Kinds[1] = PortKind.Human;
			plan.CharKinds[1] = 2;
			plan.Role[1] = MatchParticipant.MeleeFighter;
		}
		return plan;
	}

	static void Transaction()
	{
		// Alone: published, no engine at all.
		var h = new FakeHost();
		var outcome = TerrarianStart.Run(h, HostPlan(false), out string notice, out _);
		Check(outcome == TerrarianStartOutcome.Started && h.Order == "player,publish" && !h.PublishedPartners && notice == null,
			"alone: published, nothing asked of the engine (" + h.Order + ")");

		// Refusals before anything changes.
		h = new FakeHost { Player = "dead" };
		outcome = TerrarianStart.Run(h, HostPlan(true), out notice, out _);
		Check(outcome == TerrarianStartOutcome.Refused && h.Publishes == 0 && h.Order == "player" && notice == TerrarianStart.NoticePlayer, "a dead P1: refused, nothing touched");
		h = new FakeHost { Arena = true };
		outcome = TerrarianStart.Run(h, HostPlan(true), out notice, out _);
		Check(outcome == TerrarianStartOutcome.Refused && h.Order == "player,arena" && notice == TerrarianStart.NoticeArena,
			"partners while an arena is up: refused before the engine or the arena is touched (" + h.Order + ")");
		h = new FakeHost { Arena = true };
		Check(TerrarianStart.Run(h, HostPlan(false), out _, out _) == TerrarianStartOutcome.Started, "alone, an arena up is no reason to refuse (Begin ends it like a fighter's Start)");
		h = new FakeHost { Engine = TerrarianStart.NoticeNoDetach };
		outcome = TerrarianStart.Run(h, HostPlan(true), out notice, out string detail);
		Check(outcome == TerrarianStartOutcome.Refused && h.Order == "player,arena,before,prepare" && notice == TerrarianStart.NoticeNoDetach && detail.Contains("detail"),
			"a DLL without mtb_replace_slot: refused with its own notice, no creation (" + h.Order + ")");
		h = new FakeHost { Engine = TerrarianStart.NoticeEngineStart };
		outcome = TerrarianStart.Run(h, HostPlan(true), out notice, out _);
		Check(outcome == TerrarianStartOutcome.Refused && notice == TerrarianStart.NoticeEngineStart && h.Publishes == 0, "an engine that cannot start: refused, nothing published");

		// Failures after the creation began: nothing published, the state from BEFORE the prepare given back.
		foreach (var (name, make) in new (string, Func<FakeHost>)[]
		{
			("creation", () => new FakeHost { CreateFail = "the DLL refused", CreateResult = PartnerCreation.Failed, BeforeNow = TerrarianStartBefore.GaveUp }),
			("missing partner", () => new FakeHost { Missing = 1 << 2, BeforeNow = TerrarianStartBefore.GaveUp }),
			("detach", () => new FakeHost { DetachFails = true, BeforeNow = TerrarianStartBefore.GaveUp }),
		})
		{
			h = make();
			outcome = TerrarianStart.Run(h, HostPlan(true), out notice, out detail);
			Check(outcome == TerrarianStartOutcome.Failed && h.Publishes == 0 && notice == TerrarianStart.NoticeFailed,
				$"{name} fails: nothing published ({h.Order})");
			Check(h.Calls.Count(c => c == "drop") == 1 && h.Dropped == TerrarianStartBefore.GaveUp && h.DroppedTouched && h.Calls[^1] == "drop",
				$"{name} fails: the previous state (read before the prepare) is given back once, last ({h.Order})");
		}
		// A creation that stopped before the engine (no collision for the place): refused, only the prepare is undone.
		h = new FakeHost { CreateFail = "terrain too complex", CreateResult = PartnerCreation.NotStarted, BeforeNow = TerrarianStartBefore.GaveUp };
		outcome = TerrarianStart.Run(h, HostPlan(true), out notice, out _);
		Check(outcome == TerrarianStartOutcome.Refused && h.Publishes == 0 && h.Order == "player,arena,before,prepare,create,drop" && !h.DroppedTouched
			&& h.Dropped == TerrarianStartBefore.GaveUp && notice == TerrarianStart.NoticeFailed,
			"a creation that never touched the engine: refused, the engine left as it was (" + h.Order + ")");
		h = new FakeHost { Missing = 2 };
		TerrarianStart.Run(h, HostPlan(true), out _, out _);
		Check(!h.Calls.Contains("detach"), "a missing partner stops before slot 0 is taken out");

		// Success: the engine first, the publication last.
		h = new FakeHost();
		outcome = TerrarianStart.Run(h, HostPlan(true), out notice, out _);
		Check(outcome == TerrarianStartOutcome.Started && h.Order == "player,arena,before,prepare,create,missing,detach,publish" && h.PublishedPartners && notice == null,
			"with partners: checks, creation, check of every partner, slot 0 out, then publish (" + h.Order + ")");
		// Every Start is a new match: the partners are created again, never reused.
		TerrasmashMatchPlan same = HostPlan(true);
		h = new FakeHost();
		TerrarianStart.Run(h, same, out _, out _);
		TerrarianStart.Run(h, same, out _, out _);
		Check(h.Calls.Count(c => c == "create") == 2 && h.Publishes == 2, "two Starts with the same picks create the partners twice (a fresh match each)");
		// A fighter P1's plan is not this transaction.
		h = new FakeHost();
		var fighter = HostPlan(true);
		fighter.Role[0] = MatchParticipant.MeleeFighter;
		fighter.CharKinds[0] = 8;
		Check(TerrarianStart.Run(h, fighter, out _, out _) == TerrarianStartOutcome.Refused && h.Calls.Count == 0, "a fighter P1 never runs the Terrarian's start");
	}

	// ------------------------------------------------------------------ controllers

	static GamepadSample S(float lx = 0f, GamepadButtons b = GamepadButtons.None)
		=> new() { Connected = true, LeftX = lx, Buttons = b };

	static void Pads()
	{
		Check(TerrarianPads.FilterActive(true, true, true) && !TerrarianPads.FilterActive(true, true, false) && !TerrarianPads.FilterActive(true, false, true)
			&& !TerrarianPads.FilterActive(false, true, true), "the filter: in a world, P1 the Terrarian, partners playing");
		for (int i = 0; i < 4; i++)
			Check(TerrarianPads.SourceOf(i, false, 2, true) == TerrarianPads.VanillaSource.Real, $"no filter: Terraria reads controller {i} itself (as before)");
		Check(TerrarianPads.SourceOf(0, true, 2, true) == TerrarianPads.VanillaSource.P1 && TerrarianPads.SourceOf(1, true, 2, true) == TerrarianPads.VanillaSource.None
			&& TerrarianPads.SourceOf(2, true, 2, true) == TerrarianPads.VanillaSource.None && TerrarianPads.SourceOf(3, true, 2, true) == TerrarianPads.VanillaSource.None,
			"the filter: Terraria's index 0 is P1's controller (the mod's read), every other index is disconnected");
		Check(TerrarianPads.SourceOf(0, true, -1, false) == TerrarianPads.VanillaSource.None && TerrarianPads.SourceOf(0, true, 1, false) == TerrarianPads.VanillaSource.None,
			"P1 on the keyboard, or P1's controller gone: Terraria sees no controller");

		// Astra review 3, H1: FNA lists [a third pad nobody picked, P2, P1]. P1 and P2 rest, the third pad presses A. Nothing learned before.
		// What Terraria reads (the loop takes the first connected index) must be P1's own controller: no A.
		GamepadSample[] mod = { S(0f), S(0f), S(0f, GamepadButtons.A), default };   // the mod's numbering: P1 = 0, P2 = 1, the third pad = 2
		GamepadSample[] fnaOrder = { mod[2], mod[1], mod[0], default };
		var seen = FirstConnected(i => Terraria(i, true, 0, mod, fnaOrder));
		Check(seen.Connected && (seen.Buttons & GamepadButtons.A) == 0, "a third, non-participating pad that FNA lists first never reaches the Terrarian");
		var unfiltered = FirstConnected(i => Terraria(i, false, 0, mod, fnaOrder));
		Check((unfiltered.Buttons & GamepadButtons.A) != 0, "control: without the filter Terraria would read the third pad's A");
		// A Steam Input duplicate of P1's pad that lags behind (it still shows an A P1 already let go): never read, it is not port 0's pad.
		GamepadSample[] lag = { S(0f), S(0f), S(0f, GamepadButtons.A), default };
		Check((FirstConnected(i => Terraria(i, true, 0, lag, new[] { lag[2], lag[0], lag[1], default })).Buttons & GamepadButtons.A) == 0,
			"a lagging duplicate of P1's pad cannot replay a press P1 released");
		// P1's own press arrives, whatever FNA's order.
		GamepadSample[] press = { S(0.9f, GamepadButtons.A | GamepadButtons.DPadLeft), S(-0.5f), default, default };
		var mine = FirstConnected(i => Terraria(i, true, 0, press, new[] { press[1], press[0], default, default }));
		Check((mine.Buttons & GamepadButtons.A) != 0 && mine.LeftX > 0.8f, "P1's own press and stick reach the Terrarian, wherever FNA lists his pad");

		// Astra review 4, R4-1: P1's controller 0 is unplugged; P2 holds 1; a third pad (2) nobody picked is connected and pressing A.
		// The setup's own rule (a fighter's) lends port 0 the first free connected pad: the third one. The Terrarian must get none.
		int partnersMask = 1 << 1;
		bool[] connected = { false, true, true, false };
		int lent = -1;
		for (int i = 0; i < 4 && lent < 0; i++)
			if (connected[i] && (partnersMask & (1 << i)) == 0)
				lent = i;
		Check(lent == 2, "control: the fighter's lending rule would give port 0 the third pad");
		// Round 7: P1's link is his DEVICE (#7 here), P2's is #8, the third pad is #9.
		var p1Links = new PadLinks();
		p1Links.Confirm(new long[] { 7, 8, 0, 0 }, new[] { 0, 1, -1, -1 }, new[] { true, true, false, false }, new[] { true, true, false, false });
		int confirmed = p1Links.ReadIndex(0, new View(0, 8, 9, 0));
		GamepadSample[] after = { default, S(0f), S(0f, GamepadButtons.A), default };
		var seenAfter = FirstConnected(i => Terraria(i, true, confirmed, after, after));
		Check(confirmed == -1 && !seenAfter.Connected, "P1's confirmed controller unplugged: the Terrarian gets no controller, not the third pad");
		Check(p1Links.ReadIndex(0, new View(7, 8, 9, 0)) == 0 && p1Links.ReadIndex(0, new View(9, 8, 7, 0)) == 2,
			"P1 reads his device wherever it is (another reader numbers it otherwise); the index alone means nothing");
		Check(p1Links.ReadIndex(1, new View(9, 0, 7, 8)) == 3 && (p1Links.TakenSlots(new View(9, 0, 7, 8)) & 1) == 0,
			"P2 reads his own device wherever it is; the third pad is nobody's");

		// FNA's own view of one read (GamePad.GetState(PlayerIndex): IndependentAxes), from the constants of the installed FNA.dll.
		Check(TerrarianPads.ExcludeAxisDeadZone(0.2f, TerrarianPads.LeftDeadZone) == 0f && TerrarianPads.ExcludeAxisDeadZone(-0.2f, TerrarianPads.LeftDeadZone) == 0f,
			"inside the left dead zone (7849/32768) an axis is 0");
		Check(Math.Abs(TerrarianPads.ExcludeAxisDeadZone(0.62f, TerrarianPads.LeftDeadZone) - (0.62f - 7849f / 32768f) / (1f - 7849f / 32768f)) < 1e-6f
			&& Math.Abs(TerrarianPads.ExcludeAxisDeadZone(-1f, TerrarianPads.LeftDeadZone) + 1f) < 1e-6f, "outside it, FNA's rescale (the full tilt stays 1)");
		var view = TerrarianPads.ToVanilla(new GamepadSample { Connected = true, LeftX = 0.2f, LeftY = -1f, RightX = 0.26f, RightY = 0.5f, LeftTrigger = 0.1f, RightTrigger = 1f,
			Buttons = GamepadButtons.A | GamepadButtons.Start | GamepadButtons.DPadUp | GamepadButtons.RightShoulder });
		Check(view.LeftX == 0f && Math.Abs(view.LeftY + 1f) < 1e-6f && view.RightX == 0f && view.RightY > 0f && view.LeftTrigger == 0f && Math.Abs(view.RightTrigger - 1f) < 1e-6f,
			"the view: the right stick's own dead zone (8689/32768), the triggers' (30/255)");
		Check(view.Buttons == (0x1000 | 0x10 | 0x1 | 0x200) && view.DPadUp && !view.DPadDown, "the view's buttons carry XInput's bits, which are XNA's (A 0x1000, Start 0x10, D-pad 1..8)");

		Check(TerrarianPads.BlockAllVanillaPads(true, false) && !TerrarianPads.BlockAllVanillaPads(true, true) && !TerrarianPads.BlockAllVanillaPads(false, false),
			"without the IL filter, partners playing: no controller reaches Terraria at all");
		// Astra review 3, H2: the fallback holds in Terraria's options window and with Direct Controller Input off too.
		Check(TerrarianPads.ShouldCapture(false, false, optionsOpen: true, fancyUi: false, direct: true, anyConnected: true, 0, false, filterActive: true, filterInstalled: false),
			"no IL filter, partners playing, the options window open: the controllers stay away from Terraria");
		Check(TerrarianPads.ShouldCapture(false, false, false, fancyUi: true, direct: false, anyConnected: true, 0, false, true, false),
			"... in a fancy UI and with Direct Controller Input off as well");
		Check(!TerrarianPads.ShouldCapture(false, false, optionsOpen: true, false, true, true, 0, false, filterActive: true, filterInstalled: true),
			"with the filter installed the options window reads P1's controller (through the filter)");
		Check(!TerrarianPads.ShouldCapture(false, false, true, false, true, true, 0, matchActive: true, filterActive: false, filterInstalled: false),
			"a fighter: the options window gives Terraria the controllers, as before");
		Check(TerrarianPads.ShouldCapture(false, false, false, false, true, true, 0, matchActive: true, filterActive: false, filterInstalled: true)
			&& TerrarianPads.ShouldCapture(false, false, false, false, true, true, 1, false, false, true), "a fighter, or a screen holding the pads: captured, as before");
		Check(!TerrarianPads.ShouldCapture(false, gameMenu: true, false, false, true, true, 1, true, true, false)
			&& !TerrarianPads.ShouldCapture(false, false, false, false, true, anyConnected: false, 1, true, filterActive: false, filterInstalled: true),
			"Terraria's menus, or (a fighter) no controller: nothing to capture, as before");
		// Astra review 4, R4-2: the mod's reader reports no controller (SDL's grace window, a failed read) while FNA may see one.
		Check(TerrarianPads.ShouldCapture(false, false, false, false, true, anyConnected: false, 0, false, filterActive: true, filterInstalled: false),
			"no IL filter, partners playing, the mod's reader sees no controller: Terraria still reads none");
		Check(!TerrarianPads.ForwardsStart(true, false) && !TerrarianPads.ForwardsStart(false, true) && TerrarianPads.ForwardsStart(false, false),
			"a pad's Start is not forwarded as the pause inside the options window or a fancy UI");

		Check(TerrarianPads.Slot0Pad(true, 1, 0) == 0 && TerrarianPads.Slot0Pad(true, 1, -1) == -1, "slot 0 out: P1's current assignment, never the last pad the fighter read");
		Check(TerrarianPads.Slot0Pad(false, 1, 0) == 1, "slot 0 a fighter: the pad it read this tick");
		Check(TerrarianPads.PartnerPad(1, TerrarianPads.Slot0Pad(true, 1, -1)) == 1, "the stale case: the fighter's last pad went to P2, P1 is on the keyboard: P2 reads it");
		Check(TerrarianPads.PartnerPad(0, 0) == -1 && TerrarianPads.PartnerPad(-1, 0) == -1 && TerrarianPads.PartnerPad(2, 0) == 2, "a partner never reads slot 0's player's controller");
	}

	// ------------------------------------------------------------------ round 7 (Astra review 6, R6-1 and R6-2; the user's decision): each controller is its REAL device

	/// <summary>
	/// A desk of controllers behind the real SystemGamepadSource, the real PadIdentifier and the real MeleeGamepads: what XInput's
	/// slots and FNA's slots hold, by name ("P1@steam" is P1's controller seen as Steam's virtual pad: it presses what P1 presses), what
	/// each API says of each entry (XInputGetCapabilitiesEx's ids and Steam slot, GetGUIDEXT), Steam's file, a clock and the focus.
	/// </summary>
	sealed class Desk
	{
		public readonly string[] XInput = new string[4], Fna = new string[4];
		public readonly Dictionary<string, (ushort vid, ushort pid, uint slot)> XIds = new();   // missing: XInputGetCapabilitiesEx fails (xinput1_3)
		public readonly Dictionary<string, string> Guid = new();   // missing: GetGUIDEXT says "xinput"
		public readonly Dictionary<string, GamepadButtons> Held = new();   // by physical controller (the name before '@')
		public readonly Dictionary<string, Func<GamepadSample, GamepadSample>> Shape = new();   // by physical controller: its saved mapping, its triggers
		public string SteamFile = "";
		public bool XInputAvailable = true, Focused = true, Throw;
		public long Ms = 1000;
		public int Asked;
		ulong _tick;

		public Desk()
		{
			MeleeGamepads.Source = new SystemGamepadSource(() => XInputAvailable, TryX, TryF, () => Ms);
			MeleeGamepads.Identifier = new PadIdentifier(XIdsOf, GuidOf, () => SteamVirtualPads.Parse(SteamFile));
			MeleeGamepads.ClockMs = () => Ms;
			MeleeGamepads.Focused = () => Focused;
			MeleeGamepads.Log = null;
			MeleeGamepads.ResetForTests();
		}

		bool XIdsOf(int i, out ushort vid, out ushort pid, out uint unk2, out ushort flags)
		{
			Asked++;
			vid = pid = flags = 0;
			unk2 = 0;
			if (XInput[i] == null || !XIds.TryGetValue(XInput[i], out var x))
				return false;
			vid = x.vid;
			pid = x.pid;
			unk2 = x.slot;
			return true;
		}

		string GuidOf(int i)
		{
			Asked++;
			return Fna[i] != null && Guid.TryGetValue(Fna[i], out string g) ? g : "xinput";
		}

		bool TryX(int i, out GamepadSample s) => Read(XInput, i, out s);

		bool TryF(int i, out GamepadSample s) => Read(Fna, i, out s);

		bool Read(string[] slots, int i, out GamepadSample s)
		{
			s = default;
			if (Throw)
				throw new InvalidOperationException("a failed read");
			if (slots[i] == null)
				return false;
			string physical = slots[i].Split('@')[0];
			s = new GamepadSample { Connected = true, Buttons = Held.TryGetValue(physical, out var b) ? b : GamepadButtons.None };
			if (Shape.TryGetValue(physical, out var shape))
				s = shape(s);
			return true;
		}

		/// <summary>n game ticks of 16 ms, one read each.</summary>
		public void Ticks(int n = 1)
		{
			for (int k = 0; k < n; k++)
			{
				Ms += 16;
				MeleeGamepads.Poll(++_tick);
			}
		}

		/// <summary>The named controller presses these buttons for a tick and lets go (it was used).</summary>
		public void Press(string device, GamepadButtons b)
		{
			Held[device] = b;
			Ticks();
			Held.Remove(device);
			Ticks();
		}

		public long Device(int index) => MeleeGamepads.DeviceAt(index);
	}

	/// <summary>The character screen's Start (CssSystem's PadStartLinks): per port -2 = no human player, -1 = no controller (P1 on the keyboard), else its index.</summary>
	static PadLinks StartLinks(params int[] index)
	{
		var devices = new long[4];
		var indices = new[] { -1, -1, -1, -1 };
		var plays = new bool[4];
		var with = new bool[4];
		for (int p = 0; p < index.Length && p < 4; p++)
		{
			plays[p] = index[p] >= -1;
			with[p] = index[p] >= 0;
			indices[p] = with[p] ? index[p] : -1;
			devices[p] = with[p] ? MeleeGamepads.ConfirmableDevice(index[p]) : 0;
		}
		var links = new PadLinks();
		links.Confirm(devices, indices, plays, with);
		return links;
	}

	/// <summary>One tick of GamepadCapture's filter (LocalPads.StepTerrarianPad): the links step; what Terraria reads for the Terrarian.</summary>
	static GamepadSample Tick(PadLinks links, out PadLinks.Change change, out int port)
	{
		var held = new GamepadButtons[4];
		var mod = new GamepadSample[4];
		for (int i = 0; i < 4; i++)
		{
			mod[i] = MeleeGamepads.Get(i);
			held[i] = PadLinks.HeldOn(mod[i], MeleeGamepads.IdentityOf(i).IsGameCube);
		}
		change = links.Step(MeleeGamepads.Devices, held, out port);
		int pad = links.ReadIndex(0, MeleeGamepads.Devices);
		return FirstConnected(i => Terraria(i, true, pad, mod, mod));
	}

	static GamepadSample Tick(PadLinks links) => Tick(links, out _, out _);

	/// <summary>What a partner's fighter reads (LocalPads.Feed next to the Terrarian).</summary>
	static GamepadSample PartnerReads(PadLinks links, int port)
	{
		int i = links.ReadIndex(port, MeleeGamepads.Devices);
		return i >= 0 ? MeleeGamepads.Get(i) : default;
	}

	static int Index(PadLinks links, int port) => links.IndexOf(port, MeleeGamepads.Devices);

	/// <summary>Ticks with the filter stepping each one: the tick (1-based) a link happened on, or -1; <paramref name="who"/> the port linked.</summary>
	static int HoldFor(Desk d, PadLinks links, int ticks, out int who)
	{
		who = -1;
		for (int k = 1; k <= ticks; k++)
		{
			d.Ticks();
			Tick(links, out var change, out int port);
			if (change == PadLinks.Change.Linked)
			{
				who = port;
				return k;
			}
		}
		return -1;
	}

	static int HoldFor(Desk d, PadLinks links, int ticks) => HoldFor(d, links, ticks, out _);

	/// <summary>P1's Xbox One pad (045E:02FF) on XInput 0 and P2's 8BitDo (2DC8:3106) on XInput 1, both used; the Start links them.</summary>
	static Desk TwoOnXInput(out PadLinks links)
	{
		var d = new Desk();
		d.XInput[0] = "P1";
		d.XInput[1] = "P2";
		d.XIds["P1"] = (0x045E, 0x02FF, 0);
		d.XIds["P2"] = (0x2DC8, 0x3106, 0);
		d.Ticks(3);
		d.Press("P1", GamepadButtons.A);
		d.Press("P2", GamepadButtons.A);
		links = StartLinks(0, 1);
		return d;
	}

	static void Identities()
	{
		var fna = PadIdentity.FromFnaGuid("c82d0631");
		Check(fna.Origin == PadOrigin.Fna && fna.Known && fna.VendorId == 0x2DC8 && fna.ProductId == 0x3106 && fna.RealKey == "2dc8:3106" && !fna.IsNintendo,
			"FNA's GUID c82d0631 is 2DC8:3106 (SDL's little-endian ids, as in the user's client.log)");
		Check(PadIdentity.FromFnaGuid("7e050920").IsNintendo && PadIdentity.FromFnaGuid("7e050920").RealProductId == 0x2009 && PadIdentity.FromFnaGuid("79004418").IsGameCube,
			"a Switch Pro (057E:2009) is Nintendo; a Mayflash adapter (0079:1844) is GameCube");
		Check(!PadIdentity.FromFnaGuid("xinput").Known && !PadIdentity.FromFnaGuid("").Known && !PadIdentity.FromFnaGuid(null).Known && !PadIdentity.FromFnaGuid("zz000000").Known,
			"\"xinput\", nothing or garbage: identity unknown");
		var sdlSteam = PadIdentity.FromFnaGuid("de28ff11");
		Check(sdlSteam.IsSteamVirtual && !sdlSteam.Known, "Steam's virtual pad seen through SDL: its real controller is unknown (no Steam slot there)");
		var steam = SteamVirtualPads.Parse("[slot 0]\r\nname=Pro Controller\r\nVID=0x057e\r\nPID=8201\r\ntype=switchpro\r\nhandle=0x10\r\n[slot 0]\r\nVID=0x045e\r\n[slot 2]\r\nVID=0x054c\r\nPID=0x0ce6\r\n");
		Check(steam.Count == 2 && steam[0].VendorId == 0x057E && steam[0].ProductId == 8201 && steam[0].Handle == 16 && steam[0].Type == "switchpro" && steam[0].Name == "Pro Controller"
			&& steam[2].ProductId == 0x0CE6 && steam[2].Type == null, "Steam's file: CRLF, hex and decimal, the first block of a slot wins, a slot without a type");
		Check(SteamVirtualPads.Parse("").Count == 0 && SteamVirtualPads.Parse(null).Count == 0, "an empty Steam file (as the user's is without a game open): no slots");
		var strict = SteamVirtualPads.Parse("[slot 0]\nVID=0x057e\n[slot 1]\nVID=65537\nPID=0x2009\n[slot 2]\nVID=0x057e\nPID=0x2009\nhandle=zz\n"
			+ "[slot 3]\nVID=0x045e\nPID=0x02ff\n[slot x]\nVID=0x054c\nPID=0x0ce6\n[slot 4]\nVID=0\nPID=0x2009\n");
		Check(strict.Count == 1 && strict.ContainsKey(3) && strict[3].VendorId == 0x045E && strict[3].ProductId == 0x02FF,
			"R7-4: only complete, sound blocks count (no PID, VID 65537, a broken handle, VID 0 are dropped), and the fields under a malformed header never reach slot 3");
		Check(!PadIdentity.FromXInput(0x045E, 0, 0, 0, null).Known && !PadIdentity.FromFnaGuid("5e040000").Known, "R7-4: a vendor or a product of 0 is no identity");
		var virt = PadIdentity.FromXInput(0x28DE, 0x11FF, 0, 0, steam);
		Check(virt.IsSteamVirtual && virt.Known && virt.VendorId == 0x28DE && virt.RealKey == "057e:2009" && virt.IsNintendo && virt.SteamSlot == 0 && virt.SteamHandle == 16 && virt.SteamType == "switchpro",
			"Steam's virtual pad of slot 0 is the Switch Pro its slot names (IsNintendo for the next task)");
		Check(!PadIdentity.FromXInput(0x28DE, 0x11FF, 5, 0, steam).Known && PadIdentity.FromXInput(0x28DE, 0x11FF, 5, 0, steam).IsSteamVirtual,
			"a Steam slot the file does not name: a virtual pad of an unknown controller");
		Check(PadIdentity.FromXInput(0, 0, 0, XInputNative.CapsWireless, null).RealKey == "045e:028e", "a wireless pad with product 0: the wireless 360 receiver, as SDL reads it");
		var xbox = PadIdentity.FromXInput(0x045E, 0x02FF, 0, 0, null);
		Check(xbox.Origin == PadOrigin.XInput && xbox.Known && !xbox.IsSteamVirtual && !xbox.IsNintendo && xbox.SteamSlot == -1, "a native XInput Xbox One pad");
		Check(xbox.SameAs(PadIdentity.FromXInput(0x045E, 0x02FF, 0, 0, null)) && !xbox.SameAs(PadIdentity.FromXInput(0x2DC8, 0x3106, 0, 0, null))
			&& !xbox.SameAs(PadIdentity.FromFnaGuid("5e04ff02")) && !PadIdentity.Unknown().SameAs(PadIdentity.Unknown()),
			"the same identity: the same ids through the same API; unknown is never the same");
		Check(!virt.SameAs(PadIdentity.FromXInput(0x28DE, 0x11FF, 0, 0, SteamVirtualPads.Parse("[slot 0]\nVID=0x057e\nPID=0x2009\ntype=switchpro\nhandle=0x11\n"))),
			"Steam's virtual pad of the same slot with another handle: another controller");
		Check(System.Runtime.InteropServices.Marshal.SizeOf<XInputNative.XInputCapabilitiesEx>() == 32
			&& (int)System.Runtime.InteropServices.Marshal.OffsetOf<XInputNative.XInputCapabilitiesEx>("VendorId") == 20
			&& (int)System.Runtime.InteropServices.Marshal.OffsetOf<XInputNative.XInputCapabilitiesEx>("ProductId") == 22
			&& (int)System.Runtime.InteropServices.Marshal.OffsetOf<XInputNative.XInputCapabilitiesEx>("Unk2") == 28,
			"XInputGetCapabilitiesEx's struct: 32 bytes, the ids at 20 and 22, Steam's slot at 28 (SDL_xinput.h)");

		// The list's generation (the strict rule of an unknown identity) on its own.
		var w = new DeviceListWatch();
		long t = 0, g = w.Observe(GamepadRoute.XInput, 0b11, t);
		Check(w.Observe(GamepadRoute.XInput, 0b11, t += 16) == g && w.Observe(GamepadRoute.XInput, 0b11, t += DeviceListWatch.UnobservedGapMs) == g,
			"the same reader and the same controllers, read within a second: the same generation");
		Check(w.Observe(GamepadRoute.Fna, 0b11, t += 16) != g, "the reader switched, the same indices connected: a new generation");
		g = w.Generation;
		Check(w.Observe(GamepadRoute.Fna, 0b01, t += 16) != g, "a controller less: a new generation");
		g = w.Generation;
		w.Missed();
		Check(w.Observe(GamepadRoute.Fna, 0b01, t += 16) != g, "a read missed: a new generation");
		g = w.Generation;
		Check(w.Observe(GamepadRoute.Fna, 0b01, t += DeviceListWatch.UnobservedGapMs + 1) != g, "more than a second unread: a new generation");
		g = w.Generation;
		Check(w.Observe(GamepadRoute.Fna, 0b01, t - 100) != g, "the clock went back: a new generation");
	}

	static void Devices()
	{
		Identities();
		const GamepadButtons A = GamepadButtons.A;

		// R6-1: the reader switches from XInput to FNA, whose order is the other way round (P2 = 0, P1 = 1). Both identities are known.
		var d = TwoOnXInput(out var links);
		d.Fna[0] = "P2";
		d.Fna[1] = "P1";
		d.Guid["P1"] = "5e04ff02";
		d.Guid["P2"] = "c82d0631";
		Check(links.DeviceOf(0) != 0 && links.DeviceOf(1) != 0 && links.DeviceOf(0) != links.DeviceOf(1), "setup: the Start links P1's Xbox pad and P2's 8BitDo, two devices");
		d.XInputAvailable = false;
		d.Held["P2"] = A;
		d.Ticks(3);
		var seen = Tick(links, out var change, out _);
		Check(MeleeGamepads.Route == GamepadRoute.Fna && (MeleeGamepads.Get(0).Buttons & A) != 0 && Index(links, 0) == 1 && Index(links, 1) == 0,
			"R6-1: after the switch each player's device moved to its new index by its identity (P1 to FNA 1, P2 to FNA 0)");
		Check(seen.Connected && (seen.Buttons & A) == 0 && change == PadLinks.Change.None, "the Terrarian reads his own controller (not P2's A) and nobody lost his: no notice");
		Check((PartnerReads(links, 1).Buttons & A) != 0 && MeleeGamepads.DeviceAt(1) == links.DeviceOf(0),
			"P2's fighter reads P2's controller, pressing A (control: the plan's index for P2, 1, is P1's controller on FNA)");
		d.Held.Clear();
		d.Held["P1"] = A;
		d.Ticks();
		Check((Tick(links).Buttons & A) != 0 && (PartnerReads(links, 1).Buttons & A) == 0, "P1's A reaches the Terrarian, never P2's fighter");
		d.Held.Clear();
		d.Held["P2"] = PadLinks.Gesture;
		Check(HoldFor(d, links, 60) == -1 && Index(links, 0) == 1, "P2's LB + RB takes nothing: nobody lost his controller");

		// The same switch when FNA cannot tell who is who ("xinput" GUIDs): the strict rule, and the character screen.
		d = TwoOnXInput(out links);
		d.Fna[0] = "P2";
		d.Fna[1] = "P1";
		d.XInputAvailable = false;
		d.Ticks(3);
		Tick(links, out change, out _);
		Check(Index(links, 0) == -1 && Index(links, 1) == -1 && change == PadLinks.Change.Several,
			"identities unknown after the switch: both players lose their controllers, and the notice sends them to the character screen");
		d.Held["P1"] = A;
		d.Ticks();
		Check(!Tick(links).Connected && !PartnerReads(links, 1).Connected, "R6-1: P1's controller drives nobody (P2's fighter never reads it)");
		d.Held["P1"] = PadLinks.Gesture;
		bool p1Links = HoldFor(d, links, 60) != -1;
		d.Held.Clear();
		d.Held["P2"] = PadLinks.Gesture;
		Check(!p1Links && HoldFor(d, links, 60) == -1, "two players without a controller: neither P1's nor P2's LB + RB links anything (whose is whose?)");

		// R6-2: during a 0.6 s stall P1's controller is replaced at the same index by another model, which presses A.
		d = TwoOnXInput(out links);
		d.XInput[0] = "foreign";
		d.XIds["foreign"] = (0x057E, 0x2009, 0);
		d.Held["foreign"] = A;
		d.Ms += 600;
		d.Ticks();
		Check(MeleeGamepads.Route == GamepadRoute.XInput && MeleeGamepads.ConnectedMask == 0b11 && (MeleeGamepads.Get(0).Buttons & A) != 0,
			"control: the same reader and indices after the stall (round 6 kept P1's link: R6-2)");
		var foreign = Tick(links, out change, out int port);
		Check(Index(links, 0) == -1 && !foreign.Connected && change == PadLinks.Change.Unlinked && port == 0,
			"R6-2: another controller at P1's index after the stall is not his: no controller, and the notice tells P1 how to link one");
		d = TwoOnXInput(out links);
		d.Ms += 600;
		d.Ticks();
		Check(Index(links, 0) == 0 && Tick(links, out change, out _).Connected && change == PadLinks.Change.None, "the same controller after a 0.6 s stall: still P1's");
		d.Ms += 1500;
		d.Ticks();
		Check(Index(links, 0) == 0 && Tick(links, out change, out _).Connected && change == PadLinks.Change.None, "and after a 1.5 s stall");

		// Alt-tab: the inputs are neutral without the focus; the same controller is P1's again when he comes back, another one is not.
		d = TwoOnXInput(out links);
		d.Focused = false;
		d.Held["P1"] = A;
		d.Ticks(60);
		Check(MeleeGamepads.IsConnected(0) && (MeleeGamepads.Get(0).Buttons & A) == 0, "without the focus the inputs are neutral and the controllers stay connected");
		d.Focused = true;
		d.Ticks();
		var back = Tick(links, out change, out _);
		Check(Index(links, 0) == 0 && (back.Buttons & A) != 0 && change == PadLinks.Change.None, "back from alt-tab with the same controller: P1 keeps it, no notice");
		d.Focused = false;
		d.Ticks(10);
		d.XInput[0] = "foreign";
		d.XIds["foreign"] = (0x0E6F, 0x02A1, 0);
		d.Ticks(10);
		d.Focused = true;
		d.Ticks();
		Check(Index(links, 0) == -1 && MeleeGamepads.IsConnected(0), "another model at P1's index after alt-tab: not his");

		// Other controllers come and go: P1 keeps his (round 6 unlinked him every time).
		d = TwoOnXInput(out links);
		d.XInput[2] = "third";
		d.XIds["third"] = (0x045E, 0x0B12, 0);
		d.Ticks(40);
		d.XInput[2] = null;
		d.Ticks(3);
		d.XInput[1] = null;
		d.Ticks(3);
		Tick(links, out change, out port);
		Check(Index(links, 0) == 0 && Tick(links).Connected && change == PadLinks.Change.Unlinked && port == 1,
			"a third controller plugged and unplugged, P2's dropped: P1 keeps his; the notice is P2's");

		// A failed read and the reader's own wait (FNA's controllers not yet explained by XInput) are no departure.
		d = TwoOnXInput(out links);
		d.Throw = true;
		d.Ticks();
		d.Throw = false;
		d.Ticks();
		Check(Index(links, 0) == 0, "a failed read: the same controllers after it, P1 keeps his");
		d = new Desk();
		d.Fna[0] = "P1";
		d.Fna[1] = "P2";
		d.Guid["P1"] = "4c05e60c";   // a DualSense through SDL
		d.Guid["P2"] = "c82d0631";
		d.Ticks(40);
		d.Press("P1", A);
		d.Press("P2", A);
		links = StartLinks(0, 1);
		d.Fna[2] = "third";
		d.Guid["third"] = "5e04ff02";
		d.Ticks(10);
		bool hidden = MeleeGamepads.ConnectedMask == 0;
		d.Ticks(40);
		Check(hidden && MeleeGamepads.Route == GamepadRoute.Fna && Index(links, 0) == 0 && Index(links, 1) == 1,
			"a third SDL controller: while the reader waits for XInput every controller reads absent, and after it P1 and P2 keep theirs");

		// An unknown identity (xinput1_3 has no XInputGetCapabilitiesEx): linked all the same, and the strict rule.
		d = new Desk();
		d.XInput[0] = "P1";
		d.XInput[1] = "P2";
		d.Ticks(3);
		d.Press("P1", A);
		d.Press("P2", A);
		links = StartLinks(0, 1);
		Check(Index(links, 0) == 0 && !MeleeGamepads.IdentityOf(0).Known, "identity unknown: P1 is linked to the device the reader watched");
		d.XInput[2] = "third";
		d.Ticks(40);
		Check(Index(links, 0) == -1, "identity unknown: any change of the controller list ends it (the strict rule)");
		d = new Desk();
		d.XInput[0] = "P1";
		d.Ticks(3);
		d.Press("P1", A);
		links = StartLinks(0);
		d.Focused = false;
		d.Ticks(5);
		d.Focused = true;
		d.Ticks();
		Check(Index(links, 0) == -1, "identity unknown: alt-tab ends it too");

		// Steam Input: P1's Xbox One pad natively on XInput 0 and as Steam's virtual pad (Steam slot 0) on 1 (the user's duplicate); P2's
		// DualSense only through Steam (slot 1) on 2. The copy is NOT merged (R7-3): it is told apart by what it does.
		d = new Desk();
		d.SteamFile = "[slot 0]\r\nname=Xbox One\r\nVID=0x045e\r\nPID=0x02ff\r\ntype=xboxone\r\nhandle=11\r\n[slot 1]\r\nname=DualSense\r\nVID=0x054c\r\nPID=0x0ce6\r\ntype=ps5\r\nhandle=12\r\n";
		d.XInput[0] = "P1";
		d.XInput[1] = "P1@steam";
		d.XInput[2] = "P2@steam";
		d.XIds["P1"] = (0x045E, 0x02FF, 0);
		d.XIds["P1@steam"] = (0x28DE, 0x11FF, 0);
		d.XIds["P2@steam"] = (0x28DE, 0x11FF, 1);
		d.Ticks(3);
		d.Press("P1", A);
		d.Press("P2", A);
		Check(d.Device(0) != 0 && d.Device(1) != 0 && d.Device(0) != d.Device(1) && d.Device(2) != d.Device(0) && d.Device(2) != d.Device(1),
			"R7-3: P1's pad and its Steam copy stay two devices (the same model proves nothing); P2's DualSense is a third");
		var ds = MeleeGamepads.IdentityOf(2);
		Check(ds.IsSteamVirtual && ds.VendorId == 0x28DE && ds.ProductId == 0x11FF && ds.RealKey == "054c:0ce6" && ds.SteamType == "ps5" && !ds.IsNintendo,
			"Steam's virtual pad on index 2 names the real DualSense (the shared identity a later task reads)");
		links = StartLinks(1, 2);
		Check(Index(links, 0) == 1 && (links.TakenSlots(MeleeGamepads.Devices) & 0b111) == 0b110, "P1 holds the index he used at the Start (Steam's copy), P2 his; the native one is nobody's");
		d.Held["P1"] = A;
		d.Ticks();
		Check((Tick(links).Buttons & A) != 0 && (PartnerReads(links, 1).Buttons & A) == 0, "P1's A reaches the Terrarian, never P2's fighter");
		d.XInput[0] = d.XInput[1] = null;
		d.Held.Clear();
		d.Ticks();
		Tick(links, out change, out port);
		Check(Index(links, 0) == -1 && change == PadLinks.Change.Unlinked && port == 0, "P1's controller unplugged: both copies are gone, and so is his link");
		d.XInput[0] = "P1";
		d.XInput[1] = "P1@steam";
		d.Ticks(40);
		d.Held["P1"] = PadLinks.Gesture;
		int at = HoldFor(d, links, 40, out int linkedPort);
		Check(at == PadLinks.HoldTicks && linkedPort == 0 && Index(links, 0) == 0, "his LB + RB shows on both copies, which repeat each other button for button: one controller, linked again (the lower index)");
		d.Held.Clear();
		d.XInput[2] = null;
		d.Ticks();
		Tick(links, out change, out port);
		Check(change == PadLinks.Change.Unlinked && port == 1, "P2's DualSense gone: P2 is the only player without a controller");
		d.Held["P1"] = PadLinks.Gesture;
		Check(HoldFor(d, links, 60) == -1 && Index(links, 1) == -1 && Index(links, 0) == 0,
			"P1 holding LB + RB (his hotbar) never hands the free Steam copy of his controller to P2: it repeats a taken controller");
		d.Held.Clear();

		// R7-3, the counterexample: two Xbox One pads, one native and one through Steam (another handle), two players.
		d = new Desk();
		d.SteamFile = "[slot 0]\r\nVID=0x045e\r\nPID=0x02ff\r\ntype=xboxone\r\nhandle=21\r\n";
		d.XInput[0] = "X1";
		d.XInput[1] = "X2@steam";
		d.XIds["X1"] = (0x045E, 0x02FF, 0);
		d.XIds["X2@steam"] = (0x28DE, 0x11FF, 0);
		d.Ticks(3);
		d.Press("X1", A);
		d.Press("X2", A);
		links = StartLinks(0, 1);
		Check(links.DeviceOf(0) != 0 && links.DeviceOf(1) != 0 && links.DeviceOf(0) != links.DeviceOf(1),
			"R7-3: two Xbox One pads, one native and one through Steam: two devices, two players (round 7 merged them and refused P2)");
		d.Held["X2"] = A;
		d.Ticks();
		Check((Tick(links).Buttons & A) == 0 && (PartnerReads(links, 1).Buttons & A) != 0, "the second pad's A drives P2 only");

		// R7-2: Steam's slot 0 gets another controller (another handle) while its virtual pad stays connected: another device at once.
		d = new Desk();
		d.SteamFile = "[slot 0]\r\nVID=0x057e\r\nPID=0x2009\r\ntype=switchpro\r\nhandle=31\r\n";
		d.XInput[0] = "PA@steam";
		d.XInput[1] = "P2";
		d.XIds["PA@steam"] = (0x28DE, 0x11FF, 0);
		d.XIds["P2"] = (0x2DC8, 0x3106, 0);
		d.Ticks(3);
		d.Press("PA", A);
		links = StartLinks(0, -2);
		d.SteamFile = "[slot 0]\r\nVID=0x057e\r\n";   // Steam writing its file: the block is incomplete for a read
		d.Ticks();
		Check(Index(links, 0) == 0, "Steam's file unreadable for a read (no break): nothing shows a change, P1 keeps his controller");
		d.SteamFile = "[slot 0]\r\nVID=0x057e\r\nPID=0x2009\r\ntype=switchpro\r\nhandle=32\r\n";
		d.Ticks();
		Check(MeleeGamepads.ConnectedMask == 0b11 && Index(links, 0) == -1, "R7-2: Steam names another controller (another handle) behind P1's virtual pad, which never left: not his any more");
		d = new Desk();
		d.SteamFile = "[slot 0]\r\nVID=0x057e\r\nPID=0x2009\r\ntype=switchpro\r\nhandle=31\r\n";
		d.XInput[0] = "PA@steam";
		d.XIds["PA@steam"] = (0x28DE, 0x11FF, 0);
		d.Ticks(3);
		d.Press("PA", A);
		links = StartLinks(0);
		d.SteamFile = "";
		d.Ms += 600;
		d.Ticks();
		Check(Index(links, 0) == -1, "after a stall Steam's file says nothing: the old answer is not taken as proof, P1 links his controller again");

		// Steam's file checked at every read: read again when its stamp moved; nothing (never the old slots) while it is written or on an error.
		DateTime stamp = new DateTime(2026, 10, 23, 0, 0, 0, DateTimeKind.Utc);
		byte[] content = System.Text.Encoding.UTF8.GetBytes("[slot 0]\nVID=0x057e\nPID=0x2009\nhandle=31\n");
		int reads = 0;
		bool fail = false, writing = false;
		var file = new SteamPadFile((out DateTime fileStamp, out long fileLength) =>
		{
			fileStamp = stamp;
			fileLength = content.Length;
			return true;
		}, () =>
		{
			reads++;
			if (fail)
				throw new IOException("a failed read");
			return writing ? content.Take(content.Length - 4).ToArray() : content;
		});
		file.Check();
		file.Check();
		Check(file.Current.Count == 1 && file.Current[0].Handle == 31 && reads == 1, "Steam's file: parsed once, not read again while its stamp stays");
		content = System.Text.Encoding.UTF8.GetBytes("[slot 0]\nVID=0x057e\nPID=0x2009\nhandle=32\n");
		stamp = stamp.AddSeconds(1);
		file.Check();
		Check(file.Current.Count == 1 && file.Current[0].Handle == 32 && reads == 2, "its stamp moved: read again at once (no cache of seconds)");
		stamp = stamp.AddSeconds(1);
		writing = true;
		file.Check();
		Check(file.Current.Count == 0, "read while Steam writes it (fewer bytes than its length): no slots, not the old ones");
		writing = false;
		file.Check();
		Check(file.Current.Count == 1 && file.Current[0].Handle == 32, "the next read gets it whole");
		stamp = stamp.AddSeconds(1);
		fail = true;
		file.Check();
		Check(file.Current.Count == 0, "an error reading it: no slots, not the old ones");
		fail = false;

		// R7-1: P1's controller replaced at the same index between two reads 0.2 s apart (no break): asked at every read, so not his.
		d = TwoOnXInput(out links);
		d.XInput[0] = "foreign";
		d.XIds["foreign"] = (0x057E, 0x2009, 0);
		d.Held["foreign"] = A;
		d.Ms += 184;
		d.Ticks();
		Check(MeleeGamepads.Route == GamepadRoute.XInput && MeleeGamepads.ConnectedMask == 0b11 && (MeleeGamepads.Get(0).Buttons & A) != 0,
			"control: no break (0.2 s), the same reader and indices (round 7 kept P1's link: R7-1)");
		var swapped = Tick(links, out change, out port);
		Check(Index(links, 0) == -1 && !swapped.Connected && change == PadLinks.Change.Unlinked && port == 0,
			"R7-1: another controller at P1's index 0.2 s later is not his: asked at every read, whatever the time");
		int asked = d.Asked;
		d.Ticks(10);
		Check(d.Asked - asked == 20, "every read asks both connected controllers' identities");
		d = TwoOnXInput(out links);
		d.XIds.Remove("P1");
		d.Ticks();
		Check(Index(links, 0) == 0, "no answer for one read (no break): nothing shows a change, P1 keeps his controller");
		d.XIds["P1"] = (0x045E, 0x02FF, 0);
		d.Ticks();
		Check(Index(links, 0) == 0, "the answer back, the same controller: still his");
		d.XIds.Remove("P1");
		d.Ms += 600;
		d.Ticks();
		Check(Index(links, 0) == -1, "no answer after a stall: the device is not kept");

		d = new Desk();
		d.XInput[0] = "P1@steam";
		d.XInput[1] = "P2";
		d.XIds["P1@steam"] = (0x28DE, 0x11FF, 0);
		d.XIds["P2"] = (0x2DC8, 0x3106, 0);
		d.Ticks(3);
		d.Press("P1", A);
		links = StartLinks(0, -2);
		d.Focused = false;
		d.Ticks(5);
		d.Focused = true;
		d.Ticks();
		Check(!MeleeGamepads.IdentityOf(0).Known && MeleeGamepads.IdentityOf(0).IsSteamVirtual && Index(links, 0) == -1,
			"Steam's virtual pad without Steam's file: its real controller is unknown, so alt-tab ends the link (the strict rule)");

		// The Start links only a device its holder used since it became that device.
		d = new Desk();
		d.XInput[0] = "P1";
		d.XInput[1] = "P2";
		d.XIds["P1"] = (0x045E, 0x02FF, 0);
		d.XIds["P2"] = (0x2DC8, 0x3106, 0);
		d.Ticks(3);
		d.Press("P1", A);
		d.XInput[2] = "third";
		d.XIds["third"] = (0x045E, 0x0B12, 0);
		d.Ticks(40);
		d.Press("P2", GamepadButtons.Start);
		Check(MeleeGamepads.ConfirmableDevice(0) != 0, "a controller plugged since P1 used his: it is still the device he used (round 6 refused it)");
		d.XInput[0] = null;
		d.Ticks();
		d.XInput[0] = "P1";
		d.Ticks(40);
		Check(MeleeGamepads.IsConnected(0) && MeleeGamepads.ConfirmableDevice(0) == 0, "unplugged and plugged back: a new device nobody used yet");
		d.Press("P1", GamepadButtons.B);
		Check(MeleeGamepads.ConfirmableDevice(0) != 0, "P1 presses a button: his again");

		// Partners: P2 loses his controller and links it again; the linking hold; P1's controller is never P2's.
		d = TwoOnXInput(out links);
		d.XInput[1] = null;
		d.Ticks();
		Tick(links, out change, out port);
		Check(change == PadLinks.Change.Unlinked && port == 1 && !PartnerReads(links, 1).Connected, "P2's controller unplugged: his fighter reads nothing and the notice names P2");
		d.XInput[1] = "P2";
		d.Ticks(40);
		d.Held["P1"] = PadLinks.Gesture;
		Check(HoldFor(d, links, 40) == -1 && Index(links, 0) == 0, "P1's LB + RB (his controller is taken) never goes to P2");
		d.Held.Clear();
		d.Held["P2"] = PadLinks.Gesture;
		Check(HoldFor(d, links, PadLinks.HoldTicks - 1) == -1, "29 ticks: not yet");
		d.Held.Remove("P2");
		d.Ticks();
		Tick(links);
		d.Held["P2"] = PadLinks.Gesture;
		Check(HoldFor(d, links, 40, out linkedPort) == PadLinks.HoldTicks && linkedPort == 1 && Index(links, 1) == 1, "P2 holds LB + RB for 30 ticks: his controller is linked again");
		d.Ticks();
		Tick(links);
		Check(!PartnerReads(links, 1).Connected, "the linking hold never reaches his fighter: nothing until both buttons are let go");
		d.Held["P2"] = A;
		d.Ticks();
		Tick(links);
		Check((PartnerReads(links, 1).Buttons & A) != 0, "let go and pressed again: P2's A reaches his fighter");
		d.XInput[1] = null;
		d.Ticks();
		Tick(links);
		d.XInput[1] = "P2";
		d.XInput[2] = "third";
		d.XIds["third"] = (0x045E, 0x0B12, 0);
		d.Ticks(40);
		d.Held.Clear();
		d.Held["P2"] = d.Held["third"] = PadLinks.Gesture;
		Check(HoldFor(d, links, 60) == -1, "two free controllers holding at once: nothing linked");

		// astra-m1: ... and with a controller set up in Controllers (its mapping has no LB), a GameCube one or a joystick only its mapping reads.
		var profile = new ControllerProfile { Bindings = new ControlBinding[ControllerProfile.Count] };
		for (int i = 0; i < 4; i++)
			profile.Bindings[i] = new ControlBinding(ControlKind.Button, i, 0);   // A, B, X, Y: attack, special, jump, grab
		profile.Bindings[ControllerProfile.Shield] = new ControlBinding(ControlKind.Axis, 4, 1);   // LT; the second shield skipped
		profile.Bindings[ControllerProfile.Pause] = new ControlBinding(ControlKind.Button, 6, 0);
		profile.Bindings[ControllerProfile.MoveX] = new ControlBinding(ControlKind.Axis, 0, 1);
		profile.Bindings[ControllerProfile.MoveY] = new ControlBinding(ControlKind.Axis, 1, 1);
		Check(profile.Valid, "setup: a saved mapping without the second shield");
		GamepadSample Mapped(GamepadSample s)
		{
			var raw = new ControllerRawInput();
			raw.FromXInput(s);
			PadPhysical own = PadPhysical.Of(s);
			s = profile.Sample(raw, new short[32], gameCube: false);
			s.Physical = own;
			return s;
		}
		static GamepadSample Shields(GamepadSample s) => new() { Connected = true, ActionMapped = true, HasTriggerSwitches = true, LeftTrigger = 1f, LeftTriggerSwitch = true, RightTrigger = 0.8f };
		static GamepadSample Triggers(GamepadSample s) => new() { Connected = true, LeftTrigger = 1f, RightTrigger = 1f };
		int Relink(string what, ushort vid, ushort pid, GamepadButtons press, Func<GamepadSample, GamepadSample> shape, out int who)
		{
			d = TwoOnXInput(out links);
			d.XInput[1] = null;
			d.Ticks();
			Tick(links, out change, out port);
			Check(change == PadLinks.Change.Unlinked && port == 1, what + ": P2 lost his controller");
			d.XInput[1] = "P2";
			d.XIds["P2"] = (vid, pid, 0);
			d.Shape["P2"] = shape;
			d.Held["P2"] = press;
			d.Ticks(40);
			int at = HoldFor(d, links, 40, out who);
			Check(at < 0 || !PartnerReads(links, 1).Connected, what + ": the linking hold does not reach his fighter");
			d.Shape.Remove("P2");
			d.Held.Remove("P2");
			d.Ticks();
			Tick(links);
			Check(at < 0 || PartnerReads(links, 1).Connected, what + ": let go, he plays");
			return at;
		}
		Check(Relink("a controller set up", 0x2DC8, 0x3106, PadLinks.Gesture, Mapped, out linkedPort) == PadLinks.HoldTicks && linkedPort == 1 && Index(links, 1) == 1,
			"a controller set up in Controllers: its own LB + RB for 30 ticks links it again");
		Check(Relink("a joystick only its mapping reads", 0x2DC8, 0x3106, GamepadButtons.None, Shields, out linkedPort) == PadLinks.HoldTicks && linkedPort == 1,
			"a joystick only its mapping can read: both shields for 30 ticks link it again");
		Check(Relink("a GameCube controller", 0x057E, 0x0337, GamepadButtons.None, Triggers, out linkedPort) == PadLinks.HoldTicks && linkedPort == 1,
			"a GameCube controller: L + R, its triggers, for 30 ticks link it again");
		// astra-r2: its Z arrives as RB; its L and R are told by what it is, not by the letters shown
		static GamepadSample LandZ(GamepadSample s) => new() { Connected = true, Buttons = GamepadButtons.RightShoulder, LeftTrigger = 1f };
		static GamepadSample Adapter(GamepadSample s) => new() { Connected = true, ActionMapped = true, GameCubeTriggerUnits = true, Buttons = GamepadButtons.RightShoulder, LeftTrigger = 1f };
		foreach (var (what, shape) in new (string, Func<GamepadSample, GamepadSample>)[] { ("through SDL", LandZ), ("on Nintendo's adapter", Adapter) })
			Check(Relink("a GameCube controller " + what, 0x057E, 0x0337, GamepadButtons.None, shape, out _) == -1, "a GameCube controller " + what + ": L + Z links nothing");
		PadFacesOptions.Publish(false, PadFacesOptions.SteamNintendoLayout);
		Check(Relink("a GameCube controller without its own letters", 0x057E, 0x0337, GamepadButtons.None, Triggers, out linkedPort) == PadLinks.HoldTicks && linkedPort == 1,
			"a GameCube controller, Own letters off: L + R link it too");
		PadFacesOptions.Publish(true, PadFacesOptions.SteamNintendoLayout);
		Check(Relink("a normal controller", 0x2DC8, 0x3106, GamepadButtons.None, Triggers, out _) == -1,
			"a normal controller: LT + RT link nothing, only LB + RB, as before");

		// P1 on the keyboard never has a controller to lose; the Start links a device once; a dropped port frees its device.
		d = new Desk();
		d.XInput[0] = "P2";
		d.XIds["P2"] = (0x2DC8, 0x3106, 0);
		d.XInput[1] = "spare";
		d.XIds["spare"] = (0x045E, 0x02FF, 0);
		d.Ticks(3);
		d.Press("P2", A);
		links = StartLinks(-1, 0);
		d.Held["spare"] = PadLinks.Gesture;
		bool kbLinked = false, kbNotice = false;
		for (int k = 0; k < 60; k++)
		{
			d.Ticks();
			Tick(links, out change, out port);
			kbLinked |= change == PadLinks.Change.Linked;
			kbNotice |= change != PadLinks.Change.None;
		}
		Check(!kbLinked && !kbNotice && Index(links, 0) == -1 && !Tick(links).Connected, "P1 on the keyboard: no controller, no notice, no link");
		var twice = new PadLinks();
		twice.Confirm(new long[] { 7, 7, 0, 0 }, new[] { 0, 1, -1, -1 }, new[] { true, true, false, false }, new[] { true, true, false, false });
		Check(twice.DeviceOf(0) == 7 && twice.DeviceOf(1) == 0, "one device, one player: the device already P1's is not linked to P2 too");
		var dropped = new PadLinks();
		dropped.Confirm(new long[] { 7, 8, 0, 0 }, new[] { 0, 1, -1, -1 }, new[] { true, true, false, false }, new[] { true, true, false, false });
		dropped.Drop(0b10);
		Check(!dropped.Plays(1) && dropped.DeviceOf(1) == 0 && dropped.LostPorts(new View(7, 8, 0, 0)) == 0, "a port a partial rebuild closed holds nothing and is not missing a controller");
		MeleeGamepads.Focused = null;
		MeleeGamepads.Identifier = null;
		MeleeGamepads.ResetForTests();
	}

	/// <summary>A fixed device on each index (tests of PadLinks alone).</summary>
	sealed class View : IPadDeviceView
	{
		readonly long[] _d;

		public View(params long[] devices) => _d = devices;

		public long DeviceAt(int index) => index >= 0 && index < _d.Length ? _d[index] : 0;

		public PadIdentity IdentityAt(int index) => PadIdentity.Unknown();
	}

	/// <summary>What Terraria's GetState(index) answers: the real FNA device, or (filter) P1's controller as the mod read it, or nothing.</summary>
	static GamepadSample Terraria(int fnaIndex, bool filter, int p1Pad, GamepadSample[] mod, GamepadSample[] fnaOrder)
	{
		switch (TerrarianPads.SourceOf(fnaIndex, filter, p1Pad, p1Pad >= 0 && p1Pad < mod.Length && mod[p1Pad].Connected))
		{
			case TerrarianPads.VanillaSource.Real:
				return fnaOrder[fnaIndex];
			case TerrarianPads.VanillaSource.P1:
				var v = TerrarianPads.ToVanilla(mod[p1Pad]);
				return new GamepadSample { Connected = true, LeftX = v.LeftX, LeftY = v.LeftY, RightX = v.RightX, RightY = v.RightY,
					LeftTrigger = v.LeftTrigger, RightTrigger = v.RightTrigger, Buttons = (GamepadButtons)v.Buttons };
			default:
				return default;
		}
	}

	/// <summary>PlayerInput.GamePadInput's loop: the first connected index 0..3.</summary>
	static GamepadSample FirstConnected(Func<int, GamepadSample> get)
	{
		for (int i = 0; i < 4; i++)
		{
			GamepadSample s = get(i);
			if (s.Connected)
				return s;
		}
		return default;
	}

	// ------------------------------------------------------------------ a failed start gives the match that was up back (fake engine)

	/// <summary>
	/// One DLL holding one match (a creation replaces it), the C# side the session keeps (each slot's fighter and place), the life
	/// snapshot (each slot's damage) and "the next creation is a new match". A rebuild re-creates from the C# side: the place where it
	/// was when the session still knows it, else the spawn point (0); the life when the snapshot has it and the creation is not a new
	/// match, else 0. That is how EngineSession, CpuDummies.ForCreation and MatchLife behave.
	/// </summary>
	sealed class FakeEngine : ITerrarianUndoHost
	{
		public readonly Dictionary<int, (int Kind, float X, float Damage)> Dll = new();
		public bool Slot0Out, GaveUp, Released, FailRebuild;
		public readonly HashSet<int> Refuse = new();
		public Dictionary<int, (int Kind, float X)> Mirror = new();
		public Dictionary<int, float> Life = new();
		public bool Fresh;
		public TerrasmashMatchPlan Published;
		// what the start kept before it touched anything
		public Dictionary<int, (int Kind, float X)> SavedMirror;
		public Dictionary<int, float> SavedLife;
		public bool SavedSlot0Out;
		public readonly List<string> Calls = new();

		public void Keep()
		{
			SavedMirror = new Dictionary<int, (int, float)>(Mirror);
			SavedLife = new Dictionary<int, float>(Life);
			SavedSlot0Out = Slot0Out;
		}

		/// <summary>The attempt: the DLL re-initialised with other fighters, a new match, the snapshot forgotten.</summary>
		public void Attempt()
		{
			Dll.Clear();
			Dll[0] = (8, 0f, 0f);
			Dll[1] = (11, 8f, 0f);
			Mirror = new() { [0] = (8, 0f), [1] = (11, 8f) };
			Life = new();
			Fresh = false;
		}

		public bool HadFighters => SavedMirror != null && SavedMirror.Count > 0;
		public void DropAttempt() { Calls.Add("drop"); Dll.Clear(); Mirror = new(); }
		public void PutBackBefore() { Calls.Add("put-back"); Mirror = new(SavedMirror); Life = new(SavedLife); Fresh = false; Slot0Out = SavedSlot0Out; }

		/// <summary>Like EngineSession.Spawn: a refused slot is skipped and the creation still succeeds.</summary>
		void Rebuild(bool slot0)
		{
			Dll.Clear();
			foreach (var (slot, f) in Mirror)
			{
				if ((slot == 0 && !slot0) || Refuse.Contains(slot))
					continue;
				Dll[slot] = (f.Kind, f.X, !Fresh && Life.TryGetValue(slot, out float d) ? d : 0f);
			}
		}

		/// <summary>The host's check after the rebuild (EngineDriver's LostSinceBefore): the real TerrarianStart.MissingAfterRebuild.</summary>
		int Lost()
		{
			var before = new SlotView[4];
			var now = new SlotView[4];
			for (int s = 1; s < 4; s++)
			{
				if (SavedMirror.TryGetValue(s, out var w))
					before[s] = new SlotView(true, w.Kind, true, false, s);
				if (Dll.TryGetValue(s, out var n))
					now[s] = new SlotView(true, n.Kind, true, false, s);
			}
			return TerrarianStart.MissingAfterRebuild(before, now);
		}

		public int RebuildFighterMatch()
		{
			Calls.Add("rebuild-fighter");
			if (FailRebuild)
			{
				GaveUp = true;
				return -1;
			}
			Rebuild(true);
			return Lost();
		}

		public int RebuildPartners()
		{
			Calls.Add("rebuild-partners");
			if (FailRebuild)
				return -1;
			Rebuild(false);
			if (Dll.Count == 0)
				return -1;
			Slot0Out = true;
			return Lost();
		}

		public void PublishWithout(int missingSlots) { Calls.Add("without"); Published = TerrarianStart.PlanWithout(Published, missingSlots); }

		/// <summary>The rebuild from whatever the C# side holds now (the swapped-slot case).</summary>
		public int RebuildFighterMatchAfterDrop()
		{
			Rebuild(true);
			return Lost();
		}

		public void GiveUpAgain(string why) { Calls.Add("give-up"); GaveUp = true; }
		public void ReleaseEngine() { Calls.Add("release"); Released = true; Dll.Clear(); }
		public void PublishTerrarianAlone() { Calls.Add("alone"); Published = TerrarianStart.AlonePlan(Published); }
	}

	static void Undo()
	{
		// P1 Fox at 37 %, P2 Luigi at 55 % 8 u away, P3 Kirby at 10 % 8 u the other way: a Terrasmash match with partners.
		var fighter = new FakeEngine();
		fighter.Dll[0] = (12, 0f, 37f);
		fighter.Dll[1] = (2, 8f, 55f);
		fighter.Dll[2] = (4, -8f, 10f);
		fighter.Mirror = new() { [0] = (12, 0f), [1] = (2, 8f), [2] = (4, -8f) };
		fighter.Life = new() { [0] = 37f, [1] = 55f, [2] = 10f };
		var before = new Dictionary<int, (int, float, float)>(fighter.Dll);
		fighter.Keep();
		fighter.Attempt();
		string done = TerrarianStart.Undo(fighter, TerrarianStartBefore.Fighter, "detach refused", touched: true);
		Check(Same(fighter.Dll, before) && !fighter.GaveUp, "a failed start after the creation: P1's fighter and both partners are back, same fighters, places and damage (" + done + ")");
		var noPutBack = new FakeEngine { Mirror = new() { [0] = (12, 0f) }, Life = new() { [0] = 37f } };
		noPutBack.Dll[0] = (12, 0f, 37f);
		noPutBack.Keep();
		noPutBack.Attempt();
		noPutBack.RebuildFighterMatch();   // without PutBackBefore
		Check(noPutBack.Dll[0].Damage == 0f && noPutBack.Dll[0].Kind != 12, "control: rebuilding from what the attempt left loses the fighter and its damage (the old fault)");

		// The Terrarian next to Luigi (55 %): the start fails, Luigi comes back with his damage, slot 0 stays out, the plan unchanged.
		var terr = new FakeEngine { Slot0Out = true, Published = Hosted(true) };
		terr.Dll[1] = (2, 8f, 55f);
		terr.Mirror = new() { [0] = (8, 0f), [1] = (2, 8f) };
		terr.Life = new() { [1] = 55f };
		var terrBefore = new Dictionary<int, (int, float, float)>(terr.Dll);
		TerrasmashMatchPlan published = terr.Published;
		terr.Keep();
		terr.Attempt();
		TerrarianStart.Undo(terr, TerrarianStartBefore.TerrarianWithPartners, "a partner was refused", touched: true);
		Check(Same(terr.Dll, terrBefore) && terr.Slot0Out && ReferenceEquals(terr.Published, published) && TerrarianStart.HasPartners(terr.Published),
			"the Terrarian's partners are rebuilt where they were with their damage; slot 0 stays out; the plan is the one that was up");
		// ... and when even that fails: P1 alone, and the published plan says so (never a plan with partners that do not exist).
		var lost = new FakeEngine { Slot0Out = true, Published = Hosted(true), FailRebuild = true };
		lost.Mirror = new() { [0] = (8, 0f), [1] = (2, 8f) };
		lost.Keep();
		lost.Attempt();
		TerrarianStart.Undo(lost, TerrarianStartBefore.TerrarianWithPartners, "refused", touched: true);
		Check(lost.Released && lost.Dll.Count == 0 && lost.Published != null && !TerrarianStart.HasPartners(lost.Published) && TerrarianStart.IsHost(lost.Published),
			"the partners cannot be rebuilt: no session, and the published plan is the Terrarian alone");
		var failFighter = new FakeEngine { FailRebuild = true, Mirror = new() { [0] = (12, 0f) } };
		failFighter.Keep();
		failFighter.Attempt();
		TerrarianStart.Undo(failFighter, TerrarianStartBefore.Fighter, "refused", touched: true);
		Check(failFighter.GaveUp, "a fighter that cannot be rebuilt: the engine gives up (the C# fighter, as for any failed creation)");

		// Nothing touched: nothing rebuilt; a give-up the prepare took back is given up again.
		var untouched = new FakeEngine();
		untouched.Dll[0] = (12, 0f, 37f);
		var u0 = new Dictionary<int, (int, float, float)>(untouched.Dll);
		TerrarianStart.Undo(untouched, TerrarianStartBefore.Fighter, "terrain", touched: false);
		Check(Same(untouched.Dll, u0) && untouched.Calls.Count == 0, "a creation that never started: the match that was up is untouched");
		var gave = new FakeEngine();
		TerrarianStart.Undo(gave, TerrarianStartBefore.GaveUp, "terrain", touched: false);
		Check(gave.GaveUp && gave.Calls.SequenceEqual(new[] { "give-up" }), "untouched after a give-up: given up again, nothing else");
		var gave2 = new FakeEngine();
		TerrarianStart.Undo(gave2, TerrarianStartBefore.GaveUp, "refused", touched: true);
		Check(gave2.GaveUp && gave2.Calls.SequenceEqual(new[] { "drop", "give-up" }), "touched after a give-up: the attempt goes, given up again");
		var none = new FakeEngine();
		none.Keep();
		TerrarianStart.Undo(none, TerrarianStartBefore.Fighter, "refused", touched: true);
		Check(!none.Calls.Contains("rebuild-fighter"), "no fighter before the Start: nothing to rebuild (the next tick creates P1's as it would have)");
		var alone = new FakeEngine();
		TerrarianStart.Undo(alone, TerrarianStartBefore.TerrarianAlone, "refused", touched: true);
		Check(alone.Released && alone.Calls.SequenceEqual(new[] { "drop", "release" }), "the Terrarian alone before: no session after");

		// Astra review 4, R4-3: the rebuild loses P3 (the DLL refuses its slot; the creation still "succeeds"). That is no recovery:
		// the report says PARTIAL, P1 and P2 play on, and the published plan stops naming P3.
		var partial = new FakeEngine { Published = FighterPlan() };
		partial.Dll[0] = (12, 0f, 37f);
		partial.Dll[1] = (2, 8f, 55f);
		partial.Dll[2] = (4, -8f, 10f);
		partial.Mirror = new() { [0] = (12, 0f), [1] = (2, 8f), [2] = (4, -8f) };
		partial.Life = new() { [0] = 37f, [1] = 55f, [2] = 10f };
		partial.Keep();
		partial.Attempt();
		partial.Refuse.Add(2);
		string partialDone = TerrarianStart.Undo(partial, TerrarianStartBefore.Fighter, "detach refused", touched: true);
		Check(partialDone.StartsWith("PARTIAL") && partial.Calls.Contains("without") && partial.Dll.ContainsKey(1) && !partial.Dll.ContainsKey(2)
			&& partial.Dll[1].Damage == 55f, "a rebuild that loses P3 is reported PARTIAL; P2 is back with his damage (" + partialDone + ")");
		Check(partial.Published.Kinds[2] == PortKind.Closed && partial.Published.CharKinds[2] < 0 && partial.Published.Kinds[1] == PortKind.Human
			&& partial.Published.CharKinds[1] == 2 && partial.Published.PadOf[1] == 1, "... and the published plan names P1 and P2 only (P2 keeps his controller)");
		var swapped = new FakeEngine { Published = FighterPlan() };
		swapped.Mirror = new() { [0] = (12, 0f), [1] = (2, 8f) };
		swapped.Keep();
		swapped.Attempt();
		swapped.SavedMirror[1] = (2, 8f);
		swapped.Mirror = new() { [0] = (12, 0f), [1] = (9, 8f) };   // the slot comes back holding another fighter
		swapped.SavedLife = new();
		swapped.FailRebuild = false;
		var lostSwap = swapped.RebuildFighterMatchAfterDrop();
		Check(lostSwap == (1 << 1), "a slot that comes back with another fighter is not the participant that was there");
		var partialTerr = new FakeEngine { Slot0Out = true, Published = Hosted(true) };
		partialTerr.Published.Kinds[2] = PortKind.Human;
		partialTerr.Published.CharKinds[2] = 4;
		partialTerr.Published.Role[2] = MatchParticipant.MeleeFighter;
		partialTerr.Mirror = new() { [0] = (8, 0f), [1] = (2, 8f), [2] = (4, -8f) };
		partialTerr.Life = new() { [1] = 55f, [2] = 10f };
		partialTerr.Keep();
		partialTerr.Attempt();
		partialTerr.Refuse.Add(2);
		string terrDone = TerrarianStart.Undo(partialTerr, TerrarianStartBefore.TerrarianWithPartners, "refused", touched: true);
		Check(terrDone.StartsWith("PARTIAL") && partialTerr.Slot0Out && partialTerr.Dll.ContainsKey(1) && !partialTerr.Released
			&& TerrarianStart.HasPartners(partialTerr.Published) && partialTerr.Published.Kinds[2] == PortKind.Closed && TerrarianStart.IsHost(partialTerr.Published),
			"the Terrarian's rebuild loses P3: PARTIAL, P2 stays next to the Terrarian, the plan names P2 only (" + terrDone + ")");

		// MissingAfterRebuild itself.
		var b = new SlotView[4];
		b[1] = new SlotView(true, 2, true, false, 1);
		b[2] = new SlotView(true, 4, true, false, 2);
		var a = new SlotView[4];
		a[1] = new SlotView(true, 2, true, false, 1);
		Check(TerrarianStart.MissingAfterRebuild(b, a) == (1 << 2), "slot 2 gone: missing");
		a[2] = new SlotView(true, 4, false, true, 2);
		Check(TerrarianStart.MissingAfterRebuild(b, a) == (1 << 2), "slot 2 back as a CPU dummy instead of the human: missing");
		a[2] = new SlotView(true, 4, true, false, 3);
		Check(TerrarianStart.MissingAfterRebuild(b, a) == (1 << 2), "slot 2 back for another port: missing");
		a[2] = new SlotView(true, 4, true, false, 2);
		Check(TerrarianStart.MissingAfterRebuild(b, a) == 0, "everybody back as they were: nothing missing");
		Check(TerrarianStart.MissingAfterRebuild(new SlotView[4], new SlotView[4]) == 0, "nobody before: nothing missing");

		// AlonePlan itself.
		TerrasmashMatchPlan full = Hosted(true);
		full.Kinds[2] = PortKind.Human;
		full.CharKinds[2] = 4;
		full.Role[2] = MatchParticipant.MeleeFighter;
		TerrasmashMatchPlan solo = TerrarianStart.AlonePlan(full);
		Check(solo != null && !ReferenceEquals(solo, full) && TerrarianStart.IsHost(solo) && !TerrarianStart.HasPartners(solo) && solo.Kinds[1] == PortKind.Closed
			&& solo.Mode == TerrasmashMode.Terrasmash && TerrarianStart.HasPartners(full), "AlonePlan: a copy with the partners' doors closed, the original untouched");
		full.PadOf[0] = 3;
		full.PadOf[1] = 1;
		TerrasmashMatchPlan without = TerrarianStart.PlanWithout(full, 1 << 2);
		Check(without.PadOf[0] == 3 && without.PadOf[1] == 1 && without.PadOf[2] == -1 && without.Kinds[1] == PortKind.Human && without.Kinds[2] == PortKind.Closed,
			"PlanWithout keeps the controllers the Start confirmed (P1's own included), closing only the given ports");
	}

	static TerrasmashMatchPlan Hosted(bool partner) => HostPlan(partner);

	/// <summary>P1 Fox (pad 0) with P2 Luigi (pad 1) and P3 Kirby (pad 2): a Terrasmash fighter match with partners.</summary>
	static TerrasmashMatchPlan FighterPlan()
	{
		var plan = new TerrasmashMatchPlan { Mode = TerrasmashMode.Terrasmash };
		int[] kinds = { 12, 2, 4 };
		for (int i = 0; i < 3; i++)
		{
			plan.Kinds[i] = PortKind.Human;
			plan.CharKinds[i] = kinds[i];
			plan.Role[i] = MatchParticipant.MeleeFighter;
			plan.PadOf[i] = i;
		}
		return plan;
	}

	static bool Same(Dictionary<int, (int Kind, float X, float Damage)> a, Dictionary<int, (int, float, float)> b)
	{
		if (a.Count != b.Count)
			return false;
		foreach (var (k, v) in a)
			if (!b.TryGetValue(k, out var w) || !w.Equals(v))
				return false;
		return true;
	}

	// ------------------------------------------------------------------ the partners' lives and Percent KO with slot 0 out (H3, H4)

	static void Lives()
	{
		var life = new MatchLife();
		MatchLife.SlotReader partners = (int slot, out MeleeModesNative.MtbSlotMatch sm, out float percent) =>
		{
			sm = new MeleeModesNative.MtbSlotMatch { StocksLeft = 3 + slot };
			percent = slot * 10f;
			return slot != 3;
		};
		life.Keep(false, default, 0f, partners, 3, 8, 150, 4);
		Check(!life.TryGet(0, out _, out _) && life.TryGet(1, out var s1, out float p1) && s1.StocksLeft == 4 && p1 == 10f && life.TryGet(2, out _, out float p2) && p2 == 20f
			&& !life.TryGet(3, out _, out _) && life.HasLife, "slot 0 out: the partners' lives are kept, slot 0 is not in the snapshot");
		MatchLife copy = life.Copy();
		life.Forget();
		Check(!life.HasLife && copy.HasLife && copy.TryGet(2, out _, out float c2) && c2 == 20f, "a copy survives the attempt's ForgetLife");
		life.CopyFrom(copy);
		Check(life.HasLife && life.TryGet(1, out _, out float back) && back == 10f && life.Count == 2, "CopyFrom gives the snapshot back exactly");
		var withSlot0 = new MatchLife();
		withSlot0.Keep(true, new MeleeModesNative.MtbSlotMatch { StocksLeft = 2 }, 37f, partners, 3, 12, 150, 4);
		Check(withSlot0.TryGet(0, out var s0, out float p0) && s0.StocksLeft == 2 && p0 == 37f && withSlot0.Count == 3, "with slot 0 a fighter the snapshot holds it too, as before");

		int noted = 0, kept = 0;
		DetachedStep.Run(true, () => noted++, () => kept++);
		Check(noted == 1 && kept == 1, "slot 0 out, Percent rules: the partners' threshold KO is checked and their life kept on this step");
		DetachedStep.Run(false, () => noted++, () => kept++);
		Check(noted == 1 && kept == 2, "slot 0 out, stamina rules: no percent KO, the life is still kept");
	}

	// ------------------------------------------------------------------ Ready holds the Terrarian

	static void ReadyHold()
	{
		Check(TerrarianPick.HoldDuringReady(true, true) && !TerrarianPick.HoldDuringReady(true, false) && !TerrarianPick.HoldDuringReady(false, true),
			"Ready holds the Terrarian, and only during Ready");
		CssMatchStart.SetPadLock(true, nativeLockArmed: true);
		Check(CssMatchStart.TerrarianHeld && !CssMatchStart.InputLocked, "the engine's start lock armed: the fighters' pads go through, the Terrarian is still held");
		CssMatchStart.SetPadLock(true, nativeLockArmed: false);
		Check(CssMatchStart.TerrarianHeld && CssMatchStart.InputLocked, "no engine lock: both held");
		CssMatchStart.SetPadLock(false, false);
		Check(!CssMatchStart.TerrarianHeld && !CssMatchStart.InputLocked, "after Ready: nobody held");
	}

	// ------------------------------------------------------------------ drawing

	sealed class Rec : ICssCanvas
	{
		public readonly List<string> Lines = new();
		public bool Grey;
		public void Rect(float x, float y, float w, float h, CssColor c) { if (c.A == 137) Grey = true; }
		public void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom) { }
		public void Circle(float cx, float cy, float r, CssColor c) { }
		public void Ring(float cx, float cy, float r, float thickness, CssColor c) { }
		public void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c) { }
		public void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline) { if (s != null) Lines.Add(s); }
		public float TextWidth(string s, float sizePx) => Math.Max(1f, (s == null ? 0 : s.Length) * sizePx * 0.5f);
		public bool HasCell;
		public bool Image(string key, float x, float y, float w, float h, CssColor tint) => HasCell && key == CssTerrarianCell.Key;
		public void Clip(float x, float y, float w, float h) { }
		public void Unclip() { }
	}

	static void Paint()
	{
		int heads = 0;
		CssPainter.PaintTerrarianHead = (x, y, w, h) => { if (w > 0f && h > 0f) heads++; };
		try
		{
			var canvas = new Rec();
			var s = Screen(TerrasmashMode.Terrasmash, p1Cell: TerrarianPick.CellIndex);
			CssPainter.Draw(canvas, s, new CssView(0f, 0f, 1440f, 1080f), 1440, 1080);
			Check(heads == 1 && canvas.Lines.Contains(TerrarianPick.Label) && canvas.Lines.Contains(TerrarianPick.Badge),
				"the cell is drawn in a 4:3 view with the character's head, TERRARIAN and P1 ONLY");
			heads = 0;
			var melee = new Rec { HasCell = true };
			CssPainter.Draw(melee, Screen(TerrasmashMode.Terrasmash, p1Cell: Mario), new CssView(0f, 0f, 1920f, 1080f), 1920, 1080);
			Check(heads == 0 && !melee.Lines.Contains(TerrarianPick.Label) && !melee.Lines.Contains(TerrarianPick.Badge),
				"with the composed picture nothing of the stand-in is drawn over it");
			Check(!CssTerrarianCell.TryCompose(null, 1920, 1080, out _) && !CssTerrarianCell.TryCompose(new byte[1920 * 1080 * 4], 1920, 1080, out _)
				&& !CssTerrarianCell.TryCompose(new byte[64 * 64 * 4], 64, 64, out _), "another background composes nothing (the stand-in stays)");
			Check(CssTerrarianCell.PanelKey == CssPainter.PortraitKey(TerrarianPick.CellIndex, 0)
				&& CssTerrarianCell.ComposePanel().Length == CssTerrarianCell.PanelWidth * CssTerrarianCell.PanelHeight * 4, "the panel's picture answers to the Terrarian's own cell");
			var over = Screen(TerrasmashMode.Terrasmash, p1Cell: Mario, others: new[] { Fox });
			over.Ports[1].Present = true;
			over.Ports[1].CursorX = CellHandX;
			over.Ports[1].CursorY = CellHandY;
			var grey = new Rec();
			CssPainter.Draw(grey, over, new CssView(0f, 0f, 1920f, 1080f), 1920, 1080);
			Check(grey.Grey, "P2's hand over the cell greys it");
			var greyPicture = new Rec { HasCell = true };
			CssPainter.Draw(greyPicture, over, new CssView(0f, 0f, 1920f, 1080f), 1920, 1080);
			Check(greyPicture.Grey, "P2's hand greys the composed picture too");
			over.Ports[0].Present = true;
			over.Ports[0].CursorX = CellHandX;
			over.Ports[0].CursorY = CellHandY;
			var clear = new Rec();
			CssPainter.Draw(clear, over, new CssView(0f, 0f, 1920f, 1080f), 1920, 1080);
			Check(!clear.Grey, "with P1's hand over it as well, the cell is not grey (shared screen)");
		}
		finally
		{
			CssPainter.PaintTerrarianHead = null;
		}
	}

	// ------------------------------------------------------------------ glue no suite compiles (read as text; each check is shown to bite)

	static void Glue(string common)
	{
		string driver = File.ReadAllText(Path.Combine(common, "Engine", "EngineDriver.Selection.cs"));
		string css = File.ReadAllText(Path.Combine(common, "UI", "Css", "CssSystem.cs"));
		string capture = File.ReadAllText(Path.Combine(common, "Input", "GamepadCapture.cs"));
		string create = Between(driver, "CreateTerrarianPartners(Player p,", "internal static int MissingTerrarianPartners");
		Func<string, bool> staged = c => Order(c, "TerrasmashSystem.StageForCreation(plan)", "CpuDummies.ForCreation(", "MeleeModes.NoteNewLife();", "_session.Spawn(");
		Check(staged(create), "EngineDriver: the plan is staged, the partners worked out, the life made fresh, then the creation");
		Check(!staged(create.Replace("MeleeModes.NoteNewLife(); // tp1-fresh", "")), "glue control: without the fresh life the check fails");
		Func<string, bool> noPublish = c => c.Length > 0 && !c.Contains("TerrasmashSystem.Begin(") && !c.Contains("RaiseRecreate(");
		Check(noPublish(create), "EngineDriver: the creation publishes nothing and asks for no re-creation");
		Check(!noPublish(create + "TerrasmashSystem.Begin(plan);"), "glue control: a Begin inside the creation fails the check");
		string started = Between(css, "private static void OnStarted(CssSession s)", "_music?.FadeOut(30);");
		Func<string, bool> branch = c => Order(c, "TerrarianStart.IsHost(matchPlan)", "StartTerrarian(", "return;") && !c.Contains("TerrasmashSystem.Begin(");
		Check(branch(started), "CssSystem: a Terrarian Start branches off before anything of the fighter's Start runs");
		Check(!branch(started.Replace("TerrarianStart.IsHost(matchPlan)", "false")), "glue control: without the branch the check fails");
		string terr = Between(css, "private static void StartTerrarian(", "private sealed class TerrarianHost");
		Func<string, bool> late = c => Order(c, "TerrarianStart.Run(", "CssMatchStart.LastMatchPlan = matchPlan;") && !c.Contains("RaiseRecreate(");
		Check(late(terr), "CssSystem: the screen's last plan is written only after the transaction");
		Check(!late("CssMatchStart.LastMatchPlan = matchPlan;" + terr.Replace("CssMatchStart.LastMatchPlan = matchPlan;", "")), "glue control: writing the last plan first fails the check");
		Check(Regex.IsMatch(capture, @"UpdateVanillaFilter\(\);\s*bool capture = ShouldCapture\(\);"), "GamepadCapture: the filter is updated before the capture is decided");
		Check(capture.Contains("TerrarianPads.ShouldCapture(Main.dedServ, Main.gameMenu, Main.ingameOptionsWindow, Main.inFancyUI")
			&& !Regex.IsMatch(Between(capture, "private static bool ShouldCapture()", "// ------"), @"ingameOptionsWindow\s*\|\|"), "GamepadCapture: the capture is TerrarianPads.ShouldCapture (the fallback before the options window)");
		string pad = Between(capture, "public static GamePadState VanillaPadState(PlayerIndex index)", "private static ButtonState Pressed");
		Check(pad.Contains("TerrarianPads.SourceOf(") && pad.Contains("TerrarianPads.ToVanilla(MeleeGamepads.Get(_p1Pad).Unmapped())") && !pad.Contains("GetState(index, ") && !capture.Contains("FnaIndexOf"),
			"GamepadCapture: Terraria's index 0 is P1's controller as the mod read it; nothing guesses FNA's order");
		string modes = File.ReadAllText(Path.Combine(common, "Modes", "MeleeModes.cs"));
		string core = Between(modes, "private static bool AfterStepCore(EngineSession s)", "MeleeModesNative.ReadSlotMatch(0, out var sm)");
		Func<string, bool> h4 = c => Order(c, "if (s?.LocalDetached == true)", "DetachedStep.Run(AppliedRules == MatchRules.Percent, () => NotePlannedOverThreshold(s)", "KeepWithoutSlot0(");
		Check(h4(core), "MeleeModes: with slot 0 out the partners' percent KO and life run before slot 0 would be read (H4)");
		Check(!h4(core.Replace("() => NotePlannedOverThreshold(s)", "() => { }")), "glue control: a detached step without the partners' threshold fails the check");
		string undo = Between(driver, "private sealed class TerrarianUndoHost", "public void GiveUpAgain");
		Func<string, bool> h3 = c => Order(c, "public void PutBackBefore()", "_session?.RestoreSlots(_undo.Slots);", "MeleeModes.RestoreLifeForUndo(_undo.Life);", "CpuDummies.RestoreCreationRecord(_undo.Record);",
			"SpawnAt(_p, \"terrarian start undone\")", "freshLife: false");
		Check(h3(undo), "EngineDriver: the undo puts the fighters' C# side, their lives and the record back, then rebuilds (a resync's creation; the partners not fresh)");
		Check(!h3(undo.Replace("freshLife: false", "freshLife: true")), "glue control: rebuilding the partners as a new match fails the check");
		Func<string, bool> r43 = c => Order(Between(c, "public int RebuildFighterMatch()", "public int RebuildPartners()"), "SpawnAt(_p, \"terrarian start undone\")", "return LostSinceBefore();")
			&& Between(c, "private int LostSinceBefore()", "public void PublishWithout").Contains("TerrarianStart.MissingAfterRebuild(before, after)");
		Check(r43(driver), "EngineDriver: the fighter's rebuild is checked participant by participant after SpawnAt (R4-3)");
		Check(!r43(driver.Replace("return LostSinceBefore();", "return 0;")), "glue control: a rebuild that reports success without the check fails");
		int coreAt = capture.IndexOf("private static void UpdateVanillaFilterCore()", StringComparison.Ordinal);
		string filterCore = coreAt < 0 ? "" : capture.Substring(coreAt);
		Check(filterCore.Contains("_p1Pad = LocalPads.StepTerrarianPad(setup, plan, out PadLinks.Change change, out int changed);") && !filterCore.Contains("ResolveLocalPad")
			&& !filterCore.Contains("PadOf["), "GamepadCapture: the Terrarian's controller is his linked device, never ResolveLocalPad's lent one (R4-1) nor an index (R5-1, R6-1)");
		Check(Regex.IsMatch(capture, @"public override void OnWorldLoad\(\)[^\n]*ForgetTerrarianPad\(\);")
			&& Between(capture, "public override void OnWorldUnload()", "private static void ForgetTerrarianPad()").Contains("ForgetTerrarianPad();"),
			"GamepadCapture: a world loaded or left forgets the players' devices");
		string pads = File.ReadAllText(Path.Combine(common, "Engine", "LocalPads.cs"));
		Func<string, bool> r61 = c => Between(c, "public static int TerrarianPad(", "private static readonly GamepadButtons[] _held").Contains("Links.IndexOf(0, MeleeGamepads.Devices)")
			&& Regex.IsMatch(c, @"bool byDevice = s\.LocalDetached && TerrarianMatch\(plan\);[\s\S]*index = byDevice \? Links\.ReadIndex\(port, MeleeGamepads\.Devices\)")
			&& c.Contains("TerrarianPads.Slot0Pad(s.LocalDetached && !s.LocalHeld, MeleeControls.LastControllerIndex, TerrarianPad(setup, plan))");
		Check(r61(pads), "LocalPads: next to the Terrarian every human player reads his linked device (R6-1), and P1's is held back from the partners");
		Check(!r61(pads.Replace("index = byDevice ? Links.ReadIndex(port, MeleeGamepads.Devices)", "index = byDevice ? PadOfPort(port, setup, plan)")),
			"glue control: a partner reading his port's index fails the check");
		Func<string, bool> heldOn = c => c.Contains("_held[i] = PadLinks.HeldOn(MeleeGamepads.Get(i), MeleeGamepads.IdentityOf(i).IsGameCube);");
		Check(heldOn(pads) && !heldOn(pads.Replace("PadLinks.HeldOn(MeleeGamepads.Get(i), MeleeGamepads.IdentityOf(i).IsGameCube)", "MeleeGamepads.Get(i).Buttons")),
			"LocalPads: the linking hold reads each controller's own buttons, not only its mapped actions (astra-m1)");
		Check(capture.Contains("hold LB + RB (L1 + R1; GameCube: L + R) on yours to link it."),
			"GamepadCapture: the notice names a GameCube controller's L + R");
		Func<string, bool> linkAtStart = c => Order(Between(c, "private static void StartTerrarian(", "private sealed class PadStartLinks"),
				"PadStartLinks links = PadStartLinks.Of(matchPlan);", "TerrarianStart.Run(new TerrarianHost(Host, links)")
			&& Between(c, "public static PadStartLinks Of(TerrasmashMatchPlan plan)", "private sealed class TerrarianHost").Contains("MeleeGamepads.ConfirmableDevice(links.Indices[p])")
			&& Order(Between(c, "public void Publish(TerrasmashMatchPlan plan, bool partners)", "CssMatchStart.RaiseRulesChosen(plan.Mode);"),
				"TerrasmashSystem.Begin(plan);", "LocalPads.Links.Confirm(_links.Devices, _links.Indices, _links.Plays, _links.WithController);");
		Check(linkAtStart(css), "CssSystem: the Start links each human player's device (one he used), when the plan is published");
		Check(!linkAtStart(css.Replace("MeleeGamepads.ConfirmableDevice(links.Indices[p])", "MeleeGamepads.DeviceAt(links.Indices[p])")),
			"glue control: linking a device nobody used fails the check");
		Check(Order(Between(driver, "public void PublishWithout(int missingSlots)", "public void GiveUpAgain"), "TerrasmashSystem.Begin(left);", "LocalPads.Links.Drop(ports);")
			&& Between(driver, "public void PublishTerrarianAlone()", "LocalPads.Links.Drop(0b1110);").Contains("TerrasmashSystem.Begin(alone);"),
			"EngineDriver: whoever a rebuild left out holds no controller any more");
		string capt = Between(driver, "internal static TerrarianStartBefore CaptureTerrarianBefore", "internal static void ForgetTerrarianUndo");
		Check(capt.Contains("_session?.SaveSlots()") && capt.Contains("MeleeModes.SaveLife()") && capt.Contains("CpuDummies.SaveCreationRecord()"),
			"EngineDriver: the copy of the match that was up is taken before the prepare");
	}

	static string Between(string text, string from, string to)
	{
		int a = text.IndexOf(from, StringComparison.Ordinal);
		int b = a < 0 ? -1 : text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
		return a < 0 || b < 0 ? "" : text.Substring(a, b - a);
	}

	static bool Order(string text, params string[] parts)
	{
		int at = 0;
		foreach (string p in parts)
		{
			int i = text.IndexOf(p, at, StringComparison.Ordinal);
			if (i < 0)
				return false;
			at = i + p.Length;
		}
		return true;
	}
}

namespace MeleeTerraria.Common.UI.Css
{
	// FightMusic.cs (the real TerrasmashMatchPlan needs it) reads this constant and this suite does not compile CssMenu.cs. Same value as
	// CssMenu.ModeMenuSession (the cpuai suite does the same).
	public sealed class ModeMenuSession
	{
		public const int MaxVisibleRows = 4;
	}
}
