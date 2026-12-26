// SPDX-License-Identifier: GPL-3.0-or-later
using System.Security.Cryptography;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Prompts;

// Button icons: Kenney's "Input Prompts Pixel" (CC0) tilemap, embedded in the mod, and the code that puts a control's picture in a hint line.
// Suite buttonicons-new (run_private.py): the tile map (every tile it names is on the real tilemap and shows what it should: the colours of the
// letters, the PlayStation symbols, the GameCube A, B and Z), the family a controller is, the tokenizer over the hint lines as they are written, the
// layout and the fallbacks (no family, no picture for a control, a surface that cannot draw, a line with no control).
//   args: [0] tilemap_packed.png (the embedded one). Without it (the mutation controls) only the logic checks run.
// The controls tilemap-*, family-*, token-*, layout-* put one rule of PromptText.cs back and must make this exit 1.
static class ButtonIconTests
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

	// ------------------------------------------------------------------ a surface that records what it is asked to draw

	sealed class Rec : IPromptSurface
	{
		public bool Icons = true, Refuse;
		public readonly List<string> Calls = new();
		public bool CanDrawIcons => Icons;
		public float TextWidth(string s, float size) => s.Length * size * 0.5f;   // every character is half a size wide, spaces and bars included
		public void Text(string s, float x, float y, float size, int r, int g, int b, int a, bool outline) => Calls.Add($"T[{s}]@{x:0.##},{y:0.##}/{size:0.##}/{a}{(outline ? "o" : "")}");
		public bool Icon(PromptIcon icon, float x, float y, float height, int alpha)
		{
			Calls.Add($"I{icon}@{x:0.##},{y:0.##}/{height:0.##}/{alpha}");
			return !Refuse;
		}
	}

	static string Keys(string text)
	{
		var b = new System.Text.StringBuilder();
		foreach (PromptPart p in PromptTokenizer.Parse(text))
			b.Append(p.IsKey ? "<" + p.Key + ">" : "|");
		return b.ToString();
	}

	static string Keys(List<PromptPart> parts)
	{
		if (parts == null)
			return "(plain)";
		var b = new System.Text.StringBuilder();
		foreach (PromptPart p in parts)
			b.Append(p.IsKey ? "<" + p.Key + ">" : "|");
		return b.ToString();
	}

	// ------------------------------------------------------------------ the tilemap

	static byte[] _px;
	static int _w, _h;

	static int Opaque(int col, int row, int cols = 1, int rows = 1)
	{
		int n = 0;
		for (int y = row * 16; y < (row + rows) * 16; y++)
			for (int x = col * 16; x < (col + cols) * 16; x++)
				if (_px[(y * _w + x) * 4 + 3] > 0)
					n++;
		return n;
	}

	// How many opaque pixels of the tile are mostly this colour (a coarse test: "the A is green", "the cross is blue").
	static int Mostly(int col, int row, Func<int, int, int, bool> test)
	{
		int n = 0;
		for (int y = row * 16; y < (row + 1) * 16; y++)
			for (int x = col * 16; x < (col + 1) * 16; x++)
			{
				int o = (y * _w + x) * 4;
				if (_px[o + 3] > 0 && test(_px[o], _px[o + 1], _px[o + 2]))
					n++;
			}
		return n;
	}

	static readonly Func<int, int, int, bool> Green = (r, g, b) => g > r + 25 && g > b + 60;
	static readonly Func<int, int, int, bool> Red = (r, g, b) => r > g + 60 && r > b + 40;
	static readonly Func<int, int, int, bool> Blue = (r, g, b) => b > r + 40 && b >= g - 10;
	static readonly Func<int, int, int, bool> Pink = (r, g, b) => r > 200 && b > 160 && g < r - 60 && g < b - 40;
	static readonly Func<int, int, int, bool> Purple = (r, g, b) => b > g + 40 && r > g + 20;
	static readonly Func<int, int, int, bool> Yellow = (r, g, b) => r > 200 && g > 130 && b < 100;

	static void Tilemap(string path)
	{
		if (path == null || !File.Exists(path))
		{
			Console.WriteLine("-- no tilemap argument: the tile checks are skipped");
			return;
		}
		byte[] file = File.ReadAllBytes(path);
		Check(Convert.ToHexString(SHA256.HashData(file)).Equals("4CE983EFC4A4D9DE9C3588DDF920451152111874BB6316D6DEB3E399E5B25A1D", StringComparison.OrdinalIgnoreCase),
			"the embedded tilemap is the one Kenney published (tilemap_packed.png of Input Prompts Pixel 1.0, CC0)");
		Check(CssPng.TryDecode(file, out _w, out _h, out _px, out string why), "the tilemap decodes: " + why);
		if (_px == null)
			return;
		int partly = 0, dirty = 0;
		for (int i = 0; i + 3 < _px.Length; i += 4)
		{
			if (_px[i + 3] != 0 && _px[i + 3] != 255)
				partly++;
			if (_px[i + 3] == 0 && (_px[i] | _px[i + 1] | _px[i + 2]) != 0)
				dirty++;
		}
		Check(partly == 0 && dirty == 0, $"the tilemap's alpha is only 0 or 255 and its transparent texels are black, so an overlay composes the same premultiplied or not ({partly} partly transparent, {dirty} coloured transparent)");
		Check(_w == PromptAtlas.Width && _h == PromptAtlas.Height && PromptAtlas.Columns == 34 && PromptAtlas.Rows == 24 && PromptAtlas.TilePx == 16, $"544 x 384, 34 x 24 tiles of 16 px ({_w}x{_h})");

		int pairs = 0;
		foreach (var (family, key, icon) in PromptAtlas.All())
		{
			pairs++;
			string name = $"{family}/{key} {icon}";
			bool inside = icon.Col + icon.Cols <= PromptAtlas.Columns && icon.Row + icon.Rows <= PromptAtlas.Rows
				&& (!icon.HasOverlay || icon.OverCol < PromptAtlas.Columns && icon.OverRow < PromptAtlas.Rows);
			Check(inside, name + " is inside the 34 x 24 grid");
			if (!inside)
				continue;
			Check(Opaque(icon.Col, icon.Row, icon.Cols, icon.Rows) >= 20 * icon.Cols * icon.Rows / 2, name + " shows something (not a blank tile)");
			if (icon.HasOverlay)
				Check(Opaque(icon.OverCol, icon.OverRow) >= 6, name + "'s second half shows something");
		}
		Check(pairs == 65, $"the table names 65 pictures (10 on each of Xbox, PlayStation and Switch, 8 on GameCube, 27 shared: the D-pad, the sticks, 7 keys and, menu-ab, 4 arrows, X, Z, Space, Backspace and 3 mouse): {pairs}");

		// what they show: the coloured letters of the Xbox pad, the PlayStation symbols, the GameCube A, B and Z
		PromptIcon Get(PromptFamily f, PromptKey k) => PromptAtlas.TryGet(f, k, out PromptIcon i) ? i : default;
		Check(Mostly(Get(PromptFamily.Xbox, PromptKey.PadA).Col, Get(PromptFamily.Xbox, PromptKey.PadA).Row, Green) > 40, "Xbox A is green");
		Check(Mostly(Get(PromptFamily.Xbox, PromptKey.PadB).Col, Get(PromptFamily.Xbox, PromptKey.PadB).Row, Red) > 40, "Xbox B is red");
		Check(Mostly(Get(PromptFamily.Xbox, PromptKey.PadX).Col, Get(PromptFamily.Xbox, PromptKey.PadX).Row, Blue) > 40, "Xbox X is blue");
		Check(Mostly(Get(PromptFamily.Xbox, PromptKey.PadY).Col, Get(PromptFamily.Xbox, PromptKey.PadY).Row, Yellow) > 40, "Xbox Y is yellow");
		PromptIcon cross = Get(PromptFamily.PlayStation, PromptKey.PadA), circle = Get(PromptFamily.PlayStation, PromptKey.PadB);
		PromptIcon square = Get(PromptFamily.PlayStation, PromptKey.PadX), triangle = Get(PromptFamily.PlayStation, PromptKey.PadY);
		Check(cross.HasOverlay && Mostly(cross.Col, cross.Row, Blue) >= 4 && Mostly(cross.OverCol, cross.OverRow, Blue) >= 4, "PlayStation: the bottom button (Xbox A) is the blue cross, in two tiles");
		Check(circle.HasOverlay && Mostly(circle.Col, circle.Row, Red) >= 4 && Mostly(circle.OverCol, circle.OverRow, Red) >= 4, "PlayStation: the right button (Xbox B) is the red circle");
		Check(square.HasOverlay && Mostly(square.Col, square.Row, Pink) >= 4 && Mostly(square.OverCol, square.OverRow, Pink) >= 4, "PlayStation: the left button (Xbox X) is the pink square");
		Check(triangle.HasOverlay && Mostly(triangle.Col, triangle.Row, Green) >= 4 && Mostly(triangle.OverCol, triangle.OverRow, Green) >= 4, "PlayStation: the top button (Xbox Y) is the green triangle");
		PromptIcon gcA = Get(PromptFamily.GameCube, PromptKey.PadA), gcB = Get(PromptFamily.GameCube, PromptKey.PadX), gcZ = Get(PromptFamily.GameCube, PromptKey.PadRB);
		Check(Mostly(gcA.Col, gcA.Row, Green) > 40, "GameCube: Xbox A is the green A");
		Check(Mostly(gcB.Col, gcB.Row, Red) > 40, "GameCube: Xbox X is the red B");
		Check(Mostly(gcZ.Col, gcZ.Row, Purple) > 40, "GameCube: RB is the purple Z");
		// the Switch's letters are white buttons, not coloured ones: no green, red or blue in them
		foreach (PromptKey k in new[] { PromptKey.PadA, PromptKey.PadB, PromptKey.PadX, PromptKey.PadY })
		{
			PromptIcon s = Get(PromptFamily.Switch, k);
			Check(Mostly(s.Col, s.Row, Green) + Mostly(s.Col, s.Row, Red) + Mostly(s.Col, s.Row, Blue) < 6, $"Switch {k} is a plain white button");
		}
		// the D-pad pictures light a direction (blue), the keys do not
		PromptIcon up = Get(PromptFamily.None, PromptKey.DpadUp), all = Get(PromptFamily.None, PromptKey.DpadAll);
		Check(Mostly(up.Col, up.Row, Blue) > 6 && Mostly(all.Col, all.Row, Blue) > Mostly(up.Col, up.Row, Blue), "the D-pad pictures light their direction (all four lights more than one)");
	}

	// ------------------------------------------------------------------ the map

	static void Map()
	{
		var seen = new Dictionary<(PromptFamily, PromptIcon), PromptKey>();
		foreach (var (family, key, icon) in PromptAtlas.All())
		{
			// one picture for one control inside a family (GameCube's Z is the picture of RB and of Z on purpose)
			if (seen.TryGetValue((family, icon), out PromptKey other) && !(family == PromptFamily.GameCube && (key == PromptKey.PadZ || key == PromptKey.PadRB) && (other == PromptKey.PadZ || other == PromptKey.PadRB)))
				Check(false, $"{family}: {key} and {other} have the same picture {icon}");
			seen[(family, icon)] = key;
		}
		foreach (PromptFamily f in new[] { PromptFamily.Xbox, PromptFamily.PlayStation, PromptFamily.Switch })
			foreach (PromptKey k in new[] { PromptKey.PadA, PromptKey.PadB, PromptKey.PadX, PromptKey.PadY, PromptKey.PadLB, PromptKey.PadRB, PromptKey.PadLT, PromptKey.PadRT, PromptKey.PadStart, PromptKey.PadBack })
				Check(PromptAtlas.TryGet(f, k, out _), $"{f} has a picture for {k}");
		Check(PromptAtlas.TryGet(PromptFamily.GameCube, PromptKey.PadA, out _) && PromptAtlas.TryGet(PromptFamily.GameCube, PromptKey.PadLT, out _) && PromptAtlas.TryGet(PromptFamily.GameCube, PromptKey.PadZ, out _),
			"GameCube has A, L and Z");
		Check(!PromptAtlas.TryGet(PromptFamily.GameCube, PromptKey.PadLB, out _) && !PromptAtlas.TryGet(PromptFamily.GameCube, PromptKey.PadStart, out _), "GameCube has no LB and no Start picture: their text stays");
		Check(!PromptAtlas.TryGet(PromptFamily.Xbox, PromptKey.PadZ, out _) && !PromptAtlas.TryGet(PromptFamily.Switch, PromptKey.PadZ, out _), "Z has a picture only on a GameCube pad");
		// the shared ones are there for every family, and also with no family
		foreach (PromptKey k in new[] { PromptKey.DpadUp, PromptKey.DpadDown, PromptKey.DpadLeft, PromptKey.DpadRight, PromptKey.DpadVertical, PromptKey.DpadHorizontal, PromptKey.DpadAll, PromptKey.StickLeft, PromptKey.StickRight,
			PromptKey.KeyEnter, PromptKey.KeyEsc, PromptKey.KeyQ, PromptKey.KeyE, PromptKey.KeyG, PromptKey.KeyV, PromptKey.KeyF })
			Check(PromptAtlas.TryGet(PromptFamily.Xbox, k, out PromptIcon a) && PromptAtlas.TryGet(PromptFamily.PlayStation, k, out PromptIcon b) && a.Equals(b), $"{k} is the same picture on every pad");
		// the face buttons are named by position: the cross is where Xbox A is, the Switch's printed A is where Xbox B is
		Check(PromptAtlas.TryGet(PromptFamily.PlayStation, PromptKey.PadA, out PromptIcon cross) && cross.Col == 23 && cross.OverCol == 24, "PlayStation: Xbox A (bottom) is the cross");
		Check(PromptAtlas.TryGet(PromptFamily.Switch, PromptKey.PadB, out PromptIcon swA) && swA.Col == 13 && swA.Row == 0, "Switch: Xbox B (right) is the printed A");
		Check(PromptAtlas.TryGet(PromptFamily.Switch, PromptKey.PadA, out PromptIcon swB) && swB.Col == 14 && swB.Row == 0, "Switch: Xbox A (bottom) is the printed B");
		Check(PromptAtlas.TryGet(PromptFamily.GameCube, PromptKey.PadX, out PromptIcon gcB) && gcB.Col == 1 && gcB.Row == 18, "GameCube: Xbox X is B (the mod's GameCube layout, by position)");
		Check(!PromptAtlas.TryGet(PromptFamily.None, PromptKey.PadA, out _), "with no family a face button has no picture");
		Check(PromptAtlas.TryGet(PromptFamily.None, PromptKey.KeyEnter, out PromptIcon enter) && enter.Cols == 2 && enter.Rows == 2 && Math.Abs(enter.Aspect - 1f) < 0.001f, "Enter is a 2 x 2 block");
	}

	// ------------------------------------------------------------------ the family

	static void Family()
	{
		Check(PromptFamilies.Classify("Xbox Wireless Controller") == PromptFamily.Xbox && PromptFamilies.Classify("Xbox 360 Controller") == PromptFamily.Xbox, "family: Xbox names");
		Check(PromptFamilies.Classify("PS4 Controller") == PromptFamily.PlayStation && PromptFamilies.Classify("PS5 Controller") == PromptFamily.PlayStation
			&& PromptFamilies.Classify("DualSense Wireless Controller") == PromptFamily.PlayStation && PromptFamilies.Classify("Wireless Controller") == PromptFamily.PlayStation
			&& PromptFamilies.Classify("Sony Interactive Entertainment DualShock 4") == PromptFamily.PlayStation && PromptFamilies.Classify("PS3 Controller") == PromptFamily.PlayStation, "family: PlayStation names");
		Check(PromptFamilies.Classify("Nintendo Switch Pro Controller") == PromptFamily.Switch && PromptFamilies.Classify("Pro Controller") == PromptFamily.Switch
			&& PromptFamilies.Classify("Joy-Con (L)") == PromptFamily.Switch, "family: Switch names");
		Check(PromptFamilies.Classify("Mayflash GameCube Controller Adapter") == PromptFamily.GameCube && PromptFamilies.Classify("Nintendo GameCube Controller") == PromptFamily.GameCube,
			"family: a GameCube pad is not a Switch pad, though Nintendo made both");
		// SDL's GUID, as FNA gives it (vendor and product are little-endian pairs): Sony, Nintendo, the GameCube adapter, Microsoft
		Check(PromptFamilies.TryVendorProduct("030000004c050000cc09000000006800", out int vendor, out int product) && vendor == 0x054C && product == 0x09CC, "family: the vendor and product of a DualShock 4's GUID");
		Check(PromptFamilies.Classify("030000004c050000cc09000000006800") == PromptFamily.PlayStation && PromptFamilies.Classify("030000004c050000e60c000000006800") == PromptFamily.PlayStation, "family: a Sony GUID is PlayStation");
		Check(PromptFamilies.Classify("030000007e0500000920000000000000") == PromptFamily.Switch && PromptFamilies.Classify("030000007e0500000620000000000000") == PromptFamily.Switch, "family: a Nintendo GUID is Switch");
		Check(PromptFamilies.Classify("030000007e0500003703000000000000") == PromptFamily.GameCube, "family: Nintendo's GameCube adapter is GameCube");
		Check(PromptFamilies.Classify("030000005e040000ea02000000007801") == PromptFamily.Xbox && PromptFamilies.Classify("030000000d0f00009600000000000000") == PromptFamily.Xbox, "family: a Microsoft or an unknown vendor is Xbox");
		// O16-H1: what the installed FNA (23.10) really gives is 8 digits, vendor and product little-endian, or "xinput"
		foreach (var (guid, family) in new[]
		{
			("4c05e60c", PromptFamily.PlayStation), ("4c05cc09", PromptFamily.PlayStation), ("7e050920", PromptFamily.Switch),
			("7e053703", PromptFamily.GameCube), ("5e04ea02", PromptFamily.Xbox), ("xinput", PromptFamily.Xbox), ("", PromptFamily.Xbox),
		})
			Check(PromptFamilies.Choose(ButtonIconChoice.Auto, true, false, guid) == family, $"family: FNA's GUID \"{guid}\" is {family}");
		Check(!PromptFamilies.TryVendorProduct("030000004c05", out _, out _) && !PromptFamilies.TryVendorProduct("zz0000004c050000cc09000000006800", out _, out _) && !PromptFamilies.TryVendorProduct(null, out _, out _), "family: a short, non-hex or missing GUID is no GUID");
		Check(PromptFamilies.Choose(ButtonIconChoice.Auto, true, false, "030000004c050000cc09000000006800") == PromptFamily.PlayStation && PromptFamilies.Choose(ButtonIconChoice.Auto, true, true, "030000004c050000cc09000000006800") == PromptFamily.Xbox,
			"family: Auto reads the GUID on the FNA route and ignores it on the XInput one");
		Check(PromptFamilies.Classify(null) == PromptFamily.Xbox && PromptFamilies.Classify("") == PromptFamily.Xbox && PromptFamilies.Classify("Generic USB Joystick") == PromptFamily.Xbox,
			"family: an unknown name is Xbox (the hints' letters)");
		Check(PromptFamilies.Choose(ButtonIconChoice.Off, true, false, "PS4 Controller") == PromptFamily.None, "family: Off draws no picture");
		Check(PromptFamilies.Choose(ButtonIconChoice.Switch, true, true, "Xbox") == PromptFamily.Switch && PromptFamilies.Choose(ButtonIconChoice.PlayStation, false, false, null) == PromptFamily.PlayStation
			&& PromptFamilies.Choose(ButtonIconChoice.GameCube, true, false, "PS4") == PromptFamily.GameCube && PromptFamilies.Choose(ButtonIconChoice.Xbox, true, false, "PS4") == PromptFamily.Xbox, "family: a pick by hand wins over the controller");
		Check(PromptFamilies.Choose(ButtonIconChoice.Auto, false, false, null) == PromptFamily.Xbox, "family: Auto with no controller is Xbox");
		Check(PromptFamilies.Choose(ButtonIconChoice.Auto, true, true, "PS5 Controller") == PromptFamily.Xbox, "family: Auto on the XInput route is Xbox (a DualSense behind Steam Input answers as one)");
		Check(PromptFamilies.Choose(ButtonIconChoice.Auto, true, false, "PS5 Controller") == PromptFamily.PlayStation && PromptFamilies.Choose(ButtonIconChoice.Auto, true, false, "Nintendo Switch Pro Controller") == PromptFamily.Switch
			&& PromptFamilies.Choose(ButtonIconChoice.Auto, true, false, null) == PromptFamily.Xbox, "family: Auto on the FNA route reads the name");
		Check((int)ButtonIconChoice.Auto == 0 && (int)ButtonIconChoice.Xbox == 1 && (int)ButtonIconChoice.PlayStation == 2 && (int)ButtonIconChoice.Switch == 3 && (int)ButtonIconChoice.GameCube == 4 && (int)ButtonIconChoice.Off == 5,
			"family: the numbers are the save (Auto 0 ... Off 5)");
		Check(PromptStyle.Family == PromptFamily.None && !PromptStyle.Active, "the style starts as text only");
		// the mod's reader of the option and the controller is asked when a prompt is about to be drawn, at most twice a second
		int asked = 0;
		PromptStyle.Refresh = () => asked++;
		PromptStyle.Touch();
		PromptStyle.Touch();
		PromptStyle.Touch();
		Check(asked == 1, "style: three prompts drawn at once ask for the family once (" + asked + ")");
		System.Threading.Thread.Sleep(560);
		PromptStyle.Touch();
		Check(asked == 2, "style: half a second later it asks again (" + asked + ")");
		PromptStyle.Refresh = null;
		PromptStyle.Touch();
		Check(asked == 2, "style: with no reader nothing is asked");
	}

	// O16-H1: the family by the controller's identity, what the game asks first (FNA's 8 digit id is what PadIdentity reads)
	static void Devices()
	{
		foreach (var (guid, family) in new[]
		{
			("4c05e60c", PromptFamily.PlayStation), ("4c05cc09", PromptFamily.PlayStation), ("7e050920", PromptFamily.Switch), ("7e053703", PromptFamily.GameCube),
			("79004318", PromptFamily.GameCube), ("79004418", PromptFamily.GameCube), ("0d0fc100", PromptFamily.Switch), ("d62011a7", PromptFamily.GameCube),
			("d62013a7", PromptFamily.Switch), ("5e04ea02", PromptFamily.Xbox), ("xinput", PromptFamily.Xbox), ("", PromptFamily.Xbox), ("de28ff11", PromptFamily.Xbox),
		})
		{
			PadIdentity id = PadIdentity.FromFnaGuid(guid);
			Check(PromptDeviceFamilies.Choose(ButtonIconChoice.Auto, true, false, id, guid) == family, $"device: \"{guid}\" is {family}");
			Check(PromptDeviceFamilies.Choose(ButtonIconChoice.Auto, true, true, id, guid) == PromptFamily.Xbox, $"device: \"{guid}\" on the XInput route is Xbox");
			Check(PromptDeviceFamilies.Choose(ButtonIconChoice.Xbox, true, false, id, guid) == PromptFamily.Xbox
				&& PromptDeviceFamilies.Choose(ButtonIconChoice.PlayStation, true, false, id, guid) == PromptFamily.PlayStation
				&& PromptDeviceFamilies.Choose(ButtonIconChoice.Off, true, false, id, guid) == PromptFamily.None, $"device: a pick by hand wins over \"{guid}\"");
		}
		Check(PromptDeviceFamilies.Choose(ButtonIconChoice.Auto, false, false, PadIdentity.FromFnaGuid("4c05e60c"), "4c05e60c") == PromptFamily.Xbox, "device: no controller is Xbox");
		Check(PromptDeviceFamilies.Of(PadIdentity.Unknown(), "4c05e60c") == PromptFamily.PlayStation, "device: an unknown identity is read by its id");
	}

	// ------------------------------------------------------------------ the tokenizer

	static void Tokens()
	{
		// the lines the mod writes, as MenuButtonHints and the painters write them
		Check(Keys("A: PICK   X / Y (Q / E): COLOR   B: BACK   START: FIGHT   Using Nintendo layout") == "<PadA>|<PadX>|<PadY>|<KeyQ>|<KeyE>|<PadB>|<PadStart>|", "token: the character select line");
		Check(Keys("UP / DOWN: CHOOSE   LEFT / RIGHT: CHANGE   A / ENTER: OK   B / ESC: BACK   Using Xbox layout") == "<DpadVertical>|<DpadHorizontal>|<PadA>|<KeyEnter>|<PadB>|<KeyEsc>|", "token: the mode menu line (UP / DOWN and LEFT / RIGHT are one picture each)");
		Check(Keys("A / ENTER: OK   B / ESC: NO   G / -   Using Nintendo layout") == "<PadA>|<KeyEnter>|<PadB>|<KeyEsc>|<KeyG>|<PadBack>|", "token: the anchor question, and its keys-only ending");
		Check(Keys("A / ENTER: OK   B / ESC: NO   G / BACK   Using Xbox layout") == "<PadA>|<KeyEnter>|<PadB>|<KeyEsc>|<KeyG>|<PadBack>|", "token: the anchor question with BACK");
		Check(Keys("UP / DOWN: CHOOSE   A / ENTER: OK   B: BACK   - / G / ESC: CLOSE") == "<DpadVertical>|<PadA>|<KeyEnter>|<PadB>|<PadBack>|<KeyG>|<KeyEsc>|", "token: the pause menu line");
		Check(Keys("A: OK   X: STAGE / TERRAIN   XBOX X / V: DAY / NIGHT   LT / RT: ZOOM   R-Stick: Zoom   D-Pad: 1 tile   B: BACK") == "<PadA>|<PadX>|<PadX>|<KeyV>|<PadLT>|<PadRT>|<StickRight>|<DpadAll>|<PadB>|", "token: the stage line");
		Check(Keys("A: OK   XBOX Y: BACK") == "<PadA>|<PadY>|", "token: the spare back");
		Check(Keys("A / B: PAGE     START: READY   Using Nintendo layout") == "<PadA>|<PadB>|<PadStart>|", "token: the results line (five spaces)");
		Check(Keys("PRESS START") == "|<PadStart>", "token: the ready line");
		Check(Keys("PRESS A") == "|<PadA>", "token: the ready line on a layout where a face is Start");
		Check(Keys("HOLD LB / RB: JOIN AS P2") == "|<PadLB>|<PadRB>|", "token: hold to join");
		Check(Keys("HOLD Z: JOIN AS P3") == "|<PadZ>|", "token: hold Z");
		Check(Keys("STICK: SLIDE  A: LET GO  B: LOWER") == "<StickLeft>|<PadA>|<PadB>|", "token: the CPU slider tooltip");
		Check(Keys("DRAG  B: LOWER") == "|<PadB>|", "token: the mouse tooltip keeps DRAG as text");
		Check(Keys("A: NOTCH OR GRAB  B: LOWER") == "<PadA>|<PadB>|", "token: the notch tooltip");
		Check(Keys("X / Y: COLOR") == "<PadX>|<PadY>|", "token: the colour tooltip");
		Check(Keys("LB < Terraria") == "<PadLB>|" && Keys("Thorium > RB") == "|<PadRB>" && Keys("Q < Terraria") == "<KeyQ>|" && Keys("Thorium > E") == "|<KeyE>", "token: the boss tabs");
		Check(Keys("Super Mario. B: choose song. A: sources.") == "|<PadB>|<PadA>|", "token: the song description (after a sentence's period)");
		Check(Keys("Random: any Melee song of your disc; when one ends, another follows. A: on / off.") == "|<PadA>|", "token: Random: is not a control");
		Check(Keys("King Slime: ON. A: toggle.") == "|<PadA>|", "token: a boss's name is not a control");
		Check(Keys("LEFT / RIGHT: another section. Mod bosses go from the lowest to the highest life.") == "<DpadHorizontal>|", "token: the sections line");
		// what is NOT a control
		foreach (string plain in new[]
		{
			"Are you sure you want to go back to main menu?", "READY TO FIGHT", "A bad day", "Boss X: ON", "ENTERED THE ESCAPE", "TEAM BATTLE", "Using Nintendo layout", "P1 Auto Aim: ON",
			"PAGE", "X", "A", "Terraria: Games", "Smash: Series / Source", "STAGE / TERRAIN", "A.", "THE A: LIST", "BACK", "Q", "ZOOM: LT",
		})
			Check(Keys(plain).IndexOf('<') < 0, $"token: \"{plain}\" has no control");
		// the text is never touched
		foreach (string line in new[]
		{
			"A: PICK   X / Y (Q / E): COLOR   B: BACK   START: FIGHT   Using Nintendo layout", "- / G / ESC: CLOSE", "PRESS START", "HOLD LB / RB: JOIN AS P2", "Thorium > RB", "LB < Terraria", "UP / DOWN: CHOOSE",
			"King Slime: ON. A: toggle.", "plain words", "", "A / ENTER: OK   B / ESC: NO   G / -", "XBOX X / V: DAY / NIGHT", "R-Stick: Zoom   D-Pad: 1 tile",
		})
			Check(PromptTokenizer.Join(PromptTokenizer.Parse(line)) == line, $"token: \"{line}\" reads back as itself");
		Check(Keys("A/B: x") == "" || Keys("A/B: x").IndexOf('<') < 0, "token: the separator is \" / \" with its spaces");
		Check(PromptTokenizer.Parse("").Count == 0 && PromptTokenizer.Parse(null).Count == 0, "token: nothing in, nothing out");
	}

	// ------------------------------------------------------------------ resolve, layout, draw

	static void Layout()
	{
		string line = "A: PICK   B: BACK";
		Check(Keys(PromptText.Resolve(line, PromptFamily.None)) == "(plain)", "layout: with no family nothing is resolved");
		Check(Keys(PromptText.Resolve(line, PromptFamily.Xbox)) == "<PadA>|<PadB>|", "layout: the Xbox family gets both pictures");
		Check(Keys(PromptText.Resolve("LB: x   START: y", PromptFamily.GameCube)) == "(plain)", "layout: a line whose controls the family has no picture for stays plain text");
		Check(Keys(PromptText.Resolve("LB: x   A: y   START: z", PromptFamily.GameCube)) == "|<PadA>|", "layout: the controls with no picture stay text, the others get theirs");
		Check(Keys(PromptText.Resolve("no controls here", PromptFamily.Xbox)) == "(plain)", "layout: a line with no control is plain");

		// no picture to draw: exactly the one call the canvas always got
		var plain = new Rec { Icons = false };
		PromptText.Draw(plain, line, 100f, 50f, 20f, 190, 196, 220, 210, 0.5f, true);
		Check(plain.Calls.Count == 1 && plain.Calls[0] == $"T[{line}]@{100f - line.Length * 10f * 0.5f:0.##},50/20/210o", "draw: a surface that cannot draw pictures gets one Text call, aligned as before: " + string.Join(" ", plain.Calls));
		PromptStyle.Family = PromptFamily.None;
		var rec = new Rec();
		PromptText.Draw(rec, line, 0f, 0f, 20f, 255, 255, 255, 255, 0f, false);
		Check(rec.Calls.Count == 1 && rec.Calls[0].StartsWith("T[A: PICK   B: BACK]"), "draw: with no family the line is one Text call");
		Check(Math.Abs(PromptText.Width(rec, line, 20f) - line.Length * 10f) < 0.01f, "draw: the width with no family is the text's");

		PromptStyle.Family = PromptFamily.Xbox;
		try
		{
			rec = new Rec();
			PromptText.Draw(rec, line, 10f, 5f, 20f, 255, 255, 255, 200, 0f, false);
			// size 20 is boosted to 30 (menu-ab): the picture is 32 px (two tiles, double the first version's 16), centred on the line (the line grows both ways: its top is y - 5),
			// the gap 4.8; the parts are [A] [": PICK   "] [B] [": BACK"]
			Check(rec.Calls.Count == 4 && rec.Calls[0].StartsWith("I(4,0)@10,-1/32/200") && rec.Calls[2].StartsWith("I(5,0)@"), "draw: a picture, its text, a picture, its text, in order: " + string.Join(" ", rec.Calls));
			Check(rec.Calls[1].StartsWith("T[: PICK   ]@46.8,0/30/200") && rec.Calls[3].StartsWith("T[: BACK]@"), "draw: the text starts after the picture and its gap, with its own spaces: " + string.Join(" ", rec.Calls));
			Check(PromptText.IconHeight(14f) == 16f && PromptText.IconHeight(16f) == 16f && PromptText.IconHeight(17f) == 32f && PromptText.IconHeight(30f) == 32f && PromptText.IconHeight(31f) == 48f && PromptText.IconHeight(45f) == 48f
				&& PromptText.IconHeight(46f) == 64f && PromptText.IconHeight(1f) == 16f && PromptText.IconHeight(400f) == 96f, "draw: the picture is a whole number of tiles tall (16 up to size 16, 32 up to 30, 48 up to 45, 64 ... at most 96)");
			float w = PromptText.Width(rec, line, 20f);
			PromptText.Layout(rec, line, 20f * PromptText.Boost, PromptFamily.Xbox, out float width);
			Check(Math.Abs(w - width) < 0.001f && w > line.Length * 10f - 40f, "draw: Width is the layout's width, at the boosted size");

			// centring: the left edge moves by half the width
			var centred = new Rec();
			PromptText.Draw(centred, line, 400f, 0f, 20f, 255, 255, 255, 255, 0.5f, false);
			Check(centred.Calls[0].Contains($"@{400f - width / 2f:0.##},"), "draw: centred, the line's left edge is half its width left of x: " + centred.Calls[0]);
			var right = new Rec();
			PromptText.Draw(right, line, 400f, 0f, 20f, 255, 255, 255, 255, 1f, false);
			Check(right.Calls[0].Contains($"@{400f - width:0.##},"), "draw: right-aligned, the left edge is a whole width left of x");

			// a surface that refuses the picture at the last moment: the word is drawn where it was
			var refuse = new Rec { Refuse = true };
			PromptText.Draw(refuse, "B: BACK", 0f, 0f, 20f, 255, 255, 255, 255, 0f, false);
			Check(refuse.Calls.Count == 3 && refuse.Calls[1] == "T[B]@0,-5/30/255", "draw: a picture the surface refuses is drawn as its word: " + string.Join(" ", refuse.Calls));

			// no control in the line: one call even with a family
			var none = new Rec();
			PromptText.Draw(none, "READY TO FIGHT", 0f, 0f, 20f, 255, 255, 255, 255, 0f, false);
			Check(none.Calls.Count == 1 && none.Calls[0].StartsWith("T[READY TO FIGHT]"), "draw: a line with no control is one Text call");
			Check(PromptText.Width(none, "READY TO FIGHT", 20f) == "READY TO FIGHT".Length * 10f, "draw: and its width is the text's");

			// the keyboard keys and the D-pad draw too, and a GameCube pad's LB stays text next to its A
			var kb = new Rec();
			PromptText.Draw(kb, "UP / DOWN: CHOOSE   A / ENTER: OK", 0f, 0f, 20f, 255, 255, 255, 255, 0f, false);
			Check(kb.Calls.Count(c => c[0] == 'I') == 3 && kb.Calls[0].StartsWith("I(6,1)"), "draw: the D-pad pair and the keys draw: " + string.Join(" ", kb.Calls));
			Check(kb.Calls.Any(c => c.StartsWith("I(32,2) 2x2")), "draw: Enter is a 2 x 2 picture");
			PromptStyle.Family = PromptFamily.GameCube;
			var gc = new Rec();
			PromptText.Draw(gc, "A: OK   LB: x", 0f, 0f, 20f, 255, 255, 255, 255, 0f, false);
			Check(gc.Calls.Count == 2 && gc.Calls[1].StartsWith("T[: OK   LB: x]"), "draw: GameCube has no LB picture, its text stays in the line: " + string.Join(" ", gc.Calls));
		}
		finally
		{
			PromptStyle.Family = PromptFamily.None;
		}
	}

	static int Main(string[] args)
	{
		Map();
		Family();
		Devices();
		Tokens();
		Layout();
		Tilemap(args.Length > 0 ? args[0] : null);
		Console.WriteLine($"BUTTON ICON TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}
}
