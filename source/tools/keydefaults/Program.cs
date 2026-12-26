// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

// g49: every ModKeybind default in Common/ is unique, and "Open fighter select" is not on a Terraria default,
// a private debug key, a hard-coded mod key, or a key the fighter already needs. A synthetic pair that both
// default to K must fail, so the check stays meaningful after the real tree is clean.
// Run: dotnet run --project source/tools/keydefaults/KeyDefaultTests.csproj -- <Common-dir>
// The damage runner passes that directory (the suite is copied outside the tree). Its negative control
// appends "control", which rewrites DefaultToggleKey to K so the two defaults collide; that run must fail.
internal static class Program
{
	private static int _failed;

	// Desktop defaults from https://terraria.wiki.gg/wiki/Game_controls (keyboard column) plus LeftAlt from
	// https://terraria.wiki.gg/wiki/Config.json_settings (KeyFavoriteModifier). Names are XNA Keys names.
	// "+" / "-" are recorded as both the main-row and numpad XNA names. Down is included with the other arrows.
	private static readonly HashSet<string> Vanilla = new HashSet<string>(StringComparer.Ordinal)
	{
		"W", "S", "A", "D", "Left", "Right", "Up", "Down", "Space",
		"E", "LeftShift", "LeftControl", "R", "H", "J", "B",
		"Escape", "Enter", "C",
		"OemPlus", "Add", "OemMinus", "Subtract",
		"F1", "F2", "F3", "F4", "F7", "F8", "F9", "F10", "F11",
		"PageUp", "PageDown", "M", "Tab",
		"D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "D8", "D9",
		"LeftAlt",
	};

	// Overlaps that already existed (the fighter's own keys, or a cursor key Terraria hard-codes). A new one fails.
	private static readonly HashSet<string> AllowedVanillaOverlap = new HashSet<string>(StringComparer.Ordinal)
	{
		"MeleeJump=Space",
		"MeleeShield=LeftControl",
		"MeleeGrab=Tab",
		"MeleeTilt=LeftShift",
		"MeleeCStickLeft=J",
		"MeleeUICursor=F8",
	};

	// F5 blast zones, F6 swordsman, F9: the user's personal debug keys. No mod default may take them.
	private static readonly HashSet<string> PrivateDebug = new HashSet<string>(StringComparer.Ordinal) { "F5", "F6", "F9" };

	// The personal debug tools (Common/Debug/TeaserDebug.cs) came into the tree with the 2026-10-22 batch merges and register
	// exactly these two binds on those keys (diagnosed 2026-10-23: the suite was written when they were not in the tree). They may be absent
	// (a build without the personal tools); when present each must carry its key, is exempt from the Terraria / private-debug key rules (that is
	// what they are for), and still has to be unique among all binds.
	private static readonly Dictionary<string, string> PrivateDebugBinds = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		{ "DebugBlastZones", "F5" }, { "DebugSwordsman", "F6" },
	};

	// Read straight from the keyboard, not registered as ModKeybinds: CSS color (Q/E), stage-select FD toggle (F),
	// stage-select time of day (V).
	private static readonly HashSet<string> HardcodedMod = new HashSet<string>(StringComparer.Ordinal) { "Q", "E", "F", "V" };

	// Movement and attack keys a fighter already needs. The select key must not be one of them. K stays C-stick down.
	private static readonly HashSet<string> FighterNeeds = new HashSet<string>(StringComparer.Ordinal)
	{
		"W", "A", "S", "D", "Left", "Right", "Up", "Down", "Space",
		"X", "Z", "LeftControl", "LeftShift", "Tab", "I", "J", "K", "L",
	};

	private static readonly string[] Required =
	{
		"MeleeAttack", "MeleeSpecial", "MeleeJump", "MeleeShield", "MeleeGrab", "MeleeTilt",
		"MeleeCStickUp", "MeleeCStickDown", "MeleeCStickLeft", "MeleeCStickRight",
		"MeleeAutoAim", "MeleeAimLeft", "MeleeAimRight", "MeleeUICursor",
		"PlaceArenaAnchor", "FastAnchor", "BossRushNextRound", "ToggleFighterSelect",
	};

	private static int Main(string[] args)
	{
		// argv[0] is Common. Walking up from the exe fails once run_private.py copies this suite into --work.
		if (args.Length < 1 || !Directory.Exists(args[0]))
		{
			Console.WriteLine("TEST FAIL");
			return 1;
		}
		bool collide = args.Length > 1 && args[1] == "control";
		// "control-debug": the blast zones debug bind moves onto O (the Auto Aim default); the scan must see the collision and fail.
		bool debugCollide = args.Length > 1 && args[1] == "control-debug";
		string common = args[0];
		List<string> errors;
		var binds = ParseTree(common, out errors, collide, debugCollide);
		Check(errors.Count == 0, "every RegisterKeybind / Reg default resolves", string.Join(" | ", errors));

		var byName = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var b in binds)
		{
			if (byName.ContainsKey(b.Name))
				errors.Add("duplicate name " + b.Name);
			byName[b.Name] = b.Key;
		}
		Check(errors.Count == 0, "bind names are unique", string.Join(" | ", errors));
		foreach (string name in Required)
			Check(byName.ContainsKey(name), "scanned " + name, byName.ContainsKey(name) ? byName[name] : "missing");
		int debugPresent = 0;
		foreach (var kv in PrivateDebugBinds)
		{
			if (!byName.ContainsKey(kv.Key))
				continue;
			debugPresent++;
			Check(debugCollide || byName[kv.Key] == kv.Value, "personal debug bind " + kv.Key + " defaults to " + kv.Value, byName[kv.Key]);
		}
		int expected = Required.Length + debugPresent;
		Check(binds.Count == expected, "scan found exactly the known keybinds (" + binds.Count + ")", binds.Count + " != " + expected);

		var problems = Problems(binds);
		Check(problems.Count == 0, "mod defaults are unique and the select key is free", string.Join(" | ", problems));
		Check(byName.ContainsKey("ToggleFighterSelect") && byName["ToggleFighterSelect"] == "Y", "Open fighter select defaults to Y", byName.ContainsKey("ToggleFighterSelect") ? byName["ToggleFighterSelect"] : "missing");
		Check(byName.ContainsKey("MeleeCStickDown") && byName["MeleeCStickDown"] == "K", "C-stick down stays on K", byName.ContainsKey("MeleeCStickDown") ? byName["MeleeCStickDown"] : "missing");

		// Negative controls: the checker itself must still reject the old collision and the keys we refused.
		var bothK = new List<(string Name, string Key)> { ("ToggleFighterSelect", "K"), ("MeleeCStickDown", "K") };
		Check(Problems(bothK).Count > 0, "negative control: ToggleFighterSelect and MeleeCStickDown both on K collide", "checker returned nothing");
		Check(Problems(new List<(string, string)> { ("ToggleFighterSelect", "H"), ("MeleeCStickDown", "K") }).Count > 0, "negative control: H is Terraria Quick Heal", "checker returned nothing");
		Check(Problems(new List<(string, string)> { ("ToggleFighterSelect", "F5") }).Count > 0, "negative control: F5 is a private debug key", "checker returned nothing");
		Check(Problems(new List<(string, string)> { ("ToggleFighterSelect", "Q") }).Count > 0, "negative control: Q is the CSS color key", "checker returned nothing");
		Check(Problems(new List<(string, string)> { ("ToggleFighterSelect", "X") }).Count > 0, "negative control: X is Melee Attack", "checker returned nothing");
		Check(Problems(new List<(string, string)> { ("ToggleFighterSelect", "Y"), ("MeleeCStickDown", "K") }).Count == 0, "negative control: Y against K is free", "checker flagged Y");
		// The personal debug binds: F5 / F6 / F9 are theirs, they must not share a key with each other or with a mod bind, and no other bind may take those keys.
		Check(Problems(new List<(string, string)> { ("DebugBlastZones", "F5"), ("DebugSwordsman", "F6") }).Count == 0, "negative control: the two personal debug binds on F5 / F6 are free", "checker flagged them");
		Check(Problems(new List<(string, string)> { ("DebugBlastZones", "F5"), ("DebugSwordsman", "F5") }).Count > 0, "negative control: two debug binds on F5 collide", "checker returned nothing");
		Check(Problems(new List<(string, string)> { ("DebugBlastZones", "O"), ("MeleeAutoAim", "O") }).Count > 0, "negative control: a debug bind on a mod default collides", "checker returned nothing");
		Check(Problems(new List<(string, string)> { ("PlaceArenaAnchor", "F9") }).Count > 0, "negative control: a mod bind on F9 is refused", "checker returned nothing");

		// A name written Type.Name resolves against that type (two classes both declare BindName), and a static readonly Keys counts as a key constant.
		List<string> qualErrors;
		var qual = ParseText("class First { public const string BindName = \"Alpha\"; public static readonly Keys DefaultKey = Keys.F2;\n"
			+ "void L() { KeybindLoader.RegisterKeybind(Mod, BindName, DefaultKey); } }\n"
			+ "class Second { public const string BindName = \"Beta\";\n"
			+ "void L() { KeybindLoader.RegisterKeybind(Mod, Second.BindName, Keys.H); KeybindLoader.RegisterKeybind(Mod, First.BindName, Keys.G); } }\n", out qualErrors);
		Check(qual.Exists(b => b.Name == "Alpha" && b.Key == "F2") && qual.Exists(b => b.Name == "Beta" && b.Key == "H") && qual.Exists(b => b.Name == "Alpha" && b.Key == "G"),
			"negative control: Type.Name and a bare name resolve against their own class", string.Join(" | ", qual.ConvertAll(b => b.Name + "=" + b.Key)) + " / " + string.Join(" | ", qualErrors));

		List<string> parsedErrors;
		var parsedClash = ParseText("KeybindLoader.RegisterKeybind(Mod, \"ToggleFighterSelect\", \"K\");\nCDown = Reg(mod, \"MeleeCStickDown\", Keys.K);\n", out parsedErrors);
		Check(parsedErrors.Count == 0 && Problems(parsedClash).Count > 0, "negative control: a source snippet with two K defaults collides", string.Join(" | ", parsedErrors));

		Console.WriteLine(_failed == 0 ? "TEST PASS" : "TEST FAIL");
		return _failed == 0 ? 0 : 1;
	}

	private static List<string> Problems(List<(string Name, string Key)> binds)
	{
		var problems = new List<string>();
		var byKey = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		foreach (var b in binds)
		{
			if (!byKey.TryGetValue(b.Key, out var names))
				byKey[b.Key] = names = new List<string>();
			names.Add(b.Name);
			bool personalDebug = PrivateDebugBinds.TryGetValue(b.Name, out string debugKey) && debugKey == b.Key;
			if (!personalDebug && Vanilla.Contains(b.Key) && !AllowedVanillaOverlap.Contains(b.Name + "=" + b.Key))
				problems.Add(b.Name + " default " + b.Key + " is a Terraria default");
			if (!personalDebug && PrivateDebug.Contains(b.Key))
				problems.Add(b.Name + " default " + b.Key + " is a private debug key (F5/F6/F9)");
			if (HardcodedMod.Contains(b.Key))
				problems.Add(b.Name + " default " + b.Key + " is a hard-coded mod key (Q/E/F/V)");
			if (b.Name == "ToggleFighterSelect" && FighterNeeds.Contains(b.Key))
				problems.Add("ToggleFighterSelect default " + b.Key + " is a movement or attack key");
		}
		foreach (var kv in byKey)
			if (kv.Value.Count > 1)
				problems.Add("key " + kv.Key + " shared by " + string.Join(", ", kv.Value));
		return problems;
	}

	private static List<(string Name, string Key)> ParseTree(string common, out List<string> errors, bool collide, bool debugCollide = false)
	{
		var text = new System.Text.StringBuilder();
		foreach (string file in Directory.GetFiles(common, "*.cs", SearchOption.AllDirectories))
		{
			if (file.IndexOf(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0)
				continue;
			text.AppendLine(File.ReadAllText(file));
		}
		string body = text.ToString();
		// Negative control: the select default moves onto K, which MeleeCStickDown already uses.
		if (collide)
			body = body.Replace("const string DefaultToggleKey = \"Y\"", "const string DefaultToggleKey = \"K\"");
		if (debugCollide)
			body = body.Replace("BlastKeyDefault = Keys.F5", "BlastKeyDefault = Keys.O");
		return ParseText(body, out errors);
	}

	private static List<(string Name, string Key)> ParseText(string text, out List<string> errors)
	{
		errors = new List<string>();
		text = StripBlockComments(text);
		var constString = new Dictionary<string, string>(StringComparer.Ordinal);
		var constKeys = new Dictionary<string, string>(StringComparer.Ordinal);
		var ambiguous = new HashSet<string>(StringComparer.Ordinal);
		var stringConst = new Regex(@"const\s+string\s+(\w+)\s*=\s*""([^""]*)""");
		var keysConst = new Regex(@"(?:const|static\s+readonly)\s+Keys\s+(\w+)\s*=\s*Keys\.(\w+)");
		var typeDecl = new Regex(@"\b(?:class|struct)\s+(\w+)");
		string curType = null;
		foreach (string raw in text.Split('\n'))
		{
			string line = CutLineComment(raw).Trim();
			var t = typeDecl.Match(line);
			if (t.Success)
				curType = t.Groups[1].Value;
			var s = stringConst.Match(line);
			if (s.Success)
				Note(constString, ambiguous, s.Groups[1].Value, s.Groups[2].Value, curType);
			var k = keysConst.Match(line);
			if (k.Success)
				Note(constKeys, ambiguous, k.Groups[1].Value, k.Groups[2].Value, curType);
		}

		var call = new Regex(@"(?:KeybindLoader\.RegisterKeybind|\bReg)\s*\(\s*[^,]+,\s*([^,]+?)\s*,\s*([^)]+?)\s*\)");
		var binds = new List<(string Name, string Key)>();
		curType = null;
		foreach (string raw in text.Split('\n'))
		{
			string line = CutLineComment(raw).Trim();
			var t = typeDecl.Match(line);
			if (t.Success)
				curType = t.Groups[1].Value;
			if (Regex.IsMatch(line, @"\bModKeybind\s+Reg\s*\("))
				continue;
			foreach (Match m in call.Matches(line))
			{
				string nameTok = m.Groups[1].Value.Trim();
				string keyTok = m.Groups[2].Value.Trim();
				// MeleeControls.Reg forwards (name, key) to RegisterKeybind. The defaults are the Reg(...) call sites.
				if (nameTok == "name" && keyTok == "key")
					continue;
				if (!Resolve(nameTok, constString, ambiguous, curType, out string name) || !ResolveKey(keyTok, constString, constKeys, ambiguous, curType, out string key))
				{
					errors.Add("unresolved " + nameTok + " / " + keyTok);
					continue;
				}
				binds.Add((name, key));
			}
		}
		return binds;
	}

	// A const is kept twice: under its bare name (ambiguous when two types declare it with different values) and under "Type.Name", which is what
	// a Type.Name token, or a bare name used inside the same type, resolves against first. Two classes that both declare BindName are not ambiguous
	// to a caller that names its class.
	private static void Note(Dictionary<string, string> map, HashSet<string> ambiguous, string name, string value, string type)
	{
		if (type != null)
			map[type + "." + name] = value;
		if (map.TryGetValue(name, out string prior) && prior != value)
			ambiguous.Add(name);
		else
			map[name] = value;
	}

	/// <summary>The "Type.Name" a token refers to: the type written before the last dot, else the type the call sits in.</summary>
	private static string Qualify(string token, string curType, out string id)
	{
		id = token;
		string type = curType;
		int dot = token.LastIndexOf('.');
		if (dot >= 0)
		{
			id = token.Substring(dot + 1);
			type = token.Substring(0, dot);
			int outer = type.LastIndexOf('.');
			if (outer >= 0)
				type = type.Substring(outer + 1);
		}
		return type == null ? null : type + "." + id;
	}

	private static bool Resolve(string token, Dictionary<string, string> constString, HashSet<string> ambiguous, string curType, out string value)
	{
		value = null;
		var lit = Regex.Match(token, @"^""([^""]*)""$");
		if (lit.Success)
		{
			value = lit.Groups[1].Value;
			return value.Length > 0;
		}
		string qualified = Qualify(token, curType, out string id);
		if (qualified != null && constString.TryGetValue(qualified, out value))
			return true;
		if (ambiguous.Contains(id) || !constString.TryGetValue(id, out value))
			return false;
		return true;
	}

	private static bool ResolveKey(string token, Dictionary<string, string> constString, Dictionary<string, string> constKeys, HashSet<string> ambiguous, string curType, out string value)
	{
		var keys = Regex.Match(token, @"^Keys\.(\w+)$");
		if (keys.Success)
		{
			value = keys.Groups[1].Value;
			return true;
		}
		if (Resolve(token, constString, ambiguous, curType, out value))
			return true;
		string qualified = Qualify(token, curType, out string id);
		if (qualified != null && constKeys.TryGetValue(qualified, out value))
			return true;
		if (!ambiguous.Contains(id) && constKeys.TryGetValue(id, out value))
			return true;
		value = null;
		return false;
	}

	private static string StripBlockComments(string text)
	{
		// A "/*" inside a // comment is not a block comment. BossRushMenuPainter's "bossrush/word/*" doc line used to
		// swallow BossRushSystem's RegisterKeybind until the next real "*/".
		var sb = new System.Text.StringBuilder(text.Length);
		bool line = false;
		for (int i = 0; i < text.Length; i++)
		{
			char c = text[i];
			if (line)
			{
				sb.Append(c);
				if (c == '\n')
					line = false;
				continue;
			}
			if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
			{
				line = true;
				sb.Append(c);
				continue;
			}
			if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
			{
				int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
				if (end < 0)
				{
					sb.Append(text, i, text.Length - i);
					break;
				}
				for (int k = i; k < end; k++)
					if (text[k] == '\n')
						sb.Append('\n');
				i = end + 1;
				continue;
			}
			sb.Append(c);
		}
		return sb.ToString();
	}

	private static string CutLineComment(string line)
	{
		bool quote = false;
		for (int i = 0; i < line.Length - 1; i++)
		{
			if (line[i] == '"')
				quote = !quote;
			else if (!quote && line[i] == '/' && line[i + 1] == '/')
				return line.Substring(0, i);
		}
		return line;
	}

	private static void Check(bool ok, string name, string detail)
	{
		Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok || string.IsNullOrEmpty(detail) ? "" : " — " + detail));
		if (!ok)
			_failed++;
	}
}
