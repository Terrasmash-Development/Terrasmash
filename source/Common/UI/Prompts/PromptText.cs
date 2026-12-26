// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.UI.Prompts
{
	/// <summary>The controller whose button pictures a prompt draws. None draws no picture at all: the text stays.</summary>
	public enum PromptFamily : byte
	{
		None,
		Xbox,
		PlayStation,
		Switch,
		GameCube,
	}

	/// <summary>
	/// General - Controls, "Button icons". The numbers are the save. Auto reads the controller in use; the other four pick a family by hand
	/// (a DualSense behind Steam Input answers as an Xbox pad, a GameCube adapter as whatever its driver says); Off keeps the plain text.
	/// </summary>
	public enum ButtonIconChoice
	{
		Auto = 0,
		Xbox = 1,
		PlayStation = 2,
		Switch = 3,
		GameCube = 4,
		Off = 5,
	}

	/// <summary>Every control a prompt can name with a picture. The text a prompt shows for it stays as the fallback.</summary>
	public enum PromptKey : byte
	{
		None,
		PadA, PadB, PadX, PadY,
		PadLB, PadRB, PadLT, PadRT,
		PadStart, PadBack, PadZ,
		DpadUp, DpadDown, DpadLeft, DpadRight, DpadVertical, DpadHorizontal, DpadAll,
		StickLeft, StickRight,
		KeyEnter, KeyEsc, KeyQ, KeyE, KeyG, KeyV, KeyF,
		KeySpace, KeyBackspace, KeyX, KeyZ, KeyUp, KeyDown, KeyLeft, KeyRight,
		MouseLeft, MouseRight, MouseWheel,
	}

	/// <summary>
	/// Which input device a prompt speaks for. The mod sets <see cref="PromptStyle.Device"/> to the device used last (menu-ab): the lines then name only that
	/// device's controls, the controller's or the keyboard and mouse's. Both is the old combined wording ("B / ENTER: OK"), what the tests and the headless hosts keep.
	/// </summary>
	public enum PromptDevice : byte
	{
		Both,
		Pad,
		Keyboard,
	}

	/// <summary>The device and the controller family one prompt is for (a Character Select hand has its own: P1's mouse, P2's DualSense).</summary>
	public readonly struct PromptContext
	{
		public readonly PromptFamily Family;
		public readonly PromptDevice Device;

		public PromptContext(PromptFamily family, PromptDevice device)
		{
			Family = family;
			Device = device;
		}
	}

	/// <summary>
	/// A picture in Kenney's "Input Prompts Pixel" tilemap (tilemap_packed.png, 34 x 24 tiles of 16 px, no gaps): a block of
	/// <see cref="Cols"/> x <see cref="Rows"/> tiles at (<see cref="Col"/>, <see cref="Row"/>), and, for the PlayStation symbols (which the pack
	/// cuts in two halves that go over the same circle), a second tile drawn over the first.
	/// </summary>
	public readonly struct PromptIcon : IEquatable<PromptIcon>
	{
		public readonly byte Col, Row, Cols, Rows, OverCol, OverRow;

		public PromptIcon(int col, int row, int cols = 1, int rows = 1, int overCol = -1, int overRow = -1)
		{
			Col = (byte)col;
			Row = (byte)row;
			Cols = (byte)cols;
			Rows = (byte)rows;
			OverCol = (byte)(overCol < 0 ? 255 : overCol);
			OverRow = (byte)(overRow < 0 ? 255 : overRow);
		}

		public bool HasOverlay => OverCol != 255;

		/// <summary>Width over height of the picture.</summary>
		public float Aspect => Cols / (float)Rows;

		public bool Equals(PromptIcon o) => Col == o.Col && Row == o.Row && Cols == o.Cols && Rows == o.Rows && OverCol == o.OverCol && OverRow == o.OverRow;

		public override bool Equals(object obj) => obj is PromptIcon o && Equals(o);

		public override int GetHashCode() => (Col << 24) ^ (Row << 16) ^ (Cols << 12) ^ (Rows << 8) ^ (OverCol << 4) ^ OverRow;

		public override string ToString() => $"({Col},{Row}){(Cols > 1 || Rows > 1 ? $" {Cols}x{Rows}" : "")}{(HasOverlay ? $" + ({OverCol},{OverRow})" : "")}";
	}

	/// <summary>
	/// Which tile of the tilemap shows each control, per family (the light variants; the pack's dark ones are the next 8 rows down on the
	/// keyboard and the next row on the pads). The face buttons are named by the PHYSICAL Xbox position, as every hint in the mod is: on a
	/// PlayStation pad the bottom button (Xbox A) is the cross, on a Switch pad it is the one printed B. A control with no tile in a family has no
	/// picture and its text stays (a GameCube pad has no LB or Start picture here; Z has one only there).
	/// </summary>
	public static class PromptAtlas
	{
		public const string AssetPath = "MeleeTerraria/Assets/UI/InputPrompts/tilemap_packed";
		public const int Columns = 34, Rows = 24, TilePx = 16, Width = Columns * TilePx, Height = Rows * TilePx;

		private static readonly Dictionary<(PromptFamily, PromptKey), PromptIcon> Table = Build();

		private static Dictionary<(PromptFamily, PromptKey), PromptIcon> Build()
		{
			var t = new Dictionary<(PromptFamily, PromptKey), PromptIcon>();
			void Add(PromptFamily f, PromptKey k, PromptIcon i) => t[(f, k)] = i;

			// Xbox One / Series: the coloured letters, the bumpers and triggers, Menu and View.
			Add(PromptFamily.Xbox, PromptKey.PadA, new PromptIcon(4, 0));
			Add(PromptFamily.Xbox, PromptKey.PadB, new PromptIcon(5, 0));
			Add(PromptFamily.Xbox, PromptKey.PadX, new PromptIcon(6, 0));
			Add(PromptFamily.Xbox, PromptKey.PadY, new PromptIcon(7, 0));
			Add(PromptFamily.Xbox, PromptKey.PadLB, new PromptIcon(9, 16));
			Add(PromptFamily.Xbox, PromptKey.PadRB, new PromptIcon(10, 16));
			Add(PromptFamily.Xbox, PromptKey.PadLT, new PromptIcon(7, 16));
			Add(PromptFamily.Xbox, PromptKey.PadRT, new PromptIcon(8, 16));
			Add(PromptFamily.Xbox, PromptKey.PadStart, new PromptIcon(5, 18));
			Add(PromptFamily.Xbox, PromptKey.PadBack, new PromptIcon(4, 18));

			// PlayStation: cross (bottom), circle (right), square (left), triangle (top). The pack cuts each symbol in two tiles that go over one circle.
			Add(PromptFamily.PlayStation, PromptKey.PadA, new PromptIcon(23, 16, overCol: 24, overRow: 16));
			Add(PromptFamily.PlayStation, PromptKey.PadB, new PromptIcon(19, 16, overCol: 20, overRow: 16));
			Add(PromptFamily.PlayStation, PromptKey.PadX, new PromptIcon(21, 16, overCol: 22, overRow: 16));
			Add(PromptFamily.PlayStation, PromptKey.PadY, new PromptIcon(17, 16, overCol: 18, overRow: 16));
			Add(PromptFamily.PlayStation, PromptKey.PadLB, new PromptIcon(25, 18));
			Add(PromptFamily.PlayStation, PromptKey.PadRB, new PromptIcon(26, 18));
			Add(PromptFamily.PlayStation, PromptKey.PadLT, new PromptIcon(21, 18));
			Add(PromptFamily.PlayStation, PromptKey.PadRT, new PromptIcon(22, 18));
			Add(PromptFamily.PlayStation, PromptKey.PadStart, new PromptIcon(19, 20));
			Add(PromptFamily.PlayStation, PromptKey.PadBack, new PromptIcon(18, 20));

			// Switch: the printed letters sit where the Xbox ones are swapped (Xbox A bottom is the printed B, Xbox B right the printed A,
			// Xbox X left the printed Y, Xbox Y top the printed X); L / R / ZL / ZR, plus and minus.
			Add(PromptFamily.Switch, PromptKey.PadA, new PromptIcon(14, 0));
			Add(PromptFamily.Switch, PromptKey.PadB, new PromptIcon(13, 0));
			Add(PromptFamily.Switch, PromptKey.PadX, new PromptIcon(16, 0));
			Add(PromptFamily.Switch, PromptKey.PadY, new PromptIcon(15, 0));
			Add(PromptFamily.Switch, PromptKey.PadLB, new PromptIcon(15, 18));
			Add(PromptFamily.Switch, PromptKey.PadRB, new PromptIcon(16, 18));
			Add(PromptFamily.Switch, PromptKey.PadLT, new PromptIcon(13, 18));
			Add(PromptFamily.Switch, PromptKey.PadRT, new PromptIcon(14, 18));
			Add(PromptFamily.Switch, PromptKey.PadStart, new PromptIcon(14, 20));
			Add(PromptFamily.Switch, PromptKey.PadBack, new PromptIcon(13, 20));

			// GameCube, by position on the pad as the mod's own GameCube layout has it: Xbox A is A, Xbox X is B, Xbox B is X, Xbox Y is Y,
			// RB is Z, LT / RT are L / R. LB and Start have no picture of theirs.
			Add(PromptFamily.GameCube, PromptKey.PadA, new PromptIcon(0, 18));
			Add(PromptFamily.GameCube, PromptKey.PadX, new PromptIcon(1, 18));
			Add(PromptFamily.GameCube, PromptKey.PadB, new PromptIcon(3, 18));
			Add(PromptFamily.GameCube, PromptKey.PadY, new PromptIcon(2, 18));
			Add(PromptFamily.GameCube, PromptKey.PadRB, new PromptIcon(0, 19));
			Add(PromptFamily.GameCube, PromptKey.PadZ, new PromptIcon(0, 19));
			Add(PromptFamily.GameCube, PromptKey.PadLT, new PromptIcon(11, 18));
			Add(PromptFamily.GameCube, PromptKey.PadRT, new PromptIcon(12, 18));

			// The same on every pad: the D-pad (a direction lit), the two sticks, and the keyboard.
			var any = PromptFamily.None;
			Add(any, PromptKey.DpadUp, new PromptIcon(1, 1));
			Add(any, PromptKey.DpadRight, new PromptIcon(2, 1));
			Add(any, PromptKey.DpadDown, new PromptIcon(3, 1));
			Add(any, PromptKey.DpadLeft, new PromptIcon(4, 1));
			Add(any, PromptKey.DpadHorizontal, new PromptIcon(5, 1));
			Add(any, PromptKey.DpadVertical, new PromptIcon(6, 1));
			Add(any, PromptKey.DpadAll, new PromptIcon(7, 1));
			Add(any, PromptKey.StickLeft, new PromptIcon(8, 12));
			Add(any, PromptKey.StickRight, new PromptIcon(8, 14));
			Add(any, PromptKey.KeyEsc, new PromptIcon(17, 0));
			Add(any, PromptKey.KeyQ, new PromptIcon(17, 2));
			Add(any, PromptKey.KeyE, new PromptIcon(19, 2));
			Add(any, PromptKey.KeyG, new PromptIcon(22, 3));
			Add(any, PromptKey.KeyF, new PromptIcon(21, 3));
			Add(any, PromptKey.KeyV, new PromptIcon(22, 4));
			Add(any, PromptKey.KeyEnter, new PromptIcon(32, 2, 2, 2));
			// menu-ab: the keys the keyboard's own prompts name (arrows, X, Z, Space, Backspace) and the mouse.
			Add(any, PromptKey.KeyUp, new PromptIcon(30, 4));
			Add(any, PromptKey.KeyRight, new PromptIcon(31, 4));
			Add(any, PromptKey.KeyDown, new PromptIcon(32, 4));
			Add(any, PromptKey.KeyLeft, new PromptIcon(33, 4));
			Add(any, PromptKey.KeyX, new PromptIcon(20, 4));
			Add(any, PromptKey.KeyZ, new PromptIcon(19, 4));
			Add(any, PromptKey.KeySpace, new PromptIcon(17, 4));
			Add(any, PromptKey.KeyBackspace, new PromptIcon(32, 1, 2, 1));
			Add(any, PromptKey.MouseLeft, new PromptIcon(9, 2));
			Add(any, PromptKey.MouseRight, new PromptIcon(10, 2));
			Add(any, PromptKey.MouseWheel, new PromptIcon(12, 2));
			return t;
		}

		/// <summary>The picture of <paramref name="key"/> for <paramref name="family"/> (the shared ones for any), or false: the text stays.</summary>
		public static bool TryGet(PromptFamily family, PromptKey key, out PromptIcon icon)
		{
			if (family != PromptFamily.None && Table.TryGetValue((family, key), out icon))
				return true;
			return Table.TryGetValue((PromptFamily.None, key), out icon);
		}

		/// <summary>Every (family, key) pair that has a picture, in a stable order (for the tests and the credits page).</summary>
		public static IEnumerable<(PromptFamily Family, PromptKey Key, PromptIcon Icon)> All()
		{
			var list = new List<(PromptFamily, PromptKey, PromptIcon)>();
			foreach (var kv in Table)
				list.Add((kv.Key.Item1, kv.Key.Item2, kv.Value));
			list.Sort((a, b) => a.Item1 != b.Item1 ? a.Item1.CompareTo(b.Item1) : a.Item2.CompareTo(b.Item2));
			return list;
		}
	}

	/// <summary>
	/// Which family a device id says it is. The game asks the controller's identity first (<c>PromptDeviceFamilies</c>); this reading of the id is the
	/// fallback: what FNA's GamePad.GetGUIDEXT gives (8 hex digits, vendor and product, or "xinput"), SDL's long GUID (32 hex digits) or a plain name
	/// (tests, other hosts).
	/// </summary>
	public static class PromptFamilies
	{
		public const int VendorSony = 0x054C, VendorNintendo = 0x057E, VendorMicrosoft = 0x045E, ProductGameCubeAdapter = 0x0337;

		/// <summary>
		/// The vendor and product of FNA's 8 digit id ("4c05cc09": little-endian 16-bit pairs at digits 0 and 4) or of an SDL joystick GUID
		/// ("030000004c050000cc09000000006800": the same pairs at digits 8 and 16).
		/// </summary>
		public static bool TryVendorProduct(string guid, out int vendor, out int product)
		{
			vendor = product = 0;
			if (guid == null || guid.Length != 8 && guid.Length != 32)
				return false;
			foreach (char c in guid)
				if (!Uri.IsHexDigit(c))
					return false;
			vendor = Pair(guid, guid.Length == 8 ? 0 : 8);
			product = Pair(guid, guid.Length == 8 ? 4 : 16);
			return true;
		}

		private static int Pair(string s, int at) => Convert.ToInt32(s.Substring(at + 2, 2) + s.Substring(at, 2), 16);

		/// <summary>The family a device id says (a GUID, or a name), or Xbox when it says nothing known (the hints' letters are the Xbox ones).</summary>
		public static PromptFamily Classify(string deviceId)
		{
			if (string.IsNullOrWhiteSpace(deviceId))
				return PromptFamily.Xbox;
			if (TryVendorProduct(deviceId.Trim(), out int vendor, out int product))
			{
				if (vendor == VendorSony)
					return PromptFamily.PlayStation;
				if (vendor == VendorNintendo)
					return product == ProductGameCubeAdapter ? PromptFamily.GameCube : PromptFamily.Switch;
				return PromptFamily.Xbox;
			}
			string n = deviceId.ToLowerInvariant();
			if (n.Contains("gamecube") || n.Contains("game cube"))
				return PromptFamily.GameCube;
			if (n.Contains("xbox") || n.Contains("xinput"))
				return PromptFamily.Xbox;
			if (n.Contains("dualsense") || n.Contains("dualshock") || n.Contains("playstation") || n.Contains("sony") || n.Contains("ps5")
			    || n.Contains("ps4") || n.Contains("ps3") || n.Contains("wireless controller"))
				return PromptFamily.PlayStation;
			if (n.Contains("switch") || n.Contains("joy-con") || n.Contains("joycon") || n.Contains("pro controller") || n.Contains("nintendo"))
				return PromptFamily.Switch;
			return PromptFamily.Xbox;
		}

		/// <summary>
		/// The family to draw. Off: none. A pick by hand: that family. Auto: the controller in use, by its id on the FNA route; the XInput route
		/// (which also carries a DualSense behind Steam Input) and no controller at all are Xbox, the letters the hints already use.
		/// </summary>
		public static PromptFamily Choose(ButtonIconChoice choice, bool padConnected, bool xinputRoute, string deviceId)
		{
			switch (choice)
			{
				case ButtonIconChoice.Off: return PromptFamily.None;
				case ButtonIconChoice.Xbox: return PromptFamily.Xbox;
				case ButtonIconChoice.PlayStation: return PromptFamily.PlayStation;
				case ButtonIconChoice.Switch: return PromptFamily.Switch;
				case ButtonIconChoice.GameCube: return PromptFamily.GameCube;
			}
			if (!padConnected || xinputRoute)
				return PromptFamily.Xbox;
			return Classify(deviceId);
		}
	}

	/// <summary>The family the prompts draw now. The mod sets it (<see cref="Refresh"/>); tests and the headless hosts leave it None (text only).</summary>
	public static class PromptStyle
	{
		/// <summary>The pictures' family; None draws no picture (the option Off, no tilemap, tests): the words stay.</summary>
		public static PromptFamily Family = PromptFamily.None;

		/// <summary>
		/// The controller family the MENUS' buttons follow (menu-ab: accept is the button printed A on it, back the one printed B). Never None: the option Off
		/// only takes the pictures away, the menus keep following the controller in use. Xbox until the mod has looked.
		/// </summary>
		public static PromptFamily PadFamily = PromptFamily.Xbox;

		/// <summary>The device used last, whose controls the prompts name. Both (the old combined wording) in the tests and the headless hosts.</summary>
		public static PromptDevice Device = PromptDevice.Both;

		public static bool Active => Family != PromptFamily.None;

		/// <summary>The mod's reader of the option and the controller (InputPrompts.Refresh). Null in tests: nothing changes the family.</summary>
		public static Action Refresh;

		/// <summary>The mod's look at the inputs (InputPrompts.Sample): every call, so the first press of the other device switches at once. Null in tests.</summary>
		public static Action Sample;

		private static long _touched = long.MinValue;
		private static int _generation;
		private static int _seen = -1;

		/// <summary>The controller in use changed: the next prompt asks for its family at once, without waiting out the half second.</summary>
		public static void Invalidate() => _generation++;

		/// <summary>
		/// Called wherever a prompt is about to be drawn or a menu reads its buttons: looks at the inputs (<see cref="Sample"/>, every time) and asks
		/// <see cref="Refresh"/> at most twice a second (a menu of the title screen ticks no mod system). <see cref="Invalidate"/> drops that wait.
		/// </summary>
		public static void Touch()
		{
			Sample?.Invoke();
			long now = Environment.TickCount64;
			if (_seen == _generation && _touched != long.MinValue && now - _touched < 500)
				return;
			_touched = now;
			_seen = _generation;
			Refresh?.Invoke();
		}
	}

	/// <summary>One piece of a prompt: plain text, or a control with the text it stands for (what stays when there is no picture).</summary>
	public readonly struct PromptPart
	{
		public readonly string Text;
		public readonly PromptKey Key;

		public PromptPart(string text, PromptKey key = PromptKey.None)
		{
			Text = text;
			Key = key;
		}

		public bool IsKey => Key != PromptKey.None;

		public override string ToString() => IsKey ? "[" + Text + ":" + Key + "]" : Text;
	}

	/// <summary>
	/// Finds the controls in the mod's hint lines, as they are written today ("A: PICK   X / Y (Q / E): COLOR   START: FIGHT", "HOLD LB / RB: JOIN
	/// AS P2", "UP / DOWN: CHOOSE", "- / G / ESC: CLOSE", "PRESS START"). The lines stay the way they are (the layout notes, the labels and the tests
	/// read them as text); a control is recognised only where a hint puts one: a group of control words joined by " / " (with an optional "(Q / E)"
	/// after it) that starts a segment (the line's start, after three spaces, after a sentence's period, after "(", after HOLD or PRESS) and is followed by a colon, a " <",
	/// or ends a segment of at least two controls (or follows HOLD / PRESS). Anything else, a boss called X in the middle of a sentence included, is left
	/// as the text it is. The text of every control is kept, so a control with no picture draws exactly as before.
	/// </summary>
	public static class PromptTokenizer
	{
		// The old combined lines ("B / ENTER: OK"): the controller's words and the keyboard's together. Letters that mean a button here (X, Z) are the pad's.
		private static readonly (string Word, PromptKey Key)[] Words =
		{
			("XBOX X", PromptKey.PadX), ("XBOX Y", PromptKey.PadY),
			("R-Stick", PromptKey.StickRight), ("D-Pad", PromptKey.DpadAll), ("STICK", PromptKey.StickLeft),
			("START", PromptKey.PadStart), ("BACK", PromptKey.PadBack), ("VIEW", PromptKey.PadBack), ("ENTER", PromptKey.KeyEnter), ("ESC", PromptKey.KeyEsc),
			("DOWN", PromptKey.DpadDown), ("LEFT", PromptKey.DpadLeft), ("RIGHT", PromptKey.DpadRight), ("UP", PromptKey.DpadUp),
			("LB", PromptKey.PadLB), ("RB", PromptKey.PadRB), ("LT", PromptKey.PadLT), ("RT", PromptKey.PadRT),
			("A", PromptKey.PadA), ("B", PromptKey.PadB), ("X", PromptKey.PadX), ("Y", PromptKey.PadY), ("Z", PromptKey.PadZ),
			("Q", PromptKey.KeyQ), ("E", PromptKey.KeyE), ("G", PromptKey.KeyG), ("V", PromptKey.KeyV), ("F", PromptKey.KeyF),
			("-", PromptKey.PadBack),
		};

		// menu-ab: the lines of one device. Pad: only the controller's words (UP / DOWN are the D-pad). Keyboard: only the keyboard's and the mouse's
		// (UP / DOWN are the arrow keys; X and Z are keys, not buttons).
		private static readonly (string Word, PromptKey Key)[] PadWords =
		{
			("XBOX X", PromptKey.PadX), ("XBOX Y", PromptKey.PadY),
			("R-Stick", PromptKey.StickRight), ("D-Pad", PromptKey.DpadAll), ("STICK", PromptKey.StickLeft),
			("START", PromptKey.PadStart), ("BACK", PromptKey.PadBack), ("VIEW", PromptKey.PadBack),
			("DOWN", PromptKey.DpadDown), ("LEFT", PromptKey.DpadLeft), ("RIGHT", PromptKey.DpadRight), ("UP", PromptKey.DpadUp),
			("LB", PromptKey.PadLB), ("RB", PromptKey.PadRB), ("LT", PromptKey.PadLT), ("RT", PromptKey.PadRT),
			("A", PromptKey.PadA), ("B", PromptKey.PadB), ("X", PromptKey.PadX), ("Y", PromptKey.PadY), ("Z", PromptKey.PadZ),
			("-", PromptKey.PadBack),
		};

		private static readonly (string Word, PromptKey Key)[] KeyboardWords =
		{
			("BACKSPACE", PromptKey.KeyBackspace), ("ENTER", PromptKey.KeyEnter), ("ESC", PromptKey.KeyEsc), ("SPACE", PromptKey.KeySpace),
			("R-CLICK", PromptKey.MouseRight), ("CLICK", PromptKey.MouseLeft), ("WHEEL", PromptKey.MouseWheel),
			("DOWN", PromptKey.KeyDown), ("LEFT", PromptKey.KeyLeft), ("RIGHT", PromptKey.KeyRight), ("UP", PromptKey.KeyUp),
			("X", PromptKey.KeyX), ("Z", PromptKey.KeyZ), ("Q", PromptKey.KeyQ), ("E", PromptKey.KeyE), ("G", PromptKey.KeyG), ("V", PromptKey.KeyV), ("F", PromptKey.KeyF),
		};

		private static (string Word, PromptKey Key)[] WordsOf(PromptDevice device)
			=> device == PromptDevice.Pad ? PadWords : device == PromptDevice.Keyboard ? KeyboardWords : Words;

		private const string Sep = " / ";

		/// <summary>The control words of the old combined lines, for the tests: every one a hint may put in a group.</summary>
		public static IEnumerable<(string Word, PromptKey Key)> Vocabulary => Words;

		/// <summary>The control words of one device's lines.</summary>
		public static IEnumerable<(string Word, PromptKey Key)> VocabularyOf(PromptDevice device) => WordsOf(device);

		private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '-';

		private static bool MatchKey(string s, int i, PromptDevice device, out string word, out PromptKey key)
		{
			foreach (var (w, k) in WordsOf(device))
			{
				if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0)
					continue;
				int end = i + w.Length;
				// "-" is a control only on its own; the letters need a word edge after them ("ENTERED", "AND" and "ESCAPE" are text).
				if (w == "-")
				{
					if (end < s.Length && s[end] != ' ' && s[end] != ':' && s[end] != ')')
						continue;
				}
				else if (end < s.Length && IsWordChar(s[end]))
					continue;
				word = w;
				key = k;
				return true;
			}
			word = null;
			key = PromptKey.None;
			return false;
		}

		/// <summary>Where a group may start: the line's start, after 2+ spaces, ". ", "(", "> ", or after HOLD / PRESS.</summary>
		private static bool Boundary(string s, int i, out bool afterVerb)
		{
			afterVerb = false;
			if (i == 0)
				return true;
			char p = s[i - 1];
			if (p == '(')
				return true;
			if (p != ' ')
				return false;
			if (i >= 2 && (s[i - 2] == ' ' || s[i - 2] == '.' || s[i - 2] == '>'))
				return true;
			if (EndsWithWord(s, i - 1, "PRESS") || EndsWithWord(s, i - 1, "HOLD"))
			{
				afterVerb = true;
				return true;
			}
			return false;
		}

		private static bool EndsWithWord(string s, int end, string word)
		{
			int start = end - word.Length;
			return start >= 0 && string.CompareOrdinal(s, start, word, 0, word.Length) == 0 && (start == 0 || s[start - 1] == ' ');
		}

		/// <summary>Splits a hint line into text and control parts. A line with no control comes back as one text part.</summary>
		public static List<PromptPart> Parse(string text) => Parse(text, PromptDevice.Both);

		/// <summary>Like <see cref="Parse(string)"/> with the words of one device (<see cref="PromptDevice.Both"/>: the old combined lines).</summary>
		public static List<PromptPart> Parse(string text, PromptDevice device)
		{
			var parts = new List<PromptPart>();
			if (string.IsNullOrEmpty(text))
				return parts;
			int at = 0, i = 0;
			while (i < text.Length)
			{
				if (!Boundary(text, i, out bool afterVerb) || !TryGroup(text, i, afterVerb, device, out int end, out List<PromptPart> group))
				{
					i++;
					continue;
				}
				if (i > at)
					parts.Add(new PromptPart(text.Substring(at, i - at)));
				parts.AddRange(group);
				at = end;
				i = end;
			}
			if (at < text.Length)
				parts.Add(new PromptPart(text.Substring(at)));
			return Merge(parts);
		}

		/// <summary>Key (" / " Key)*, appended to <paramref name="parts"/>; false when there is no first key.</summary>
		private static bool ReadKeys(string s, ref int p, PromptDevice device, List<PromptPart> parts, ref int controls)
		{
			if (!MatchKey(s, p, device, out string word, out PromptKey key))
				return false;
			parts.Add(new PromptPart(word, key));
			controls++;
			p += word.Length;
			while (string.CompareOrdinal(s, p, Sep, 0, Sep.Length) == 0 && MatchKey(s, p + Sep.Length, device, out word, out key))
			{
				parts.Add(new PromptPart(Sep));
				parts.Add(new PromptPart(word, key));
				controls++;
				p += Sep.Length + word.Length;
			}
			return true;
		}

		private static bool TryGroup(string s, int i, bool afterVerb, PromptDevice device, out int end, out List<PromptPart> parts)
		{
			end = i;
			parts = new List<PromptPart>();
			int p = i, controls = 0;
			if (!ReadKeys(s, ref p, device, parts, ref controls))
				return false;
			// "X / Y (Q / E): COLOR": a second group in brackets, the keyboard's.
			if (p + 1 < s.Length && s[p] == ' ' && s[p + 1] == '(')
			{
				int q = p + 2, innerControls = 0;
				var inner = new List<PromptPart>();
				if (ReadKeys(s, ref q, device, inner, ref innerControls) && q < s.Length && s[q] == ')')
				{
					parts.Add(new PromptPart(" ("));
					parts.AddRange(inner);
					parts.Add(new PromptPart(")"));
					controls += innerControls;
					p = q + 1;
				}
			}
			bool colon = p < s.Length && s[p] == ':';
			bool arrow = p + 1 < s.Length && s[p] == ' ' && s[p + 1] == '<';
			bool segmentEnd = p >= s.Length || (p + 2 < s.Length && s[p] == ' ' && s[p + 1] == ' ' && s[p + 2] == ' ');
			bool tail = p >= s.Length && i >= 2 && s[i - 1] == ' ' && s[i - 2] == '>';
			if (!(colon || arrow || tail || (segmentEnd && (controls >= 2 || afterVerb))))
				return false;
			end = p;
			Collapse(parts);
			return true;
		}

		/// <summary>"UP / DOWN" is one vertical D-pad picture and "LEFT / RIGHT" one horizontal; their words stay for the text.</summary>
		private static void Collapse(List<PromptPart> parts)
		{
			for (int k = 0; k + 2 < parts.Count; k++)
			{
				PromptKey merged;
				string word;
				if (parts[k].Key == PromptKey.DpadUp && parts[k + 2].Key == PromptKey.DpadDown)
				{
					merged = PromptKey.DpadVertical;
					word = "UP / DOWN";
				}
				else if (parts[k].Key == PromptKey.DpadLeft && parts[k + 2].Key == PromptKey.DpadRight)
				{
					merged = PromptKey.DpadHorizontal;
					word = "LEFT / RIGHT";
				}
				else
					continue;
				parts[k] = new PromptPart(word, merged);
				parts.RemoveRange(k + 1, 2);
			}
		}

		/// <summary>Neighbouring text parts become one (a key's text, a separator or a bracket the family has no picture for).</summary>
		public static List<PromptPart> Merge(List<PromptPart> parts)
		{
			var merged = new List<PromptPart>();
			var text = new System.Text.StringBuilder();
			foreach (PromptPart part in parts)
			{
				if (part.IsKey)
				{
					if (text.Length > 0)
					{
						merged.Add(new PromptPart(text.ToString()));
						text.Clear();
					}
					merged.Add(part);
				}
				else
					text.Append(part.Text);
			}
			if (text.Length > 0)
				merged.Add(new PromptPart(text.ToString()));
			return merged;
		}

		/// <summary>The line as the parts say it: identical to the text that was parsed.</summary>
		public static string Join(List<PromptPart> parts)
		{
			var b = new System.Text.StringBuilder();
			foreach (PromptPart part in parts)
				b.Append(part.Text);
			return b.ToString();
		}
	}

	/// <summary>What a prompt draws on: text and pictures, in the unit of the screen (pixels). The mod has two (the CSS canvas, Terraria's text).</summary>
	public interface IPromptSurface
	{
		/// <summary>True when <see cref="Icon"/> can draw now (the tilemap is loaded). False: every control stays text.</summary>
		bool CanDrawIcons { get; }

		float TextWidth(string s, float size);

		/// <summary>Text with its top left at (x, y), <paramref name="size"/> pixels tall.</summary>
		void Text(string s, float x, float y, float size, int r, int g, int b, int a, bool outline);

		/// <summary>A picture with its top left at (x, y), <paramref name="height"/> pixels tall and as wide as its tiles say. False: not drawn.</summary>
		bool Icon(PromptIcon icon, float x, float y, float height, int alpha);
	}

	/// <summary>A canvas that can draw tilemap pictures (the CSS canvas does when the mod gave it the tilemap).</summary>
	public interface IPromptIconCanvas
	{
		bool DrawIcon(PromptIcon icon, float x, float y, float height, int alpha);
	}

	/// <summary>
	/// Lays a prompt out and draws it: text where there was text, a picture where a control has one, the same gaps as the line had. A line that has pictures is
	/// drawn <see cref="Boost"/> times bigger than the size its caller gave (menu-ab: the first pictures, at the old size, were too small in the menus), its text
	/// and its pictures together, centred on the same line; <c>maxWidth</c> shrinks it back until it fits.
	/// </summary>
	public static class PromptText
	{
		/// <summary>A line with pictures is drawn this many times the size its caller asks for: its text and its pictures grow together.</summary>
		public const float Boost = 1.5f;

		/// <summary>A picture is about this many times the (boosted) text's size tall (a little over the capitals, so the letter on it reads)...</summary>
		public const float IconScale = 1.1f;

		/// <summary>
		/// ... in whole multiples of the tile (16, 32, 48 ... 96 px), rounded up: a picture drawn at a multiple of its pixels stays crisp, one at 1.25 times is soft.
		/// A line of 16 px text gets 16, one of 17 to 29 px gets 32 (the 20 px hint of a 1080p menu, boosted to 30 px: 32), 30 to 43 gets 48.
		/// This is the screen-space rule (menus, HUD, pause, CSS, Controllers). A world prompt passes the camera zoom to
		/// <see cref="IconHeight(float, float)"/> so the same rule is applied in on-screen pixels.
		/// </summary>
		public static float IconHeight(float lineSize)
		{
			int k = (int)Math.Ceiling(lineSize * IconScale / 16f - 0.1f);
			return 16f * Math.Clamp(k, 1, 6);
		}

		/// <summary>
		/// The picture's height in the batch's own units. Zoom 1 is <see cref="IconHeight(float)"/>, the size every screen-space caller
		/// already gets. A world prompt passes the Game-layer zoom: the picture is rounded to whole tiles in on-screen pixels
		/// (<paramref name="lineSize"/> times that zoom) and divided back, so the batch's zoom leaves it exactly as tall as a screen-space
		/// line of that on-screen size, and never a bigger tile. A zoom that is not a positive finite number is 1.
		/// </summary>
		public static float IconHeight(float lineSize, float zoom)
		{
			float z = zoom > 1e-4f && float.IsFinite(zoom) ? zoom : 1f; // wps-icon-zoom
			if (z == 1f)
				return IconHeight(lineSize);
			return IconHeight(lineSize * z) / z; // wps-icon
		}

		/// <summary>The gap between a picture and the text that touches it, in sizes.</summary>
		public const float GapScale = 0.16f;

		public readonly struct PromptItem
		{
			/// <summary>The text of a text item, the word a picture stands for (what is drawn if the surface refuses the picture) of an icon item.</summary>
			public readonly string Text;
			public readonly PromptIcon Icon;
			public readonly bool IsIcon;
			public readonly float X, Width;

			public PromptItem(string text, PromptIcon icon, bool isIcon, float x, float width)
			{
				Text = text;
				Icon = icon;
				IsIcon = isIcon;
				X = x;
				Width = width;
			}
		}

		// The lines are a small set (a layout's hints), asked for again every frame: remembered by their text, per device and family. Main thread only.
		private static readonly Dictionary<string, List<PromptPart>>[,] Memo = MakeMemo();
		private const int MemoMax = 256;

		private static Dictionary<string, List<PromptPart>>[,] MakeMemo()
		{
			var memo = new Dictionary<string, List<PromptPart>>[3, 5];
			for (int d = 0; d < 3; d++)
				for (int f = 0; f < 5; f++)
					memo[d, f] = new Dictionary<string, List<PromptPart>>();
			return memo;
		}

		/// <summary>The parts after the family's pictures are applied (the old combined wording): a control with a picture is an icon part, one without stays text. Null: nothing changes.</summary>
		public static List<PromptPart> Resolve(string text, PromptFamily family) => Resolve(text, family, PromptDevice.Both);

		/// <summary>Like <see cref="Resolve(string, PromptFamily)"/> with the words of one device (the style's, for a line the mod wrote for it).</summary>
		public static List<PromptPart> Resolve(string text, PromptFamily family, PromptDevice device)
		{
			if (family == PromptFamily.None || string.IsNullOrEmpty(text))
				return null;
			Dictionary<string, List<PromptPart>> memo = Memo[(int)device, (int)family];
			if (memo.TryGetValue(text, out List<PromptPart> hit))
				return hit;
			List<PromptPart> resolved = ResolveFresh(text, family, device);
			if (memo.Count >= MemoMax)
				memo.Clear();
			memo[text] = resolved;
			return resolved;
		}

		private static List<PromptPart> ResolveFresh(string text, PromptFamily family, PromptDevice device)
		{
			List<PromptPart> parts = PromptTokenizer.Parse(text, device);
			bool any = false;
			for (int i = 0; i < parts.Count; i++)
			{
				if (!parts[i].IsKey)
					continue;
				if (PromptAtlas.TryGet(family, parts[i].Key, out _))
					any = true;
				else
					parts[i] = new PromptPart(parts[i].Text);
			}
			return any ? PromptTokenizer.Merge(parts) : null;
		}

		/// <summary>The width of the line: its text as a surface measures it, the pictures counted, the boost applied. Plain text when no picture applies.</summary>
		public static float Width(IPromptSurface s, string text, float size, PromptContext? ctx = null, float zoom = 1f)
		{
			if (string.IsNullOrEmpty(text))
				return 0f;
			if (s == null)
				return 0f;
			return Measure(s, text, size, 0f, ctx, out _, out float width, zoom) ? width : s.TextWidth(text, size);
		}

		/// <summary>The line's items with their x offsets from its left edge, laid out at the size given as it is (no boost), or null when the line stays plain text.</summary>
		public static List<PromptItem> Layout(IPromptSurface s, string text, float size, PromptFamily family, out float width)
		{
			var items = new List<PromptItem>();
			return Fill(items, s, text, size, family, PromptStyle.Device, out width) ? items : null;
		}

		// What a frame's own calls (Width, Draw) lay out in: one list, reused (main thread only; nothing a surface draws asks for another layout).
		private static readonly List<PromptItem> Scratch = new(32);

		/// <summary>Fills <paramref name="items"/> with the line's items; false (and nothing in it) when the line stays plain text.</summary>
		private static bool Fill(List<PromptItem> items, IPromptSurface s, string text, float size, PromptFamily family, PromptDevice device, out float width, float zoom = 1f)
		{
			items.Clear();
			width = 0f;
			List<PromptPart> parts = Resolve(text, family, device);
			if (parts == null)
				return false;
			float iconH = IconHeight(size, zoom), gap = size * GapScale, x = 0f;
			bool lastText = false, lastEndsSpace = false;
			for (int i = 0; i < parts.Count; i++)
			{
				PromptPart part = parts[i];
				if (part.IsKey)
				{
					PromptAtlas.TryGet(family, part.Key, out PromptIcon icon);
					float w = iconH * icon.Aspect;
					if (lastText && !lastEndsSpace)
						x += gap;
					items.Add(new PromptItem(part.Text, icon, true, x, w));
					x += w + gap;
					lastText = false;
				}
				else
				{
					float w = MeasurePiece(s, part.Text, size);
					items.Add(new PromptItem(part.Text, default, false, x, w));
					x += w;
					lastText = true;
					lastEndsSpace = part.Text.Length > 0 && part.Text[part.Text.Length - 1] == ' ';
				}
			}
			width = x;
			return true;
		}

		/// <summary>A piece's width with its edge spaces counted (a font's own width may drop them).</summary>
		private static float MeasurePiece(IPromptSurface s, string text, float size) => s.TextWidth("|" + text + "|", size) - s.TextWidth("||", size);

		/// <summary>
		/// Lays the line out for drawing: false when it stays plain text (no pictures to draw, no control with one). True: the items are in the frame's list, at
		/// <paramref name="lineSize"/> (the size asked for times <see cref="Boost"/>, shrunk until the line is no wider than <paramref name="maxWidth"/> when that is above 0).
		/// </summary>
		public static bool Measure(IPromptSurface s, string text, float size, float maxWidth, PromptContext? ctx, out float lineSize, out float width, float zoom = 1f)
		{
			lineSize = size;
			width = 0f;
			if (s == null || string.IsNullOrEmpty(text) || !s.CanDrawIcons)
				return false;
			PromptFamily family = ctx?.Family ?? PromptStyle.Family;
			PromptDevice device = ctx?.Device ?? PromptStyle.Device;
			lineSize = size * Boost;
			if (!Fill(Scratch, s, text, lineSize, family, device, out width, zoom))
			{
				lineSize = size;
				return false;
			}
			for (int round = 0; round < 6 && maxWidth > 0f && width > maxWidth && lineSize > size * 0.4f; round++)
			{
				lineSize *= Math.Max(0.5f, maxWidth / width * 0.99f);
				Fill(Scratch, s, text, lineSize, family, device, out width, zoom);
			}
			return true;
		}

		/// <summary>
		/// Draws <paramref name="text"/> with its top at <paramref name="y"/> (the line's centre when it is boosted: it grows both ways); <paramref name="align"/> 0 puts
		/// the left edge at x, 0.5 centres, 1 puts the right edge there (as the canvases' own Text does). Without a picture to draw it is exactly one s.Text call.
		/// <paramref name="zoom"/> is 1 for every screen-space caller (the icon rounding above). A world prompt passes the Game-layer zoom.
		/// </summary>
		public static void Draw(IPromptSurface s, string text, float x, float y, float size, int r, int g, int b, int a, float align, bool outline, float maxWidth = 0f, PromptContext? ctx = null, float zoom = 1f)
		{
			if (s == null || string.IsNullOrEmpty(text))
				return;
			if (!Measure(s, text, size, maxWidth, ctx, out float lineSize, out float width, zoom))
			{
				s.Text(text, x - s.TextWidth(text, size) * align, y, size, r, g, b, a, outline);
				return;
			}
			float left = x - width * align, top = y - (lineSize - size) * 0.5f, iconH = IconHeight(lineSize, zoom);
			foreach (PromptItem item in Scratch)
			{
				if (item.IsIcon)
				{
					if (!s.Icon(item.Icon, left + item.X, top + (lineSize - iconH) * 0.5f, iconH, a))
						s.Text(item.Text, left + item.X, top, lineSize, r, g, b, a, outline);   // refused at the last moment: the word, where the picture was
				}
				else
					s.Text(item.Text, left + item.X, top, lineSize, r, g, b, a, outline);
			}
		}
	}
}
