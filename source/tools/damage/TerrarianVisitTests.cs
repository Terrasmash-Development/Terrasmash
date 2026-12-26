// SPDX-License-Identifier: GPL-3.0-or-later
// terravisit (graves-1225): a fighter's player in a world where no fighter can play. In multiplayer, and with an engine that could not start,
// the lockout of a fighter stayed on with no fighter: no inventory, items or map. He is the Terrarian there, for that visit only.
// Also the life after the panel's Terrarian -> fighter: a later re-creation (a teleport) must carry it.
using System;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.UI.Css;
using Game = Terraria.Main;

static class Program
{
	static int total, failed;
	static void Check(bool ok, string name) { total++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	static MeleePlayer Fresh(bool terrarian = false)
	{
		EngineDriver.Session = new EngineSession();
		EngineDriver.Partners = false;
		EngineDriver.FightersPlayHere = true;
		EngineDriver.GiveUpReason = null;
		EngineDriver.Selected = -1;
		MatchEnvironmentSystem.Match = false;
		Game.Chat.Clear();
		return new MeleePlayer { TerrarianSelected = terrarian, MeleeModeActive = !terrarian };
	}

	static void Visits()
	{
		var v = new TerrarianVisit();
		Check(!v.Enter(false, true) && !v.Active && !v.Saved(false), "a fighter in single player plays his fighter");
		Check(v.Enter(false, false) && v.Active, "a fighter in multiplayer is the Terrarian there");
		Check(!v.Saved(true), "the autosave of that visit still says fighter");
		Check(v.Enter(true, false) && v.Active && !v.Saved(true), "another server with the same character: still only a visit");
		Check(!v.Enter(true, true) && !v.Active, "back in single player: the fighter again");

		v = new TerrarianVisit();
		Check(v.Enter(true, false) && !v.Active && v.Saved(true), "the Terrarian by choice stays the Terrarian by choice in multiplayer");
		Check(v.Enter(true, true) && v.Saved(true), "and in single player");

		v = new TerrarianVisit();
		v.Begin();
		Check(!v.Saved(true), "no engine: the choice of a fighter is kept in the save");
		v.Chosen();
		Check(v.Saved(true), "the Terrarian picked by hand is saved");
	}

	static void Picks()
	{
		var mario = MeleeRoster.ByName("Mario");
		var p = Fresh(terrarian: true);
		EngineDriver.FightersPlayHere = false;
		p.SelectMeleeFighter(mario);
		Check(p.TerrarianSelected && !p.MeleeModeActive && EngineDriver.Selected < 0, "multiplayer: no pick turns the lockout on");
		EngineDriver.FightersPlayHere = true;
		p.SelectMeleeFighter(mario);
		Check(!p.TerrarianSelected && p.MeleeModeActive && EngineDriver.Selected == mario.Css, "single player: the pick works");
	}

	static void NoEngine()
	{
		var p = Fresh();
		EngineDriver.GiveUpReason = "melee_core.dll is not there";
		MatchEnvironmentSystem.Match = true;
		Check(!p.StandIn() && p.MeleeModeActive && Game.Chat.Count == 0, "a match is on: it ends by its own rules first");
		MatchEnvironmentSystem.Match = false;
		CssMatchStart.ScreenOpen = true;
		Check(!p.StandIn() && p.MeleeModeActive && Game.Chat.Count == 0, "a screen is open: asked again later");
		CssMatchStart.ScreenOpen = false;
		Check(p.StandIn() && p.TerrarianSelected && !p.MeleeModeActive, "no engine: the player is the Terrarian, not locked out");
		Check(!p.Saves(), "his saved choice is still the fighter");
		Check(Game.Chat.Count == 1 && Game.Chat[0].Contains("melee_core.dll is not there") && Game.Chat[0].Contains("Terrarian"), "one line says why");
		p.SelectMeleeFighter(MeleeRoster.ByName("Mario"));
		Check(!p.TerrarianSelected && p.MeleeModeActive, "a fighter picked again gets a new try");
		p.StandIn();
		p.SelectTerrarian();
		Check(p.Saves(), "the Terrarian picked by hand on that visit is the player's choice");
		p = Fresh();
		p.StandIn();
		p.BecomeCssTerrarian(false);
		Check(p.Saves(), "so is the one of the character screen's Start");
		p = Fresh();
		p.StandIn();
		EngineDriver.FightersPlayHere = false;
		p.SelectTerrarian();
		Check(!p.Saves(), "in multiplayer the panel's Terrarian is no choice (there is no other)");
	}

	/// <summary>P1 back from the panel's Terrarian: one engine step later the snapshot has his new life, so a carried re-creation is safe.</summary>
	static void LifeAfterTheHandOver()
	{
		var life = new MatchLife();
		MatchLife.SlotReader none = (int slot, out MeleeModesNative.MtbSlotMatch m, out float percent) => { m = default; percent = 0f; return false; };
		life.Keep(true, new MeleeModesNative.MtbSlotMatch { StocksLeft = 2 }, 87f, none, 1, 3, 150, 4);
		life.KeepWithoutSlot0(1, 3, 150, 4);
		Check(!life.TryGet(0, out _, out _), "the Terrarian took over: his old fighter's life is gone");
		life.Keep(true, new MeleeModesNative.MtbSlotMatch { StocksLeft = 3 }, 41f, none, 1, 7, 150, 4);
		Check(life.TryGet(0, out var sm, out float now) && sm.StocksLeft == 3 && now == 41f, "the picked fighter's life is there to carry");
	}

	static string Source(string name)
	{
		using var stream = typeof(Program).Assembly.GetManifestResourceStream(name);
		using var reader = new System.IO.StreamReader(stream);
		return reader.ReadToEnd().Replace("\r\n", "\n");
	}

	static string Between(string text, string from, string to)
	{
		int a = text.IndexOf(from, StringComparison.Ordinal);
		int b = a < 0 ? -1 : text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
		return b < 0 ? "" : text.Substring(a, b - a);
	}

	static bool InOrder(string text, params string[] parts)
	{
		int at = 0;
		foreach (string part in parts)
		{
			at = text.IndexOf(part, at, StringComparison.Ordinal);
			if (at < 0) return false;
			at += part.Length;
		}
		return true;
	}

	static void Wiring()
	{
		string mp = Source("MeleePlayer.cs");
		Check(Between(mp, "public override void SaveData(", "public override void LoadData(").Contains("= _visit.Saved(TerrarianSelected);"), "the save asks the visit");
		Check(InOrder(Between(mp, "public override void OnEnterWorld()", "public override void PreUpdate()"),
			"TerrarianSelected = _visit.Enter(TerrarianSelected, Main.netMode == NetmodeID.SinglePlayer);", "MeleeModeActive = !TerrarianSelected;", "_tellMultiplayer = _visit.Active;", "if (MeleeModeActive)"),
			"world entry decides who plays before the lockout can start");
		Check(!Between(mp, "public override void OnEnterWorld()", "public override void PreUpdate()").Contains("TellVisit("),
			"the multiplayer line is not written while the menu is still up (Terraria empties the chat as it closes)");
		Check(InOrder(Between(mp, "public override void PreUpdate()", "Input.Step("), "if (_tellMultiplayer && !Terraria.Main.gameMenu && Player.whoAmI == Terraria.Main.myPlayer)",
			"_tellMultiplayer = false;", "TellVisit(TerrarianVisit.MultiplayerNotice);"), "it is written once, on the first tick in the world");
		Check(InOrder(Between(mp, "public override void PreUpdate()", "Input.Step("), "EngineDriver.PreUpdate(this)", "if (EngineDriver.NeverPlayed && StandInForTheEngine())"),
			"an engine that never played hands the player over");

		string driver = Source("EngineDriver.cs");
		Check(driver.Contains("NeverPlayed => _gaveUp && !_playedHere;"), "NeverPlayed: a give-up in the middle of a session is not one");
		Check(Between(driver, "private static void NoteEngineLived()", "\t\t}\n").Contains("_playedHere |= _session.StepsSinceSpawn >= EngineSession.WarmupSteps;"), "a fighter past his warmup played");
		Check(Between(driver, "private static void ForgetAnotherWorld()", "private static EngineSession NewSession()").Contains("_playedHere = false;"), "a new world starts from zero");
		Check(Between(driver, "public static void ReleaseFighter()", "private static bool EnsureFighter(").Contains("_playedHere = false;"), "so does a new pick");
		Check(InOrder(driver, "private static void ReenterAfterGiveUp()", "_playedHere = false;", "MeleeCore.CloseCalls();"), "and a new try after a give-up");
		Check(InOrder(Between(driver, "public static void SelectFighter(int css)", "\t\t}\n"), "if (css != WantedCharKind)", "_playedHere = false;", "_selectedCharKind = css;"),
			"and a change of fighter: his own files may be the ones missing");

		string rejoin = Between(Source("EngineDriver.Selection.cs"), "public static bool RejoinLocal(", "private static uint _companionTick");
		Check(InOrder(rejoin, "if (ReplaceLocal(kind", "_session.LocalHandOverSeen = false;", "return true;"),
			"the hand-over ends when he is back: the next re-creation carries his life");

		Check(Between(Source("CharacterSelectState.cs"), "void Pick(MeleeRoster.Entry entry)", "Select(entry);").Contains("!EngineDriver.FightersPlayHere"),
			"the panel's button does nothing in multiplayer");
	}

	static int Main()
	{
		Visits();
		Picks();
		NoEngine();
		LifeAfterTheHandOver();
		Wiring();
		Console.WriteLine($"TERRAVISIT TESTS {total - failed}/{total}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

	static bool StandIn(this MeleePlayer p) => (bool)typeof(MeleePlayer).GetMethod("StandInForTheEngine", Hidden).Invoke(p, null);

	/// <summary>What SaveData writes for "terrarianSelected".</summary>
	static bool Saves(this MeleePlayer p) => ((TerrarianVisit)typeof(MeleePlayer).GetField("_visit", Hidden).GetValue(p)).Saved(p.TerrarianSelected);
}
