// SPDX-License-Identifier: GPL-3.0-or-later
// panelpick: the Y panel's pick while engine partners play (inv-sonnet-20, S20-H1 and S20-H2). The mod's REAL code runs: MeleePlayer.SelectTerrarian /
// SelectMeleeFighter, LocalPads.Feed / StepTerrarianPad, PadLinks, TerrarianPads, MeleeMatchSetup and the controller reader. A tick does what
// GamepadCapture does before Terraria reads (StepTerrarianPad, then TerrarianPads.SourceOf per index) and what the engine step does (LocalPads.Feed).
using System;
using System.Collections.Generic;
using System.Linq;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;
using Terraria.ID;

static class Program
{
	static int total, failed;
	static void Check(bool ok, string name) { total++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	const GamepadButtons A = GamepadButtons.A, B = GamepadButtons.B, Y = GamepadButtons.Y, LbRb = PadLinks.Gesture;

	/// <summary>Four XInput slots with physical pads in them; each pad has its own vendor and product, so the reader tells them apart.</summary>
	sealed class Desk : IGamepadSource, IPadIdentifier
	{
		public readonly string[] At = new string[4];
		readonly Dictionary<string, GamepadButtons> _held = new();
		long _ms = 1000;
		ulong _tick = 1;

		public Desk(params string[] pads)
		{
			for (int i = 0; i < pads.Length; i++)
				At[i] = pads[i];
			MeleeGamepads.ResetForTests();
			MeleeGamepads.Source = this;
			MeleeGamepads.Identifier = this;
			MeleeGamepads.ClockMs = () => _ms;
			MeleeGamepads.Focused = () => true;
			MeleeGamepads.Log = null;
			Ticks(3);
		}

		public GamepadRoute ReadAll(GamepadSample[] pads, ulong tick)
		{
			Array.Clear(pads);
			bool any = false;
			for (int i = 0; i < 4; i++)
				if (At[i] != null)
				{
					pads[i] = new GamepadSample { Connected = true, Buttons = _held.GetValueOrDefault(At[i]) };
					any = true;
				}
			return any ? GamepadRoute.XInput : GamepadRoute.None;
		}

		public PadIdentity Identify(GamepadRoute route, int index)
			=> At[index] == null ? PadIdentity.Unknown() : PadIdentity.FromXInput((ushort)(0x1000 + At[index][0]), (ushort)(0x2000 + At[index][^1]), 0, 0, null);

		public void Ticks(int n = 1)
		{
			for (int i = 0; i < n; i++)
			{
				_ms += 17;
				MeleeGamepads.PollFrame(++_tick);
			}
		}

		public void Hold(string pad, GamepadButtons b) { _held[pad] = b; Ticks(); }
		public void Release(string pad) => Hold(pad, GamepadButtons.None);
		public void Press(string pad, GamepadButtons b) { Hold(pad, b); Release(pad); }
	}

	sealed class Game
	{
		public readonly Desk Desk;
		public readonly MeleeMatchSetup Setup;
		public readonly MeleePlayer Player = new();
		public readonly EngineSession Session = new();
		public TerrasmashMatchPlan Plan;
		public PadLinks.Change Change;
		public int ChangedPort;

		/// <param name="ports">Per port: the pad that plays it ("" = a human on the keyboard), null = closed.</param>
		public Game(Desk desk, params string[] ports)
		{
			Desk = desk;
			LocalPads.Links.Forget();
			LocalPads.Reset();
			Setup = new MeleeMatchSetup(1920, 1080, false, MeleeGamepads.ConnectedMask);
			MeleeMatchSetup.Publish(Setup);
			Plan = new TerrasmashMatchPlan { Mode = TerrasmashMode.Terrasmash };
			EngineDriver.Session = Session;
			EngineDriver.Partners = EngineDriver.Rejoined = EngineDriver.RejoinedHeld = false;
			CpuDummies.Local = 0;
			for (int p = 0; p < 4; p++)
			{
				string pad = p < ports.Length ? ports[p] : null;
				PortKind kind = pad != null ? PortKind.Human : PortKind.Closed;
				Setup.SetPortKind(p, kind);
				if (kind == PortKind.Closed)
					continue;
				int index = pad == "" ? -1 : Array.IndexOf(desk.At, pad);
				Setup.AssignPad(p, index);
				Plan.Kinds[p] = PortKind.Human;
				Plan.Role[p] = MatchParticipant.MeleeFighter;
				Plan.CharKinds[p] = MeleeRoster.ByName("Mario").Css;
				Plan.PadOf[p] = index;
				if (p > 0)
				{
					Session.Humans[p] = true;
					EngineDriver.Partners = true;
				}
			}
			TerrasmashSystem.Plan = Plan;
			Tick();
		}

		/// <summary>One frame: the pads are read, the filter picks the Terrarian's controller, the partners' pads are fed.</summary>
		public void Tick()
		{
			Desk.Ticks();
			Change = PadLinks.Change.None;
			ChangedPort = -1;
			bool active = TerrarianPads.FilterActive(true, Player.TerrarianSelected, EngineDriver.CompanionsOnly);
			_p1 = active ? LocalPads.StepTerrarianPad(Setup, TerrasmashSystem.Plan, out Change, out ChangedPort) : -1;
			_active = active;
			if (!Player.TerrarianSelected)
				MeleeControls.LastControllerIndex = MeleeMatchSetup.ResolveLocalPad(Setup, MeleeControls.PreferredControllerIndex);
			LocalPads.Feed(Session);
		}

		int _p1 = -1;
		bool _active;

		/// <summary>The controllers Terraria can see (the filter's answer for the four FNA indices): "P1:n" the mod's pad n, "-" nothing.</summary>
		public string Terraria => string.Join(" ", Enumerable.Range(0, 4).Select(i => TerrarianPads.SourceOf(i, _active, _p1, _p1 >= 0) switch
		{
			TerrarianPads.VanillaSource.P1 => "P1:" + _p1,
			TerrarianPads.VanillaSource.None => "-",
			_ => "Real",
		}));

		/// <summary>The buttons Terraria reads on its index 0.</summary>
		public GamepadButtons TerrarianButtons => _active && _p1 >= 0 ? MeleeGamepads.Get(_p1).Buttons : GamepadButtons.None;

		/// <summary>The Melee buttons partner slot <paramref name="slot"/> is fed with <paramref name="pad"/> holding A.</summary>
		public bool Partner(int slot, string pad)
		{
			Desk.Hold(pad, A);
			Tick();
			bool a = Session.OtherPads[slot].Buttons != 0;
			Desk.Release(pad);
			Tick();
			return a;
		}

		/// <summary>True when Terraria's index 0 shows <paramref name="pad"/>'s press.</summary>
		public bool Terrarian(string pad)
		{
			Desk.Hold(pad, Y);
			Tick();
			bool y = (TerrarianButtons & Y) != 0;
			Desk.Release(pad);
			Tick();
			return y;
		}

		public void PickTerrarian() { Player.SelectTerrarian(); Tick(); }
		public void PickMario() { Player.SelectMeleeFighter(MeleeRoster.ByName("Mario")); Tick(); }
		public void Hold(string pad, GamepadButtons b, int ticks) { Desk.Hold(pad, b); for (int i = 0; i < ticks; i++) Tick(); Desk.Release(pad); Tick(); }
	}

	static Desk TwoPads()
	{
		var d = new Desk("xbox", "pro2");
		d.Press("xbox", A);
		d.Press("pro2", A);
		return d;
	}

	static void SameController()
	{
		var g = new Game(TwoPads(), "xbox", "pro2");
		var before = Fields(g.Plan);
		g.PickTerrarian();
		Check(g.Player.TerrarianSelected && g.Terraria == "P1:0 - - -", $"Y panel, two pads: Terraria reads P1's controller on index 0 (reads {g.Terraria})");
		Check(g.Terrarian("xbox"), "his presses reach the Terrarian");
		Check(!g.Terrarian("pro2"), "the partner's pad never moves the Terrarian");
		Check(g.Partner(1, "pro2"), "the partner keeps his own pad");
		Check(!g.Partner(1, "xbox"), "and never reads the Terrarian's");
		g.Hold("pro2", LbRb, 60);
		Check(g.Terraria == "P1:0 - - -", "the partner holding LB + RB changes nothing");
		Check(Fields(g.Plan) == before && ReferenceEquals(TerrasmashSystem.Plan, g.Plan) && !g.Plan.Port0IsTerrarian,
			"the published match stays the one the screen started (no lives, teams or HUD ports change)");

		// back to a fighter, and to the Terrarian again with another controller
		g.PickMario();
		Check(!g.Player.TerrarianSelected && g.Terraria == "Real Real Real Real", "back to a fighter: no filter");
		Check(g.Partner(1, "pro2"), "back to a fighter: the partner still reads his pad");
		g.Desk.At[2] = "spare";
		g.Desk.Ticks(3);
		g.Desk.Press("spare", A);
		g.Setup.AssignPad(0, 2);
		g.Tick();
		g.PickTerrarian();
		Check(g.Terraria == "P1:2 - - -" && g.Terrarian("spare") && !g.Terrarian("xbox"), $"Terrarian again after P1 moved to another pad: that one (reads {g.Terraria})");
		Check(g.Partner(1, "pro2"), "... and the partner his own");
	}

	static void NotTheIndex()
	{
		var d = new Desk("pro2", null, "xbox");
		d.Press("xbox", A);
		d.Press("pro2", A);
		var g = new Game(d, "xbox", "pro2");
		g.PickTerrarian();
		Check(g.Terraria == "P1:2 - - -" && g.Terrarian("xbox") && !g.Terrarian("pro2"), $"P1 on the third slot, the partner on the first: P1's pad (reads {g.Terraria})");
		Check(g.Partner(1, "pro2"), "the partner on index 0 keeps it");
	}

	static void Keyboard()
	{
		var d = new Desk("pro2");
		d.Press("pro2", A);
		var g = new Game(d, "", "pro2");
		g.PickTerrarian();
		Check(g.Terraria == "- - - -", $"P1 on the keyboard: Terraria reads no controller (reads {g.Terraria})");
		Check(g.Partner(1, "pro2"), "the partner keeps his pad");
		g.Hold("pro2", LbRb, 60);
		Check(g.Terraria == "- - - -" && (LocalPads.Links.LostPorts(MeleeGamepads.Devices) & 1) == 0,
			"the partner's LB + RB gives the keyboard player no controller, and he is not one who lost his");
	}

	static void RelinkKept()
	{
		var d = TwoPads();
		d.At[3] = "spare";
		d.Ticks(3);
		var g = new Game(d, "xbox", "pro2");
		g.PickTerrarian();
		d.At[0] = null;
		g.Tick();
		g.Hold("spare", LbRb, 40);
		Check(g.Terraria == "P1:3 - - -", $"P1's pad dies, he links the spare with LB + RB (reads {g.Terraria})");
		d.At[0] = "xbox";
		d.Ticks(3);
		d.Press("xbox", A);
		g.PickTerrarian();
		Check(g.Terraria == "P1:3 - - -", $"picking the Terrarian again keeps the pad he linked (reads {g.Terraria})");
	}

	static void PartnerGone()
	{
		var d = TwoPads();
		var g = new Game(d, "xbox", "pro2");
		d.At[1] = null;
		g.Tick();
		g.PickTerrarian();
		Check(g.Terraria == "P1:0 - - -", $"partner unplugged at the pick: P1's pad as usual (reads {g.Terraria})");
		d.At[2] = "other";
		d.Ticks(3);
		g.Hold("other", LbRb, 40);
		Check(g.Partner(1, "other"), "the partner links a pad with LB + RB, as in a match started with the Terrarian");

		// the Controllers screen's slots leave a port whose controller is gone with no index at all
		d = TwoPads();
		g = new Game(d, "xbox", "pro2");
		d.At[1] = null;
		g.Setup.AssignPad(1, -1);
		g.Tick();
		g.PickTerrarian();
		d.At[2] = "other";
		d.Ticks(3);
		g.Hold("other", LbRb, 40);
		Check(g.Partner(1, "other"), "a partner whose port already lost its index can link one too");
	}

	static void CpuPartner()
	{
		var d = new Desk("xbox");
		d.Press("xbox", A);
		var g = new Game(d, "xbox");
		g.Plan.Kinds[1] = PortKind.Cpu;
		g.Plan.CharKinds[1] = MeleeRoster.ByName("Mario").Css;
		EngineDriver.Partners = true;
		g.PickTerrarian();
		Check(g.Terraria == "P1:0 - - -" && g.Terrarian("xbox"), $"with a CPU partner only, P1 keeps his pad (reads {g.Terraria})");
	}

	static void StartedAsTerrarian()
	{
		var d = TwoPads();
		d.At[2] = "spare";
		d.Ticks(3);
		d.Press("spare", A);
		var g = new Game(d, "xbox", "pro2");
		// the character screen's Start made P1 the Terrarian: its plan and its links
		g.Plan.Role[0] = MatchParticipant.Terrarian;
		g.Plan.CharKinds[0] = -1;
		g.Player.TerrarianSelected = true;
		g.Player.MeleeModeActive = false;
		g.Session.LocalDetached = true;
		LocalPads.Links.Confirm(new[] { MeleeGamepads.ConfirmableDevice(0), MeleeGamepads.ConfirmableDevice(1), 0L, 0L }, new[] { 0, 1, -1, -1 },
			new[] { true, true, false, false }, new[] { true, true, false, false });
		g.Tick();
		Check(g.Terraria == "P1:0 - - -", "setup: the Start's link");
		g.PickMario();
		g.Setup.AssignPad(0, 2);
		g.Tick();
		g.PickTerrarian();
		Check(g.Terraria == "P1:2 - - -", $"a fighter in between, on another pad: the Terrarian takes that one (reads {g.Terraria})");
		Check(g.Partner(1, "pro2"), "... and the partner keeps his");
	}

	static void LocalNotPortOne()
	{
		var d = new Desk("xbox", "pro2", "idle");   // nobody has touched the third pad
		d.Press("xbox", A);
		d.Press("pro2", A);
		var g = new Game(d, "xbox", "idle", "pro2");
		// port 1 closed, P2 is the local fighter, P3 the partner (engine slot 2)
		g.Plan.Kinds[0] = PortKind.Closed;
		g.Plan.CharKinds[0] = -1;
		g.Plan.Role[0] = MatchParticipant.None;
		CpuDummies.Local = 1;
		g.PickTerrarian();
		Check(g.Terraria == "P1:0 - - -" && g.Partner(2, "pro2"), $"local fighter on another port: his pad, and the partner his own (reads {g.Terraria})");
		Check(LocalPads.Links.LostPorts(MeleeGamepads.Devices) == 0, "his own port is not counted as a partner who lost his controller");
	}

	/// <summary>lote GG: Terraria holds the fighter P1 (slot 0 out for a moment): the partners are fed exactly as while he was in.</summary>
	static void HeldFighterPads()
	{
		var g = new Game(TwoPads(), "xbox", "pro2");
		// P1 is playing with the controller of P2's port (he picked it up): slot 0's player keeps it, the partner reads none
		MeleeControls.LastControllerIndex = Array.IndexOf(g.Desk.At, "pro2");
		g.Desk.Hold("pro2", A);
		g.Desk.Ticks();
		LocalPads.Feed(g.Session);
		bool free = g.Session.OtherPads[1].Buttons != 0;
		g.Session.LocalDetached = true;
		g.Session.LocalHeld = true;
		LocalPads.Feed(g.Session);
		bool held = g.Session.OtherPads[1].Buttons != 0;
		Check(!free && !held, $"held: the partner never reads the controller P1 was playing with (free {free}, held {held})");
		g.Desk.Release("pro2");
		g.Session.LocalDetached = g.Session.LocalHeld = false;
	}

	/// <summary>What the screens ask before they pick (by name: the tests also run on the code of before).</summary>
	static bool Waits(MeleePlayer p)
		=> (p.GetType().GetProperty("PickWaits") ?? p.GetType().GetProperty("PickWaitsForRespawn"))?.GetValue(p) is true;

	/// <summary>The panel's fighter button (CharacterSelectState.Pick, UI): it asks MeleePlayer.PickWaits before it picks.</summary>
	static void PanelPick(Game g)
	{
		if (Waits(g.Player))
			return;
		g.PickMario();
	}

	/// <summary>S20-H2: what Terraria still holds (MeleePlayer.HostOwnsMovement: a mount, death) freezes the partners once the fighter is back.</summary>
	static void Mounted()
	{
		var g = new Game(TwoPads(), "xbox", "pro2");
		g.PickTerrarian();
		g.Player.Player.mount.Active = true;
		PanelPick(g);
		Check(!g.Player.Player.mount.Active, "a fighter picked on a mounted Terrarian: he gets off");
		Check(!g.Player.TerrarianSelected && g.Player.MeleeModeActive && EngineDriver.Rejoined && !EngineDriver.CompanionsOnly, "... and the fighter is back in the engine");
		Check(!EngineDriver.RejoinedHeld, "... off the mount before the fighter is created at his feet");

		g = new Game(new Desk("xbox"), "xbox");
		g.PickTerrarian();
		g.Player.Player.mount.Active = true;
		PanelPick(g);
		Check(!g.Player.Player.mount.Active && !g.Player.TerrarianSelected, "alone, too");

		g = new Game(TwoPads(), "xbox", "pro2");
		g.Player.Player.mount.Active = true;
		PanelPick(g);
		Check(g.Player.Player.mount.Active, "a fighter changed for another: nothing of Terraria's is touched");
	}

	static void Down()
	{
		var g = new Game(TwoPads(), "xbox", "pro2");
		g.PickTerrarian();
		g.Player.Player.dead = true;
		PanelPick(g);
		Check(g.Player.TerrarianSelected && EngineDriver.CompanionsOnly && !EngineDriver.Rejoined,
			"a dead Terrarian next to partners: the pick waits, so the partners keep being stepped");
		g.Player.Player.dead = false;
		PanelPick(g);
		Check(!g.Player.TerrarianSelected && EngineDriver.Rejoined, "after the respawn the pick goes through");

		g = new Game(new Desk("xbox"), "xbox");
		g.PickTerrarian();
		g.Player.Player.dead = true;
		PanelPick(g);
		Check(!g.Player.TerrarianSelected, "alone, nobody waits on him: the pick goes through as before");

		g = new Game(TwoPads(), "xbox", "pro2");
		g.Player.Player.dead = true;
		Check(!Waits(g.Player), "a fighter is not a dead Terrarian");
	}

	/// <summary>Every term of MeleePlayer.HostOwnsMovement: how it starts, how it ends, and whether a pick can let go of it.</summary>
	static readonly (string Term, string Name, Action<Terraria.Player> Start, Action<Terraria.Player> End, bool LetGo)[] States =
	{
		("mount.Active", "on a mount", p => p.mount.Active = true, p => p.mount.Active = false, true),
		("pulley", "on a rope", p => p.pulley = true, p => p.pulley = false, true),
		("sleeping.isSleeping", "asleep", p => p.sleeping.isSleeping = true, p => p.sleeping.isSleeping = false, true),
		("grappling[0]", "hanging from a hook", p => p.grappling[0] = 7, p => p.grappling[0] = -1, true),
		("sitting.isSitting", "sitting", p => p.sitting.isSitting = true, p => p.sitting.isSitting = false, true),
		("dead", "dead", p => p.dead = true, p => p.dead = false, false),
		("shimmering", "in Shimmer", p => p.shimmering = true, p => p.shimmering = false, false),
		("HasBuff(BuffID.Shimmer)", "with the Shimmer buff", p => p.Buffs.Add(BuffID.Shimmer), p => p.Buffs.Clear(), false),
		("tongued", "in the Wall's tongue", p => p.tongued = true, p => p.tongued = false, false),
		("HasBuff(BuffID.TheTongue)", "with The Tongue", p => p.Buffs.Add(BuffID.TheTongue), p => p.Buffs.Clear(), false),
	};

	/// <summary>S20-H2 round 2: whatever Terraria holds the Terrarian with, a pick never leaves the partners standing still.</summary>
	static void Held()
	{
		foreach (var s in States)
		{
			var g = new Game(TwoPads(), "xbox", "pro2");
			g.PickTerrarian();
			s.Start(g.Player.Player);
			Check(g.Player.Player.Held, $"setup: {s.Name}, Terraria holds him");
			PanelPick(g);
			if (s.LetGo)
			{
				Check(!g.Player.TerrarianSelected && EngineDriver.Rejoined && !EngineDriver.RejoinedHeld,
					$"{s.Name}: he lets go, then the fighter is back");
				continue;
			}
			Check(g.Player.TerrarianSelected && EngineDriver.CompanionsOnly && !EngineDriver.Rejoined,
				$"{s.Name}: the pick waits, so the partners keep being stepped");
			g.PickMario();   // the lab's picks and the character screen's hand-over do not go through the panel's button
			Check(g.Player.TerrarianSelected && EngineDriver.CompanionsOnly && !EngineDriver.Rejoined,
				$"{s.Name}: nor does a pick that skips the button leave them");
			s.End(g.Player.Player);
			PanelPick(g);
			Check(!g.Player.TerrarianSelected && EngineDriver.Rejoined, $"{s.Name}: once over, the pick goes through");

			g = new Game(new Desk("xbox"), "xbox");
			g.PickTerrarian();
			s.Start(g.Player.Player);
			PanelPick(g);
			Check(!g.Player.TerrarianSelected, $"{s.Name}, alone: the pick goes through as before");
		}

		var fighter = new Game(TwoPads(), "xbox", "pro2");
		Terraria.Player p = fighter.Player.Player;
		p.pulley = p.sitting.isSitting = p.sleeping.isSleeping = true;
		p.grappling[0] = 7;
		PanelPick(fighter);
		Check(p.pulley && p.sitting.isSitting && p.sleeping.isSleeping && p.grappling[0] == 7,
			"a fighter changed for another: rope, chair, bed and hook are left as they were");
	}

	/// <summary>A source of the mod as this build got it (a control's mutant, when it mutates that file).</summary>
	static string Source(string name)
	{
		using var stream = typeof(Program).Assembly.GetManifestResourceStream(name);
		using var reader = new System.IO.StreamReader(stream);
		return reader.ReadToEnd();
	}

	static string Between(string text, string from, string to)
	{
		int a = text.IndexOf(from, StringComparison.Ordinal);
		int b = a < 0 ? -1 : text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
		return b < 0 ? "" : text.Substring(a, b - a);
	}

	/// <summary>The panel and the character screen are Terraria UI and do not compile here: they must ask before they pick.</summary>
	static void Wiring()
	{
		string pick = Between(Source("CharacterSelectState.cs"), "void Pick(MeleeRoster.Entry entry)", "public static void Select(");
		int ask = pick.IndexOf("().PickWaits)", StringComparison.Ordinal);   // the call, not a comment
		Check(ask >= 0 && ask < pick.IndexOf("Select(entry)", StringComparison.Ordinal), "the panel's button asks PickWaits before it picks");

		string start = Between(Source("CssSystem.cs"), "private static void OnStarted(CssSession s)", "private static TerrasmashMatchPlan _pendingAnchorPlan");
		int host = start.IndexOf("StartTerrarian(s, plan, matchPlan);", StringComparison.Ordinal);
		int refuse = start.IndexOf("().PickWaits)", StringComparison.Ordinal);
		bool first = host >= 0 && refuse > host && new[] { "_pendingAnchorPlan = matchPlan", "TerrasmashSystem.Begin(", "HandOver(" }
			.All(x => start.IndexOf(x, StringComparison.Ordinal) > refuse);
		Check(first && Between(start.Substring(Math.Max(refuse, 0)), "{", "}").Contains("return;"),
			"a fighter Start from the character screen is refused before anything is published while the pick waits");

		string mp = Source("MeleePlayer.cs");
		string owns = Between(mp, "public bool HostOwnsMovement =>", ";") + Between(mp, "public bool HostOwnsMovementExceptTongue =>", ";");
		var terms = System.Text.RegularExpressions.Regex.Matches(owns, @"Player\.([A-Za-z_.]+(\(BuffID\.\w+\)|\[0\])?)")
			.Select(m => m.Groups[1].Value).OrderBy(x => x, StringComparer.Ordinal);
		Check(terms.SequenceEqual(States.Select(x => x.Term).OrderBy(x => x, StringComparer.Ordinal)),
			"HostOwnsMovement has exactly the states tried here (a new one needs its rule: let go, or wait): " + string.Join(", ", terms));
	}

	static string Fields(TerrasmashMatchPlan p)
		=> string.Join("|", p.ToFields().Select(kv => kv.Key + "=" + (kv.Value is int[] v ? string.Join(",", v) : kv.Value?.ToString()))) + "|pads=" + string.Join(",", p.PadOf);

	static int Main()
	{
		SameController();
		NotTheIndex();
		Keyboard();
		RelinkKept();
		PartnerGone();
		CpuPartner();
		StartedAsTerrarian();
		LocalNotPortOne();
		HeldFighterPads();
		Mounted();
		Down();
		Held();
		Wiring();
		Console.WriteLine($"PANELPICK TESTS {total - failed}/{total}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}
}
