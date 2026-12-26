// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Prompts;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

// pause-menu: the Terrasmash pause menu (G / Select tap, the new default of Main menu button behavior), its pages and option steps,
// the flow it hands Main screen / Back to character selection to, the boss picker alone, and the "boss fight here" plan.
// Terraria-free. Suite pausemenu-new (run_private.py). The pause-* controls put an old or broken rule back and must FAIL here.
static class PauseMenuTests
{
	static int checks, failed;

	static void Check(bool ok, string name)
	{
		checks++;
		if (!ok)
		{
			failed++;
			Console.WriteLine("FAIL " + name);
		}
	}

	static int Main(string[] args)
	{
		// integration 1022: "glue <Common dir> [check]" reads the host files as text (HitBridge, InfiniteAirJumps, AnchorFlowSystem, PauseMenuSystem
		// are Terraria-bound and compiled by no suite); the optional check name is a negative control that cuts that check's text out.
		if (args.Length >= 2 && args[0] == "glue")
			return Glue(args[1], args.Length > 2 ? args[2] : null);
		Option();
		Chord();
		Flow();
		Opening();
		Navigation();
		Refused();
		Closing();
		Pages();
		Mouse();
		Repeat();
		Guard();
		Values();
		BossOnly();
		PickerPads();
		SaveAndExit();
		BossHere();
		TerrasmashOnly();
		DirectInputLatch();
		BossFightHereRules();
		Console.WriteLine($"PAUSE MENU TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	// ---------------------------------------------------------------- fakes

	/// <summary>A page of option rows: a header, then rows with an int value each (Adjust moves it inside 0..10).</summary>
	sealed class FakeRows : IPauseRows
	{
		public readonly List<int> Values = new();
		public readonly HashSet<int> Headers = new();
		public int Count => Values.Count;
		public bool IsHeader(int row) => Headers.Contains(row);
		public string Label(int row) => Headers.Contains(row) ? "Header " + row : "Row " + row;
		public string Value(int row) => Headers.Contains(row) ? null : Values[row].ToString();
		public string Description(int row) => "Description " + row;
		public bool Adjust(int row, int delta)
		{
			int next = System.Math.Clamp(Values[row] + delta, 0, 10);
			if (next == Values[row]) return false;
			Values[row] = next;
			return true;
		}

		/// <summary>Headers at 0 and every <paramref name="section"/> rows after it, <paramref name="n"/> rows in all.</summary>
		public static FakeRows Make(int n, int section = 5)
		{
			var r = new FakeRows();
			for (int i = 0; i < n; i++)
			{
				r.Values.Add(5);
				if (i % section == 0) r.Headers.Add(i);
			}
			return r;
		}
	}

	static PauseMenu NewMenu(IPauseRows settings = null, IPauseRows cheats = null, System.Func<PauseEntry, string> refusal = null, PauseEntry start = PauseEntry.MainScreen)
	{
		var m = new PauseMenu(0, settings ?? FakeRows.Make(12), cheats ?? FakeRows.Make(2, 99), refusal, start);
		m.Step(new PauseMenuInput { Focus = true, Hovered = -1 });   // the opening frame: nothing held
		return m;
	}

	static PauseMenuInput Idle => new() { Focus = true, Hovered = -1 };

	/// <summary>An edge of one button, then a release.</summary>
	static void Press(PauseMenu m, string b)
	{
		var i = Idle;
		switch (b)
		{
			case "up": i.Up = true; break;
			case "down": i.Down = true; break;
			case "left": i.Left = true; break;
			case "right": i.Right = true; break;
			case "a": i.Confirm = true; break;
			case "b": i.Cancel = true; break;
			case "select": i.Toggle = true; break;
			case "start": i.Start = true; break;
		}
		m.Step(i);
		if (!m.Finished)
			m.Step(Idle);
	}

	// ---------------------------------------------------------------- Terrasmash-only (user rule 2026-10-22)

	static readonly TerrasmashMode[] AllModes =
		{ TerrasmashMode.Terrasmash, TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush };

	/// <summary>
	/// The cheats (Infinite Air Jumps, Immune To Everything) and the fast anchor (Insert, a Select hold, the pause menu's entry, the Fast anchor
	/// value of Main menu button behavior) work only in Terrasmash. In Melee's original modes they are off, and the pause menu's Fast anchor
	/// and Cheats rows are greyed out with a short reason. The rule, the rows and the flow's immediate toggle are tested here; the host files
	/// that ask the rule are read as text by <see cref="Glue"/>.
	/// </summary>
	static void TerrasmashOnly()
	{
		foreach (TerrasmashMode mode in AllModes)
		{
			bool terrasmash = mode == TerrasmashMode.Terrasmash;
			string name = TerrasmashModes.Name(mode);
			Check(TerrasmashModes.TerrasmashOnlyAllowed(mode) == terrasmash, $"{name}: the Terrasmash-only things are {(terrasmash ? "allowed" : "off")}");
			Check((TerrasmashModes.TerrasmashOnlyRefusal(mode) == null) == terrasmash, $"{name}: the reason exists exactly when they are off");
			Check(terrasmash || TerrasmashModes.TerrasmashOnlyRefusal(mode) == "only in Terrasmash mode", $"{name}: the reason is short and names the mode");
			foreach (PauseEntry e in System.Enum.GetValues<PauseEntry>())
			{
				bool extra = e == PauseEntry.FastAnchor || e == PauseEntry.Cheats;
				Check((PauseMenu.ModeRefusal(e, mode) != null) == (extra && !terrasmash), $"{name}: the {e} row is {(extra && !terrasmash ? "refused" : "left to the host")}");
			}

			// the menu itself: dimmed, the reason as its description, A on it is the error sound; the other rows are not touched
			var m = NewMenu(refusal: e => PauseMenu.ModeRefusal(e, mode), start: PauseEntry.FastAnchor);
			bool fastOn = m.Enabled((int)PauseEntry.FastAnchor), cheatsOn = m.Enabled((int)PauseEntry.Cheats);
			Check(fastOn == terrasmash && cheatsOn == terrasmash, $"{name}: the Fast anchor and Cheats rows are {(terrasmash ? "enabled" : "disabled")}");
			Check(m.Enabled((int)PauseEntry.MainScreen) && m.Enabled((int)PauseEntry.CharacterSelect) && m.Enabled((int)PauseEntry.BossFightHere) && m.Enabled((int)PauseEntry.MeleeSettings),
				$"{name}: Main screen, Back to character selection, Start boss fight here and Melee settings stay enabled");
			Check(terrasmash ? m.Description == PauseMenu.EntryDescriptions[(int)PauseEntry.FastAnchor] : m.Description == "Not now: only in Terrasmash mode.",
				$"{name}: the Fast anchor row says {(terrasmash ? "what it does" : "why it is off")}: {m.Description}");
			m.Step(new PauseMenuInput { Focus = true, Hovered = -1, Confirm = true });
			if (terrasmash)
				Check(m.Finished && m.Action == PauseAction.FastAnchor, $"{name}: A on Fast anchor places the anchor");
			else
				Check(!m.Finished && m.Sounds.Contains(3) && m.Action == PauseAction.None, $"{name}: A on the greyed Fast anchor is the error sound and nothing else");
			var c = NewMenu(refusal: e => PauseMenu.ModeRefusal(e, mode), start: PauseEntry.Cheats);
			Check(terrasmash ? c.Description == PauseMenu.EntryDescriptions[(int)PauseEntry.Cheats] : c.Description == "Not now: only in Terrasmash mode.",
				$"{name}: the Cheats row says {(terrasmash ? "what it does" : "why it is off")}: {c.Description}");
			c.Step(new PauseMenuInput { Focus = true, Hovered = -1, Confirm = true });
			Check(terrasmash ? c.Page == PausePage.Cheats : c.Page == PausePage.Main && !c.Finished && c.Sounds.Contains(3),
				$"{name}: A on Cheats {(terrasmash ? "opens its page" : "does not open it (error sound)")}");
		}

		// the flow: every immediate toggle (Insert, a Select hold, the pause menu's entry, the Fast anchor option, the Main menu fallback) is
		// ignored when the fast anchor is off; the question still opens; nothing is left running
		foreach (bool anchorActive in new[] { false, true })
		{
			string a = anchorActive ? "anchor placed" : "no anchor";
			var f = new AnchorFlow();
			Check(f.KeyG(true, anchorActive, true, 1, 2, fastAllowed: false) == KeyGAction.Ignore && !f.Busy, $"fast anchor off, menus up, {a}: a fast press is ignored");
			Check(f.KeyG(false, anchorActive, false, 1, 2, fastAllowed: false) == KeyGAction.Ignore && !f.Busy, $"fast anchor off, menus down, {a}: Main menu's fallback toggle is ignored");
			Check(f.KeyG(false, anchorActive, true, 1, 2, fastAllowed: false) == KeyGAction.Ask && f.State == AnchorFlowState.Asking, $"fast anchor off, {a}: the Main menu question still opens");
			var g = new AnchorFlow();
			KeyGAction on = g.KeyG(true, anchorActive, true, 1, 2, fastAllowed: true);
			Check(on == (anchorActive ? KeyGAction.RemoveAnchorNow : KeyGAction.PlaceAnchorNow), $"fast anchor on, {a}: the toggle happens ({on})");
			Check(new AnchorFlow().KeyG(true, anchorActive, true, 1, 2) == on, $"{a}: the default (no argument) is the old behaviour");
		}

		// the four ways in reach the same flow call: the decision's Fast (or the fallback) is what gets ignored
		var origin = MainMenuButtonBehavior.PauseMenu;
		Check(AnchorChord.Resolve(origin, false, true, SelectEdge.None).Fast, "Insert asks for the fast anchor, and the flow ignores it when it is off");
		Check(AnchorChord.Resolve(origin, false, false, SelectEdge.Hold).Fast, "holding Select asks for the fast anchor, and the flow ignores it when it is off");
		Check(AnchorChord.Resolve(MainMenuButtonBehavior.FastAnchor, true, false, SelectEdge.None).Fast, "the Fast anchor option on G asks for the fast anchor, and the flow ignores it when it is off");
		Check(AnchorChord.Resolve(MainMenuButtonBehavior.FastAnchor, false, false, SelectEdge.Tap).Fast, "the Fast anchor option on a Select tap asks for the fast anchor, and the flow ignores it when it is off");
	}

	// ---------------------------------------------------------------- Direct Controller Input, read once per plan (integration 1022)

	/// <summary>
	/// Bug review finding 6, low item: a plan with local humans on P2-P4 (made with the option ON, the select screen lets none join with it off)
	/// keeps the value the option had when the plan began, so switching it off in the middle of the match does not freeze their controllers
	/// (LocalPads feeds them only while it is on). A plan without such humans follows the live option as before.
	/// </summary>
	static void DirectInputLatch()
	{
		TerrasmashMatchPlan Plan(bool guest, bool guestHasFighter = true, PortKind guestKind = PortKind.Human)
		{
			var p = new TerrasmashMatchPlan { Mode = TerrasmashMode.Terrasmash };
			p.Kinds[0] = PortKind.Human; p.CharKinds[0] = 4; p.Cells[0] = 6;
			if (guest)
			{
				p.Kinds[2] = guestKind; p.CharKinds[2] = guestHasFighter ? 9 : -1; p.Cells[2] = 11; p.PadOf[2] = 2;
			}
			return p;
		}

		Check(!Plan(false).HasLocalGuests && Plan(true).HasLocalGuests, "a plan has local guests exactly when a human other than P1 has a fighter in it");
		Check(!Plan(true, guestHasFighter: false).HasLocalGuests && !Plan(true, guestKind: PortKind.Cpu).HasLocalGuests && !Plan(true, guestKind: PortKind.Closed).HasLocalGuests,
			"a human without a fighter, a CPU and a closed door are not guests");
		var p3 = Plan(false);
		p3.Kinds[3] = PortKind.Human; p3.CharKinds[3] = 1;
		Check(p3.HasLocalGuests, "P4 counts too");

		var guests = Plan(true);
		guests.LatchDirectInput(true);   // TerrasmashSystem.Begin: the option was on at Start
		Check(guests.DirectInput == true && guests.DirectInputNow(true), "a plan with guests: the option on at Start reads on");
		Check(guests.DirectInputNow(false), "a plan with guests: switching the option off mid-match does not freeze P2-P4 (it still reads on)");
		guests.LatchDirectInput(false);
		Check(guests.DirectInput == true && guests.DirectInputNow(false), "the option is read once per plan: a second latch does not overwrite the first");

		var single = Plan(false);
		single.LatchDirectInput(true);
		Check(single.DirectInputNow(true) && !single.DirectInputNow(false), "a plan without guests follows the live option (a single player sees the change at once)");

		var unlatched = Plan(true);
		Check(unlatched.DirectInput == null && unlatched.DirectInputNow(true) && !unlatched.DirectInputNow(false), "a plan that never began (no latch) follows the live option");

		var offAtStart = Plan(true);
		offAtStart.LatchDirectInput(false);
		Check(!offAtStart.DirectInputNow(true), "a plan with guests that began with the option off stays off (read once) even if it is switched on later");

		// "boss fight here" carries the same players on: it keeps the latch of the match it came from, not today's option
		var run = new BossRushPlan { Stock = 3 };
		var from = Plan(true);
		from.LatchDirectInput(true);
		TerrasmashMatchPlan here = TerrasmashMatchPlan.BossRushHere(from, run, 10, 20, 1, 1);
		Check(here.HasLocalGuests && here.DirectInput == true && here.DirectInputNow(false), "boss fight here: the same guests keep the option they began with");
		here.LatchDirectInput(false);   // TerrasmashSystem.Begin of the derived plan, option off now
		Check(here.DirectInputNow(false), "boss fight here: Begin does not overwrite it with today's value");
		Check(TerrasmashMatchPlan.BossRushHere(null, run, 10, 20, 1, 1).DirectInput == null, "boss fight here without a match: nothing to carry");
	}

	// ---------------------------------------------------------------- the pause menu's boss fight here (Grok review, user rules of 2026-10-22)

	/// <summary>
	/// In Terrasmash the picker's Start only summons the chosen bosses (BossHere), so its wording says so and refuses more than
	/// BossFightHere.MaxSpawnAtOnce; elsewhere a run starts on the arena that is up (the plan keeps its anchor and stage, nothing is built
	/// at the feet); pressing BACK on the character screen the pause menu opened leaves the screens.
	/// </summary>
	static void BossFightHereRules()
	{
		// the picker in spawn-only mode
		var s = new ModeMenuSession(null);
		s.OpenBossOnly();
		s.BossRush.SpawnOnly = true;
		MenuPress(s, new MenuInput { Left = true });
		for (int i = 0; i < 3; i++) MenuPress(s, new MenuInput { Down = true });
		int chosen = s.BossRush.SelectedCount;
		Check(chosen > BossFightHere.MaxSpawnAtOnce, "the first choice of the picker is every boss (more than the cap), which is why Start is capped: " + chosen);
		Check(s.BossRush.Description.Contains("Too many"), "Start says why it refuses a choice over the cap: " + s.BossRush.Description);
		MenuPress(s, new MenuInput { Confirm = true });
		Check(!s.Finished && !s.BossRush.Started, "Start with more bosses than the cap is the error, not a spawn of every boss");
		// two bosses chosen (the choice is the picker's own array)
		Array.Fill(s.BossRush.Selected, false);
		s.BossRush.Selected[0] = true;
		s.BossRush.Selected[1] = true;
		Check(s.BossRush.SelectedCount == 2 && s.BossRush.OnBars && s.BossRush.Cursor == (int)BossRushMenu.Bar.Start, "two bosses chosen, the cursor on Start");
		Check(s.BossRush.Description.Contains("appear around you, as if summoned") && !s.BossRush.Description.Contains("The fight starts"), "Start says the bosses appear around you: " + s.BossRush.Description);
		MenuPress(s, new MenuInput { Confirm = true });
		Check(s.Finished && s.Picked == TerrasmashMode.BossRush, "Start with a choice under the cap finishes (the host then summons them)");

		// the picker names what Terraria's own summon needs under the Golem and Duke Fishron (Sol review, finding 6), only where it only summons
		bool Reach(ModeMenuSession ms, string id)
		{
			int target = BossRushRoster.IndexOf(id);
			for (int i = 0; i < 60 && ms.BossRush.Cursor != target; i++)
			{
				BossRushMenu bm = ms.BossRush;
				if (bm.OnBars || bm.OnHeader || bm.Cursor / BossRushMenu.Columns < target / BossRushMenu.Columns)
					MenuPress(ms, new MenuInput { Down = true });
				else if (bm.Cursor < target)
					MenuPress(ms, new MenuInput { Right = true });
				else
					MenuPress(ms, new MenuInput { Left = true });
			}
			return ms.BossRush.Cursor == target && !ms.BossRush.OnBars && !ms.BossRush.OnHeader;
		}
		var gs = new ModeMenuSession(null);
		gs.OpenBossOnly();
		gs.BossRush.SpawnOnly = true;
		Check(Reach(gs, "plantera") && !gs.BossRush.Description.Contains("Lihzahrd") && !gs.BossRush.Description.Contains("fishing"), "Terrasmash picker: nothing under a boss that needs nothing (Plantera): " + gs.BossRush.Description);
		Check(Reach(gs, "golem") && gs.BossRush.Description.Contains("Lihzahrd altar"), "... under the Golem it says to stand near a Lihzahrd altar: " + gs.BossRush.Description);
		Check(Reach(gs, "duke-fishron") && gs.BossRush.Description.Contains("fishing line"), "... and under Duke Fishron to cast the fishing line first: " + gs.BossRush.Description);
		var rs = new ModeMenuSession(null);
		rs.OpenBossOnly();
		Check(Reach(rs, "golem") && !rs.BossRush.Description.Contains("Lihzahrd altar"), "outside Terrasmash (a run on the arena) the Golem's line is the old one: " + rs.BossRush.Description);

		// the plan of a run in place keeps the arena that is up
		var from = new TerrasmashMatchPlan { Mode = TerrasmashMode.Stock, CreateFd = true, AnchorTileX = 800, AnchorTileY = 300, Stage = ArenaStage.BigBattlefield };
		from.Kinds[0] = PortKind.Human; from.CharKinds[0] = 4; from.Cells[0] = 6;
		var run = new BossRushPlan { Stock = 3 };
		TerrasmashMatchPlan keep = TerrasmashMatchPlan.BossRushHere(from, run, 120, 340, 1, 1, keepArena: true);
		Check(keep.AnchorTileX == 800 && keep.AnchorTileY == 300 && keep.Stage == ArenaStage.BigBattlefield && !keep.CreateFd,
			"a run in place keeps the arena's anchor tile and stage, and builds nothing");
		TerrasmashMatchPlan feet = TerrasmashMatchPlan.BossRushHere(from, run, 120, 340, 1, 1);
		Check(feet.AnchorTileX == 120 && feet.AnchorTileY == 340 && !feet.CreateFd, "without an arena (the default) it is the feet tile, as before");
		var noAnchor = new TerrasmashMatchPlan { Mode = TerrasmashMode.Stock };
		noAnchor.Kinds[0] = PortKind.Human; noAnchor.CharKinds[0] = 4;
		Check(TerrasmashMatchPlan.BossRushHere(noAnchor, run, 120, 340, 1, 1, keepArena: true).AnchorTileX == 120, "a source plan with no anchor cannot be kept: the feet tile");

		// BACK on the character screen of the pause menu leaves the screens
		var cs = new AnchorFlow();
		Check(!cs.BackLeavesScreens, "idle: BACK leaves nothing");
		cs.RequestFromPauseMenu(FlowScreen.TerrasmashCharacterScreen);
		Check(!cs.BackLeavesScreens, "before the screen is up it is not 'in the menus' yet");
		cs.ReleaseStep(false, true);
		cs.MenusOpened(true);
		Check(cs.BackLeavesScreens, "the pause menu's character screen is up: BACK leaves the screens (the snapshot is put back)");
		cs.Watch(false);
		Check(!cs.BackLeavesScreens && cs.TakeRestore(), "... and once no screen is up the transaction ends and the snapshot is due");
		var main = new AnchorFlow();
		main.RequestFromPauseMenu(FlowScreen.ModeMenu);
		main.ReleaseStep(false, true);
		main.MenusOpened(true);
		Check(!main.BackLeavesScreens, "the pause menu's Main screen keeps the old rule (the mode menu)");
		var g = new AnchorFlow();
		g.KeyG(false, false, true, 1, 2);
		g.Answer(true);
		g.ReleaseStep(false, true);
		g.MenusOpened(true);
		Check(!g.BackLeavesScreens, "key G's Yes keeps the old rule too");
	}

	/// <summary>
	/// The host files that ask the rule, read as text: each must still ask <c>TerrasmashModes.TerrasmashOnlyAllowed</c>, and no other file may
	/// toggle the anchor behind the gate. <paramref name="control"/> cuts one check's text out first and that check must then fail.
	/// </summary>
	/// <summary>The code of a C# file without its // and block comments (enough for a word search; a "//" inside a string cuts that line).</summary>
	static string NoComments(string text)
		=> System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(text, @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline), @"//[^\n]*", "");

	static int Glue(string common, string control)
	{
		string Text(string rel) => System.IO.File.ReadAllText(System.IO.Path.Combine(common, rel));
		string Cut(string check, string text, string needle) => control == check ? text.Replace(needle, "") : text;

		string hit = Cut("hit", Text("Combat/HitBridge.cs"), "TerrasmashOnlyAllowed(");
		int at = hit.IndexOf("static bool CheatImmune(int slot)", System.StringComparison.Ordinal);
		string body = at < 0 ? "" : hit.Substring(at, Math.Min(500, hit.Length - at));
		Check(body.Contains("TerrasmashOnlyAllowed(") && body.Contains("CheatsConfig.Immune") && body.Contains("IsHumanVictim"),
			"hit: HitBridge.CheatImmune asks the mode rule (the hit bridge and the lava both go through it)");
		string lava = Text("Combat/HitBridgeLava.cs");
		Check(lava.Contains("HitBridge.CheatImmune(slot)"), "lava: the lava's suspension goes through HitBridge.CheatImmune");
		string cheats = Text("Configs/CheatsConfig.cs");
		Check(!cheats.Contains("TerrasmashSystem"), "config: the cheat config page stays Terraria-free (the rule is asked by its readers)");

		string air = Cut("air", Text("Terrasmash/InfiniteAirJumps.cs"), "TerrasmashModes.TerrasmashOnlyAllowed(TerrasmashSystem.Mode) && ");
		Check(air.Contains("TerrasmashModes.TerrasmashOnlyAllowed(TerrasmashSystem.Mode) && CheatsConfig.Get?.InfiniteAirJumps == true"),
			"air: Infinite Air Jumps asks the mode rule");

		string cssHere = Cut("bhff", Text("UI/Css/CssSystem.cs"), "plan.FriendlyFire = Rules.FriendlyFire;");
		int hereAt = cssHere.IndexOf("TerrasmashMatchPlan.BossRushHere(source,", System.StringComparison.Ordinal);
		int ffAt = cssHere.IndexOf("plan.FriendlyFire = Rules.FriendlyFire;", System.StringComparison.Ordinal);
		int ffBeginAt = hereAt < 0 ? -1 : cssHere.IndexOf("OnStageConfirmed(plan);", hereAt, System.StringComparison.Ordinal);
		Check(hereAt >= 0 && ffAt > hereAt && ffBeginAt > ffAt, "bhff: boss fight here takes friendly fire from the saved rules, as the Boss Rush character screen does");

		string flow = Cut("flow", Text("Terrasmash/AnchorFlowSystem.cs"), "fastAllowed)");
		Check(flow.Contains("TerrasmashModes.TerrasmashOnlyAllowed(TerrasmashSystem.Mode)") && flow.Contains("Flow.KeyG(fast, MeleeModes.AnchorActive, menus, tx, ty, fastAllowed)"),
			"flow: OnKeyG hands the mode rule to the flow");

		string pause = Cut("pause", Text("Terrasmash/PauseMenuSystem.cs"), "PauseMenu.ModeRefusal(e, TerrasmashSystem.Mode)");
		Check(pause.Contains("PauseMenu.ModeRefusal(e, TerrasmashSystem.Mode)"), "pause: the pause menu's Refusal asks the mode rule first");

		// the only anchor toggle outside the engine wrapper itself (and the lab's debug scenario) is ModesPlayer.Act, behind OnKeyG
		int toggles = 0;
		string via = null;
		foreach (string file in System.IO.Directory.GetFiles(common, "*.cs", System.IO.SearchOption.AllDirectories))
		{
			string name = System.IO.Path.GetFileName(file);
			if (name == "MeleeModes.cs" || name == "LabScenario.cs")
				continue;
			string t = System.IO.File.ReadAllText(file);
			int n = System.Text.RegularExpressions.Regex.Matches(t, @"MeleeModes\.ToggleAnchor\(").Count;
			if (n > 0)
				via = name;
			toggles += n;
		}
		string modes = Cut("toggle", Text("Modes/ModesSystem.cs"), "AnchorFlowSystem.OnKeyG(");
		int act = modes.IndexOf("private void Act(", System.StringComparison.Ordinal);
		int toggle = modes.IndexOf("MeleeModes.ToggleAnchor(", System.StringComparison.Ordinal);
		int gate = modes.IndexOf("AnchorFlowSystem.OnKeyG(", act < 0 ? 0 : act, System.StringComparison.Ordinal);
		Check(toggles == 1 && via == "ModesSystem.cs" && act >= 0 && gate > act && toggle > gate,
			$"toggle: the anchor is toggled in one place ({toggles} in {via}), after OnKeyG in ModesPlayer.Act");

		// Direct Controller Input: Begin latches the option into the plan, and the one reader the engine's feeds ask goes through the plan
		string begin = Cut("latch", Text("Terrasmash/TerrasmashMatch.cs"), "plan.LatchDirectInput(MeleeControls.DirectOption);");
		int beginAt = begin.IndexOf("public static void Begin(TerrasmashMatchPlan plan)", System.StringComparison.Ordinal);
		int latchAt = begin.IndexOf("plan.LatchDirectInput(MeleeControls.DirectOption);", beginAt < 0 ? 0 : beginAt, System.StringComparison.Ordinal); // terrarian-p1 added an earlier latch in another method
		int planAt = begin.IndexOf("Plan = plan;", beginAt < 0 ? 0 : beginAt, System.StringComparison.Ordinal);
		Check(beginAt >= 0 && latchAt > beginAt && planAt > latchAt, "latch: TerrasmashSystem.Begin latches the option before the plan is published");
		string controls = Cut("direct", Text("Input/MeleeControls.cs"), "DirectNow &&");
		Check(controls.Contains("ControllersDirect\r\n\t\t\t=> DirectNow &&") || controls.Contains("ControllersDirect\n\t\t\t=> DirectNow &&"),
			"direct: MeleeControls.ControllersDirect reads the option through the plan");

		// the pause menu's boss fight here: Terrasmash only summons; elsewhere the participants are worked out before anything ends; the picker of P2-P4
		// reads their controller only; BACK on the pause menu's character screen leaves; no chat for the pause menu's refused Main screen
		string css = Text("UI/Css/CssSystem.cs");
		string endMenu = Cut("bhkind", css, "BossFightHere.KindFor(TerrasmashSystem.Mode) == BossHereKind.SpawnOnly");
		int endAt = endMenu.IndexOf("private static void EndMenu()", System.StringComparison.Ordinal);
		string endBody = endAt < 0 ? "" : endMenu.Substring(endAt, Math.Min(2200, endMenu.Length - endAt));
		int spawnIf = endBody.IndexOf("BossFightHere.KindFor(TerrasmashSystem.Mode) == BossHereKind.SpawnOnly", System.StringComparison.Ordinal);
		int spawnAt = endBody.IndexOf("BossHere.Spawn(_menuBossRush)", System.StringComparison.Ordinal);
		int runAt = endBody.IndexOf("StartBossRushHere(_menuBossRush)", System.StringComparison.Ordinal);
		Check(spawnIf >= 0 && spawnAt > spawnIf && runAt > spawnAt, "bhkind: EndMenu summons in Terrasmash and starts a run elsewhere");
		string startRun = Cut("bhorder", css, "BossFightHere.MayEndFight(people.Count)");
		int runBody = startRun.IndexOf("private static void StartBossRushHere(", System.StringComparison.Ordinal);
		string runText = runBody < 0 ? "" : startRun.Substring(runBody, Math.Min(7500, startRun.Length - runBody));
		int mayAt = runText.IndexOf("BossFightHere.MayEndFight(people.Count)", System.StringComparison.Ordinal);
		int endsAt = runText.IndexOf("EndMatchKeepingArena(", System.StringComparison.Ordinal);
		int endFightAt = runText.IndexOf("AnchorFlowSystem.EndFightNow(", System.StringComparison.Ordinal);
		int stageAt = runText.IndexOf("OnStageConfirmed(plan);", System.StringComparison.Ordinal);
		Check(mayAt >= 0 && endsAt > mayAt && endFightAt > mayAt && stageAt > endsAt && runText.Contains("StartRefusal()") && !runText.Contains("RemoveIfPlaced"),
			"bhorder: the run in place works the participants out before it ends the fight, keeps the arena's floor, and obeys the boss refusal");
		// Sol review of round 2, finding 3: the restart on the arena keeps the players' floor, the long floor included
		string keep = Cut("bhfloor", Text("Terrasmash/TerrasmashMatch.cs"), "keepArena: true");
		int keepAt = keep.IndexOf("public static string EndMatchKeepingArena(", System.StringComparison.Ordinal);
		string keepBody = keepAt < 0 ? "" : keep.Substring(keepAt, Math.Min(1500, keep.Length - keepAt));
		string ended = Text("BossRush/BossRushSystem.cs");
		int endedAt = ended.IndexOf("internal static void OnMatchEnded(", System.StringComparison.Ordinal);
		string endedBody = endedAt < 0 ? "" : ended.Substring(endedAt, Math.Min(900, ended.Length - endedAt));
		Check(keepBody.Contains("OnMatchEnded(why, keepArena: true)") && endedBody.Contains("BossFightHere.FloorAtMatchEnd(keepArena) == FloorEnd.WhenFree") && endedBody.Contains("RequestNormal()")
		      && endedBody.IndexOf("RequestNormal()", System.StringComparison.Ordinal) < endedBody.IndexOf("RemoveNow(why)", System.StringComparison.Ordinal),
			"bhfloor: EndMatchKeepingArena asks the long floor to go when nobody stands on it (OnMatchEnded keepArena), it does not remove it from under the players");
		string bossHere = Text("BossRush/BossHere.cs");
		string[] forbidden = { "PlaceAnchor", "RemoveAnchor", "FinalDestination", "TerrasmashSystem.Begin", "StageSelectSystem", "CssSystem", "Main.dayTime", "Main.time", "Main.bgStyle", "EndFightNow", "BossRushSystem.BeginRun" };
		string checkedText = control == "bhpure" ? bossHere + "\n// PlaceAnchor(x);" : bossHere;   // the control adds an anchor call to the summon
		string offending = string.Join(", ", System.Array.FindAll(forbidden, w => checkedText.Contains(w)));
		Check(bossHere.Contains("NPC.SpawnOnPlayer(Main.myPlayer, r.Type)") && offending.Length == 0,
			"bhpure: the Terrasmash summon is Terraria's own path and touches no arena, run, screen, background or time" + (offending.Length > 0 ? ": " + offending : ""));
		// Sol review of round 2, findings 4 and 6: multiplayer stays off with its reason, before anything is summoned; the Golem's altar and Duke Fishron's
		// bobber are checked before the summon window opens, and nothing is placed by this mod (no SpawnBoss, no offset); a boss that cannot appear is said
		int spAt = bossHere.IndexOf("internal static SpawnResult Spawn(", System.StringComparison.Ordinal);
		string spawnText = spAt < 0 ? "" : bossHere.Substring(spAt, Math.Min(3200, bossHere.Length - spAt));
		string mpText = Cut("bhmp", spawnText, "BossFightHere.MultiplayerRefusal");
		int mpAt = mpText.IndexOf("Main.netMode != NetmodeID.SinglePlayer", System.StringComparison.Ordinal);
		int mpUse = mpText.IndexOf("BossFightHere.MultiplayerRefusal", System.StringComparison.Ordinal);
		int mpWindow = mpText.IndexOf("Groups.BeginSummon(", System.StringComparison.Ordinal);
		Check(mpAt >= 0 && mpUse > mpAt && mpWindow > mpUse && Cut("bhmp", Text("Terrasmash/PauseMenuSystem.cs"), "return BossFightHere.MultiplayerRefusal;").Contains("return BossFightHere.MultiplayerRefusal;"),
			"bhmp: Start boss fight here is refused outside single player with its reason, before any summon, and the pause menu says the same words");
		string needText = Cut("bhneeds", spawnText, "Missing(stage, p)");
		int missAt = needText.IndexOf("Missing(stage, p)", System.StringComparison.Ordinal);
		int summonAt = needText.IndexOf("Groups.BeginSummon(stage)", System.StringComparison.Ordinal);
		Check(missAt >= 0 && summonAt > missAt && !bossHere.Contains("SpawnBoss(") && !bossHere.Contains("NearPlayer") && bossHere.Contains("TileID.LihzahrdAltar") && bossHere.Contains("pr.bobber && pr.owner == p.whoAmI"),
			"bhneeds: the altar and the bobber are looked for before the window opens, and the Golem and Duke Fishron are placed by Terraria's SpawnOnPlayer only");
		// the project's NO-CHAT rule: the spawn writes nothing to the chat (not even the mod's own colour); a problem is the error sound, the log, the picker's hint and the tooltip
		int spawnedAt = css.IndexOf("var spawned = global::MeleeTerraria.Common.BossRush.BossHere.Spawn(_menuBossRush);", System.StringComparison.Ordinal);
		string spawnedText = spawnedAt < 0 ? "" : css.Substring(spawnedAt, Math.Min(700, css.Length - spawnedAt));
		if (control == "bhnochat")
			spawnedText += "\nMain.NewText(spawned.Log, new Microsoft.Xna.Framework.Color(255, 200, 120));";   // the control: a chat line again
		string hereText = control == "bhnochat" ? bossHere + "\nclass X { void F() { Terraria.Main.NewText(\"x\"); } }" : bossHere;
		Check(spawnedText.Contains("Log(\"boss fight here (Terrasmash): \" + spawned.Log);") && spawnedText.Contains("if (spawned.Problem)") && spawnedText.Contains("PlayMenuSound(3);")
		      && !spawnedText.Contains("NewText") && !hereText.Contains("NewText") && !hereText.Contains("ChatHelper") && !hereText.Contains("BroadcastChatMessage"),
			"bhnochat: the spawn writes nothing to the chat; a skipped boss or an enrage that cannot be hidden goes to client.log and the error sound");
		// Sol review of round 2, finding 1: the AI of a spawned boss is told it is night (the two detours answer for the night only while the lie is in
		// place), the live world sets that through the lie, the AI call is the strict one (never the real world), and nothing writes the world's clock
		string timeText = Cut("bhtime", bossHere, "!TimeAsk.Shown && orig()");
		Check(timeText.Contains("On_Main.IsItDay += IsItDayDetour;") && timeText.Contains("On_NPC.ShouldEmpressBeEnraged += EmpressDetour;") && timeText.Contains("On_Main.IsItDay -= IsItDayDetour;")
		      && timeText.Contains("On_NPC.ShouldEmpressBeEnraged -= EmpressDetour;") && timeText.Contains("IsItDayDetour(On_Main.orig_IsItDay orig) => !TimeAsk.Shown && orig();")
		      && timeText.Contains("EmpressDetour(On_NPC.orig_ShouldEmpressBeEnraged orig) => !TimeAsk.Shown && orig();"),
			"bhtime: Main.IsItDay and NPC.ShouldEmpressBeEnraged answer no while the lie is in place, and the game's own answer otherwise");
		string liveEnv = Text("BossRush/BossRushEnvironment.cs");
		Check(Cut("bhlive", liveEnv, "TimeAsk.Shown").Contains("public bool NightDecisions { get => TimeAsk.Shown; set => TimeAsk.Shown = value; }")
		      && !liveEnv.Contains("dayTime") && !liveEnv.Contains("Main.time") && !bossHere.Contains("dayTime") && !bossHere.Contains("Main.time"),
			"bhlive: the live world sets the hour's answer through the lie and writes no clock (BossRushEnvironment, BossHere)");
		string runAi = Cut("bhstrict", Text("BossRush/BossRushSystem.cs"), "BossHere.RunAtHome(self, in home, () => orig(self));");
		int rahAt = bossHere.IndexOf("internal static void RunAtHome(", System.StringComparison.Ordinal);
		string rahText = rahAt < 0 ? "" : bossHere.Substring(rahAt, Math.Min(900, bossHere.Length - rahAt));
		Check(runAi.Contains("BossHere.RunAtHome(self, in home, () => orig(self));") && Cut("bhstrict", rahText, "BossEnvironment.RunExact(").Contains("BossEnvironment.RunExact(LiveEnvironment.Instance, in home, ai)")
		      && runAi.IndexOf("if (BossHere.WantsHome(self))", System.StringComparison.Ordinal) < runAi.IndexOf("BossHere.RunAtHome(", System.StringComparison.Ordinal),
			"bhstrict: a spawned boss's AI runs through the strict call (held back while a save holds the statics, never in the real world)");
		// the tooltip names the bosses the table covers and those it does not, and the notes of the summon
		string tip = System.IO.File.ReadAllText(System.IO.Path.Combine(common, "..", "Localization", "en-US_Mods.MeleeTerraria.Configs.CheatsConfig.hjson"));
		tip = Cut("bhtip", tip, "Plantera in the Underworld");
		string[] tipWords = { "Eye of Cthulhu", "Twins", "Destroyer", "Skeletron", "Skeletron Prime", "Empress of Light", "Queen Bee", "Plantera", "Golem", "Brain of Cthulhu", "Eater of Worlds", "Duke Fishron",
			"Desert Scourge", "Hive Mind", "Perforator Hive", "Plaguebringer Goliath", "Dragonfolly", "Polterghast", "Ceaseless Void", "Old Duke", "Anahita", "Leviathan",
			"Plantera in the Underworld", "top 50 tiles", "Aquatic Scourge", "Brimstone Elemental", "Primordial Wyrm", "Providence", "Calamity's own AI",
			"Lihzahrd altar within 20 tiles", "fishing line", "has awoken", "quiet-chat", "Single player only" };
		var tipMissing = System.Array.FindAll(tipWords, w => !tip.Contains(w));
		Check(tipMissing.Length == 0, "bhtip: the Respect boss biome/time enrage tooltip names every boss covered, those that are not, the altar and bobber, the hidden announcement and single player" + (tipMissing.Length > 0 ? ": missing " + string.Join(", ", tipMissing) : ""));
		string ai = Cut("bhai", Text("BossRush/BossRushSystem.cs"), "BossHere.WantsHome(self)");
		Check(ai.Contains("if (BossHere.WantsHome(self))"), "bhai: a pause-menu boss's AI is shown its home through the same detour a run's boss is");
		int menuInput = css.IndexOf("private static MenuInput ReadMenuInput()", System.StringComparison.Ordinal);
		string readInput = menuInput < 0 ? "" : css.Substring(menuInput, Math.Min(900, css.Length - menuInput));
		Check(Cut("bhpad", readInput, "raw = new CssRawInput { Focus = raw.Focus };").Contains("raw = new CssRawInput { Focus = raw.Focus };") && !readInput.Contains("MouseWheel = raw.MouseWheel"),
			"bhpad: the picker of P2-P4 keeps only the focus of the window (no mouse position, click or wheel)");
		int backAt = css.IndexOf("private static void OnBack()", System.StringComparison.Ordinal);
		string back = backAt < 0 ? "" : css.Substring(backAt, Math.Min(900, css.Length - backAt));
		Check(Cut("bhback", back, "AnchorFlowSystem.Flow.BackLeavesScreens").Contains("AnchorFlowSystem.Flow.BackLeavesScreens"), "bhback: BACK asks whether the pause menu's character screen is up");
		int leaves = back.IndexOf("BackLeavesScreens)", System.StringComparison.Ordinal), stays = back.IndexOf("_backToMenu = true;", System.StringComparison.Ordinal);
		Check(leaves >= 0 && stays > leaves && Cut("bhmusic", back.Substring(leaves, stays - leaves), "_music?.FadeOut(30);").Contains("_music?.FadeOut(30);"), "bhmusic: that BACK also ends the menu song (no menu comes back to keep it)");
		string flowSys = Cut("bhchat", Text("Terrasmash/AnchorFlowSystem.cs"), "!characterScreen && !pause");
		Check(flowSys.Contains("if (!characterScreen && !pause)"), "bhchat: the pause menu's refused Main screen writes to client.log only");
		// menu-ab: Save and exit is Terraria's own (IngameOptions.Draw's "Save & Exit": Steam play time, every mod system's PreSaveAndQuit, the menu mode, then
		// WorldGen.SaveAndQuit), run by the host once the menu is closed; and the mode menu / boss picker read a controller through its MENU map
		string saveSys = Cut("saveexit", Text("Terrasmash/PauseMenuSystem.cs"), "SystemLoader.PreSaveAndQuit();");
		int saveAt = saveSys.IndexOf("private static void SaveAndExitNow()", System.StringComparison.Ordinal);
		string saveBody = saveAt < 0 ? "" : saveSys.Substring(saveAt, Math.Min(1500, saveSys.Length - saveAt));
		int sPlay = saveBody.IndexOf("SteamedWraps.StopPlaytimeTracking();", System.StringComparison.Ordinal), sPre = saveBody.IndexOf("SystemLoader.PreSaveAndQuit();", System.StringComparison.Ordinal);
		int sMode = saveBody.IndexOf("Main.menuMode = 10;", System.StringComparison.Ordinal), sMenu = saveBody.IndexOf("Main.gameMenu = true;", System.StringComparison.Ordinal), sSave = saveBody.IndexOf("WorldGen.SaveAndQuit();", System.StringComparison.Ordinal);
		Check(sPlay >= 0 && sPre > sPlay && sMode > sPre && sMenu > sMode && sSave > sMenu, "saveexit: Save and exit runs Terraria's own steps in its own order (play time, PreSaveAndQuit, menu mode, SaveAndQuit)");
		string saveHook = Cut("saverun", Text("Terrasmash/PauseMenuSystem.cs"), "SaveAndExit = SaveAndExitNow,");
		Check(saveHook.Contains("SaveAndExit = SaveAndExitNow,") && saveHook.Contains("hooks.Run(action)"), "saverun: the host hands the action to the hooks, Save and exit to SaveAndExitNow");
		string cssPad = Cut("padmenu", css, "input.AddPad(MeleeGamepads.Get(k).Unmapped(), MenuPad.MapForPad(k));");
		Check(cssPad.Contains("input.AddPad(MeleeGamepads.Get(k).Unmapped(), MenuPad.MapForPad(k));") && !cssPad.Contains("ToMeleePad(MeleeGamepads.Get(k), ButtonMapNow())"),
			"padmenu: the mode menu and the boss picker read each controller through its own menu map (accept = the printed A)");


		// astra-r2: what a player holds when the pause menu or the stage select closes does not reach the fighter (the padpause suite runs the mask)
		foreach (var (file, from, read, close) in new[]
		{
			("Terrasmash/PauseMenuSystem.cs", "private static void StepMenu()", "ReadInput(out bool escape);", null),
			("Terrasmash/PauseMenuSystem.cs", "private static void StepClosing()", "bool held = AnyButtonHeld();", "if (!_guard.Step(held, focus))"),
			("Terrasmash/StageSelectSystem.cs", "public override void UpdateUI(", "StageInput input = ReadInput();", "private static void Finish()"),
		})
		{
			string shutBody = Cut("maskarm", Cut("maskopen", Text(file), "PadReleaseMask.WhileOpen();"), "PadReleaseMask.Arm();");
			shutBody = shutBody.Substring(Math.Max(0, shutBody.IndexOf(from, System.StringComparison.Ordinal)));
			int polled = shutBody.IndexOf(read, System.StringComparison.Ordinal), whileOpen = shutBody.IndexOf("PadReleaseMask.WhileOpen();", System.StringComparison.Ordinal);
			Check(polled >= 0 && whileOpen > polled && whileOpen - polled < 120, "maskopen: " + file + " " + from + " tells the mask what is held, right after its read");
			if (close == null)
				continue;
			int shut = shutBody.IndexOf(close, System.StringComparison.Ordinal), arm = shutBody.IndexOf("PadReleaseMask.Arm();", System.StringComparison.Ordinal);
			Check(shut >= 0 && arm > shut, "maskarm: " + file + " arms the mask when it closes");
		}

		string pauseSys = Cut("bhrefusal", Text("Terrasmash/PauseMenuSystem.cs"), "MatchEnvironmentSystem.StartRefusal()");
		Check(pauseSys.Contains("BossFightHere.KindFor(TerrasmashSystem.Mode) == BossHereKind.KeepArenaRun") && pauseSys.Contains("MatchEnvironmentSystem.StartRefusal()"),
			"bhrefusal: outside Terrasmash the boss fight is refused (dimmed, with the reason) while a boss of Terraria is alive");

		// Autotest phase 1 (lab-only, written by Grok without a compiler): pure types nobody calls yet. In a normal game they do nothing: no ModSystem,
		// no hook, no static constructor, no environment or Main read, nothing written; and no other file of the mod mentions them.
		// The autotest sources are the lab's own: the published tree does not carry them, and these two checks have nothing to read there.
		string autotestDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(common, "Debug", "Autotest"));
		if (System.IO.Directory.Exists(autotestDir))
		{
			string[] autotestFiles = System.IO.Directory.GetFiles(autotestDir, "*.cs");
			string[] banned = { "ModSystem", "ModPlayer", "ModNPC", "GlobalNPC", "GlobalItem", "GlobalProjectile", "GlobalTile", "ModContent", "using Terraria", "Main.", "GetEnvironmentVariable",
				"File.Write", "File.Append", "File.Create", "File.Delete", "Directory.Create", "Directory.Delete", "StreamWriter", "FileStream", "Process.", "ModuleInitializer", "Console." };
			// T3.3's writer is the one autotest file allowed to touch disk. The gate control still poisons AutotestGate.cs.
			string[] recorderBan = { "ModSystem", "ModPlayer", "ModNPC", "GlobalNPC", "GlobalItem", "GlobalProjectile", "GlobalTile", "ModContent", "using Terraria", "Main.", "GetEnvironmentVariable",
				"Process.", "ModuleInitializer", "Console." };
			var bannedFound = new System.Collections.Generic.List<string>();
			foreach (string file in autotestFiles)
			{
				string text = NoComments(System.IO.File.ReadAllText(file));
				if (control == "autotestinert" && file.EndsWith("AutotestGate.cs", System.StringComparison.Ordinal))
					text += "\nclass X { void F(string p) { System.IO.File.WriteAllText(p, p); } }";   // the control: a type that writes a file
				string[] words = file.EndsWith("AutotestRecorder.cs", System.StringComparison.Ordinal) ? recorderBan : banned;
				foreach (string word in words)
					if (text.Contains(word))
						bannedFound.Add(System.IO.Path.GetFileName(file) + ": " + word);
				if (System.Text.RegularExpressions.Regex.IsMatch(text, @"static\s+Autotest\w+\s*\(\s*\)\s*(\{|$|\n)"))
					bannedFound.Add(System.IO.Path.GetFileName(file) + ": a static constructor");
			}
			Check(autotestFiles.Length >= 6 && bannedFound.Count == 0, "autotestinert: the autotest types touch no game hook, no environment, no file write" + (bannedFound.Count > 0 ? ": " + string.Join(", ", bannedFound) : ""));
			var callers = new System.Collections.Generic.List<string>();
			foreach (string file in System.IO.Directory.GetFiles(common, "*.cs", System.IO.SearchOption.AllDirectories))
			{
				if (System.IO.Path.GetFullPath(file).StartsWith(autotestDir, System.StringComparison.OrdinalIgnoreCase))
					continue;
				string text = NoComments(System.IO.File.ReadAllText(file));
				if (control == "autotestcallers" && file.EndsWith("LabScript.cs", System.StringComparison.Ordinal))
					text += "\nclass X { object F() => MeleeTerraria.Common.Debug.Autotest.AutotestGate.Enabled(null, null); }";   // the control: the lab script asks the gate
				if (System.Text.RegularExpressions.Regex.IsMatch(text, @"\bAutotest(Gate|Rng|Plan|Planner|Coverage|Detectors|Stations)\b"))
					callers.Add(System.IO.Path.GetFileName(file));
			}
			Check(callers.Count == 0, "autotestcallers: no other file of the mod calls the autotest types in phase 1 (a normal game cannot reach them)" + (callers.Count > 0 ? ": " + string.Join(", ", callers) : ""));
		}

		// a controller on an NA door, Direct Controller Input off: the host releases its hand (CssInput.HandStaysWithController)
		string host = Cut("sticky", Text("UI/Css/CssHost.cs"), "CssInput.HandStaysWithController(kind, Session?.HumanPads ?? true)");
		Check(host.Contains("_sticky[d] = CssInput.HandStaysWithController(kind, Session?.HumanPads ?? true) ? _hands[d] : -1;"),
			"sticky: CssHost.HandleSetupEvents asks CssInput.HandStaysWithController before it keeps a hand");

		// the audio Init forgets the last attempt's refusal before anything can return early (the log quotes InitPath only when it is Refused)
		string audio = Cut("audio", Text("Engine/Native.Audio.cs"), "InitPath = default;");
		int audioInit = audio.IndexOf("public static int Init(string audioRoot)", System.StringComparison.Ordinal);
		string audioBody = audioInit < 0 ? "" : audio.Substring(audioInit, Math.Min(700, audio.Length - audioInit));
		int resetAt = audioBody.IndexOf("InitPath = default;", System.StringComparison.Ordinal);
		int firstReturn = audioBody.IndexOf("return ", System.StringComparison.Ordinal);
		Check(resetAt >= 0 && firstReturn > resetAt, "audio: NativeAudio.Init clears InitPath before its first early return (no stale refusal in the log)");

		Console.WriteLine($"PAUSE MENU GLUE TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	// ---------------------------------------------------------------- the option

	static void Option()
	{
		Check(MainMenuButtonDefaults.Default == MainMenuButtonBehavior.PauseMenu, "the default is Pause menu");
		Check((int)MainMenuButtonBehavior.FastAnchor == 0 && (int)MainMenuButtonBehavior.MainMenu == 1 && (int)MainMenuButtonBehavior.PauseMenu == 2,
			"the saved numbers stay 0 (Fast anchor) and 1 (Main menu); Pause menu is 2");
	}

	static int Runs(AnchorDecision d, out int menus, out int pauses)
	{
		int fast = 0, m = 0, p = 0;
		AnchorChord.Apply(d, () => fast++, () => m++, () => p++);
		menus = m;
		pauses = p;
		return fast;
	}

	static void Chord()
	{
		var o = MainMenuButtonBehavior.PauseMenu;
		Check(Runs(AnchorChord.Resolve(o, true, false, SelectEdge.None), out int menus, out int pauses) == 0 && menus == 0 && pauses == 1, "G opens the pause menu");
		Check(Runs(AnchorChord.Resolve(o, false, false, SelectEdge.Tap), out menus, out pauses) == 0 && menus == 0 && pauses == 1, "a Select tap opens the pause menu");
		Check(Runs(AnchorChord.Resolve(o, false, false, SelectEdge.Hold), out menus, out pauses) == 1 && menus == 0 && pauses == 0, "holding Select still places the anchor");
		Check(Runs(AnchorChord.Resolve(o, false, true, SelectEdge.None), out menus, out pauses) == 1 && menus == 0 && pauses == 0, "Insert still places the anchor");
		Check(Runs(AnchorChord.Resolve(o, true, true, SelectEdge.None), out menus, out pauses) == 1 && menus == 0 && pauses == 1, "G with Insert: one toggle and one pause menu");
		Check(Runs(AnchorChord.Resolve(MainMenuButtonBehavior.MainMenu, true, false, SelectEdge.None), out menus, out pauses) == 0 && menus == 1 && pauses == 0, "Main menu still asks");
		Check(Runs(AnchorChord.Resolve(MainMenuButtonBehavior.FastAnchor, true, false, SelectEdge.None), out menus, out pauses) == 1 && menus == 0 && pauses == 0, "Fast anchor still toggles");
		Check(Runs(AnchorChord.Resolve((MainMenuButtonBehavior)7, true, false, SelectEdge.None), out menus, out pauses) == 0 && menus == 1 && pauses == 0, "an unknown saved number keeps the old question");
		Check(Runs(AnchorChord.Resolve(o, false, false, SelectEdge.None), out menus, out pauses) == 0 && menus == 0 && pauses == 0, "nothing pressed: nothing");
		int fast = 0, m2 = 0;
		AnchorChord.Apply(AnchorChord.Resolve(o, true, false, SelectEdge.None), () => fast++, () => m2++);
		Check(fast == 0 && m2 == 0, "a caller without a pause action is not handed the question instead");
	}

	// ---------------------------------------------------------------- AnchorFlow from the pause menu

	static void Flow()
	{
		var main = new AnchorFlow();
		Check(main.RequestFromPauseMenu(FlowScreen.ModeMenu), "pause menu: main screen starts the transaction");
		Check(main.Origin == AnchorFlowOrigin.PauseMenu && main.ScreenToOpen == FlowScreen.ModeMenu && main.EndsFightWhenOpened && main.PausesWorld,
			"main screen: the mode menu, the fight ends once it is up, the world stays paused");
		Check(main.ReleaseStep(false, true) == ReleaseResult.OpenMainScreen, "main screen: buttons up open it");
		Check(!main.RequestFromPauseMenu(FlowScreen.ModeMenu), "a second request while one runs is refused");

		var css = new AnchorFlow();
		Check(css.RequestFromPauseMenu(FlowScreen.TerrasmashCharacterScreen), "pause menu: back to character selection starts the transaction");
		Check(css.ScreenToOpen == FlowScreen.TerrasmashCharacterScreen && css.EndsFightWhenOpened, "character selection: the character screen, the fight ends once it is up");
		Check(css.ReleaseStep(true, true) == ReleaseResult.Wait, "character selection: a held button waits");
		Check(css.ReleaseStep(false, false) == ReleaseResult.Wait, "character selection: no focus waits");
		Check(css.ReleaseStep(false, true) == ReleaseResult.OpenMainScreen, "character selection: buttons up open it");
		css.MenusOpened(true);
		css.Watch(false);
		Check(!css.Busy && css.TakeRestore(), "character selection left without a start: idle, and the snapshot is put back");
		Check(css.ScreenToOpen == FlowScreen.ModeMenu, "after the transaction the next one opens the mode menu again");

		var g = new AnchorFlow();
		Check(g.KeyG(false, false, true, 1, 2) == KeyGAction.Ask && g.ScreenToOpen == FlowScreen.ModeMenu, "key G's question still opens the mode menu");
		var row = new AnchorFlow();
		Check(row.RequestGoBack() && row.ScreenToOpen == FlowScreen.ModeMenu, "the Start menu's row still opens the mode menu");
	}

	// ---------------------------------------------------------------- the menu

	static void Opening()
	{
		var m = new PauseMenu(0, FakeRows.Make(12), FakeRows.Make(2, 99), null);
		m.Step(new PauseMenuInput { Focus = true, Hovered = -1, Confirm = true, Toggle = true, Cancel = true });
		Check(!m.Finished && m.Cursor == 0, "what is held when the menu opens does nothing");
		m.Step(new PauseMenuInput { Focus = true, Hovered = -1, Toggle = true });
		Check(!m.Finished, "Select (or G) still held from the opening does not close it");
		m.Step(Idle);
		Press(m, "select");
		Check(m.Finished && m.Action == PauseAction.Resume, "a new press of Select (or G) closes it");
		Check(m.Title == "Pause" && PauseMenu.EntryLabels.Length == PauseMenu.EntryCount && PauseMenu.EntryCount == 7 && PauseMenu.EntryDescriptions.Length == PauseMenu.EntryCount, "seven rows under the title Pause");
		Check(PauseMenu.EntryLabels[0] == "Main screen" && PauseMenu.EntryLabels[1] == "Back to character selection" && PauseMenu.EntryLabels[2] == "Fast anchor"
		      && PauseMenu.EntryLabels[3] == "Start boss fight here" && PauseMenu.EntryLabels[4] == "Melee settings" && PauseMenu.EntryLabels[5] == "Cheats"
		      && PauseMenu.EntryLabels[6] == "Save and exit",
			"the rows the user asked for, in his order, Save and exit the last");
		var p2 = new PauseMenu(1, null, null, null);
		Check(p2.OwnerPort == 1, "the menu remembers the port that opened it");
		var at = new PauseMenu(0, null, null, null, PauseEntry.BossFightHere);
		Check(at.Cursor == (int)PauseEntry.BossFightHere, "it can open on an entry (back from the boss picker)");
	}

	static void Navigation()
	{
		var m = NewMenu();
		Press(m, "down");
		Check(m.Cursor == 1 && m.Sounds.Count == 0, "down moves the cursor (the sound was the previous frame's)");
		Press(m, "up");
		Press(m, "up");
		Check(m.Cursor == PauseMenu.EntryCount - 1 && m.Cursor == (int)PauseEntry.SaveAndExit, "up from the first row wraps to Save and exit, the last row");
		var each = new Dictionary<PauseEntry, PauseAction>
		{
			[PauseEntry.MainScreen] = PauseAction.MainScreen, [PauseEntry.CharacterSelect] = PauseAction.CharacterSelect,
			[PauseEntry.FastAnchor] = PauseAction.FastAnchor, [PauseEntry.BossFightHere] = PauseAction.BossFightHere,
			[PauseEntry.SaveAndExit] = PauseAction.SaveAndExit,
		};
		foreach (var kv in each)
		{
			var x = NewMenu(start: kv.Key);
			Press(x, "a");
			Check(x.Finished && x.Action == kv.Value && x.Sounds.Contains(1), "A on " + kv.Key + " closes with " + kv.Value);
		}
	}

	static void Refused()
	{
		var m = NewMenu(refusal: e => e == PauseEntry.CharacterSelect ? "a Melee screen is up" : null, start: PauseEntry.CharacterSelect);
		Check(!m.Enabled((int)PauseEntry.CharacterSelect) && m.Enabled((int)PauseEntry.MainScreen), "a refused entry is shown disabled");
		Check(m.Description == "Not now: a Melee screen is up.", "its description says why");
		m.Step(new PauseMenuInput { Focus = true, Hovered = -1, Confirm = true });
		Check(!m.Finished && m.Sounds.Contains(3), "A on it is the error sound and nothing else");
		var empty = NewMenu(settings: new FakeRows(), start: PauseEntry.MeleeSettings);
		Press(empty, "a");
		Check(empty.Page == PausePage.Main && !empty.Finished, "a page without options does not open");
	}

	static void Closing()
	{
		var b = NewMenu();
		Press(b, "b");
		Check(b.Finished && b.Action == PauseAction.Resume && b.PageLeft == null, "B on the first page resumes");
		var st = NewMenu();
		Press(st, "start");
		Check(st.Finished && st.Action == PauseAction.Resume, "Start resumes, as Melee's START leaves its pause");
		var esc = NewMenu(start: PauseEntry.MeleeSettings);
		Press(esc, "a");
		esc.Leave();
		Check(esc.Finished && esc.Action == PauseAction.Resume && esc.PageLeft == PausePage.MeleeSettings, "Escape closes from an option page and that page is saved");
		var sel = NewMenu(start: PauseEntry.Cheats);
		Press(sel, "a");
		Press(sel, "select");
		Check(sel.Finished && sel.Action == PauseAction.Resume && sel.PageLeft == PausePage.Cheats, "Select closes from the Cheats page and that page is saved");
		var unfocused = NewMenu();
		unfocused.Step(new PauseMenuInput { Focus = false, Hovered = -1, Cancel = true });
		unfocused.Step(new PauseMenuInput { Focus = true, Hovered = -1, Cancel = true });
		Check(!unfocused.Finished, "a button held while the window had no focus is not a press when it comes back");
	}

	static void Pages()
	{
		FakeRows rows = FakeRows.Make(23);
		var m = NewMenu(settings: rows, start: PauseEntry.MeleeSettings);
		Press(m, "a");
		Check(m.Page == PausePage.MeleeSettings && m.Cursor == 1 && m.Top == 0, "Melee settings opens on its first option, its title on screen");
		Check(m.Value(0) == null && m.IsHeader(0) && !m.Enabled(0), "a header has no value and cannot be chosen");
		Press(m, "right");
		Check(rows.Values[1] == 6, "right steps the option");
		Press(m, "left");
		Press(m, "left");
		Check(rows.Values[1] == 4, "left steps it back");
		Press(m, "a");
		Check(rows.Values[1] == 5 && !m.Finished, "A steps it forward too");
		for (int i = 0; i < 4; i++) Press(m, "down");
		Check(m.Cursor == 6, "down skips the next section's header");
		Check(m.Top == 0, "a row on screen does not scroll");
		for (int i = 0; i < 12; i++) Press(m, "down");
		Check(!m.IsHeader(m.Cursor) && m.Cursor >= m.Top && m.Cursor < m.Top + PauseMenu.VisibleRows, "the cursor stays on screen when the page scrolls");
		while (m.Cursor != 1) Press(m, "up");
		Check(m.Top == 0, "back on the first option, the page's first title is on screen again");
		Press(m, "up");
		Check(m.Cursor == 22 && m.Top == 23 - PauseMenu.VisibleRows, "up from the first option wraps to the last one");
		for (int i = 0; i < 9; i++) Press(m, "right");
		m.Step(new PauseMenuInput { Focus = true, Hovered = -1, Right = true });
		Check(rows.Values[22] == 10 && m.Sounds.Contains(3), "a value at its end is the error sound");
		m.Step(Idle);
		m.Step(new PauseMenuInput { Focus = true, Hovered = -1, Cancel = true });
		Check(m.Page == PausePage.Main && m.Cursor == (int)PauseEntry.MeleeSettings && m.PageLeft == PausePage.MeleeSettings && !m.Finished,
			"B goes back to the first page on Melee settings, and the page is saved");
		m.Step(Idle);
		Check(m.PageLeft == null, "the page is saved once");
		Press(m, "down");
		Press(m, "a");
		Check(m.Page == PausePage.Cheats && m.Title == "Cheats", "Cheats opens its page");
		Check(m.Description == "Description 1", "an option's description is its page's");
	}

	static void Mouse()
	{
		FakeRows rows = FakeRows.Make(12);
		var m = NewMenu(settings: rows);
		m.Step(new PauseMenuInput { Focus = true, Hovered = 3 });
		Check(m.Cursor == 3 && m.Sounds.Contains(2), "the mouse moving onto a row highlights it");
		m.Step(new PauseMenuInput { Focus = true, Hovered = 3, MouseStill = true, Up = true });
		m.Step(new PauseMenuInput { Focus = true, Hovered = 3, MouseStill = true });
		Check(m.Cursor == 2, "a still mouse does not take the cursor back from the controller");
		m.Step(new PauseMenuInput { Focus = true, Hovered = 3 });
		Check(m.Cursor == 3, "moved inside the row it was already on, the mouse takes the cursor");
		m.Step(new PauseMenuInput { Focus = true, Hovered = 4, Click = 1 });
		Check(m.Page == PausePage.MeleeSettings, "a click on a row picks it");
		m.Step(new PauseMenuInput { Focus = true, Hovered = 2, Click = 1 });
		Check(m.Cursor == 2 && rows.Values[2] == 6, "a left click on an option steps it forward");
		m.Step(new PauseMenuInput { Focus = true, Hovered = 2, Click = -1 });
		Check(rows.Values[2] == 5, "a right click steps it back");
		m.Step(new PauseMenuInput { Focus = true, Hovered = 0, Click = 1 });
		Check(m.Cursor == 2 && rows.Values[2] == 5, "a click on a header does nothing");
		var big = NewMenu(settings: FakeRows.Make(40), start: PauseEntry.MeleeSettings);
		Press(big, "a");
		big.Step(new PauseMenuInput { Focus = true, Hovered = -1, Wheel = -3 });
		Check(big.Top == 3 && big.Cursor >= big.Top && !big.IsHeader(big.Cursor), "the wheel scrolls the page and keeps the cursor on screen on an option");
		big.Step(new PauseMenuInput { Focus = true, Hovered = -1, Wheel = 40 });
		Check(big.Top == 0, "the wheel stops at the top");
		// full-1225: a mouse left on the list. The row under it changes with the page and with each scroll; only a moved mouse takes the cursor.
		var still = NewMenu(settings: FakeRows.Make(40, 50), start: PauseEntry.MeleeSettings);
		still.Step(new PauseMenuInput { Focus = true, Hovered = 2, MouseStill = true, Confirm = true });
		still.Step(new PauseMenuInput { Focus = true, Hovered = 5, MouseStill = true });
		Check(still.Page == PausePage.MeleeSettings && still.Cursor == 1, "a new page under a still mouse keeps its first option");
		for (int i = 0; i < 20; i++)
		{
			still.Step(new PauseMenuInput { Focus = true, Hovered = still.Top + 4, MouseStill = true, Down = true });
			still.Step(new PauseMenuInput { Focus = true, Hovered = still.Top + 4, MouseStill = true });
		}
		Check(still.Cursor > 20, "the keyboard goes down a long page with the mouse resting on it");
		int under = still.Top + 4;
		still.Step(new PauseMenuInput { Focus = true, Hovered = under });
		Check(still.Cursor == under, "the mouse takes the cursor again as soon as it moves, in the row it was resting on too");
		still.Step(new PauseMenuInput { Focus = true, Hovered = under, MouseStill = true, Wheel = 2 });
		still.Step(new PauseMenuInput { Focus = true, Hovered = still.Top + 4, MouseStill = true });
		Check(still.Cursor == still.Top + 4 && still.Cursor == under - 2, "the row the wheel brings under a still mouse is highlighted");
		still.Step(new PauseMenuInput { Focus = true, Hovered = still.Top + 4, MouseStill = true, Up = true });
		still.Step(new PauseMenuInput { Focus = true, Hovered = still.Top + 4, MouseStill = true });
		Check(still.Cursor == under - 3, "and the keyboard goes on from there");
		var turn = NewMenu(settings: FakeRows.Make(40), start: PauseEntry.MeleeSettings);
		Press(turn, "a");
		turn.Step(new PauseMenuInput { Focus = true, Hovered = 4, MouseStill = true, Wheel = -2, Cancel = true });
		turn.Step(new PauseMenuInput { Focus = true, Hovered = 1, MouseStill = true });
		Check(turn.Page == PausePage.Main && turn.Cursor == (int)PauseEntry.MeleeSettings, "a wheel turn in the frame the page changes does not move the new page's cursor");
	}

	static void Repeat()
	{
		var m = NewMenu();
		var hold = new PauseMenuInput { Focus = true, Hovered = -1, Down = true };
		m.Step(hold);
		int afterEdge = m.Cursor;
		for (int i = 0; i < PauseMenu.RepeatDelay - 1; i++) m.Step(hold);
		Check(afterEdge == 1 && m.Cursor == 1, "a held direction waits before it repeats");
		m.Step(hold);
		Check(m.Cursor == 2, "then it repeats (Melee's 20 frames)");
		for (int i = 0; i < PauseMenu.RepeatEvery; i++) m.Step(hold);
		Check(m.Cursor == 3, "and again every 4 frames");
		// full-1225: a direction held while the menu opens (or while the window comes back) is not a press, so it does not repeat either
		int longHold = PauseMenu.RepeatDelay + 3 * PauseMenu.RepeatEvery;
		foreach (bool focusLost in new[] { false, true })
			foreach (string d in new[] { "up", "down", "left", "right" })
			{
				FakeRows rows = FakeRows.Make(12);
				var held = new PauseMenuInput { Focus = true, Hovered = -1, Up = d == "up", Down = d == "down", Left = d == "left", Right = d == "right" };
				PauseMenu h;
				if (focusLost)
				{
					h = NewMenu(settings: rows, start: PauseEntry.MeleeSettings);
					Press(h, "a");
					h.Step(new PauseMenuInput { Focus = false, Hovered = -1 });
				}
				else
					h = new PauseMenu(0, rows, FakeRows.Make(2), null, PauseEntry.MeleeSettings);
				int cursor = h.Cursor;
				for (int i = 0; i < longHold; i++) h.Step(held);
				Check(h.Cursor == cursor && rows.Values.TrueForAll(v => v == 5), $"{d} held {(focusLost ? "as the focus comes back" : "as the menu opens")} does nothing");
				h.Step(Idle);
				if (d == "up" || d == "down")
				{
					for (int i = 0; i <= PauseMenu.RepeatDelay; i++) h.Step(held);
					Check(h.Cursor != cursor, $"{d} released and pressed again moves and repeats");
				}
			}
	}

	static void Guard()
	{
		var g = new PauseReleaseGuard();
		Check(!g.Step(true, true) && !g.Step(false, false), "the guard waits while a button is held, and without focus");
		Check(g.Step(false, true) && g.Frames == 2, "it lets go once everything is up with focus (only focused frames count)");
	}

	// ---------------------------------------------------------------- option steps (PauseOptionValues)

	enum Three { A, B, C }

	static void Values()
	{
		Check(PauseOptionValues.Editable(typeof(bool)) && PauseOptionValues.Editable(typeof(float)) && PauseOptionValues.Editable(typeof(int))
		      && PauseOptionValues.Editable(typeof(Three)) && !PauseOptionValues.Editable(typeof(string)), "bool, numbers and enums are editable; text is not");
		Check((bool)PauseOptionValues.Step(typeof(bool), false, 1) && !(bool)PauseOptionValues.Step(typeof(bool), true, -1), "a bool flips either way");
		Check((Three)PauseOptionValues.Step(typeof(Three), Three.C, 1) == Three.A && (Three)PauseOptionValues.Step(typeof(Three), Three.A, -1) == Three.C,
			"an enum wraps both ways");
		Check((Three)PauseOptionValues.Step(typeof(Three), (Three)9, 1) == Three.A, "an enum value outside the list starts at the first");
		Check((int)PauseOptionValues.Step(typeof(int), 99, 5, 0, 100) == 100 && (int)PauseOptionValues.Step(typeof(int), 3, -1, 0, 100, 2) == 1, "integers step and clamp");
		Check((int)PauseOptionValues.Step(typeof(int), 100, 1) == 100 && (int)PauseOptionValues.Step(typeof(int), 0, -1) == 0, "integers without a range keep 0..100");
		Check(Near((float)PauseOptionValues.Step(typeof(float), 0.7f, 1, 0f, 1f, 0.05f), 0.75f), "a float moves by its increment");
		Check(Near((float)PauseOptionValues.Step(typeof(float), 0.73f, 1, 0f, 1f, 0.05f), 0.75f)
		      && Near((float)PauseOptionValues.Step(typeof(float), 0.73f, -1, 0f, 1f, 0.05f), 0.7f), "a float between two marks goes to the next mark");
		Check(Near((float)PauseOptionValues.Step(typeof(float), 1f, 1, 0f, 1f, 0.05f), 1f) && Near((float)PauseOptionValues.Step(typeof(float), 0f, -1, 0f, 1f, 0.05f), 0f),
			"a float stays inside its range");
		Check(Near((float)PauseOptionValues.Step(typeof(float), 3f, 1, 0f, 8f, 0.25f), 3.25f), "the hit bridge's 0.25 steps");
		Check(Near((float)PauseOptionValues.Step(typeof(float), 0.5f, 1), 0.51f), "a float without range or increment: 0..1 by 0.01 (tModLoader's)");
		Check(PauseOptionValues.Format(true) == "On" && PauseOptionValues.Format(false) == "Off" && PauseOptionValues.Format(0.75f) == "0.75"
		      && PauseOptionValues.Format(1f) == "1" && PauseOptionValues.Format(3) == "3" && PauseOptionValues.Format(Three.B) == "B", "values read as On / Off, numbers, names");
		// the headers of "Melee settings": the General pages show the text after the group, the Experimental page has no group (hitbridge-options)
		Check(PauseOptionValues.PageTitle("1. General - Camera") == "Camera" && PauseOptionValues.PageTitle("1. General - Character Select Screen") == "Character Select Screen"
		      && PauseOptionValues.PageTitle("1. General - Hit Bridge") == "Hit Bridge", "a General page's header is the text after its group");
		Check(PauseOptionValues.PageTitle("3. Experimental") == "Experimental" && PauseOptionValues.PageTitle("12. Odd") == "Odd" && PauseOptionValues.PageTitle("  3. Experimental  ") == "Experimental",
			"the Experimental page's header is its name without the number in front");
		Check(PauseOptionValues.PageTitle("ExperimentalConfig") == "ExperimentalConfig" && PauseOptionValues.PageTitle("a. b") == "a. b" && PauseOptionValues.PageTitle("3.") == "3." && PauseOptionValues.PageTitle("") == "" && PauseOptionValues.PageTitle(null) == "",
			"a name with no number or group (the fallback is the class name) is left as it is");
	}

	static bool Near(float a, float b) => System.Math.Abs(a - b) < 1e-4f;

	// ---------------------------------------------------------------- the boss picker alone (ModeMenuSession.BossOnly)

	static void MenuPress(ModeMenuSession s, MenuInput i)
	{
		s.Step(new MenuInput { Focus = true });
		i.Focus = true;
		s.Step(i);
		if (!s.Finished)
			s.Step(new MenuInput { Focus = true });
	}

	static void BossOnly()
	{
		var s = new ModeMenuSession(null);
		s.OpenBossOnly();
		Check(s.BossOnly && s.Screen == MenuScreen.BossRush && s.BossRush.StartsHere, "the boss picker opens on Boss Rush's own screen");
		MenuPress(s, new MenuInput { Cancel = true });
		Check(s.Finished && !s.Picked.HasValue, "B on its main page leaves it (back to the pause menu), not to Special Melee");

		var esc = new ModeMenuSession(null);
		esc.OpenBossOnly();
		esc.BackOut();
		Check(esc.Finished && !esc.Picked.HasValue, "Escape on its main page leaves it too");

		var start = new ModeMenuSession(null);
		start.OpenBossOnly();
		// the bars: left from the grid's first cell reaches them; Start is the fourth bar
		MenuPress(start, new MenuInput { Left = true });
		for (int i = 0; i < 3; i++) MenuPress(start, new MenuInput { Down = true });
		Check(start.BossRush.OnBars && start.BossRush.Cursor == (int)BossRushMenu.Bar.Start, "the Start bar is reached as in Boss Rush");
		Check(start.BossRush.Description.Contains("starts where you stand"), "Start says the fight begins where the player stands");
		MenuPress(start, new MenuInput { Confirm = true });
		Check(start.Finished && start.Picked == TerrasmashMode.BossRush, "Start finishes with Boss Rush (the host then starts the fight here)");

		var normal = new ModeMenuSession(null);
		Check(!normal.BossOnly && normal.Screen == MenuScreen.Top && !normal.BossRush.StartsHere, "the usual mode menu is unchanged");
		Check(normal.BossRush.Description.Contains("Choose") || !normal.BossRush.OnBars, "the usual Boss Rush keeps its own description");
	}


	// ---------------------------------------------------------------- menu-ab: the boss picker with a controller

	static readonly (string Name, PromptFamily Family)[] PadFamilies =
		{ ("Xbox", PromptFamily.Xbox), ("PlayStation", PromptFamily.PlayStation), ("Switch", PromptFamily.Switch), ("GameCube adapter", PromptFamily.GameCube) };

	static (string Name, ButtonMap Map)[] GameplayLayouts() => new[]
	{
		("Nintendo layout", ButtonMap.Nintendo), ("Xbox layout", ButtonMap.Xbox), ("GameCube layout", ButtonMap.GameCube),
		("custom layout", new ButtonMap { XboxA = GameCubeButton.Z, XboxB = GameCubeButton.Start, XboxX = GameCubeButton.L, XboxY = GameCubeButton.R, Start = GameCubeButton.Start }),
	};

	/// <summary>The physical (Xbox-position) button that is PRINTED A / B on a controller of the family: what a player presses to accept / go back.</summary>
	static GamepadButtons PrintedA(PromptFamily f) => f == PromptFamily.Switch ? GamepadButtons.B : GamepadButtons.A;

	static GamepadButtons PrintedB(PromptFamily f) => f == PromptFamily.Switch ? GamepadButtons.A : f == PromptFamily.GameCube ? GamepadButtons.X : GamepadButtons.B;

	/// <summary>A frame of one controller with a button held, as the mod's mode menu and boss picker read it (CssSystem.ReadMenuInput: MenuInput.AddPad through <paramref name="map"/>).</summary>
	static MenuInput PadPress(GamepadButtons held, in ButtonMap map)
	{
		var i = new MenuInput { Focus = true };
		i.AddPad(new GamepadSample { Connected = true, Buttons = held }, map);
		return i;
	}

	static ModeMenuSession PickerOnStartBar()
	{
		var s = new ModeMenuSession(null);
		s.OpenBossOnly();
		MenuPress(s, new MenuInput { Left = true });
		for (int i = 0; i < 3; i++) MenuPress(s, new MenuInput { Down = true });
		return s;
	}

	/// <summary>
	/// User bug on the installed 52290ff: "no me deja iniciar start boss fight here con el control". The picker read the controller through the FIGHT's layout
	/// (Nintendo by default), where the bottom button of an Xbox pad (printed A) is Melee B: back. A player who pressed the A of his pad to start the fight went
	/// back to the pause menu instead (only the right button, printed B, accepted). Now every menu reads the controller's own printed letters: A accepts, B goes
	/// back, per family and whatever the layout option says. The old behaviour is kept as a negative check.
	/// </summary>
	static void PickerPads()
	{
		// the old bug, exactly: the Nintendo layout on an Xbox pad, the bottom button
		{
			var s = PickerOnStartBar();
			MenuInput old = PadPress(GamepadButtons.A, ButtonMap.Nintendo);
			Check(old.Cancel && !old.Confirm, "(the old bug) the fight's layout made the bottom button of an Xbox pad the picker's BACK");
			MenuPress(s, old);
			Check(s.Finished && !s.Picked.HasValue, "(the old bug) pressing the pad's A on the Start bar went back to the pause menu: the fight never started");
		}
		foreach (var (famName, family) in PadFamilies)
			foreach (var (layoutName, gameplay) in GameplayLayouts())
			{
				string tag = $"{famName}, {layoutName}";
				ButtonMap menu = MenuButtonMaps.ForMenus(gameplay, family);
				// the button printed A starts the fight from the Start bar
				var start = PickerOnStartBar();
				Check(start.BossRush.OnBars && start.BossRush.Cursor == (int)BossRushMenu.Bar.Start, tag + ": on the Start bar");
				MenuPress(start, PadPress(PrintedA(family), menu));
				Check(start.Finished && start.Picked == TerrasmashMode.BossRush, tag + ": the button printed A starts the boss fight");
				// the controller's own Start button too, as before
				var viaStart = PickerOnStartBar();
				MenuPress(viaStart, PadPress(GamepadButtons.Start, menu));
				Check(viaStart.Finished && viaStart.Picked == TerrasmashMode.BossRush, tag + ": its Start button starts it too");
				// the button printed B goes back to the pause menu, never starts anything
				var back = PickerOnStartBar();
				MenuPress(back, PadPress(PrintedB(family), menu));
				Check(back.Finished && !back.Picked.HasValue, tag + ": the button printed B goes back (to the pause menu)");
				// no other face button accepts or goes back (a printed X or Y is not a Confirm)
				foreach (GamepadButtons other in new[] { GamepadButtons.A, GamepadButtons.B, GamepadButtons.X, GamepadButtons.Y })
				{
					if (other == PrintedA(family) || other == PrintedB(family))
						continue;
					MenuInput press = PadPress(other, menu);
					Check(!press.Confirm && !press.Cancel, tag + ": the " + other + " button (printed X or Y) is neither accept nor back");
				}
				// the same menu map is what the mod hands the picker's hint: accept names the printed A
				Check(MenuButtonHints.AcceptWord(menu, PromptDevice.Pad) == MenuButtonHints.Select(menu) && MenuButtonHints.Select(menu) == (PrintedA(family) == GamepadButtons.B ? "B" : "A"),
					tag + ": the hint names the button the player presses");
			}
		// a boss picked on the grid with the printed A toggles it, as Confirm always did (the grid is where the bosses are chosen)
		{
			var s = new ModeMenuSession(null);
			s.OpenBossOnly();
			int before = s.BossRush.SelectedCount;
			MenuPress(s, PadPress(GamepadButtons.A, MenuButtonMaps.ForMenus(ButtonMap.Nintendo, PromptFamily.Xbox)));
			Check(!s.Finished && s.BossRush.SelectedCount != before, "an Xbox pad's A toggles the boss under the cursor on the grid (it did not under the Nintendo layout)");
		}
	}

	// ---------------------------------------------------------------- the pause menu's last row: Terraria's own Save & Exit

	static void SaveAndExit()
	{
		Check((int)PauseEntry.SaveAndExit == PauseMenu.EntryCount - 1 && PauseMenu.EntryLabels[(int)PauseEntry.SaveAndExit] == "Save and exit",
			"Save and exit is the last row of the first page");
		Check(PauseMenu.EntryDescriptions[(int)PauseEntry.SaveAndExit].Contains("Save") && PauseMenu.EntryDescriptions[(int)PauseEntry.SaveAndExit].Contains("fight in progress ends"),
			"its description says it saves and that the fight ends");
		// every mode: it is never greyed out by the Terrasmash-only rule
		foreach (TerrasmashMode mode in AllModes)
			Check(PauseMenu.ModeRefusal(PauseEntry.SaveAndExit, mode) == null, TerrasmashModes.Name(mode) + ": Save and exit works in every mode");
		// A (the menu's accept) on it closes the menu with SaveAndExit; B (back) from it resumes
		var pick = NewMenu(start: PauseEntry.SaveAndExit);
		Check(pick.Cursor == (int)PauseEntry.SaveAndExit && pick.Enabled((int)PauseEntry.SaveAndExit), "it can be highlighted and is enabled");
		Press(pick, "a");
		Check(pick.Finished && pick.Action == PauseAction.SaveAndExit && pick.Sounds.Contains(1), "A on it closes the menu with SaveAndExit");
		var back = NewMenu(start: PauseEntry.SaveAndExit);
		Press(back, "b");
		Check(back.Finished && back.Action == PauseAction.Resume, "B on it is back: the match goes on (it never saves)");
		var viaDown = NewMenu();
		for (int i = 0; i < PauseMenu.EntryCount - 1; i++)
			Press(viaDown, "down");
		Check(viaDown.Cursor == (int)PauseEntry.SaveAndExit, "six downs from the first row reach it");
		Press(viaDown, "down");
		Check(viaDown.Cursor == 0, "one more wraps to the first row");
		// the other rows never close with it
		foreach (PauseEntry e in System.Enum.GetValues<PauseEntry>())
		{
			if (e == PauseEntry.SaveAndExit)
				continue;
			var m = NewMenu(start: e);
			Press(m, "a");
			Check(m.Action != PauseAction.SaveAndExit, e + " does not save and exit");
		}
		// the host's dispatch: exactly one hook per action, called once; None runs nothing
		foreach (PauseAction a in System.Enum.GetValues<PauseAction>())
		{
			var calls = new List<string>();
			var hooks = new PauseActionHooks
			{
				MainScreen = () => calls.Add("MainScreen"), CharacterSelect = () => calls.Add("CharacterSelect"), FastAnchor = () => calls.Add("FastAnchor"),
				BossFightHere = () => calls.Add("BossFightHere"), SaveAndExit = () => calls.Add("SaveAndExit"), Resumed = () => calls.Add("Resumed"),
			};
			bool ran = hooks.Run(a);
			string expect = a switch { PauseAction.None => null, PauseAction.Resume => "Resumed", _ => a.ToString() };
			Check(expect == null ? !ran && calls.Count == 0 : ran && calls.Count == 1 && calls[0] == expect, $"the hook of {a} runs once and no other ({string.Join(",", calls)})");
		}
		var none = new PauseActionHooks();
		Check(!none.Run(PauseAction.SaveAndExit), "a host with no save-and-exit hook runs nothing (and does not fail)");
		// the whole path: A on the last row, then the hook runs once
		int saved = 0;
		var host = new PauseActionHooks { SaveAndExit = () => saved++ };
		var end = NewMenu(start: PauseEntry.SaveAndExit);
		Press(end, "a");
		host.Run(end.Action);
		Check(saved == 1, "choosing Save and exit calls the save-and-exit hook once");
	}

	// ---------------------------------------------------------------- the plan of a boss fight here

	static void BossHere()
	{
		var from = new TerrasmashMatchPlan { Mode = TerrasmashMode.Stock, Teams = true, StartedBy = 2, CreateFd = true, StageTimeSet = true };
		from.Kinds[0] = PortKind.Human; from.CharKinds[0] = 4; from.Cells[0] = 6; from.PadOf[0] = 0; from.Costumes[0] = 2;
		from.Kinds[1] = PortKind.Cpu; from.CharKinds[1] = 2; from.CpuLevels[1] = 9;
		from.Kinds[2] = PortKind.Human; from.CharKinds[2] = 9; from.Cells[2] = 11; from.PadOf[2] = 2;
		var run = new BossRushPlan { Stock = 5 };
		TerrasmashMatchPlan p = TerrasmashMatchPlan.BossRushHere(from, run, 120, 340, 1, 1);
		Check(p.Mode == TerrasmashMode.BossRush && ReferenceEquals(p.BossRush, run) && p.Stocks == 5, "a Boss Rush plan with the picker's run and its lives");
		Check(p.AnchorTileX == 120 && p.AnchorTileY == 340 && !p.CreateFd && !p.StageTimeSet, "the anchor on the feet tile, no stage built, no time of day");
		Check(p.Kinds[0] == PortKind.Human && p.CharKinds[0] == 4 && p.Cells[0] == 6 && p.Costumes[0] == 2 && p.PadOf[0] == 0, "P1 keeps its fighter, costume and controller");
		Check(p.Kinds[2] == PortKind.Human && p.CharKinds[2] == 9 && p.PadOf[2] == 2, "a local human P3 keeps its fighter and controller");
		Check(p.Kinds[1] == PortKind.Closed && p.CharKinds[1] == -1, "a CPU port is closed (no CPU in the boss rush)");
		Check(p.Teams && p.StartedBy == 2, "team battle, as the Boss Rush character screen opens (user rule of 2026-10-15)");
		Check(from.Mode == TerrasmashMode.Stock && from.Kinds[1] == PortKind.Cpu, "the plan it came from is not changed");

		TerrasmashMatchPlan alone = TerrasmashMatchPlan.BossRushHere(null, run, 1, 2, 7, 8);
		Check(alone.Kinds[0] == PortKind.Human && alone.CharKinds[0] == 7 && alone.Cells[0] == 8 && alone.Participants == 1,
			"without a plan, P1 is the local human with the saved fighter");
		TerrasmashMatchPlan none = TerrasmashMatchPlan.BossRushHere(null, null, 1, 2, -1, -1);
		Check(none.Participants == 0 && none.Stocks == BossRushRules.DefaultStock, "nothing known: no fighter (the host then starts nothing)");
		Check(alone.Teams && none.Teams, "without a plan: team battle too");

		// team battle: four fighters on one side whatever the match before had; a Boss Rush's own choice is kept
		TerrasmashMatchPlan Four(TerrasmashMode mode, bool teams)
		{
			var f = new TerrasmashMatchPlan { Mode = mode, Teams = teams };
			for (int i = 0; i < 4; i++)
			{
				f.Kinds[i] = PortKind.Human;
				f.CharKinds[i] = i + 2;
				f.TeamOf[i] = i % 2 + 1;
			}
			return f;
		}
		foreach (TerrasmashMode mode in new[] { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.Terrasmash })
			foreach (bool teams in new[] { false, true })
			{
				TerrasmashMatchPlan four = TerrasmashMatchPlan.BossRushHere(Four(mode, teams), run, 1, 2, 7, 8);
				Check(four.Teams && four.Participants == 4 && string.Join(",", four.TeamOf) == "0,0,0,0",
					$"from {mode} (teams {teams}): the four fighters on the red team, teams {four.Teams} of {string.Join(",", four.TeamOf)}");
			}
		TerrasmashMatchPlan versus = TerrasmashMatchPlan.BossRushHere(Four(TerrasmashMode.BossRush, true), run, 1, 2, 7, 8);
		Check(versus.Teams && string.Join(",", versus.TeamOf) == "1,2,1,2", "from a Boss Rush in teams: the players' teams are kept");
		Check(!TerrasmashMatchPlan.BossRushHere(Four(TerrasmashMode.BossRush, false), run, 1, 2, 7, 8).Teams, "from a Boss Rush with team battle turned off: it stays off");
	}
}
