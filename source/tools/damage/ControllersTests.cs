// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Prompts;

// controllers (run_private.py): the user's requests of 2026-10-23. The "Controllers" screen of Melee's mode menu: four slots keyed by DEVICE,
// joined Nintendo's way (A or LB + RB on a controller that holds no slot takes the LOWEST free slot), P1 on the game's controller by default,
// P1's Smash hand with an X on each card to remove anybody (P1 too), B / Circle goes back from P1 ONLY, a card lights up and grows only while
// its controller shows input; an entry PROVEN (facts only, no timing) to be Steam's copy of a player's controller cannot take a slot; the
// match setup follows the slots once the player set them, P1 included; the prompts follow P1 only; the menus' mouse hand shows only after
// the mouse moves and starts over on every screen; nothing allocates per frame (round 2, Sol's review).
// Real code: ControllerSlots, ControllerKinds, SlotGlow, ControllersScreen, ControllersLayout, MouseHandPolicy, PadUseWatch, ModeMenuSession,
// MeleeMatchSetup (with a fake IPortSlots and MeleeGamepads driven by a fake source), MenuButtonMaps, GamepadMapping, PadIdentity, PadDevices.
// The glue the suite cannot run (CssSystem, CssHost, InputPrompts, MenuHandSystem, CssAssets) is read as text. Arguments: <Common dir> [check to cut].
// controller-pictures: the shipped pictures (Assets/UI/Controllers) by family, their whole-scale fit, the stand-in when one is missing, each loaded once.
// The controls ctl-* (controllers_jobs.py) must make this fail.
static class ControllersTests
{
	static int checks, failed;

	static void Check(bool ok, string name)
	{
		if (NeedsData.Skip(name)) return;
		checks++;
		if (!ok)
		{
			failed++;
			Console.WriteLine("FAIL " + name);
		}
	}

	static int Main(string[] args)
	{
		if (args.Length == 2 && args[0] == "setup")
			return MappingPanel(args[1]);
		string common = args.Length > 0 ? args[0] : null;
		string cut = args.Length > 1 ? args[1] : null;
		Kinds();
		JoinRules();
		Twins();
		Glow();
		Screen();
		Echo();
		MouseHand();
		Allocations();
		Pictures();
		Menu();
		Setup();
		Wizard();
		if (common != null)
			Glue(common, cut);
		Console.WriteLine(failed == 0 ? $"CONTROLLERS TESTS passed ({checks})" : $"CONTROLLERS TESTS failed {failed}/{checks}");
		return failed == 0 ? 0 : 1;
	}

	static int MappingPanel(string dll)
	{
		SdlVirtualFixture.Init(dll);
		try
		{
			SdlVirtualFixture.Require(SdlJoystickNative.SDL_NumJoysticks() == 0, "setup regression needs an SDL inventory without physical controllers");
			using (var panel = new ControllerMappingPanel())
			{
				var text = new List<string>();
				var canvas = new QuietCanvas { RecordText = text.Add };
				bool Shows(string message)
				{
					text.Clear();
					panel.Draw(canvas, new CssView(0, 0, 1920, 1080));
					return text.Any(line => line.Contains(message, StringComparison.Ordinal));
				}
				bool Step(float x = 0, float y = 0, bool click = false, bool right = false) => panel.Step(new ControllersInput
				{
					Focus = true, Click = click, RightClick = right, PointerX = x, PointerY = y,
				});
				void Click(float x, float y)
				{
					Check(Step(x, y, click: true), "mapping panel consumes mouse click");
					Step();
				}

				Click(22, 16);
				Check(panel.Open && Shows("Connect a controller"), "empty setup is reachable with the mouse alone");
				// Terraria's cursor is off on this screen and P1's hand is under the panel: the panel draws the hand at the mouse, on top
				(float X, float Y) Hand(float x, float y)
				{
					Step(x, y);
					var hand = (X: float.NaN, Y: float.NaN);
					canvas.RecordImage = (key, px, py) => { if (key.StartsWith("hand/", StringComparison.Ordinal)) hand = (px, py); };
					panel.Draw(canvas, new CssView(0, 0, 1920, 1080));
					canvas.RecordImage = null;
					return hand;
				}
				var here = Hand(5, 5);
				var there = Hand(-10, -3);
				float unit = new ControllersView(new CssView(0, 0, 1920, 1080)).Scale;
				Check(Math.Abs(here.X - there.X - 15f * unit) < 0.01f && Math.Abs(there.Y - here.Y - 8f * unit) < 0.01f,
					"the open panel draws the hand where the mouse is");
				Check(panel.Back() && !panel.Open && !panel.Back(), "Escape leaves the empty setup and delegates the next Escape to Controllers");
				Click(22, 16);
				Click(23, -13);
				Check(!panel.Open, "mouse Back leaves the empty list");

				int id = SdlVirtualFixture.Attach(0x0079, 0x0006, "Mapping test controller");
				panel.Dispose();
				Click(22, 16);
				Check(Shows("Mapping test controller"), "the re-opened list names the raw SDL device");
				Click(0, 8);
				Check(Shows("Begin"), "mouse setup opens the neutral prompt");
				Check(panel.Back() && panel.Open && Shows("Mapping test controller"), "Escape cancels before capture");

				Click(0, 8);
				Click(0, -5);
				Check(Shows("attack button"), "mouse Begin starts capture");
				Check(panel.Back() && panel.Open && Shows("Mapping test controller"), "Escape cancels during capture");

				Click(0, 8);
				Click(0, -5);
				Click(23, -13);
				Check(panel.Open && Shows("Mapping test controller"), "mouse Cancel returns to the device list");
				Click(0, 8);
				Click(0, -5);
				Check(Step(right: true) && panel.Open && Shows("Mapping test controller"), "right-click cancels capture");
				Check(Step(right: true) && panel.Open, "holding right-click cancels only one level");
				Step();
				Check(Step(right: true) && !panel.Open, "a second right-click leaves setup");
				Step();

				Click(22, 16);
				Click(0, 8);
				Click(0, -5);
				SdlVirtualFixture.SDL_JoystickSetVirtualButton(SdlVirtualFixture.Handles[id], 0, 1);
				SdlVirtualFixture.SDL_JoystickUpdate();
				// a click where Skip would be, on a step that shows no Skip, must not swallow the press of that frame
				Check(Step(0, -13, click: true) && Shows("Release the control"), "capture reaches the release step");
				SdlVirtualFixture.Detach(id);
				Check(Step() && panel.Open && Shows("Controller disconnected") && Shows("Connect a controller"),
					"unplugging during capture drops the reader and refreshes the empty list");
				Click(23, -13);
				Check(!panel.Open, "mouse Back works immediately after unplug");
			}
		}
		finally
		{
			SdlVirtualFixture.Quit();
		}
		Console.WriteLine($"CONTROLLER SETUP TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	// ------------------------------------------------------------------ the setup wizard and the inventory's bounds

	static void Wizard()
	{
		// astra-o1
		Check(WidescreenMath.AutoApplies(true, 0) && !WidescreenMath.AutoApplies(false, 0) && !WidescreenMath.AutoApplies(true, 1) && !WidescreenMath.AutoApplies(true, 2),
			"16:9: switched in single player with the option on, never online");
		// astra-m5: a controller plugged in (or back) with a stick or trigger held: its rest is not where it was held
		{
			var bound = new ControllerProfile { Bindings = new ControlBinding[ControllerProfile.Count] };
			bound.Bindings[ControllerProfile.MoveX] = new ControlBinding(ControlKind.Axis, 0, 1);
			bound.Bindings[ControllerProfile.MoveY] = new ControlBinding(ControlKind.Axis, 1, -1);
			bound.Bindings[ControllerProfile.Shield] = new ControlBinding(ControlKind.Axis, 4, 1);
			bound.Bindings[ControllerProfile.OtherShield] = new ControlBinding(ControlKind.Axis, 5, -1);
			var first = new ControllerRawInput();
			first.Axes[0] = -30000;   // the stick held left and up, and L
			first.Axes[1] = -30000;
			first.Axes[4] = 32767;
			first.Axes[5] = 32767;    // R rests at this end
			short[] rest = bound.RestOf(first);
			GamepadSample held = bound.Sample(first, rest, false);
			Array.Clear(first.Axes, 0, 5);
			GamepadSample free = bound.Sample(first, rest, false);
			Check(held.LeftX < -0.9f && held.LeftY > 0.9f && held.LeftTrigger > 0.9f && held.RightTrigger == 0f, "rest: held at the first read, the stick and the trigger already act");
			Check(free.LeftX == 0f && free.LeftY == 0f && free.LeftTrigger == 0f && free.RightTrigger == 0f, "rest: ... and let go they are still, nobody walks the other way");
			first.Axes[0] = 3000;     // a worn stick, off its middle
			rest = bound.RestOf(first);
			// astra-r2: XInput: held a quarter of the way or less at the first read, it still rests in the middle once let go
			first.FromXInput(new GamepadSample { Connected = true, LeftX = 0.24f, LeftTrigger = 0.3f });
			held = bound.Sample(first, ControllerProfile.XInputRest, false);
			first.FromXInput(new GamepadSample { Connected = true });
			free = bound.Sample(first, ControllerProfile.XInputRest, false);
			Check(Math.Abs(held.LeftX - 0.24f) < 0.001f && Math.Abs(held.LeftTrigger - 0.3f) < 0.001f && free.LeftX == 0f && free.LeftTrigger == 0f,
				"rest: XInput's is known, whatever is held when it is plugged in");
			first.Axes[0] = 3000;
			Check(bound.Sample(first, rest, false).LeftX == 0f && rest[5] == 32767, "rest: a stick a little off its middle and a trigger at its far end rest where they are");
		}
		// astra-m4: Select stays Select unless an action was taught to it; as pause it is the menus' Start
		{
			var bound = new ControllerProfile { Bindings = new ControlBinding[ControllerProfile.Count] };
			var read = new GamepadSample { Connected = true, Buttons = GamepadButtons.Back | GamepadButtons.LeftShoulder, LeftX = 0.5f };
			PadPhysical own = bound.Own(read, ControllerProfile.XInputBack);
			Check(own.Known && own.Buttons == read.Buttons && own.LeftX == 0.5f, "own buttons: the whole read is kept beside the mapping, Select too");
			bound.Bindings[ControllerProfile.Grab] = new ControlBinding(ControlKind.Button, ControllerProfile.XInputBack, 0);
			Check(bound.Own(read, ControllerProfile.XInputBack).Buttons == GamepadButtons.LeftShoulder, "own buttons: Select taught to grab is no longer Select");
			bound.Bindings[ControllerProfile.Grab] = default;
			bound.Bindings[ControllerProfile.Pause] = new ControlBinding(ControlKind.Button, ControllerProfile.XInputBack, 0);
			Check(bound.Own(read, ControllerProfile.XInputBack).Buttons == (GamepadButtons.Start | GamepadButtons.LeftShoulder), "own buttons: Select taught to pause is Start");
			Check(bound.Own(read, -1).Buttons == read.Buttons, "own buttons: where Select is unknown nothing changes");
			var used = new GamepadSample { Connected = true, ActionMapped = true, Physical = PadPhysical.Of(read) };
			Check(PadDeviceTracker.UsedSample(used) && !PadDeviceTracker.UsedSample(new GamepadSample { Connected = true, ActionMapped = true }),
				"own buttons: a button no action uses counts as using the controller (the Start links it to its player)");
		}
		// a trigger that read 0 when the wizard began and rests at -32768 once it was touched (some drivers do that)
		var raw = new ControllerRawInput();
		var w = new ControllerMappingWizard(raw);
		void Idle() { for (int i = 0; i < 20; i++) w.Observe(raw); }
		void Button(int b) { Idle(); raw.Buttons[b] = true; w.Observe(raw); raw.Buttons[b] = false; w.Observe(raw); }
		void Stick(int axis, short value) { Idle(); raw.Axes[axis] = value; w.Observe(raw); raw.Axes[axis] = 0; w.Observe(raw); }
		for (int b = 0; b < 4; b++)
			Button(b);
		Idle();
		raw.Axes[4] = 32767;
		w.Observe(raw);
		for (int value = 20000; value >= -32768; value -= 13192)   // let go: the travel crosses the old centre in a frame or two
		{
			raw.Axes[4] = (short)value;
			w.Observe(raw);
		}
		raw.Axes[4] = -32768;
		Idle();
		Check(w.Step == ControllerProfile.Pause && !w.Release, "wizard: a trigger resting at its other end does not teach the next action by itself");
		Button(4);
		Check(w.Step == ControllerProfile.MoveX, "wizard: the pause button is taken beside the resting trigger");
		Stick(0, 32767);
		Check(w.Step == ControllerProfile.MoveY && w.Profile.Bindings[ControllerProfile.MoveX] == new ControlBinding(ControlKind.Axis, 0, 1),
			"wizard: the stick is taken although the resting trigger is farther from its first value");
		Stick(1, -30000);
		Stick(2, 30000);
		Stick(3, -30000);
		Idle();
		Check(w.Step == ControllerProfile.Up && !w.Release, "wizard: the D-pad step waits for the player, not for the resting trigger");
		foreach (byte direction in new byte[] { 1, 4, 8, 2 })
		{
			Idle();
			raw.Hats[0] = direction;
			w.Observe(raw);
			raw.Hats[0] = 0;
			w.Observe(raw);
		}
		Check(w.Step == ControllerProfile.OtherShield, "wizard: the four D-pad directions are taken");
		Idle();
		raw.Buttons[6] = true;
		w.Observe(raw);
		string prompt = null;
		try { prompt = w.Prompt; }
		catch (IndexOutOfRangeException) { }
		Check(w.Release && !w.Complete && prompt != null, "wizard: the prompt of the last release does not run past the list");
		raw.Buttons[6] = false;
		w.Observe(raw);
		Check(w.Complete && w.Profile.Valid, "wizard: the mapping with the resting trigger completes");

		// a held control that already has an action is passed over, and one axis may still serve two actions in opposite directions
		raw = new ControllerRawInput();
		w = new ControllerMappingWizard(raw);
		raw.Buttons[0] = true;
		w.Observe(raw);
		raw.Buttons[0] = false;
		w.Observe(raw);
		raw.Buttons[0] = raw.Buttons[1] = true;
		w.Observe(raw);
		Check(w.Step == 2 && w.Profile.Bindings[ControllerProfile.Special] == new ControlBinding(ControlKind.Button, 1, 0),
			"wizard: a control that already has an action does not hide the one pressed with it");
		raw.Buttons[0] = raw.Buttons[1] = false;
		w.Observe(raw);
		Button(2);
		Button(3);
		Stick(5, 32767);   // the shield on one half of a shared trigger axis
		Button(4);
		Stick(0, 30000);
		Stick(1, 30000);
		Stick(2, 30000);
		Stick(3, 30000);
		Stick(6, 32767);
		Stick(6, -32768);
		Check(w.Step == ControllerProfile.Left && w.Profile.Bindings[ControllerProfile.Down] == new ControlBinding(ControlKind.Axis, 6, -1),
			"wizard: a D-pad on one axis teaches up and down");
		w.Skip();
		w.Skip();
		Stick(5, -32768);
		Check(w.Complete && w.Profile.Bindings[ControllerProfile.OtherShield] == new ControlBinding(ControlKind.Axis, 5, -1),
			"wizard: the two halves of a shared trigger axis are two shields");

		// with a saved XInput mapping the model key of each pad is asked on every read: made once
		ControllerSetupDevice.XInputModel(0x045E, 0x028E);
		long before = GC.GetAllocatedBytesForCurrentThread();
		string model = null;
		for (int i = 0; i < 1000; i++)
			model = ControllerSetupDevice.XInputModel(0x045E, 0x028E);
		long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		Check(model == "xinput:045e:028e" && bytes == 0, "profiles: asking an XInput model again allocates nothing");

		using var inventory = new SdlControllerInventory();
		bool safe = true;
		foreach (int index in new[] { -1, PadDeviceTracker.PrimaryPads, PadDeviceTracker.Slots })
		{
			try { safe &= inventory.GuidAt(index) == null && inventory.HasStickAt(index) == null && !inventory.IsDirect(index); }
			catch (IndexOutOfRangeException) { safe = false; }
		}
		Check(safe, "inventory: an index outside its four positions has no direct controller");
	}

	// ------------------------------------------------------------------ fakes

	sealed class View : IPadDeviceView
	{
		public readonly long[] Device = new long[4];
		public readonly PadIdentity[] Ident = new PadIdentity[4];
		public long DeviceAt(int i) => (uint)i < 4 ? Device[i] : 0;
		public PadIdentity IdentityAt(int i) => (uint)i < 4 && Device[i] != 0 ? Ident[i] : PadIdentity.Unknown();
		public int Mask { get { int m = 0; for (int i = 0; i < 4; i++) if (Device[i] != 0) m |= 1 << i; return m; } }
		public View Put(int i, long d, PadIdentity id) { Device[i] = d; Ident[i] = id; return this; }
	}

	static readonly PadIdentity Xbox = PadIdentity.FromXInput(0x045E, 0x0B12, 0, 0, null);
	static readonly PadIdentity DualSense = PadIdentity.FromFnaGuid("4c05e60c");
	static readonly PadIdentity SwitchPro = PadIdentity.FromFnaGuid("7e050920");
	static readonly PadIdentity GameCube = PadIdentity.FromFnaGuid("7e053703");
	static readonly PadIdentity SteamUnknown = PadIdentity.FromXInput(PadIdentity.SteamVendor, PadIdentity.SteamVirtualProduct, 3, 0, null);
	static readonly PadIdentity SteamOfXbox = PadIdentity.FromXInput(PadIdentity.SteamVendor, PadIdentity.SteamVirtualProduct, 2, 0,
		new Dictionary<int, SteamPadInfo> { [2] = new SteamPadInfo("Xbox", "xboxone", 0x045E, 0x0B12, 77) });
	static readonly PadIdentity SteamOfXbox2 = PadIdentity.FromXInput(PadIdentity.SteamVendor, PadIdentity.SteamVirtualProduct, 5, 0,
		new Dictionary<int, SteamPadInfo> { [5] = new SteamPadInfo("Xbox", "xboxone", 0x045E, 0x0B12, 78) });
	static readonly PadIdentity SteamOfDualSense = PadIdentity.FromXInput(PadIdentity.SteamVendor, PadIdentity.SteamVirtualProduct, 1, 0,
		new Dictionary<int, SteamPadInfo> { [1] = new SteamPadInfo("DualSense", "ps5", 0x054C, 0x0CE6, 55) });

	static int Bits(params int[] idx) { int m = 0; foreach (int i in idx) m |= 1 << i; return m; }

	// ------------------------------------------------------------------ what a card says

	static void Kinds()
	{
		ControllerKind k = ControllerKinds.Of(Xbox);
		Check(k.Family == ControllerFamily.Xbox && k.Name == "Xbox Series Controller" && !k.ViaSteam, "kinds: Xbox Series pad (045E:0B12)");
		k = ControllerKinds.Of(DualSense);
		Check(k.Family == ControllerFamily.PlayStation && k.Name == "DualSense", "kinds: DualSense through SDL");
		k = ControllerKinds.Of(SwitchPro);
		Check(k.Family == ControllerFamily.Switch && k.Name == "Switch Pro Controller", "kinds: Switch Pro Controller");
		k = ControllerKinds.Of(GameCube);
		Check(k.Family == ControllerFamily.GameCube && k.Name == "GameCube Controller", "kinds: Nintendo's GameCube adapter (057E:0337)");
		k = ControllerKinds.Of(PadIdentity.FromFnaGuid("79004418"));
		Check(k.Family == ControllerFamily.GameCube, "kinds: Mayflash's GameCube adapter (0079:1844) is a GameCube controller");
		k = ControllerKinds.Of(PadIdentity.FromFnaGuid("c82d0631"));
		Check(k.Family == ControllerFamily.Generic && k.Name == "8BitDo Controller", "kinds: an 8BitDo pad is generic with its maker's name");
		k = ControllerKinds.Of(SteamOfDualSense);
		Check(k.Family == ControllerFamily.PlayStation && k.ViaSteam && k.Label == "DualSense (Steam)", "kinds: Steam's virtual pad of a DualSense says so");
		k = ControllerKinds.Of(PadIdentity.FromXInput(PadIdentity.SteamVendor, PadIdentity.SteamVirtualProduct, 4, 0,
			new Dictionary<int, SteamPadInfo> { [4] = new SteamPadInfo("x", "ps5", 0, 0, 0) }));
		Check(k.Family == ControllerFamily.Generic && k.ViaSteam, "kinds: a Steam slot without ids is not trusted for the model");
		Check(ControllerKinds.FromSteamType("switchpro").Family == ControllerFamily.Switch && ControllerKinds.FromSteamType("ps4").Name == "DualShock 4",
			"kinds: Steam's types name the model when the ids are missing");
		k = ControllerKinds.Of(SteamUnknown);
		Check(k.Family == ControllerFamily.Generic && k.Name == "Steam Input Controller" && k.ViaSteam, "kinds: Steam's virtual pad of an unknown controller");
		Check(ControllerKinds.Of(PadIdentity.Unknown(PadOrigin.XInput)).Family == ControllerFamily.Xbox, "kinds: XInput without ids is an Xbox-like pad");
		Check(ControllerKinds.Of(PadIdentity.Unknown(PadOrigin.Fna)).Family == ControllerFamily.Generic, "kinds: SDL without ids is a generic controller");
		Check(ControllerKinds.Keyboard.Family == ControllerFamily.Keyboard, "kinds: the keyboard has its own picture");
	}

	// ------------------------------------------------------------------ slots: P1's default, the order, removing, waiting slots

	static void JoinRules()
	{
		var v = new View().Put(0, 11, Xbox).Put(1, 12, DualSense).Put(2, 13, SwitchPro).Put(3, 14, GameCube);
		var s = new ControllerSlots();
		s.Update(v, v.Mask, p1Index: 1);
		Check(s.DeviceOf(0) == 12 && s.P1Auto && !s.Explicit, "P1 default: the controller the game gives port 0 (index 1 here), not the lowest one; not a choice yet");
		Check(s.DeviceOf(1) == 0 && s.DeviceOf(2) == 0 && s.DeviceOf(3) == 0, "P1 default: nobody else is placed by default");
		Check(s.TryJoin(3, v) == ControllerSlots.JoinResult.Joined && s.SlotOf(14) == 1, "join: the first controller to ask takes P2 (the lowest free slot), whatever its index");
		Check(s.Explicit && !s.P1Auto, "join: the player's first change puts the slots in charge, P1 included");
		Check(s.TryJoin(0, v) == ControllerSlots.JoinResult.Joined && s.SlotOf(11) == 2, "join: the next takes P3");
		Check(s.TryJoin(3, v) == ControllerSlots.JoinResult.AlreadyIn && s.SlotOf(14) == 1, "join: a player's controller asking again changes nothing");
		Check(s.TryJoin(2, v) == ControllerSlots.JoinResult.Joined && s.SlotOf(13) == 3, "join: and P4");
		Check(s.TryJoin(1, v) == ControllerSlots.JoinResult.AlreadyIn, "join: P1's controller is in already");
		Check(s.Remove(2) && s.DeviceOf(2) == 0 && s.SlotOf(11) < 0, "remove: P3 leaves");
		Check(s.TryJoin(0, v) == ControllerSlots.JoinResult.Joined && s.SlotOf(11) == 2, "join: a freed slot is the lowest free one again (no player is renumbered)");
		Check(s.SlotOf(14) == 1 && s.SlotOf(13) == 3, "remove/join: the other players keep their slots");

		// P1 removes itself: the slot is free, P1 keeps the keyboard and nothing reseeds it
		Check(s.Remove(0) && s.DeviceOf(0) == 0 && !s.P1Auto, "remove P1: P1's slot is free");
		s.Update(v, v.Mask, p1Index: 1);
		Check(s.DeviceOf(0) == 0, "remove P1: the next frames do not put the controller back by themselves");
		Check(s.TryJoin(1, v) == ControllerSlots.JoinResult.Joined && s.SlotOf(12) == 0, "remove P1: the next controller to ask takes P1 (lowest free)");
		// P1 removed before any other change: the same (the removal is the player's choice)
		var r0 = new ControllerSlots();
		var rv = new View().Put(0, 51, Xbox).Put(1, 52, DualSense);
		r0.Update(rv, rv.Mask, 0);
		Check(r0.Remove(0), "remove P1 first: removed");
		r0.Update(rv, rv.Mask, 0);
		r0.Update(rv, rv.Mask, 1);
		Check(r0.DeviceOf(0) == 0, "remove P1 first: P1 is not refilled by the game's controller");

		// Sol S3: once the slots are explicit P1 keeps ITS device: unplugged, its slot waits; another free controller does not take it
		var k = new ControllerSlots();
		var kv = new View().Put(0, 61, Xbox).Put(1, 62, DualSense).Put(2, 63, SwitchPro);
		k.Update(kv, kv.Mask, 0);
		k.TryJoin(1, kv);   // P2 joins: explicit
		kv.Device[0] = 0;   // P1's Xbox unplugged; the Switch Pro is free and connected
		for (int i = 0; i < 30; i++)
			k.Update(kv, kv.Mask, p1Index: 2);
		Check(k.DeviceOf(0) == 61 && k.StateOf(0, kv) == ControllerSlots.SlotState.Gone, "P1 kept: P1's slot waits for its own controller, the free Switch Pro does not take it");
		kv.Put(0, 64, Xbox);   // the Xbox plugged back: a new device
		k.Update(kv, kv.Mask, p1Index: 0);
		Check(k.DeviceOf(0) == 61 && k.SlotOf(64) < 0, "P1 kept: the controller plugged back is not given P1 by itself either");
		Check(k.TryJoin(2, kv) == ControllerSlots.JoinResult.Joined && k.SlotOf(63) == 0, "P1 kept: A on any free controller takes P1 back (the lowest free slot)");

		// fix-1225-h: nobody changed anything yet and P1's pad drops for a moment with a second one on the table: the second may cover for it, and
		// P1 has its own again as soon as it is back (a new device number)
		foreach (PadIdentity other in new[] { DualSense, Xbox })   // the second pad of another model, and of the very same one
		{
			var h = new ControllerSlots();
			var hv = new View().Put(0, 71, Xbox).Put(1, 72, other);
			h.Update(hv, hv.Mask, 0);
			hv.Device[0] = 0;
			for (int i = 0; i < 30; i++)
				h.Update(hv, hv.Mask, p1Index: 1);
			hv.Put(0, 74, Xbox);
			h.Update(hv, hv.Mask, p1Index: 1);
			Check(h.DeviceOf(0) == 74 && h.P1Auto && !h.Explicit, "P1 blip: P1's pad comes back and P1 has it again");
			// the second pad blips while P1's is away: its return is not P1's
			hv.Device[0] = 0;
			h.Update(hv, hv.Mask, 1);
			hv.Device[1] = 0;
			h.Update(hv, hv.Mask, -1);
			hv.Put(1, 75, other);
			h.Update(hv, hv.Mask, 1);
			hv.Put(0, 76, Xbox);
			h.Update(hv, hv.Mask, 1);
			Check(h.DeviceOf(0) == 76, "P1 blip: nor does the second pad's own blip make it P1's for good");
			// gone and back between two steps
			hv.Put(0, 77, Xbox);
			h.Update(hv, hv.Mask, p1Index: 1);
			Check(h.DeviceOf(0) == 77, "P1 blip: gone and back between two steps");
		}
		// no identity (every change of the list renumbers everybody): only the old index says it is P1's
		{
			var none = PadIdentity.Unknown(PadOrigin.XInput);
			var h = new ControllerSlots();
			var hv = new View().Put(0, 71, none).Put(1, 72, none);
			h.Update(hv, hv.Mask, 0);
			hv.Device[0] = 0;
			hv.Put(1, 73, none);
			h.Update(hv, hv.Mask, 1);
			hv.Put(1, 74, none).Put(0, 75, none);
			h.Update(hv, hv.Mask, 1);
			Check(h.DeviceOf(0) == 75, "P1 blip, no identity: the pad back on P1's index is P1's, the renumbered second one is not");
		}
		// on purpose: P1's pad off and another model picked up stays; A on the Controllers screen keeps it for good
		{
			var h = new ControllerSlots();
			var hv = new View().Put(0, 71, Xbox);
			h.Update(hv, hv.Mask, 0);
			hv.Device[0] = 0;
			hv.Put(1, 72, DualSense);
			h.Update(hv, hv.Mask, -1);
			hv.Put(2, 73, SwitchPro);
			h.Update(hv, hv.Mask, -1);
			Check(h.DeviceOf(0) == 72, "P1 swap: P1 takes the pad picked up, and another model appearing does not move it");
			Check(h.TryJoin(2, hv) == ControllerSlots.JoinResult.Joined, "P1 swap: the second joins");
			hv.Put(0, 74, Xbox);
			h.Update(hv, hv.Mask, 0);
			Check(h.DeviceOf(0) == 72 && h.SlotOf(74) < 0, "P1 swap: after a choice on the Controllers screen nothing goes back by itself");
		}
		// pad 1 off at the start, pad 2 on: P1 takes pad 2 and keeps it when pad 1 is switched on
		{
			var h = new ControllerSlots();
			var hv = new View().Put(1, 82, Xbox);
			h.Update(hv, hv.Mask, -1);
			hv.Put(0, 83, Xbox);
			h.Update(hv, hv.Mask, 0);
			Check(h.DeviceOf(0) == 82, "P1 start: with pad 1 off P1 is pad 2, also after pad 1 is switched on");
			h.Reset();
			hv.Device[1] = 0;
			h.Update(hv, hv.Mask, 0);
			Check(h.DeviceOf(0) == 83, "P1 reset: a new session starts with nothing remembered");
		}

		// a controller that leaves keeps its slot waiting; a join fills the waiting slot first; outside the screen only waiting slots
		var w = new View().Put(0, 21, Xbox).Put(1, 22, DualSense);
		var g = new ControllerSlots();
		g.Update(w, w.Mask, 0);
		g.TryJoin(1, w);
		w.Device[1] = 0;   // P2's DualSense unplugged
		Check(g.StateOf(1, w) == ControllerSlots.SlotState.Gone && g.IndexOfSlot(1, w) < 0, "gone: P2's slot waits for its controller");
		w.Put(1, 23, DualSense);   // plugged back: a new device number (no continuity is assumed)
		g.Update(w, w.Mask, 0);
		Check(g.DeviceOf(1) == 22 && g.SlotOf(23) < 0, "gone: the controller plugged back is NOT given the slot by itself");
		Check(g.LowestFree(w, goneOnly: true) == 1 && g.LowestFree(w) == 1, "gone: the waiting slot is the lowest free one");
		Check(g.TryJoin(1, w, goneOnly: true) == ControllerSlots.JoinResult.Joined && g.SlotOf(23) == 1, "gone: LB + RB on it (outside the screen) takes the waiting slot back");
		var w3 = new View().Put(0, 21, Xbox).Put(1, 23, DualSense).Put(2, 24, SwitchPro);
		Check(g.TryJoin(1, w3, goneOnly: true) == ControllerSlots.JoinResult.AlreadyIn, "gone: a player's controller stays");
		Check(g.TryJoin(2, w3, goneOnly: true) == ControllerSlots.JoinResult.Full && g.SlotOf(24) < 0, "outside the screen: no waiting slot, no join into an empty one");

		// the select screen puts a controller somewhere (the shared-P1 split): the slots follow
		var m = new ControllerSlots();
		var mv = new View().Put(0, 31, Xbox).Put(1, 32, DualSense);
		m.Update(mv, mv.Mask, 0);
		m.Put(2, 31);
		Check(m.DeviceOf(2) == 31 && m.DeviceOf(0) == 0 && !m.P1Auto && !m.Explicit, "mirror: P1's controller given to P3 leaves P1 on the keyboard; not a Controllers-screen choice");
		m.Update(mv, mv.Mask, 0);
		Check(m.DeviceOf(0) == 0, "mirror: P1 is not refilled after the split");
	}

	// ------------------------------------------------------------------ Steam Input's copy: facts only (round 2)

	static void Twins()
	{
		View Pair() => new View().Put(0, 1, Xbox).Put(1, 2, SteamOfXbox);
		Check(ControllerSlots.ProvenTwin(Pair(), 0) == 1 && ControllerSlots.ProvenTwin(Pair(), 1) == 0,
			"twins: Steam's file names the model its virtual pad wraps and exactly one native pad is that model: one controller");
		Check(ControllerSlots.ProvenTwin(new View().Put(0, 1, Xbox).Put(1, 2, SteamUnknown), 1) < 0, "twins: a virtual pad whose model Steam's file does not name proves nothing");
		Check(ControllerSlots.ProvenTwin(new View().Put(0, 1, Xbox).Put(1, 2, SteamOfDualSense), 1) < 0, "twins: never two models");
		Check(ControllerSlots.ProvenTwin(new View().Put(0, 1, Xbox).Put(1, 2, Xbox).Put(2, 3, SteamOfXbox), 2) < 0, "twins: two native pads of the model: undecided");
		var two = new View().Put(0, 1, Xbox).Put(1, 2, SteamOfXbox).Put(2, 3, SteamOfXbox2);
		Check(ControllerSlots.ProvenTwin(two, 0) < 0 && ControllerSlots.ProvenTwin(two, 1) < 0, "twins: two virtual pads of the model: undecided");
		Check(ControllerSlots.ProvenTwin(new View().Put(0, 1, Xbox).Put(1, 2, Xbox), 1) < 0, "twins: two native pads are two controllers");

		// a proven copy never takes a second slot, whenever it asks
		{
			var v = Pair();
			var s = new ControllerSlots();
			s.Update(v, v.Mask, 0);
			Check(s.DeviceOf(0) == 1, "copy: P1 on the native Xbox");
			bool never = true;
			for (int i = 0; i < 50; i++)
			{
				s.Update(v, v.Mask, 0);
				never &= s.TryJoin(1, v) == ControllerSlots.JoinResult.Copy;
			}
			Check(never && s.SlotOf(2) < 0 && s.DeviceOf(1) == 0, "copy: Steam's proven copy of P1's controller never takes P2");
			Check(s.Events.Count == 1 && s.Events[0].Kind == ControllerSlots.EventKind.Copy && s.Events[0].Slot == 0, "copy: said, with the slot it copies");
		}
		// the copy in P1 and the controller's own entry asking
		{
			var v = Pair();
			var s = new ControllerSlots();
			s.Update(v, v.Mask, 1);   // the game gave port 0 the virtual pad
			Check(s.DeviceOf(0) == 2 && s.TryJoin(0, v) == ControllerSlots.JoinResult.Copy && s.SlotOf(1) < 0, "copy: the native entry of P1's controller is refused too");
		}
		// neither in a slot (P1 elsewhere): the first to ask joins, the other is its copy
		{
			var v = new View().Put(0, 9, DualSense).Put(1, 1, Xbox).Put(2, 2, SteamOfXbox);
			var s = new ControllerSlots();
			s.Update(v, v.Mask, 0);
			Check(s.TryJoin(1, v) == ControllerSlots.JoinResult.Joined && s.TryJoin(2, v) == ControllerSlots.JoinResult.Copy && s.SlotOf(1) == 1 && s.SlotOf(2) < 0,
				"copy: of a proven pair only one joins");
		}
		// P1's default skips a proven copy of a player and prefers native entries
		{
			var v = new View().Put(0, 2, SteamUnknown).Put(1, 1, Xbox);
			var s = new ControllerSlots();
			s.Update(v, v.Mask, -1);
			Check(s.DeviceOf(0) == 1, "P1 default: a native entry before Steam's virtual one");
		}
		// unprovable twins: both join like any controller; P1 removes the duplicate with its X
		{
			var v = new View().Put(0, 1, Xbox).Put(1, 2, SteamUnknown);
			var s = new ControllerSlots();
			s.Update(v, v.Mask, 0);
			Check(s.TryJoin(1, v) == ControllerSlots.JoinResult.Joined && s.SlotOf(2) == 1, "undecided: Steam's virtual pad of an unnamed controller joins like any controller");
			Check(s.Remove(1) && s.SlotOf(2) < 0 && s.SlotOf(1) == 0, "undecided: P1's X removes the duplicate, P1 stays");
		}
		// two real Xbox pads (no Steam): independent, each joins
		{
			var v = new View().Put(0, 1, Xbox).Put(1, 2, Xbox).Put(2, 3, Xbox);
			var s = new ControllerSlots();
			s.Update(v, v.Mask, 0);
			Check(s.TryJoin(1, v) == ControllerSlots.JoinResult.Joined && s.TryJoin(2, v) == ControllerSlots.JoinResult.Joined && s.SlotOf(2) == 1 && s.SlotOf(3) == 2,
				"independent: two Xbox pads of the same model asking together both join");
		}
	}

	// ------------------------------------------------------------------ the highlight

	static void Glow()
	{
		var g = new SlotGlow();
		Check(g.Level(1) == 0f && g.Scale(1) == 1f, "glow: at rest");
		Check(!SlotGlow.ShowsInput(new GamepadSample { Connected = true, LeftX = 0.2f, RightY = -0.25f, LeftTrigger = 0.1f }), "glow: drift and a resting trigger are not input");
		Check(SlotGlow.ShowsInput(new GamepadSample { Connected = true, LeftX = 0.31f }) && SlotGlow.ShowsInput(new GamepadSample { Connected = true, RightTrigger = 0.3f })
		      && SlotGlow.ShowsInput(new GamepadSample { Connected = true, Buttons = GamepadButtons.Y }), "glow: a stick, a trigger or a button is input");
		Check(!SlotGlow.ShowsInput(new GamepadSample { Connected = false, Buttons = GamepadButtons.A }), "glow: a disconnected controller shows nothing");
		g.Step(1, true);
		Check(g.Level(1) == 1f && Math.Abs(g.Scale(1) - (1f + SlotGlow.Grow)) < 1e-5f && g.Level(0) == 0f, "glow: the card of the controller in use lights up and grows, only that one");
		g.Step(1, true);
		Check(g.Level(1) == 1f, "glow: lit while the input lasts");
		g.Step(1, false);
		float first = g.Level(1);
		Check(first < 1f && first > 0f && g.Scale(1) < 1f + SlotGlow.Grow, "glow: the first frame without input it is already dimmer and smaller (no hold)");
		g.Step(1, false);
		float second = g.Level(1);
		Check(second < first, "glow: and keeps fading");
		for (int i = 1; i < SlotGlow.FadeFrames; i++)
			g.Step(1, false);
		Check(g.Level(1) == 0f && g.Scale(1) == 1f, "glow: off after at most three frames without input");
		for (int i = 0; i < 20; i++)
			g.Step(1, false);
		Check(g.Level(1) == 0f, "glow: and stays off");
	}

	// ------------------------------------------------------------------ the screen: joining, P1's hand and its X, B from P1 only

	sealed class Rig
	{
		public readonly View V = new View().Put(0, 11, Xbox).Put(1, 12, DualSense).Put(2, 13, SwitchPro).Put(3, 14, GameCube);
		public readonly ControllerSlots Slots = new();
		public readonly ControllersScreen S;
		public readonly PromptFamily[] Fam = { PromptFamily.Xbox, PromptFamily.PlayStation, PromptFamily.Switch, PromptFamily.GameCube };
		public bool MouseHand;
		long _frame;
		public Rig() { S = new ControllersScreen(Slots); }

		public void Step(GamepadSample[] pads = null, bool click = false, bool right = false, bool moved = false, float px = 0, float py = 0)
		{
			var input = new ControllersInput
			{
				Focus = true, Pads = new GamepadSample[4], MenuButtons = new PadButton[4], StickX = new int[4], StickY = new int[4],
				ConnectedMask = V.Mask, P1Index = 0, Frame = ++_frame, Click = click, RightClick = right, PointerMoved = moved, PointerX = px, PointerY = py,
				MouseHand = MouseHand,
			};
			for (int k = 0; k < 4; k++)
			{
				if (V.Device[k] == 0)
					continue;
				input.Pads[k] = pads != null && pads[k].Connected ? pads[k] : new GamepadSample { Connected = true };
				MeleePad m = GamepadMapping.ToMeleePad(input.Pads[k], MenuButtonMaps.ForMenus(ButtonMap.Default, Fam[k]));
				input.MenuButtons[k] = m.Buttons;
				input.StickX[k] = m.StickX;
				input.StickY[k] = m.StickY;
			}
			S.Step(input, V);
		}

		public void Press(int index, GamepadButtons b)
		{
			var pads = new GamepadSample[4];
			pads[index] = new GamepadSample { Connected = true, Buttons = b };
			Step(pads);
			Step();
		}

		public void HandOnX(int slot)
		{
			var (x, y) = ControllersLayout.XCentre(slot);
			S.HandX = x;
			S.HandY = y;
		}
	}

	/// <summary>astra-m2: two Xbox pads (21, 22) that Steam Input shows a second time (31, 32). One press takes one slot.</summary>
	static void Echo()
	{
		const GamepadButtons A = GamepadButtons.A;
		// indices: 0 and 1 the pads themselves, 2 and 3 Steam's copies of them
		static Rig Room(int p1 = -1)
		{
			var r = new Rig();
			r.V.Put(0, 21, Xbox).Put(1, 22, Xbox).Put(2, 31, SteamOfXbox).Put(3, 32, SteamOfXbox2);
			Array.Fill(r.Fam, PromptFamily.Xbox);
			r.Step();
			r.Slots.Remove(0);
			if (p1 >= 0)
				r.Slots.TryJoin(p1, r.V);
			Idle(r);
			return r;
		}
		static void Idle(Rig r) { for (int i = 0; i < 20; i++) r.Step(); }
		// the entries press on their own frame (late: bits that press a frame or more after the others) and let go
		static void Tap(Rig r, int now, int late = 0, int delay = 1)
		{
			for (int f = 0; f < delay + 3; f++)
			{
				var pads = new GamepadSample[4];
				for (int k = 0; k < 4; k++)
					if ((now & (1 << k)) != 0 && f < 3 || (late & (1 << k)) != 0 && f >= delay)
						pads[k] = new GamepadSample { Connected = true, Buttons = A };
				r.Step(pads);
			}
			Idle(r);
		}
		static int Taken(Rig r) => Enumerable.Range(0, ControllerSlots.Count).Count(s => r.Slots.DeviceOf(s) != 0);
		static bool In(Rig r, params long[] devices) => Taken(r) == devices.Length && devices.All(d => r.Slots.SlotOf(d) >= 0);

		var r = Room();
		Check(ControllerSlots.ProvenTwin(r.V, 0) < 0 && ControllerSlots.ProvenTwin(r.V, 2) < 0, "echo: with two pads of the model nothing proves which copy is whose");
		Tap(r, Bits(0, 2));
		Check(In(r, 21), "echo: one press on a pad shown twice takes one slot, the pad's own entry");
		Tap(r, Bits(0, 2));
		Check(In(r, 21), "echo: ... and its player's next presses take no other");
		Tap(r, Bits(1, 3));
		Check(In(r, 21, 22), "echo: the second pad's press takes the second slot, one");
		r = Room();
		Tap(r, Bits(2), Bits(0));
		Check(In(r, 21), "echo: Steam's entry a frame before the pad's own: one slot");
		r = Room();
		Tap(r, Bits(0), Bits(2), delay: 3);
		Check(In(r, 21), "echo: Steam's entry three frames after: one slot");
		r = Room();
		Tap(r, Bits(0, 1, 2, 3));
		Check(In(r, 21, 22), "echo: two people pressing in the same frame both join, once each");

		// P1 was given Steam's entry (XInput's list): his own pad's other entry never takes P2
		r = Room(p1: 2);
		Tap(r, Bits(0, 2));
		Tap(r, Bits(0), Bits(2), delay: 2);
		Tap(r, Bits(2), Bits(0), delay: 2);
		Check(In(r, 31), "echo: P1 on Steam's entry: his presses give his own pad no second slot, whichever arrives first");
		Tap(r, Bits(1, 3));
		Check(In(r, 31, 32), "echo: ... the second pad joins, once");
		r = Room(p1: 2);
		Tap(r, Bits(0, 1, 2, 3));
		Check(In(r, 31, 32), "echo: ... also while P1 presses in the same frame");

		// never refused for ever: a pad Steam does not wrap beside one it does, and one Windows shows only through Steam
		r = Room(p1: 2);
		Tap(r, Bits(1));
		Check(In(r, 31, 22), "echo: a pad that presses alone joins although Steam's entries of the model exist");
		r = Room(p1: 0);
		Tap(r, Bits(3));
		Check(In(r, 21, 32), "echo: ... and so does one that only presses through Steam");
		r = Room(p1: 0);
		Tap(r, Bits(0, 3));
		Check(In(r, 21), "echo: pressing together with P1 it may be P1's copy: not this time");
		Tap(r, Bits(3));
		Check(In(r, 21, 32), "echo: ... it joins when it presses again");
		// mashing A does not start the wait over
		r = Room(p1: 0);
		for (int f = 0; f < 12; f++)
		{
			var pads = new GamepadSample[4];
			if (f % 2 == 0)
				pads[3] = new GamepadSample { Connected = true, Buttons = A };
			r.Step(pads);
		}
		Check(In(r, 21, 32), "echo: tapping A quickly joins too");
		// other models join at once, as before
		r = new Rig();
		r.V.Put(1, 12, DualSense).Put(2, 31, SteamOfXbox).Put(3, 32, SteamOfXbox2);
		r.Step();
		r.Step();
		var one = new GamepadSample[4];
		one[1] = new GamepadSample { Connected = true, Buttons = A };
		r.Step(one);
		Check(r.Slots.SlotOf(12) == 1, "echo: a controller nothing repeats joins on the frame of its press");
	}

	static void Screen()
	{
		var r = new Rig();
		r.Step();
		Check(r.Slots.DeviceOf(0) == 11 && r.S.HandVisible && !r.S.Finished, "screen: P1 is in by default and has the hand");
		// a held A at the opening is not a join: a fresh screen with the DualSense's A already down
		var held = new Rig();
		var down = new GamepadSample[4];
		down[1] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		held.Step(down);
		held.Step(down);
		Check(held.Slots.SlotOf(12) < 0, "screen: an A held when the screen opens is not a join");

		r.Press(1, GamepadButtons.A);   // DualSense: cross (the bottom button) is its printed accept
		Check(r.Slots.SlotOf(12) == 1, "screen: A on the DualSense takes P2");
		r.Press(2, GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder);
		Check(r.Slots.SlotOf(13) == 2, "screen: LB + RB together on the Switch Pro takes P3");
		r.Press(3, GamepadButtons.LeftShoulder);
		Check(r.Slots.SlotOf(14) < 0, "screen: LB alone does not join");
		Check(ControllerSlots.HoldsPair(new GamepadSample { Connected = true, LeftTrigger = 0.9f, RightTrigger = 0.8f })
		      && !ControllerSlots.HoldsPair(new GamepadSample { Connected = true, LeftTrigger = 0.9f }),
			"screen: both triggers count as L + R (a GameCube controller has no LB), one does not");
		r.Press(3, GamepadButtons.A);   // GameCube: its A (the big one) is the bottom button
		Check(r.Slots.SlotOf(14) == 3, "screen: A on the GameCube controller takes P4");

		// A and LB + RB have their own edges: A held from the opening, then LB + RB joins; LB + RB held from the opening, then A joins
		var hist = new Rig();
		var start = new GamepadSample[4];
		start[1] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		start[2] = new GamepadSample { Connected = true, Buttons = GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder };
		hist.Step(start);
		hist.Step(start);
		var both = new GamepadSample[4];
		both[1] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A | GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder };
		both[2] = new GamepadSample { Connected = true, Buttons = GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder };
		hist.Step(both);
		Check(hist.Slots.SlotOf(12) == 1 && hist.Slots.SlotOf(13) < 0, "edges: LB + RB pressed while A is held joins; LB + RB still held from the opening does not");
		var press = new GamepadSample[4];
		press[2] = new GamepadSample { Connected = true, Buttons = GamepadButtons.B | GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder };   // the Switch Pro's printed A is its right button
		hist.Step(press);
		Check(hist.Slots.SlotOf(13) == 2, "edges: A pressed while LB + RB are held joins");

		// two real controllers asking in the same frame both join; a proven Steam copy asking with its controller does not
		var same = new Rig();
		same.V.Put(1, 21, Xbox).Put(2, 22, Xbox);
		same.Fam[1] = same.Fam[2] = PromptFamily.Xbox;
		same.Step();
		var together = new GamepadSample[4];
		together[1] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		together[2] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		same.Step(together);
		Check(same.Slots.SlotOf(21) == 1 && same.Slots.SlotOf(22) == 2, "same frame: two real Xbox pads pressing A together both join");
		var copy = new Rig();
		copy.V.Put(1, 31, SteamOfXbox2).Put(2, 32, SwitchPro).Put(3, 33, Xbox);
		copy.V.Put(0, 30, DualSense);
		copy.Fam[0] = PromptFamily.PlayStation;
		copy.Fam[1] = copy.Fam[3] = PromptFamily.Xbox;
		copy.Step();
		var pair = new GamepadSample[4];
		pair[1] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		pair[3] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		copy.Step(pair);
		Check(copy.Slots.SlotOf(33) == 1 && copy.Slots.SlotOf(31) < 0 && copy.S.Sounds.Contains(3),
			"same frame: the controller's own entry joins, its proven Steam copy (lower index) is refused with the error sound");
		Check(ControllersPainter.CopyOf(copy.S, copy.V, 1) == 1 && ControllersPainter.Waiting(copy.S, copy.V, 1), "copy: listed under the cards as P2's Steam copy");
		var sw = new Rig();
		sw.Step();
		sw.Press(2, GamepadButtons.A);   // the Switch Pro's BOTTOM button is its printed B: not a join
		Check(sw.Slots.SlotOf(13) < 0, "screen: the Switch Pro's printed B (bottom) does not join");
		sw.Press(2, GamepadButtons.B);   // its right button is its printed A
		Check(sw.Slots.SlotOf(13) == 1, "screen: the Switch Pro's printed A (right) joins");

		// B from P2-P4 does nothing at all; only P1's B goes back
		r.Press(1, GamepadButtons.B);   // DualSense circle
		Check(!r.S.Finished && r.Slots.SlotOf(12) == 1, "back: P2's B (circle) neither leaves the screen nor removes P2");
		r.Press(2, GamepadButtons.A);   // Switch Pro's printed B is the bottom button
		Check(!r.S.Finished && r.Slots.SlotOf(13) == 2, "back: P3's B neither leaves nor removes");
		r.Press(3, GamepadButtons.X);   // GameCube's B is the left button
		Check(!r.S.Finished && r.Slots.SlotOf(14) == 3, "back: P4's B neither leaves nor removes");

		// P1's hand: A on an X removes that player; P2's A on the same spot does nothing
		r.HandOnX(2);
		r.Step();
		Check(r.S.HoverX == 2, "hand: the fingertip on P3's X");
		r.Press(1, GamepadButtons.A);
		Check(r.Slots.SlotOf(13) == 2, "hand: P2's A does not press P1's hand");
		r.Press(0, GamepadButtons.A);
		Check(r.Slots.SlotOf(13) < 0 && r.Slots.DeviceOf(2) == 0 && r.Slots.SlotOf(14) == 3, "hand: P1's A on P3's X removes P3 only");
		r.S.HandX = 0f;
		r.S.HandY = 0f;
		r.Press(0, GamepadButtons.A);
		Check(r.Slots.SlotOf(12) == 1 && r.Slots.SlotOf(14) == 3, "hand: P1's A away from every X removes nobody");
		r.HandOnX(3);
		r.Step(click: true, moved: true, px: ControllersLayout.XCentre(3).X, py: ControllersLayout.XCentre(3).Y);
		r.Step();
		Check(r.Slots.SlotOf(14) < 0, "mouse: a click on P4's X removes P4");

		// P1's stick moves the hand; P2's stick does not
		r.S.HandX = 0f;
		r.S.HandY = 0f;
		var stick = new GamepadSample[4];
		stick[1] = new GamepadSample { Connected = true, LeftX = 1f };
		r.Step(stick);
		Check(r.S.HandX == 0f && r.S.HandY == 0f, "hand: another player's stick does not move P1's hand");
		stick = new GamepadSample[4];
		stick[0] = new GamepadSample { Connected = true, LeftX = 1f };
		r.Step(stick);
		Check(r.S.HandX > 0.5f && Math.Abs(r.S.HandY) < 0.01f, "hand: P1's stick moves it at the select screen's speed");

		// highlight: P2's controller in use lights P2's card only (slot 1's controller here sits on index 1); it goes out right after
		var tap = new GamepadSample[4];
		tap[1] = new GamepadSample { Connected = true, Buttons = GamepadButtons.Y };
		r.Step(tap);
		Check(r.S.Glow.Level(1) == 1f, "glow: lit while P2 holds a button");
		r.Step();
		Check(r.S.Glow.Level(1) < 1f, "glow: dimmer the first frame P2 lets go");
		r.Step();
		for (int i = 0; i < 30; i++)
			r.Step();
		var use = new GamepadSample[4];
		use[1] = new GamepadSample { Connected = true, Buttons = GamepadButtons.Y };
		r.Step(use);
		Check(r.S.Glow.Level(1) == 1f && r.S.Glow.Level(0) == 0f && r.S.Glow.Level(3) == 0f, "glow: only the card of the controller in use");
		var gc = new Rig();
		gc.Step();
		gc.Press(3, GamepadButtons.A);   // the GameCube controller (index 3) takes P2 (slot 1)
		for (int i = 0; i < 30; i++)
			gc.Step();
		var y = new GamepadSample[4];
		y[3] = new GamepadSample { Connected = true, Buttons = GamepadButtons.Y };
		gc.Step(y);
		Check(gc.Slots.SlotOf(14) == 1 && gc.S.Glow.Level(1) == 1f && gc.S.Glow.Level(3) == 0f, "glow: the card of the SLOT whose controller is in use (P2 on index 3), not the index's");

		// P1 removes itself with its own X: P1 keeps no controller; B on the pads does nothing; the next A takes P1
		r.HandOnX(0);
		r.Step();
		r.Press(0, GamepadButtons.A);
		Check(r.Slots.DeviceOf(0) == 0 && r.Slots.SlotOf(11) < 0, "hand: P1 removes itself with its own X");
		r.MouseHand = false;
		r.Step();
		Check(!r.S.HandVisible, "hand: without a P1 controller the hand shows only as the mouse's");
		r.MouseHand = true;
		r.Step();
		Check(r.S.HandVisible, "hand: ... once the mouse moved");
		r.MouseHand = false;
		r.Press(1, GamepadButtons.B);
		r.Press(0, GamepadButtons.B);
		Check(!r.S.Finished, "back: with P1's slot empty no controller goes back");
		r.Press(0, GamepadButtons.A);
		Check(r.Slots.SlotOf(11) == 0, "join: the Xbox pad's A takes P1 back (the lowest free slot)");
		r.Press(0, GamepadButtons.B);
		Check(r.S.Finished, "back: P1's B goes back");

		var mouse = new Rig();
		mouse.Step();
		mouse.Step(right: true);
		Check(mouse.S.Finished, "back: a right click (P1's mouse) goes back");
		var esc = new Rig();
		esc.Step();
		esc.S.Back();
		Check(esc.S.Finished && esc.S.Sounds.Contains(0), "back: Escape (P1's keyboard) goes back");
		var ps = new Rig();
		ps.V.Put(0, 11, DualSense);
		ps.Fam[0] = PromptFamily.PlayStation;
		ps.Step();
		ps.Press(0, GamepadButtons.B);
		Check(ps.S.Finished, "back: Circle on P1's PlayStation pad goes back");
	}

	// ------------------------------------------------------------------ the menus' mouse hand

	static void MouseHand()
	{
		var h = new MouseHandPolicy();
		long t = 1000;
		h.SetScreen(1);
		h.Step(100, 100, false, true, t);
		Check(!h.Visible, "mouse hand: hidden when a menu opens");
		h.Step(102, 101, false, true, t += 16);
		Check(!h.Visible, "mouse hand: a 2 px wobble is not a move");
		h.Step(110, 101, false, true, t += 16);
		Check(h.Visible && h.X == 110 && h.Y == 101, "mouse hand: shown once the mouse really moves, at the mouse");
		h.Step(110, 101, true, true, t += 16);
		Check(!h.Visible, "mouse hand: hidden as soon as a controller is used");
		h.Step(110, 101, false, true, t += 16);
		h.Step(110, 101, false, true, t += 16);
		Check(!h.Visible, "mouse hand: a click without a move does not show it (the host gives it no click at all)");
		h.Step(120, 108, false, true, t += 16);
		Check(h.Visible, "mouse hand: a move shows it again");
		h.Step(120, 108, false, true, t += MouseHandPolicy.IdleHideMs + 1);
		Check(!h.Visible, "mouse hand: hidden after resting");
		h.Step(140, 120, false, true, t += 16);
		Check(h.Visible, "mouse hand: shown again by a move");
		h.SetScreen(1);
		Check(h.Visible, "mouse hand: the same screen keeps it");
		h.SetScreen(2);
		Check(!h.Visible, "mouse hand: another screen or menu starts it over hidden");
		h.Step(141, 121, false, true, t += 16);
		h.Step(141, 121, false, true, t += 16);
		Check(!h.Visible, "mouse hand: ... and the first look there only records where the mouse is");
		h.Step(160, 140, false, true, t += 16);
		Check(h.Visible, "mouse hand: until the mouse moves there");
		h.Step(130, 101, false, false, t += 16);
		Check(!h.Visible, "mouse hand: never without the focus");
		h.Step(160, 140, false, true, t += 16);
		Check(!h.Visible, "mouse hand: the first look after the focus only records where the mouse is");

		var w = new PadUseWatch();
		var pads = new GamepadSample[4];
		pads[0] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		Check(!w.Step(pads), "pad use: the first look only records");
		Check(!w.Step(pads), "pad use: a held button is not use");
		pads[0].Buttons = GamepadButtons.A | GamepadButtons.B;
		Check(w.Step(pads), "pad use: a new press is");
		pads[0] = new GamepadSample { Connected = true, LeftX = 0.3f };
		Check(!w.Step(pads), "pad use: drift is not");
		pads[0].LeftX = 0.7f;
		Check(w.Step(pads) && !w.Step(pads), "pad use: a push past 60 % is, once");
	}

	// ------------------------------------------------------------------ nothing allocated per frame (round 2, Sol S6)

	sealed class QuietCanvas : ICssCanvas, IPromptIconCanvas, IControllerPictureCanvas
	{
		public int Calls, PictureCalls;
		public Action<string> RecordText;
		public Action<string, float, float> RecordImage;

		/// <summary>controller-pictures: the pictures this canvas has (null: none, every card draws the stand-in).</summary>
		public ControllerPictureCache<string> Pictures;
		public void Rect(float x, float y, float w, float h, CssColor c) => Calls++;
		public void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom) => Calls++;
		public void Circle(float cx, float cy, float r, CssColor c) => Calls++;
		public void Ring(float cx, float cy, float r, float thickness, CssColor c) => Calls++;
		public void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c) => Calls++;
		public void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline)
		{
			Calls++;
			RecordText?.Invoke(s);
		}
		public float TextWidth(string s, float sizePx) => s == null ? 0f : s.Length * sizePx * 0.5f;
		public bool Image(string key, float x, float y, float w, float h, CssColor tint) { Calls++; RecordImage?.Invoke(key, x, y); return key.Length > 0; }
		public void Clip(float x, float y, float w, float h) => Calls++;
		public void Unclip() => Calls++;
		public bool DrawIcon(PromptIcon icon, float x, float y, float height, int alpha) { Calls++; return true; }
		public bool PictureSize(ControllerFamily family, out int width, out int height)
		{
			bool ok = Pictures?.Get(family) != null;
			width = ok ? ControllerPictures.Width : 0;
			height = ok ? ControllerPictures.Height : 0;
			return ok;
		}
		public bool DrawPicture(ControllerFamily family, float x, float y, float scale, int alpha) { PictureCalls++; return true; }
	}

	static readonly string[] PictureNames = { "tex:generic", "tex:xbox", "tex:playstation", "tex:switch", "tex:gamecube", "tex:keyboard" };

	static void Allocations()
	{
		var v = new View().Put(0, 1, Xbox).Put(1, 2, SteamOfXbox).Put(2, 3, SwitchPro).Put(3, 4, GameCube);
		var slots = new ControllerSlots();
		var screen = new ControllersScreen(slots);
		var pads = new GamepadSample[4];
		var buttons = new PadButton[4];
		var sx = new int[4];
		var sy = new int[4];
		var kinds = new ControllerKind?[4];
		var padKinds = new ControllerKind?[4];
		for (int i = 0; i < 4; i++)
			padKinds[i] = ControllerKinds.Of(v.IdentityAt(i));
		var canvas = new QuietCanvas();
		var view = new CssView(0, 0, 1920, 1080);
		var input = new ControllersInput { Focus = true, Pads = pads, MenuButtons = buttons, StickX = sx, StickY = sy, ConnectedMask = v.Mask, P1Index = 0, MouseHand = true };
		long frame = 0;
		void Frame(bool stickAndButtons)
		{
			for (int i = 0; i < 4; i++)
			{
				pads[i] = new GamepadSample { Connected = true, Buttons = stickAndButtons && i == 3 ? GamepadButtons.Y : GamepadButtons.None, LeftX = stickAndButtons && i == 0 ? 0.8f : 0f };
				buttons[i] = stickAndButtons && i == 3 ? PadButton.Y : PadButton.None;
				sx[i] = stickAndButtons && i == 0 ? 64 : 0;
			}
			input.Frame = ++frame;
			screen.Step(input, v);
			for (int s = 0; s < 4; s++)
			{
				int k = slots.IndexOfSlot(s, v);
				kinds[s] = k >= 0 ? padKinds[k] : null;
			}
			ControllersPainter.Draw(canvas, screen, v, kinds, padKinds, view, 1920, 1080, PromptDevice.Pad, PromptFamily.Xbox);
		}
		// the GameCube controller joins, then warm up
		pads[3] = new GamepadSample { Connected = true };
		for (int i = 0; i < 3; i++)
			Frame(false);
		buttons[3] = PadButton.A;
		pads[3] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		input.Frame = ++frame;
		screen.Step(input, v);
		for (int i = 0; i < 60; i++)
			Frame((i & 4) != 0);
		Check(slots.SlotOf(4) == 1, "allocations: the rig has a player and a waiting Steam copy");
		long before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 600; i++)
			Frame((i & 4) != 0);
		long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		Check(bytes == 0, "allocations: ten seconds of the screen's steps and draws allocate nothing after warm-up (" + bytes + " bytes)");
		var hand = new MouseHandPolicy();
		var watch = new PadUseWatch();
		hand.Step(0, 0, false, true, 0);
		watch.Step(pads);
		before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 600; i++)
		{
			hand.SetScreen(i / 100);
			hand.Step(i, i, watch.Step(pads), true, i * 16);
		}
		bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		Check(bytes == 0, "allocations: the mouse hand's look allocates nothing (" + bytes + " bytes)");

		// controller-pictures: the same ten seconds with the pictures loaded (the cards draw them, the waiting strip too)
		canvas.Pictures = new ControllerPictureCache<string>(f => PictureNames[(int)f]);
		for (int i = 0; i < 30; i++)
			Frame((i & 4) != 0);
		int loads = canvas.Pictures.Loads;
		canvas.PictureCalls = 0;
		before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 600; i++)
			Frame((i & 4) != 0);
		bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		Check(bytes == 0, "allocations: ten seconds with the controller pictures allocate nothing (" + bytes + " bytes)");
		Check(canvas.PictureCalls >= 600 * 4 && loads >= 3 && loads <= ControllerPictures.Count && canvas.Pictures.Loads == loads,
			"load once: ten seconds of drawing the pictures load none again (" + loads + " loads, " + canvas.PictureCalls + " pictures drawn)");
	}

	// ------------------------------------------------------------------ the mode menu row

	// ------------------------------------------------------------------ controller-pictures: the shipped pictures, their whole scale, the stand-in

	/// <summary>Records the pictures drawn and counts the stand-in's shapes; <see cref="Loaded"/> says which families have a picture.</summary>
	sealed class PictureCanvas : ICssCanvas, IControllerPictureCanvas, ICssCropCanvas
	{
		public readonly HashSet<ControllerFamily> Loaded = new();
		public bool Refuse;   // a picture that is loaded but cannot be drawn (its texture went away)
		public int Shapes;
		public float FirstRectX = float.NaN;
		/// <summary>Where the panel pictures' visible pixels sit in their box; null: the canvas has no converted picture.</summary>
		public (float X, float Y, float W, float H)? Crop;
		public readonly List<(float X, float Y, float W)> Rects = new();
		public bool TryCrop(string key, out float x, out float y, out float w, out float h)
		{
			(x, y, w, h) = Crop ?? (0f, 0f, 1f, 1f);
			return Crop.HasValue;
		}
		public readonly List<(ControllerFamily Family, float X, float Y, float Scale, int Alpha)> Drawn = new();
		public void Reset() { Drawn.Clear(); Shapes = 0; FirstRectX = float.NaN; Rects.Clear(); }
		public void Rect(float x, float y, float w, float h, CssColor c) { if (float.IsNaN(FirstRectX)) FirstRectX = x; Shapes++; Rects.Add((x, y, w)); }
		public void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom) => Shapes++;
		public void Circle(float cx, float cy, float r, CssColor c) => Shapes++;
		public void Ring(float cx, float cy, float r, float thickness, CssColor c) => Shapes++;
		public void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c) => Shapes++;
		public void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline) { }
		public float TextWidth(string s, float sizePx) => s == null ? 0f : s.Length * sizePx * 0.5f;
		public bool Image(string key, float x, float y, float w, float h, CssColor tint) => false;
		public void Clip(float x, float y, float w, float h) { }
		public void Unclip() { }
		public bool PictureSize(ControllerFamily family, out int width, out int height)
		{
			bool ok = Loaded.Contains(family);
			width = ok ? 128 : 0;
			height = ok ? 88 : 0;
			return ok;
		}
		public bool DrawPicture(ControllerFamily family, float x, float y, float scale, int alpha)
		{
			if (Refuse)
				return false;
			Drawn.Add((family, x, y, scale, alpha));
			return true;
		}
	}

	static readonly ControllerFamily[] AllFamilies =
		{ ControllerFamily.Generic, ControllerFamily.Xbox, ControllerFamily.PlayStation, ControllerFamily.Switch, ControllerFamily.GameCube, ControllerFamily.Keyboard };

	static void Pictures()
	{
		// which picture each family draws (the files the mod ships: Assets/UI/Controllers/<name>.png)
		string[] expect = { "generic", "xbox", "playstation", "switch", "gamecube", "keyboard" };
		Check(ControllerPictures.Count == 6, "pictures: one picture per family");
		for (int i = 0; i < AllFamilies.Length; i++)
			Check(ControllerPictures.Name(AllFamilies[i]) == expect[i] && ControllerPictures.AssetPath(AllFamilies[i]) == "MeleeTerraria/Assets/UI/Controllers/" + expect[i],
				"pictures: " + AllFamilies[i] + " draws " + expect[i] + ".png");
		Check(ControllerPictures.Name((ControllerFamily)42) == "generic" && ControllerPictures.AssetPath((ControllerFamily)42).EndsWith("/generic"),
			"pictures: a family the mod does not know draws the generic picture");

		var c = new PictureCanvas();
		foreach (ControllerFamily f in AllFamilies)
			c.Loaded.Add(f);
		foreach (ControllerFamily f in AllFamilies)
		{
			c.Reset();
			ControllerArt.Draw(c, f, 500.3f, 300.6f, 296f, 206f, 200);
			Check(c.Drawn.Count == 1 && c.Drawn[0].Family == f && c.Shapes == 0, "pictures: " + f + " draws its own picture, not the stand-in");
			Check(c.Drawn.Count == 1 && c.Drawn[0].Scale == 2f && c.Drawn[0].X == 372f && c.Drawn[0].Y == 213f && c.Drawn[0].Alpha == 200,
				"pictures: " + f + " at 2x in a 296 x 206 box, centred on whole pixels, with the card's alpha");
		}

		// the stand-in: a picture that did not load, a picture that cannot be drawn, a canvas without pictures (the headless hosts)
		c.Loaded.Remove(ControllerFamily.Switch);
		c.Reset();
		ControllerArt.Draw(c, ControllerFamily.Switch, 500f, 300f, 296f, 206f);
		Check(c.Drawn.Count == 0 && c.Shapes > 10, "fallback: a picture that did not load draws the stand-in shapes");
		c.Refuse = true;
		c.Reset();
		ControllerArt.Draw(c, ControllerFamily.Xbox, 500f, 300f, 296f, 206f);
		Check(c.Drawn.Count == 0 && c.Shapes > 10, "fallback: a picture the canvas cannot draw (its texture went away) draws the stand-in");
		c.Refuse = false;
		var quiet = new QuietCanvas();
		ControllerArt.Draw(quiet, ControllerFamily.GameCube, 500f, 300f, 296f, 206f);
		Check(quiet.PictureCalls == 0 && quiet.Calls > 10, "fallback: a canvas with no picture loaded draws the stand-in");
		// the stand-in keeps its old sizes: the box's width times the card's growth, the keyboard at 0.8 of it
		c.Loaded.Clear();
		c.Reset();
		ControllerArt.Draw(c, ControllerFamily.Keyboard, 500f, 300f, 100f, 70f, 200, 1.07f);
		Check(c.Shapes == 26 && Math.Abs(c.FirstRectX - (500f - 100f * 1.07f * 0.8f * 0.4f)) < 0.01f, "fallback: the keyboard's stand-in is as wide as before (0.8 of the grown box)");
		c.Reset();
		ControllerArt.DrawShapes(c, ControllerFamily.Generic, 500f, 300f, 107f);
		int grownShapes = c.Shapes;
		float grownX = c.FirstRectX;
		c.Reset();
		ControllerArt.Draw(c, ControllerFamily.Generic, 500f, 300f, 100f, 70f, 255, 1.07f);
		Check(c.Shapes == grownShapes && c.Shapes > 10 && Math.Abs(c.FirstRectX - grownX) < 0.01f, "fallback: a lit card's stand-in grows with it");
		foreach (ControllerFamily f in AllFamilies)
			c.Loaded.Add(f);

		// the whole-scale fit
		Check(ControllerPictures.FitScale(128, 88, 296f, 206f) == 2f, "fit: a 1080p card's box (296 x 206) takes 2x");
		Check(ControllerPictures.FitScale(128, 88, 256f, 176f) == 2f, "fit: exactly 2x fits");
		Check(ControllerPictures.FitScale(128, 88, 255.5f, 176f) == 1f && ControllerPictures.FitScale(128, 88, 256f, 175.5f) == 1f,
			"fit: half a pixel short of 2x (width or height) is 1x, never 1.99x");
		Check(ControllerPictures.FitScale(128, 88, 394f, 275f) == 3f && ControllerPictures.FitScale(128, 88, 592f, 413f) == 4f, "fit: 1440p 3x, 2160p 4x");
		Check(ControllerPictures.FitScale(128, 88, 2000f, 180f) == 2f && ControllerPictures.FitScale(128, 88, 300f, 2000f) == 2f, "fit: the height limits as much as the width");
		Check(ControllerPictures.FitScale(128, 88, 64f, 88f) == 0.5f, "fit: a box smaller than the picture shrinks it to fit (it never spills over the words)");
		Check(ControllerPictures.FitScale(0, 88, 300f, 300f) == 0f && ControllerPictures.FitScale(128, 88, 0f, 100f) == 0f && ControllerPictures.FitScale(128, 88, float.NaN, 100f) == 0f,
			"fit: nothing to draw");
		var (tx, ty) = ControllerPictures.TopLeft(100.3f, 50.6f, 128, 88, 2f);
		Check(tx == -28f && ty == -37f, "fit: the picture is centred on whole pixels");
		c.Reset();
		ControllerArt.Draw(c, ControllerFamily.Xbox, 50f, 50f, 0f, 0f);
		Check(c.Drawn.Count == 0 && c.Shapes > 10, "fit: an empty box draws the stand-in, never a zero-sized picture");

		// the screen at four window sizes: every picture whole-scaled (the strip's only under 1080p), inside its box, on whole pixels
		var v = new View().Put(0, 1, Xbox).Put(1, 2, SteamOfXbox).Put(2, 3, SwitchPro).Put(3, 4, GameCube);
		var slots = new ControllerSlots();
		var screen = new ControllersScreen(slots);
		var pads = new GamepadSample[4];
		var buttons = new PadButton[4];
		var input = new ControllersInput { Focus = true, Pads = pads, MenuButtons = buttons, StickX = new int[4], StickY = new int[4], ConnectedMask = v.Mask, P1Index = 0 };
		var padKinds = new ControllerKind?[4];
		for (int i = 0; i < 4; i++)
		{
			padKinds[i] = ControllerKinds.Of(v.IdentityAt(i));
			pads[i] = new GamepadSample { Connected = true };
		}
		long frame = 0;
		void Step()
		{
			input.Frame = ++frame;
			screen.Step(input, v);
		}
		Step();
		Step();
		buttons[3] = PadButton.A;   // the GameCube controller joins P2
		pads[3] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		Step();
		buttons[3] = PadButton.None;
		pads[3] = new GamepadSample { Connected = true };
		for (int i = 0; i < 10; i++)
			Step();
		ControllerKind?[] Kinds()
		{
			var k = new ControllerKind?[4];
			for (int s = 0; s < 4; s++)
			{
				int i = slots.IndexOfSlot(s, v);
				k[s] = i >= 0 ? padKinds[i] : null;
			}
			return k;
		}
		Check(slots.SlotOf(1) == 0 && slots.SlotOf(4) == 1, "screen pictures: the rig has P1 (Xbox) and P2 (GameCube), two controllers waiting");
		foreach (var (w, h, card, strip) in new[] { (1280, 720, 1f, 0f), (1920, 1080, 2f, 1f), (2560, 1440, 3f, 1f), (3840, 2160, 4f, 2f) })
		{
			c.Reset();
			var view = new CssView(0, 0, w, h);
			ControllersPainter.Draw(c, screen, v, Kinds(), padKinds, view, w, h, PromptDevice.Pad, PromptFamily.Xbox);
			float unit = h / (2f * ControllersLayout.HalfHeight);
			bool ok = c.Drawn.Count == 4 && c.Drawn[0].Family == ControllerFamily.Xbox && c.Drawn[1].Family == ControllerFamily.GameCube
			          && c.Drawn[0].Scale == card && c.Drawn[1].Scale == card
			          && (strip > 0f ? c.Drawn[2].Scale == strip && c.Drawn[3].Scale == strip : c.Drawn[2].Scale < 1f && c.Drawn[3].Scale < 1f);
			for (int i = 0; ok && i < c.Drawn.Count; i++)
			{
				bool onCard = i < 2;
				float bw = unit * (onCard ? ControllersLayout.PictureW : ControllersLayout.WaitingPictureW);
				float bh = unit * (onCard ? ControllersLayout.PictureH : ControllersLayout.WaitingPictureH);
				ok &= 128f * c.Drawn[i].Scale <= bw + 0.01f && 88f * c.Drawn[i].Scale <= bh + 0.01f
				      && c.Drawn[i].X == MathF.Round(c.Drawn[i].X) && c.Drawn[i].Y == MathF.Round(c.Drawn[i].Y);
			}
			Check(ok, $"screen pictures at {w} x {h}: the cards' {card}x, the waiting ones' {(strip > 0f ? strip + "x" : "below 1x")}, inside their boxes, on whole pixels");
		}
		// a lit card grows; its picture keeps the scale of the card's own size (1600 x 900: 1x, while the grown box would take 2x)
		pads[0] = new GamepadSample { Connected = true, LeftX = 0.9f };
		Step();
		c.Reset();
		ControllersPainter.Draw(c, screen, v, Kinds(), padKinds, new CssView(0, 0, 1600, 900), 1600, 900, PromptDevice.Pad, PromptFamily.Xbox);
		float u900 = 900f / (2f * ControllersLayout.HalfHeight);
		float lit = screen.Glow.Scale(0);
		Check(lit > 1.05f && ControllerPictures.FitScale(128, 88, u900 * ControllersLayout.PictureW * lit, u900 * ControllersLayout.PictureH * lit) == 2f
		      && c.Drawn.Count == 4 && c.Drawn[0].Scale == 1f && c.Drawn[1].Scale == 1f, "glow: a lit card's picture keeps its whole scale (no jump to 2x while a stick is held)");
		pads[0] = new GamepadSample { Connected = true };
		for (int i = 0; i < 5; i++)
			Step();

		// the P1-P4 badge and the glow sit on the panel picture's own rectangle, asked from the converted layout (never a number written here)
		List<(float X, float Y, float W)> Badges((float, float, float, float)? crop)
		{
			c.Crop = crop;
			c.Reset();
			ControllersPainter.Draw(c, screen, v, Kinds(), padKinds, new CssView(0, 0, 1600, 900), 1600, 900, PromptDevice.Pad, PromptFamily.Xbox);
			return c.Rects.FindAll(r => Math.Abs(r.W - u900 * 2.7f) < 0.01f);
		}
		var plain = Badges(null);
		var inset = Badges((0.25f, 0.1f, 0.5f, 0.8f));
		c.Crop = null;
		float cardW = u900 * ControllersLayout.CardW, cardH = u900 * ControllersLayout.CardH;
		Check(plain.Count == 4 && inset.Count == 4 && Math.Abs(inset[0].X - plain[0].X - 0.25f * cardW) < 0.01f && Math.Abs(inset[0].Y - plain[0].Y - 0.1f * cardH) < 0.01f,
		      "panel crop: the badge follows the picture's visible rectangle from the layout; without one it sits in the card's own box");

		// P1 without a controller: the keyboard and mouse picture, a little faded
		Check(slots.Remove(0), "screen pictures: P1 removes itself");
		Step();
		c.Reset();
		ControllersPainter.Draw(c, screen, v, Kinds(), padKinds, new CssView(0, 0, 1920, 1080), 1920, 1080, PromptDevice.Keyboard, PromptFamily.Xbox);
		Check(c.Drawn.Count >= 1 && c.Drawn[0].Family == ControllerFamily.Keyboard && c.Drawn[0].Alpha == 200 && c.Drawn[0].Scale == 2f,
			"screen pictures: P1's empty card shows the keyboard and mouse picture");

		// each picture loaded once: the first time it is asked for, never again (a failed one included)
		int loads = 0;
		var cache = new ControllerPictureCache<string>(f =>
		{
			loads++;
			return f == ControllerFamily.Switch ? null : "tex:" + ControllerPictures.Name(f);
		});
		Check(loads == 0, "load once: nothing loads before a card asks (lazy)");
		for (int i = 0; i < 100; i++)
			cache.Get(ControllerFamily.Xbox);
		Check(loads == 1 && cache.Get(ControllerFamily.Xbox) == "tex:xbox", "load once: a hundred draws of an Xbox card load its picture once");
		for (int i = 0; i < 100; i++)
			cache.Get(ControllerFamily.Switch);
		Check(loads == 2 && cache.Get(ControllerFamily.Switch) == null, "load once: a picture that did not load is not asked again (its cards keep the stand-in)");
		foreach (ControllerFamily f in AllFamilies)
			cache.Get(f);
		Check(loads == 6 && cache.Loads == 6, "load once: six families, six loads");
		Check(cache.Get((ControllerFamily)42) == "tex:generic" && loads == 6, "load once: an unknown family is the generic picture, already loaded");
		int throws = 0;
		var damaged = new ControllerPictureCache<string>(f => { throws++; throw new InvalidOperationException("damaged"); });
		bool escaped = false;
		try
		{
			for (int i = 0; i < 10; i++)
				damaged.Get(ControllerFamily.GameCube);
		}
		catch (Exception)
		{
			escaped = true;
		}
		Check(!escaped && throws == 1 && damaged.LastError == "damaged" && damaged.Get(ControllerFamily.GameCube) == null,
			"load once: a loader that throws is caught, asked once and remembered");
	}

	/// <summary>The bars of the converted menu: the picture of a resting bar against the row pitch the menu uses.</summary>
	static void BarRoom()
	{
		bool room = false;
		if (MeleeTerraria.Common.Configs.TestData.Real)
		{
			using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(
				Path.Combine(MeleeTerraria.Common.Configs.TestData.Folder("css"), "css_layout.json")));
			// crops: x, y, width, height of the picture, then the width and height of the box it was cut from
			var crop = doc.RootElement.GetProperty("crops").GetProperty("menu/bar/off");
			float shown = ModeMenuSession.BarHeight * crop[3].GetSingle() / crop[5].GetSingle();
			room = shown > 0f && ModeMenuSession.BarHeight + ModeMenuSession.BarGap >= shown * 1.5f;
		}
		Check(room, "converted menu: a resting bar leaves half its height of air to the next row");
	}

	static void Menu()
	{
		var m = new ModeMenuSession(null);
		Check(ModeMenuSession.TopCount == 5 && m.VisibleRowCount == 5 && m.Label(4) == "Controllers" && m.LabelKey(4) == "menu/label/controllers",
			"menu: \"Controllers\" is the fifth row of the VS. Mode list, drawn with Melee's letters");
		bool composed = false;
		foreach (var (key, word) in ModeMenuSession.ComposedWords)
			composed |= key == "menu/label/controllers" && word == "Controllers";
		Check(composed, "menu: the label is composed from Melee's own letters");
		BarRoom();
		for (int i = 0; i < 4; i++)
		{
			m.Step(new MenuInput { Focus = true, Down = true });
			m.Step(new MenuInput { Focus = true });
		}
		Check(m.Cursor == 4 && m.Description.Contains("controller"), "menu: four downs reach Controllers, with its line");
		m.Step(new MenuInput { Focus = true, Confirm = true });
		Check(m.ControllersRequested && !m.Finished && m.Screen == MenuScreen.Top, "menu: A on Controllers asks the host for the screen and stays on the list");
		m.ControllersRequested = false;
		m.Prime(new MenuInput { Focus = true, Confirm = true, Cancel = true });
		m.Step(new MenuInput { Focus = true, Confirm = true, Cancel = true });
		Check(!m.ControllersRequested && !m.Finished, "menu: back from the screen, the buttons still held are not presses on the list");
		m.Step(new MenuInput { Focus = true });
		m.Step(new MenuInput { Focus = true, Up = true });
		m.Step(new MenuInput { Focus = true });
		Check(m.Cursor == 3, "menu: the other rows keep their places");
	}

	// ------------------------------------------------------------------ the match setup follows the slots

	sealed class FakeSlots : MeleeMatchSetup.IPortSlots
	{
		public long Version { get; set; }
		public readonly int[] Index = { -1, -1, -1, -1 };
		public readonly bool[] Held = new bool[4];
		public readonly List<(int Port, int Index)> Told = new();
		public int IndexOf(int slot) => Held[slot] ? Index[slot] : -1;
		public long PlayerOf(int slot) => Held[slot] ? 100 + slot : 0;
		public object Save() => null;
		public void Load(object saved) { }
		public void Assigned(int port, int index) { Told.Add((port, index)); Held[port] = index >= 0; Index[port] = index; Version++; }
	}

	sealed class Source : IGamepadSource
	{
		public int Mask;
		public GamepadRoute ReadAll(GamepadSample[] pads, ulong tick)
		{
			for (int i = 0; i < 4; i++)
				pads[i] = (Mask & (1 << i)) != 0 ? new GamepadSample { Connected = true } : default;
			return GamepadRoute.XInput;
		}
	}

	sealed class NoIds : IPadIdentifier
	{
		public PadIdentity Identify(GamepadRoute route, int index) => PadIdentity.Unknown();
	}

	static void Setup()
	{
		var source = new Source { Mask = 0b1111 };
		long ms = 1000;
		ulong tick = 0;
		MeleeGamepads.Source = source;
		MeleeGamepads.Identifier = new NoIds();
		MeleeGamepads.ClockMs = () => ms;
		MeleeGamepads.Focused = null;
		MeleeGamepads.Log = null;
		MeleeGamepads.ResetForTests();
		void Poll() { ms += 16; MeleeGamepads.Poll(++tick); }
		Poll();
		try
		{
			// no slots in charge: the automatic rules exactly as before
			MeleeMatchSetup.Slots = null;
			var auto = new MeleeMatchSetup(1920, 1080, false, 0b1111);
			Check(auto.KindOf(1) == PortKind.Human && auto.PadOf(2) == 2, "setup: without the slots every connected controller opens its port, as before");
			var fake = new FakeSlots { Version = 0 };
			MeleeMatchSetup.Slots = fake;
			var still = new MeleeMatchSetup(1920, 1080, false, 0b1111);
			Check(still.KindOf(3) == PortKind.Human && still.PadOf(3) == 3, "setup: slots not in charge (version 0): as before");

			// slots in charge: P1 on controller 1, P2 on controller 3, P3 and P4 empty
			fake.Version = 5;
			fake.Held[0] = true; fake.Index[0] = 1;
			fake.Held[1] = true; fake.Index[1] = 3;
			var s = new MeleeMatchSetup(1920, 1080, false, 0b1111);
			Check(s.KindOf(0) == PortKind.Human && s.PadOf(0) == 1 && s.KindOf(1) == PortKind.Human && s.PadOf(1) == 3, "setup: the ports follow the slots (P1 on 1, P2 on 3)");
			Check(s.KindOf(2) == PortKind.Closed && s.KindOf(3) == PortKind.Closed, "setup: an empty slot's port is closed (a connected controller nobody joined opens nothing)");
			Check(!s.Refresh(0b1111) && s.KindOf(2) == PortKind.Closed, "setup: the automatic rules do not run while the slots are in charge");
			Check(MeleeMatchSetup.ResolveLocalPad(s, 0) == 1, "setup: the fighter of P1 reads P1's slot");

			// the same device on another index: the port follows it without any slot change
			fake.Index[1] = 2;
			Check(s.Refresh(0b1111) && s.PadOf(1) == 2, "setup: a port follows its slot's controller to its new index");
			// gone: the port reads nothing (never whatever takes that index next)
			fake.Index[1] = -1;
			s.Refresh(0b1011);
			Check(s.KindOf(1) == PortKind.Human && s.PadOf(1) == -1, "setup: a slot whose controller is gone: its port reads nothing");

			// P1 removed itself: keyboard only, borrows nothing
			fake.Held[0] = false;
			fake.Version++;
			s.Refresh(0b1111);
			Check(s.KindOf(0) == PortKind.Human && s.PadOf(0) == -1 && s.Port0KeyboardOnly && MeleeMatchSetup.ResolveLocalPad(s, 0) == -1,
				"setup: P1 without a slot plays with the keyboard alone and borrows no free controller");

			// a CPU port stays a CPU when the slots change
			s.SetPortKind(3, PortKind.Cpu);
			fake.Held[3] = true; fake.Index[3] = 0;
			fake.Version++;
			s.Refresh(0b1111);
			Check(s.KindOf(3) == PortKind.Cpu, "setup: the slots never turn a CPU port into a human");

			// the select screen: a door opened HMN takes its slot's controller or none, never the lowest free one
			fake.Held[2] = false;
			s.SetPortKind(2, PortKind.Human);
			Check(s.PadOf(2) == -1, "setup: a door opened as HMN with an empty slot takes no free controller");
			fake.Told.Clear();
			s.AssignPad(2, 0);
			Check(fake.Told.Count >= 1 && fake.Told[fake.Told.Count - 1] == (2, 0), "setup: a controller the select screen puts in a port is told to the slots");
			Check(s.PadOf(2) == 0, "setup: ... and the port keeps it");
			long v = fake.Version;
			Check(!s.FollowSlots() || s.PadOf(2) == 0, "setup: what the slots were told is what the ports already are");
			Check(fake.Version == v, "setup: no echo of the change back into the slots");
		}
		finally
		{
			MeleeMatchSetup.Slots = null;
			MeleeGamepads.Identifier = null;
			MeleeGamepads.ResetForTests();
		}
	}

	// ------------------------------------------------------------------ the glue (read as text)

	static string Read(string common, params string[] parts)
	{
		string path = common;
		foreach (string part in parts)
			path = Path.Combine(path, part);
		return File.Exists(path) ? File.ReadAllText(path) : "";
	}

	static string Cut(string which, string check, string text, string needle) => which == check ? text.Replace(needle, "") : text;

	/// <summary>A PNG's size, bit depth and colour type from its IHDR chunk (false: no such file, or not a PNG).</summary>
	static bool PngSize(string path, out int width, out int height, out int depth, out int colorType)
	{
		width = height = depth = colorType = 0;
		if (!File.Exists(path))
			return false;
		byte[] b = File.ReadAllBytes(path);
		if (b.Length < 33 || b[0] != 0x89 || b[1] != (byte)'P' || b[2] != (byte)'N' || b[3] != (byte)'G'
		    || b[12] != (byte)'I' || b[13] != (byte)'H' || b[14] != (byte)'D' || b[15] != (byte)'R')
			return false;
		width = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
		height = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
		depth = b[24];
		colorType = b[25];
		return true;
	}

	static void Glue(string common, string which)
	{
		string css = Read(common, "UI", "Css", "CssSystem.cs");
		Check(css.Contains("if (ControllerMapping.Back())") && css.Contains("if (ControllerMapping.Step(input))"),
			"glue setup: Escape and the mouse both reach the modal before the Controllers screen");
		css = Cut(which, "escape", css, "_controllers.Back();");
		Check(css.Contains("_controllers.Back();"), "glue escape: Escape on the Controllers screen is P1's back");
		css = Cut(which, "open", css, "OpenControllers();");
		Check(css.Contains("if (_menu.ControllersRequested)") && css.Contains("OpenControllers();"), "glue open: A on the row opens the screen");
		css = Cut(which, "paint", css, "ControllersPainter.Draw(");
		Check(css.Contains("ControllersPainter.Draw("), "glue paint: the screen is drawn");
		css = Cut(which, "follow", css, "(_menuSetup as MeleeMatchSetup)?.FollowSlots();");
		Check(css.Contains("(_menuSetup as MeleeMatchSetup)?.FollowSlots();"), "glue follow: the ports follow the slots at once (the world is paused)");
		css = Cut(which, "prime", css, "_menu.Prime(menuInput);");
		Check(css.Contains("_menu.Prime(menuInput);"), "glue prime: back on the list, held buttons are not presses");
		css = Cut(which, "cssjoin", css, "Host.SlotJoin = ControllerSlotsSystem.CssJoin;");
		Check(css.Contains("Host.SlotJoin = ControllerSlotsSystem.CssJoin;"), "glue cssjoin: the select screen joins by the slots' order");

		// astra-o1: the world entry asks for the net mode; what it switched comes back whatever the net mode is by then
		{
			string wide = Read(common, "Multiplayer", "WidescreenSystem.cs");
			if (which == "widescreen")
				wide = wide.Replace("WidescreenMath.AutoApplies(wanted, Main.netMode)", "wanted");
			Check(wide.Contains("bool enabled = WidescreenMath.AutoApplies(wanted, Main.netMode);") && wide.Split("Main.netMode").Length == 2,
				"glue widescreen: only the world entry asks for the net mode, the way back does not");
		}

		// astra-r2: an XInput controller's mapping is read from XInput's own rest, never from its first read
		string reader = Cut(which, "xinput-rest", Read(common, "Input", "MeleeGamepads.cs"), "ControllerProfile.XInputRest");
		Check(reader.Contains("s = profile.Sample(raw, ControllerProfile.XInputRest, gameCube: false); // xinput-rest") && !reader.Contains("RestOf("),
			"glue xinput-rest: the XInput reader measures no rest");

		// astra-m4: every menu and Select read a set up controller's own buttons; the fight reads its mapped ones
		foreach (var (file, read) in new[]
		{
			("UI/Css/CssSystem.cs", "input.AddPad(MeleeGamepads.Get(k).Unmapped(), "), ("UI/Css/CssSystem.cs", "input.Pads[k] = MeleeGamepads.GetRaw(k).Unmapped();"),
			("UI/Css/CssHost.cs", "MeleeGamepads.Get(_hands[i]).Unmapped()"), ("UI/Css/CssHost.cs", "MeleeGamepads.GetRaw(k).Unmapped()"),
			("Terrasmash/StageSelectSystem.cs", "StagePadFold.Read(MeleeGamepads.Get(i).Unmapped(), "), ("Terrasmash/AnchorFlowSystem.cs", "ToMeleePad(MeleeGamepads.Get(i).Unmapped(), "),
			("Terrasmash/PauseMenuSystem.cs", "GamepadSample g = MeleeGamepads.Get(_ownerPad).Unmapped();"), ("UI/Results/ResultsSystem.cs", "MeleeGamepads.Get(index).Unmapped()"),
			("Modes/ModesSystem.cs", "MeleeGamepads.Get(local).Unmapped().Held(GamepadButtons.Back)"), ("Modes/ModesSystem.cs", "MeleeGamepads.Get(k).Unmapped().Held(GamepadButtons.Back)"),
			("Input/MeleeControls.cs", "PadReleaseMask.Filter(index, MeleeGamepads.Get(index))"), ("Engine/LocalPads.cs", "PadReleaseMask.Filter(index, MeleeGamepads.Get(index))"),
		})
		{
			string text = Read(common, file.Split('/'));
			Check((which == "unmapped" ? text.Replace(".Unmapped()", "") : text).Contains(read), "glue unmapped: " + file + " reads " + read);
		}

		string host = Read(common, "UI", "Css", "CssHost.cs");
		host = Cut(which, "noplug", host, "continue; // slots-noplug");
		Check(host.Contains("continue; // slots-noplug"), "glue noplug: with the slots in charge nothing joins by being plugged in");
		Check(host.Contains("SyncDoors();"), "glue doors: a slot taken opens its door on the select screen");

		string prompts = Read(common, "UI", "Prompts", "InputPrompts.cs");
		prompts = Cut(which, "p1family", prompts, "Tracker.AssignedPad(0); // p1-only-family");
		Check(prompts.Contains("Tracker.AssignedPad(0); // p1-only-family"), "glue p1family: the prompts' family is P1's controller");
		Check(!prompts.Contains("Tracker.LastPad >= 0 ? Tracker.LastPad") && !prompts.Contains("FirstConnected()"), "glue p1family: never the controller another player touched last, nor the first connected");
		prompts = Cut(which, "p1device", prompts, "PromptStyle.Device = p1Device;");
		Check(prompts.Contains("PromptDevice p1Device = Tracker.ForPort(0);") && prompts.Contains("PromptStyle.Device = p1Device;"), "glue p1device: the prompts' device is P1's");

		string hand = Read(common, "UI", "Prompts", "MenuHandSystem.cs");
		hand = Cut(which, "vanilla", hand, "l.Active = false; // hand-vanilla-off");
		Check(hand.Contains("l.Name == \"Vanilla: Cursor\"") && hand.Contains("l.Active = false; // hand-vanilla-off"), "glue vanilla: Terraria's cursor never shows over a Melee menu");
		hand = Cut(which, "handdraw", hand, "if (!Policy.Visible || screen == None || screen == Controllers || screen == CharacterScreen) // hand-only-moved");
		Check(hand.Contains("if (!Policy.Visible || screen == None || screen == Controllers || screen == CharacterScreen) // hand-only-moved"),
			"glue handdraw: the hand is drawn only once the mouse moved");
		hand = Cut(which, "screen", hand, "Policy.SetScreen(screen);");
		Check(hand.Contains("Policy.SetScreen(screen);"), "glue screen: every screen or menu starts the hand over");
		Check(hand.Contains("ResultsSystem.ResultsScreenUp") && hand.Contains("CssSystem.CharacterScreenOpen") && hand.Contains("StageSelectSystem.IsOpen")
		      && hand.Contains("PauseMenuSystem.IsOpen") && hand.Contains("CssSystem.ControllersOpen"), "glue screens: every Melee menu has the hand");
		string results = Cut(which, "results", Read(common, "UI", "Results", "ResultsSystem.cs"), "MenuHandSystem.DrawOver();");
		Check(results.Contains("MenuHandSystem.DrawOver();"), "glue results: the results draw the hand last");
		string stage = Cut(which, "stage", Read(common, "Terrasmash", "StageSelectSystem.cs"), "MenuHandSystem.DrawOver();");
		Check(stage.Contains("MenuHandSystem.DrawOver();"), "glue stage: the stage select draws the hand last");
		Check(css.Contains("MenuHandSystem.DrawOver();"), "glue menu: the mode menu draws the hand last");
		string cssHand = Cut(which, "csshand", css, "CssPainter.HandHidden = p => p.Index == 0 && p.PadIndex < 0 && !MenuHandSystem.Policy.Visible");
		Check(cssHand.Contains("CssPainter.HandHidden = p => p.Index == 0 && p.PadIndex < 0 && !MenuHandSystem.Policy.Visible"),
			"glue csshand: P1's hand without a controller follows the mouse hand on the character screen");
		string painter = Read(common, "UI", "Css", "CssPainter.cs");
		Check(painter.Contains("p.HasHand && p.Present && !(HandHidden?.Invoke(p) ?? false)"), "glue csshand: the select screen skips a hidden hand");

		string assets = Read(common, "UI", "Css", "CssAssets.cs");
		assets = Cut(which, "label", assets, "ModeMenuSession.ComposedWords");
		Check(assets.Contains("ModeMenuSession.ComposedWords"), "glue label: \"Controllers\" is composed in Melee's letters at load");

		string system = Read(common, "Input", "ControllerSlotsSystem.cs");
		system = Cut(which, "link", system, "MeleeMatchSetup.Slots = Link;");
		Check(system.Contains("MeleeMatchSetup.Slots = Link;"), "glue link: the match setup sees the slots");

		// controller-pictures: the mod loads the shipped pictures once and draws them point sampled; the six files are there; the README credits them
		string pictureSystem = Read(common, "UI", "Css", "ControllerPictureSystem.cs");
		pictureSystem = Cut(which, "pictures", pictureSystem, "CssSpriteBatchCanvas.ControllerPictureSource = PictureSource; // pictures-source");
		Check(pictureSystem.Contains("CssSpriteBatchCanvas.ControllerPictureSource = PictureSource; // pictures-source")
		      && pictureSystem.Contains("new ControllerPictureCache<Texture2D>(LoadPicture)") && pictureSystem.Contains("AssetRequestMode.ImmediateLoad")
		      && pictureSystem.Contains("ModContent.Request<Texture2D>(ControllerPictures.AssetPath(family)"),
			"glue pictures: the mod gives the canvas the pictures, each loaded once through ModContent");
		string canvas = Read(common, "UI", "Css", "CssSpriteBatchCanvas.cs");
		canvas = Cut(which, "point", canvas, "Begin(SamplerState.PointClamp); // point-sampled");
		Check(canvas.Contains("Begin(SamplerState.PointClamp); // point-sampled") && canvas.Contains("ICssCanvas, IPromptIconCanvas, IControllerPictureCanvas"),
			"glue point: the canvas draws the pictures point sampled");
		foreach (ControllerFamily f in AllFamilies)
		{
			string png = Path.Combine(common, "..", "Assets", "UI", "Controllers", ControllerPictures.Name(f) + ".png");
			Check(PngSize(png, out int pw, out int ph, out int depth, out int colorType) && pw == ControllerPictures.Width && ph == ControllerPictures.Height
			      && depth == 8 && colorType == 6, "glue assets: " + ControllerPictures.Name(f) + ".png is shipped, 128 x 88 RGBA");
		}
		string build = Read(common, "..", "build.txt");
		Check(build.Contains("buildIgnore") && !build.Contains("Assets"), "glue assets: the build packs the pictures (Assets is not ignored)");
		string readme = Cut(which, "credits", Read(common, "..", "..", "README.md"), "Controller pictures: pixel art made for Terrasmash by the project author");
		Check(readme.Contains("Controller pictures: pixel art made for Terrasmash by the project author"), "glue credits: the README credits the controller pictures");

		// the player's disc, when MELEE_FILES names it: Melee's bank has every letter of the word (no K / Q / W / N / I / F / H capitals needed)
		string files = Environment.GetEnvironmentVariable("MELEE_FILES");
		if (!string.IsNullOrEmpty(files) && Directory.Exists(files))
			Check(CssMenuLabel.CanCompose(files, "Controllers"), "label: \"Controllers\" composes from the user's MnMaAll");
	}
}
