// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

// boss-hits-debuffs-team (user 2026-10-15: "Boss rush no deja dar listo en equipo, además, que sea por defecto que sea en equipo"): the real
// CssSession (the character select's rules) and the real CpuDummyRules referee, Terraria-free. Suite css-new (run_private.py); the controls
// css-* put the old rule back in the real source and must fail here. A synthetic test: no screen is drawn, no engine runs.
static class CssTeamTests
{
	static int checks, failed;
	static void Check(bool ok, string name) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	// fighters on the grid (any three cells: what matters is that the doors have one)
	const int Mewtwo = 0, Samus = 1, Falco = 2;

	/// <summary>A screen as CssHost.Open builds it: InitPort for the four doors, the Start's plan back (or none), then Open.</summary>
	static CssSession Screen(TerrasmashMode mode, PortKind p4 = PortKind.Closed, TerrasmashMatchPlan resume = null, int humans = 3, bool cpuAi = true)
	{
		var s = new CssSession { Rules = mode, CpuSupported = cpuAi };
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
	static CssSession OpenWith(TerrasmashMode mode, PortKind p0, PortKind p1, PortKind p2, PortKind p3)
	{
		var s = new CssSession { Rules = mode, CpuSupported = true };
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
			Check(t.Teams && t.Ready, "TERRASMASH! with one team: ready (unchanged)");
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
			var off = Screen(TerrasmashMode.Stock, humans: 1, cpuAi: false);
			ClickOwnKindTab(off);
			Check(off.Ports[0].Kind == PortKind.Cpu && off.Notice == CssSession.CpuSitsOutNotice,
				"STOCK without the export still says the CPU is a dummy: " + off.Notice);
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

	/// <summary>CpuDummies.AfterStep's teams flag for its referee (that file needs Terraria; the rule is TerrasmashModes.TeamsCanWin, real).</summary>
	static bool RefereeTeams(bool planTeams, TerrasmashMode mode) => planTeams && TerrasmashModes.TeamsCanWin(mode);
}
