// SPDX-License-Identifier: GPL-3.0-or-later
// Melee menu sounds on the screens that pause the world and across menu audio sessions (MeleeAudioSystem.cs).
using System;
using MeleeTerraria.Common.Audio;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

static class MenuAudioTests
{
	static MeleeAudioSystem _sys;
	static int _failed, _run;

	static void Check(bool ok, string what)
	{
		_run++;
		if (ok) return;
		_failed++;
		Console.WriteLine("TEST FAIL " + what);
	}

	/// <summary>One Main.DoUpdate: UpdateUI always runs; the engine step and PostUpdateEverything only with the world going.</summary>
	static void Frame(int count = 1)
	{
		for (int i = 0; i < count; i++)
		{
			bool paused = CssMatchStart.ScreenOpen || PauseMenuSystem.Busy || StageSelectSystem.IsOpen;
			_sys.UpdateUI(null);
			if (paused) continue;
			if (EngineDriver.Session?.HasFighter == true) Native.Step();
			_sys.PostUpdateEverything();
		}
	}

	/// <summary>Presses one menu button; how many sounds started within two frames.</summary>
	static int Press()
	{
		int before = Native.Heard.Count;
		_sys.PlayMenuSound(2);
		Frame(2);
		return Native.Heard.Count - before;
	}

	static void Fresh()
	{
		Native.Clear();
		MeleeAudioFiles.PendingChecks = 0;
		MeleeAudioFiles.Bad = null;
		EngineDriver.Session = null;
		CssMatchStart.ScreenOpen = PauseMenuSystem.Busy = StageSelectSystem.IsOpen = false;
		_sys = new MeleeAudioSystem();
		_sys.Load();
	}

	static EngineSession Fight()
	{
		var s = new EngineSession();
		s.Start("", "");
		s.HasFighter = true;
		EngineDriver.Session = s;
		Frame();
		return s;
	}

	/// <summary>Pause menu and stage select: the world is paused and CssMatchStart.ScreenOpen is false.</summary>
	static void HeldScreens()
	{
		foreach (string screen in new[] { "pause menu", "stage select" })
		{
			void Set(bool open)
			{
				if (screen == "pause menu") PauseMenuSystem.Busy = open;
				else StageSelectSystem.IsOpen = open;
			}

			Fresh();
			Fight();
			Set(true);
			for (int i = 1; i <= 5; i++)
				Check(Press() == 1, $"{screen}: press {i} sounds at once");
			int before = Native.Heard.Count;
			Set(false);
			Frame(3);
			Check(Native.Heard.Count == before, $"{screen}: nothing comes out in a burst on resume");

			// A fight voice in progress: it moves only while a menu sound keeps the mixer running.
			Fresh();
			Fight();
			Native.FightVoice = 1000;
			Set(true);
			Frame(120);
			Check(Native.FightVoice == 1000, $"{screen}: without a menu sound the fight's voice does not advance");
			Press();
			Frame(600);
			int left = Native.FightVoice;
			Check(left < 1000 && left >= 1000 - 61, $"{screen}: one menu sound advances the fight's voice at most 1 s ({1000 - left})");
			Frame(300);
			Check(Native.FightVoice == left, $"{screen}: after the menu sound the fight's voice waits");
			Set(false);
			Frame(10);
			Check(Native.FightVoice == left - 10, $"{screen}: the fight's voice goes on after the screen");
		}

		// The character select (and the results) keep the mixer running all the time, as before.
		Fresh();
		Fight();
		Native.FightVoice = 1000;
		CssMatchStart.ScreenOpen = true;
		Frame(200);
		Check(Native.FightVoice == 800, "character select: the mixer runs every frame");
		// ... and a sound still playing when it hands over to the stage select finishes there.
		CssMatchStart.ScreenOpen = false;
		StageSelectSystem.IsOpen = true;
		Frame(200);
		Check(Native.FightVoice <= 800 - 59 && Native.FightVoice >= 800 - 61, "stage select after the character select: the tail finishes");
	}

	/// <summary>A sound that could not start in time is dropped; a short wait for the bank check is not.</summary>
	static void LateSounds()
	{
		Fresh();
		MeleeAudioFiles.Bad = "bank";
		Fight();
		CssMatchStart.ScreenOpen = true;
		for (int i = 0; i < 80; i++) { _sys.PlayMenuSound(2); Frame(); }
		Frame(60);
		// The channel comes up later: a new fight session.
		MeleeAudioFiles.Bad = null;
		CssMatchStart.ScreenOpen = false;
		Fight();
		Frame(3);
		Check(Native.Heard.Count == 0, $"late sounds are dropped ({Native.Heard.Count} came out)");

		Fresh();
		MeleeAudioFiles.PendingChecks = 10;
		CssMatchStart.ScreenOpen = true;
		_sys.PlayMenuSound(2);
		Frame(12);
		Check(Native.Heard.Count == 1, "a sound that waited a few frames for the bank check still plays");
	}

	/// <summary>A Terrarian's menu (no fighter: generation 0) in a second world; a failed start is not retried each frame.</summary>
	static void SecondVisit()
	{
		Fresh();
		CssMatchStart.ScreenOpen = true;
		Frame();
		Check(Press() == 1, "Terrarian, first visit: the menu sounds");
		for (int visit = 2; visit <= 3; visit++)
		{
			CssMatchStart.ScreenOpen = false;
			_sys.OnWorldUnload();
			_sys.OnWorldLoad();
			CssMatchStart.ScreenOpen = true;
			Frame();
			Check(Press() == 1, $"Terrarian, visit {visit} after Save and exit: the menu sounds");
		}
		Check(Native.Inits == 3, $"one init per menu session ({Native.Inits})");

		Fresh();
		Native.InitResult = -3;
		CssMatchStart.ScreenOpen = true;
		Frame(200);
		Check(Native.Inits == 1 && Native.Starts == 1, $"a failed init is not retried every frame ({Native.Inits} inits)");

		Fresh();
		Native.StartFails = true;
		CssMatchStart.ScreenOpen = true;
		Frame(200);
		Check(Native.Starts == 1, $"a failed engine start is not retried every frame ({Native.Starts} starts)");
	}

	/// <summary>Terrarian menu, then a fighter, then Terrarian again in the same world.</summary>
	static void BackToTerrarian()
	{
		Fresh();
		CssMatchStart.ScreenOpen = true;
		Frame();
		Check(Press() == 1, "menu before any fighter");
		for (int round = 1; round <= 2; round++)
		{
			CssMatchStart.ScreenOpen = false;
			EngineSession fight = Fight();
			Check(Press() == 1, "in the fight");
			fight.Shutdown(); // EngineDriver.ReleaseFighter
			EngineDriver.Session = null;
			CssMatchStart.ScreenOpen = true;
			Frame();
			Check(Press() == 1, $"menu after switching back to Terrarian (round {round})");
		}
		int starts = Native.Starts;
		Frame(200);
		Check(Native.Starts == starts, "a live menu session is not booted again");
	}

	static int Main()
	{
		HeldScreens();
		LateSounds();
		SecondVisit();
		BackToTerrarian();
		Console.WriteLine($"TEST menuaudio: {_run - _failed}/{_run} ok");
		return _failed == 0 ? 0 : 1;
	}
}
