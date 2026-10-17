// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;

// g76: the fighter keyboard gate, Terraria-free. Suite keyboardfighter-new (run_private.py). The mutation g76-gate
// returns the keyboard pad when the option is off, and this suite must fail (exit 1). OFF is a neutral pad. ON is the
// pad that came in. A controller merged with that neutral pad is the controller.
static class KeyboardFighterTests
{
	static int checks, failed;

	static void Check(bool ok, string name)
	{
		checks++;
		if (!ok) { failed++; Console.WriteLine("FAIL " + name); }
	}

	static bool Same(in MeleePad a, in MeleePad b)
		=> a.StickX == b.StickX && a.StickY == b.StickY && a.CStickX == b.CStickX && a.CStickY == b.CStickY
		   && a.TriggerL == b.TriggerL && a.TriggerR == b.TriggerR && a.Buttons == b.Buttons;

	static bool Neutral(in MeleePad p) => Same(p, new MeleePad());

	static MeleePad Keys() => new MeleePad
	{
		StickX = 80, StickY = -40, CStickX = -80, CStickY = 20,
		TriggerL = 140, TriggerR = 70, Buttons = PadButton.A | PadButton.Z,
	};

	static MeleePad Controller() => new MeleePad
	{
		StickX = 10, StickY = 20, CStickX = 0, CStickY = -5,
		TriggerL = 0, TriggerR = 30, Buttons = PadButton.B,
	};

	static int Main()
	{
		try
		{
			Gate();
			Merge();
			Latch();
			Names();
			Hint();
			Wiring();
		}
		catch (Exception e)
		{
			failed++; checks++;
			Console.WriteLine("FAIL unexpected exception: " + e);
		}
		finally
		{
			KeyboardFighter.ClearPublished();
			KeyboardFighter.ResetMatches();
		}
		Console.WriteLine($"KEYBOARD FIGHTER TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static void Gate()
	{
		MeleePad keys = Keys();
		MeleePad off = KeyboardFighter.ForFighter(keys, false);
		Check(Neutral(off), "OFF: the keyboard pad the fighter mixes is neutral");
		MeleePad on = KeyboardFighter.ForFighter(keys, true);
		Check(Same(on, keys), "ON: the keyboard pad is unchanged");
		Check(Same(keys, Keys()), "the pad passed in is left as it was");
	}

	static void Merge()
	{
		MeleePad keys = Keys();
		MeleePad controller = Controller();
		Check(Same(GamepadMapping.Merge(controller, new MeleePad()), controller), "a controller merged with a neutral pad is the controller");
		MeleePad mixedOn = GamepadMapping.Merge(controller, KeyboardFighter.ForFighter(keys, true));
		Check(Same(mixedOn, GamepadMapping.Merge(controller, keys)), "ON: the mix is the same as mixing the keyboard pad");
		MeleePad mixedOff = GamepadMapping.Merge(controller, KeyboardFighter.ForFighter(keys, false));
		Check(Same(mixedOff, controller), "OFF: the mix does not take the keyboard");
		Check((mixedOff.Buttons & PadButton.A) == 0 && (mixedOff.Buttons & PadButton.B) != 0, "OFF: keyboard A is absent and controller B stays");
		Check((mixedOn.Buttons & PadButton.A) != 0 && (mixedOn.Buttons & PadButton.B) != 0, "ON: controller B stays and keyboard A is added");
	}

	static void Latch()
	{
		KeyboardFighter.ResetMatches();
		Check(KeyboardFighter.MatchId == 0, "matches start at 0");
		KeyboardFighter.NoteMatch();
		Check(KeyboardFighter.MatchId == 1, "a match start bumps the id");
		KeyboardFighter.NoteMatch();
		Check(KeyboardFighter.MatchId == 2, "the next match bumps it again");
		KeyboardFighter.ResetMatches();
		Check(KeyboardFighter.MatchId == 0, "reset returns to 0");

		var latch = new KeyboardFighter.Latch();
		Check(latch.Step(1, true) && latch.Admissions == 1, "match 1 due: admitted once");
		Check(latch.Step(1, true) && latch.Admissions == 1, "same match still due: still shown, not admitted again");
		Check(!latch.Step(1, false) && latch.Admissions == 1, "not due hides and the admission stays");
		Check(latch.Step(1, true) && latch.Admissions == 1, "due again in the same match: shown, still one admission");
		Check(latch.Step(2, true) && latch.Admissions == 2, "match 2 due: admitted again");
	}

	static void Names()
	{
		KeyboardFighter.ClearPublished();
		Check(!KeyboardFighter.Enabled && KeyboardFighter.NamesKeyboard, "unpublished: the fighter reads no keyboard and the hand line still says keyboard");
		var port = new PortBinding { Port = 0, Kind = PortKind.Human, XInputIndex = -1, CharKind = -1 };
		Check(port.ToString() == "P1 Human pad keyboard", "unpublished port 0 with no pad: P1 Human pad keyboard");

		KeyboardFighter.Publish(false);
		Check(!KeyboardFighter.Enabled && !KeyboardFighter.NamesKeyboard, "published off: the fighter and the hand line both drop the keyboard");
		Check(port.ToString() == "P1 Human pad none", "option off, no pad: P1 Human pad none");
		Check(KeyboardFighter.Port0Device(-1, false) == "none" && KeyboardFighter.Port0Device(2, false) == "pad 2", "off: no pad is none, a pad is that pad");

		port.XInputIndex = 0;
		port.PadConnected = true;
		Check(port.ToString() == "P1 Human pad 0", "a connected pad is still its index");
		port.PadConnected = false;
		Check(port.ToString() == "P1 Human pad 0 (not connected)", "an unplugged index still says not connected");

		KeyboardFighter.Publish(true);
		Check(KeyboardFighter.Enabled && KeyboardFighter.NamesKeyboard, "published on: the fighter reads the keyboard and the hand line names it");
		port.XInputIndex = -1;
		Check(port.ToString() == "P1 Human pad keyboard", "option on, no pad: keyboard again");
		Check(KeyboardFighter.Port0Device(-1, true) == "keyboard" && KeyboardFighter.Port0Device(2, true) == "pad 2 + keyboard", "on: no pad is keyboard, a pad keeps + keyboard");
	}

	static void Hint()
	{
		Check(KeyboardFighter.HintText == "Connect a controller or enable keyboard controls in Options > General > Controls", "the hint sentence");
		Check(KeyboardFighter.ShowHint(false, false, true), "fight, option off, no controller: show the hint");
		Check(!KeyboardFighter.ShowHint(true, false, true), "option on: no hint");
		Check(!KeyboardFighter.ShowHint(false, true, true), "a controller is connected: no hint");
		Check(!KeyboardFighter.ShowHint(false, false, false), "no fight: no hint");
	}

	static string ModFile(string relative)
	{
		string root = typeof(KeyboardFighterTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "ModDir").Value;
		return Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
	}

	static void Wiring()
	{
		string controls = File.ReadAllText(ModFile("Common/Input/MeleeControls.cs"));
		Check(controls.Contains("KeyboardFighter.ForFighter(ReadKeyboard(), KeyboardFighter.Enabled)"), "MeleeControls mixes the gated keyboard pad");
		string move = File.ReadAllText(ModFile("Common/Physics/MeleeMovement.cs"));
		Check(Count(move, "if (!KeyboardFighter.Enabled)") == 3, "the C# stick and smash reads are gated");
		string match = File.ReadAllText(ModFile("Common/Terrasmash/TerrasmashMatch.cs"));
		Check(match.Contains("KeyboardFighter.NoteMatch();"), "a match start notes the hint's match");
		string hint = File.ReadAllText(ModFile("Common/Input/KeyboardFighterHintSystem.cs"));
		Check(hint.Contains("KeyboardFighter.HintText") && hint.Contains("Never Main.NewText") && !hint.Contains("Main.NewText("), "the hint is drawn on the screen and is not a chat line");
		string host = File.ReadAllText(ModFile("Common/UI/Css/CssHost.cs"));
		Check(host.Contains("keyboardRecent && KeyboardDrivesFighter &&") && host.Contains("keyboard: true"), "character select keeps the keyboard, and the shared hand follows the option");
		string css = File.ReadAllText(ModFile("Common/UI/Css/CssSystem.cs"));
		Check(css.Contains("Host.KeyboardDrivesFighter = cfg.KeyboardMeleeFighter"), "the select screen publishes the option onto the shared hand");
		string setup = File.ReadAllText(ModFile("Common/Multiplayer/IMeleeMatchSetup.cs"));
		Check(setup.Contains("KeyboardFighter.Port0Device(-1, KeyboardFighter.NamesKeyboard)"), "port 0's device word follows the option");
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
}
