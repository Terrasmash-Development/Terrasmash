// SPDX-License-Identifier: GPL-3.0-or-later
// heldp1 (lote GG): while Terraria holds a fighter P1 (Shimmer above all), the engine partners keep playing on the path the
// Terrarian's partners use (slot 0 out, StepCompanions), P1 keeps his life and comes back where Terraria leaves him.
using System;
using System.Linq;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.Terrasmash;
using Terraria;

static class Program
{
	static int _checks, _failed;

	static void Check(bool ok, string what)
	{
		_checks++;
		if (ok)
			return;
		_failed++;
		Console.WriteLine("FAIL " + what);
	}

	static int Main()
	{
		Stepping();
		ComingBack();
		BehindScreens();
		Life();
		Wiring();
		Console.WriteLine($"HELDP1 TESTS {_checks - _failed}/{_checks}, failures {_failed}");
		return _failed == 0 ? 0 : 1;
	}

	static void Stepping()
	{
		var p = new Player();
		EngineDriver.Fresh();
		for (int i = 0; i < 3; i++)
			EngineDriver.HoldLocal(p);
		Check(EngineDriver.Detaches == 1, $"held: slot 0 leaves the engine once ({EngineDriver.Detaches})");
		Check(EngineDriver.Steps == 3, $"held: the partners get one step per tick ({EngineDriver.Steps} of 3)");
		Check(EngineDriver.LocalHeld, "held: the match knows P1 is held, not gone");

		EngineDriver.Fresh();
		EngineDriver.Partners = false;
		EngineDriver.HoldLocal(p);
		Check(EngineDriver.Detaches == 0 && !EngineDriver.LocalHeld, "held alone: nothing to keep going, the fighter stays as before");

		EngineDriver.Fresh();
		EngineDriver.DllCanDetach = false;
		EngineDriver.HoldLocal(p);
		Check(EngineDriver.Steps == 0 && !EngineDriver.LocalHeld, "a DLL without mtb_replace_slot: the match waits, as before");

		EngineDriver.Fresh();
		EngineDriver._session.LocalDetached = true;   // the Terrarian's slot, not a held fighter
		EngineDriver.HoldLocal(p);
		Check(!EngineDriver.LocalHeld && EngineDriver.Detaches == 0, "slot 0 out for the Terrarian is not a hold");

		EngineDriver.Fresh();
		EngineDriver.HoldLocal(p);
		EngineDriver._gaveUp = true;
		Check(!EngineDriver.LocalHeld, "an engine that gave up holds nobody");
	}

	static void ComingBack()
	{
		var p = new Player();
		EngineDriver.Fresh();
		Check(!EngineDriver.NeedsResyncNow(p), "free and in place: no re-creation");
		EngineDriver.HoldLocal(p);
		Check(EngineDriver.NeedsResyncNow(p), "let go without having moved: his fighter still has to come back");
		Check(EngineDriver.ResyncNow(p) && EngineDriver.Spawns == 1 && EngineDriver.Rejoins == 0,
			$"back from a hold: the carried re-creation, never a fresh fighter (spawns {EngineDriver.Spawns}, rejoins {EngineDriver.Rejoins})");

		EngineDriver.Fresh();
		EngineDriver._session.LocalHandOverSeen = true;   // a panel hand-over earlier in the match
		p.Feet = new(500f, 0f);
		Check(EngineDriver.NeedsResyncNow(p), "moved by Terraria: re-creation");
		Check(EngineDriver.ResyncNow(p) && EngineDriver.Rejoins == 1 && EngineDriver.Spawns == 0, "moved after a panel hand-over: unchanged");
	}

	static void BehindScreens()
	{
		var p = new Player();
		foreach (var (name, open) in new (string, Action<bool>)[]
		         {
			         ("the cursor", v => MeleeCursorSystem.Active = v),
			         ("the select screen", v => CharacterSelectSystem.IsOpen = v),
			         ("the stage select", v => StageSelectSystem.IsOpen = v),
		         })
		{
			EngineDriver.Fresh();
			EngineDriver.HoldLocal(p);
			open(true);
			EngineDriver.HoldLocal(p);
			EngineDriver.StepCompanions(p);   // the draw hook's step (TerrarianCompanions)
			Check(EngineDriver.Steps == 1, $"held behind {name}: the partners wait ({EngineDriver.Steps} steps)");
			open(false);
			EngineDriver.Fresh();
			open(true);
			Check(!EngineDriver.HeldBehindUi, $"nobody held: {name} does not stop the Terrarian's partners");
			open(false);
		}
	}

	static void Life()
	{
		var life = new MatchLife();
		MatchLife.SlotReader none = (int slot, out MeleeModesNative.MtbSlotMatch m, out float percent) => { m = default; percent = 0f; return false; };
		life.Keep(true, new MeleeModesNative.MtbSlotMatch { StocksLeft = 2 }, 87f, none, 1, 3, 150, 4);
		Check(life.Count == 1, "setup: P1's life is kept");
		life.KeepWithoutSlot0(1, 3, 150, 4, true);
		life.KeepWithoutSlot0(1, 3, 150, 4, true);
		Check(life.HasLife && life.Count == 1, $"held: P1's stocks and damage wait for him (slots kept {life.Count})");
		life.KeepWithoutSlot0(1, 3, 150, 4);
		Check(life.Count == 0, "the Terrarian takes over: slot 0's life goes, as before");
	}

	// ---------------------------------------------------------------- the rules that live in Terraria-bound files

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

	static void Wiring()
	{
		string held = Between(Source("MeleePlayer.cs"), "if (HostOwnsMovement)\n", "// Pin health");
		Check(held.Contains("if (EngineConfig.Enabled && !Player.dead) EngineDriver.HoldLocal(Player);"),
			"MeleePlayer.PreUpdate: a held, living P1 keeps the partners going");

		string driver = Source("EngineDriver.cs");
		Check(driver.Contains("if (!createdThisTick && !HostBodyLent && NeedsResync(p))") && driver.Contains("if (!Resync(p))"),
			"EngineDriver.PreUpdate: the re-creation at the feet goes through NeedsResync / Resync");

		string selection = Source("EngineDriver.Selection.cs");
		Check(Between(selection, "public static bool DetachLocal()", "public static bool RejoinLocal").Contains("_session.LocalHeld = false;"),
			"DetachLocal: the panel's Terrarian taken during a hold is the Terrarian, not a held fighter");
		Check(Between(selection, "public static bool RejoinLocal", "private static uint _companionTick").Contains("_session.LocalHeld = false;"),
			"RejoinLocal: a fighter back in slot 0 is not held");
		Check(Between(selection, "public static void StepCompanions(Player p)", "_session.Step(default, ").Contains("HeldBehindUi"),
			"StepCompanions: the draw hook's step also waits behind the screens");

		string session = Source("EngineSession.cs");
		Check(Between(session, "private bool InitFresh()", "int rc = MeleeCore.Reset();").Contains("LocalHeld = false;"),
			"EngineSession: a new session holds nobody");

		string modes = Source("MeleeModes.cs");
		Check(Between(modes, "if (s?.LocalDetached == true)", "return true;").Contains("KeepWithoutSlot0((int)AppliedRules, s.CharKind, _createdHp, _createdStocks, s.LocalHeld)"),
			"MeleeModes: a held P1's life is kept while the partners' is refreshed");

		string referee = Between(Source("CpuDummies.cs"), "private static void AfterStep(Player p, EngineSession s)", "private static CpuDummyRules.SlotRead Read(");
		int wait = referee.IndexOf("if (s.LocalHeld)", StringComparison.Ordinal);
		Check(wait >= 0 && wait < referee.IndexOf("_referee.Step(", StringComparison.Ordinal), "the CPU referee gives no verdict while P1 is held");

		string match = Source("TerrasmashMatch.cs");
		Check(Between(match, "private static void JudgeAnchorFight(EngineSession s)", "AnchorFightRules.Judge(").Contains("s.LocalHeld"),
			"the anchor fight is not judged without its held P1");
		Check(Between(match, "private static void CountDeadTime(EngineSession s)", "LocalRespawn.CountDeadStep(").Contains("if (slot == 0 && s.LocalHeld) continue;"),
			"P1's dead-time clock is not reset while he is held");
		Check(Between(match, "private static void CountClock(Player p)", "MatchOver(").Contains("!EngineDriver.LocalHeld"),
			"TIME! waits for the held P1");

		string rush = Between(Source("BossRushSystem.cs"), "private static void BeginRound(int stageIndex)", "MeleeModes.BossRushNewRound(");
		Check(rush.Contains("(EngineDriver.Active(p) || EngineDriver.LocalHeld)"), "Boss Rush: a new round resets the slots while P1 is held too");

		string hits = Between(Source("HitBridgePlayer.cs"), "public override bool ImmuneTo(", "if (!HitBridge.Owns(Player))");
		Check(hits.Contains("EngineDriver.LocalHeld") && hits.Contains("HostOwnsMovement") && hits.Contains("return true;"),
			"a held P1 takes no hit (and so spends no life)");
	}
}
