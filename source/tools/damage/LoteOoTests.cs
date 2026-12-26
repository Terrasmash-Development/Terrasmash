// SPDX-License-Identifier: GPL-3.0-or-later
// S21 lote OO: small pending faults (menu during Ready/GO, Sudden Death, match numbers, engine turned off, CPU memory, Terrarian).
// Argument: the mod's source folder (the wiring inside Terraria-bound files is checked in their text).
using LoteOo;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Results;

namespace LoteOo
{
	public static class Log { public static readonly List<string> Calls = new(); }
	public static partial class CssHost
	{
		public static readonly CssCountdown Countdown = new();
		public static class TerrasmashSystem { public static void StartClock() => Log.Calls.Add("clock"); }
		public static void Open() => CutCountdown();
	}
	public static partial class ResultsHost
	{
		public static readonly SuddenDeathRules SuddenDeath = new();
		public static bool SuddenDeathCreationPending, _suddenDeathSettled, _suddenDeathStarted;
		public static class SuddenDeathTracker { public static void Reset() => Log.Calls.Add("tracker"); }
		public static void Begin() => NewMatch();
	}
	public enum ArenaKind { World, MapAnchor }
	public static partial class MatchHost
	{
		public sealed class Player { public int whoAmI; }
		public sealed class ModesConfig { public int Stocks = 4, TimeLimitSeconds, StaminaHp = 150; }
		public sealed class TerrasmashMatchPlan { public int Stocks = -1, TimeLimitSeconds = -1; }
		public static class Main { public static Player LocalPlayer = new(); }
		public static class CssSystem { public static bool StopRoundCountdown() { Log.Calls.Add("countdown"); return true; } }
		public static class ResultsSystem { public static void EngineOff() => Log.Calls.Add("results"); }
		public static class EngineDriver
		{
			public static int WantedCharKind = 7;
			public static void ReleaseFighter() { Log.Calls.Add("release"); WantedCharKind = 8; }
			public static void SelectFighter(int css) { WantedCharKind = css; Log.Calls.Add("select " + css); }
		}
		public static class TerrarianStock { public static bool Active; }
		public static class HitBridge { public static void Reset() => Log.Calls.Add("bridge"); }
		public static class MeleeModes { public static bool AnchorActive; public static void ReleaseLocal() => Log.Calls.Add("local"); }
		public static class TerrasmashModes { public static ArenaKind Arena(ArenaKind mode) => mode; }
		public static ArenaKind Mode;
		private static bool _engineWasOn;
		public static void FinishMatch(Player p, string why) { Log.Calls.Add("finish"); MeleeModes.AnchorActive = false; Mode = ArenaKind.World; }
		public static void EndMatch(string why) { Log.Calls.Add("end"); TerrarianStock.Active = false; }
		public static void Reset() { Log.Calls.Add("reset"); _engineWasOn = false; }
		public static void Tick(bool engine) => WatchEngineSwitch(engine);
		public static void Latch(TerrasmashMatchPlan plan, ModesConfig cfg) => LatchNumbers(plan, cfg);
	}
}

static class LoteOoTests
{
	static int checks, failed;
	static void Check(bool ok, string what)
	{
		checks++;
		if (ok) return;
		failed++;
		Console.WriteLine("FAIL " + what);
	}

	static string root;
	static string Source(string path) => File.ReadAllText(Path.Combine(root, path)).Replace("\r\n", "\n");
	static string Between(string s, string from, string to)
	{
		int a = s.IndexOf(from, StringComparison.Ordinal);
		if (a < 0) return "";
		int b = s.IndexOf(to, a + from.Length, StringComparison.Ordinal);
		return b < 0 ? "" : s[a..b];
	}
	static bool Did(params string[] calls) => calls.All(Log.Calls.Contains);

	static int Main(string[] args)
	{
		root = args[0];
		Countdown();
		SuddenDeathReset();
		Numbers();
		EngineOff();
		Terrarian();
		Console.WriteLine(failed == 0 ? $"TEST PASS lote OO ({checks} checks)" : $"TEST FAIL lote OO ({failed} of {checks})");
		return failed == 0 ? 0 : 1;
	}

	static void Countdown()
	{
		var c = CssHost.Countdown;
		foreach (int ticks in new[] { 0, 1, 40, 84 })
		{
			Log.Calls.Clear();
			c.Start();
			for (int i = 0; i < ticks; i++) c.Step();
			CssHost.Open();
			Check(Did("clock") && !c.Running, $"a screen over Ready after {ticks} frames arms the match clock");
		}
		Log.Calls.Clear();
		c.Start();
		bool input = false;
		while (!input) input = (c.Step() & CountdownCue.InputOn) != 0;
		CssHost.Open();
		CssHost.Open();
		Check(Log.Calls.Count == 0, "after GO (the clock already armed) or without a countdown nothing is armed again");
		string css = Source("Common/UI/Css/CssSystem.cs");
		Check(Between(css, "public static bool Open(string reason", "IMeleeMatchSetup setup").Contains("CutCountdown();")
			&& Between(css, "private static bool OpenMenuCore(", "_menuSetup = SetupForMenu();").Contains("CutCountdown();"),
			"the character screen and the mode menu cut the countdown through it");
	}

	static void SuddenDeathReset()
	{
		var players = new[] { new ResultPlayer { Port = 0, Present = true }, new ResultPlayer { Port = 1, Present = true } };
		foreach (var p in players) p.Stocks = 1;
		Check(ResultsHost.SuddenDeath.Begin(players, Standings.Rules.Stock, false) && ResultsHost.SuddenDeath.Active, "a tie starts Sudden Death");
		ResultsHost.SuddenDeathCreationPending = ResultsHost._suddenDeathStarted = true;
		ResultsHost.Begin();
		Check(!ResultsHost.SuddenDeath.Active && !ResultsHost.SuddenDeathCreationPending && !ResultsHost._suddenDeathStarted
			&& !ResultsHost.SuddenDeath.Participants.Any(x => x), "a new match starts without the old Sudden Death (stocks and clock are the match's)");
		Check(Between(Source("Common/Terrasmash/TerrasmashMatch.cs"), "public static void Begin(TerrasmashMatchPlan plan)", "switch (Mode)").Contains("ResultsSystem.NewMatch();"),
			"Begin resets it");
	}

	static void Numbers()
	{
		MatchNumbers.Release();
		var cfg = new MatchHost.ModesConfig { Stocks = 4, TimeLimitSeconds = 0, StaminaHp = 150 };
		MatchHost.Latch(new MatchHost.TerrasmashMatchPlan { Stocks = 2, TimeLimitSeconds = 180 }, cfg);
		Check(cfg.Stocks == 4 && cfg.TimeLimitSeconds == 0 && cfg.StaminaHp == 150, "the player's ModesConfig is never written");
		cfg.Stocks = 9; cfg.TimeLimitSeconds = 30; cfg.StaminaHp = 300;   // Mod Configuration, mid-match
		Check(MatchNumbers.Stocks(cfg.Stocks) == 2 && MatchNumbers.TimeLimit(cfg.TimeLimitSeconds) == 180 && MatchNumbers.StaminaHp(cfg.StaminaHp) == 150,
			"a change mid-match does not reach the match");
		var saved = MatchNumbers.Save();
		MatchHost.Latch(new MatchHost.TerrasmashMatchPlan(), cfg);
		Check(MatchNumbers.Stocks(1) == 9 && MatchNumbers.StaminaHp(1) == 300, "the next match takes them; a plan without numbers takes the player's");
		MatchNumbers.Restore(saved);
		Check(MatchNumbers.Stocks(1) == 2, "a failed staged start gives the numbers back");
		MatchNumbers.Release();
		Check(MatchNumbers.Stocks(cfg.Stocks) == 9 && MatchNumbers.StaminaHp(cfg.StaminaHp) == 300, "without a match, the player's own");
		string match = Source("Common/Terrasmash/TerrasmashMatch.cs"), modes = Source("Common/Modes/MeleeModes.cs");
		Check(!match.Contains("cfg.Stocks =") && !match.Contains("cfg.TimeLimitSeconds ="), "nothing writes the match's numbers into ModesConfig");
		Check(modes.Contains("MatchNumbers.Stocks(cfg?.Stocks") && modes.Contains("MatchNumbers.TimeLimit(cfg?.TimeLimitSeconds")
			&& modes.Contains("MatchNumbers.StaminaHp(cfg?.StaminaHp") && Source("Common/UI/Hud/HudSystem.cs").Contains("MatchNumbers.TimeLimit(mc?.TimeLimitSeconds"),
			"the engine's creations and the HUD's clock read the match's numbers");
		Check(Between(match, "switch (Mode)\n\t\t\t{\n\t\t\t\tcase TerrasmashMode.Terrasmash:", "match begins: ").Contains("LatchNumbers(plan, cfg);")
			&& Between(match, "private static void OnAnchorChanged(bool active)", "Timer.Start(").Contains("LatchNumbers(null, cfg);"),
			"the numbers are taken when the match starts");
	}

	static void EngineOff()
	{
		void Run(bool arena, bool anchor, bool terrarian)
		{
			MatchHost.Reset();
			MatchHost.Mode = arena ? ArenaKind.MapAnchor : ArenaKind.World;
			MatchHost.MeleeModes.AnchorActive = anchor;
			MatchHost.TerrarianStock.Active = terrarian;
			MatchHost.EngineDriver.WantedCharKind = 7;
			Log.Calls.Clear();
			MatchHost.Tick(true);
			Check(Log.Calls.Count == 0, "the engine on: nothing happens");
			MatchHost.Tick(false);
		}
		Run(true, true, false);
		Check(Did("countdown", "results", "bridge", "release", "finish", "local", "reset") && !MatchHost.MeleeModes.AnchorActive
			&& MatchHost.EngineDriver.WantedCharKind == 7, "an original mode's match ends clean and the fighter pick stays: " + string.Join(",", Log.Calls));
		Check(Log.Calls.IndexOf("release") < Log.Calls.IndexOf("finish"), "the engine's fighters go before the arena does");
		int count = Log.Calls.Count;
		MatchHost.Tick(false);
		MatchHost.Tick(false);
		Check(Log.Calls.Count == count, "it ends once");
		Run(false, true, false);
		Check(Did("finish", "reset"), "key G's arena in Terrasmash goes too");
		Run(false, false, false);
		Check(Did("release", "reset") && !Log.Calls.Contains("finish"), "Terrasmash without an arena: the fighters go, nobody is moved");
		Run(true, true, true);
		Check(Did("end", "reset") && !Log.Calls.Contains("finish"), "a Terrarian Stock ends through its own finish (P1 goes back)");
		MatchHost.Reset();
		Log.Calls.Clear();
		MatchHost.Tick(false);
		Check(Log.Calls.Count == 0, "a world entered with the engine off: nothing to end");
		Check(Between(Source("Common/Terrasmash/TerrasmashMatch.cs"), "public override void PostUpdateEverything()", "private static void WatchEngineSwitch")
			.Contains("WatchEngineSwitch(EngineConfig.Enabled);"), "the switch is watched every tick");
	}

	static void Terrarian()
	{
		var seek = new TerrarianSeek();
		object plan = new(), session = new();
		bool Latch()
		{
			seek.Sync(plan, session, 1);
			return seek.Step(1, 0, 80) && seek.Step(1, 200, 80);
		}
		// dx 200 only keeps a search that was already on: it is what a forgotten latch must answer false to
		Check(Latch() && seek.Step(1, 200, 80), "the search for a way down stays while the CPU is above");
		foreach (var (what, p, s, n) in new (string, object, object, int)[] { ("match", new(), session, 1), ("world", plan, new(), 1), ("creation", plan, session, 2) })
		{
			Check(Latch(), "latched");
			seek.Sync(p, s, n);
			Check(!seek.Step(1, 200, 80), "a new " + what + " forgets the search");
		}
		Check(Latch(), "latched");
		seek.Forget(1);
		Check(!seek.Step(1, 200, 80), "a lost life forgets the search");
		string cpu = Source("Common/Engine/TerrarianCpu.cs");
		Check(cpu.Contains("Seek.Sync(plan, s, s.Spawns);") && cpu.Contains("Seek.Forget(i);") && cpu.Contains("Seek.Step(i, delta.X, delta.Y)"),
			"TerrarianCpu uses it");

		Check(TerrarianStockRules.Refusal(true, true, true, true, true, true) == null, "nothing wrong: no reason");
		var reasons = new HashSet<string>();
		for (int i = 0; i < 6; i++)
		{
			var f = Enumerable.Range(0, 6).Select(j => j != i).ToArray();
			reasons.Add(TerrarianStockRules.Refusal(f[0], f[1], f[2], f[3], f[4], f[5]) ?? "");
		}
		Check(reasons.Count == 6 && !reasons.Contains(""), "every refusal of a Stock start has its own reason");
		Check(Source("Common/UI/Css/CssSystem.cs").Contains("Log(\"Stock start refused: \" + (cannot ?? detail));"), "the log carries it");

		string view = Source("Common/Camera/TerrarianView.cs");
		int guard = view.IndexOf("if (s == null) return", StringComparison.Ordinal);
		Check(guard > 0 && guard < view.IndexOf("s.IsPlanned(i)", StringComparison.Ordinal), "TerrarianView: no session, P1 alone is framed");
		string stock = Source("Common/Terrasmash/TerrarianStock.cs");
		// A fighter's match confirmed over a Terrarian Stock in progress: the old one ends before the new arena is built.
		string finish = Between(Source("Common/Terrasmash/StageSelectSystem.cs"), "plan.StageTimeSet = ", "MeleeModes.PlaceAnchor(");
		int ends = finish.IndexOf("if (TerrarianStock.Active && !(plan.Port0IsTerrarian && plan.Mode == TerrasmashMode.Stock))\n\t\t\t\t\tTerrasmashSystem.EndMatch(", StringComparison.Ordinal);
		Check(ends > 0 && ends < finish.IndexOf("FinalDestinationWorld.RemoveIfPlaced(", StringComparison.Ordinal), "a new match ends the Terrarian's Stock first");
		string begin = Between(Source("Common/Terrasmash/TerrasmashMatch.cs"), "public static void Begin(TerrasmashMatchPlan plan)", "switch (Mode)");
		Check(begin.Contains("LocalRespawn.ResetSearch();") && begin.Contains("_aloneReady = false;"), "a new match owes no respawn of the one before");
		Check(Between(Source("Common/Modes/MeleeModes.cs"), "bool playerStock =", ";").Contains("TerrasmashSystem.Mode =="), "an ended Stock's plan gives no stocks");
		Check(Between(stock, "internal static void Finish()", "if (!Active) return;").Contains("Hitting = 0;")
			&& Between(stock, "public override void OnWorldUnload()", "\n").Contains("Hitting = 0;"), "Hitting goes back to 0 with the match and the world");
	}
}
