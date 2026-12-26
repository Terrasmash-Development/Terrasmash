// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

// boss-hits-debuffs-team (user 2026-10-15: "Boss rush no deja dar listo en equipo, además, que sea por defecto que sea en equipo"): the real
// CssSession (the character select's rules) and the real CpuDummyRules referee, Terraria-free. Suite css-new (run_private.py); the controls
// css-* put the old rule back in the real source and must fail here. A synthetic test: no screen is drawn, no engine runs.
// css-start-ready (REVISION_OPUS_BUGS_20261022 findings 1 and 2): StartReadyTests, controls css-start-* (css_start_mutations.py).
static class CssTeamTests
{
	static int checks, failed;
	static void Check(bool ok, string name) { if (NeedsData.Skip(name)) return; checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	// fighters on the grid (any three cells: what matters is that the doors have one)
	const int Mewtwo = 0, Samus = 1, Falco = 2;

	/// <summary>A screen as CssHost.Open builds it: InitPort for the four doors, the Start's plan back (or none), then Open.</summary>
	static CssSession Screen(TerrasmashMode mode, PortKind p4 = PortKind.Closed, TerrasmashMatchPlan resume = null, int humans = 3, bool cpuAi = true, bool humanPads = true, bool terrasmashCpus = false)
	{
		var s = new CssSession { Rules = mode, CpuSupported = cpuAi, HumanPads = humanPads, TerrasmashCpus = terrasmashCpus };
		int[] cells = { Mewtwo, Samus, Falco, -1 };
		for (int i = 0; i < CssSession.PortCount; i++)
		{
			PortKind kind = i == 3 ? p4 : i < humans ? PortKind.Human : PortKind.Closed;
			s.InitPort(i, kind, i, true, kind == PortKind.Closed ? -1 : cells[i] >= 0 ? cells[i] : 3);
		}
		s.RestoreFromPlan(resume);
		s.Open();
		return s;
	}

	/// <summary>A on port 0's HMN/CPU/NA tab (CssGeometry.KindTabHit[0] is x -35.6..-28.6, y -4.6..0.2). The cursor, not the fingertip, is what CycleKind tests.</summary>
	static void ClickOwnKindTab(CssSession s) => ClickKindTab(s, 0);

	/// <summary>A on a port's HMN/CPU/NA tab, from port 0's hand (the cursor is what CycleKind tests).</summary>
	static void ClickKindTab(CssSession s, int port)
	{
		CssBox tab = CssGeometry.KindTabHit[port];
		s.Ports[0].CursorX = tab.CenterX;
		s.Ports[0].CursorY = tab.CenterY;
		s.Ports[0].PrevHeld = PadButton.None;
		var frames = new CssPadFrame[CssSession.PortCount];
		frames[0] = new CssPadFrame { Present = true, Held = PadButton.A, PadHeld = PadButton.A };
		s.Step(frames);
	}

	/// <summary>A screen whose doors open as the given kinds, then Open (the mode's port rule runs).</summary>
	static CssSession OpenWith(TerrasmashMode mode, PortKind p0, PortKind p1, PortKind p2, PortKind p3, bool terrasmashCpus = false, bool cpuAi = true)
	{
		var s = new CssSession { Rules = mode, CpuSupported = cpuAi, TerrasmashCpus = terrasmashCpus };
		PortKind[] kinds = { p0, p1, p2, p3 };
		int[] cells = { Mewtwo, Samus, Falco, 3 };
		for (int i = 0; i < CssSession.PortCount; i++)
			s.InitPort(i, kinds[i], i, true, kinds[i] == PortKind.Closed ? -1 : cells[i]);
		s.Open();
		return s;
	}

	static string Teams(CssSession s) => string.Join(",", s.Ports.Select(p => p.Team));

	static int Main()
	{
		DirectInputOff();
		DirectInputOffFreePad();

		// a Boss Rush screen opens in team battle, every door on the red team (the user's default)
		var br = Screen(TerrasmashMode.BossRush);
		Check(br.Teams && Teams(br) == "0,0,0,0", "Boss Rush opens in team battle, all on red: " + br.Teams + " " + Teams(br));
		Check(br.Ports.Take(3).All(p => p.Costume == CssCostume.TeamCostume(br.CellCharKind(p.Cell), 0)), "and the doors wear the red team's costume");
		// and READY with every fighter on that one team (before: "Choose at least two different teams.")
		Check(br.Ready && br.BlockedReason == null, "Boss Rush, three humans on one team: ready (" + br.BlockedReason + ")");
		// one human alone, teams on: ready too
		var solo = Screen(TerrasmashMode.BossRush, humans: 1);
		Check(solo.Teams && solo.Ready, "Boss Rush, one human, teams on: ready");
		// a CPU on another team changes nothing (it is excluded from the run anyway): still ready
		var cpu = Screen(TerrasmashMode.BossRush, PortKind.Cpu);
		cpu.Ports[3].Team = 1;
		Check(cpu.Ready, "Boss Rush with a CPU door on blue: ready (the CPU never mattered)");
		// with CPU dummies (an engine without the CPU AI) a CPU-only screen still waits for a human (the old rule stands)
		var cpus = Screen(TerrasmashMode.BossRush, PortKind.Cpu, humans: 0, cpuAi: false);
		Check(!cpus.Ready && cpus.BlockedReason == CssSession.CpuOnlyReason, "Boss Rush with only a CPU dummy: not ready (" + cpus.BlockedReason + "), as before");

		// every other mode opens as before (no team battle, teams port % 3) and keeps the two-teams gate
		foreach (TerrasmashMode m in new[] { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.Terrasmash })
		{
			var s = Screen(m);
			Check(!s.Teams && Teams(s) == "0,1,2,0", $"{m} opens as before (free for all, teams 0,1,2,0): {s.Teams} {Teams(s)}");
		}
		foreach (TerrasmashMode m in new[] { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina })
		{
			var s = Screen(m);
			s.ToggleTeams(0);
			foreach (var p in s.Ports) p.Team = 0;
			Check(s.Teams && !s.Ready && s.BlockedReason == "Choose at least two different teams.", $"{m}, teams on, everyone red: not ready ({s.BlockedReason})");
			s.Ports[1].Team = 1;
			Check(s.Ready, $"{m}, teams on, red and blue: ready");
		}
		{
			var t = Screen(TerrasmashMode.Terrasmash);
			t.ToggleTeams(0); foreach (var p in t.Ports) p.Team = 0;
			Check(t.Teams && t.Ready, "Terrasmash with one team: ready (unchanged)");
		}

		// the doors can still change it: A on the mode box turns teams off (free for all, ready), the team buttons change colours
		var off = Screen(TerrasmashMode.BossRush);
		off.ToggleTeams(0);
		Check(!off.Teams && off.Ready, "Boss Rush, teams turned off by the player: free for all, ready");
		off.ToggleTeams(0);
		Check(off.Teams && off.Ready, "and back on: ready");

		// back from the stage select: the Start's own teams come back (a player who turned teams off keeps it off)
		var plan = new TerrasmashMatchPlan { Mode = TerrasmashMode.BossRush, Teams = false };
		plan.TeamOf[0] = 0; plan.TeamOf[1] = 1; plan.TeamOf[2] = 2; plan.TeamOf[3] = 0;
		var back = Screen(TerrasmashMode.BossRush, resume: plan);
		Check(!back.Teams && Teams(back) == "0,1,2,0", "back from the stage select: the plan's teams (off) are kept: " + back.Teams + " " + Teams(back));
		plan.Teams = true;
		var back2 = Screen(TerrasmashMode.BossRush, resume: plan);
		Check(back2.Teams && Teams(back2) == "0,1,2,0" && back2.Ready, "back from the stage select with three teams: kept, ready");

		// g39b: the rules line says the CPU is a dummy exactly when VersusAi is false. Boss Rush with the export still does.
		// g51: Terrasmash does not. Human and Closed only, and a carried CPU is closed with no dummy notice.
		{
			var s = Screen(TerrasmashMode.BossRush, humans: 1, cpuAi: true);
			ClickOwnKindTab(s);
			Check(s.Ports[0].Kind == PortKind.Cpu && s.Notice == CssSession.CpuSitsOutNotice,
				"Boss Rush with the export still says the CPU is a dummy: " + s.Notice);
		}
		{
			Check(!TerrasmashModes.AllowsCpuSelect(TerrasmashMode.Terrasmash), "Terrasmash does not allow a CPU port");
			Check(TerrasmashModes.AllowsCpuSelect(TerrasmashMode.Stock) && TerrasmashModes.AllowsCpuSelect(TerrasmashMode.Time)
				&& TerrasmashModes.AllowsCpuSelect(TerrasmashMode.Stamina) && TerrasmashModes.AllowsCpuSelect(TerrasmashMode.BossRush),
				"Stock, Time, Stamina and Boss Rush still allow a CPU on the select");
			Check(CssSession.NextKind(PortKind.Human, true, false) == PortKind.Closed, "Terrasmash: Human steps to Closed");
			Check(CssSession.NextKind(PortKind.Closed, true, false) == PortKind.Human, "Terrasmash: Closed steps to Human");
			Check(CssSession.NextKind(PortKind.Cpu, true, false) == PortKind.Closed, "Terrasmash: a carried CPU steps to Closed");
			Check(CssSession.NextKind(PortKind.Closed, false, false) == PortKind.Closed, "Terrasmash: no controller stays Closed");
			Check(CssSession.NextKind(PortKind.Human, true) == PortKind.Cpu, "arena: Human still steps to CPU");
			Check(CssSession.NextKind(PortKind.Cpu, true) == PortKind.Closed, "arena: CPU still steps to Closed");
			Check(CssSession.NextKind(PortKind.Closed, false) == PortKind.Cpu, "arena: no controller still steps to CPU");

			var s = Screen(TerrasmashMode.Terrasmash, humans: 1, cpuAi: true);
			ClickOwnKindTab(s);
			Check(s.Ports[0].Kind == PortKind.Closed && s.Notice == null,
				"Terrasmash cycles Human to Closed and says nothing: " + s.Ports[0].Kind + " " + s.Notice);
			ClickOwnKindTab(s);
			Check(s.Ports[0].Kind == PortKind.Human && s.Notice == null, "Terrasmash cycles Closed back to Human: " + s.Notice);

			var p2 = Screen(TerrasmashMode.Terrasmash, humans: 2, cpuAi: true);
			ClickKindTab(p2, 1);
			Check(p2.Ports[1].Kind == PortKind.Closed && p2.Ports[0].Kind == PortKind.Human && p2.Notice == null,
				"Terrasmash P2 cycles to Closed, P1 stays human");
			ClickKindTab(p2, 1);
			Check(p2.Ports[1].Kind == PortKind.Human, "Terrasmash P2 cycles back to Human");
			p2.Ports[1].PadConnected = false;
			ClickKindTab(p2, 1);
			Check(p2.Ports[1].Kind == PortKind.Closed, "Terrasmash P2 with no controller closes");
			ClickKindTab(p2, 1);
			Check(p2.Ports[1].Kind == PortKind.Closed && p2.Notice == null, "Terrasmash P2 with no controller does not become CPU");

			var carried = OpenWith(TerrasmashMode.Terrasmash, PortKind.Human, PortKind.Cpu, PortKind.Cpu, PortKind.Human);
			Check(carried.Ports[0].Kind == PortKind.Human && carried.Ports[1].Kind == PortKind.Closed
				&& carried.Ports[2].Kind == PortKind.Closed && carried.Ports[3].Kind == PortKind.Human
				&& carried.Ports[1].Cell < 0 && carried.Notice == null,
				"opening Terrasmash closes carried CPU ports and keeps humans: "
				+ carried.Ports[0].Kind + "," + carried.Ports[1].Kind + "," + carried.Ports[2].Kind + "," + carried.Ports[3].Kind + " " + carried.Notice);
			var p1cpu = OpenWith(TerrasmashMode.Terrasmash, PortKind.Cpu, PortKind.Human, PortKind.Closed, PortKind.Closed);
			Check(p1cpu.Ports[0].Kind == PortKind.Closed && p1cpu.Ports[1].Kind == PortKind.Human && p1cpu.Notice == null,
				"opening Terrasmash closes a carried CPU on P1");

			foreach (TerrasmashMode arena in new[] { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina })
			{
				var open = OpenWith(arena, PortKind.Human, PortKind.Cpu, PortKind.Human, PortKind.Closed);
				Check(open.Ports[1].Kind == PortKind.Cpu && open.Ports[2].Kind == PortKind.Human && open.Notice == null,
					arena + " still opens a carried CPU");
			}
			var fromStock = OpenWith(TerrasmashMode.Stock, PortKind.Human, PortKind.Cpu, PortKind.Closed, PortKind.Closed);
			fromStock.SetRules(TerrasmashMode.Terrasmash);
			Check(fromStock.Ports[0].Kind == PortKind.Human && fromStock.Ports[1].Kind == PortKind.Closed && fromStock.Notice == null,
				"choosing Terrasmash closes the CPU carried from STOCK");
			fromStock.SetRules(TerrasmashMode.Time);
			Check(fromStock.Ports[1].Kind == PortKind.Closed, "that CPU stays closed when TIME is chosen afterwards");
			var dummyLine = Screen(TerrasmashMode.Stock, humans: 1, cpuAi: false);
			ClickOwnKindTab(dummyLine);
			Check(dummyLine.Ports[0].Kind == PortKind.Cpu && dummyLine.Notice == CssSession.CpuSitsOutNotice, "STOCK without the export still warns");
			dummyLine.SetRules(TerrasmashMode.Terrasmash);
			Check(dummyLine.Ports[0].Kind == PortKind.Closed && dummyLine.Notice == null,
				"choosing Terrasmash clears the dummy notice: " + dummyLine.Notice);
		}
		{
			var on = Screen(TerrasmashMode.Stock, humans: 1, cpuAi: true);
			ClickOwnKindTab(on);
			Check(on.Ports[0].Kind == PortKind.Cpu && on.Notice == null, "STOCK with the export does not call the CPU a dummy: " + on.Notice);
			var noExport = Screen(TerrasmashMode.Stock, humans: 1, cpuAi: false);   // not "off": Main already has one (CS0136)
			ClickOwnKindTab(noExport);
			Check(noExport.Ports[0].Kind == PortKind.Cpu && noExport.Notice == CssSession.CpuSitsOutNotice,
				"STOCK without the export still says the CPU is a dummy: " + noExport.Notice);
		}

		// the referee (CpuDummies.AfterStep): a Boss Rush in team battle is judged WITHOUT teams, so one team is never "Red team wins"
		var reads = new CpuDummyRules.SlotRead[CpuDummyRules.Ports];
		for (int i = 1; i < 3; i++) reads[i] = new CpuDummyRules.SlotRead { Present = true, Human = true, State = 1, Stocks = 3 };
		var human = new CpuDummyRules.SlotRead { Present = true, State = 1, Stocks = 3 };
		int[] red = { 0, 0, 0, 0 };
		var withTeams = new CpuDummyRules.Referee();
		Check(withTeams.Step(human, reads, out string why, true, red) == CpuDummyRules.Verdict.TeamOver,
			"control: three humans on one team, judged with teams: TeamOver at frame 1 (the 2026-10-15 log's 'Red team wins', every frame): " + why);
		var bossRush = new CpuDummyRules.Referee();
		var v = bossRush.Step(human, reads, out why, RefereeTeams(true, TerrasmashMode.BossRush), red);
		Check(v == CpuDummyRules.Verdict.Playing, "a Boss Rush in team battle: judged without teams, everyone alive: playing (" + v + ")");
		Check(RefereeTeams(true, TerrasmashMode.Stock) && RefereeTeams(true, TerrasmashMode.Time) && RefereeTeams(true, TerrasmashMode.Stamina)
			&& RefereeTeams(true, TerrasmashMode.Terrasmash) && !RefereeTeams(false, TerrasmashMode.Stock) && !RefereeTeams(true, TerrasmashMode.BossRush),
			"every other mode keeps its team referee");

		CpuLevelTests();
		StartReadyTests();
		TerrasmashCpuOptionTests();
		ConvertedLayoutTests();

		Console.WriteLine($"CSS TEAM TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	/// <summary>The fingertip, which is what the level bar tests, sits at Cursor + (FingertipDx, FingertipDy).</summary>
	static void Aim(CssSession s, float fingertipX, float fingertipY)
	{
		s.Ports[0].CursorX = fingertipX - CssSession.FingertipDx;
		s.Ports[0].CursorY = fingertipY - CssSession.FingertipDy;
	}

	static (float X, float Y) NotchCenter(int port, int level)
	{
		CssBox n = CssGeometry.CpuLevelNotch(port, level);
		return (n.CenterX, n.CenterY);
	}

	static void Press(CssSession s, float fingertipX, float fingertipY, PadButton held, PadButton padHeld)
	{
		Aim(s, fingertipX, fingertipY);
		s.Ports[0].PrevHeld = PadButton.None;
		var frames = new CssPadFrame[CssSession.PortCount];
		frames[0] = new CssPadFrame { Present = true, Held = held, PadHeld = padHeld };
		s.Step(frames);
	}

	static void Hold(CssSession s, float fingertipX, float fingertipY, PadButton held, PadButton padHeld)
	{
		Aim(s, fingertipX, fingertipY);
		var frames = new CssPadFrame[CssSession.PortCount];
		frames[0] = new CssPadFrame { Present = true, Held = held, PadHeld = padHeld };
		s.Step(frames);
	}

	static CssSession VersusCpu(bool export = true)
	{
		var s = Screen(TerrasmashMode.Stock, humans: 1, cpuAi: export);
		ClickOwnKindTab(s);
		return s;
	}

	static void CpuLevelTests()
	{
		Check(CssGeometry.ClampCpuLevel(0) == 1 && CssGeometry.ClampCpuLevel(1) == 1 && CssGeometry.ClampCpuLevel(9) == 9
			&& CssGeometry.ClampCpuLevel(10) == 9 && CssGeometry.ClampCpuLevel(-4) == 1, "clamp 1..9, no wrap through 0 or 10");
		Check(CssGeometry.StepCpuLevel(1, -1) == 1 && CssGeometry.StepCpuLevel(9, 1) == 9
			&& CssGeometry.StepCpuLevel(4, 1) == 5 && CssGeometry.StepCpuLevel(4, -1) == 3 && CssGeometry.StepCpuLevel(5, 0) == 5,
			"up and down stop at 1 and 9");
		Check(CssGeometry.CpuLevelFromTravel(0f) == 1 && CssGeometry.CpuLevelFromTravel(-3f) == 1, "drag travel clamps below 0 to level 1");
		Check(CssGeometry.CpuLevelFromTravel(10f) == 9 && CssGeometry.CpuLevelFromTravel(40f) == 9, "drag travel clamps above 10 to level 9");
		// mncharsel.c:2404 level = (int)(0.8*x + 0.5) + 1. 0.7 is inside level 2; dropping the +0.5 yields 1.
		Check(CssGeometry.CpuLevelFromTravel(0.7f) == 2, "Melee's 0.8*x+0.5 rounds travel 0.7 to level 2");
		bool rests = true, centers = true, notches = true;
		for (int level = 1; level <= 9; level++)
		{
			rests &= CssGeometry.CpuLevelFromTravel(1.25f * (level - 1)) == level;
			var (x, y) = NotchCenter(1, level);
			centers &= CssGeometry.CpuLevelFromBarX(1, x) == level;
			notches &= CssGeometry.CpuLevelNotchAt(1, x, y) == level;
		}
		Check(rests, "each knob rest 1.25*(level-1) maps back to that level");
		Check(centers, "each notch centre maps through the bar to that level");
		Check(notches, "each notch centre hit-tests as that level");
		CssBox bar = CssGeometry.CpuLevelBox(0);
		Check(CssGeometry.CpuLevelNotchAt(0, bar.CenterX, bar.Top + 1f) == 0, "above the bar is not a notch");
		var (hx, hy) = CssGeometry.CpuLevelHandle(0, 5);
		Check(CssGeometry.CpuLevelHandleHit(0, 5, hx, hy), "the knob is a hit");
		Check(!CssGeometry.CpuLevelHandleHit(0, 5, hx, hy + 8f), "a point far from the knob is not a grab");
		// Level 1's knob is on the left edge, outside the strict notch test, and still grabbable.
		var (edgeX, edgeY) = CssGeometry.CpuLevelHandle(0, 1);
		Check(CssGeometry.CpuLevelNotchAt(0, edgeX, edgeY) == 0 && CssGeometry.CpuLevelHandleHit(0, 1, edgeX, edgeY),
			"level 1's knob sits on the edge and is still the grab");

		var plan = new TerrasmashMatchPlan { Mode = TerrasmashMode.Stock };
		plan.CpuLevels[0] = 7;
		plan.CpuLevels[1] = 0;
		plan.CpuLevels[2] = 12;
		var back = Screen(TerrasmashMode.Stock, resume: plan);
		Check(back.Ports[0].CpuLevel == 7 && back.Ports[1].CpuLevel == 1 && back.Ports[2].CpuLevel == 9,
			"back from a match: the plan's levels return, 0 and 12 clamp to 1 and 9");

		var cpu = VersusCpu();
		Check(cpu.Ports[0].Kind == PortKind.Cpu && cpu.Ports[0].CpuLevel == 1, "a new Versus CPU starts at level 1");
		var (n4x, n4y) = NotchCenter(0, 4);
		Press(cpu, n4x, n4y, PadButton.A, PadButton.A);
		Check(cpu.Ports[0].CpuLevel == 4 && cpu.Ports[0].CpuSlider < 0, "controller A on notch 4 sets 4, it does not wrap 1 to 2");
		Check(cpu.Events.Any(e => e.Kind == CssEventKind.MenuSound && e.Id == 2), "setting a notch plays the move sound");
		var (n2x, n2y) = NotchCenter(0, 2);
		Press(cpu, n2x, n2y, PadButton.A, PadButton.A);
		Check(cpu.Ports[0].CpuLevel == 2, "A on a lower notch lowers it (notch 4 then 2)");
		var (n9x, n9y) = NotchCenter(0, 9);
		Press(cpu, n9x, n9y, PadButton.A, PadButton.A);
		Check(cpu.Ports[0].CpuLevel == 9, "A on notch 9 sets 9");
		Press(cpu, n9x, n9y, PadButton.A, PadButton.A);
		Check(cpu.Ports[0].CpuLevel == 9 && cpu.Ports[0].CpuSlider == 0, "A on the current notch grabs, it does not wrap 9 to 1");
		Check(cpu.Events.Any(e => e.Kind == CssEventKind.Sound && e.Id == 0xB7), "grabbing the knob plays 0xB7");
		// Stick released: the grab stays, and the fingertip's x slides (Melee's second A is what lets go).
		var (slideX, slideY) = NotchCenter(0, 6);
		Hold(cpu, slideX, slideY, PadButton.None, PadButton.None);
		Check(cpu.Ports[0].CpuLevel == 6 && cpu.Ports[0].CpuSlider == 0, "while grabbed, moving the hand to notch 6 sets 6");
		Press(cpu, slideX, slideY, PadButton.A, PadButton.A);
		Check(cpu.Ports[0].CpuSlider < 0 && cpu.Ports[0].CpuLevel == 6, "the next A lets go and leaves the level");
		Hold(cpu, n2x, n2y, PadButton.None, PadButton.None);
		Check(cpu.Ports[0].CpuLevel == 6, "after letting go, moving the hand does not change the level");

		bool placed = cpu.Ports[0].TokenPlaced;
		Press(cpu, slideX, slideY, PadButton.B, PadButton.B);
		Check(cpu.Ports[0].CpuLevel == 5 && cpu.Ports[0].TokenPlaced == placed && cpu.Ports[0].Carrying < 0,
			"B on the bar lowers one and does not pick the token up");
		Check(cpu.Events.Any(e => e.Kind == CssEventKind.MenuSound && e.Id == 2), "lowering plays the move sound");
		cpu.Ports[0].CpuLevel = 1;
		Press(cpu, n2x, n2y, PadButton.B, PadButton.B);
		Check(cpu.Ports[0].CpuLevel == 1 && cpu.Ports[0].TokenPlaced && cpu.Ports[0].Carrying < 0,
			"B at level 1 stays at 1 and still does not recall the token");
		Aim(cpu, 0f, 10f);
		cpu.Ports[0].PrevHeld = PadButton.None;
		var off = new CssPadFrame[CssSession.PortCount];
		off[0] = new CssPadFrame { Present = true, Held = PadButton.B, PadHeld = PadButton.B };
		cpu.Step(off);
		Check(!cpu.Ports[0].TokenPlaced && cpu.Ports[0].Carrying == 0, "B off the bar still recalls the token");

		// Mouse: left button is A with no pad button. Click a notch, drag while held, drop on release.
		var mouse = VersusCpu();
		Press(mouse, n4x, n4y, PadButton.A, PadButton.None);
		Check(mouse.Ports[0].CpuLevel == 4 && mouse.Ports[0].CpuSlider == 0 && mouse.Ports[0].CpuSliderMouse,
			"mouse A on notch 4 sets 4 and holds the slider");
		Hold(mouse, n9x, n9y, PadButton.A, PadButton.None);
		Check(mouse.Ports[0].CpuLevel == 9 && mouse.Ports[0].CpuSlider == 0, "holding the mouse and moving slides to 9");
		Hold(mouse, n9x, n9y, PadButton.None, PadButton.None);
		Check(mouse.Ports[0].CpuSlider < 0 && mouse.Ports[0].CpuLevel == 9, "letting the mouse button go drops the slider");
		Hold(mouse, n2x, n2y, PadButton.None, PadButton.None);
		Check(mouse.Ports[0].CpuLevel == 9, "after the mouse drop, moving does not change the level");
		Press(mouse, n9x, n9y, PadButton.A, PadButton.None);
		Hold(mouse, n9x, n9y, PadButton.None, PadButton.None);
		Check(mouse.Ports[0].CpuLevel == 9, "a mouse click on the current notch does not wrap");

		// Another port's bar, from port 0's hand. A closed door with a controller is HMN then CPU (two presses).
		var other = Screen(TerrasmashMode.Stock, humans: 1, cpuAi: true);
		CssBox tab = CssGeometry.KindTabHit[1];
		for (int n = 0; n < 2; n++)
		{
			other.Ports[0].CursorX = tab.CenterX;
			other.Ports[0].CursorY = tab.CenterY;
			other.Ports[0].PrevHeld = PadButton.None;
			var tabFrame = new CssPadFrame[CssSession.PortCount];
			tabFrame[0] = new CssPadFrame { Present = true, Held = PadButton.A, PadHeld = PadButton.A };
			other.Step(tabFrame);
		}
		var (p1, p1y) = NotchCenter(1, 8);
		Press(other, p1, p1y, PadButton.A, PadButton.A);
		Check(other.Ports[1].Kind == PortKind.Cpu && other.Ports[1].CpuLevel == 8 && other.Ports[0].Kind == PortKind.Human
			&& other.Ports[0].CpuLevel == 1, "port 0's hand sets port 1's level and leaves the human port alone");

		var human = Screen(TerrasmashMode.Stock, humans: 1, cpuAi: true);
		Press(human, n4x, n4y, PadButton.A, PadButton.A);
		Check(human.Ports[0].Kind == PortKind.Human && human.Ports[0].CpuLevel == 1, "a human port has no level bar");

		{
			var s = Screen(TerrasmashMode.BossRush, humans: 1, cpuAi: true);
			ClickOwnKindTab(s);
			int before = s.Ports[0].CpuLevel;
			Press(s, n4x, n4y, PadButton.A, PadButton.A);
			Check(s.Ports[0].Kind == PortKind.Cpu && s.Ports[0].CpuLevel == before && s.Notice == CssSession.CpuSitsOutNotice,
				"Boss Rush keeps the dummy notice and ignores the bar");
		}
		{
			var s = Screen(TerrasmashMode.Terrasmash, humans: 1, cpuAi: true);
			ClickOwnKindTab(s);
			int before = s.Ports[0].CpuLevel;
			Press(s, n4x, n4y, PadButton.A, PadButton.A);
			Check(s.Ports[0].Kind == PortKind.Closed && s.Ports[0].CpuLevel == before && s.Notice != CssSession.CpuSitsOutNotice,
				"Terrasmash has no CPU level bar and no dummy notice: " + s.Ports[0].Kind + " " + s.Notice);
		}
		var noExport = VersusCpu(export: false);
		Press(noExport, n4x, n4y, PadButton.A, PadButton.A);
		Check(noExport.Ports[0].CpuLevel == 1 && noExport.Notice == CssSession.CpuSitsOutNotice,
			"STOCK without mtb_set_slot_cpu ignores the bar and keeps the dummy notice");
	}

	// ---------------------------------------------------------------- cpu-focus phase A
	// The Experimental option "CPUs vs enemies" (CssSession.TerrasmashCpus, read when the screen opens) opens Terrasmash's CPU doors, with the
	// engine's CPU AI present. Without the option or the export, and in every other mode, the screen is as it was.

	static void TerrasmashCpuOptionTests()
	{
		var on = Screen(TerrasmashMode.Terrasmash, humans: 2, cpuAi: true, terrasmashCpus: true);
		Check(on.TerrasmashCpusOpen && on.CpuHasBrain, "Terrasmash + option + export: the CPU doors are open and a CPU has a brain");
		ClickKindTab(on, 1);
		Check(on.Ports[1].Kind == PortKind.Cpu && on.Notice != CssSession.CpuSitsOutNotice && on.Ports[0].Kind == PortKind.Human, "P2 steps Human -> CPU, with no dummy notice, P1 stays human: " + on.Ports[1].Kind + " " + on.Notice);
		// teams stay an explicit choice in this phase: the screen says so in one short English line when a CPU is added (review of phase A)
		Check(on.Notice == CssSession.TerrasmashCpuHint, "adding a CPU says the hint about teams: " + on.Notice);
		Check(CssSession.TerrasmashCpuHint == "Experimental: CPUs may also attack you (use teams to avoid it)" && CssSession.TerrasmashCpuHint.Length < 70,
			"the hint is the short English sentence about teams");
		Check(!on.Teams && on.Ports[1].Team != on.Ports[0].Team && Teams(on) == "0,1,2,0", "and the CPU is not put on P1's team by itself: Team battle stays off, teams " + Teams(on));
		ClickKindTab(on, 1);
		Check(on.Ports[1].Kind == PortKind.Closed, "P2 steps CPU -> NA");
		ClickKindTab(on, 1);
		Check(on.Ports[1].Kind == PortKind.Human, "P2 steps NA -> Human again");
		on.Ports[1].PadConnected = false;
		ClickKindTab(on, 1);   // Human -> CPU
		ClickKindTab(on, 1);   // CPU -> NA
		ClickKindTab(on, 1);   // NA, no controller -> CPU (the arena's rule)
		Check(on.Ports[1].Kind == PortKind.Cpu, "a door with no controller steps NA -> CPU: a CPU needs no pad: " + on.Ports[1].Kind);

		// without the option, or without the CPU export, Terrasmash offers no CPU, with the same rules line as before
		foreach (var (option, export) in new[] { (false, true), (true, false), (false, false) })
		{
			string at = $"option {option}, export {export}";
			var s = Screen(TerrasmashMode.Terrasmash, humans: 2, cpuAi: export, terrasmashCpus: option);
			Check(!s.TerrasmashCpusOpen, "the CPU doors are shut: " + at);
			ClickKindTab(s, 1);
			bool engineLess = option && !export;
			Check(s.Ports[1].Kind == PortKind.Closed && s.Notice == (engineLess ? CssSession.CpuNeedsEngineNotice : null) && s.Notice != CssSession.TerrasmashCpuHint,
				"P2 steps Human -> NA, never CPU (" + at + "), and says why only when the option is on and the engine has no CPU AI: " + s.Ports[1].Kind + " " + s.Notice);
			ClickKindTab(s, 1);
			ClickKindTab(s, 1);
			Check(s.Ports[1].Kind == PortKind.Closed || s.Ports[1].Kind == PortKind.Human, "and again: never a CPU (" + at + "): " + s.Ports[1].Kind);
			var carried = OpenWith(TerrasmashMode.Terrasmash, PortKind.Human, PortKind.Cpu, PortKind.Cpu, PortKind.Human, option, export);
			Check(carried.Ports[1].Kind == PortKind.Closed && carried.Ports[2].Kind == PortKind.Closed && carried.Ports[3].Kind == PortKind.Human && carried.Notice == null,
				"opening Terrasmash closes the carried CPUs (" + at + ")");
		}

		// carried CPUs stay with the option, in every order of mode changes
		var keep = OpenWith(TerrasmashMode.Terrasmash, PortKind.Human, PortKind.Cpu, PortKind.Cpu, PortKind.Human, true, true);
		Check(keep.Ports[0].Kind == PortKind.Human && keep.Ports[1].Kind == PortKind.Cpu && keep.Ports[2].Kind == PortKind.Cpu && keep.Ports[3].Kind == PortKind.Human
			&& keep.Ports[1].Cell >= 0 && keep.Notice == null, "opening Terrasmash with the option keeps the carried CPUs, their fighters and no notice: " + keep.Notice);
		var fromStock = OpenWith(TerrasmashMode.Stock, PortKind.Human, PortKind.Cpu, PortKind.Closed, PortKind.Closed, true, true);
		fromStock.SetRules(TerrasmashMode.Terrasmash);
		Check(fromStock.Ports[1].Kind == PortKind.Cpu && fromStock.Notice == null, "choosing Terrasmash keeps the CPU carried from STOCK when the option is on");
		fromStock.SetRules(TerrasmashMode.Time);
		Check(fromStock.Ports[1].Kind == PortKind.Cpu, "and TIME keeps it");
		var noOption = OpenWith(TerrasmashMode.Stock, PortKind.Human, PortKind.Cpu, PortKind.Closed, PortKind.Closed, false, true);
		noOption.SetRules(TerrasmashMode.Terrasmash);
		Check(noOption.Ports[1].Kind == PortKind.Closed, "without the option it still closes");

		// Boss Rush and the arena modes do not follow the option
		var rush = Screen(TerrasmashMode.BossRush, humans: 1, cpuAi: true, terrasmashCpus: true);
		Check(!rush.CpuHasBrain && TerrasmashModes.AllowsCpuSelect(TerrasmashMode.BossRush, rush.TerrasmashCpusOpen), "Boss Rush: the CPU has no brain, and the screen shows the CPU door as before");
		ClickOwnKindTab(rush);
		Check(rush.Ports[0].Kind == PortKind.Cpu && rush.Notice == CssSession.CpuSitsOutNotice, "Boss Rush keeps the dummy notice with the option on: " + rush.Notice);
		var stock = Screen(TerrasmashMode.Stock, humans: 1, cpuAi: true, terrasmashCpus: true);
		ClickOwnKindTab(stock);
		Check(stock.CpuHasBrain && stock.Ports[0].Kind == PortKind.Cpu && stock.Notice == null, "STOCK with the option set is the same STOCK (no hint about teams)");
		Check(rush.Notice != CssSession.TerrasmashCpuHint, "Boss Rush never gives the Terrasmash hint");

		// the level bar is live for the world's CPU
		var lvl = Screen(TerrasmashMode.Terrasmash, humans: 2, cpuAi: true, terrasmashCpus: true);
		ClickKindTab(lvl, 1);
		var (n6x, n6y) = NotchCenter(1, 6);
		Press(lvl, n6x, n6y, PadButton.A, PadButton.A);
		Check(lvl.Ports[1].Kind == PortKind.Cpu && lvl.Ports[1].CpuLevel == 6, "Terrasmash's CPU takes its level from the bar: " + lvl.Ports[1].CpuLevel);
		var humanBar = Screen(TerrasmashMode.Terrasmash, humans: 2, cpuAi: true, terrasmashCpus: true);
		Press(humanBar, n6x, n6y, PadButton.A, PadButton.A);
		Check(humanBar.Ports[1].Kind == PortKind.Human && humanBar.Ports[1].CpuLevel == 1, "a human port in Terrasmash has no level bar either");

		// Start: a fighter on P1 plays with CPUs; the Terrarian does not (yet)
		var ready = Screen(TerrasmashMode.Terrasmash, humans: 1, cpuAi: true, terrasmashCpus: true);
		SetDoor(ready, 1, PortKind.Cpu, true);
		Check(ready.Ready && ready.BlockedReason == null && StartAccepted(ready), "P1 with a fighter + a CPU with a fighter: ready, and Start starts");
		var terrarian = Screen(TerrasmashMode.Terrasmash, humans: 1, cpuAi: true, terrasmashCpus: true);
		SetDoor(terrarian, 0, PortKind.Human, true);
		terrarian.Ports[0].Cell = TerrarianPick.CellIndex;
		SetDoor(terrarian, 1, PortKind.Cpu, true);
		Check(!terrarian.Ready && terrarian.BlockedReason == CssSession.TerrarianWithCpuReason, "the Terrarian on P1 with a CPU that has a fighter: not ready, the line says why: " + terrarian.BlockedReason);
		Check(!StartAccepted(terrarian) && Buzzed(terrarian), "and Start buzzes");
		SetDoor(terrarian, 1, PortKind.Cpu, false);
		Check(terrarian.Ready && terrarian.BlockedReason == null, "a CPU door with no fighter does not block the Terrarian");
		SetDoor(terrarian, 1, PortKind.Closed, false);
		Check(terrarian.Ready, "the Terrarian alone is ready, as before");
		SetDoor(terrarian, 1, PortKind.Human, true);
		Check(terrarian.Ready && terrarian.BlockedReason == null, "the Terrarian with a human guest is ready, as before");
		var noOpt = Screen(TerrasmashMode.Terrasmash, humans: 1, cpuAi: true, terrasmashCpus: false);
		SetDoor(noOpt, 0, PortKind.Human, true);
		noOpt.Ports[0].Cell = TerrarianPick.CellIndex;
		Check(noOpt.Ready && noOpt.BlockedReason == null, "without the option the Terrarian screen is untouched");
	}

	// ---------------------------------------------------------------- css-start-ready
	// START must not leave a human out (finding 1) and must not let P1's input drive another player's fighter (finding 2).

	/// <summary>
	/// Puts a door in a state with no frames: its kind, its controller (P2-P4 have a hand while it is connected), a fighter (cell = port) or
	/// none, and whether someone has used the door (a press or a move of its hand: P2-P4 hold the start back only then).
	/// </summary>
	static void SetDoor(CssSession s, int port, PortKind kind, bool fighter, bool pad = true, bool used = true)
	{
		CssPort p = s.Ports[port];
		p.Kind = kind;
		p.PadConnected = pad;
		p.Used = used;
		p.Cell = fighter && kind != PortKind.Closed ? port : -1;
		p.TokenPlaced = p.Cell >= 0;
		p.Carrying = -1;
		p.CarriedBy = -1;
	}

	/// <summary>One frame of a controller: connected, these buttons, this stick (the controller's own stick is the same, nothing from a keyboard).</summary>
	static CssPadFrame Pad(PadButton held = PadButton.None, int x = 0, int y = 0)
		=> new CssPadFrame { Present = true, Held = held, PadHeld = held, StickX = x, StickY = y, PadStickX = x, PadStickY = y };

	/// <summary>What the real controller shows at frame t: a stick that never repeats itself and a button now and then.</summary>
	static CssPadFrame RealInput(int t) => Pad(t % 9 == 4 ? PadButton.Y : PadButton.None, (t * 17) % 120 - 60 + (t % 3), (t * 29) % 100 - 50 - (t % 5));

	/// <summary>A fresh Start press on port 0 (the keyboard's Enter, or Start): true when the screen accepted it and closed.</summary>
	static bool StartAccepted(CssSession s)
	{
		var frames = new CssPadFrame[CssSession.PortCount];
		frames[0] = new CssPadFrame { Present = true, Held = PadButton.Start, PadHeld = PadButton.Start };
		s.Ports[0].PrevHeld = PadButton.None;
		s.Step(frames);
		return s.Finished && s.Started;
	}

	static bool Buzzed(CssSession s) => s.Events.Any(e => e.Kind == CssEventKind.MenuSound && e.Id == 3);

	/// <summary>One door: its kind, whether a fighter is on it, whether P2-P4 have a controller and whether anyone used the door. Every combination the screen can reach.</summary>
	static readonly (PortKind Kind, bool Fighter, bool Pad, bool Used)[] DoorStates =
	{
		(PortKind.Human, true, true, true), (PortKind.Human, true, true, false), (PortKind.Human, true, false, true), (PortKind.Human, true, false, false),
		(PortKind.Human, false, true, true), (PortKind.Human, false, true, false), (PortKind.Human, false, false, true), (PortKind.Human, false, false, false),
		(PortKind.Cpu, true, true, false), (PortKind.Cpu, false, true, false), (PortKind.Closed, false, true, false),
	};

	static void StartReadyTests()
	{
		// every mode lets P2-P4 open (Terrasmash too: its co-op), so the rule is the same in all five
		TerrasmashMode[] modes = { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush, TerrasmashMode.Terrasmash };
		foreach (TerrasmashMode m in modes)
		{
			// Screen(m): P1-P3 are humans with a fighter each, P4 is NA.
			var all = Screen(m);
			Check(all.Ready && all.BlockedReason == null, $"{m}: three humans with a fighter each: ready");

			// Finding 1: P2 has a controller (a hand) and no fighter. Before, Start worked and P2 was left out in silence.
			var gap = Screen(m);
			SetDoor(gap, 1, PortKind.Human, false);
			Check(!gap.Ready && gap.BlockedReason == CssSession.PickFighterReason(1), $"{m}: P2 human with a hand and no fighter: not ready, the line names P2 ({gap.BlockedReason})");
			var gapPress = Screen(m);
			SetDoor(gapPress, 1, PortKind.Human, false);
			Check(!StartAccepted(gapPress) && !gapPress.Finished && Buzzed(gapPress), $"{m}: Start with P2 undecided does not start and buzzes");
			var noPad = Screen(m);
			SetDoor(noPad, 1, PortKind.Human, false, pad: false);
			Check(noPad.Ready && noPad.BlockedReason == null && StartAccepted(noPad), $"{m}: a human door with no controller was never joined: it does not block");
			var later = Screen(m);
			SetDoor(later, 1, PortKind.Human, false);
			SetDoor(later, 1, PortKind.Human, true);
			Check(later.Ready && later.BlockedReason == null && StartAccepted(later), $"{m}: P2 picks a fighter: ready, and Start starts");
			var cpuGap = Screen(m);
			SetDoor(cpuGap, 1, PortKind.Cpu, false);
			Check(cpuGap.Ready && cpuGap.BlockedReason == null, $"{m}: a CPU door without a fighter never blocks");
			var cpu = Screen(m);
			SetDoor(cpu, 1, PortKind.Cpu, true);
			Check(cpu.Ready && cpu.BlockedReason == null, $"{m}: a CPU door with a fighter does not block");
			var closed = Screen(m);
			SetDoor(closed, 1, PortKind.Closed, false);
			Check(closed.Ready && closed.BlockedReason == null, $"{m}: an NA door does not block");
			// P3 and P4 too, and the line names the first door that is waiting
			var wait = Screen(m, PortKind.Human);
			SetDoor(wait, 2, PortKind.Human, false);
			SetDoor(wait, 3, PortKind.Human, false);
			Check(!wait.Ready && wait.BlockedReason == CssSession.PickFighterReason(2), $"{m}: P3 and P4 undecided: the line names P3 ({wait.BlockedReason})");
			SetDoor(wait, 2, PortKind.Closed, false);
			Check(!wait.Ready && wait.BlockedReason == CssSession.PickFighterReason(3), $"{m}: P3 set to NA: the line names P4 ({wait.BlockedReason})");
			SetDoor(wait, 3, PortKind.Closed, false);
			Check(wait.Ready, $"{m}: P3 and P4 both NA: ready");

			// Finding 2. P1 human with a hand and no fighter while P2 and P3 have one: the rule above refuses it (port 0 always has a hand).
			var p1none = Screen(m);
			SetDoor(p1none, 0, PortKind.Human, false);
			Check(!p1none.Ready && p1none.BlockedReason == CssSession.PickFighterReason(0), $"{m}: P1 human without a fighter, P2 and P3 with one: not ready ({p1none.BlockedReason})");
			// P1 as CPU or NA (A on its own tab) while P2 and P3 play: the creation would put P2 on the local slot, which reads P1's input.
			foreach (PortKind kind in new[] { PortKind.Cpu, PortKind.Closed })
			{
				var p1 = Screen(m);
				SetDoor(p1, 0, kind, kind == PortKind.Cpu);
				Check(!p1.Ready && p1.BlockedReason == CssSession.FirstPlayerReason, $"{m}: P1 {kind} while P2 and P3 play: not ready ({p1.BlockedReason})");
				Check(!StartAccepted(p1) && Buzzed(p1), $"{m}: Start with P1 {kind} buzzes");
			}
			// P1 on the keyboard alone (the shared-P1 split leaves it without a controller) with a fighter is a player like any other.
			var keys = Screen(m);
			SetDoor(keys, 0, PortKind.Human, true, pad: false);
			keys.Ports[0].PadIndex = -1;
			Check(keys.Ready && keys.BlockedReason == null && StartAccepted(keys), $"{m}: P1 keyboard only with a fighter, P2 and P3 on controllers: ready");
			// a lone human is still the normal case
			var solo = Screen(m, humans: 1);
			Check(solo.Ready && solo.BlockedReason == null && StartAccepted(solo), $"{m}: one human alone: ready");
			// nobody has a fighter yet: the rules line keeps its phrase (no reason) and the banner stays off
			var empty = Screen(m);
			for (int i = 0; i < 3; i++) SetDoor(empty, i, PortKind.Human, false);
			Check(!empty.Ready && empty.BlockedReason == null, $"{m}: nobody has a fighter yet: not ready and no reason on the line");
			// only a CPU has a fighter: the old reasons, untouched (Terrasmash has no CPU: opening it closes the carried one)
			if (m != TerrasmashMode.Terrasmash)
			{
				var cpuOnly = Screen(m, PortKind.Cpu, humans: 0, cpuAi: true);
				Check(!cpuOnly.Ready && cpuOnly.BlockedReason == "PICK A FIGHTER FOR A HUMAN PLAYER TO START", $"{m}: only a CPU has a fighter: the old reason ({cpuOnly.BlockedReason})");
			}
		}

		// the teams rule keeps its place: it is the first reason, and a decided door does not hide it
		var teams = Screen(TerrasmashMode.Stock);
		teams.ToggleTeams(0);
		foreach (var p in teams.Ports) p.Team = 0;
		SetDoor(teams, 2, PortKind.Human, false);
		Check(!teams.Ready && teams.BlockedReason == "Choose at least two different teams.", "Stock, teams on, everyone red, P3 undecided: the teams reason first (" + teams.BlockedReason + ")");
		teams.Ports[1].Team = 1;
		Check(!teams.Ready && teams.BlockedReason == CssSession.PickFighterReason(2), "Stock, red and blue, P3 undecided: the line names P3 (" + teams.BlockedReason + ")");
		SetDoor(teams, 2, PortKind.Closed, false);
		Check(teams.Ready && teams.BlockedReason == null, "Stock, red and blue, P3 set to NA: ready");

		// Terrasmash on its own: P2 closes with one press of its tab (HMN -> NA, no CPU in between), and then P1 can start
		var terra = Screen(TerrasmashMode.Terrasmash);
		SetDoor(terra, 1, PortKind.Human, false);
		Check(!terra.Ready && terra.BlockedReason == CssSession.PickFighterReason(1), "Terrasmash: P2 undecided: not ready, the line names P2 (" + terra.BlockedReason + ")");
		ClickKindTab(terra, 1);
		Check(terra.Ports[1].Kind == PortKind.Closed && terra.Ready && terra.BlockedReason == null, "Terrasmash: one A on P2's tab sets it to NA and P1 can start (" + terra.Ports[1].Kind + ")");

		// The shared-P1 split with the real gesture: the controller that shares P1 with the keyboard holds Z on an NA tab for half a second
		// and the door opens as a human with a hand and no fighter. P1 stays a human with a fighter (the keyboard).
		var split = Screen(TerrasmashMode.Stock, humans: 1);
		split.Ports[0].CursorX = CssGeometry.KindTabHit[1].CenterX;
		split.Ports[0].CursorY = CssGeometry.KindTabHit[1].CenterY;
		var hold = new CssPadFrame[CssSession.PortCount];
		hold[0] = new CssPadFrame { Present = true, Shared = true, Held = PadButton.Z, PadHeld = PadButton.Z };
		for (int f = 0; f < CssSession.SplitHoldFrames; f++)
			split.Step(hold);
		Check(split.Ports[1].Kind == PortKind.Human && split.Ports[1].HasHand && !split.Ports[1].HasFighter && split.Ports[0].Kind == PortKind.Human,
			"split: holding Z on P2's NA tab opens P2 as a human with a hand and no fighter, P1 stays human");
		Check(!split.Ready && split.BlockedReason == CssSession.PickFighterReason(1), "split: until P2 picks, Start is off and the line names P2 (" + split.BlockedReason + ")");
		SetDoor(split, 1, PortKind.Human, true);
		Check(split.Ready && split.BlockedReason == null && StartAccepted(split), "split: P2 picks a fighter: ready, and Start starts both");

		// An untouched controller is not a player (a spare pad left connected, a phantom duplicate one): it does not hold the start back and it
		// stays out of the match, as before. A pad somebody touched, joined with a press or set to HMN does hold it back.
		foreach (TerrasmashMode m in modes)
		{
			CssSession Idle()
			{
				var screen = Screen(m);
				SetDoor(screen, 1, PortKind.Human, false, used: false);   // P2: connected, an HMN door with a hand, no fighter, untouched
				return screen;
			}
			var neutral = new CssPadFrame[CssSession.PortCount];
			neutral[0] = Pad();
			neutral[1] = Pad();

			var idle = Idle();
			for (int i = 0; i < 30; i++)
				idle.Step(neutral);
			Check(idle.Ready && idle.BlockedReason == null && !idle.Ports[1].Used && idle.ReadyFrames > 0, $"{m}: a connected pad nobody touches does not hold the start back ({idle.BlockedReason})");
			Check(StartAccepted(idle), $"{m}: and Start starts without it");
			var drift = Idle();
			var rest = new CssPadFrame[CssSession.PortCount];
			rest[0] = Pad();
			rest[1] = Pad(x: 10, y: -8);   // a resting stick's noise, inside the cursor's dead zone
			for (int i = 0; i < 30; i++)
				drift.Step(rest);
			Check(drift.Ready && !drift.Ports[1].Used, $"{m}: a resting stick's drift is not a touch");

			var press = Idle();
			var yFrame = new CssPadFrame[CssSession.PortCount];
			yFrame[1] = Pad(PadButton.Y);
			press.Step(yFrame);
			Check(press.Ports[1].Used && !press.Ready && press.BlockedReason == CssSession.PickFighterReason(1), $"{m}: a pad that pressed a button and has no fighter holds the start back ({press.BlockedReason})");
			press.Step(neutral);
			Check(!press.Ready && press.Ports[1].Used, $"{m}: and keeps holding it after the button is up");
			SetDoor(press, 1, PortKind.Human, true, used: true);
			Check(press.Ready, $"{m}: until that player picks a fighter");

			var move = Idle();
			var stick = new CssPadFrame[CssSession.PortCount];
			stick[1] = Pad(x: 80);
			move.Step(stick);
			Check(move.Ports[1].Used && !move.Ready && move.BlockedReason == CssSession.PickFighterReason(1), $"{m}: a pad that moved its hand and has no fighter holds the start back ({move.BlockedReason})");

			var asNa = Idle();
			asNa.Step(yFrame);
			SetDoor(asNa, 1, PortKind.Closed, false);
			Check(asNa.Ready, $"{m}: a touched door set to NA lets P1 start");

			// A pad that joined by being plugged in has not been used yet; one that joined with a press has.
			var plug = Screen(m, humans: 1);
			plug.JoinDoor(plug.Ports[1], 1, PadButton.None, byPlayer: false);
			Check(plug.Ports[1].Kind == PortKind.Human && plug.Ports[1].HasHand && !plug.Ports[1].Used && plug.Ready && plug.BlockedReason == null,
				$"{m}: a controller plugged in with the screen open opens its door, unused: it does not block");
			plug.Step(yFrame);
			Check(plug.Ports[1].Used && !plug.Ready && plug.BlockedReason == CssSession.PickFighterReason(1), $"{m}: and the first press on it makes it a player ({plug.BlockedReason})");
			var join = Screen(m, humans: 1);
			join.JoinDoor(join.Ports[1], 1, PadButton.A);
			Check(join.Ports[1].Used && !join.Ready && join.BlockedReason == CssSession.PickFighterReason(1), $"{m}: a controller that joined with a button holds the start back ({join.BlockedReason})");
			// A hand sets an NA door to HMN with the tab: a player action, even before the new player touches anything.
			var tab = Screen(m, humans: 1);
			ClickKindTab(tab, 1);
			Check(tab.Ports[1].Kind == PortKind.Human && tab.Ports[1].Used && !tab.Ready && tab.BlockedReason == CssSession.PickFighterReason(1),
				$"{m}: P1 sets P2's NA door to HMN: it holds the start back ({tab.BlockedReason})");

			// A duplicate controller (Steam Input makes a second XInput pad with the real pad's input) is not a player: it repeats the real
			// pad in the same frame or a frame or two late, so it never makes its door used, however long P1 moves and presses.
			foreach (int lag in new[] { 0, 1, 2 })
			{
				var mirror = Idle();
				var frames = new CssPadFrame[CssSession.PortCount];
				var real = new List<CssPadFrame>();
				bool everUsed = false, everBlocked = false;
				for (int t = 0; t < 80; t++)
				{
					real.Add(RealInput(t));
					frames[0] = real[t];
					frames[1] = t - lag >= 0 ? real[t - lag] : Pad();
					mirror.Step(frames);
					everUsed |= mirror.Ports[1].Used;
					everBlocked |= !mirror.Ready;
				}
				Check(!everUsed && !everBlocked && mirror.BlockedReason == null, $"{m}: a duplicate pad {lag} frame(s) behind the real one never makes P2 a player");
				Check(StartAccepted(mirror), $"{m}: and Start starts (duplicate {lag} behind)");
			}
			// ... also when P1 mixes the keyboard into the same frames: P1's merged frame differs from the pad alone, the duplicate repeats the pad
			{
				var mixed = Idle();
				var frames = new CssPadFrame[CssSession.PortCount];
				bool everUsed = false;
				for (int t = 0; t < 60; t++)
				{
					var sample = new GamepadSample { Connected = true, LeftX = 0.3f + 0.01f * t, LeftY = -0.2f - 0.005f * t, Buttons = t % 7 == 3 ? GamepadButtons.Y : GamepadButtons.None };
					var keys = new CssKeys { Up = t % 2 == 0, Left = t % 3 == 0 };
					frames[0] = CssInput.Frame(sample, ButtonMap.Default, keyboard: true, keys);
					frames[1] = CssInput.Frame(sample, ButtonMap.Default, keyboard: false, default);
					mixed.Step(frames);
					everUsed |= mixed.Ports[1].Used;
				}
				Check(!everUsed && mixed.Ready, $"{m}: a duplicate of the pad P1 plays with, while P1 also uses the keyboard: still not a player");
			}
			// A second REAL pad that moves on its own is a player at once, with P1 still, moving or pressing the same buttons
			{
				var alone = Idle();
				var frames = new CssPadFrame[CssSession.PortCount];
				frames[0] = Pad();
				frames[1] = Pad(x: 60);
				alone.Step(frames);
				Check(alone.Ports[1].Used && !alone.Ready && alone.BlockedReason == CssSession.PickFighterReason(1), $"{m}: a second pad that moves while P1 is still is a player ({alone.BlockedReason})");
				var other = Idle();
				for (int t = 0; t < 20; t++)
				{
					frames[0] = RealInput(t);
					frames[1] = Pad(x: 70 - t, y: 33 + t);   // a different stick, nobody repeating anybody
					other.Step(frames);
				}
				Check(other.Ports[1].Used && !other.Ready, $"{m}: a second pad that moves differently from P1 is a player");
				var buttons = Idle();
				frames[0] = Pad(PadButton.Y);
				frames[1] = Pad(PadButton.X);
				buttons.Step(frames);
				Check(buttons.Ports[1].Used && !buttons.Ready, $"{m}: a second pad that presses another button is a player");
			}
			// A duplicate for a while does not stop the same pad from being a player later, on its own
			{
				var later = Idle();
				var frames = new CssPadFrame[CssSession.PortCount];
				for (int t = 0; t < 30; t++)
				{
					frames[0] = RealInput(t);
					frames[1] = RealInput(t);
					later.Step(frames);
				}
				Check(!later.Ports[1].Used && later.Ready, $"{m}: repeating P1 for a while is not a touch");
				frames[0] = Pad();
				frames[1] = Pad(x: 60, y: -25);
				later.Step(frames);
				Check(later.Ports[1].Used && !later.Ready, $"{m}: the same pad moving on its own afterwards is a player");
			}

			// A different controller behind the door clears the use; the same one coming back after a gap keeps it; a join with a press keeps it
			var swap = Screen(m);
			SetDoor(swap, 1, PortKind.Human, false, used: true);
			swap.SetHand(1, 1);
			Check(swap.Ports[1].Used && !swap.Ready, $"{m}: the used door keeps its use while its own pad is there");
			swap.SetHand(1, -1);
			Check(swap.Ports[1].Used && swap.Ready, $"{m}: the pad drops out: no hand, no block, the use is kept");
			swap.SetHand(1, 1);
			Check(swap.Ports[1].Used && !swap.Ready, $"{m}: and the same pad coming back blocks again");
			swap.SetHand(1, 2);
			Check(!swap.Ports[1].Used && swap.Ready, $"{m}: another controller behind the door: nobody has used it yet");
			var joined = Screen(m, humans: 1);
			joined.JoinDoor(joined.Ports[1], 3, PadButton.A);
			joined.SetHand(1, 3);
			Check(joined.Ports[1].Used && !joined.Ready, $"{m}: a join with a press keeps its use when the host reports the same pad");
		}

		// The decision that CssHost.JoinFreePads takes for a free controller (extracted to CssInput so this suite can test it): a press is a
		// player using the pad, being plugged in is not.
		{
			PadButton none = PadButton.None, a = PadButton.A, start = PadButton.Start;
			Check(CssInput.FreePadAction(true, none, none, false, true, true) == CssInput.FreePadJoin.Plugged, "free pad plugged in with the screen open: joins, plugged only");
			Check(CssInput.FreePadAction(true, none, none, false, true, false) == CssInput.FreePadJoin.None, "plugged in, a mode for one player: nothing");
			Check(CssInput.FreePadAction(true, none, none, false, false, true) == CssInput.FreePadJoin.None, "free, idle, not plugged: nothing");
			Check(CssInput.FreePadAction(true, a, none, false, false, true) == CssInput.FreePadJoin.Pressed, "A pressed: joins by a press");
			Check(CssInput.FreePadAction(true, start, none, false, false, true) == CssInput.FreePadJoin.Pressed, "Start pressed: joins by a press");
			Check(CssInput.FreePadAction(true, a, none, false, true, true) == CssInput.FreePadJoin.Pressed, "plugged in and pressing in the same frame: a press (a player)");
			Check(CssInput.FreePadAction(true, a, a, false, false, true) == CssInput.FreePadJoin.None, "A still held from before: nothing");
			Check(CssInput.FreePadAction(true, a, a, false, true, true) == CssInput.FreePadJoin.Plugged, "A still held and plugged in this frame: plugged only");
			Check(CssInput.FreePadAction(true, a, none, true, false, true) == CssInput.FreePadJoin.None, "the press that freed the pad is not a join");
			Check(CssInput.FreePadAction(false, none, a, false, true, true) == CssInput.FreePadJoin.None, "a pad that is somebody's hand does not join");
			Check(CssInput.FreePadAction(true, a, none, false, false, false) == CssInput.FreePadJoin.Pressed, "a press in a one-player mode still reaches the host (it shows the notice)");
		}
		// CssInput.Frame carries the controller's own stick next to the merged one: the keyboard's keys win an axis, the pad's state stays
		{
			var sample = new GamepadSample { Connected = true, LeftX = 0.25f, LeftY = -0.5f, Buttons = GamepadButtons.Y };
			CssPadFrame withKeys = CssInput.Frame(sample, ButtonMap.Default, keyboard: true, new CssKeys { Right = true, Down = true });
			CssPadFrame padOnly = CssInput.Frame(sample, ButtonMap.Default, keyboard: false, default);
			Check(withKeys.StickX == 80 && withKeys.StickY == -80 && withKeys.PadStickX == padOnly.StickX && withKeys.PadStickY == padOnly.StickY
				&& padOnly.PadStickX == padOnly.StickX && padOnly.PadStickY == padOnly.StickY && withKeys.PadHeld == padOnly.PadHeld && padOnly.StickX != 80,
				"CssInput.Frame: the merged stick takes the keys, the controller's own stick and buttons are kept for the mirror test");
		}

		// Back from the stage select: a door that held a pick as the screen opened played the last Start and counts as used, even if it
		// touches nothing here. terrarian-p1: only a human P1 may keep the Terrarian cell, so a plan (old or edited) that gives it to P2 is
		// cleared when the screen opens, and P2, a used door now without a fighter, holds the start back instead of being left out in
		// silence. P1 on the Terrarian in Terrasmash is kept; another mode sends it home and P1 must pick. An untouched pad with no
		// fighter is still not a player.
		{
			var plan = new TerrasmashMatchPlan { Mode = TerrasmashMode.Terrasmash };
			var back = new CssSession { Rules = TerrasmashMode.Terrasmash, CpuSupported = true, HumanPads = true };
			back.InitPort(0, PortKind.Human, 0, true, Mewtwo);
			back.InitPort(1, PortKind.Human, 1, true, TerrarianPick.CellIndex);
			back.InitPort(2, PortKind.Closed, 2, true, -1);
			back.InitPort(3, PortKind.Closed, 3, true, -1);
			back.RestoreFromPlan(plan);
			back.Open();
			Check(!back.Ports[1].HasFighter && back.Ports[1].Used && !back.Ready && back.BlockedReason == CssSession.PickFighterReason(1),
				"back from the stage select: a Terrarian on P2 is cleared and P2 holds the start back, it is not left out (" + back.BlockedReason + ")");
			var p1 = new CssSession { Rules = TerrasmashMode.Terrasmash, CpuSupported = true, HumanPads = true };
			p1.InitPort(0, PortKind.Human, 0, true, TerrarianPick.CellIndex);
			for (int d = 1; d < CssSession.PortCount; d++)
				p1.InitPort(d, PortKind.Closed, d, true, -1);
			p1.RestoreFromPlan(plan);
			p1.Open();
			Check(p1.Ports[0].HasFighter && p1.Ports[0].IsTerrarian && p1.Ready, "back from the stage select: P1 keeps the Terrarian in Terrasmash");
			p1.SetRules(TerrasmashMode.Stock);
			Check(!p1.Ports[0].HasFighter && !p1.Ready && p1.Ports[0].Kind == PortKind.Human,
				"back from the stage select, a mode that refuses the Terrarian: P1's token goes home and the start waits for a pick");
			var untouched = Screen(TerrasmashMode.Terrasmash, resume: plan);
			SetDoor(untouched, 1, PortKind.Human, false, used: false);
			Check(untouched.Ready, "control: a pad with no fighter that nobody touched is still not a player");
		}

		// Every combination of the four doors (11 states each) in the five modes against an oracle that is not the implementation's code:
		// the match is ready exactly when P1 is a human with a fighter and no human who is here (P1, or a pad with a hand that someone used)
		// is left without one. And whenever it is ready, the creation's own rules (CpuDummyRules) put P1 on the local slot, give every human
		// who is here a slot (nobody is left out) and give an untouched pad none (it stays out of the match, as before).
		int combos = 0, wrongReady = 0, promoted = 0, droppedHand = 0, noReason = 0, wasReady = 0, newlyBlocked = 0, idleBlocks = 0, idleJoins = 0;
		foreach (TerrasmashMode m in modes)
		{
			var s = Screen(m);
			var pick = new int[CssSession.PortCount];
			for (pick[0] = 0; pick[0] < DoorStates.Length; pick[0]++)
			for (pick[1] = 0; pick[1] < DoorStates.Length; pick[1]++)
			for (pick[2] = 0; pick[2] < DoorStates.Length; pick[2]++)
			for (pick[3] = 0; pick[3] < DoorStates.Length; pick[3]++)
			{
				for (int i = 0; i < CssSession.PortCount; i++)
					SetDoor(s, i, DoorStates[pick[i]].Kind, DoorStates[pick[i]].Fighter, DoorStates[pick[i]].Pad, DoorStates[pick[i]].Used);
				combos++;
				bool p1Plays = s.Ports[0].Kind == PortKind.Human && s.Ports[0].HasFighter;
				bool humanLeftOut = s.Ports.Any(p => p.Kind == PortKind.Human && p.HasHand && (p.Index == 0 || p.Used) && !p.HasFighter);
				// the rule of the first version of this task: every human with a hand counted, used or not
				bool handLeftOut = s.Ports.Any(p => p.Kind == PortKind.Human && p.HasHand && !p.HasFighter);
				bool anyFighter = s.Ports.Any(p => p.HasFighter);
				// the rule before this task: any human with a fighter was enough
				bool oldReady = s.Ports.Any(p => p.HasFighter && p.Kind != PortKind.Cpu);
				bool ready = s.Ready;
				if (ready != (p1Plays && !humanLeftOut))
					wrongReady++;
				if (!ready && anyFighter == (s.BlockedReason == null))
					noReason++;   // doors with fighters and the banner off must say why; with none, the rules line keeps its phrase
				if (oldReady && !ready)
					newlyBlocked++;
				if (p1Plays && handLeftOut && !humanLeftOut && ready)
					idleBlocks++;   // an untouched pad that the first version would have refused
				if (!ready)
					continue;
				wasReady++;
				var cpus = new bool[CpuDummyRules.Ports];
				var kinds = new int[CpuDummyRules.Ports];
				for (int i = 0; i < CpuDummyRules.Ports; i++)
				{
					cpus[i] = s.Ports[i].Kind == PortKind.Cpu;
					kinds[i] = s.Ports[i].HasFighter ? 5 : -1;
				}
				int local = CpuDummyRules.LocalPort(cpus, kinds);
				int[] slots = CpuDummyRules.HumanSlotOfPort(cpus, kinds, local);
				if (local != 0)
					promoted++;
				for (int i = 1; i < CssSession.PortCount; i++)
				{
					if (s.Ports[i].Kind == PortKind.Human && s.Ports[i].HasHand && s.Ports[i].Used && slots[i] != i)
						droppedHand++;
					if (s.Ports[i].Kind == PortKind.Human && !s.Ports[i].HasFighter && slots[i] >= 0)
						idleJoins++;
				}
			}
		}
		Check(combos == modes.Length * 11 * 11 * 11 * 11, $"all {combos} door combinations were visited");
		Check(wrongReady == 0, $"Ready matches the oracle in every combination ({wrongReady} differ)");
		Check(noReason == 0, $"the line has a reason exactly when doors have fighters and the banner is off ({noReason} differ)");
		Check(promoted == 0, $"a ready match always puts P1 on the local slot ({promoted} promote another port)");
		Check(droppedHand == 0, $"a ready match gives every human who is here a slot ({droppedHand} left out)");
		Check(idleJoins == 0, $"an untouched or fighterless pad never gets a slot ({idleJoins} do)");
		Check(idleBlocks > 0, $"control: {idleBlocks} combinations have an untouched pad that no longer blocks");
		Check(wasReady > 0 && newlyBlocked > 0, $"control: {wasReady} combinations are ready, {newlyBlocked} that the old rule started are now refused");
	}

	/// <summary>
	/// Integration 1022, low item of finding 6 (review of the bug fixes, section 3): a controller that held a door when the screen opened
	/// with "Direct Controller Input" off sees that door closed (NA) by the rule. It must not keep a hand on the closed door (a live hand
	/// drove the menu, and A / Start on it never reached JoinDoor, so the error sound the check list promised never played): it is a FREE
	/// controller, and its A / Start reaches JoinDoor, which refuses with the notice and the error sound. The host's decision is
	/// <see cref="CssInput.HandStaysWithController"/> (CssHost.HandleSetupEvents); this runs it through the real Hands / FreePadAction / JoinDoor.
	/// </summary>
	static void DirectInputOffFreePad()
	{
		// the decision table
		foreach (PortKind kind in new[] { PortKind.Closed, PortKind.Cpu, PortKind.Human })
			foreach (bool pads in new[] { true, false })
			{
				bool want = !(kind == PortKind.Closed && !pads);
				Check(CssInput.HandStaysWithController(kind, pads) == want, $"a {kind} door with Direct Controller Input {(pads ? "on" : "off")}: the hand {(want ? "stays" : "is released")}");
			}

		// the whole path, with the host's bookkeeping simulated: P1 on controller 0, P2 on controller 1 (a second connected controller)
		foreach (bool pads in new[] { false, true })
		{
			var s = Screen(TerrasmashMode.Stock, humans: 2, humanPads: pads);
			int[] sticky = { -1, -1, -1, -1 };
			// CssHost.HandleSetupEvents for the KindChanged events the opening produced (the hands were P1 -> 0, P2 -> 1 before)
			int[] handsBefore = { 0, 1, -1, -1 };
			foreach (CssEvent e in s.Events)
				if (e.Kind == CssEventKind.KindChanged && (PortKind)e.Id != PortKind.Human && e.Port >= 1 && handsBefore[e.Port] >= 0)
					sticky[e.Port] = CssInput.HandStaysWithController((PortKind)e.Id, s.HumanPads) ? handsBefore[e.Port] : -1;
			int[] padOf = { 0, -1, -1, -1 };   // the setup no longer lists the controller for the closed door
			int[] hands = CssInput.Hands(padOf, 0, 0b0011, out int free, sticky);
			string tag = pads ? "option on" : "option off";
			if (pads)
			{
				Check(s.Ports[1].Kind == PortKind.Human, $"{tag}: P2 stays HMN, nothing to free");
				continue;
			}
			Check(s.Ports[1].Kind == PortKind.Closed, $"{tag}: P2 is NA");
			Check(hands[1] == -1 && (free & 0b0010) != 0, $"{tag}: controller 1 has no hand on the NA door, it is free (hands {hands[1]}, free {free:X})");
			CssInput.FreePadJoin action = CssInput.FreePadAction(true, PadButton.A, PadButton.None, false, false, s.MultiplayerAllowed);
			Check(action == CssInput.FreePadJoin.Pressed, $"{tag}: A on the free controller is a press, not nothing ({action})");
			int door = s.DoorForFreePad(1);
			Check(door == 1, $"{tag}: it goes to its own NA door ({door})");
			s.Events.Clear();
			s.JoinDoor(s.Ports[door], 1, PadButton.A, byPlayer: true);
			Check(s.Ports[1].Kind == PortKind.Closed && s.Notice == CssSession.DirectInputNotice, $"{tag}: JoinDoor refuses and the rules line says why ({s.Notice})");
			Check(s.Events.Any(e => e.Kind == CssEventKind.MenuSound && e.Id == 3) && !s.Events.Any(e => e.Kind == CssEventKind.PadJoin), $"{tag}: the error sound plays and nothing joins");

			// the control: the old bookkeeping (the hand stays) leaves it on the closed door, so A never reaches JoinDoor
			int[] oldSticky = { -1, handsBefore[1], -1, -1 };
			int[] oldHands = CssInput.Hands(padOf, 0, 0b0011, out int oldFree, oldSticky);
			Check(oldHands[1] == 1 && (oldFree & 0b0010) == 0, "control: with the hand stuck to the NA door the controller is not free (that is the bug)");
		}
	}

	/// <summary>
	/// Bug review 2026-10-22, finding 6. With "Direct Controller Input" off the local fighter (P1) reads Terraria's own gamepad input, which
	/// takes the FIRST connected controller whatever door it was given, and P2-P4 have no input path: a controller that joined as P2-P4 would
	/// stand still and could also drive P1. The screen (HumanPads false, set by CssHost from the option) lets no door but P1's become a player,
	/// and says "Turn on Direct Controller Input for local multiplayer". CPU and NA doors are untouched; with the option on nothing changes.
	/// </summary>
	static void DirectInputOff()
	{
		const string note = CssSession.DirectInputNotice;
		Check(note == "Turn on Direct Controller Input for local multiplayer", "the notice names the option and the way out");

		// the screen opens with three controllers already in P1-P3 (the setup gave each connected controller its port): P2 and P3 close
		var off = Screen(TerrasmashMode.Stock, humans: 3, humanPads: false);
		Check(off.Ports[0].Kind == PortKind.Human && off.Ports[1].Kind == PortKind.Closed && off.Ports[2].Kind == PortKind.Closed,
			$"option off: P1 stays HMN, P2 and P3 close ({off.Ports[0].Kind} {off.Ports[1].Kind} {off.Ports[2].Kind})");
		Check(off.Notice == note, "option off: the rules line says to turn the option on: " + off.Notice);
		Check(off.Events.Count(e => e.Kind == CssEventKind.KindChanged && e.Id == (int)PortKind.Closed) == 2, "option off: the host is told P2 and P3 closed (the setup follows)");
		Check(!off.HumansMayJoin, "option off: no human may join");
		var on = Screen(TerrasmashMode.Stock, humans: 3);
		Check(on.Ports[1].Kind == PortKind.Human && on.Ports[2].Kind == PortKind.Human && on.Notice != note && on.HumansMayJoin, "option on: P2 and P3 stay HMN, no notice (as before)");

		// a CPU on P4 is not a controller: it stays
		var cpu = Screen(TerrasmashMode.Stock, PortKind.Cpu, humans: 2, humanPads: false);
		Check(cpu.Ports[1].Kind == PortKind.Closed && cpu.Ports[3].Kind == PortKind.Cpu, $"option off: the CPU door stays CPU ({cpu.Ports[3].Kind}), P2 closes ({cpu.Ports[1].Kind})");

		// a free controller pressing A / Start (CssHost -> JoinDoor) or a plugged-in one is refused with the notice, no PadJoin
		var closed = Screen(TerrasmashMode.Stock, humans: 1, humanPads: false);
		closed.Events.Clear();
		closed.JoinDoor(closed.Ports[1], 1);
		Check(closed.Ports[1].Kind == PortKind.Closed && closed.Notice == note && !closed.Events.Any(e => e.Kind == CssEventKind.PadJoin || e.Kind == CssEventKind.KindChanged),
			"option off: a free controller cannot join, the rules line says why");
		var joinable = Screen(TerrasmashMode.Stock, humans: 1);
		joinable.Events.Clear();
		joinable.JoinDoor(joinable.Ports[1], 1);
		Check(joinable.Ports[1].Kind == PortKind.Human && joinable.Events.Any(e => e.Kind == CssEventKind.PadJoin), "control: with the option on the same press joins");

		// the HMN/CPU/NA tab: NA does not go to HMN for a connected controller; Terrasmash (no CPU) just stays NA
		var tab = Screen(TerrasmashMode.Stock, humans: 1, humanPads: false);
		ClickKindTab(tab, 1);
		Check(tab.Ports[1].Kind == PortKind.Cpu, "option off: the NA tab skips HMN (STOCK: NA -> CPU, " + tab.Ports[1].Kind + ")");
		Check(tab.Notice == note, "option off: and says why");
		var terra = Screen(TerrasmashMode.Terrasmash, humans: 1, humanPads: false);
		ClickKindTab(terra, 1);
		Check(terra.Ports[1].Kind == PortKind.Closed && terra.Notice == note, "option off: Terrasmash has no CPU, the tab stays NA and says why (" + terra.Ports[1].Kind + ")");
		var terraOn = Screen(TerrasmashMode.Terrasmash, humans: 1);
		ClickKindTab(terraOn, 1);
		Check(terraOn.Ports[1].Kind == PortKind.Human, "control: with the option on the NA tab opens HMN for a connected controller");

		// a mode change must not give the controllers back what they were when the screen opened
		var swap = Screen(TerrasmashMode.Stock, humans: 3, humanPads: false);
		swap.SetRules(TerrasmashMode.Time);
		swap.SetRules(TerrasmashMode.Stamina);
		Check(swap.Ports[1].Kind == PortKind.Closed && swap.Ports[2].Kind == PortKind.Closed, "option off: picking other modes does not reopen P2 and P3");

		// P1 is never touched, and READY needs only P1
		Check(off.Ports[0].Kind == PortKind.Human && off.Ready, "option off: P1 alone is ready (" + off.BlockedReason + ")");
	}

	/// <summary>Where this mod's own text and slider stand on the player's converted layout (tools/css_convert).</summary>
	static void ConvertedLayoutTests()
	{
		bool plates = true, sliders = true;
		for (int p = 0; p < CssSession.PortCount; p++)
		{
			CssBox panel = CssGeometry.PanelBox(p), plate = CssGeometry.NamePlateBox(p), slider = CssGeometry.CpuLevelBox(p);
			plates &= plate.Left >= panel.Left && plate.Right <= panel.Right && plate.Top <= slider.Bottom
				&& plate.Top - plate.Bottom <= (panel.Top - panel.Bottom) * 0.2f;
			sliders &= slider.Left >= panel.Left && slider.Right <= panel.Right && slider.Top <= CssGeometry.ModeImageBox.Bottom
				&& slider.Bottom >= panel.Bottom;
		}
		Check(plates, "converted layout: the name plate is a low strip inside its panel, under the CPU slider");
		Check(sliders, "converted layout: the CPU slider stays inside its panel");
		// The painter writes the rules line centred on RulesCenterX and at most 31 units wide.
		Check(CssGeometry.RulesCenterX - 15.5f >= CssGeometry.ModeImageBox.Right,
			"converted layout: the widest rules line starts right of the mode box");
	}

	/// <summary>CpuDummies.AfterStep's teams flag for its referee (that file needs Terraria; the rule is TerrasmashModes.TeamsCanWin, real).</summary>
	static bool RefereeTeams(bool planTeams, TerrasmashMode mode) => planTeams && TerrasmashModes.TeamsCanWin(mode);
}
