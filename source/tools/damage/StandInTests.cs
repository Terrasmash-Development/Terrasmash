// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Reflection;
using MeleeTerraria.Common.BossRush;

// Boss Rush with partners: P1 out of lives, the bosses went for the place where P1's fighter was last KO'd (BossRushStandIn).
static class StandInTests
{
	static int _passed, _failed;

	static void Check(string what, bool ok, string detail = "")
	{
		if (ok) _passed++; else _failed++;
		Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "  [" + detail + "]" : "")}");
	}

	static int Main()
	{
		Who();
		Place();
		Loan();
		Wiring();
		Console.WriteLine(_failed == 0 ? $"TEST PASS: {_passed} checks" : $"TEST FAIL: {_failed} of {_passed + _failed} checks");
		return _failed == 0 ? 0 : 1;
	}

	static void Who()
	{
		Check("P1 out of lives in a run", BossRushStandIn.LocalOut(true, true, 0));
		Check("P1 KO'd with lives left is coming back", !BossRushStandIn.LocalOut(true, true, 1));
		Check("P1 standing", !BossRushStandIn.LocalOut(true, false, 0) && !BossRushStandIn.LocalOut(true, false, 3));
		Check("no run", !BossRushStandIn.LocalOut(false, true, 0));

		int P(int current, params bool[] standing) => BossRushStandIn.Partner(current, standing);
		Check("the first partner standing", P(-1, false, false, true, true) == 2);
		Check("the same partner while it stands", P(3, false, true, true, true) == 3);
		Check("that one falls: the next one standing", P(3, false, true, true, false) == 1);
		Check("P1 itself is never the partner", P(0, true, false, true, false) == 2 && P(-1, true, false, false, false) == -1);
		Check("nobody standing", P(2, false, false, false, false) == -1);
	}

	/// <summary>Whose feet the bosses go for.</summary>
	static void Place()
	{
		var s = new BossRushStandIn();
		Check("nobody ever stood: they see the player where it is", !s.Follow(-1, 0, 0, out _, out _) && s.Slot == -1);
		Check("the partner's feet", s.Follow(2, 100, 200, out float x, out float y) && s.Slot == 2 && x == 100 && y == 200, $"{x}, {y}");
		Check("every partner waits for its respawn: the last feet stay", s.Follow(-1, 0, 0, out x, out y) && x == 100 && y == 200 && s.Slot == 2, $"{x}, {y}");
		Check("a non-finite engine position is not followed", s.Follow(3, float.NaN, 0, out x, out y) && x == 100 && s.Slot == 2, $"{x}");
		s.Clear();
		Check("cleared: the next time starts from zero", s.Slot == -1 && !s.Follow(-1, 0, 0, out _, out _));
	}

	sealed class Body { public float X, Y; public bool At(float x, float y) => X == x && Y == y; }

	/// <summary>The host's detour around one call of the run (ofRun) or of anybody else, as BossRushSystem.AiInOwnedContext makes it.</summary>
	static void Call(BodyLoan<Body> loan, Body body, bool ofRun, Action ai)
	{
		BodyLoan<Body>.Held held = default;
		try { held = ofRun ? loan.Lend(body, 100, 200) : loan.GoHome(); ai(); }
		finally { loan.End(in held); }
	}

	static void Loan()
	{
		var loan = new BodyLoan<Body>(b => (b.X, b.Y), (b, x, y) => { b.X = x; b.Y = y; });
		var p = new Body { X = 5, Y = 6 };
		bool there = false, thrown = false;
		Call(loan, p, true, () => there = loan.Away && p.At(100, 200));
		Check("a boss's AI sees the player with the partner, and only that call", there && p.At(5, 6) && !loan.Away, $"{p.X}, {p.Y}");
		try { Call(loan, p, true, () => throw new InvalidOperationException()); } catch (InvalidOperationException) { thrown = true; }
		Check("an exception out of that AI: the player is back before anybody catches it", thrown && p.At(5, 6) && !loan.Away, $"{p.X}, {p.Y}");
		Call(loan, p, false, () => there = p.At(5, 6) && !loan.Away);
		Check("another NPC's AI sees the player where it is", there && p.At(5, 6));

		bool inner = false, after = false;
		Call(loan, p, true, () => { Call(loan, p, false, () => inner = p.At(5, 6) && !loan.Away); after = p.At(100, 200) && loan.Away; });
		Check("another NPC's AI inside the boss's: home for it, with the partner again after it", inner && after && p.At(5, 6) && !loan.Away);
		Call(loan, p, true, () => { Call(loan, p, true, () => inner = p.At(100, 200)); after = p.At(100, 200) && loan.Away; });
		Check("a boss's AI inside a boss's: the outer call is the one that ends it", inner && after && p.At(5, 6) && !loan.Away);
		thrown = false;
		try { Call(loan, p, true, () => Call(loan, p, false, () => throw new InvalidOperationException())); } catch (InvalidOperationException) { thrown = true; }
		Check("an exception two calls deep: back home", thrown && p.At(5, 6) && !loan.Away);

		// the host's current player is another object when the call ends
		var current = p;
		var next = new Body { X = 1, Y = 2 };
		Call(loan, current, true, () => current = next);
		Check("the player object changes meanwhile: the one that moved goes back, the new one is not touched", p.At(5, 6) && current.At(1, 2), $"{p.X}, {p.Y} / {current.X}, {current.Y}");
		Call(loan, null, true, () => there = !loan.Away);
		Check("no player: nothing", there && !loan.Away);
	}

	static string Text(string name)
	{
		using Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
		return new StreamReader(st).ReadToEnd().Replace("\r\n", "\n");
	}

	static int Count(string src, string what) => src.Split(what).Length - 1;

	static string Between(string src, string from, string to)
	{
		int a = src.IndexOf(from, StringComparison.Ordinal);
		int b = a < 0 ? -1 : src.IndexOf(to, a + from.Length, StringComparison.Ordinal);
		return b < 0 ? "" : src.Substring(a, b - a);
	}

	static void Wiring()
	{
		string br = Text("BossRushSystem.cs"), driver = Text("EngineDriver.cs"), bridge = Text("HitBridgePlayer.cs");
		string ai = Between(br, "private static void AiInOwnedContext(", "private static void CollisionAtPartner("), open = Between(ai, "try\n\t\t\t{", "finally"), end = ai.Substring(Math.Max(0, ai.LastIndexOf("finally", StringComparison.Ordinal)));
		Check("lent around an owned NPC's AI, inside the try, ended in its finally", open.Contains("place = PlaceFor(owned);") && end.Contains("EndPlace(in place);"));
		foreach (string detour in new[] { "CollisionAtPartner", "ShotAiAtPartner" })
		{
			string body = Between(br, "private static void " + detour + "(", "\n\t\t}\n");
			Check(detour + ": the same loan, ended in its finally", body.Contains("= PlaceFor(") && body.Contains("try { orig(self); }\n\t\t\tfinally { EndPlace(in place); }") && br.Contains("+= " + detour + ";") && br.Contains("-= " + detour + ";"));
		}
		Check("a summon too", br.Contains("try { Summon(c.StageIndex); }\n\t\t\t\t\t\tfinally { EndPlace(in place); }"));
		Check("and its retry near the anchor", br.Contains("try { SummonNearAnchor(c.Type); }\n\t\t\t\t\t\tfinally { EndPlace(in near); }"));
		Check("the player is moved by the loan only, never for a whole phase of the tick", !br.Contains("void PreUpdateNPCs()") && !br.Contains("void PostUpdateProjectiles()") && Count(br, "Loan.Lend(") == 1);
		foreach (string hook in new[] { "CanBeHitByNPC(NPC npc, ref int cooldownSlot) => !Out;", "CanBeHitByProjectile(Projectile proj) => !Out;",
			"ImmuneTo(PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable) => Out;" })
			Check("nothing hits P1's player while it is out: " + hook.Substring(0, hook.IndexOf('(')), br.Contains(hook));
		Check("the hit bridge queues nothing for a P1 that is out", bridge.Contains("&& !BossRush.BossRushSystem.LocalOut)"));
		Check("the engine's resync does not take the loan for a teleport", driver.Contains("if (!createdThisTick && !HostBodyLent && NeedsResync(p))"));
		Check("nor do the drawing and the hearts (HostMovedPlayer)", driver.Contains("Active(p) && !HostBodyLent && Vector2.Distance(Feet(p), _targetFeet) > ResyncMarginPx;"));
	}
}
