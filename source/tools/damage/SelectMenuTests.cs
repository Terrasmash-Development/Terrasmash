// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Terrasmash;

// g57: Select is the anchor button, Main menu is the default, the pause row opens the mode menu.
// Suite selectmenu-new (run_private.py). The mutations select-question, select-default, select-pause, select-pad,
// select-hint, select-block and select-fight put the old text / Fast anchor / character screen / any pad / BACK /
// an open stage select / a Yes that does not end the fight back, and must FAIL here (exit 1).
static class SelectMenuTests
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

	static int Main()
	{
		Default();
		Behavior();
		Texts();
		Select();
		Hints();
		Chord();
		HoldTiming();
		Labels();
		Console.WriteLine($"SELECT MENU TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static void Default()
	{
		// pause-menu: the default became Pause menu; Main menu and Fast anchor stay as values (0 and 1).
		Check(MainMenuButtonDefaults.Default == MainMenuButtonBehavior.PauseMenu, "default is the pause menu");
		Check(MainMenuButtonBehavior.FastAnchor != MainMenuButtonDefaults.Default && MainMenuButtonBehavior.MainMenu != MainMenuButtonDefaults.Default,
			"fast anchor and main menu are not the default");
	}

	static void Behavior()
	{
		var fastPlace = new AnchorFlow();
		Check(fastPlace.KeyG(true, false, true, 4, 5) == KeyGAction.PlaceAnchorNow, "fast anchor places");
		Check(!fastPlace.Busy, "fast anchor does not ask");
		Check(new AnchorFlow().KeyG(true, true, true, 4, 5) == KeyGAction.RemoveAnchorNow, "fast anchor removes");

		var ask = new AnchorFlow();
		Check(ask.KeyG(false, true, true, 8, 9) == KeyGAction.Ask, "main menu asks even with an anchor");
		Check(ask.AnchorTileX < 0 && ask.AnchorTileY < 0, "the ask does not pin the feet tile");
		Check(ask.ScreenToOpen == FlowScreen.ModeMenu && ask.EndsFightWhenOpened, "yes opens the mode menu and ends the fight");
		Check(ask.KeyG(false, true, true, 8, 9) == KeyGAction.Ignore, "a press while the question is open is ignored");
		Check(ask.Answer(false), "no is accepted");
		Check(ask.ReleaseStep(false, true) == ReleaseResult.RolledBack, "no rolls back");
		Check(!ask.Busy && !ask.EndsFightWhenOpened, "no leaves the anchor and ends nothing");

		var yes = new AnchorFlow();
		Check(yes.KeyG(false, false, true, 3, 4) == KeyGAction.Ask, "main menu without an anchor asks");
		yes.Answer(true);
		Check(yes.ReleaseStep(false, true) == ReleaseResult.OpenMainScreen, "yes releases into the menu");
		Check(yes.ScreenToOpen == FlowScreen.ModeMenu && yes.EndsFightWhenOpened, "yes still points at the mode menu");

		var pause = new AnchorFlow();
		Check(pause.RequestGoBack(), "pause row starts");
		Check(pause.ScreenToOpen == FlowScreen.ModeMenu && pause.EndsFightWhenOpened, "pause row opens the mode menu and ends the fight");
		Check(pause.ReleaseStep(false, true) == ReleaseResult.OpenMainScreen, "pause row releases into the menu");
		Check(!new AnchorFlow().EndsFightWhenOpened, "an idle flow does not end a fight");

		Check(new AnchorFlow().KeyG(false, false, false, 1, 2) == KeyGAction.PlaceAnchorNow, "main menu places when the menu cannot open");
		Check(new AnchorFlow().KeyG(false, true, false, 1, 2) == KeyGAction.RemoveAnchorNow, "main menu removes when the menu cannot open");
	}

	static void Texts()
	{
		Check(AnchorPrompt.Question == "Are you sure you want to go back to main menu?", "question");
		Check(MainScreenReturn.Label == "Go back to Terrasmash Main Menu", "pause row");
		Check(AnchorPrompt.Answers.Length == 2 && AnchorPrompt.Answers[0] == "Yes" && AnchorPrompt.Answers[1] == "No", "answers stay yes and no");
	}

	static void Select()
	{
		Check((ushort)GamepadButtons.Back == 0x0020, "select is xinput back");
		Check(ButtonMap.Nintendo.Back == GameCubeButton.None && ButtonMap.GameCube.Back == GameCubeButton.None && ButtonMap.Xbox.Back == GameCubeButton.None, "presets leave back unmapped");
		var back = new GamepadSample { Connected = true, Buttons = GamepadButtons.Back };
		Check(GamepadMapping.ToMeleePad(back, ButtonMap.Nintendo).Buttons == PadButton.None, "held select writes no melee bit");
		Check(GamepadMapping.ToMeleePad(back, ButtonMap.Xbox).Buttons == PadButton.None, "xbox select writes no melee bit");
		var custom = ButtonMap.Nintendo;
		custom.Back = GameCubeButton.A;
		Check(GamepadMapping.ToMeleePad(back, custom).Buttons == PadButton.A, "a custom back mapping still writes its melee bit");
		Check(AnchorSelect.Counts(0, 0) && AnchorSelect.Counts(2, 2), "the local pad counts");
		Check(!AnchorSelect.Counts(1, 0) && !AnchorSelect.Counts(0, -1) && !AnchorSelect.Counts(-1, -1), "another pad and keyboard-only do not count");
		Check(!AnchorSelect.Blocked(false, false, false, false, false), "play is not blocked");
		Check(AnchorSelect.Blocked(true, false, false, false, false), "mode menu blocks");
		Check(AnchorSelect.Blocked(false, true, false, false, false), "character select blocks");
		Check(AnchorSelect.Blocked(false, false, true, false, false), "stage select blocks");
		Check(AnchorSelect.Blocked(false, false, false, true, false), "results block");
		Check(AnchorSelect.Blocked(false, false, false, false, true), "an open question blocks");
	}

	static void Hints()
	{
		var xbox = new ButtonMap
		{
			XboxA = GameCubeButton.A, XboxB = GameCubeButton.B, XboxX = GameCubeButton.X, XboxY = GameCubeButton.Y,
			Start = GameCubeButton.Start,
		};
		Check(MenuButtonHints.AnchorSelect(ButtonMap.Nintendo) == "-", "nintendo select hint");
		Check(MenuButtonHints.AnchorSelect(ButtonMap.GameCube) == "BACK", "gamecube select hint");
		Check(MenuButtonHints.AnchorSelect(ButtonMap.Default) == "-", "default layout select hint");
		Check(MenuButtonHints.AnchorSelect(xbox) == "BACK", "xbox select hint");
		Check(MenuButtonHints.AnchorSelect(ButtonMap.Xbox) == "BACK", "xbox preset select hint");
		Check(MenuButtonHints.Anchor(ButtonMap.Nintendo) == "B / ENTER: OK   A / ESC: NO   G / -   Using Nintendo layout", "nintendo anchor hint names select");
	}

	static int Applies(AnchorDecision d, out int menus)
	{
		int fast = 0, menu = 0;
		AnchorChord.Apply(d, () => fast++, () => menu++);
		menus = menu;
		return fast;
	}

	static void Chord()
	{
		int menus;
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.MainMenu, false, true, SelectEdge.None), out menus) == 1 && menus == 0, "dedicated key anchors when the option is Main menu");
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.FastAnchor, false, true, SelectEdge.None), out menus) == 1 && menus == 0, "dedicated key anchors when the option is Fast anchor");
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.MainMenu, true, false, SelectEdge.None), out menus) == 0 && menus == 1, "G follows Main menu");
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.MainMenu, false, false, SelectEdge.Tap), out menus) == 0 && menus == 1, "a Select tap follows Main menu");
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.MainMenu, false, false, SelectEdge.Hold), out menus) == 1 && menus == 0, "holding Select anchors even when the option is Main menu");
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.FastAnchor, true, false, SelectEdge.None), out menus) == 1 && menus == 0, "G anchors when the option is Fast anchor");
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.FastAnchor, false, false, SelectEdge.Tap), out menus) == 1 && menus == 0, "a Select tap anchors when the option is Fast anchor");
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.FastAnchor, false, false, SelectEdge.Hold), out menus) == 1 && menus == 0, "holding Select anchors when the option is Fast anchor");
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.FastAnchor, true, true, SelectEdge.Tap), out menus) == 1 && menus == 0, "G, a Select tap and the dedicated key in one frame toggle once");
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.FastAnchor, true, true, SelectEdge.None), out menus) == 1 && menus == 0, "G and the dedicated key in one frame toggle once");
		Check(Applies(AnchorChord.Resolve(MainMenuButtonBehavior.MainMenu, true, true, SelectEdge.None), out menus) == 1 && menus == 1, "Main menu plus the dedicated key asks once and anchors once");
	}

	static void HoldTiming()
	{
		Check(AnchorChord.SelectHoldFrames == 30, "hold is 30 frames, half a second at 60 Hz");
		var tap = new SelectHold();
		SelectEdge edge = SelectEdge.None;
		for (int i = 0; i < AnchorChord.SelectHoldFrames - 1; i++)
			edge = tap.Step(true);
		Check(edge == SelectEdge.None, "holding just under half a second does not fire");
		Check(tap.Step(false) == SelectEdge.Tap, "releasing before half a second is a tap");

		var hold = new SelectHold();
		bool quiet = true;
		for (int i = 0; i < AnchorChord.SelectHoldFrames - 1; i++)
			quiet &= hold.Step(true) == SelectEdge.None;
		Check(quiet, "the frames before half a second stay quiet");
		Check(hold.Step(true) == SelectEdge.Hold, "the frame at half a second places the anchor");
		Check(hold.Step(true) == SelectEdge.None, "the next frame of the same hold does not fire again");
		Check(hold.Step(false) == SelectEdge.None, "releasing after the hold is not also a tap");

		var once = new SelectHold();
		int fires = 0;
		for (int i = 0; i < 90; i++)
			if (once.Step(true) != SelectEdge.None)
				fires++;
		if (once.Step(false) != SelectEdge.None)
			fires++;
		Check(fires == 1, "one Select press fires once");

		var drop = new SelectHold();
		drop.Step(true);
		drop.Cancel();
		Check(drop.Step(false) == SelectEdge.None, "losing focus is not a tap");
	}

	static bool HasLine(string text, string line)
	{
		int i = 0;
		while ((i = text.IndexOf(line, i, StringComparison.Ordinal)) >= 0)
		{
			int end = i + line.Length;
			if (end == text.Length || text[end] == '\n' || text[end] == '\r')
				return true;
			i = end;
		}
		return false;
	}

	static void Labels()
	{
		string root = typeof(SelectMenuTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "ModDir").Value;
		string page = File.ReadAllText(Path.Combine(root, "Localization", "en-US_Mods.MeleeTerraria.Configs.ControlsConfig.hjson"));
		string values = File.ReadAllText(Path.Combine(root, "Localization", "en-US_Mods.MeleeTerraria.Configs.MainMenuButtonBehavior.hjson"));
		string key = File.ReadAllText(Path.Combine(root, "Localization", "en-US_Mods.MeleeTerraria.Keybinds.FastAnchor.hjson"));
		string modes = File.ReadAllText(Path.Combine(root, "Common", "Modes", "ModesSystem.cs"));
		string melee = File.ReadAllText(Path.Combine(root, "Common", "Input", "MeleeControls.cs"));
		Check(HasLine(page, "\tLabel: Main menu button behavior"), "the option is named Main menu button behavior");
		Check(!page.Contains("Label: G / Select button"), "the G74 option name is gone");
		Check(page.Contains("The Fast anchor key, and holding Select, always place or remove the arena."), "the tooltip names the key and the Select hold");
		Check(page.Contains("hold it to place the anchor"), "the controller layout hint says holding Select places the anchor");
		Check(HasLine(values, "\tLabel: Fast anchor"), "one value is Fast anchor");
		Check(HasLine(values, "\tLabel: Main menu"), "one value is Main menu");
		Check(HasLine(values, "\tLabel: Pause menu"), "one value is Pause menu");
		Check(!values.Contains("Place arena here") && !values.Contains("Open main menu"), "the G74 value names are gone");
		Check(HasLine(key, "DisplayName: Fast anchor"), "the keybind is named Fast anchor");
		Check(modes.Contains("public const Keys DefaultFastAnchorKey = Keys.Insert;"), "Fast anchor defaults to Insert");
		Check(modes.Contains("AnchorChord.Apply(decision, Fast, Menu, Pause)"), "G, Select and the dedicated key share one apply");
		Check(Count(modes, "ToggleAnchor(") == 1, "the frame toggles the anchor in one place");
		Check(!melee.Contains("FastAnchor"), "the Fast anchor key is not a fighter key");
		Check(Free("Insert"), "Insert is free of Terraria defaults, this mod's keys and the private debug keys");
	}

	static int Count(string text, string needle)
	{
		int n = 0, i = 0;
		while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
		{
			n++;
			i += needle.Length;
		}
		return n;
	}

	// Desktop defaults from tools/keydefaults (wiki Game_controls plus LeftAlt), plus T from docs/TERRARIA_LOCKOUT.md,
	// this mod's binds and hard-coded keys, and the private debug keys. Insert is none of these.
	static bool Free(string key)
	{
		string[] taken =
		{
			"W", "S", "A", "D", "Left", "Right", "Up", "Down", "Space",
			"E", "LeftShift", "LeftControl", "R", "H", "J", "B", "T",
			"Escape", "Enter", "C",
			"OemPlus", "Add", "OemMinus", "Subtract",
			"F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11",
			"PageUp", "PageDown", "M", "Tab",
			"D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "D8", "D9",
			"LeftAlt",
			"X", "Z", "I", "K", "L", "O", "U", "P", "G", "N", "Y", "Q", "F", "V",
		};
		return Array.IndexOf(taken, key) < 0;
	}
}
