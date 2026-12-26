// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Prompts;

// menu-ab: in every menu the mod draws, ACCEPT is the button printed A on the controller in hand and BACK the one printed B, whatever the Controller layout option
// says; the fight keeps that layout exactly. The prompts name only the device used last (the keyboard and mouse, or a controller), and a line with pictures is drawn
// bigger. Suite menuab-new (run_private.py). The controls menuab-* put one rule of MenuButtonMaps.cs, InputDeviceTracker.cs, MenuButtonHints.cs or PromptText.cs
// back and must make it exit 1.
static class MenuAbTests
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

	static readonly PromptFamily[] Families = { PromptFamily.Xbox, PromptFamily.PlayStation, PromptFamily.Switch, PromptFamily.GameCube };

	static ButtonMap Custom() => new ButtonMap
	{
		XboxA = GameCubeButton.Z, XboxB = GameCubeButton.Start, XboxX = GameCubeButton.L, XboxY = GameCubeButton.R,
		LeftBumper = GameCubeButton.Y, RightBumper = GameCubeButton.X, Start = GameCubeButton.None,
	};

	static (string Name, ButtonMap Map)[] Layouts() => new[]
	{
		("nintendo", ButtonMap.Nintendo), ("xbox", ButtonMap.Xbox), ("gamecube", ButtonMap.GameCube), ("custom", Custom()),
	};

	static MeleePad Held(ButtonMap map, GamepadButtons physical)
		=> GamepadMapping.ToMeleePad(new GamepadSample { Connected = true, Buttons = physical }, map);

	/// <summary>The physical position (as the Xbox letter) of the button PRINTED with this label on the family's pad.</summary>
	static GamepadButtons Printed(PromptFamily family, string label) => (family, label) switch
	{
		(PromptFamily.Switch, "A") => GamepadButtons.B,    // the right one
		(PromptFamily.Switch, "B") => GamepadButtons.A,    // the bottom one
		(PromptFamily.Switch, "X") => GamepadButtons.Y,    // the top one
		(PromptFamily.Switch, "Y") => GamepadButtons.X,    // the left one
		(PromptFamily.GameCube, "A") => GamepadButtons.A,  // the big green one, bottom of the layout's positions
		(PromptFamily.GameCube, "B") => GamepadButtons.X,  // the red one, left
		(PromptFamily.GameCube, "X") => GamepadButtons.B,
		(PromptFamily.GameCube, "Y") => GamepadButtons.Y,
		(_, "A") => GamepadButtons.A,                      // Xbox A, PlayStation's cross
		(_, "B") => GamepadButtons.B,                      // Xbox B, PlayStation's circle
		(_, "X") => GamepadButtons.X,
		_ => GamepadButtons.Y,
	};

	// ------------------------------------------------------------------ the menu map

	static void Maps()
	{
		foreach (PromptFamily family in Families)
			foreach (var (name, gameplay) in Layouts())
			{
				string tag = family + "/" + name;
				ButtonMap menu = MenuButtonMaps.ForMenus(gameplay, family);
				GamepadButtons a = Printed(family, "A"), b = Printed(family, "B");
				// accept is the button printed A, back the one printed B, X and Y as printed
				Check(Held(menu, a).Buttons == PadButton.A, tag + ": the button printed A accepts");
				Check(Held(menu, b).Buttons == PadButton.B, tag + ": the button printed B goes back");
				Check(Held(menu, Printed(family, "X")).Buttons == PadButton.X && Held(menu, Printed(family, "Y")).Buttons == PadButton.Y, tag + ": X and Y as printed");
				// nothing else writes accept or back
				foreach (GamepadButtons other in new[] { GamepadButtons.A, GamepadButtons.B, GamepadButtons.X, GamepadButtons.Y })
					if (other != a && other != b)
						Check((Held(menu, other).Buttons & (PadButton.A | PadButton.B)) == 0, tag + ": " + other + " is neither accept nor back");
				// the rest of the layout is the fight's: bumpers, triggers' clicks, Start, the sticks' clicks, Back
				Check(menu.LeftBumper == gameplay.LeftBumper && menu.RightBumper == gameplay.RightBumper && menu.LeftTriggerFull == gameplay.LeftTriggerFull
					&& menu.RightTriggerFull == gameplay.RightTriggerFull && menu.Start == gameplay.Start && menu.Back == gameplay.Back
					&& menu.LeftStickClick == gameplay.LeftStickClick && menu.RightStickClick == gameplay.RightStickClick, tag + ": the rest of the layout is the fight's");
				Check(menu.MenuFace == (byte)family && gameplay.MenuFace == 0 && MenuButtonHints.Note(menu) == "", tag + ": a menu map is marked, says no layout, and the fight's map is not");
				// the fight reads exactly what it read: the layout of the option, untouched by making the menu map
				ButtonMap before = gameplay;
				MenuButtonMaps.ForMenus(gameplay, family);
				Check(gameplay.SameAs(before) && gameplay.MenuFace == 0, tag + ": making the menu map leaves the fight's map as it was");
				// the hints name the printed letters: the picture of the accept hint is the family's printed A, the back hint's the printed B
				string accept = MenuButtonHints.Select(menu), back = MenuButtonHints.Back(menu);
				Check(Key(accept) != PromptKey.None && Key(back) != PromptKey.None, tag + ": the hints name a face for accept (" + accept + ") and back (" + back + ")");
				Check(Letter(a) == accept && Letter(b) == back, tag + ": the hints name the physical letters of the printed A (" + accept + ") and B (" + back + ")");
			}
		// the family's printed letters as PICTURES: accept shows the printed A, back the printed B
		Picture(PromptFamily.Xbox, "A", new PromptIcon(4, 0)); Picture(PromptFamily.Xbox, "B", new PromptIcon(5, 0));
		Picture(PromptFamily.PlayStation, "A", new PromptIcon(23, 16, overCol: 24, overRow: 16)); Picture(PromptFamily.PlayStation, "B", new PromptIcon(19, 16, overCol: 20, overRow: 16));
		Picture(PromptFamily.Switch, "A", new PromptIcon(13, 0)); Picture(PromptFamily.Switch, "B", new PromptIcon(14, 0));
		Picture(PromptFamily.GameCube, "A", new PromptIcon(0, 18)); Picture(PromptFamily.GameCube, "B", new PromptIcon(1, 18));
		Check(MenuButtonMaps.ForMenus(ButtonMap.Nintendo, PromptFamily.None).MenuFace == (byte)PromptFamily.Xbox, "a family of None reads as Xbox");
		foreach (PromptFamily f in Families)
			Check(MenuButtonMaps.AcceptButton(f) == Printed(f, "A") && MenuButtonMaps.BackButton(f) == Printed(f, "B"), f + ": the helpers say where accept and back are");

		// the bug the boss picker had: the Nintendo layout on an Xbox pad made the bottom button (printed A) BACK. In the menus it accepts now.
		Check(Held(ButtonMap.Nintendo, GamepadButtons.A).Buttons == PadButton.B, "(the fight) the Nintendo layout on an Xbox pad: the bottom button is Melee B");
		Check(Held(MenuButtonMaps.ForMenus(ButtonMap.Nintendo, PromptFamily.Xbox), GamepadButtons.A).Buttons == PadButton.A, "(the menus) the same pad: the bottom button, printed A, accepts");
	}

	static string Letter(GamepadButtons b) => b switch { GamepadButtons.A => "A", GamepadButtons.B => "B", GamepadButtons.X => "X", _ => "Y" };

	static PromptKey Key(string letter) => letter switch { "A" => PromptKey.PadA, "B" => PromptKey.PadB, "X" => PromptKey.PadX, "Y" => PromptKey.PadY, _ => PromptKey.None };

	static void Picture(PromptFamily family, string label, PromptIcon expect)
	{
		ButtonMap menu = MenuButtonMaps.ForMenus(ButtonMap.Nintendo, family);
		string letter = label == "A" ? MenuButtonHints.Select(menu) : MenuButtonHints.Back(menu);
		Check(PromptAtlas.TryGet(family, Key(letter), out PromptIcon icon) && icon.Equals(expect), $"{family}: the {(label == "A" ? "accept" : "back")} hint draws the printed {label} ({icon})");
	}

	// ------------------------------------------------------------------ the lines of one device

	static bool PadKey(PromptKey k) => k >= PromptKey.PadA && k <= PromptKey.StickRight;

	static bool KeyboardKey(PromptKey k) => k >= PromptKey.KeyEnter && k <= PromptKey.MouseWheel;

	static void Lines()
	{
		foreach (PromptFamily family in Families)
			foreach (var (name, gameplay) in Layouts())
			{
				ButtonMap menu = MenuButtonMaps.ForMenus(gameplay, family);
				string tag = family + "/" + name;
				string[] pad =
				{
					MenuButtonHints.ModeMenu(menu, PromptDevice.Pad), MenuButtonHints.CharacterSelect(menu, PromptDevice.Pad), MenuButtonHints.Stage(menu, false, true, PromptDevice.Pad),
					MenuButtonHints.Stage(menu, true, false, PromptDevice.Pad), MenuButtonHints.Results(menu, PromptDevice.Pad), MenuButtonHints.Anchor(menu, PromptDevice.Pad),
					MenuButtonHints.PauseMenu(menu, true, PromptDevice.Pad), MenuButtonHints.PauseMenu(menu, false, PromptDevice.Pad), MenuButtonHints.PressStart(menu, PromptDevice.Pad),
				};
				string[] keyboard =
				{
					MenuButtonHints.ModeMenu(menu, PromptDevice.Keyboard), MenuButtonHints.CharacterSelect(menu, PromptDevice.Keyboard), MenuButtonHints.Stage(menu, false, true, PromptDevice.Keyboard),
					MenuButtonHints.Stage(menu, true, false, PromptDevice.Keyboard), MenuButtonHints.Results(menu, PromptDevice.Keyboard), MenuButtonHints.Anchor(menu, PromptDevice.Keyboard),
					MenuButtonHints.PauseMenu(menu, true, PromptDevice.Keyboard), MenuButtonHints.PauseMenu(menu, false, PromptDevice.Keyboard), MenuButtonHints.PressStart(menu, PromptDevice.Keyboard),
				};
				foreach (string line in pad)
				{
					var parts = PromptTokenizer.Parse(line, PromptDevice.Pad);
					Check(parts.Any(p => p.IsKey) && parts.Where(p => p.IsKey).All(p => PadKey(p.Key)), tag + ": a controller line names only controller buttons: " + line);
					Check(PromptTokenizer.Parse(line, PromptDevice.Keyboard).All(p => !p.IsKey || !PadKey(p.Key)) && !line.Contains("ENTER") && !line.Contains("ESC") && !line.Contains("Using "),
						tag + ": ... no key, no layout note: " + line);
					Check(PromptTokenizer.Join(parts) == line, tag + ": ... and it reads back as itself");
				}
				foreach (string line in keyboard)
				{
					var parts = PromptTokenizer.Parse(line, PromptDevice.Keyboard);
					Check(parts.Any(p => p.IsKey) && parts.Where(p => p.IsKey).All(p => KeyboardKey(p.Key)), tag + ": a keyboard line names only keys: " + line);
					Check(!line.Contains("LB") && !line.Contains("RB") && !line.Contains("START") && !line.Contains("Using ") && !line.Contains("BACK:") && !line.Contains("D-Pad") && !line.Contains("R-Stick"),
						tag + ": ... no controller word: " + line);
				}
			}
		// the keyboard lines are the same for every family and layout (they name no controller), the old combined wording is what it was
		Check(MenuButtonHints.ModeMenu(ButtonMap.Nintendo, PromptDevice.Keyboard) == "UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   ENTER: OK   ESC: BACK", "keyboard: the mode menu line");
		Check(MenuButtonHints.ModeMenu(ButtonMap.Nintendo, PromptDevice.Both) == "UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   B / ENTER: OK   A / ESC: BACK   Using Nintendo layout", "both: the old combined line is what it was");
		Check(MenuButtonHints.CharacterSelect(ButtonMap.Xbox, PromptDevice.Keyboard) == "X: PICK   Q / E: COLOR   Z: BACK   ENTER: FIGHT", "keyboard: the character select line (X picks, Q / E colour, Z backs, Enter fights)");
		Check(MenuButtonHints.PressStart(ButtonMap.Nintendo, PromptDevice.Keyboard) == "PRESS ENTER" && MenuButtonHints.PressStart(ButtonMap.Nintendo, PromptDevice.Pad) == "PRESS START", "the ready line names Enter or Start");
		Check(MenuButtonHints.AcceptWord(ButtonMap.Nintendo, PromptDevice.Keyboard) == "ENTER" && MenuButtonHints.BackWord(ButtonMap.Nintendo, PromptDevice.Keyboard) == "ESC"
			&& MenuButtonHints.AcceptWord(ButtonMap.Nintendo, PromptDevice.Pad) == "B" && MenuButtonHints.BackWord(ButtonMap.Nintendo, PromptDevice.Pad) == "A", "the accept and back words of a device");
		// the style's device is what the default builders speak
		PromptStyle.Device = PromptDevice.Keyboard;
		try
		{
			Check(MenuButtonHints.ModeMenu(ButtonMap.Xbox) == "UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   ENTER: OK   ESC: BACK", "the style's device picks the line (keyboard)");
			PromptStyle.Device = PromptDevice.Pad;
			Check(MenuButtonHints.ModeMenu(MenuButtonMaps.ForMenus(ButtonMap.Nintendo, PromptFamily.Switch)) == "UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   B: OK   A: BACK", "the style's device picks the line (a Switch pad: B is the physical letter of the printed A)");
		}
		finally
		{
			PromptStyle.Device = PromptDevice.Both;
		}
		// the vocabularies: X and Z are buttons on a pad and keys on a keyboard
		Check(PromptTokenizer.Parse("X: PICK", PromptDevice.Pad)[0].Key == PromptKey.PadX && PromptTokenizer.Parse("X: PICK", PromptDevice.Keyboard)[0].Key == PromptKey.KeyX
			&& PromptTokenizer.Parse("Z: BACK", PromptDevice.Keyboard)[0].Key == PromptKey.KeyZ && PromptTokenizer.Parse("Z: BACK", PromptDevice.Pad)[0].Key == PromptKey.PadZ, "X and Z are a button or a key by the device");
		Check(PromptTokenizer.Parse("UP / DOWN: CHOOSE", PromptDevice.Keyboard).Count(p => p.IsKey) == 2 && PromptTokenizer.Parse("UP / DOWN: CHOOSE", PromptDevice.Pad).Count(p => p.IsKey) == 1,
			"UP / DOWN is two arrow keys on the keyboard and one D-pad picture on a pad");
		Check(PromptTokenizer.Parse("ENTER: OK", PromptDevice.Pad).All(p => !p.IsKey) && PromptTokenizer.Parse("B: OK", PromptDevice.Keyboard).All(p => !p.IsKey), "a pad line does not know ENTER; a keyboard line does not know B");
		Check(PromptTokenizer.Parse("CLICK: TEAM BATTLE   R-CLICK: BACK", PromptDevice.Keyboard).Count(p => p.IsKey) == 2, "CLICK and R-CLICK are the mouse's");
	}

	// ------------------------------------------------------------------ the device used last

	static KeyboardMouseFrame Frame(int x = 100, int y = 100, int[] keys = null, bool left = false, bool right = false, int wheel = 0)
		=> new KeyboardMouseFrame { Keys = keys ?? new int[0], KeyCount = keys?.Length ?? 0, MouseX = x, MouseY = y, Left = left, Right = right, Wheel = wheel };

	static GamepadSample[] Pads(params GamepadSample[] pads)
	{
		var a = new GamepadSample[4];
		for (int i = 0; i < pads.Length; i++)
			a[i] = pads[i];
		return a;
	}

	static GamepadSample Pad(GamepadButtons buttons = GamepadButtons.None, float lx = 0f, float ly = 0f, float lt = 0f)
		=> new GamepadSample { Connected = true, Buttons = buttons, LeftX = lx, LeftY = ly, LeftTrigger = lt };

	static void Devices()
	{
		var t = new InputDeviceTracker();
		// the first look only records
		t.Step(Frame(), Pads(Pad(GamepadButtons.A)));
		Check(t.Device == PromptDevice.Pad && t.LastPad == 0, "devices: before any input the device is the pad when one is connected");
		Check(!t.Step(Frame(), Pads(Pad(GamepadButtons.A))) && t.Device == PromptDevice.Pad, "devices: a button already held at the first look is not input, nor is holding it");
		var kb = new InputDeviceTracker();
		kb.Step(Frame(), Pads());
		Check(kb.Device == PromptDevice.Keyboard && kb.LastPad == -1, "devices: with no pad connected the device is the keyboard");

		// the first key switches to the keyboard at once, the first pad button back
		t.Reset();
		t.Step(Frame(), Pads(Pad(), Pad()));
		Check(t.Step(Frame(keys: new[] { 88 }), Pads(Pad(), Pad())) && t.Device == PromptDevice.Keyboard, "devices: a key pressed switches to the keyboard on that frame");
		Check(!t.Step(Frame(keys: new[] { 88 }), Pads(Pad(), Pad())) && t.Device == PromptDevice.Keyboard, "devices: a key held is no new input");
		Check(t.Step(Frame(keys: new[] { 88 }), Pads(Pad(), Pad(GamepadButtons.B))) && t.Device == PromptDevice.Pad && t.LastPad == 1, "devices: a button of pad 1 switches to the pad, and says which");
		Check(t.ForPort(0) == PromptDevice.Keyboard && t.Device == PromptDevice.Pad && t.ForPort(1) == PromptDevice.Pad, "devices: P1 keyboard then P2's pad: P1's prompts stay keyboard");
		Check(t.Step(Frame(keys: new[] { 88 }), Pads(Pad(GamepadButtons.Start), Pad(GamepadButtons.B))) && t.LastPad == 0, "devices: another pad's button makes that pad the last");
		// the mouse
		Check(!t.Step(Frame(x: 102, y: 101, keys: new[] { 88 }), Pads(Pad(GamepadButtons.Start), Pad(GamepadButtons.B))) && t.Device == PromptDevice.Pad, "devices: a pointer jitter of 2 pixels is not input");
		Check(t.Step(Frame(x: 140, y: 101), Pads(Pad(GamepadButtons.Start), Pad(GamepadButtons.B))) && t.Device == PromptDevice.Keyboard, "devices: the pointer moving switches to the keyboard and mouse");
		t.Step(Frame(x: 140, y: 101), Pads(Pad(), Pad()));
		t.Step(Frame(x: 140, y: 101, left: true), Pads(Pad(), Pad()));
		Check(t.Device == PromptDevice.Keyboard, "devices: a click is the keyboard and mouse");
		t.Step(Frame(x: 140, y: 101), Pads(Pad(GamepadButtons.A), Pad()));
		Check(t.Device == PromptDevice.Pad, "devices: a pad button after the click switches back");
		Check(t.Step(Frame(x: 140, y: 101, wheel: 120), Pads(Pad(), Pad())) && t.Device == PromptDevice.Keyboard, "devices: the wheel is the keyboard and mouse");

		// sticks and triggers: drift is not input, a real push is, held is not new
		var s = new InputDeviceTracker();
		s.Step(Frame(keys: new[] { 1 }), Pads(Pad()));
		s.Step(Frame(keys: new[] { 1 }), Pads(Pad()));
		s.Step(Frame(keys: new[] { 1 }), Pads(Pad(lx: 0.3f, ly: -0.2f)));
		Check(s.Device == PromptDevice.Pad, "(setup) the first look chose the pad");
		var k2 = new InputDeviceTracker();
		k2.Step(Frame(), Pads(Pad()));
		k2.Step(Frame(keys: new[] { 7 }), Pads(Pad()));
		Check(k2.Device == PromptDevice.Keyboard, "(setup) a key switched to the keyboard");
		k2.Step(Frame(keys: new[] { 7 }), Pads(Pad(lx: 0.3f, ly: -0.25f)));
		Check(k2.Device == PromptDevice.Keyboard, "devices: stick drift (30 %) is not input");
		k2.Step(Frame(keys: new[] { 7 }), Pads(Pad(lx: 0.59f)));
		Check(k2.Device == PromptDevice.Keyboard, "devices: a stick at 59 % is not input yet");
		Check(k2.Step(Frame(keys: new[] { 7 }), Pads(Pad(lx: 0.8f))) && k2.Device == PromptDevice.Pad, "devices: a stick pushed past 60 % is the pad");
		k2.Step(Frame(keys: new[] { 7, 8 }), Pads(Pad(lx: 0.8f)));
		Check(k2.Device == PromptDevice.Keyboard, "(setup) a key switched back");
		Check(!k2.Step(Frame(keys: new[] { 7, 8 }), Pads(Pad(lx: 0.8f))) && k2.Device == PromptDevice.Keyboard, "devices: a stick that stays pushed is no new input");
		k2.Step(Frame(keys: new[] { 7, 8 }), Pads(Pad(lx: 0.5f)));
		Check(k2.Device == PromptDevice.Keyboard, "devices: a stick easing back to 50 % does not re-trigger (hysteresis)");
		k2.Step(Frame(keys: new[] { 7, 8 }), Pads(Pad(lx: 0.65f)));
		Check(k2.Device == PromptDevice.Keyboard, "devices: ... nor when it wobbles back up to 65 % (it never left the push)");
		k2.Step(Frame(keys: new[] { 7, 8 }), Pads(Pad(lx: 0.1f)));
		Check(k2.Step(Frame(keys: new[] { 7, 8 }), Pads(Pad(lt: 0.9f))) && k2.Device == PromptDevice.Pad, "devices: a trigger pulled past 60 % is the pad");

		// both in one frame: the device in use stays; a pad that goes away leaves the keyboard
		var both = new InputDeviceTracker();
		both.Step(Frame(), Pads(Pad()));
		both.Step(Frame(keys: new[] { 5 }), Pads(Pad(GamepadButtons.A)));
		Check(both.Device == PromptDevice.Pad, "devices: a key and a button on the same frame leave the device as it was");
		Check(both.Step(Frame(keys: new[] { 5 }), Pads()) && both.Device == PromptDevice.Keyboard && both.LastPad == -1, "devices: the last pad unplugged: the keyboard");
		// per port
		Check(t.ForPort(0) == t.Device && t.ForPort(1) == PromptDevice.Pad && t.ForPort(2) == PromptDevice.Pad && t.ForPort(3) == PromptDevice.Pad, "devices: port 0 shares the keyboard and mouse; the other ports have their pad only");
		kb.Step(Frame(), Pads());
		Check(kb.ForPort(0) == PromptDevice.Keyboard && kb.ForPort(1) == PromptDevice.Pad, "devices: with no pad, port 0 is the keyboard and port 1 still speaks for its pad");
	}

	// ------------------------------------------------------------------ the lines are bigger, and fit

	sealed class Rec : IPromptSurface
	{
		public readonly List<string> Calls = new();
		public bool CanDrawIcons => true;
		public float TextWidth(string s, float size) => s.Length * size * 0.5f;
		public void Text(string s, float x, float y, float size, int r, int g, int b, int a, bool outline) => Calls.Add($"T[{s}]@{x:0.#},{y:0.#}/{size:0.#}");
		public bool Icon(PromptIcon icon, float x, float y, float height, int alpha)
		{
			Calls.Add($"I{icon}@{x:0.#},{y:0.#}/{height:0.#}");
			return true;
		}
	}

	static void Sizes()
	{
		Check(PromptText.Boost >= 1.5f, "sizes: a line with pictures is drawn at least half as big again");
		// the 20 px hint of a 1080p menu: 30 px text and 32 px pictures, twice the 16 the first version drew
		Check(PromptText.IconHeight(30f) == 32f && PromptText.IconHeight(20f) == 32f && PromptText.IconHeight(16f) == 16f, "sizes: 30 px text gets 32 px pictures (the old ones were 16)");
		Check(PromptText.IconHeight(31f) == 48f && PromptText.IconHeight(46f) == 64f && PromptText.IconHeight(500f) == 96f, "sizes: bigger text gets 48, 64 ... up to 96");
		PromptStyle.Family = PromptFamily.Xbox;
		PromptStyle.Device = PromptDevice.Pad;
		try
		{
			var rec = new Rec();
			PromptText.Draw(rec, "A: OK   B: BACK", 0f, 100f, 20f, 255, 255, 255, 255, 0f, false);
			Check(rec.Calls[0].EndsWith("/32") && rec.Calls.Where(c => c[0] == 'T').All(c => c.EndsWith("/30")), "sizes: a hint of size 20 draws 32 px pictures and 30 px text: " + string.Join(" ", rec.Calls));
			// centred on the same line: the picture's top is above the asked top by half what the line grew
			Check(rec.Calls[0].Contains(",94") || rec.Calls[0].Contains(",93"), "sizes: the line grows both ways from its centre (the picture's top is above y): " + rec.Calls[0]);
			// the keyboard's line has no controller picture, only keys, and is bigger too
			PromptStyle.Device = PromptDevice.Keyboard;
			var kb = new Rec();
			PromptText.Draw(kb, "ENTER: OK   ESC: BACK", 0f, 100f, 20f, 255, 255, 255, 255, 0f, false);
			Check(kb.Calls.Count(c => c[0] == 'I') == 2 && kb.Calls.Any(c => c.StartsWith("I(32,2) 2x2")) && kb.Calls.Any(c => c.StartsWith("I(17,0)")), "sizes: a keyboard line draws Enter and Esc: " + string.Join(" ", kb.Calls));
			// it fits: a maximum width shrinks the whole line, text and pictures
			PromptStyle.Device = PromptDevice.Pad;
			float natural = PromptText.Width(new Rec(), "UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   A: OK   B: BACK", 20f);
			var fit = new Rec();
			PromptText.Draw(fit, "UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   A: OK   B: BACK", 0f, 0f, 20f, 255, 255, 255, 255, 0f, false, maxWidth: natural * 0.6f);
			float right = 0f;
			foreach (string c in fit.Calls)
			{
				int at = c.IndexOf('@');
				float x = float.Parse(c.Substring(at + 1, c.IndexOf(',', at) - at - 1), System.Globalization.CultureInfo.InvariantCulture);
				float size = float.Parse(c.Substring(c.LastIndexOf('/') + 1), System.Globalization.CultureInfo.InvariantCulture);
				right = Math.Max(right, x + (c[0] == 'I' ? size * 1f : (c.Substring(2, c.IndexOf(']') - 2).Length * size * 0.5f)));
			}
			Check(right <= natural * 0.6f * 1.02f && fit.Calls.Count > 0, $"sizes: a line wider than its room shrinks to fit ({right:0.#} of {natural * 0.6f:0.#})");
			Check(natural > 0f, "sizes: the natural width is counted with the pictures");
			// a line with no control stays exactly as asked
			var plain = new Rec();
			PromptText.Draw(plain, "READY TO FIGHT", 0f, 0f, 20f, 255, 255, 255, 255, 0f, false);
			Check(plain.Calls.Count == 1 && plain.Calls[0].EndsWith("/20"), "sizes: a line with no control is not boosted");
			// a hand's own context: P2's DualSense speaks for itself while the screen speaks for the keyboard
			PromptStyle.Device = PromptDevice.Keyboard;
			var ctx = new PromptContext(PromptFamily.PlayStation, PromptDevice.Pad);
			var own = new Rec();
			PromptText.Draw(own, "B: OK", 0f, 0f, 20f, 255, 255, 255, 255, 0f, false, 0f, ctx);
			Check(own.Calls[0].StartsWith("I(19,16) + (20,16)"), "context: a port's own family and device win over the screen's (a PlayStation pad's circle): " + own.Calls[0]);
			var global = new Rec();
			PromptText.Draw(global, "B: OK", 0f, 0f, 20f, 255, 255, 255, 255, 0f, false);
			Check(global.Calls.Count == 1 && global.Calls[0].StartsWith("T[B: OK]"), "context: the screen's keyboard does not know the pad's B: text");
		}
		finally
		{
			PromptStyle.Family = PromptFamily.None;
			PromptStyle.Device = PromptDevice.Both;
		}
	}

	static int Main()
	{
		Maps();
		Lines();
		Devices();
		Sizes();
		Console.WriteLine($"MENU AB TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}
}
