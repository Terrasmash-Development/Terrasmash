// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Prompts;

// menu-ab round 2. Suite menuab2-new (run_private.py). P1 keeps the keyboard when P2 uses its pad, the prompt family drops its wait when the
// pad changes, one frame shares one key buffer, and Save and exit stops Melee audio before Terraria's own steps. The controls menuab2-* put one
// of those rules back and must exit 1. With a Common directory the host files are read as text; a second argument cuts one needle (that job exits 1).
static class MenuAb2Tests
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

	static KeyboardMouseFrame Frame(int x = 100, int y = 100, int[] keys = null)
		=> new KeyboardMouseFrame { Keys = keys ?? new int[0], KeyCount = keys?.Length ?? 0, MouseX = x, MouseY = y };

	static GamepadSample[] Pads(params GamepadSample[] pads)
	{
		var a = new GamepadSample[4];
		for (int i = 0; i < pads.Length; i++)
			a[i] = pads[i];
		return a;
	}

	static GamepadSample Pad(GamepadButtons buttons = GamepadButtons.None)
		=> new GamepadSample { Connected = true, Buttons = buttons };

	static void Devices()
	{
		var t = new InputDeviceTracker();
		t.Step(Frame(), Pads(Pad(), Pad(), Pad(), Pad()));
		Check(t.Device == PromptDevice.Pad && t.LastPad == 0, "devices: before any input the device is the pad when one is connected");
		Check(t.Step(Frame(keys: new[] { 88 }), Pads(Pad(), Pad(), Pad(), Pad())) && t.Device == PromptDevice.Keyboard && t.ForPort(0) == PromptDevice.Keyboard,
			"devices: P1's key is the keyboard");
		Check(t.Step(Frame(keys: new[] { 88 }), Pads(Pad(), Pad(GamepadButtons.B), Pad(), Pad()))
			&& t.Device == PromptDevice.Pad && t.LastPad == 1 && t.ForPort(0) == PromptDevice.Keyboard && t.ForPort(1) == PromptDevice.Pad
			&& t.ForPort(2) == PromptDevice.Pad && t.ForPort(3) == PromptDevice.Pad,
			"devices: P1 keyboard then P2's pad: P1's prompts stay keyboard");
		Check(t.Step(Frame(keys: new[] { 88 }), Pads(Pad(GamepadButtons.A), Pad(GamepadButtons.B), Pad(), Pad()))
			&& t.ForPort(0) == PromptDevice.Pad && t.LastPad == 0,
			"devices: P1's own pad after the keyboard is the pad");
		Check(t.Step(Frame(keys: new[] { 88, 89 }), Pads(Pad(GamepadButtons.A), Pad(GamepadButtons.B), Pad(), Pad())) && t.ForPort(0) == PromptDevice.Keyboard,
			"devices: P1's next key is the keyboard again");
		t.Assign(0, 2);
		t.Step(Frame(keys: new[] { 88, 89 }), Pads(Pad(GamepadButtons.A), Pad(), Pad(), Pad()));
		Check(t.Step(Frame(keys: new[] { 88, 89 }), Pads(Pad(GamepadButtons.A), Pad(GamepadButtons.Start), Pad(), Pad()))
			&& t.LastPad == 1 && t.ForPort(0) == PromptDevice.Keyboard,
			"devices: a pad that is not P1's does not flip P1");
		Check(t.Step(Frame(keys: new[] { 88, 89 }), Pads(Pad(GamepadButtons.A), Pad(GamepadButtons.Start), Pad(GamepadButtons.X), Pad()))
			&& t.ForPort(0) == PromptDevice.Pad && t.LastPad == 2,
			"devices: the pad assigned to P1 does");
		t.Assign(0, -1);
		t.Step(Frame(keys: new[] { 88, 89 }), Pads(Pad(), Pad(GamepadButtons.Start), Pad(GamepadButtons.Y), Pad()));
		Check(t.ForPort(0) == PromptDevice.Keyboard, "devices: P1 with no pad stays on the keyboard");

		var both = new InputDeviceTracker();
		both.Step(Frame(), Pads(Pad()));
		both.Step(Frame(keys: new[] { 5 }), Pads(Pad()));
		Check(both.Device == PromptDevice.Keyboard && both.ForPort(0) == PromptDevice.Keyboard, "devices: (setup) P1 is on the keyboard");
		both.Step(Frame(keys: new[] { 5, 6 }), Pads(Pad(GamepadButtons.A)));
		Check(both.Device == PromptDevice.Keyboard && both.ForPort(0) == PromptDevice.Keyboard,
			"devices: P1's key and P1's pad in one frame leave P1's device");

		var none = new InputDeviceTracker();
		none.Step(Frame(), Pads());
		Check(none.Device == PromptDevice.Keyboard && none.LastPad == -1 && none.ForPort(0) == PromptDevice.Keyboard
			&& none.ForPort(1) == PromptDevice.Pad && none.ForPort(2) == PromptDevice.Pad && none.ForPort(3) == PromptDevice.Pad,
			"devices: no pad is the keyboard for P1, and ports 1-3 still speak for a pad");
	}

	static void Family()
	{
		int asked = 0;
		PromptStyle.Refresh = () => asked++;
		PromptStyle.Invalidate();
		PromptStyle.Touch();
		PromptStyle.Touch();
		Check(asked == 1, "family: two prompts in the same half second ask once (" + asked + ")");
		PromptStyle.Invalidate();
		PromptStyle.Touch();
		Check(asked == 2, "family: a new last pad asks again at once (" + asked + ")");
		PromptStyle.Refresh = null;
	}

	static void Keys()
	{
		var clock = new PromptSampleClock();
		var frames = new PromptUiFrames();
		uint update = clock.At(frames.Update());
		uint draw = clock.At(frames.Draw());
		Check(update != 0 && update == draw, "keys: the update and the draw of one frame share a sample, however many ms apart");
		frames.Close();
		uint later = clock.At(frames.Update());
		Check(later != update, "keys: the next frame is a new sample even when it is only a few ms later");
		uint nextDraw = clock.At(frames.Draw());
		Check(nextDraw == later, "keys: that frame's draw shares the new sample");
		frames.Close();
		uint third = clock.At(frames.Draw());
		Check(third != later, "keys: a draw with no update (the title screen) is its own frame");

		int scans = PromptKeyScan.Scans;
		Check(PromptKeyScan.Begin(4), "keys: the first look of a frame scans");
		PromptKeyScan.Add(88);
		PromptKeyScan.Add(90);
		PromptKeyScan.Keys(out int[] buf, out int count);
		Check(count == 2 && buf[0] == 88 && buf[1] == 90, "keys: the codes stay in the reused buffer");
		Check(!PromptKeyScan.Begin(4), "keys: the same frame does not scan again");
		PromptKeyScan.Keys(out int[] again, out int count2);
		Check(count2 == 2 && object.ReferenceEquals(again, buf), "keys: the second look reuses the same buffer");
		Check(PromptKeyScan.Scans == scans + 1, "keys: one scan for the frame (" + PromptKeyScan.Scans + ")");
		Check(PromptKeyScan.Begin(5), "keys: the next frame scans");
		PromptKeyScan.Keys(out int[] next, out int count3);
		Check(count3 == 0 && object.ReferenceEquals(next, buf) && PromptKeyScan.Scans == scans + 2, "keys: the next frame clears the buffer and does not allocate");
	}

	static void Audio()
	{
		var log = new List<string>();
		SaveAndExitOrder.Run(
			() => log.Add("audio"),
			() => log.Add("play"),
			() => log.Add("pre"),
			() => log.Add("settings"),
			() => log.Add("mode"),
			() => log.Add("menu"),
			() => log.Add("save"));
		Check(log.Count == 7 && log[0] == "audio" && log[1] == "play" && log[2] == "pre" && log[3] == "settings" && log[4] == "mode" && log[5] == "menu" && log[6] == "save",
			"audio: Melee audio, then play time, PreSaveAndQuit, settings, menu mode, the menu, SaveAndQuit");
		int audio = log.IndexOf("audio"), pre = log.IndexOf("pre"), save = log.IndexOf("save");
		Check(audio >= 0 && audio < pre && audio < save && log.IndexOf("play") < pre && pre < log.IndexOf("mode") && log.IndexOf("mode") < log.IndexOf("menu") && log.IndexOf("menu") < save,
			"audio: the stop is before PreSaveAndQuit and SaveAndQuit, and Terraria's order after it is unchanged");
	}

	static string Read(string common, params string[] parts)
	{
		string path = common;
		foreach (string part in parts)
			path = Path.Combine(path, part);
		return File.Exists(path) ? File.ReadAllText(path) : "";
	}

	static string Cut(string which, string check, string text, string needle)
		=> which == check ? text.Replace(needle, "") : text;

	static void Glue(string common, string which)
	{
		string tracker = Cut(which, "port", Read(common, "Input", "InputDeviceTracker.cs"), "public PromptDevice ForPort(int port) => port > 0 ? PromptDevice.Pad : Port0();");
		Check(tracker.Contains("public PromptDevice ForPort(int port) => port > 0 ? PromptDevice.Pad : Port0();"), "glue port: each port resolves its own device");
		string css = Read(common, "UI", "Css", "CssSystem.cs");
		int at = css.IndexOf("CssPainter.PortPrompt", StringComparison.Ordinal);
		string portPrompt = at < 0 ? "" : css.Substring(at, Math.Min(450, css.Length - at));
		portPrompt = Cut(which, "port", portPrompt, "int pad = p.PadIndex;");
		Check(portPrompt.Contains("int pad = p.PadIndex;") && !portPrompt.Contains("InputPrompts.LastPad"), "glue port: a hand's pad is its own, never the last pad used");
		string menuPad = Cut(which, "port", Read(common, "UI", "Prompts", "MenuPad.cs"), "InputPrompts.DeviceOfPort(port, pad)");
		Check(menuPad.Contains("InputPrompts.DeviceOfPort(port, pad)"), "glue port: the hand's context uses the pad it was given");

		string style = Cut(which, "family", Read(common, "UI", "Prompts", "PromptText.cs"), "public static void Invalidate() => _generation++;");
		Check(style.Contains("if (_seen == _generation && _touched != long.MinValue && now - _touched < 500)"), "glue family: the cache stays for half a second until the pad changes");
		Check(style.Contains("public static void Invalidate() => _generation++;"), "glue family: a pad change drops the cache");

		string prompts = Read(common, "UI", "Prompts", "InputPrompts.cs");
		prompts = Cut(which, "sample", prompts, "PromptStyle.Invalidate()");
		prompts = Cut(which, "keysalloc", prompts, "PromptKeyScan.Add(key)");
		Check(!prompts.Contains("GetPressedKeys("), "glue sample: the key scan builds no array");
		Check(prompts.Contains("PromptKeyScan.Begin(frame)"), "glue sample: one shared scan");
		Check(prompts.Contains("PromptStyle.Invalidate()"), "glue sample: a new last pad drops the family cache");
		Check(prompts.Contains("if (IsDown(key))") && prompts.Contains("PromptKeyScan.Add(key)"), "glue keys: each key is asked into the reused buffer");

		string order = Cut(which, "audio", Read(common, "Terrasmash", "SaveAndExitOrder.cs"), "stopAudio?.Invoke(); // menu-ab2-audio");
		int audioAt = order.IndexOf("stopAudio?.Invoke(); // menu-ab2-audio", StringComparison.Ordinal);
		int preAt = order.IndexOf("preSaveAndQuit?.Invoke()", StringComparison.Ordinal);
		Check(audioAt >= 0 && preAt > audioAt, "glue audio: Melee audio stops before PreSaveAndQuit");
		string pause = Read(common, "Terrasmash", "PauseMenuSystem.cs");
		pause = Cut(which, "audio", pause, "StopMeleeAudioNow,");
		pause = Cut(which, "pauseowner", pause, "DeviceOfPort(_ownerPort, _ownerPad)");
		int saveAt = pause.IndexOf("private static void SaveAndExitNow()", StringComparison.Ordinal);
		string saveBody = saveAt < 0 ? "" : pause.Substring(saveAt, Math.Min(1500, pause.Length - saveAt));
		int sAudio = saveBody.IndexOf("StopMeleeAudioNow,", StringComparison.Ordinal);
		int sPlay = saveBody.IndexOf("SteamedWraps.StopPlaytimeTracking();", StringComparison.Ordinal);
		int sPre = saveBody.IndexOf("SystemLoader.PreSaveAndQuit();", StringComparison.Ordinal);
		int sMode = saveBody.IndexOf("Main.menuMode = 10;", StringComparison.Ordinal);
		int sMenu = saveBody.IndexOf("Main.gameMenu = true;", StringComparison.Ordinal);
		int sSave = saveBody.IndexOf("WorldGen.SaveAndQuit();", StringComparison.Ordinal);
		Check(sAudio >= 0 && sPlay > sAudio && sPre > sPlay && sMode > sPre && sMenu > sMode && sSave > sMenu,
			"glue audio: Save and exit stops Melee audio, then Terraria's own steps");
		string fight = Cut(which, "audio", Read(common, "UI", "Css", "FightMusicSystem.cs"), "ResetFight(deferDisposal: false);");
		Check(fight.Contains("ResetFight(deferDisposal: false);") && fight.Contains("if (_quit)"), "glue audio: the fight song is disposed on this thread and does not start again");
		string melee = Read(common, "Audio", "MeleeAudioSystem.cs");
		Check(melee.Contains("if (_stoppedForQuit)") && melee.Contains("_out?.Stop();"), "glue audio: Melee's sound channel stops and stays stopped");
		string results = Read(common, "UI", "Results", "ResultsSystem.cs");
		Check(results.Contains("internal static void StopForQuit() => StopFanfare(now: true);"), "glue audio: the fanfare stops now");
		Check(css.Contains("internal static void StopMusicNow()"), "glue audio: the menu song stops now");

		Check(pause.Contains("MapForPad(_ownerPad)") && pause.Contains("DeviceOfPort(_ownerPort, _ownerPad)") && pause.Contains("OwnerContext()"),
			"glue pause: the pause line uses the owner's pad, device and family");

		if (which != null && which != "port" && which != "family" && which != "sample" && which != "audio" && which != "pauseowner" && which != "keysalloc")
			Check(false, "glue: unknown check " + which);
	}

	static int Main(string[] args)
	{
		Devices();
		Family();
		Keys();
		Audio();
		if (args.Length > 0 && Directory.Exists(args[0]))
			Glue(args[0], args.Length > 1 ? args[1] : null);
		Console.WriteLine($"MENU AB2 TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}
}
