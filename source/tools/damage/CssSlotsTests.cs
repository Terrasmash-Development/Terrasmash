// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Prompts;

// cssslots (fix-1225-t, findings O16-H2, H3, H4 and H6): friends' controllers around the select screen.
//  - H2: a player's controller that drops and comes back goes on playing and its Start pauses; a new one's Start still opens the select screen.
//  - H3: a player behind an NA door joins again with A, Start or LB + RB, and P1's tab opens his door; controllers 4 to 7 too.
//  - H4: with P2 a CPU the friend gets the next door, or is told why not.
//  - H6: a door P1 set to NA stays NA when somebody else joins.
//  - Nobody loses his place to another one's join, and a cancelled screen leaves the slots and the doors as they were.
// Real code: CssHost, CssSession, ControllerSlots, ControllersScreen's Settle rule, MeleeMatchSetup, ControllerJoinGate, MeleeGamepads. Fake: XInput and
// SDL, the clock, and ControllerSlotsSystem's lines (class Glue; it needs Terraria), whose real text is checked too. Arguments: <Common dir> [check to cut].
namespace MeleeTerraria.Common.Input { public static class MeleeControls { public static bool DirectOption = true; } }
namespace MeleeTerraria.Common.Terrasmash { public static class TerrasmashSystem { public static bool CpuEnemiesOption = false; } }

sealed class Room : ISdlViews
{
	public readonly string[] X = new string[4], F = new string[4];
	public readonly Dictionary<string, GamepadButtons> Held = new();
	private readonly Dictionary<string, SdlView> _views = new();
	private readonly Dictionary<string, string> _guids = new();
	private long _ms = 1000, _instance = 10;
	private ulong _tick = 5;
	public readonly ControllerSlots Slots = new();
	public readonly ControllerJoinGate Gate = new();
	public MeleeMatchSetup Setup;
	public CssHost Host;
	private CssRawInput _raw;
	private int _down;
	/// <summary>What a saved mapping (Controllers - Set up) makes of a controller's read, by name.</summary>
	public readonly Dictionary<string, Func<GamepadSample, GamepadSample>> Mapping = new();
	/// <summary>Steam's file; an XInput pad named "NAME@n" is Steam's virtual pad n of the controller NAME, and presses with it.</summary>
	public string SteamFile = "";

	/// <summary>XInput's controllers, by index (null: none there).</summary>
	public Room(params string[] xinput)
	{
		Array.Copy(xinput, X, xinput.Length);
		MeleeGamepads.Source = new SystemGamepadSource(() => true, (int i, out GamepadSample s) => Read(X, i, out s), (int i, out GamepadSample s) => Read(F, i, out s), () => _ms, this);
		MeleeGamepads.Identifier = new PadIdentifier(Ids, i => F[i] != null && _guids.TryGetValue(F[i], out string g) ? g : "xinput", () => SteamVirtualPads.Parse(SteamFile));
		MeleeGamepads.ClockMs = () => _ms;
		MeleeGamepads.Focused = () => true;
		MeleeGamepads.ResetForTests();
		MeleeGamepads.Admitted = d => d != 0 && Slots.SlotOf(d) >= 0;
		MeleeGamepads.LegacyRules = () => !Slots.Explicit;
		MeleeMatchSetup.Slots = new Glue.Ports(Slots);
		MeleeControls.DirectOption = true;
		for (int i = 0; i < 3; i++)
			Read();
		Setup = new MeleeMatchSetup(1920, 1080, false, MeleeGamepads.ConnectedMask);
		MeleeMatchSetup.Publish(Setup);
		World();
	}

	/// <summary>A DualSense only SDL lists, beside XInput's (controllers 4 to 7). Plugged in again it is another instance.</summary>
	public void DualSense(string name, int view)
	{
		F[view] = name;
		_views[name] = SdlView.From(@"\\?\hid#vid_054c&pid_0ce6#7&" + name, 'h', _instance++);
		_guids[name] = "4c05e60c";
	}

	public SdlView View(int i) => F[i] != null && _views.TryGetValue(F[i], out SdlView v) ? v : default;

	private bool Ids(int i, out ushort v, out ushort p, out uint u, out ushort f) 
	{
		int steam = X[i]?.IndexOf('@') ?? -1;
		v = (ushort)(steam < 0 ? 0x45E : 0x28DE);
		p = (ushort)(steam < 0 ? 0x2FF : 0x11FF);
		u = steam < 0 ? 0 : uint.Parse(X[i].Substring(steam + 1));
		f = 0;
		return X[i] != null;
	}

	private bool Read(string[] pads, int i, out GamepadSample s)
	{
		s = pads[i] == null ? default : new GamepadSample { Connected = true, Buttons = Held.TryGetValue(pads[i].Split('@')[0], out GamepadButtons b) ? b : 0 };
		if (s.Connected && Mapping.TryGetValue(pads[i].Split('@')[0], out var map))
		{
			PadPhysical own = PadPhysical.Of(s);
			s = map(s);
			s.ActionMapped = true;
			s.Physical = own;
		}
		return s.Connected;
	}

	private void Read() { _ms += 16; MeleeGamepads.Poll(++_tick); }

	/// <summary>One tick of a running match, in the game's order: GamepadCapture (the read and the join gate), then the slots' step, then the ports. True: the select screen opens.</summary>
	public bool Tick()
	{
		Read();
		int start = 0;
		for (int i = 0; i < MeleeGamepads.MaxPads; i++)
			if (MeleeGamepads.Get(i).Held(GamepadButtons.Start))
				start |= 1 << i;
		bool opens = Glue.Gate(this, start);
		Glue.StepSlots(this, ref _down);
		Setup.Refresh(MeleeGamepads.ConnectedMask);
		return opens;
	}

	public void World(int ticks = 5) { for (int i = 0; i < ticks; i++) Tick(); }

	/// <summary>The controller presses and lets go in the match. True: it opened the select screen.</summary>
	public bool PressInMatch(string pad, GamepadButtons b = GamepadButtons.Start)
	{
		Held[pad] = b;
		bool opens = false;
		for (int i = 0; i < 4; i++)
			opens |= Tick();
		Held.Remove(pad);
		World(3);
		return opens;
	}

	public void Open(TerrasmashMode mode)
	{
		Host = new CssHost { View = new CssView(0, 0, 1920, 1080) };
		Host.PadMap = k => MenuButtonMaps.ForMenus(ButtonMap.Default, k >= 4 ? PromptFamily.PlayStation : PromptFamily.Xbox);
		Host.Map = Host.PadMap(0);
		Glue.Hook(this);
		Host.SlotsVersion = () => MeleeMatchSetup.Slots.Version;
		_raw = new CssRawInput { Focus = true };
		var cells = new[] { 3, -1, -1, -1 };
		for (int i = 1; i < 4; i++)
			if (Setup.Ports[i].CharKind >= 0)
				cells[i] = 4;
		Host.Open(Setup, false, cells, mode, _raw);
		Frames(3);
	}

	/// <summary>The same screen object opened again with no plan (pause menu, main menu, Terrasmash): the cells come from the setup, as CssSystem.Open takes them.</summary>
	public void Reopen(TerrasmashMode mode, int p1Cell)
	{
		var cells = new[] { p1Cell, -1, -1, -1 };
		for (int i = 1; i < 4; i++)
			if (Setup.Ports[i].CharKind >= 0)
				cells[i] = CssGrid.IndexOfRoster(MeleeRoster.All[MeleeRoster.IndexOfCss(Setup.Ports[i].CharKind)].Name);
		Host.Open(Setup, false, cells, mode, _raw);
		Frames(3);
	}

	/// <summary>The frame's own controller read (GamepadCapture's), before the select screen's frame.</summary>
	public void CaptureRead() => Read();

	public void Frames(int n = 1)
	{
		for (int i = 0; i < n; i++)
		{
			_ms += 16;
			Slots.Update(MeleeGamepads.Devices, MeleeGamepads.PresentMask, MeleeMatchSetup.ResolveLocalPad(Setup, 0));
			Host.Frame(_raw);
		}
	}

	public void Press(string pad, GamepadButtons b = GamepadButtons.A) { Held[pad] = b; Frames(2); Held.Remove(pad); Frames(3); }

	/// <summary>P1 starts the match with Enter. True: the screen started it.</summary>
	public bool Enter()
	{
		bool started = false;
		_raw.KeyEnter = true;
		for (int i = 0; i < 3; i++)
		{
			Frames();
			started |= Host.StartedThisFrame;
		}
		_raw.KeyEnter = false;
		Frames(5);
		return started;
	}

	/// <summary>What the start hands to the match (CssSystem.HandOver's ports).</summary>
	public TerrasmashMatchPlan HandOver()
	{
		TerrasmashMatchPlan plan = CssStart.PlanOf(Host.Session);
		for (int i = 0; i < 4; i++)
			Setup.SetPortKind(i, plan.Kinds[i]);
		World();
		return plan;
	}

	/// <summary>P1's mouse clicks a door's HMN / CPU / NA tab.</summary>
	public void Click(int tab)
	{
		CssBox b = CssGeometry.KindTabHit[tab];
		CssPort p1 = Host.Session.Ports[0];
		var (tx, ty) = p1.Fingertip;
		var (x, y) = Host.View.ToScreen(b.CenterX + tx - p1.CursorX, b.CenterY + ty - p1.CursorY);
		_raw.MouseX = (int)x; _raw.MouseY = (int)y; Frames(2);
		_raw.MouseLeft = true; Frames(2);
		_raw.MouseLeft = false; Frames(3);
		_raw.MouseX = 5; _raw.MouseY = 5; Frames();
	}

	/// <summary>P1 clicks the tab until the door is this.</summary>
	public void Set(int door, PortKind kind) { for (int i = 0; i < 3 && Kind(door) != kind; i++) Click(door); }

	/// <summary>B on the screen; <paramref name="before"/>: the pause menu's or key G's transaction ends and puts its snapshot back.</summary>
	public void Cancel(MeleeMatchSetup.State before = null)
	{
		Host.Escape();
		Frames(3);
		if (before != null)
			Setup.Restore(before);
		World();
	}

	/// <summary>P1's X on his own card and A again: what puts the slots in charge without changing anybody.</summary>
	public Room InCharge()
	{
		int k = MeleeMatchSetup.ResolveLocalPad(Setup, 0);
		Slots.Remove(0);
		Slots.TryJoin(k, MeleeGamepads.Devices);
		World();
		return this;
	}

	public PortKind Kind(int door) => Host.Session.Ports[door].Kind;
	public int Pad(int door) => Host.Session.Ports[door].PadIndex;
	public bool Plays(int door, int pad) => Kind(door) == PortKind.Human && Pad(door) == pad && Setup.KindOf(door) == PortKind.Human && Setup.PadOf(door) == pad;
	public string Doors() => string.Join(" ", Host.Session.Ports.Select(p => $"P{p.Index + 1}={p.Kind}({p.PadIndex})")) + $" | {Slots} | {Host.Session.Notice}";
}

/// <summary>ControllerSlotsSystem's lines (its own file needs Terraria): what the select screen, the tick and the capture ask of the slots.</summary>
static class Glue
{
	public sealed class Ports : MeleeMatchSetup.IPortSlots
	{
		private readonly ControllerSlots _s;
		public Ports(ControllerSlots s) => _s = s;
		public long Version => _s.Explicit ? _s.Version : 0;
		public int IndexOf(int slot) => _s.IndexOfSlot(slot, MeleeGamepads.Devices);
		public long PlayerOf(int slot) => _s.PlayerOf(slot);
		public object Save() => _s.Save();
		public void Load(object saved) => _s.Load(saved as ControllerSlots.Memory);
		public void Assigned(int port, int index) => _s.Put(port, index >= 0 ? MeleeGamepads.DeviceAt(index) : 0);
	}

	public static void Hook(Room r)
	{
		ControllerSlots.JoinResult Join(int k, int cpuDoors, int[] hands, out int slot) => r.Slots.TryJoinDoor(k, MeleeGamepads.Devices, cpuDoors, hands, out slot);
		r.Host.SlotJoin = Join;
		r.Host.SlotJoinUnassigned = Join;
	}

	private static readonly int[] SeatPads = new int[4];

	public static bool Gate(Room r, int start)
	{
		MeleeMatchSetup.SeatPads(r.Setup, 0, SeatPads);
		int players = r.Slots.SeatedMask(MeleeGamepads.Devices) | ControllerSlots.TwinsOf(MeleeGamepads.Devices, SeatPads);
		return r.Gate.Step(MeleeGamepads.ConnectedMask, start, false, true, true, SeatPads, players);
	}

	public static void StepSlots(Room r, ref int downWas)
	{
		int down = 0;
		for (int k = 0; k < MeleeGamepads.MaxPads; k++)
			if (!MeleeGamepads.IsPresent(k) || MeleeGamepads.GetRaw(k).Buttons != GamepadButtons.None)
				down |= 1 << k;
		int pressed = down & ~downWas;
		downWas = down;
		r.Slots.Update(MeleeGamepads.Devices, MeleeGamepads.PresentMask, MeleeMatchSetup.ResolveLocalPad(r.Setup, 0));
		if (r.Slots.Explicit)
			r.Slots.TakeBack(MeleeGamepads.Devices, pressed);
	}
}

static class CssSlotsTests
{
	private static int _checks, _failed;
	private const GamepadButtons Pair = GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder;
	private static readonly TerrasmashMode[] Modes = { TerrasmashMode.Terrasmash, TerrasmashMode.Stock, TerrasmashMode.BossRush };

	private static void Check(bool ok, string name)
	{
		_checks++;
		if (ok)
			return;
		_failed++;
		Console.WriteLine("FAIL " + name);
	}

	// A check that follows a click on a door tab. The tabs' boxes come from the player's converted select screen: without it the click
	// does nothing, so the check is reported as TEST SKIP (as NeedsData does), not run.
	private static int _skipped;
	private static void Layout(bool ok, string name)
	{
		if (MeleeTerraria.Common.Configs.TestData.Real)
		{
			Check(ok, name);
			return;
		}
		_skipped++;
		Console.WriteLine("TEST SKIP needs converted data: " + name);
	}

	private static int Main(string[] args)
	{
		foreach (Action test in new Action[] { Returns, ReturnsInSlots, NewControllers, JoinsAgain, CpuDoor, OtherDoorsStay, NobodyLosesHisPlace, Cancel, Refusals, AnyRoom, PairOnAutomaticSlots, OnePressOneDoor, SetUpController, OneReadServesTheScreen, CostumesComeBack, SheikOnTheStartFrame, FriendOnIndexZero,
			PadPluggedOnAKeyboardScreen, FriendsPadsAtTheStart })
			test();
		if (args.Length > 0)
			Wiring(args[0], args.Length > 1 ? args[1] : null);
		Console.WriteLine($"CSS SLOTS TESTS {_checks - _failed}/{_checks}, failures {_failed}" + (_skipped == 0 ? "" : $", skipped {_skipped} (need converted data)"));
		return _failed == 0 ? 0 : 1;
	}

	// ------------------------------------------------------------------ H2: a player's controller drops and is back

	private static void Returns()
	{
		foreach (int player in new[] { 0, 1 })
			foreach (int at in new[] { player, 2 })   // on its own index, or on another one
			{
				string name = $"H2 P{player + 1}'s pad back on {at}: ", pad = player == 0 ? "A" : "B";
				var r = new Room("A", "B");
				r.Setup.SetFighter(0, 2, 0);
				r.Setup.SetFighter(1, 8, 0);
				Check(!r.PressInMatch(pad), name + "before the drop its Start pauses");
				r.X[player] = null;
				r.World(120);
				r.X[at] = pad;
				r.World(600);
				Check(MeleeMatchSetup.ResolveLocalPad(r.Setup, 0) == (player == 0 ? at : 0) && r.Setup.PadOf(1) == (player == 1 ? at : 1), name + "it plays on: " + r.Setup.Describe());
				Check(!r.PressInMatch(pad), name + "its Start pauses, no select screen");
				Check(!r.PressInMatch(pad), name + "and the next one");
				// back with Start already down (a pad that Start switches on)
				r.X[at] = null;
				r.World(30);
				r.X[player] = pad;
				Check(!r.PressInMatch(pad), name + "back with Start held: no select screen");
			}

		// P1 alone in Terrasmash (the other doors NA) with a second pad on the table: it covers for P1's, and P1's own is P1 again when it is back
		var solo = new Room("A", "B");
		solo.Setup.SetPortKind(1, PortKind.Closed);
		solo.Setup.SetFighter(0, 2, 0);
		solo.X[0] = null;
		solo.World(60);
		Check(MeleeMatchSetup.ResolveLocalPad(solo.Setup, 0) == 1, "H2 solo: the pad on the table covers for P1's");
		solo.X[0] = "A";
		solo.World(60);
		Check(solo.Setup.PadOf(0) == 0 && solo.Setup.ParticipantCount == 1, "H2 solo: P1's own pad is P1 again, and opens no other door: " + solo.Setup.Describe());
		Check(!solo.PressInMatch("A"), "H2 solo: its Start pauses");
	}

	private static void ReturnsInSlots()
	{
		foreach (GamepadButtons b in new[] { GamepadButtons.Start, GamepadButtons.X, Pair })
		{
			var r = InMatch(out MeleeMatchSetup s);
			r.X[1] = null;
			r.World(60);
			r.X[1] = "B";
			r.World(60);
			Check(!r.PressInMatch("B", b) && s.PadOf(1) == 1 && r.Slots.IndexOfSlot(1, MeleeGamepads.Devices) == 1, $"H2 slots: P2's pad is back, {b} gives it P2 again and opens nothing: {s.Describe()}");
			Check(!r.PressInMatch("B"), $"H2 slots: ... and after {b} its Start pauses");
		}
		{   // P1's
			var r = InMatch(out MeleeMatchSetup s);
			r.X[0] = null;
			r.World(60);
			Check(s.PadOf(0) == -1, "H2 slots: P1's slot waits for its own pad");
			r.X[0] = "A";
			r.World(200);
			Check(!r.PressInMatch("A") && s.PadOf(0) == 0, "H2 slots: P1's Start pauses and P1 has it again");
		}
		{   // two pads of one model dropped together: each to its own
			var r = InMatch(out MeleeMatchSetup s, "A", "B", "C");
			r.X[1] = r.X[2] = null;
			r.World(60);
			r.X[1] = "B";
			r.X[2] = "C";
			r.World(200);
			Check(!r.PressInMatch("C") && !r.PressInMatch("B") && s.PadOf(1) == 1 && s.PadOf(2) == 2, "H2 slots: P2's and P3's twin pads dropped together: each player has his own again: " + s.Describe());
		}
		{   // P1 set P2 to NA; P2's pad blips: his door stays NA
			var r = InMatch(out MeleeMatchSetup s);
			s.SetPortKind(1, PortKind.Closed);
			r.X[1] = null;
			r.World(30);
			r.X[1] = "B";
			r.World(200);
			r.PressInMatch("B", GamepadButtons.X);
			Check(s.KindOf(1) == PortKind.Closed && r.Slots.IndexOfSlot(1, MeleeGamepads.Devices) == 1, "H2 slots: a blip does not open the door P1 closed: " + s.Describe());
			r.Open(TerrasmashMode.Terrasmash);
			r.Press("B");
			Check(r.Plays(1, 1), "H2 slots: ... and A on the select screen does: " + r.Doors());
		}
		{   // a DualSense (controllers 4 to 7): SDL gives it another instance
			var r = new Room("A");
			r.DualSense("D", 1);
			r.World();
			r.Open(TerrasmashMode.BossRush);
			r.Press("D");
			Check(r.Plays(1, 5), "4-7: a DualSense beside an Xbox pad joins as P2: " + r.Doors());
			r.Cancel();
			r.F[1] = null;
			r.World(60);
			r.DualSense("D", 1);
			r.World(200);
			Check(!r.PressInMatch("D") && r.Setup.PadOf(1) == 5, "4-7: P2's DualSense drops and is back: Start gives it P2 again and pauses: " + r.Setup.Describe());
		}
		{   // back while the select screen is up, with P2's slot free below: its own slot, not the lowest
			var r = InMatch(out MeleeMatchSetup s, "A", "B", "C");
			r.Slots.Remove(1);
			r.World();
			r.X[2] = null;
			r.World(30);
			r.Open(TerrasmashMode.BossRush);
			r.X[2] = "C";
			r.Frames(200);   // XInput's empty indices are only looked at now and then
			r.Press("B");
			r.Press("C");
			Check(r.Plays(1, 1) && r.Plays(2, 2), "back on the select screen: P3's pad is P3 again: " + r.Doors());
		}
		{   // P2's own pad is back when a friend asks: his slot is his
			var r = InMatch(out MeleeMatchSetup s, "A", "B", null);
			r.X[1] = null;
			r.World(30);
			r.X[1] = "B";
			r.X[2] = "C";
			r.World(200);
			r.Open(TerrasmashMode.BossRush);
			r.Press("C");
			r.Press("B");
			Check(r.Plays(1, 1) && r.Plays(2, 2), "a friend's A does not take the slot of a player whose pad is back: " + r.Doors());
		}
	}

	/// <summary>A match with the slots in charge and every pad a player.</summary>
	private static Room InMatch(out MeleeMatchSetup setup, params string[] pads)
	{
		if (pads.Length == 0)
			pads = new[] { "A", "B" };
		var r = new Room(pads).InCharge();
		for (int k = 1; k < pads.Length; k++)
			if (pads[k] != null)
				r.Slots.TryJoin(k, MeleeGamepads.Devices);
		r.World();
		setup = r.Setup;
		for (int k = 0; k < pads.Length; k++)
			setup.SetFighter(k, 2 + k, 0);
		return r;
	}

	private static void NewControllers()
	{
		foreach (bool slots in new[] { false, true })
		{
			string name = slots ? "new pad (slots): " : "new pad: ";
			var r = new Room("A");
			if (slots)
				r.InCharge();
			r.World(60);
			r.X[1] = "B";
			r.World(60);
			Check(r.PressInMatch("B"), name + "its Start opens the select screen");
			r.Open(TerrasmashMode.BossRush);
			r.Press("B");
			Check(r.Plays(1, 1), name + "and it joins as P2: " + r.Doors());
			// it went away before pressing Start: still new when it is back
			r = new Room("A");
			if (slots)
				r.InCharge();
			r.X[1] = "B";
			r.World(60);
			r.X[1] = null;
			r.World(60);
			r.X[1] = "B";
			r.World(60);
			Check(r.PressInMatch("B"), name + "gone and back before joining: its Start still opens the select screen");
			// a third one beside P2, whose own pad blipped
			r = new Room("A", "B");
			if (slots)
			{
				r.InCharge();
				r.Slots.TryJoin(1, MeleeGamepads.Devices);
			}
			r.World();
			r.X[1] = null;
			r.World(30);
			r.X[1] = "B";
			r.World(30);
			r.PressInMatch("B", GamepadButtons.X);
			r.X[2] = "C";
			r.World(30);
			Check(!r.PressInMatch("B") && r.PressInMatch("C"), name + "P2's Start pauses, the third pad's opens the select screen");
		}
		{   // P1 on the keyboard
			var r = new Room();
			r.World(60);
			r.X[1] = "B";
			r.World(60);
			Check(r.PressInMatch("B"), "keyboard P1: a friend's new pad opens the select screen");
			r.Open(TerrasmashMode.Terrasmash);
			if (r.Kind(1) != PortKind.Human)
				r.Press("B");
			Check(r.Plays(1, 1) && r.Pad(0) == -1, "keyboard P1: the friend is P2, P1 keeps the keyboard: " + r.Doors());
			r.X[1] = null;
			r.Frames(3);
			r.X[1] = "B";
			r.Frames(3);
			r.Cancel();
			Check(!r.PressInMatch("B"), "keyboard P1: P2's pad drops and is back: its Start pauses");
		}
		{   // both press at once: the player who is in pauses
			var r = new Room("A");
			r.X[1] = "B";
			r.World(30);
			r.Held["A"] = GamepadButtons.Start;
			Check(!r.PressInMatch("B"), "a player's Start in the same tick (Steam's copy of his pad may be the new one): the pause");
		}
	}

	// ------------------------------------------------------------------ H3: behind an NA door

	private static void JoinsAgain()
	{
		foreach (TerrasmashMode mode in Modes)
			foreach (bool sdl in new[] { false, true })
				foreach (GamepadButtons b in new[] { GamepadButtons.A, GamepadButtons.Start, Pair })
				{
					string pad = sdl ? "D" : "B";
					int index = sdl ? 5 : 1;
					string name = $"H3 {mode} {(sdl ? "DualSense" : "Xbox")} {b}: ";
					Room Desk()
					{
						Room desk;
						if (sdl)
						{
							desk = new Room("A");
							desk.DualSense("D", 1);
							desk.World();
						}
						else
							desk = new Room("A", "B").InCharge();
						return desk;
					}

					// P2 joins, P1 cancels (the pause menu's or key G's transaction), the screen opens again
					Room r = Desk();
					MeleeMatchSetup.State before = r.Setup.Capture();
					r.Open(mode);
					r.Press(pad, b);
					Check(r.Plays(1, index), name + "P2 joins: " + r.Doors());
					r.Cancel(before);
					r.Open(mode);
					Check(r.Kind(1) == PortKind.Closed, name + "cancelled: P2's door is NA again");
					r.Press(pad, b);
					Check(r.Plays(1, index), name + "after a cancel P2 joins again: " + r.Doors());

					// P2 joins, his door is set to NA, the screen opens again
					r = Desk();
					r.Open(mode);
					r.Press(pad);
					r.Set(1, PortKind.Closed);
					Layout(r.Kind(1) == PortKind.Closed && r.Setup.KindOf(1) == PortKind.Closed, name + "P1 sets P2 to NA");
					r.Cancel();
					r.Open(mode);
					r.Press(pad, b);
					Layout(r.Plays(1, index), name + "after NA P2 joins again: " + r.Doors());
					Layout(r.Slots.SlotOf(MeleeGamepads.DeviceAt(index)) == 1 && r.Slots.DeviceOf(2) == 0, name + "in his own slot");
				}

		foreach (TerrasmashMode mode in Modes)
		{
			var r = new Room("A", "B").InCharge();
			r.Open(mode);
			r.Press("B");
			r.Set(1, PortKind.Closed);
			r.Cancel();
			r.Open(mode);
			r.Click(1);
			Layout(r.Plays(1, 1), $"H3 {mode}: P1's click on the NA tab opens the door for the pad of that slot: " + r.Doors());
		}
	}

	// ------------------------------------------------------------------ fix-1225-aa: LB + RB, one read, P1 on the keyboard

	private static void PairOnAutomaticSlots()
	{
		foreach (TerrasmashMode mode in Modes)
		{
			var r = new Room("A", "B");
			r.Setup.SetPortKind(1, PortKind.Closed);
			r.Open(mode);
			r.Press("B", Pair);
			Check(!r.Slots.Explicit && r.Plays(1, 1), $"pair {mode}: LB + RB on a free pad joins as P2 with the automatic slots, like A: " + r.Doors());
			// with no door left it is told why, like A
			r = new Room("A", "B");
			r.Setup.SetPortKind(1, PortKind.Closed);
			r.Open(mode);
			for (int d = 1; d < 4; d++)
				r.Set(d, PortKind.Cpu);
			if (r.Kind(1) != PortKind.Cpu)
				continue;   // a mode without CPUs
			r.Host.Session.Say(null);
			r.Press("B", Pair);
			Check(r.Host.Session.Notice == CssSession.NoDoorNotice, $"pair {mode}: with no door it is told why: " + r.Doors());
		}
	}

	/// <summary>astra-m2: two DualSense, each shown by SDL and again by Steam Input (XInput's list).</summary>
	private static void OnePressOneDoor()
	{
		foreach (bool charge in new[] { false, true })
			foreach (GamepadButtons b in new[] { GamepadButtons.A, GamepadButtons.Start, Pair })
			{
				string file = "";
				for (int i = 0; i < 2; i++)
					file += $"[slot {i}]\r\nname=DualSense\r\nVID=0x054c\r\nPID=0x0ce6\r\ntype=ps5\r\nhandle={i + 5}\r\n";
				var r = new Room("A@0", "B@1") { SteamFile = file };
				r.DualSense("A", 2);
				r.DualSense("B", 3);
				r.World();
				if (charge)
					r.InCharge();
				r.Setup.SetPortKind(1, PortKind.Closed);
				if (charge)
					r.Slots.Remove(1);
				r.Open(TerrasmashMode.Terrasmash);
				r.Frames(3);
				string name = $"one press, {(charge ? "slots" : "automatic")} {b}: ";
				int Humans() => Enumerable.Range(0, 4).Count(d => r.Kind(d) == PortKind.Human);
				Check(ControllerSlots.ProvenTwin(MeleeGamepads.Devices, 0) < 0 && r.Setup.PadOf(0) == 0 && Humans() == 1, name + "P1 plays with Steam's entry of his pad: " + r.Doors());
				if (b != GamepadButtons.Start)
				{
					r.Press("A", b);
					r.Frames(10);
					Check(Humans() == 1, name + "his press opens no door for his own pad: " + r.Doors());
				}
				r.Press("B", b);
				r.Frames(10);
				Check(Humans() == 2 && r.Kind(1) == PortKind.Human, name + "the second pad opens one door: " + r.Doors());
			}
	}

	/// <summary>astra-m4: a controller set up with Y to attack and LB to pause, its A and B on no action, uses the screen with its own buttons.</summary>
	private static void SetUpController()
	{
		var r = new Room("A", "B");
		r.Mapping["B"] = s => new GamepadSample
		{
			Connected = true,
			Buttons = (s.Held(GamepadButtons.Y) ? GamepadButtons.A : 0) | (s.Held(GamepadButtons.LeftShoulder) ? GamepadButtons.Start : 0),
		};
		r.Setup.SetPortKind(1, PortKind.Closed);
		r.Open(TerrasmashMode.Terrasmash);
		r.Press("B", GamepadButtons.Y);
		Check(r.Kind(1) == PortKind.Closed, "set up controller: its attack button is not the screen's A: " + r.Doors());
		r.Press("B");
		Check(r.Plays(1, 1), "set up controller: its own A joins, although no action uses it: " + r.Doors());
		// the button it pauses with must be up before the screen closes, or the match would start in the pause menu
		r.Held["B"] = GamepadButtons.LeftShoulder;
		r.Frames(2);
		r.Host.Escape();
		r.Frames(5);
		Check(r.Host.IsOpen, "set up controller: the closing screen waits for its pause button");
		r.Held.Remove("B");
		r.Frames(3);
		Check(!r.Host.IsOpen, "set up controller: ... and closes when it is up");
	}

	private static void OneReadServesTheScreen()
	{
		foreach (GamepadButtons b in new[] { GamepadButtons.A, GamepadButtons.Start })
		{
			var r = new Room("A", "B");
			r.Setup.SetPortKind(1, PortKind.Closed);
			r.Open(TerrasmashMode.Terrasmash);
			r.Frames(2);
			r.Held["B"] = b;
			r.CaptureRead();      // the frame's read sees the press...
			r.Held.Remove("B");   // ...which is over before anything else could read it
			r.Frames(3);
			Check(r.Plays(1, 1), $"one read: a short {b} that the frame's read saw reaches the select screen: " + r.Doors());
		}
		{   // nobody else reads (the screen alone): it still reads every frame, also a release
			var r = new Room("A", "B");
			r.Setup.SetPortKind(1, PortKind.Closed);
			r.Open(TerrasmashMode.Terrasmash);
			r.CaptureRead();
			r.Frames(2);
			r.Press("B");
			Check(r.Plays(1, 1), "one read: after the frame's reads stop the screen reads by itself: " + r.Doors());
		}
	}

	private static void FriendOnIndexZero()
	{
		foreach (int at in new[] { 0, 1 })
		{
			string name = $"keyboard P1, the friend's pad on index {at}: ";
			var r = new Room();
			r.Open(TerrasmashMode.Terrasmash);
			r.X[at] = "B";
			r.Frames(200);
			r.Press("B");
			Check(r.Pad(0) == -1 && r.Plays(1, at), name + "it is P2, not P1's hand: " + r.Doors());
			r.Cancel();
			Check(MeleeMatchSetup.ResolveLocalPad(r.Setup, 0) == -1 && r.Setup.PadOf(1) == at && !r.Setup.Port0KeyboardOnly,
				name + "and after the screen P1 keeps the keyboard, without giving up a pad of his own for good: " + r.Setup.Describe());
			// P1 turns his own pad on later, in the match: it is his
			r.X[1 - at] = "A";
			r.World(200);
			Check(MeleeMatchSetup.ResolveLocalPad(r.Setup, 0) == 1 - at && r.Setup.PadOf(1) == at, name + "P1's own pad, turned on later, drives P1: " + r.Setup.Describe());
		}
		{   // the friend on index 0 and then another through the slots: P2 and P3, P1's hand still nobody else's
			var r = new Room();
			r.Open(TerrasmashMode.Terrasmash);
			r.X[0] = "B";
			r.Frames(200);
			r.Press("B");
			r.DualSense("D", 2);
			r.Frames(200);
			r.Press("D");
			Check(r.Pad(0) == -1 && r.Plays(1, 0) && r.Plays(2, 6), "keyboard P1, two friends, the first on index 0: P2 and P3: " + r.Doors());
		}
		{   // a pad that was there before the screen keeps being P1's: the rule is only for a P1 who never had one
			var r = new Room("A");
			r.Open(TerrasmashMode.Terrasmash);
			Check(r.Pad(0) == 0, "P1 with a pad: it is his hand on the screen: " + r.Doors());
			r.Cancel();
		}
		{   // a solo player who opened and closed the screen on the keyboard, then turns his pad on: it is P1's, as before
			var r = new Room();
			r.Open(TerrasmashMode.Terrasmash);
			r.Cancel();
			r.X[0] = "A";
			r.World(200);
			Check(MeleeMatchSetup.ResolveLocalPad(r.Setup, 0) == 0 && r.Setup.ParticipantCount == 1, "keyboard P1, screen closed, then his pad on: it is P1's: " + r.Setup.Describe());
		}
		{   // and the screen left by the start of a match (World exit / unload: the host is dropped)
			var r = new Room();
			r.Open(TerrasmashMode.Terrasmash);
			r.Host.Reset();
			r.X[0] = "A";
			r.World(200);
			Check(MeleeMatchSetup.ResolveLocalPad(r.Setup, 0) == 0, "keyboard P1, screen dropped: his pad is still P1's: " + r.Setup.Describe());
		}
	}

	// ------------------------------------------------------------------ fix-1225-aa round 3: P1 on the keyboard and a pad plugged in on the screen

	private static void PadPluggedOnAKeyboardScreen()
	{
		// alone, he does not touch it and starts with Enter: no door opens by itself, and the pad is his in the match
		foreach (int at in new[] { 0, 1 })
		{
			string name = $"keyboard P1, his pad plugged in on the screen (index {at}), not touched: ";
			var r = new Room();
			r.Open(TerrasmashMode.Terrasmash);
			r.X[at] = "A";
			r.Frames(200);
			Check(r.Kind(1) != PortKind.Human, name + "no door opens by itself: " + r.Doors());
			bool started = r.Enter();
			Check(started, name + "Enter starts the match: " + r.Doors());
			if (!started)
				continue;
			TerrasmashMatchPlan plan = r.HandOver();
			Check(plan.PadOf[0] == at && plan.Kinds[1] != PortKind.Human, name + $"the plan gives P1 that pad and no second player (P1 pad {plan.PadOf[0]})");
			Check(MeleeMatchSetup.ResolveLocalPad(r.Setup, 0) == at && r.Setup.ParticipantCount == 1, name + "it drives P1 in the match: " + r.Setup.Describe());
		}
		// he (or a friend) presses a button on it: that asks for a door, like any free pad
		foreach (GamepadButtons b in new[] { GamepadButtons.A, GamepadButtons.Start, Pair })
		{
			var r = new Room();
			r.Open(TerrasmashMode.Terrasmash);
			r.X[0] = "A";
			r.Frames(200);
			r.Press("A", b);
			Check(r.Pad(0) == -1 && r.Plays(1, 0), $"keyboard P1, the plugged pad presses {b}: it is P2: " + r.Doors());
		}
		{   // two friends: nothing until each presses
			var r = new Room();
			r.Open(TerrasmashMode.Terrasmash);
			r.X[0] = "B";
			r.X[1] = "C";
			r.Frames(200);
			Check(r.Kind(1) != PortKind.Human && r.Kind(2) != PortKind.Human, "keyboard P1, two friends plug in: no door opens by itself: " + r.Doors());
			r.Press("B");
			r.Press("C");
			Check(r.Pad(0) == -1 && r.Plays(1, 0) && r.Plays(2, 1), "keyboard P1, two friends press A: P2 and P3: " + r.Doors());
		}
		{   // a P1 with a pad: a plugged pad still joins by itself
			var r = new Room("A");
			r.Open(TerrasmashMode.Terrasmash);
			r.X[1] = "B";
			r.Frames(200);
			Check(r.Pad(0) == 0 && r.Plays(1, 1), "P1 with a pad: a pad plugged in on the screen joins by itself, as before: " + r.Doors());
		}
		{   // the screens are cancelled and their snapshot put back, after a friend joined on index 0
			var r = new Room();
			MeleeMatchSetup.State before = r.Setup.Capture();
			r.Open(TerrasmashMode.Terrasmash);
			r.X[0] = "B";
			r.Frames(200);
			r.Press("B");
			r.Cancel(before);
			Check(MeleeMatchSetup.ResolveLocalPad(r.Setup, 0) == -1, "keyboard P1, cancelled after the friend joined: his pad does not become P1's: " + r.Setup.Describe());
			r.Open(TerrasmashMode.Terrasmash);
			r.Press("B");
			Check(r.Pad(0) == -1 && r.Plays(1, 0), "keyboard P1, the screen again: the friend is P2: " + r.Doors());
			r.Cancel();
			r.X[1] = "A";
			r.World(200);
			Check(MeleeMatchSetup.ResolveLocalPad(r.Setup, 0) == 1, "keyboard P1, after all that his own pad, turned on, is his: " + r.Setup.Describe());
		}
		{   // P1 turns his own door into a CPU and back on the screen
			var r = new Room();
			r.Open(TerrasmashMode.Stock);
			r.Set(0, PortKind.Cpu);
			Layout(r.Kind(0) == PortKind.Cpu, "setup: P1's door a CPU: " + r.Doors());
			r.Set(0, PortKind.Human);
			r.X[0] = "B";
			r.Frames(200);
			r.Press("B");
			Check(r.Pad(0) == -1 && r.Plays(1, 0), "keyboard P1, door to CPU and back: the friend's pad is P2, not P1's hand: " + r.Doors());
		}
	}

	// ------------------------------------------------------------------ int-1225-b: P1 on the keyboard, whose pad he gets at the start

	/// <summary>A keyboard P1's screen where each of these pads, plugged in with it open, asked for a door with A.</summary>
	private static Room Friends(params string[] pads)
	{
		var r = new Room();
		for (int d = 1; d < 4; d++)
			r.Setup.SetPortKind(d, PortKind.Closed);
		r.Open(TerrasmashMode.Stock);
		for (int k = 0; k < pads.Length; k++)
			r.X[k] = pads[k];
		r.Frames(200);
		foreach (string pad in pads.Distinct())
			r.Press(pad);
		return r;
	}

	private static void StartGives(Room r, int pad, string name)
	{
		foreach (CssPort p in r.Host.Session.Ports)
			if (p.Kind == PortKind.Human && p.Index > 0)   // every friend who plays has picked
				(p.Cell, p.TokenPlaced, p.Carrying, p.CarriedBy) = (Mario, true, -1, -1);
		bool started = r.Enter();
		TerrasmashMatchPlan plan = started ? r.HandOver() : null;
		int reads = MeleeMatchSetup.ResolveLocalPad(r.Setup, 0);
		Layout(started && plan.PadOf[0] == pad && reads == pad, name + $" (started {started}, plan {plan?.PadOf[0]}, P1 reads {reads}, expected {pad}): " + r.Doors());
	}

	private static void FriendsPadsAtTheStart()
	{
		{   // B is P2, and Steam's copy of his pad (the same presses on another index) took P3, which P1 sets to NA
			Room r = Friends("B", "B");
			r.Set(2, PortKind.Closed);
			Layout(r.Plays(1, 0) && r.Kind(2) == PortKind.Closed, "setup: the friend is P2, his copy's door NA: " + r.Doors());
			StartGives(r, -1, "keyboard P1, Steam's copy of P2's pad is not P1's");
			// the screen opened again: its hand is nobody's, nobody pressed it since, and it is still the friend's
			r.Reopen(TerrasmashMode.Stock, Mario);
			StartGives(r, -1, "... nor at the next start");
		}
		foreach (PortKind kind in new[] { PortKind.Closed, PortKind.Cpu })
		{   // B and C join; C's door ends NA or a CPU
			Room r = Friends("B", "C");
			r.Set(2, kind);
			Layout(r.Plays(1, 0) && r.Kind(2) == kind, $"setup: B is P2, C's door {kind}: " + r.Doors());
			StartGives(r, -1, $"keyboard P1, the pad of the friend whose door is {kind} is not P1's");
			r.Reopen(TerrasmashMode.Stock, Mario);
			if (kind == PortKind.Closed)
			{
				r.Press("C");
				Check(r.Pad(0) == -1 && r.Plays(2, 1), "keyboard P1, the next screen: C joins again with A: " + r.Doors());
			}
			else
				Check(r.Pad(0) == -1, "keyboard P1, the next screen: C's pad is not P1's hand: " + r.Doors());
		}
		{   // the same, and the screen left with BACK
			Room r = Friends("B", "C");
			r.Set(2, PortKind.Closed);
			r.Cancel();
			Check(MeleeMatchSetup.ResolveLocalPad(r.Setup, 0) == -1, "keyboard P1, BACK: C's pad is not P1's: " + r.Setup.Describe());
		}
		{   // P1's own pad beside them, that nobody pressed: his
			Room r = Friends("B", "C");
			r.Set(2, PortKind.Closed);
			r.X[2] = "A";
			r.Frames(200);
			StartGives(r, 2, "keyboard P1, the pad nobody pressed is his, not C's");
		}
		// alone at the keyboard with one pad (and Steam's copy of it): he pressed A on it, so it took a door, and plays without that door: both are his
		foreach (string[] pads in new[] { new[] { "A" }, new[] { "A", "A" } })
			foreach (PortKind kind in new[] { PortKind.Closed, PortKind.Cpu })
			{
				Room r = Friends(pads);
				for (int d = 1; d <= pads.Length; d++)
					r.Set(d, kind);
				StartGives(r, 0, $"keyboard P1 alone, his {(pads.Length == 1 ? "pad" : "pad and its copy")} pressed, the door {kind}: it is his");
			}
		{   // alone, a friend's pad that joined and left, and P1's own that nobody pressed: his own
			Room r = Friends("B");
			r.Set(1, PortKind.Cpu);
			r.X[1] = "A";
			r.Frames(200);
			StartGives(r, 1, "keyboard P1, the friend's door a CPU: the pad nobody pressed is P1's");
		}
	}

	// ------------------------------------------------------------------ H4: P2 is a CPU

	private static void CpuDoor()
	{
		foreach (TerrasmashMode mode in new[] { TerrasmashMode.Stock, TerrasmashMode.BossRush })
		{
			var r = new Room("A", "B").InCharge();
			r.Open(mode);
			r.Set(1, PortKind.Cpu);
			r.Press("B");
			Layout(r.Kind(1) == PortKind.Cpu && r.Plays(2, 1), $"H4 {mode}: with P2 a CPU the friend is P3: " + r.Doors());

			// he had P2, his door became a CPU and the screen opened again
			r = new Room("A", "B").InCharge();
			r.Open(mode);
			r.Press("B");
			r.Set(1, PortKind.Cpu);
			r.Cancel();
			r.Open(mode);
			r.Press("B", GamepadButtons.Start);
			Layout(r.Kind(1) == PortKind.Cpu && r.Plays(2, 1) && r.Slots.DeviceOf(1) == 0, $"H4 {mode}: his own door a CPU: he moves to P3: " + r.Doors());
		}
	}

	// ------------------------------------------------------------------ H6: the other doors stay

	private static void OtherDoorsStay()
	{
		foreach (TerrasmashMode mode in Modes)
		{
			var r = new Room("A", "B", "C").InCharge();
			r.Open(mode);
			r.Press("B");
			r.Set(1, PortKind.Closed);
			r.Press("C");
			Layout(r.Kind(1) == PortKind.Closed && r.Setup.KindOf(1) == PortKind.Closed && r.Plays(2, 2), $"H6 {mode}: P3 joins and P2 stays NA: " + r.Doors());
			r.Cancel();
			r.Open(mode);
			r.Press("B");
			Layout(r.Plays(1, 1) && r.Plays(2, 2), $"H6 {mode}: later P2 joins and P3 stays: " + r.Doors());
		}
	}

	// ------------------------------------------------------------------ nobody loses his place

	private static void NobodyLosesHisPlace()
	{
		{   // P1 and P2 by the automatic ports; the first join through the slots is a third one's
			var r = new Room("A", "B");
			r.DualSense("D", 2);
			r.World();
			r.Open(TerrasmashMode.BossRush);
			r.Press("D");
			Check(r.Plays(0, 0) && r.Plays(1, 1) && r.Plays(2, 6), "a DualSense joins beside P1 and P2: it is P3 and P2 keeps his place: " + r.Doors());
		}
		{   // P1 plays with the keyboard, a friend with the only Xbox pad
			var r = new Room();
			r.X[1] = "B";
			r.World(200);
			r.DualSense("D", 2);
			r.World();
			r.Open(TerrasmashMode.Terrasmash);
			if (r.Kind(1) != PortKind.Human)
				r.Press("B");
			r.Press("D");
			Check(r.Pad(0) == -1 && r.Plays(1, 1) && r.Plays(2, 6), "keyboard P1, two friends: P2 and P3, and P1's hand is nobody else's: " + r.Doors());
			r.Cancel();
			r.Slots.Remove(1);
			r.World();
			r.Open(TerrasmashMode.Terrasmash);
			r.Press("B");
			Check(r.Pad(0) == -1 && r.Plays(1, 1), "keyboard P1: P2 taken out joins again as P2: " + r.Doors());
		}
		{   // P1 left his pad (X on his card) and plays with the keyboard: the friend is P2, not P1's second hand
			var r = new Room("A", "B").InCharge();
			r.Slots.Remove(0);
			r.World();
			r.Open(TerrasmashMode.Terrasmash);
			r.Press("B");
			Check(r.Pad(0) == -1 && r.Plays(1, 1), "keyboard P1 with the slots in charge: a friend's A is P2: " + r.Doors());
			r.Press("A");
			Check(r.Plays(0, 0) && r.Plays(1, 1), "... and A on the pad P1 had is P1 again: " + r.Doors());
		}
	}

	// ------------------------------------------------------------------ a cancelled screen

	private static void Cancel()
	{
		{   // the slots are not left in charge by a join that was undone
			var r = new Room("A");
			r.DualSense("D", 1);
			r.World();
			MeleeMatchSetup.State before = r.Setup.Capture();
			r.Open(TerrasmashMode.BossRush);
			r.Press("D");
			r.Cancel(before);
			Check(!r.Slots.Explicit && r.Slots.DeviceOf(1) == 0 && r.Slots.IndexOfSlot(0, MeleeGamepads.Devices) == 0 && r.Setup.PadOf(0) == 0 && r.Setup.KindOf(1) == PortKind.Closed,
				"cancel: the DualSense's join is undone, slots and doors: " + r.Slots + " " + r.Setup.Describe());
		}
		{   // P1's own pad given to P2 on the screen (the split) and cancelled: P1 has it back
			var r = new Room("A", "B").InCharge();
			MeleeMatchSetup.State before = r.Setup.Capture();
			r.Setup.SetPortKind(2, PortKind.Human);
			r.Setup.AssignPad(2, -1);
			r.Setup.AssignPad(2, 0);
			Check(r.Setup.PadOf(0) == -1 && r.Slots.IndexOfSlot(2, MeleeGamepads.Devices) == 0, "setup: P1's pad is P3's");
			r.Setup.Restore(before);
			r.World();
			Check(r.Setup.PadOf(0) == 0 && r.Slots.IndexOfSlot(0, MeleeGamepads.Devices) == 0 && r.Slots.DeviceOf(2) == 0 && r.Setup.KindOf(2) == PortKind.Closed,
				"cancel: P1 has his pad back, slot and port: " + r.Slots + " " + r.Setup.Describe());
		}
		{   // what the player set on the Controllers screen meanwhile is his choice: it stays and its door opens
			var r = new Room("A", "B").InCharge();
			MeleeMatchSetup.State before = r.Setup.Capture();
			var screen = new ControllersScreen(r.Slots);
			void Step(bool a)
			{
				var n = new ControllersInput
				{
					Focus = true, Pads = new GamepadSample[8], MenuButtons = new PadButton[8], StickX = new int[8], StickY = new int[8], ConnectedMask = MeleeGamepads.PresentMask, P1Index = 0,
				};
				n.Pads[0] = n.Pads[1] = new GamepadSample { Connected = true };
				n.MenuButtons[1] = a ? PadButton.A : PadButton.None;
				screen.Step(n, MeleeGamepads.Devices);
			}
			Step(false);
			Step(false);
			Step(true);
			Check(r.Slots.IndexOfSlot(1, MeleeGamepads.Devices) == 1, "setup: P2 joined on the Controllers screen");
			r.Setup.FollowSlots();
			r.Setup.Restore(before);
			r.World();
			Check(r.Slots.IndexOfSlot(1, MeleeGamepads.Devices) == 1 && r.Setup.KindOf(1) == PortKind.Human && r.Setup.PadOf(1) == 1, "cancel: a join on the Controllers screen stays: " + r.Setup.Describe());
		}
		{   // nothing changed: nothing moves
			var r = InMatch(out MeleeMatchSetup s);
			long version = r.Slots.Version;
			s.Restore(s.Capture());
			Check(r.Slots.Version == version && s.PadOf(1) == 1, "cancel without a change: the slots are untouched");
		}
	}

	// ------------------------------------------------------------------ who cannot join is told why

	private static void Refusals()
	{
		foreach (bool slots in new[] { false, true })
		{
			var r = new Room("A", "B");
			if (slots)
				r.InCharge();
			r.Setup.SetPortKind(1, PortKind.Closed);
			r.Open(TerrasmashMode.Stock);
			for (int d = 1; d < 4; d++)
				r.Set(d, PortKind.Cpu);
			r.Press("B");
			Layout(r.Host.Session.Notice == CssSession.NoDoorNotice && r.Kind(3) == PortKind.Cpu, $"three CPUs (slots {slots}): the friend is told there is no door: " + r.Doors());
			r.Set(2, PortKind.Closed);
			r.Press("B");
			Layout(r.Plays(2, 1), $"three CPUs (slots {slots}): with P3 NA he joins there: " + r.Doors());
		}
		{
			var r = new Room("A");
			r.DualSense("D", 1);
			r.World();
			MeleeControls.DirectOption = false;
			r.Open(TerrasmashMode.Stock);
			r.Press("D");
			Check(r.Host.Session.Notice == CssSession.DirectInputNotice && r.Kind(1) == PortKind.Closed, "Direct Controller Input off: a DualSense is told why: " + r.Doors());
			MeleeControls.DirectOption = true;
		}
		{   // on the very screen where P1 set him to NA he keeps his hand (Melee): A on nothing says where to confirm
			var r = new Room("A", "B").InCharge();
			r.Open(TerrasmashMode.Terrasmash);
			r.Press("B");
			r.Set(1, PortKind.Closed);
			r.Press("B");
			Layout(r.Host.Session.Notice == CssSession.ClosedDoorNotice(1), "the hand of an NA door is told how to play: " + r.Doors());
		}
	}

	// ------------------------------------------------------------------ any room

	/// <summary>Random rooms and orders: whoever presses A or Start gets a door or is told why not, and no other player's door changes.</summary>
	private static void AnyRoom()
	{
		var rng = new Random(20261225);
		int asked = 0, silent = 0, robbed = 0, uncancelled = 0;
		string first = null;
		for (int round = 0; round < 150; round++)
		{
			var r = new Room(rng.Next(4) == 0 ? null : "A", rng.Next(3) == 0 ? null : "B", rng.Next(2) == 0 ? null : "C");
			r.World(200);
			for (int v = 0; v < 2; v++)
				if (rng.Next(2) == 0)
					r.DualSense("D" + v, v);
			r.World(200);
			if (rng.Next(2) == 0 && r.Setup.PadOf(0) >= 0)
				r.InCharge();
			string log = "";
			for (int open = 0; open < 3; open++)
			{
				TerrasmashMode mode = Modes[rng.Next(Modes.Length)];
				MeleeMatchSetup.State before = rng.Next(2) == 0 ? r.Setup.Capture() : null;
				string doorsBefore = r.Setup.Describe(), slotsBefore = r.Slots.ToString();
				r.Open(mode);
				log += $" | {mode}:";
				for (int act = 0; act < 5; act++)
				{
					if (rng.Next(3) == 0)
					{
						int door = 1 + rng.Next(3);
						r.Click(door);
						log += $" tab{door + 1}";
						continue;
					}
					var pads = new List<(string Name, int Index)>();
					for (int k = 0; k < 4; k++)
					{
						if (r.X[k] != null) pads.Add((r.X[k], k));
						if (r.F[k] != null) pads.Add((r.F[k], r.X.Any(x => x != null) ? 4 + k : k));   // without XInput's, SDL's are the first ones
					}
					if (pads.Count == 0)
						break;
					var (name, index) = pads[rng.Next(pads.Count)];
					bool hand = r.Host.Session.Ports.Any(p => p.PadIndex == index);
					var others = r.Host.Session.Ports.Where(p => p.Kind == PortKind.Human).Select(p => (p.Index, p.PadIndex)).ToList();
					r.Host.Session.Say(null);
					r.Press(name, hand || rng.Next(2) == 0 ? GamepadButtons.A : GamepadButtons.Start);
					log += $" {name}";
					if (hand)
						continue;   // it has a hand already: its A is a click where the hand is
					asked++;
					if (!r.Host.Session.Ports.Any(p => p.Kind == PortKind.Human && p.PadIndex == index) && r.Host.Session.Notice == null)
					{
						silent++;
						first ??= $"silent {name}: {log} -> {r.Doors()}";
					}
					foreach (var (d, pad) in others)
						if (r.Host.Session.Ports[d].Kind != PortKind.Human || r.Pad(d) != pad && !(pad < 0 && r.Pad(d) == index))
						{
							robbed++;
							first ??= $"robbed P{d + 1} by {name}: {log} -> {r.Doors()}";
						}
				}
				r.Cancel(before);
				if (before != null && (r.Setup.Describe() != doorsBefore || r.Slots.ToString() != slotsBefore))
				{
					uncancelled++;
					first ??= $"cancel: {log} -> {doorsBefore} {slotsBefore} / {r.Setup.Describe()} {r.Slots}";
				}
			}
		}
		Check(asked > 100 && silent == 0 && robbed == 0 && uncancelled == 0, $"any room: {asked} requests, {silent} without a door nor a reason, {robbed} doors taken from a player, {uncancelled} cancels that left a change; first: {first}");
	}

	// ------------------------------------------------------------------ fix-1225-ee H4: the same fighter keeps each door's costume

	private static readonly int Mario = CssGrid.IndexOfRoster("MARIO");

	/// <summary>Opens a screen with the doors of <paramref name="players"/> controllers, all on Mario.</summary>
	private static Room AllMario(int players, TerrasmashMode mode)
	{
		var r = new Room(new[] { "a", "b", "c", "d" }.Take(players).ToArray());
		for (int i = 0; i < players; i++)
			r.Setup.SetFighter(i, MeleeRoster.ByName("MARIO").Css, 0);
		r.Open(mode);
		r.Host.Reset();
		r.Reopen(mode, Mario);
		return r;
	}

	/// <summary>Start, the match's ports and fighters as CssSystem.HandOver gives them, and the Start's costumes by door.</summary>
	private static string Started(Room r, int players)
	{
		Check(r.Enter(), $"costumes {players}: Start is taken: {r.Doors()} {r.Host.Session.BlockedReason}");
		TerrasmashMatchPlan plan = r.HandOver();
		List<CssParticipant> people = CssStart.Plan(r.Host.Session);
		for (int i = 0; i < 4; i++)
			r.Setup.SetFighter(i, plan.CharKinds[i], plan.Costumes[i]);
		return string.Join(",", people.Select(x => x.Costume));
	}

	private static string Worn(Room r, int players) => string.Join(",", r.Host.Session.Ports.Take(players).Select(p => p.Costume));

	private static void CostumesComeBack()
	{
		for (int players = 2; players <= 4; players++)
		{
			Room r = AllMario(players, TerrasmashMode.Stock);
			string opened = Worn(r, players);
			Check(opened.Split(',').Distinct().Count() == players, $"costumes {players}: opened with no plan, equal fighters wear different colours ({opened})");
			// an explicit choice: the last controller takes the next free colour
			r.Press(((char)('a' + players - 1)).ToString(), GamepadButtons.X);
			string chosen = Worn(r, players);
			Check(chosen != opened, $"costumes {players}: X changes the last door's colour ({opened} -> {chosen})");
			string first = Started(r, players);
			r.Reopen(TerrasmashMode.Stock, Mario);
			string again = Worn(r, players);
			string second = Started(r, players);
			Check(first == chosen && again == chosen && second == chosen, $"costumes {players}: back through the main menu, each door keeps its colour (chosen {chosen}, started {first}, reopened {again}, started again {second})");

			// team battle: the doors wear their team's colour and keep their own underneath
			r.Reopen(TerrasmashMode.Stock, Mario);
			r.Host.Session.ToggleTeams(0);
			Started(r, players);
			r.Reopen(TerrasmashMode.Stock, Mario);
			Check(!r.Host.Session.Teams && Worn(r, players) == chosen, $"costumes {players}: after a team battle each door has its own colour again ({Worn(r, players)}, chosen {chosen})");
		}
	}

	// ------------------------------------------------------------------ fix-1225-ee H6: A in the very frame of somebody else's Start

	/// <summary>A guest on Zelda; another door presses Start in the frame the guest's A goes down, comes up or stays down.</summary>
	private static void SheikOnTheStartFrame()
	{
		int zelda = CssGrid.ZeldaIndex;
		var pads = new[] { "a", "b", "c", "d" };
		for (int guest = 1; guest < 4; guest++)
			foreach (int starter in new[] { 0, 1, 2, 3 })
			{
				if (starter == guest)
					continue;
				foreach (var (before, now) in new[] { (false, true), (true, false), (true, true) })
				{
					var r = new Room(pads);
					r.Open(TerrasmashMode.Stock);
					r.Host.Reset();
					var cells = new[] { Mario, Mario, Mario, Mario };
					cells[guest] = zelda;
					r.Host.Open(r.Setup, false, cells, TerrasmashMode.Stock, new CssRawInput { Focus = true });
					r.Frames(3);
					// every hand is used (a move would do; a press of L is one that does nothing else)
					foreach (string pad in pads)
						r.Press(pad, GamepadButtons.LeftShoulder);
					if (before)
					{
						r.Held[pads[guest]] = GamepadButtons.A;
						r.Frames(3);
					}
					if (now)
						r.Held[pads[guest]] = GamepadButtons.A;
					else
						r.Held.Remove(pads[guest]);
					r.Held[pads[starter]] = GamepadButtons.Start;
					r.Frames(1);
					bool started = r.Host.StartedThisFrame;
					string roster = started ? CssStart.Plan(r.Host.Session).First(x => x.Port == guest).Roster : null;
					string expected = now ? "SHEIK" : CssGrid.Cells[zelda].Roster;
					Layout(started && roster == expected, $"sheik P{guest + 1}, Start by P{starter + 1}, A {(before ? "down" : "up")} -> {(now ? "down" : "up")}: {expected} expected, started={started} as {roster}");
					r.Held.Clear();
					r.Frames(5);
				}
			}
	}

	// ------------------------------------------------------------------ the lines this suite cannot run

	private static void Wiring(string common, string cut)
	{
		void Has(string check, string file, string line)
		{
			string text = File.ReadAllText(Path.Combine(common, file)).Replace("\r\n", "\n");
			if (check == cut)
				text = text.Replace(line, "");
			Check(text.Contains(line), $"wiring {check}: {file} has \"{line}\"");
		}
		Has("join", "Input/ControllerSlotsSystem.cs", "Slots.TryJoinDoor(k, MeleeGamepads.Devices, cpuDoors, hands, out slot);");
		Has("back", "Input/ControllerSlotsSystem.cs", "if (Slots.TakeBack(MeleeGamepads.Devices, pressed)) // slots-take-back");
		Has("player", "Input/ControllerSlotsSystem.cs", "public long PlayerOf(int slot) => Slots.PlayerOf(slot);");
		Has("save", "Input/ControllerSlotsSystem.cs", "public object Save() => Slots.Save();");
		Has("load", "Input/ControllerSlotsSystem.cs", "Slots.Load(saved as ControllerSlots.Memory)");
		Has("players", "Input/ControllerSlotsSystem.cs", "return Slots.SeatedMask(MeleeGamepads.Devices) | ControllerSlots.TwinsOf(MeleeGamepads.Devices, seatPads);");
		Has("seats", "Input/GamepadCapture.cs", "int players = ControllerSlotsSystem.PlayersPads(_seatPads); // join-seats");
	}
}
