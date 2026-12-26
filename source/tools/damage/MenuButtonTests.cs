// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Prompts;

// g56-menu-buttons: Melee B at the VS. Mode list does not close the menus, and every hint names the physical Xbox letter
// of the active ButtonMap. Suite menubuttons-new (run_private.py). The mutations menu-root-back, menu-hint-letters and
// menu-hint-note put the old exit / the GameCube name / the Xbox note back and must FAIL here (exit 1).
static class MenuButtonTests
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

	// A focus frame, the edge, then a release, so a held direction does not repeat.
	static void Press(ModeMenuSession s, string button)
	{
		s.Step(new MenuInput { Focus = true });
		s.Step(new MenuInput { Focus = true, Down = button == "down", Confirm = button == "a", Cancel = button == "b" });
		s.Step(new MenuInput { Focus = true });
	}

	static int Main()
	{
		RootBack();
		Mapping();
		Hints();
		LayoutTable();
		SongHints();
		PromptLines();
		Console.WriteLine($"MENUBUTTON TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static void RootBack()
	{
		var top = new ModeMenuSession(null);
		Press(top, "b");
		Check(!top.Finished && top.Screen == MenuScreen.Top && !top.Picked.HasValue, "root back stays");
		Press(top, "b");
		Check(!top.Finished && top.Screen == MenuScreen.Top && !top.Picked.HasValue, "second root back stays");

		Press(top, "down");
		Press(top, "down");
		Press(top, "a");
		Check(top.Screen == MenuScreen.Special && !top.Finished, "two downs and A open Special Melee");
		Press(top, "b");
		Check(top.Screen == MenuScreen.Top && !top.Finished && !top.Picked.HasValue, "back from Special returns to the list");

		var rules = new ModeMenuSession(null);
		Press(rules, "down");
		Press(rules, "down");
		Press(rules, "down");
		Press(rules, "a");
		Check(rules.Screen == MenuScreen.Rules && !rules.Finished, "three downs and A open Custom Rules");
		Press(rules, "b");
		Check(rules.Screen == MenuScreen.Top && !rules.Finished && !rules.Picked.HasValue, "back from Custom Rules returns to the list");

		var pick = new ModeMenuSession(null);
		Press(pick, "a");
		Check(pick.Finished && pick.Picked == TerrasmashMode.Terrasmash, "A at the list still picks TERRASMASH");

		var locked = new ModeMenuSession(null) { RequireModeChoice = true };
		Press(locked, "b");
		Check(!locked.Finished && locked.Screen == MenuScreen.Top, "root back stays when a mode is required too");

		var leave = new ModeMenuSession(null);
		leave.Leave();
		Check(leave.Finished && !leave.Picked.HasValue, "Leave still exits the whole menu");
		var held = new ModeMenuSession(null) { RequireModeChoice = true };
		held.Leave();
		Check(!held.Finished, "Leave still respects RequireModeChoice");
	}

	static void Mapping()
	{
		MeleePad Held(ButtonMap map, GamepadButtons button)
			=> GamepadMapping.ToMeleePad(new GamepadSample { Connected = true, Buttons = button }, map);

		Check(Held(ButtonMap.Nintendo, GamepadButtons.A).Buttons == PadButton.B, "nintendo physical A is melee B");
		Check(Held(ButtonMap.Nintendo, GamepadButtons.B).Buttons == PadButton.A, "nintendo physical B is melee A");
		Check(Held(ButtonMap.Nintendo, GamepadButtons.Y).Buttons == PadButton.X, "nintendo physical Y is melee X");
		Check(Held(ButtonMap.Nintendo, GamepadButtons.X).Buttons == PadButton.Y, "nintendo physical X is melee Y");
		Check(Held(ButtonMap.GameCube, GamepadButtons.A).Buttons == PadButton.A, "gamecube physical A is melee A");
		Check(Held(ButtonMap.GameCube, GamepadButtons.X).Buttons == PadButton.B, "gamecube physical X is melee B");
		Check(Held(ButtonMap.GameCube, GamepadButtons.B).Buttons == PadButton.X, "gamecube physical B is melee X");
	}

	static void Hints()
	{
		const string NintendoMode = "UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   B / ENTER: OK   A / ESC: BACK   Using Nintendo layout";
		const string NintendoCss = "B: PICK   Y / X (Q / E): COLOR   A: BACK   START: FIGHT   Using Nintendo layout";
		const string GameCubeCss = "A: PICK   B / Y (Q / E): COLOR   X: BACK   START: FIGHT   Using GameCube layout";
		const string XboxCss = "A: PICK   X / Y (Q / E): COLOR   B: BACK   START: FIGHT   Using Xbox layout";
		const string NintendoStage = "B: OK   Y: FINAL DESTINATION ON / OFF   LT / RT: ZOOM   A: BACK   Using Nintendo layout";
		const string NintendoStages = "B: OK   Y: STAGE / TERRAIN   LT / RT: ZOOM   A: BACK   Using Nintendo layout";
		const string NintendoResults = "B / A: PAGE     START: READY   Using Nintendo layout";
		const string NintendoAnchor = "B / ENTER: OK   A / ESC: NO   G / -   Using Nintendo layout";

		ButtonMap xbox = new ButtonMap
		{
			XboxA = GameCubeButton.A, XboxB = GameCubeButton.B, XboxX = GameCubeButton.X, XboxY = GameCubeButton.Y,
			Start = GameCubeButton.Start,
		};

		Check(MenuButtonHints.ModeMenu(ButtonMap.Nintendo) == NintendoMode, "nintendo mode hint");
		Check(ModeMenuSession.Hint == NintendoMode, "mode menu default hint is the nintendo line");
		Check(!NintendoMode.Contains("A / ENTER: OK"), "nintendo mode hint does not say A selects");
		Check(NintendoMode.Contains("ENTER") && NintendoMode.Contains("ESC"), "mode hint keeps the keyboard keys");
		Check(MenuButtonHints.CharacterSelect(ButtonMap.Nintendo) == NintendoCss, "nintendo character hint");
		Check(NintendoCss.Contains("(Q / E)"), "character hint keeps Q / E");
		Check(MenuButtonHints.CharacterSelect(ButtonMap.GameCube) == GameCubeCss, "gamecube character hint");
		Check(MenuButtonHints.CharacterSelect(xbox) == XboxCss, "xbox-face character hint");
		Check(MenuButtonHints.Note(xbox) == "Using Xbox layout", "identity faces say Xbox");
		Check(MenuButtonHints.Note(ButtonMap.GameCube) == "Using GameCube layout", "gamecube preset is not called Xbox");
		Check(MenuButtonHints.Note(default(ButtonMap)) == "Using custom layout", "a zero map is not Nintendo");
		Check(MenuButtonHints.Stage(ButtonMap.Default, false) == NintendoStage, "nintendo stage hint");
		Check(MenuButtonHints.Stage(ButtonMap.Default, true) == NintendoStages, "nintendo several-stages hint");
		const string NintendoStageLive = "B: OK   Y: FINAL DESTINATION ON / OFF   XBOX X / V: DAY / NIGHT   LT / RT: ZOOM   R-Stick: Zoom   D-Pad: 1 tile   A: BACK   Using Nintendo layout";
		const string NintendoStagesLive = "B: OK   Y: STAGE / TERRAIN   XBOX X / V: DAY / NIGHT   LT / RT: ZOOM   R-Stick: Zoom   D-Pad: 1 tile   A: BACK   Using Nintendo layout";
		Check(StageSelectSession.Hint == NintendoStageLive && StageSelectSession.HintStages == NintendoStagesLive, "stage properties use the default layout");
		Check(MenuButtonHints.Results(ButtonMap.Nintendo) == NintendoResults, "nintendo results hint");
		Check(NintendoResults.Contains("PAGE     START"), "results keeps five spaces before START");
		Check(MenuButtonHints.Anchor(ButtonMap.Nintendo) == NintendoAnchor, "nintendo anchor hint");
		Check(MenuButtonHints.Grab(ButtonMap.Nintendo) == "LB / RB", "nintendo grab is both bumpers");
		Check(MenuButtonHints.Grab(ButtonMap.GameCube) == "RB", "gamecube grab is RB");
		Check(MenuButtonHints.PressStart(ButtonMap.Nintendo) == "PRESS START", "nintendo ready line stays PRESS START");

		var bosses = new BossRushMenu(BossRushRoster.Default);
		Check(bosses.Description.Contains("King Slime") && bosses.Description.EndsWith(" B: toggle."), "boss cell names nintendo select");
		bosses.Buttons = ButtonMap.GameCube;
		Check(bosses.Description.EndsWith(" A: toggle."), "boss cell names gamecube select");
	}

	// g58: one ButtonMap.For result is the fight bit and the menu hint. Keyboard fragments stay in the line.
	static void LayoutTable()
	{
		MeleePad Held(ButtonMap map, GamepadButtons button)
			=> GamepadMapping.ToMeleePad(new GamepadSample { Connected = true, Buttons = button }, map);

		void Faces(string name, ButtonMap map, string select, string back, string jumpX, string jumpY, string note, string anchorSelect)
		{
			ButtonMap live = map;
			Check(Held(live, GamepadButtons.A).Buttons == GamepadMapping.Bit(live.XboxA), name + " physical A writes its face");
			Check(Held(live, GamepadButtons.B).Buttons == GamepadMapping.Bit(live.XboxB), name + " physical B writes its face");
			Check(Held(live, GamepadButtons.X).Buttons == GamepadMapping.Bit(live.XboxX), name + " physical X writes its face");
			Check(Held(live, GamepadButtons.Y).Buttons == GamepadMapping.Bit(live.XboxY), name + " physical Y writes its face");
			Check(MenuButtonHints.Select(live) == select && MenuButtonHints.Back(live) == back, name + " select and back letters");
			Check(MenuButtonHints.JumpX(live) == jumpX && MenuButtonHints.JumpY(live) == jumpY, name + " jump letters");
			Check(MenuButtonHints.Note(live) == note && MenuButtonHints.AnchorSelect(live) == anchorSelect, name + " note and anchor select");
			GamepadButtons FaceOf(string letter) => letter switch
			{
				"A" => GamepadButtons.A, "B" => GamepadButtons.B, "X" => GamepadButtons.X, "Y" => GamepadButtons.Y, _ => GamepadButtons.None,
			};
			Check(Held(live, FaceOf(select)).Buttons == PadButton.A, name + " hinted select attacks and confirms");
			Check(Held(live, FaceOf(back)).Buttons == PadButton.B, name + " hinted back is the special");
			Check(Held(live, FaceOf(jumpX)).Buttons == PadButton.X, name + " hinted X jumps");
			Check(Held(live, FaceOf(jumpY)).Buttons == PadButton.Y, name + " hinted Y jumps");
			string attack = select;
			Check(MenuButtonHints.ModeMenu(live) == $"UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   {attack} / ENTER: OK   {back} / ESC: BACK   {note}", name + " mode line");
			Check(MenuButtonHints.CharacterSelect(live) == $"{attack}: PICK   {jumpX} / {jumpY} (Q / E): COLOR   {back}: BACK   START: FIGHT   {note}", name + " character line");
			Check(MenuButtonHints.Stage(live, false) == $"{attack}: OK   {jumpX}: FINAL DESTINATION ON / OFF   LT / RT: ZOOM   {back}: BACK   {note}", name + " stage line");
			Check(MenuButtonHints.Stage(live, true) == $"{attack}: OK   {jumpX}: STAGE / TERRAIN   LT / RT: ZOOM   {back}: BACK   {note}", name + " several-stages line");
			Check(MenuButtonHints.Results(live) == $"{attack} / {back}: PAGE     START: READY   {note}", name + " results line");
			Check(MenuButtonHints.Anchor(live) == $"{attack} / ENTER: OK   {back} / ESC: NO   G / {anchorSelect}   {note}", name + " anchor line");
			Check(MenuButtonHints.ModeMenu(live).Contains("ENTER") && MenuButtonHints.ModeMenu(live).Contains("ESC"), name + " mode keeps the keyboard");
			Check(MenuButtonHints.CharacterSelect(live).Contains("(Q / E)"), name + " character keeps Q / E");
			Check(Held(live, GamepadButtons.DPadUp).Buttons == PadButton.DPadUp && Held(live, GamepadButtons.DPadDown).Buttons == PadButton.DPadDown
				&& Held(live, GamepadButtons.DPadLeft).Buttons == PadButton.DPadLeft && Held(live, GamepadButtons.DPadRight).Buttons == PadButton.DPadRight, name + " d-pad is fixed");
			Check(Held(live, GamepadButtons.Start).Buttons == PadButton.Start, name + " start stays start");
			Check(Held(live, GamepadButtons.Back).Buttons == PadButton.None, name + " select writes no melee bit");
			var stick = GamepadMapping.ToMeleePad(new GamepadSample { Connected = true, LeftX = 1f, LeftY = -1f, RightX = 0.5f, RightY = 0.5f }, live);
			Check(stick.StickX == 80 && stick.StickY == -80 && stick.CStickX == 40 && stick.CStickY == 40, name + " sticks are not remapped");
			var click = GamepadMapping.ToMeleePad(new GamepadSample { Connected = true, LeftTrigger = GamepadMapping.TriggerClick, RightTrigger = GamepadMapping.TriggerClick }, live);
			var light = GamepadMapping.ToMeleePad(new GamepadSample { Connected = true, LeftTrigger = GamepadMapping.TriggerClick - 0.01f }, live);
			Check((click.Buttons & PadButton.L) != 0 && (click.Buttons & PadButton.R) != 0, name + " a full trigger shields");
			Check((light.Buttons & PadButton.L) == 0 && light.TriggerL > 0, name + " a short trigger is analog only");
			var bosses = new BossRushMenu(BossRushRoster.Default);
			bosses.Buttons = live;
			Check(bosses.Description.EndsWith(" " + attack + ": toggle."), name + " boss cell uses the select letter");
		}

		ButtonMap nintendo = ButtonMap.For(ControllerPreset.NintendoSwitch, default);
		ButtonMap xbox = ButtonMap.For(ControllerPreset.Xbox, default);
		Check(nintendo.SameAs(ButtonMap.Nintendo) && ButtonMap.Default.SameAs(ButtonMap.Nintendo), "default For is Nintendo");
		Check(xbox.SameAs(ButtonMap.Xbox), "For(Xbox) is the xbox map");
		Faces("nintendo", nintendo, "B", "A", "Y", "X", "Using Nintendo layout", "-");
		Faces("xbox", xbox, "A", "B", "X", "Y", "Using Xbox layout", "BACK");
		Check(Held(nintendo, GamepadButtons.LeftShoulder).Buttons == PadButton.Z && Held(nintendo, GamepadButtons.RightShoulder).Buttons == PadButton.Z, "nintendo both bumpers grab");
		Check(Held(xbox, GamepadButtons.LeftShoulder).Buttons == PadButton.Z && Held(xbox, GamepadButtons.RightShoulder).Buttons == PadButton.Z, "xbox both bumpers grab");
		Check(MenuButtonHints.Grab(nintendo) == "LB / RB" && MenuButtonHints.Grab(xbox) == "LB / RB", "both layouts name LB / RB for grab");
		Check(MenuButtonHints.PressStart(nintendo) == "PRESS START" && MenuButtonHints.PressStart(xbox) == "PRESS START", "ready stays PRESS START");

		var custom = new ButtonMap
		{
			XboxA = GameCubeButton.Y, XboxB = GameCubeButton.X, XboxX = GameCubeButton.A, XboxY = GameCubeButton.B,
			LeftBumper = GameCubeButton.L, RightBumper = GameCubeButton.R,
			LeftTriggerFull = GameCubeButton.Z, RightTriggerFull = GameCubeButton.Z,
			LeftStickClick = GameCubeButton.Start, RightStickClick = GameCubeButton.None,
			Back = GameCubeButton.A, Start = GameCubeButton.Start,
		};
		Check(ButtonMap.For(ControllerPreset.Custom, custom).SameAs(custom), "custom map is preserved whole");
		Check(ButtonMap.For(ControllerPreset.Xbox, custom).SameAs(ButtonMap.Xbox), "xbox For ignores the custom map");
		Check(ButtonMap.For(ControllerPreset.NintendoSwitch, custom).SameAs(ButtonMap.Nintendo), "nintendo For ignores the custom map");
		Check(ButtonMap.For(ControllerPreset.GameCubeDolphin, custom).SameAs(ButtonMap.GameCube), "gamecube For ignores the custom map");
		Check(MenuButtonHints.Select(custom) == "X" && Held(custom, GamepadButtons.X).Buttons == PadButton.A, "custom select hint is the face that attacks");
		Check(MenuButtonHints.Back(custom) == "Y" && Held(custom, GamepadButtons.Y).Buttons == PadButton.B, "custom back hint is the face that specials");
		Check(MenuButtonHints.Note(custom) == "Using custom layout", "a moved custom map is not called Nintendo or Xbox");
		Check(GamepadMapping.ToMeleePad(new GamepadSample { Connected = true, Buttons = GamepadButtons.Back }, custom).Buttons == PadButton.A, "custom back still writes its melee bit");
		Check((int)ControllerPreset.NintendoSwitch == 0 && (int)ControllerPreset.GameCubeDolphin == 1 && (int)ControllerPreset.Custom == 2 && (int)ControllerPreset.Xbox == 3, "preset numbers stay 0 1 2 3");
	}

	// g58c: the song lists (Custom Rules and Boss Rush) name the physical select and back. Hard-coded Melee A/B fails Nintendo.
	static void SongHints()
	{
		FightSong[] disc =
		{
			FightSong.SmashRandom,
			FightSong.Smash("castle.hps", "Princess Peach's Castle"),
			FightSong.Smash("sp_end.hps", "Final Destination"),
		};

		void Lines(string name, ButtonMap map, string select, string back)
		{
			var music = new FightMusicMenu(null, disc, null);
			music.OpenList(true);
			Check(music.Description(true, 0, map) == "Choose a game or series to browse its songs.", name + " series list names no button");
			music.Pick(1);
			Check(music.Description(true, 0, map) == "Super Mario. " + select + ": choose song. " + back + ": sources.", name + " one song names select and back");
			var picks = new SongPicks();
			music.Multi = picks;
			music.OpenList(true);
			Check(music.Description(true, 0, map) == "Random: any Melee song of your disc; when one ends, another follows. " + select + ": on / off.", name + " random row names select");
			Check(music.Description(true, 1, map) == select + ": open this series and turn its songs on or off.", name + " series row names select");
			music.Pick(1);
			Check(music.Description(true, 0, map) == "Super Mario. " + select + ": song on / off; when one ends, another follows. " + back + ": sources.", name + " several songs name select and back");
			picks.Random = true;
			Check(music.Description(true, 0, map) == "Super Mario. " + select + ": song on / off (kept for when Random is off). " + back + ": sources.", name + " random on names select and back");
		}

		Lines("nintendo", ButtonMap.Nintendo, "B", "A");
		Lines("xbox", ButtonMap.Xbox, "A", "B");
		Lines("gamecube", ButtonMap.GameCube, "A", "X");

		var rules = new ModeMenuSession(null, 0, new FightMusicMenu(null, disc, null));
		for (int i = 0; i < 3; i++) Press(rules, "down");
		Press(rules, "a");
		for (int i = 0; i < 5; i++) Press(rules, "down");
		Press(rules, "a");
		Press(rules, "down");
		Press(rules, "a");
		Check(rules.Screen == MenuScreen.SongList && rules.Music.InGroup, "custom rules song group is open");
		rules.BossRush.Buttons = ButtonMap.Nintendo;
		Check(rules.Description == "Super Mario. B: choose song. A: sources.", "custom rules description uses nintendo letters");
		rules.BossRush.Buttons = ButtonMap.Xbox;
		Check(rules.Description == "Super Mario. A: choose song. B: sources.", "custom rules description uses xbox letters");

		var bosses = new BossRushMenu(BossRushRoster.Default, null, BossRushRules.Defaults(), null, null, null, null, disc);
		bosses.Step(new BossMenuInput { Left = true });
		for (int i = 0; i < 4 && !(bosses.OnBars && bosses.Cursor == (int)BossRushMenu.Bar.Rules); i++)
			bosses.Step(new BossMenuInput { Down = true });
		bosses.Step(new BossMenuInput { Confirm = true });
		bosses.Step(new BossMenuInput { Down = true });
		bosses.Step(new BossMenuInput { Down = true });
		bosses.Step(new BossMenuInput { Confirm = true });
		Check(bosses.CurrentPage == BossRushMenu.Page.Songs && bosses.Cursor == 0, "boss rush songs open on random");
		bosses.Buttons = ButtonMap.Nintendo;
		Check(bosses.Description.EndsWith(" B: on / off."), "boss rush random row uses nintendo select");
		bosses.Buttons = ButtonMap.Xbox;
		Check(bosses.Description.EndsWith(" A: on / off."), "boss rush random row uses xbox select");
		bosses.Buttons = ButtonMap.Nintendo;
		bosses.Step(new BossMenuInput { Down = true });
		Check(bosses.Description == "B: open this series and turn its songs on or off.", "boss rush series row uses nintendo select");
		bosses.Step(new BossMenuInput { Confirm = true });
		Check(bosses.SongMenu.InGroup && bosses.Description == "Super Mario. B: song on / off; when one ends, another follows. A: sources.", "boss rush songs name nintendo select and back");
		bosses.Rules.Songs.Random = true;
		Check(bosses.Description == "Super Mario. B: song on / off (kept for when Random is off). A: sources.", "boss rush random-on names nintendo select and back");
		bosses.Buttons = ButtonMap.Xbox;
		Check(bosses.Description == "Super Mario. A: song on / off (kept for when Random is off). B: sources.", "boss rush songs name xbox select and back");
	}

	// button-icons: the hint lines the mod really writes (every layout) read as the controls they name, and every control has a picture in the Xbox family.
	static PromptKey K(string word) => word switch
	{
		"A" => PromptKey.PadA, "B" => PromptKey.PadB, "X" => PromptKey.PadX, "Y" => PromptKey.PadY, "START" => PromptKey.PadStart, "BACK" => PromptKey.PadBack, "-" => PromptKey.PadBack,
		"LB" => PromptKey.PadLB, "RB" => PromptKey.PadRB, "LT" => PromptKey.PadLT, "RT" => PromptKey.PadRT, "VIEW" => PromptKey.PadBack,
		"ENTER" => PromptKey.KeyEnter, "ESC" => PromptKey.KeyEsc, "Q" => PromptKey.KeyQ, "E" => PromptKey.KeyE, "G" => PromptKey.KeyG, _ => PromptKey.None,
	};

	static string KeySequence(string line)
	{
		var b = new System.Text.StringBuilder();
		foreach (PromptPart p in PromptTokenizer.Parse(line))
			if (p.IsKey)
				b.Append(p.Key).Append(' ');
		return b.ToString().TrimEnd();
	}

	static string Sequence(params PromptKey[] keys) => string.Join(" ", keys);

	static void PromptLines()
	{
		var custom = new ButtonMap { XboxA = GameCubeButton.X, XboxB = GameCubeButton.A, XboxX = GameCubeButton.B, XboxY = GameCubeButton.Y, Start = GameCubeButton.Y, RightBumper = GameCubeButton.Z };
		foreach (var (name, map) in new[] { ("nintendo", ButtonMap.Nintendo), ("gamecube", ButtonMap.GameCube), ("xbox", ButtonMap.Xbox), ("custom", custom) })
		{
			string select = MenuButtonHints.Select(map), back = MenuButtonHints.Back(map), jx = MenuButtonHints.JumpX(map), jy = MenuButtonHints.JumpY(map), start = MenuButtonHints.Start(map);
			string[] lines =
			{
				MenuButtonHints.ModeMenu(map), MenuButtonHints.CharacterSelect(map), MenuButtonHints.Stage(map, false), MenuButtonHints.Stage(map, true), MenuButtonHints.Stage(map, true, true),
				MenuButtonHints.Results(map), MenuButtonHints.Anchor(map), MenuButtonHints.PressStart(map), "HOLD " + MenuButtonHints.Grab(map) + ": JOIN AS P2",
			};
			Check(lines.All(l => PromptTokenizer.Join(PromptTokenizer.Parse(l)) == l), name + ": every hint line reads back as itself");
			Check(KeySequence(MenuButtonHints.ModeMenu(map)) == Sequence(PromptKey.DpadVertical, PromptKey.DpadHorizontal, K(select), PromptKey.KeyEnter, K(back), PromptKey.KeyEsc), name + ": the mode line's controls");
			Check(KeySequence(MenuButtonHints.CharacterSelect(map)) == Sequence(K(select), K(jx), K(jy), PromptKey.KeyQ, PromptKey.KeyE, K(back), K(start)), name + ": the character line's controls");
			Check(KeySequence(MenuButtonHints.Stage(map, false)) == Sequence(K(select), K(jx), PromptKey.PadLT, PromptKey.PadRT, K(back)), name + ": the stage line's controls");
			Check(KeySequence(MenuButtonHints.Results(map)) == Sequence(K(select), K(back), K(start)), name + ": the results line's controls");
			Check(KeySequence(MenuButtonHints.Anchor(map)) == Sequence(K(select), PromptKey.KeyEnter, K(back), PromptKey.KeyEsc, PromptKey.KeyG, K(MenuButtonHints.AnchorSelect(map))), name + ": the anchor line's controls");
			Check(KeySequence(MenuButtonHints.PressStart(map)) == Sequence(K(start)), name + ": PRESS START names its button");
			// every control of every line has a picture on an Xbox pad, except a Z (only a GameCube pad has one)
			foreach (string line in lines)
				foreach (PromptPart p in PromptTokenizer.Parse(line))
					if (p.IsKey && p.Key != PromptKey.PadZ)
						Check(PromptAtlas.TryGet(PromptFamily.Xbox, p.Key, out _), $"{name}: \"{p.Text}\" in \"{line}\" has an Xbox picture");
		}
		// the stage select's own controls line, with the zoom and D-pad fragments and the time of day
		foreach (string line in new[] { StageSelectSession.Hint, StageSelectSession.HintStages, StageSelectSession.HintNoTime, StageSelectSession.HintStagesNoTime })
		{
			Check(PromptTokenizer.Join(PromptTokenizer.Parse(line)) == line, "stage controls line reads back as itself: " + line);
			Check(PromptTokenizer.Parse(line).Where(p => p.IsKey).All(p => PromptAtlas.TryGet(PromptFamily.Xbox, p.Key, out _)), "every control of the stage controls line has a picture: " + line);
		}
		Check(KeySequence(StageSelectSession.HintNoTime).EndsWith(Sequence(PromptKey.PadLT, PromptKey.PadRT, PromptKey.StickRight, PromptKey.DpadAll, K(MenuButtonHints.Back(ButtonMap.Default)))), "the stage line ends with zoom, R-Stick, the D-pad and back: " + KeySequence(StageSelectSession.HintNoTime));
		Check(KeySequence(StageSelectSession.Hint).Contains(Sequence(PromptKey.PadX, PromptKey.KeyV)), "the time-of-day fragment names XBOX X and V: " + KeySequence(StageSelectSession.Hint));
		foreach (string back in new[] { "XBOX Y: BACK", "RB: BACK", "LB: BACK", "VIEW: BACK", "B: BACK" })
			Check(KeySequence(back).Split(' ').Length == 1 && PromptTokenizer.Parse(back)[0].IsKey, "the spare back \"" + back + "\" is one control");
		// the songs and boss lines
		var songs = new BossRushMenu(BossRushRoster.Default);
		Check(KeySequence(songs.Description) == Sequence(PromptKey.PadB), "a boss cell's \"B: toggle.\" is one control, its name none: " + songs.Description);
		// the boss tabs
		Check(KeySequence("LB < Terraria") == "PadLB" && KeySequence("Thorium > RB") == "PadRB" && KeySequence("Q < Terraria") == "KeyQ" && KeySequence("Thorium > E") == "KeyE", "the boss tabs");
	}
}
