// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Hud;
using Terraria;

namespace Terraria
{
	public class Player { }
	public static class Main { public static Player LocalPlayer = new(); }
}
namespace Terraria.ModLoader
{
	public class Logger { public void Info(string s) { } }
	public static class ModContent { public static T GetInstance<T>() where T : class => null; }
}
namespace MeleeTerraria
{
	public class MeleeTerraria { public global::Terraria.ModLoader.Logger Logger = new(); }
}
namespace MeleeTerraria.Common.Engine
{
	public static class EngineDriver { public static bool LocalHeld; }
}
namespace MeleeTerraria.Common.UI.Css
{
	public static class CssMatchStart { public static bool HudVisible; }
}
namespace MeleeTerraria.Common.UI.Results
{
	public static class ResultsSystem { public static bool Active; }
}
namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>Only what HudPanel.cs names of the painter's class.</summary>
	public sealed class HudPlayer
	{
		public bool Stamina;
		public readonly HudDamagePanel Panel = new();
		public readonly HudStockRow Stocks = new();
	}
	/// <summary>The HUD's side of the clock, as HudSystem.TickEngine does it: the real HudClock and HudClockRule.</summary>
	public static class HudSystem
	{
		public static readonly HudClock Clock = new();
		private static int _goStep = -1;
		private static bool _fresh, _timerOn;
		private static uint _frame;

		public static bool TimerRunning => _timerOn;
		public static bool ClockEnabled => Clock.Enabled;
		public static uint ClockFrameCount => Clock.FrameCount;
		public static bool TimeOut => Clock.TimeOut;

		/// <summary>A creation with a fresh life: the clock starts again. lockGo: the engine's start lock (0 = none).</summary>
		public static void Creation(int limit, int lockGo)
		{
			Clock.Start((uint)limit);
			_goStep = HudClockRule.FirstTickStep(lockGo);
			_timerOn = false;
			_fresh = true;
			_frame = 0;
		}

		public static void Step()
		{
			_frame++;
			if (_fresh) { _fresh = false; return; }
			if (!_timerOn)
				_timerOn = HudClockRule.Runs(_goStep, 0, 0, _frame, CssMatchStart.HudVisible);
			if (_timerOn)
				Clock.Tick();
		}
	}
}
namespace MeleeTerraria.Common.Terrasmash
{
	public enum ArenaKind { MapAnchor }
	public enum TerrasmashMode { Time }
	public static class TerrasmashModes { public static ArenaKind Arena(TerrasmashMode m) => ArenaKind.MapAnchor; }
	public static partial class TerrasmashSystem
	{
		private static TerrasmashMode Mode => TerrasmashMode.Time;
		public static int Overs;
		public static uint OverAtHudFrame;
		public static int OverAtStep, Steps;

		private static void MatchOver(Player p, string notice, string why)
		{
			Overs++;
			OverAtHudFrame = HudSystem.ClockFrameCount;
			OverAtStep = Steps;
		}

		/// <summary>A new TIME match, as Begin leaves it.</summary>
		public static void Fresh(int limit)
		{
			Timer.Start(limit);
			_clockStarted = false;
			_timeUp = _timeUpSaid = false;
			Overs = Steps = OverAtStep = 0;
			OverAtHudFrame = 0;
			EngineDriver.LocalHeld = false;
		}

		/// <summary>One engine step: the HUD's subscriber first, then this class's (the order of their AfterStep).</summary>
		public static void Step(bool hud)
		{
			Steps++;
			if (hud)
				HudSystem.Step();
			if (ClockRunning)
				CountClock(Main.LocalPlayer);
		}
	}
}

internal static class TimeUpTests
{
	private static int _passed, _failed;

	private static void Check(bool ok, string name)
	{
		if (ok) _passed++;
		else { _failed++; Console.WriteLine("FAIL " + name); }
	}

	private static void Steps(int n, bool hud = true)
	{
		for (int i = 0; i < n; i++) TerrasmashSystem.Step(hud);
	}

	private static int Main_()
	{
		const int L = 3, F = 60 * L;

		// Match Start Countdown off: the clock is armed before the first creation, which the HUD does not count.
		TerrasmashSystem.Fresh(L);
		CssMatchStart.HudVisible = true;
		HudSystem.Creation(L, lockGo: 0);
		TerrasmashSystem.StartClock();
		Steps(F + 180);
		Check(TerrasmashSystem.Overs == 1, $"countdown off: TIME! once (got {TerrasmashSystem.Overs})");
		Check(TerrasmashSystem.OverAtHudFrame == F, $"countdown off: at the HUD's 0:00.00 (HUD frame {TerrasmashSystem.OverAtHudFrame}, want {F})");

		// The countdown as it is by default: Melee's lock of 84 steps, the HUD visible one step after the timer's first tick.
		TerrasmashSystem.Fresh(L);
		CssMatchStart.HudVisible = false;
		HudSystem.Creation(L, lockGo: 84);
		Steps(84);
		TerrasmashSystem.StartClock();
		Steps(40);
		CssMatchStart.HudVisible = true;
		Steps(F + 180);
		Check(TerrasmashSystem.Overs == 1 && TerrasmashSystem.OverAtHudFrame == F, $"countdown on: TIME! once at HUD frame {F} (got {TerrasmashSystem.Overs} at {TerrasmashSystem.OverAtHudFrame})");

		// P1 is held by Terraria (shimmer) across the last frame: TIME! when he is back.
		TerrasmashSystem.Fresh(L);
		CssMatchStart.HudVisible = true;
		HudSystem.Creation(L, lockGo: 0);
		TerrasmashSystem.StartClock();
		Steps(F - 30);
		EngineDriver.LocalHeld = true;
		Steps(200);
		Check(TerrasmashSystem.Overs == 0, "held P1: TIME! waits");
		EngineDriver.LocalHeld = false;
		Steps(1);
		Check(TerrasmashSystem.Overs == 1, $"held P1: TIME! on the step he is back (got {TerrasmashSystem.Overs})");
		Steps(200);
		Check(TerrasmashSystem.Overs == 1, "held P1: TIME! only once");

		// A fresh life mid-match (another fighter picked): the HUD's clock starts again and the match ends when IT reads zero.
		TerrasmashSystem.Fresh(L);
		CssMatchStart.HudVisible = true;
		HudSystem.Creation(L, lockGo: 0);
		TerrasmashSystem.StartClock();
		Steps(100);
		HudSystem.Creation(L, lockGo: 0);
		Steps(F + 180);
		Check(TerrasmashSystem.Overs == 1 && TerrasmashSystem.OverAtHudFrame == F, $"HUD clock restarted: TIME! once at its 0:00.00 (got {TerrasmashSystem.Overs} at {TerrasmashSystem.OverAtHudFrame})");

		// Without the HUD's timer (the C# fighter): this class's own count, exactly 60 per second.
		TerrasmashSystem.Fresh(L);
		CssMatchStart.HudVisible = true;
		HudSystem.Creation(0, lockGo: 0);
		TerrasmashSystem.StartClock();
		Steps(F + 180, hud: false);
		Check(TerrasmashSystem.Overs == 1 && TerrasmashSystem.OverAtStep == F, $"own clock: TIME! at step {F} (got {TerrasmashSystem.Overs} at {TerrasmashSystem.OverAtStep})");

		// No time limit: never.
		TerrasmashSystem.Fresh(0);
		HudSystem.Creation(0, lockGo: 0);
		TerrasmashSystem.StartClock();
		Steps(600);
		Check(TerrasmashSystem.Overs == 0, "no limit: no TIME!");

		Console.WriteLine($"TEST {(_failed == 0 ? "PASS" : "FAIL")}: {_passed} passed, {_failed} failed");
		return _failed == 0 ? 0 : 1;
	}

	private static int Main(string[] args) => Main_();
}
