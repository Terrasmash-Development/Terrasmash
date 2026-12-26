// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Prompts;

// dualreader (run_private.py): R8-1, "the controller reader uses ONE input path at a time". The inventory the Controllers screen and the slots read now holds
// BOTH XInput's pads and SDL's (FNA) pads every tick, de-duplicated by FACTS only: an SDL view whose path is "XInput#n" (or that SDL proves to be an XInput
// device by its interface or driver) is the SAME device as an XInput user, so it is no entry of its own and is read through XInput; a proven Steam twin
// stays one controller (ControllerSlots.ProvenTwin); everything else SDL opened itself is its own entry. No timer and no comparison of what the pads press.
// An SDL-only entry beside XInput's list never plays until it holds a slot of the Controllers screen.
// Real code: SystemGamepadSource, SdlView, PadDeviceTracker (hard keys), MeleeGamepads (published and present views), PadIdentifier, SteamVirtualPads,
// ControllerSlots, ControllersScreen, MeleeMatchSetup (with an adapter over ControllerSlots), CssInput.Hands. Fakes: the XInput and FNA readers, SDL's answers,
// the clock. The glue the suite cannot run is read as text. Arguments: <Common dir> [check to cut]. The controls dr-* (dualreader_jobs.py) must make this fail.
static class DualReaderTests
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

	static int Main(string[] args)
	{
		string common = args.Length > 0 ? args[0] : null;
		string cut = args.Length > 1 ? args[1] : null;
		Classification();
		HardKeys();
		UsersSet();
		SwitchMode();
		GameCubeAdapter();
		SteamInput();
		TwoXboxes();
		NamedUserAskedAtOnce();
		InterfaceView();
		HotPlug();
		FlipKeepsDevices();
		NoBridge();
		NoXInputAtAll();
		Unassigned();
		Admission();
		BridgeGlitch();
		CssJoins();
		Consumers();
		WaitingStrip();
		Determinism();
		Allocations();
		Logging();
		if (common != null)
			Glue(common, cut);
		Console.WriteLine(failed == 0 ? $"DUAL READER TESTS passed ({checks})" : $"DUAL READER TESTS failed {failed}/{checks}");
		return failed == 0 ? 0 : 1;
	}

	// ------------------------------------------------------------------ SDL's answers

	const string DualSenseGuid = "4c05e60c", SwitchProGuid = "7e050920", GameCubeGuid = "7e053703", BitDoXGuid = "c82d0631";

	static SdlView XUser(int user, long instance) => SdlView.From("XInput#" + user, 'x', instance);
	static SdlView Interface(long instance) => SdlView.From(@"\\?\HID#VID_045E&PID_02FF&IG_00#8&1c2d3e4f&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", 'r', instance);
	static SdlView Hid(long instance, string vidpid) => SdlView.From(@"\\?\hid#vid_" + vidpid.Substring(0, 4) + "&pid_" + vidpid.Substring(4) + @"#7&2f4e8a1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", 'h', instance);

	static void Classification()
	{
		for (int n = 0; n < 4; n++)
		{
			SdlView v = SdlView.From("XInput#" + n, 'x', 9);
			Check(v.Kind == SdlViewKind.XInputUser && v.XInputUser == n && v.IsXInput && v.Instance == 9, "classify: the path XInput#" + n + " is XInput user " + n);
		}
		Check(SdlView.From("XInput#4", 'x', 1).Kind == SdlViewKind.XInputBacked && SdlView.From("XInput#", 'x', 1).Kind == SdlViewKind.XInputBacked
		      && SdlView.From("XInput#12", 'x', 1).XInputUser == -1, "classify: an XInput path without a user 0..3 is an XInput device, never a user");
		Check(Interface(1).Kind == SdlViewKind.XInputBacked && Interface(1).XInputUser == -1, "classify: IG_ in the path is an XInput device whose user SDL does not name");
		Check(SdlView.From(@"\\?\hid#vid_045e&pid_02ff&ig_00#7&1", 'h', 1).Kind == SdlViewKind.XInputBacked, "classify: IG_ in any case, whatever the driver");
		Check(SdlView.From(null, 'x', 1).Kind == SdlViewKind.XInputBacked && SdlView.From("", 'r', 1).Kind == SdlViewKind.XInputBacked,
			"classify: SDL's XInput ('x') or raw input ('r') driver is XInput without a path");
		Check(Hid(1, "054c0ce6").Kind == SdlViewKind.Independent && Hid(1, "054c0ce6").XInputUser == -1, "classify: a HIDAPI device is its own entry");
		Check(SdlView.From(null, 'h', 1).Kind == SdlViewKind.Independent && SdlView.From(null, 0, 1).Kind == SdlViewKind.Independent
		      && SdlView.From("", 'w', 1).Kind == SdlViewKind.Independent && SdlView.From(@"\\?\usb#vid_0079", -1, 1).Kind == SdlViewKind.Independent,
			"classify: everything else SDL says something about is its own entry (HIDAPI, DirectInput, WGI, a path alone)");
		Check(SdlView.From(null, -1, 1).Kind == SdlViewKind.Unknown && SdlView.From("", -1, 1).Kind == SdlViewKind.Unknown && default(SdlView).Kind == SdlViewKind.Unknown,
			"classify: neither a path nor a driver read: unknown (the old single-path rule)");
		Check(SdlView.From(@"\?\hid#vid_28de&pid_11ff#7&1", 'h', 3, 0x28DE, 0x11FF).Kind == SdlViewKind.XInputBacked && SdlView.From(@"\?\hid#vid_28de&pid_1205#7&1", 'h', 3, 0x28DE, 0x1205).Kind == SdlViewKind.Independent
		      && SdlView.From(null, 'h', 3, 0x28DE, 0x11FF).Kind == SdlViewKind.XInputBacked, "classify: Steam's virtual pad (28DE:11FF) is an XInput device wherever SDL opens it; a Steam Deck (28DE:1205) is its own");
		SdlView none = default;
		Check(none.Key == 0 && none.Instance == -1, "classify: a view nobody read has no key (a default value is not instance 0)");
		Check(SdlView.From("XInput#0", 'x', 0).Key == 1 && SdlView.From("XInput#0", 'x', -1).Key == 0, "classify: the key is the instance id + 1, 0 when SDL gave none");
	}

	// ------------------------------------------------------------------ the device tracker with hard keys

	sealed class Ids : IPadIdentifier
	{
		public readonly PadIdentity[] Id = new PadIdentity[8];
		public PadIdentity Identify(GamepadRoute route, int index) => Id[index];
	}

	static void HardKeys()
	{
		var t = new PadDeviceTracker();
		var ids = new Ids();
		var pads = new GamepadSample[8];
		for (int i = 0; i < 8; i++)
			pads[i] = new GamepadSample { Connected = true };
		PadIdentity ds = PadIdentity.FromFnaGuid(DualSenseGuid);
		ids.Id[0] = ids.Id[4] = ds;
		long ms = 1000;
		// the very same model twice, SDL's instances 5 and 6
		t.Observe(GamepadRoute.Fna, 0b0001, pads, ms, ids, new long[] { 6 });
		long first = t.DeviceAt(0);
		Check(first != 0, "keys: a device on the primary list");
		// XInput's controller appears: SDL's pad moves to index 4, same instance
		ids.Id[0] = PadIdentity.FromXInput(0x045E, 0x02FF, 0, 0, null);
		t.Observe(GamepadRoute.XInput, 0b10001, pads, ms += 16, ids, new long[] { 0, 0, 0, 0, 6 });
		Check(t.DeviceAt(4) == first && t.DeviceAt(0) != 0 && t.DeviceAt(0) != first, "keys: the same SDL instance moves to the extras with its device number, the new XInput pad is a new device");
		long xbox = t.DeviceAt(0);
		// a break (a stall of 10 s) changes nothing for a hard key
		t.Observe(GamepadRoute.XInput, 0b10001, pads, ms += 10000, ids, new long[] { 0, 0, 0, 0, 6 });
		Check(t.DeviceAt(4) == first && t.DeviceAt(0) == xbox, "keys: ... also after a long break (alt-tab, a stall)");
		// another instance of the SAME model on the same index is another device, never matched by its model
		t.Observe(GamepadRoute.XInput, 0b10001, pads, ms += 16, ids, new long[] { 0, 0, 0, 0, 7 });
		Check(t.DeviceAt(4) != 0 && t.DeviceAt(4) != first, "keys: a new instance on the same index, same model, is a new device");
		long second = t.DeviceAt(4);
		// SDL's pad leaves and comes back with a new instance: a new device (the old number is never reused)
		t.Observe(GamepadRoute.XInput, 0b00001, pads, ms += 16, ids, new long[] { 0 });
		t.Observe(GamepadRoute.XInput, 0b10001, pads, ms += 16, ids, new long[] { 0, 0, 0, 0, 8 });
		Check(t.DeviceAt(4) != second && t.DeviceAt(4) != first, "keys: replugged = new instance = new device");
		// the primary list on the FNA route: the keyed pad keeps its number back on index 0
		long third = t.DeviceAt(4);
		ids.Id[0] = ds;
		t.Observe(GamepadRoute.Fna, 0b0001, pads, ms += 16, ids, new long[] { 8 });
		Check(t.DeviceAt(0) == third, "keys: XInput's list gone, SDL's pad is the primary list again with the same device");
		// a switch of reader never gives one device to two entries: the keyed pad (its identity unreadable for a moment) keeps its number, and an
		// XInput pad of the same model, the only one of its kind it can see, is a new device and does not take that number as well
		var claim = new PadDeviceTracker();
		var cids = new Ids();
		cids.Id[0] = ds;
		claim.Observe(GamepadRoute.Fna, 0b0001, pads, ms += 16, cids, new long[] { 21 });
		long claimed = claim.DeviceAt(0);
		cids.Id[0] = PadIdentity.FromXInput(0x054C, 0x0CE6, 0, 0, null);   // XInput's pad of the same model on index 0
		cids.Id[4] = PadIdentity.Unknown(PadOrigin.Fna);                    // SDL's pad moved to index 4 and its GUID cannot be read just now
		claim.Observe(GamepadRoute.XInput, 0b10001, pads, ms += 16, cids, new long[] { 0, 0, 0, 0, 21 });
		Check(claim.DeviceAt(4) == claimed && claim.DeviceAt(0) != 0 && claim.DeviceAt(0) != claimed, "keys: no two entries share a device number across a switch of reader (dr-rekey-claim)");
		// without keys the old rules are untouched: the same model twice is told apart only by watching
		var plain = new PadDeviceTracker();
		ids.Id[0] = ds;
		plain.Observe(GamepadRoute.Fna, 0b0001, pads, ms, ids);
		long p0 = plain.DeviceAt(0);
		plain.Observe(GamepadRoute.Fna, 0b0001, pads, ms += 16, ids);
		Check(plain.DeviceAt(0) == p0, "keys: without keys a known identity keeps its device as before");
	}

	// ------------------------------------------------------------------ a desk of controllers behind the real reader

	/// <summary>
	/// XInput's four users and FNA's four views by name ("Xbox@s" is the Xbox's SDL view: it presses what "Xbox" presses), what each API says of each
	/// entry (XInputGetCapabilitiesEx's ids and Steam slot, GetGUIDEXT), SDL's own answers (path, driver, instance), Steam's file, a clock and the focus.
	/// </summary>
	sealed class Desk : ISdlViews
	{
		public readonly string[] XInput = new string[4], Fna = new string[4];
		public readonly Dictionary<string, (ushort vid, ushort pid, uint slot)> XIds = new();
		public readonly Dictionary<string, string> Guid = new();
		public readonly Dictionary<string, SdlView> Views = new();
		public readonly Dictionary<string, GamepadButtons> Held = new();
		public readonly List<string> LogLines = new();
		public readonly int[] XReads = new int[4];
		public string SteamFile = "";
		public bool XInputAvailable = true, Focused = true, Bridge = true;
		public long Ms = 1000;
		public readonly ControllerSlots Slots = new();
		public readonly ControllersScreen Screen;
		ulong _tick;
		long _frame;

		public Desk()
		{
			MeleeGamepads.Source = new SystemGamepadSource(() => XInputAvailable, TryX, TryF, () => Ms, this);
			MeleeGamepads.Identifier = new PadIdentifier(XIdsOf, GuidOf, () => SteamVirtualPads.Parse(SteamFile));
			MeleeGamepads.ClockMs = () => Ms;
			MeleeGamepads.Focused = () => Focused;
			MeleeGamepads.Log = LogLines.Add;
			MeleeGamepads.Admitted = null;
			MeleeGamepads.ResetForTests();
			MeleeGamepads.Admitted = device => Slots.SlotOf(device) >= 0;   // ControllerSlotsSystem.Admits
			MeleeGamepads.LegacyRules = () => !Slots.Explicit;   // ControllerSlotsSystem.NotInCharge
			Screen = new ControllersScreen(Slots);
		}

		public SdlView View(int i) => Bridge && Fna[i] != null && Views.TryGetValue(Fna[i], out SdlView v) ? v : default;

		bool XIdsOf(int i, out ushort vid, out ushort pid, out uint unk2, out ushort flags)
		{
			vid = pid = flags = 0;
			unk2 = 0;
			if (XInput[i] == null || !XIds.TryGetValue(XInput[i].Split('@')[0], out var x))
				return false;
			vid = x.vid;
			pid = x.pid;
			unk2 = x.slot;
			return true;
		}

		string GuidOf(int i) => Fna[i] != null && Guid.TryGetValue(Fna[i].Split('@')[0], out string g) ? g : "xinput";

		bool TryX(int i, out GamepadSample s)
		{
			XReads[i]++;
			return Read(XInput, i, out s);
		}

		bool TryF(int i, out GamepadSample s) => Read(Fna, i, out s);

		bool Read(string[] slots, int i, out GamepadSample s)
		{
			s = default;
			if (slots[i] == null)
				return false;
			string physical = slots[i].Split('@')[0];
			s = new GamepadSample { Connected = true, Buttons = Held.TryGetValue(physical, out var b) ? b : GamepadButtons.None };
			return true;
		}

		/// <summary>n game ticks of 16 ms, one read each.</summary>
		public void Ticks(int n = 1, int stepMs = 16)
		{
			for (int k = 0; k < n; k++)
			{
				Ms += stepMs;
				MeleeGamepads.Poll(++_tick);
			}
		}

		public long Device(int index) => MeleeGamepads.DeviceAt(index);

		public static PromptFamily FamilyOf(in PadIdentity id)
			=> id.IsGameCube ? PromptFamily.GameCube : id.IsNintendo ? PromptFamily.Switch : id.RealVendorId == 0x054C ? PromptFamily.PlayStation : PromptFamily.Xbox;

		/// <summary>The button that is the printed A on that controller (a Switch pad's is its right button).</summary>
		public GamepadButtons Accept(int index) => FamilyOf(MeleeGamepads.IdentityOf(index)) == PromptFamily.Switch ? GamepadButtons.B : GamepadButtons.A;

		/// <summary>The Controllers screen's frame over the real reader: every PRESENT controller, assigned or not (CssSystem.StepControllers).</summary>
		public void StepScreen()
		{
			int n = MeleeGamepads.MaxPads;
			var input = new ControllersInput
			{
				Focus = true, Pads = new GamepadSample[n], MenuButtons = new PadButton[n], StickX = new int[n], StickY = new int[n],
				ConnectedMask = MeleeGamepads.PresentMask, P1Index = MeleeGamepads.Resolve(0), Frame = ++_frame,
			};
			for (int k = 0; k < n; k++)
			{
				if (!MeleeGamepads.IsPresent(k))
					continue;
				input.Pads[k] = MeleeGamepads.GetRaw(k);
				MeleePad pad = GamepadMapping.ToMeleePad(input.Pads[k], MenuButtonMaps.ForMenus(ButtonMap.Default, FamilyOf(MeleeGamepads.IdentityOf(k))));
				input.MenuButtons[k] = pad.Buttons;
				input.StickX[k] = pad.StickX;
				input.StickY[k] = pad.StickY;
			}
			Screen.Step(input, MeleeGamepads.Devices);
		}

		readonly UnassignedJoins _joins = new();
		readonly PadButton[] _heldNow = new PadButton[8];
		readonly bool[] _pairNow = new bool[8];

		void LookAtPresent()
		{
			for (int k = 0; k < 8; k++)
			{
				bool on = MeleeGamepads.IsPresent(k);
				ButtonMap map = MenuButtonMaps.ForMenus(ButtonMap.Default, FamilyOf(MeleeGamepads.IdentityOf(k)));
				_heldNow[k] = on ? GamepadMapping.ToMeleePad(MeleeGamepads.GetRaw(k), map).Buttons & (PadButton.A | PadButton.Start) : PadButton.None;
				_pairNow[k] = on && ControllerSlots.HoldsPair(MeleeGamepads.GetRaw(k));
			}
		}

		/// <summary>The select screen opens (CssHost.Open): what is held is not a request.</summary>
		public void CssOpen()
		{
			LookAtPresent();
			_joins.Prime(MeleeGamepads.PresentMask, _heldNow, _pairNow);
		}

		/// <summary>One frame of the select screen's unassigned joins (CssHost.JoinUnassigned): who asked; each asker goes through the slots (ControllerSlotsSystem.CssJoinUnassigned).</summary>
		public int CssStep()
		{
			Slots.Update(MeleeGamepads.Devices, MeleeGamepads.PresentMask, MeleeGamepads.Resolve(0));   // ControllerSlotsSystem.StepOutside: P1's default slot
			LookAtPresent();
			int asks = _joins.Step(MeleeGamepads.PresentMask, MeleeGamepads.ConnectedMask, _heldNow, _pairNow);
			for (int k = 0; k < 8; k++)
				if ((asks & (1 << k)) != 0)
					Slots.TryJoinDoor(k, MeleeGamepads.Devices, 0, null, out _);
			return asks;
		}

		/// <summary>The named controller holds these buttons for a read and lets go, the select screen looking each time; the asks of both frames.</summary>
		public int CssPress(string physical, GamepadButtons b)
		{
			Held[physical] = b;
			Ticks();
			int asks = CssStep();
			Held.Remove(physical);
			Ticks();
			return asks | CssStep();
		}

		/// <summary>The screen opens (the held buttons are not presses).</summary>
		public void OpenScreen()
		{
			Ticks();
			StepScreen();
			StepScreen();
		}

		/// <summary>The named controller presses its printed A for a frame and lets go, with the Controllers screen looking at every frame.</summary>
		public void PressA(string physical, int index)
		{
			Held[physical] = Accept(index);
			Ticks();
			StepScreen();
			Held.Remove(physical);
			Ticks();
			StepScreen();
		}

		public void Press(string physical, GamepadButtons b)
		{
			Held[physical] = b;
			Ticks();
			Held.Remove(physical);
			Ticks();
		}
	}

	static int Bits(params int[] idx)
	{
		int m = 0;
		foreach (int i in idx)
			m |= 1 << i;
		return m;
	}

	/// <summary>The user's room, Steam Input OFF: an Xbox One pad and an 8BitDo Ultimate in XInput mode, a DualSense and a GameCube adapter port through SDL only.</summary>
	static Desk UsersRoom()
	{
		var d = new Desk();
		d.XInput[0] = "Xbox";
		d.XInput[1] = "BitDo";
		d.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		d.XIds["BitDo"] = (0x2DC8, 0x3106, 0);
		d.Fna[0] = "Xbox@s";
		d.Fna[1] = "BitDo@s";
		d.Fna[2] = "DualSense";
		d.Fna[3] = "GameCube";
		d.Views["Xbox@s"] = XUser(0, 11);
		d.Views["BitDo@s"] = XUser(1, 12);
		d.Views["DualSense"] = Hid(13, "054c0ce6");
		d.Views["GameCube"] = Hid(14, "057e0337");
		d.Guid["DualSense"] = DualSenseGuid;
		d.Guid["GameCube"] = GameCubeGuid;
		return d;
	}

	static void UsersSet()
	{
		// --- Steam Input OFF: XInput carries the Xbox and the 8BitDo (in XInput mode), SDL the DualSense and the GameCube adapter. SDL also shows the two XInput pads (XInput#0, XInput#1).
		var d = UsersRoom();
		d.Ticks(3);
		Check(MeleeGamepads.Route == GamepadRoute.XInput && MeleeGamepads.ConnectedMask == Bits(0, 1), "user's room: the primary list is XInput's two pads, nothing else plays yet");
		Check(MeleeGamepads.PresentMask == Bits(0, 1, 6, 7), "user's room: the inventory holds BOTH paths: XInput's two pads and SDL's DualSense and GameCube (FNA 2 and 3 as 6 and 7), nothing twice (" + Convert.ToString(MeleeGamepads.PresentMask, 2) + ")");
		var devices = new HashSet<long> { d.Device(0), d.Device(1), d.Device(6), d.Device(7) };
		Check(devices.Count == 4 && !devices.Contains(0), "user's room: four entries, four different devices (the two SDL views of XInput's pads are no entries)");
		Check(d.Device(2) == 0 && d.Device(3) == 0 && d.Device(4) == 0 && d.Device(5) == 0, "user's room: the SDL views XInput#0 and XInput#1 are not entries");
		Check(MeleeGamepads.IdentityOf(6).RealKey == "054c:0ce6" && MeleeGamepads.IdentityOf(7).IsGameCube && MeleeGamepads.IdentityOf(0).RealKey == "045e:02ff"
		      && MeleeGamepads.IdentityOf(1).RealKey == "2dc8:3106", "user's room: each entry knows what it is");
		Check(ControllerKinds.Of(MeleeGamepads.IdentityOf(6)).Name == "DualSense" && ControllerKinds.Of(MeleeGamepads.IdentityOf(7)).Name == "GameCube Controller",
			"user's room: the cards name the DualSense and the GameCube controller");
		Check(MeleeGamepads.RouteOf(0) == GamepadRoute.XInput && MeleeGamepads.RouteOf(6) == GamepadRoute.Fna && MeleeGamepads.FnaIndexOf(6) == 2 && MeleeGamepads.FnaIndexOf(1) == 1,
			"user's room: each entry has its own API (the extras are SDL's, FNA index 2 and 3)");

		// --- an unassigned entry never drives gameplay, but the screen sees it
		d.Held["DualSense"] = GamepadButtons.A | GamepadButtons.LeftShoulder;
		d.Ticks();
		Check(!MeleeGamepads.IsConnected(6) && MeleeGamepads.Get(6).Buttons == GamepadButtons.None && !MeleeGamepads.Get(6).Connected, "unassigned: the DualSense's presses are not published");
		Check(MeleeGamepads.IsPresent(6) && (MeleeGamepads.GetRaw(6).Buttons & GamepadButtons.A) != 0, "unassigned: ... but the Controllers screen reads them (it has to see a controller to let it join)");
		Check(MeleeGamepads.Resolve(0) == 0 && MeleeGamepads.Resolve(3) == 0 && MeleeGamepads.Resolve(6) == 0 && MeleeGamepads.Resolve(-1, 0b1) == 1, "unassigned: no fighter is ever handed an unassigned entry");
		d.Held.Clear();

		// --- the Controllers screen: P1 is the Xbox (the game's), then each controller joins by its own A
		d.OpenScreen();
		Check(d.Slots.DeviceOf(0) == d.Device(0) && d.Slots.P1Auto, "screen: P1 is XInput's first pad by default");
		d.PressA("DualSense", 6);
		Check(d.Slots.SlotOf(d.Device(6)) == 1 && d.Slots.Explicit, "screen: A on the DualSense (an SDL-only entry) takes P2");
		Check(MeleeGamepads.IsConnected(6) && MeleeGamepads.ConnectedMask == Bits(0, 1, 6), "assigned: from the moment it holds a slot the DualSense plays (published)");
		d.Held["DualSense"] = GamepadButtons.X;
		d.Ticks();
		Check((MeleeGamepads.Get(6).Buttons & GamepadButtons.X) != 0, "assigned: its buttons reach the game");
		d.Held.Clear();
		d.PressA("GameCube", 7);
		Check(d.Slots.SlotOf(d.Device(7)) == 2, "screen: A on the GameCube controller takes P3");
		d.PressA("BitDo", 1);
		Check(d.Slots.SlotOf(d.Device(1)) == 3 && d.Slots.DeviceOf(0) == d.Device(0), "screen: A on the 8BitDo (XInput) takes P4; P1 is the Xbox");
		Check(MeleeGamepads.ConnectedMask == Bits(0, 1, 6, 7), "screen: all four play");

		// --- the player removes the DualSense (P1's X): it is an unassigned entry again, the next tick
		Check(d.Slots.Remove(1), "screen: P1 removes P2");
		Check(!MeleeGamepads.IsConnected(6) && MeleeGamepads.IsPresent(6) && MeleeGamepads.ConnectedMask == Bits(0, 1, 7), "removed: the DualSense stops playing at once but is still listed");
	}

	// ------------------------------------------------------------------ the 8BitDo Ultimate in Switch mode

	static void SwitchMode()
	{
		var d = new Desk();
		d.XInput[0] = "Xbox";
		d.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		d.Fna[0] = "Xbox@s";
		d.Views["Xbox@s"] = XUser(0, 21);
		// the 8BitDo Ultimate in Switch mode presents a Switch Pro Controller (057E:2009) to SDL's HIDAPI and nothing to XInput
		d.Fna[1] = "BitDoSwitch";
		d.Views["BitDoSwitch"] = Hid(22, "057e2009");
		d.Guid["BitDoSwitch"] = SwitchProGuid;
		d.Ticks(2);
		Check(MeleeGamepads.PresentMask == Bits(0, 5) && MeleeGamepads.ConnectedMask == Bits(0), "switch mode: the 8BitDo (Switch mode) is its own entry beside XInput's Xbox, and does not play yet");
		PadIdentity id = MeleeGamepads.IdentityOf(5);
		Check(id.IsNintendo && ControllerKinds.Of(id).Family == ControllerFamily.Switch, "switch mode: it is a Nintendo (Switch) controller, so it keeps its own letters");
		d.OpenScreen();
		d.PressA("BitDoSwitch", 5);
		Check(d.Slots.SlotOf(d.Device(5)) == 1, "switch mode: its printed A (the right button, B for the layout) takes P2");
		d.Held["BitDoSwitch"] = GamepadButtons.A;
		d.Ticks();
		Check(MeleeGamepads.IsConnected(5) && (MeleeGamepads.Get(5).Buttons & GamepadButtons.A) != 0, "switch mode: once assigned it plays");

		// the same 8BitDo in XInput mode is one entry through XInput (its SDL view XInput#1 is no entry)
		var x = new Desk();
		x.XInput[0] = "Xbox";
		x.XInput[1] = "BitDo";
		x.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		x.XIds["BitDo"] = (0x2DC8, 0x3106, 0);
		x.Fna[0] = "Xbox@s";
		x.Fna[1] = "BitDo@s";
		x.Views["Xbox@s"] = XUser(0, 31);
		x.Views["BitDo@s"] = XUser(1, 32);
		x.Ticks(2);
		Check(MeleeGamepads.PresentMask == Bits(0, 1) && MeleeGamepads.ConnectedMask == Bits(0, 1), "xinput mode: the 8BitDo in XInput mode is one entry read through XInput, as the old reader had it");
	}

	// ------------------------------------------------------------------ the GameCube adapter (two ports)

	static void GameCubeAdapter()
	{
		var d = new Desk();
		d.Fna[0] = "GC1";
		d.Fna[1] = "GC2";
		d.Views["GC1"] = Hid(41, "057e0337");
		d.Views["GC2"] = Hid(42, "057e0337");
		d.Guid["GC1"] = d.Guid["GC2"] = GameCubeGuid;
		d.Ticks(1);
		Check(MeleeGamepads.Route == GamepadRoute.Fna && MeleeGamepads.ConnectedMask == Bits(0, 1), "gamecube: two ports of one adapter are two controllers, at the first read (SDL says they are its own: no wait for XInput)");
		Check(d.Device(0) != 0 && d.Device(1) != 0 && d.Device(0) != d.Device(1), "gamecube: ... two devices though they share the adapter's ids");
		long gc2 = d.Device(1);
		d.Fna[0] = null;
		d.Ticks(2);
		Check(MeleeGamepads.ConnectedMask == Bits(1) && d.Device(1) == gc2, "gamecube: unplugging port 1 does not touch port 2's device");
		// an Xbox plugs into XInput: SDL's GameCube pad leaves the primary list and sits beside it, the same device
		d.XInput[0] = "Xbox";
		d.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		d.Fna[0] = "Xbox@s";
		d.Views["Xbox@s"] = XUser(0, 43);
		d.Ticks(2);
		Check(MeleeGamepads.Route == GamepadRoute.XInput && MeleeGamepads.PresentMask == Bits(0, 5) && d.Device(5) == gc2 && MeleeGamepads.ConnectedMask == Bits(0),
			"gamecube: when an XInput pad appears the adapter's pad sits beside XInput's list with the SAME device number, unassigned");
		d.XInput[0] = null;
		d.Fna[0] = null;
		d.Ticks(2);
		Check(MeleeGamepads.Route == GamepadRoute.Fna && MeleeGamepads.ConnectedMask == Bits(1) && d.Device(1) == gc2,
			"gamecube: XInput's last pad gone: the adapter's pad is the primary list again (as before), the same device");
	}

	// ------------------------------------------------------------------ Steam Input ON

	static string Steam(params (int slot, string name, string type, string vidpid, int handle)[] slots)
	{
		var sb = new System.Text.StringBuilder();
		foreach (var s in slots)
			sb.Append($"[slot {s.slot}]\r\nname={s.name}\r\nVID=0x{s.vidpid.Substring(0, 4)}\r\nPID=0x{s.vidpid.Substring(4)}\r\ntype={s.type}\r\nhandle={s.handle}\r\n");
		return sb.ToString();
	}

	/// <summary>The user's room with Steam Input ON for every controller: four Steam virtual pads on XInput, and SDL's four views of them (XInput#0..3).</summary>
	static void SteamRoom()
	{
		var d = new Desk();
		d.SteamFile = Steam((0, "Xbox One Controller", "xboxone", "045e02ff", 11), (1, "DualSense", "ps5", "054c0ce6", 12),
			(2, "8BitDo Ultimate", "switchpro", "057e2009", 13), (3, "GameCube Controller", "gamecube", "057e0337", 14));
		string[] names = { "SteamXbox", "SteamDS", "SteamBitDo", "SteamGC" };
		for (int i = 0; i < 4; i++)
		{
			d.XInput[i] = names[i];
			d.XIds[names[i]] = (0x28DE, 0x11FF, (uint)i);
			d.Fna[i] = names[i] + "@s";
			d.Views[names[i] + "@s"] = XUser(i, 160 + i);
		}
		d.Ticks(3);
		Check(MeleeGamepads.PresentMask == Bits(0, 1, 2, 3) && MeleeGamepads.ConnectedMask == Bits(0, 1, 2, 3) && MeleeGamepads.Route == GamepadRoute.XInput,
			"steam room: Steam Input on for all four: four virtual pads, SDL's four views of them are no entries");
		Check(ControllerKinds.Of(MeleeGamepads.IdentityOf(0)).Label == "Xbox Controller (Steam)" && ControllerKinds.Of(MeleeGamepads.IdentityOf(1)).Label == "DualSense (Steam)"
		      && ControllerKinds.Of(MeleeGamepads.IdentityOf(2)).Label == "Switch Pro Controller (Steam)" && ControllerKinds.Of(MeleeGamepads.IdentityOf(3)).Label == "GameCube Controller (Steam)"
		      && MeleeGamepads.IdentityOf(3).IsGameCube && MeleeGamepads.IdentityOf(2).IsNintendo,
			"steam room: each card names the real controller behind Steam's pad");
		var devices = new HashSet<long> { d.Device(0), d.Device(1), d.Device(2), d.Device(3) };
		Check(devices.Count == 4 && ControllerSlots.ProvenTwin(MeleeGamepads.Devices, 0) < 0 && ControllerSlots.ProvenTwin(MeleeGamepads.Devices, 3) < 0,
			"steam room: four devices, nobody's copy");
	}

	static void SteamInput()
	{
		SteamRoom();
		// Steam Input ON, the physical pads hidden from SDL: two Steam virtual pads on XInput and SDL's views of them (XInput#0, XInput#1)
		var d = new Desk();
		d.SteamFile = Steam((0, "Xbox One Controller", "xboxone", "045e02ff", 11), (1, "DualSense", "ps5", "054c0ce6", 12));
		d.XInput[0] = "XboxV";
		d.XInput[1] = "DSV";
		d.XIds["XboxV"] = (0x28DE, 0x11FF, 0);
		d.XIds["DSV"] = (0x28DE, 0x11FF, 1);
		d.Fna[0] = "XboxV@s";
		d.Fna[1] = "DSV@s";
		d.Views["XboxV@s"] = XUser(0, 51);
		d.Views["DSV@s"] = XUser(1, 52);
		d.Ticks(3);
		Check(MeleeGamepads.PresentMask == Bits(0, 1) && MeleeGamepads.ConnectedMask == Bits(0, 1), "steam on: Steam's two virtual pads are two entries, zero SDL entries (the views of them are XInput's)");
		Check(ControllerKinds.Of(MeleeGamepads.IdentityOf(1)).Label == "DualSense (Steam)" && MeleeGamepads.IdentityOf(0).IsSteamVirtual, "steam on: the cards say which one is which");

		// Steam Input ON but the physical DualSense still visible to SDL: the file proves its virtual pad is the same controller
		d.Fna[2] = "DualSense";
		d.Views["DualSense"] = Hid(53, "054c0ce6");
		d.Guid["DualSense"] = DualSenseGuid;
		d.Ticks(3);
		Check(MeleeGamepads.PresentMask == Bits(0, 1, 6), "twin: the physical DualSense SDL still shows is an entry beside XInput's list");
		Check(ControllerSlots.ProvenTwin(MeleeGamepads.Devices, 6) == 1 && ControllerSlots.ProvenTwin(MeleeGamepads.Devices, 1) == 6, "twin: Steam's file proves entry 6 and the virtual pad 1 are one controller");
		d.OpenScreen();
		d.PressA("DSV", 1);
		Check(d.Slots.SlotOf(d.Device(1)) == 1, "twin: A on Steam's virtual pad takes P2");
		d.PressA("DualSense", 6);
		Check(d.Slots.SlotOf(d.Device(6)) < 0 && d.Slots.SlotOf(d.Device(1)) == 1, "twin: ... and A on the physical DualSense cannot take a second slot (one controller, one player)");
		Check(!MeleeGamepads.IsConnected(6), "twin: ... so the physical entry does not play");

		// the other way round: the physical one first
		var e = new Desk();
		e.SteamFile = d.SteamFile;
		e.XInput[0] = "XboxV";
		e.XInput[1] = "DSV";
		e.XIds["XboxV"] = (0x28DE, 0x11FF, 0);
		e.XIds["DSV"] = (0x28DE, 0x11FF, 1);
		e.Fna[0] = "XboxV@s";
		e.Fna[1] = "DSV@s";
		e.Fna[2] = "DualSense";
		e.Views["XboxV@s"] = XUser(0, 61);
		e.Views["DSV@s"] = XUser(1, 62);
		e.Views["DualSense"] = Hid(63, "054c0ce6");
		e.Guid["DualSense"] = DualSenseGuid;
		e.Ticks(3);
		e.OpenScreen();
		e.PressA("DualSense", 6);
		Check(e.Slots.SlotOf(e.Device(6)) == 1, "twin: the physical DualSense takes P2 when it asks first");
		e.PressA("DSV", 1);
		Check(e.Slots.SlotOf(e.Device(1)) < 0 && e.Slots.SlotOf(e.Device(6)) == 1, "twin: ... and then Steam's copy of it takes nothing");

		// Steam's virtual pad seen by SDL as a device of its own (HIDAPI, no XInput path, no IG_): its ids say it is Steam's virtual XInput pad
		var v = new Desk();
		v.SteamFile = d.SteamFile;
		v.XInput[0] = "XboxV";
		v.XIds["XboxV"] = (0x28DE, 0x11FF, 0);
		v.Fna[0] = "XboxV@s";
		v.Views["XboxV@s"] = SdlView.From(@"\?\hid#vid_28de&pid_11ff#7&2f4e8a1&0&0000", 'h', 64, 0x28DE, 0x11FF);
		v.Ticks(3);
		Check(MeleeGamepads.PresentMask == Bits(0), "steam virtual: SDL's view of Steam's virtual pad, whatever its path, is XInput's pad and no entry of its own (dr-steam-virtual)");

		// a Steam virtual pad whose real controller the file does not name: not proven, both may join (P1 removes the duplicate)
		var u = new Desk();
		u.XInput[0] = "XboxV";
		u.XIds["XboxV"] = (0x28DE, 0x11FF, 9);
		u.Fna[0] = "XboxV@s";
		u.Views["XboxV@s"] = XUser(0, 71);
		u.Fna[2] = "DualSense";
		u.Views["DualSense"] = Hid(72, "054c0ce6");
		u.Guid["DualSense"] = DualSenseGuid;
		u.Ticks(3);
		Check(ControllerSlots.ProvenTwin(MeleeGamepads.Devices, 6) < 0, "unproven: a Steam pad whose model the file does not name is nobody's copy");
		u.OpenScreen();
		u.PressA("XboxV", 0);
		u.PressA("DualSense", 6);
		Check(u.Slots.SlotOf(u.Device(0)) == 0 && u.Slots.SlotOf(u.Device(6)) == 1, "unproven: an entry nothing proves a copy is its own controller and may join");
	}

	// ------------------------------------------------------------------ a real second Xbox

	static void TwoXboxes()
	{
		var d = new Desk();
		d.XInput[0] = "XboxA";
		d.XInput[1] = "XboxB";
		d.XIds["XboxA"] = (0x045E, 0x02FF, 0);
		d.XIds["XboxB"] = (0x045E, 0x02FF, 0);
		d.Fna[0] = "XboxA@s";
		d.Fna[1] = "XboxB@s";
		d.Views["XboxA@s"] = XUser(0, 81);
		d.Views["XboxB@s"] = XUser(1, 82);
		d.Ticks(3);
		Check(MeleeGamepads.PresentMask == Bits(0, 1) && d.Device(0) != d.Device(1), "two xboxes: two real pads of one model are two entries (their SDL views are XInput's, not entries)");
		d.OpenScreen();
		d.PressA("XboxB", 1);
		Check(d.Slots.SlotOf(d.Device(1)) == 1 && d.Slots.SlotOf(d.Device(0)) == 0, "two xboxes: the second Xbox joins P2 with its own A");
		// pressing the same buttons never merges them
		d.Held["XboxA"] = GamepadButtons.A;
		d.Held["XboxB"] = GamepadButtons.A;
		d.Ticks(5);
		Check(MeleeGamepads.PresentMask == Bits(0, 1) && ControllerSlots.ProvenTwin(MeleeGamepads.Devices, 0) < 0, "two xboxes: pressing the same buttons together merges nothing");
	}

	// ------------------------------------------------------------------ "XInput#n": the user is asked at once; no timer ever admits it

	static void NamedUserAskedAtOnce()
	{
		var d = new Desk();
		d.XInput[0] = "Xbox";
		d.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		d.XIds["BitDo"] = (0x2DC8, 0x3106, 0);
		d.Fna[0] = "Xbox@s";
		d.Views["Xbox@s"] = XUser(0, 91);
		d.Ticks(4);   // XInput user 1 is empty: asked again only every 500 ms
		Check(MeleeGamepads.ConnectedMask == Bits(0), "named user: setup, one pad");
		// the 8BitDo is plugged in; SDL (event driven) shows it as XInput#1 at once, XInput's own recheck of user 1 is up to 500 ms away
		d.XInput[1] = "BitDo";
		d.Fna[1] = "BitDo@s";
		d.Views["BitDo@s"] = XUser(1, 92);
		int before = d.XReads[1];
		d.Ticks(1);
		Check(MeleeGamepads.IsConnected(1) && d.XReads[1] == before + 1, "named user: SDL names XInput user 1, so user 1 is asked at once: the pad plays in the very next read (dr-ask-named)");

		// the old throttle without SDL's word (control): the pad waits for the recheck
		var c = new Desk { Bridge = false };
		c.XInput[0] = "Xbox";
		c.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		c.XIds["BitDo"] = (0x2DC8, 0x3106, 0);
		c.Ticks(4);
		c.XInput[1] = "BitDo";
		c.Ticks(1);
		Check(!MeleeGamepads.IsConnected(1), "named user (control): without SDL's word user 1 waits for its recheck, as it always did");

		// a name nobody backs: XInput#2 with no XInput user 2, for as long as you like, is never an entry (no timer admits it)
		var g = new Desk();
		g.XInput[0] = "Xbox";
		g.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		g.Fna[0] = "Xbox@s";
		g.Fna[2] = "Ghost@s";
		g.Views["Xbox@s"] = XUser(0, 93);
		g.Views["Ghost@s"] = XUser(2, 94);
		g.Ticks(2000, 20);   // 40 seconds
		Check(MeleeGamepads.PresentMask == Bits(0) && g.Device(6) == 0 && g.Device(2) == 0, "ghost: SDL's XInput#2 with no XInput user 2 is no entry, however long it stays");
		// and with no XInput pad at all: nothing plays, nothing waits, nothing is admitted by a timer
		var h = new Desk();
		h.Fna[2] = "Ghost@s";
		h.Views["Ghost@s"] = XUser(2, 95);
		h.Ticks(1500, 20);
		Check(MeleeGamepads.PresentMask == 0 && MeleeGamepads.Route == GamepadRoute.None && MeleeGamepads.ConnectedMask == 0,
			"ghost: ... alone, 30 s later it is still nothing: a view SDL proves is XInput's is never taken over by a timeout");
		// XInput answers for it later: now it is an entry, through XInput
		h.XInput[2] = "Late";
		h.XIds["Late"] = (0x045E, 0x02FF, 0);
		h.Ticks(5);   // a named user that did not answer is asked again every 50 ms
		Check(MeleeGamepads.IsConnected(2) && MeleeGamepads.Route == GamepadRoute.XInput && MeleeGamepads.PresentMask == Bits(2), "ghost: when XInput answers for user 2 it is that pad, read through XInput");
	}

	// ------------------------------------------------------------------ an XInput device by interface (IG_), user not named

	static void InterfaceView()
	{
		var d = new Desk();
		d.XInput[0] = "Xbox";
		d.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		d.Fna[0] = "Xbox@r";
		d.Views["Xbox@r"] = Interface(101);
		d.Ticks(3);
		Check(MeleeGamepads.PresentMask == Bits(0), "interface: SDL's view of an XInput pad by its IG_ interface is no entry of its own");
		// the XInput pad SDL names this way is plugged in before XInput's recheck would find it
		var e = new Desk();
		e.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		e.Ticks(3);
		e.XInput[0] = "Xbox";
		e.Fna[0] = "Xbox@r";
		e.Views["Xbox@r"] = Interface(102);
		int ticks = 0;
		while (!MeleeGamepads.IsConnected(0) && ticks < 20)
		{
			e.Ticks(1);
			ticks++;
		}
		Check(MeleeGamepads.IsConnected(0) && ticks <= 1, "interface: SDL shows an XInput device the list lacks: every user is asked at once, not after the 500 ms recheck (" + ticks + " reads)");
		// a second IG_ view with no second XInput pad: still nothing (the XInput API lists every XInput device of the first four)
		var f = new Desk();
		f.XInput[0] = "Xbox";
		f.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		f.Fna[0] = "Xbox@r";
		f.Fna[1] = "Ghost@r";
		f.Views["Xbox@r"] = Interface(103);
		f.Views["Ghost@r"] = Interface(104);
		f.Ticks(60);
		Check(MeleeGamepads.PresentMask == Bits(0), "interface: an IG_ view XInput does not list is not played with (documented limit: a fifth XInput device)");
	}

	// ------------------------------------------------------------------ hot-plug

	static void HotPlug()
	{
		var d = new Desk();
		d.XInput[0] = "Xbox";
		d.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		d.Fna[0] = "Xbox@s";
		d.Views["Xbox@s"] = XUser(0, 111);
		d.Ticks(4);
		long xbox = d.Device(0);
		d.OpenScreen();
		Check(d.Slots.DeviceOf(0) == xbox, "hot-plug: P1 is the Xbox");
		// a DualSense is plugged in during the session
		d.Fna[1] = "DualSense";
		d.Views["DualSense"] = Hid(112, "054c0ce6");
		d.Guid["DualSense"] = DualSenseGuid;
		d.Ticks(1);
		d.StepScreen();
		Check(d.Device(0) == xbox && MeleeGamepads.ConnectedMask == Bits(0) && MeleeGamepads.PresentMask == Bits(0, 5) && d.Slots.DeviceOf(0) == xbox && d.Slots.DeviceOf(1) == 0,
			"hot-plug: the DualSense appears at the first read as a joinable entry; P1 keeps the Xbox, nobody is seated");
		d.PressA("DualSense", 5);
		long ds = d.Device(5);
		Check(d.Slots.SlotOf(ds) == 1 && MeleeGamepads.IsConnected(5), "hot-plug: it joins P2 with its own A");
		// it is unplugged: the slot waits; plugged in again it is a NEW device (a new instance) and takes nothing by itself
		d.Fna[1] = null;
		d.Ticks(2);
		d.StepScreen();
		Check(d.Slots.StateOf(1, MeleeGamepads.Devices) == ControllerSlots.SlotState.Gone && !MeleeGamepads.IsPresent(5), "hot-plug: unplugged, P2 waits");
		d.Fna[1] = "DualSense";
		d.Views["DualSense"] = Hid(113, "054c0ce6");
		d.Ticks(2);
		d.StepScreen();
		Check(d.Device(5) != ds && d.Device(5) != 0 && d.Slots.SlotOf(d.Device(5)) < 0 && !MeleeGamepads.IsConnected(5),
			"hot-plug: plugged in again it is a new device that holds no slot (SDL's new instance: nothing gives it the old slot)");
		d.PressA("DualSense", 5);
		Check(d.Slots.SlotOf(d.Device(5)) == 1, "hot-plug: its A fills the slot that waits for it");
		// the Xbox leaves while P2's DualSense plays: the DualSense is not touched
		d.XInput[0] = null;
		d.Fna[0] = null;
		d.Ticks(3);
		Check(MeleeGamepads.Route == GamepadRoute.Fna && d.Device(1) == d.Slots.DeviceOf(1) && MeleeGamepads.IsConnected(1),
			"hot-plug: XInput's pad gone, the DualSense that holds P2 is the primary list now with the same device");
	}

	// ------------------------------------------------------------------ the list switches reader: SDL's pad changes index, not device

	static void FlipKeepsDevices()
	{
		// P1 plays a DualSense through SDL alone (index 0); the player never opened the Controllers screen.
		var d = new Desk();
		d.Fna[0] = "DualSense";
		d.Views["DualSense"] = Hid(121, "054c0ce6");
		d.Guid["DualSense"] = DualSenseGuid;
		d.Ticks(1);
		Check(MeleeGamepads.ConnectedMask == Bits(0) && MeleeGamepads.Route == GamepadRoute.Fna, "flip: SDL alone is the primary list, from the first read");
		long ds = d.Device(0);
		d.OpenScreen();
		Check(d.Slots.DeviceOf(0) == ds && d.Slots.P1Auto, "flip: P1 by default is the DualSense");
		// an Xbox is plugged into XInput: XInput's list takes the primary list, SDL's pad moves beside it
		d.XInput[0] = "Xbox";
		d.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		d.Fna[1] = "Xbox@s";
		d.Views["Xbox@s"] = XUser(0, 122);
		d.Ticks(2);
		d.StepScreen();
		Check(d.Device(4) == ds && d.Slots.DeviceOf(0) == ds && d.Slots.IndexOfSlot(0, MeleeGamepads.Devices) == 4,
			"flip: the DualSense keeps its device (SDL's instance) and its P1 slot at index 4; the Xbox is a new device on index 0");
		Check(MeleeGamepads.IsConnected(4) && MeleeGamepads.ConnectedMask == Bits(0, 4), "flip: P1's DualSense is admitted by its slot (it plays), the Xbox is XInput's list");
		// and back
		d.XInput[0] = null;
		d.Fna[1] = null;
		d.Ticks(2);
		d.StepScreen();
		Check(d.Device(0) == ds && d.Slots.IndexOfSlot(0, MeleeGamepads.Devices) == 0 && MeleeGamepads.ConnectedMask == Bits(0), "flip: the Xbox gone, the DualSense is index 0 again, the same device, still P1");
	}

	// ------------------------------------------------------------------ SDL cannot be asked: the old rule

	static void NoBridge()
	{
		// SDL's answers unavailable (the bridge is missing): every FNA view is unknown, so none is listed beside XInput's list (the old reader, hidden)
		var d = UsersRoom();
		d.Bridge = false;
		d.Ticks(3);
		Check(MeleeGamepads.PresentMask == Bits(0, 1) && MeleeGamepads.ConnectedMask == Bits(0, 1), "no bridge: without SDL's word nothing is added beside XInput's list (the old single path)");
		// ... and with no XInput pad the old wait for XInput applies, then SDL's controllers are accepted
		var e = new Desk { Bridge = false };
		e.Fna[0] = "DualSense";
		e.Guid["DualSense"] = DualSenseGuid;
		e.Ticks(20, 16);   // 320 ms
		Check(MeleeGamepads.ConnectedMask == 0, "no bridge: an unknown SDL controller waits for XInput to explain it (the old rule), 320 ms");
		e.Ticks(20, 16);   // 640 ms
		Check(MeleeGamepads.ConnectedMask == Bits(0) && MeleeGamepads.Route == GamepadRoute.Fna, "no bridge: ... and is accepted as SDL-only after the old grace");
		// with SDL's word there is no wait at all
		var f = new Desk();
		f.Fna[0] = "DualSense";
		f.Views["DualSense"] = Hid(131, "054c0ce6");
		f.Guid["DualSense"] = DualSenseGuid;
		f.Ticks(1);
		Check(MeleeGamepads.ConnectedMask == Bits(0), "bridge: SDL says it is its own device: it plays at the first read, no wait for XInput");
	}

	static void NoXInputAtAll()
	{
		var d = new Desk { XInputAvailable = false };
		d.Fna[0] = "Xbox@s";
		d.Fna[1] = "DualSense";
		d.Views["Xbox@s"] = XUser(0, 141);
		d.Views["DualSense"] = Hid(142, "054c0ce6");
		d.Guid["DualSense"] = DualSenseGuid;
		d.Ticks(1);
		Check(MeleeGamepads.Route == GamepadRoute.Fna && MeleeGamepads.ConnectedMask == Bits(0, 1) && MeleeGamepads.PresentMask == Bits(0, 1),
			"no xinput: a machine without XInput reads everything through SDL, the \"XInput#0\" view included (there is nothing else to read it with)");
	}

	// ------------------------------------------------------------------ an unassigned entry drives nothing

	sealed class SlotPorts : MeleeMatchSetup.IPortSlots
	{
		readonly ControllerSlots _s;
		public SlotPorts(ControllerSlots s) => _s = s;
		public long Version => _s.Explicit ? _s.Version : 0;
		public int IndexOf(int slot) => _s.IndexOfSlot(slot, MeleeGamepads.Devices);
		public long PlayerOf(int slot) => _s.PlayerOf(slot);
		public object Save() => _s.Save();
		public void Load(object saved) => _s.Load(saved as ControllerSlots.Memory);
		public void Assigned(int port, int index) => _s.Put(port, index >= 0 ? MeleeGamepads.DeviceAt(index) : 0);
	}

	static void Unassigned()
	{
		var d = UsersRoom();
		d.Ticks(3);
		MeleeMatchSetup.Slots = new SlotPorts(d.Slots);
		try
		{
			// the match setup built before anybody chose: the automatic rules see XInput's two pads only
			var setup = new MeleeMatchSetup(1920, 1080, false, MeleeGamepads.ConnectedMask);
			Check(setup.KindOf(0) == PortKind.Human && setup.PadOf(0) == 0 && setup.KindOf(1) == PortKind.Human && setup.PadOf(1) == 1
			      && setup.KindOf(2) == PortKind.Closed && setup.KindOf(3) == PortKind.Closed, "setup: SDL's DualSense and GameCube pads open no port by themselves");
			Check(!setup.Refresh(MeleeGamepads.ConnectedMask) && !setup.Refresh(MeleeGamepads.PresentMask), "setup: not on a refresh either, even handed the whole inventory");
			Check(MeleeMatchSetup.ResolveLocalPad(setup, 0) == 0 && setup.ParticipantCount == 2, "setup: P1 reads the Xbox");
			d.Held["DualSense"] = GamepadButtons.A;
			d.Held["GameCube"] = GamepadButtons.A;
			d.Ticks(5);
			Check(setup.ReadSample(2).Buttons == GamepadButtons.None && setup.ReadSample(3).Buttons == GamepadButtons.None && !setup.Refresh(MeleeGamepads.ConnectedMask),
				"setup: pressing A on an unassigned entry changes nothing");
			d.Held.Clear();
			// the player joins the DualSense on the Controllers screen: the ports follow the slots
			d.OpenScreen();
			d.PressA("DualSense", 6);
			setup.FollowSlots();
			Check(setup.KindOf(1) == PortKind.Human && setup.PadOf(1) == 6 && setup.KindOf(0) == PortKind.Human && setup.PadOf(0) == 0 && setup.KindOf(2) == PortKind.Closed,
				"setup: the slots are in charge: P2 is Human on the DualSense (index 6), P1 on the Xbox, the others closed");
			d.Held["DualSense"] = GamepadButtons.B;
			d.Ticks();
			Check((setup.ReadSample(1).Buttons & GamepadButtons.B) != 0 && setup.ParticipantCount == 2 && setup.ArenaRules,
				"setup: P2's fighter reads the DualSense");
			d.Held.Clear();
			// CSS: the hand of P2 is the DualSense (index 6); the unassigned GameCube is not a free controller
			var padOf = new[] { setup.PadOf(0), setup.PadOf(1), setup.PadOf(2), setup.PadOf(3) };
			int[] hands = CssInput.Hands(padOf, MeleeMatchSetup.ResolveLocalPad(setup, 0), MeleeGamepads.ConnectedMask, out int free);
			Check(hands[0] == 0 && hands[1] == 6 && hands[2] < 0 && free == Bits(1) && (free & Bits(7)) == 0, "select screen: P2's hand is the DualSense; the unassigned GameCube is not a free controller; the Xbox 8BitDo is free (" + Convert.ToString(free, 2) + ")");
			// the player removes P2: the port closes, the DualSense plays no more
			d.Slots.Remove(1);
			setup.FollowSlots();
			Check(setup.KindOf(1) == PortKind.Closed && setup.ReadSample(1).Buttons == GamepadButtons.None && !MeleeGamepads.IsConnected(6),
				"setup: removed, the port closes and the DualSense plays no more");
		}
		finally
		{
			MeleeMatchSetup.Slots = null;
		}
	}

	// ------------------------------------------------------------------ round 2 (Sol S1): admission belongs to the DEVICE, not to the index range it sits in

	static Desk XboxAndDualSense()
	{
		var d = new Desk();
		d.XInput[0] = "Xbox";
		d.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		d.Fna[0] = "Xbox@s";
		d.Views["Xbox@s"] = XUser(0, 201);
		d.Fna[1] = "DualSense";
		d.Views["DualSense"] = Hid(202, "054c0ce6");
		d.Guid["DualSense"] = DualSenseGuid;
		d.Ticks(3);
		return d;
	}

	static void Admission()
	{
		// the slots are in charge (the Xbox was assigned); the DualSense sits beside XInput's list, unassigned
		var d = XboxAndDualSense();
		d.OpenScreen();
		d.Slots.Remove(0);
		d.PressA("Xbox", 0);
		long ds = d.Device(5);
		Check(d.Slots.Explicit && d.Slots.SlotOf(d.Device(0)) == 0 && d.Slots.SlotOf(ds) < 0 && !MeleeGamepads.IsConnected(5), "S1: the Xbox is assigned, the DualSense is not and does not play");
		// the last XInput pad leaves: SDL's own devices become the primary list, but the DualSense never joined
		d.XInput[0] = null;
		d.Fna[0] = null;
		d.Held["DualSense"] = GamepadButtons.A | GamepadButtons.Start | GamepadButtons.LeftShoulder;
		d.Ticks(3);   // nobody looks at the Controllers screen: the DualSense presses, nothing listens
		Check(MeleeGamepads.Route == GamepadRoute.Fna && MeleeGamepads.PresentMask == Bits(1) && d.Device(1) == ds, "S1: the DualSense is the primary list now, with its device");
		Check(!MeleeGamepads.IsConnected(1) && MeleeGamepads.ConnectedMask == 0 && MeleeGamepads.Get(1).Buttons == GamepadButtons.None && MeleeGamepads.Resolve(0) < 0,
			"S1: ... and still does nothing: no menu, no fighter reads it (it was never assigned)");
		d.Held.Clear();
		d.Ticks();
		// it joins: now it plays
		d.PressA("DualSense", 1);
		Check(d.Slots.SlotOf(ds) >= 0 && MeleeGamepads.IsConnected(1), "S1: A on the Controllers screen assigns it and it plays");

		// the default P1 rule: nothing was ever assigned, the Xbox is P1 by default; the Xbox leaves, the DualSense becomes P1
		var e = XboxAndDualSense();
		e.OpenScreen();
		long eds = e.Device(5);
		e.XInput[0] = null;
		e.Fna[0] = null;
		e.Ticks(2);
		Check(!MeleeGamepads.IsConnected(1) && MeleeGamepads.ConnectedMask == 0, "S1 default P1: before P1's rule runs, the DualSense (born beside XInput's list) is not published");
		e.Slots.Update(MeleeGamepads.Devices, MeleeGamepads.PresentMask, MeleeGamepads.Resolve(0));
		Check(e.Slots.DeviceOf(0) == eds && MeleeGamepads.IsConnected(1), "S1 default P1: ... the default P1 rule gives it P1's slot, and then it plays");

		// SDL alone (the old single path), nobody touched the slots: every SDL pad plays as before
		var f = new Desk();
		f.Fna[0] = "PadA";
		f.Fna[1] = "PadB";
		f.Views["PadA"] = Hid(211, "054c0ce6");
		f.Views["PadB"] = Hid(212, "054c0ce6");
		f.Guid["PadA"] = f.Guid["PadB"] = DualSenseGuid;
		f.Ticks(2);
		Check(MeleeGamepads.ConnectedMask == Bits(0, 1), "S1 single path: two SDL pads born on the primary list play without a slot while the slots are not in charge, as before");
		f.OpenScreen();
		// the same pads once the slots are in charge: only the assigned play
		f.Slots.Remove(0);
		f.StepScreen();
		Check(MeleeGamepads.ConnectedMask == 0, "S1 single path: ... once the player changed the slots, a pad plays only while it holds one");
		f.PressA("PadA", 0);
		Check(MeleeGamepads.ConnectedMask == Bits(0) && f.Slots.SlotOf(f.Device(1)) < 0, "S1 single path: ... the pad that joined plays, the other still does not");

		// a pad born beside XInput's list never gets the old rule, in any session
		var g = XboxAndDualSense();
		g.XInput[0] = null;
		g.Fna[0] = null;
		g.Ticks(2);
		Check(!MeleeGamepads.IsConnected(1), "S1: a pad born beside XInput's list does not get the old rule when the list empties");

		// round 3 (Sol S1, the bridge): SDL stops answering AFTER the slots took charge, so SDL's reads carry no key; an unassigned pad still plays nothing
		var h = new Desk();
		h.Fna[0] = "PadA";
		h.Fna[1] = "PadB";
		h.Views["PadA"] = Hid(251, "054c0ce6");
		h.Views["PadB"] = Hid(252, "054c0ce6");
		h.Guid["PadA"] = h.Guid["PadB"] = DualSenseGuid;
		h.Ticks(2);
		h.OpenScreen();
		h.Slots.Remove(0);
		h.PressA("PadA", 0);
		long padA = h.Device(0), padB = h.Device(1);
		Check(h.Slots.Explicit && MeleeGamepads.ConnectedMask == Bits(0), "S1 bridge: setup, the slots are in charge, pad A is assigned, pad B is not");
		h.Bridge = false;
		h.Ticks(60);   // 960 ms: past the old rule's 500 ms wait, SDL's pads are accepted without a key
		h.Held["PadB"] = GamepadButtons.A | GamepadButtons.Start | GamepadButtons.B;
		h.Ticks(2);
		Check(MeleeGamepads.Route == GamepadRoute.Fna && MeleeGamepads.PresentMask == Bits(0, 1) && h.Device(0) == padA && h.Device(1) == padB,
			"S1 bridge: ... both pads are listed again without SDL's word, with their devices");
		Check(MeleeGamepads.ConnectedMask == Bits(0) && !MeleeGamepads.IsConnected(1) && MeleeGamepads.Get(1).Buttons == GamepadButtons.None && MeleeGamepads.Resolve(1) == 0,
			"S1 bridge: ... pad B, unassigned, drives no menu and no fighter while SDL cannot be asked; pad A, assigned, plays (dr-keyless)");
		h.Held.Clear();
		h.Bridge = true;
		h.Ticks(2);
		Check(MeleeGamepads.ConnectedMask == Bits(0), "S1 bridge: ... and when SDL answers again nothing changed");
		// a pad that appeared beside XInput's list and has no key either: never the old rule
		var k = XboxAndDualSense();
		k.XInput[0] = null;
		k.Fna[0] = null;
		k.Bridge = false;
		k.Ticks(60);
		Check(MeleeGamepads.PresentMask == Bits(1) && !MeleeGamepads.IsConnected(1), "S1 bridge: a pad born beside XInput's list, listed without a key, is still nobody's until it joins");
		// the old single path, no assignment ever made, the bridge down: as before (the pad plays)
		var n = new Desk { Bridge = false };
		n.Fna[0] = "PadA";
		n.Guid["PadA"] = DualSenseGuid;
		n.Ticks(60);
		Check(MeleeGamepads.ConnectedMask == Bits(0), "S1 bridge: ... while nobody assigned anything and SDL never answered, the old rule still lets a lone SDL pad play");
	}

	// ------------------------------------------------------------------ round 2 (Sol S3): a read in which SDL could not be asked does not orphan a slot

	static void BridgeGlitch()
	{
		var d = XboxAndDualSense();
		d.OpenScreen();
		d.PressA("DualSense", 5);
		long ds = d.Device(5);
		Check(d.Slots.SlotOf(ds) == 1 && MeleeGamepads.IsConnected(5), "S3: setup, the DualSense holds P2");
		// SDL cannot be asked for a while (the bridge fails); the pad never disconnected
		d.Bridge = false;
		d.Ticks(40);
		d.StepScreen();
		Check(!MeleeGamepads.IsPresent(5) && d.Slots.StateOf(1, MeleeGamepads.Devices) == ControllerSlots.SlotState.Gone, "S3: while SDL cannot be asked the pad is not listed and P2 waits");
		d.Bridge = true;
		d.Ticks(1);
		d.StepScreen();
		Check(d.Device(5) == ds && d.Slots.SlotOf(ds) == 1 && MeleeGamepads.IsConnected(5), "S3: when SDL answers again it is the SAME device (same instance): P2 has its pad back (dr-hold)");
		// a real replug is a new instance: never re-attached
		d.Fna[1] = null;
		d.Ticks(2);
		d.Fna[1] = "DualSense";
		d.Views["DualSense"] = Hid(203, "054c0ce6");
		d.Ticks(2);
		Check(d.Device(5) != ds && d.Slots.SlotOf(d.Device(5)) < 0, "S3: a pad unplugged and plugged in again (a new instance) is a new device and takes no slot by itself");
		// bounded: SDL silent for longer than the hold, the instance comes back as a new device
		var e = XboxAndDualSense();
		e.OpenScreen();
		e.PressA("DualSense", 5);
		long eds = e.Device(5);
		e.Bridge = false;
		e.Ticks(700, 20);   // 14 s
		e.Bridge = true;
		e.Ticks(1);
		Check(e.Device(5) != eds && e.Device(5) != 0, "S3: the hold is bounded (" + PadDeviceTracker.HoldMs / 1000 + " s)");

		// SDL alone: the bridge fails and recovers while the pad plays as P1
		var f = new Desk();
		f.Fna[0] = "DualSense";
		f.Views["DualSense"] = Hid(221, "054c0ce6");
		f.Guid["DualSense"] = DualSenseGuid;
		f.Ticks(2);
		f.OpenScreen();
		long fds = f.Device(0);
		Check(f.Slots.DeviceOf(0) == fds, "S3 single path: setup, P1 is the DualSense");
		f.Bridge = false;
		f.Ticks(40);
		f.StepScreen();
		f.Bridge = true;
		f.Ticks(2);
		f.StepScreen();
		Check(f.Device(0) == fds && f.Slots.DeviceOf(0) == fds && MeleeGamepads.IsConnected(0), "S3 single path: after the failure the same device is P1's again");
		// the pad stays listed all the time (the old rule accepted it without SDL's word): a failure of any length keeps its key, so the hold's bound does not matter
		f.Bridge = false;
		f.Ticks(700, 20);   // 14 s
		f.StepScreen();
		f.Bridge = true;
		f.Ticks(2);
		f.StepScreen();
		Check(f.Device(0) == fds && f.Slots.DeviceOf(0) == fds && MeleeGamepads.IsConnected(0), "S3 single path: ... also after a failure longer than the hold (the key follows the device that stayed listed)");
	}

	// ------------------------------------------------------------------ round 2 (Sol S2): the select screen joins a controller that does not play

	static void CssJoins()
	{
		// the pure rule
		var u = new UnassignedJoins();
		var held = new PadButton[8];
		var pair = new bool[8];
		held[5] = PadButton.A;
		u.Prime(Bits(0, 5), held, pair);
		Check(u.Step(Bits(0, 5), Bits(0), held, pair) == 0, "css join: an A held when the screen opens is not a request");
		held[5] = PadButton.None;
		u.Step(Bits(0, 5), Bits(0), held, pair);
		held[5] = PadButton.A;
		Check(u.Step(Bits(0, 5), Bits(0), held, pair) == Bits(5), "css join: a fresh A on a controller that does not play is a request");
		Check(u.Step(Bits(0, 5), Bits(0), held, pair) == 0, "css join: ... once, not while held");
		held[5] = PadButton.Start;
		Check(u.Step(Bits(0, 5), Bits(0), held, pair) == Bits(5), "css join: Start is one too");
		held[5] = PadButton.None;
		pair[5] = true;
		Check(u.Step(Bits(0, 5), Bits(0), held, pair) == Bits(5), "css join: LB + RB (or both triggers) is one, on its own edge");
		held[0] = PadButton.A;
		Check(u.Step(Bits(0, 5), Bits(0), held, pair) == 0, "css join: a controller that plays is not asked here (its own path handles it)");
		held[5] = PadButton.A;
		pair[5] = false;
		u.Step(Bits(0, 5), Bits(0, 5), held, pair);
		Check(u.Step(Bits(0, 5), Bits(0), held, pair) == 0, "css join: a press held while the controller still played is not a request when it stops playing (a player just removed)");
		held[6] = PadButton.A;
		Check(u.Step(Bits(0, 5, 6), Bits(0), held, pair) == 0, "css join: a controller seen for the first time with A held asks nothing");

		// the whole path over the real reader
		var d = XboxAndDualSense();
		d.Held["DualSense"] = GamepadButtons.A;
		d.Ticks();
		d.CssOpen();
		d.Ticks();
		Check(d.CssStep() == 0 && d.Slots.SlotOf(d.Device(5)) < 0, "css join: A held from before the screen opened joins nothing");
		d.Held.Clear();
		d.Ticks();
		d.CssStep();
		int asks = d.CssPress("DualSense", GamepadButtons.A);
		Check((asks & Bits(5)) != 0 && d.Slots.SlotOf(d.Device(5)) == 1 && MeleeGamepads.IsConnected(5), "css join: A on an SDL pad beside XInput's list (it does not play) takes P2 and it plays");

		var s = XboxAndDualSense();
		s.CssOpen();
		s.CssPress("DualSense", GamepadButtons.Start);
		Check(s.Slots.SlotOf(s.Device(5)) == 1, "css join: Start joins too");
		var l = XboxAndDualSense();
		l.CssOpen();
		l.CssPress("DualSense", GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder);
		Check(l.Slots.SlotOf(l.Device(5)) == 1, "css join: LB + RB joins too");
		var playing = XboxAndDualSense();
		playing.CssOpen();
		playing.CssPress("Xbox", GamepadButtons.A);
		Check(!playing.Slots.Explicit && playing.Slots.SlotOf(playing.Device(5)) < 0, "css join: a playing controller's A is not a join of anybody else");

		// a pad that is in the primary list but unassigned once the slots are in charge joins too
		var f = new Desk();
		f.Fna[0] = "PadA";
		f.Fna[1] = "PadB";
		f.Views["PadA"] = Hid(231, "054c0ce6");
		f.Views["PadB"] = Hid(232, "054c0ce6");
		f.Guid["PadA"] = f.Guid["PadB"] = DualSenseGuid;
		f.Ticks(2);
		f.OpenScreen();
		f.Slots.Remove(0);
		f.StepScreen();
		f.CssOpen();
		f.CssPress("PadB", GamepadButtons.A);
		Check(f.Slots.SlotOf(f.Device(1)) == 1 && MeleeGamepads.ConnectedMask == Bits(1), "css join: slots in charge, an unassigned SDL pad of the primary list joins from the select screen (P2: P1 plays with the keyboard)");
		f.CssPress("PadA", GamepadButtons.A);
		Check(f.Slots.SlotOf(f.Device(0)) == 0, "css join: ... and the controller P1 had is P1's again");

		// a DualSense unplugged and plugged in again reclaims the slot that waits for it
		var r = XboxAndDualSense();
		r.OpenScreen();
		r.PressA("DualSense", 5);
		r.Fna[1] = null;
		r.Ticks(2);
		r.StepScreen();
		r.Fna[1] = "DualSense";
		r.Views["DualSense"] = Hid(204, "054c0ce6");
		r.Ticks(2);
		r.CssOpen();
		Check(r.Slots.StateOf(1, MeleeGamepads.Devices) == ControllerSlots.SlotState.Gone && !MeleeGamepads.IsConnected(5), "css reclaim: P2 waits and the new DualSense does not play");
		r.CssPress("DualSense", GamepadButtons.A);
		Check(r.Slots.SlotOf(r.Device(5)) == 1 && MeleeGamepads.IsConnected(5) && r.Slots.DeviceOf(2) == 0, "css reclaim: its A on the select screen takes the slot that waited (P2), not an empty one");

		// Steam's copy of a player's controller cannot take a second slot from there either
		var t = new Desk();
		t.SteamFile = Steam((0, "DualSense", "ps5", "054c0ce6", 12));
		t.XInput[0] = "Xbox";
		t.XInput[1] = "DSV";
		t.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		t.XIds["DSV"] = (0x28DE, 0x11FF, 0);
		t.Fna[0] = "Xbox@s";
		t.Fna[1] = "DSV@s";
		t.Fna[2] = "DualSense";
		t.Views["Xbox@s"] = XUser(0, 241);
		t.Views["DSV@s"] = XUser(1, 243);
		t.Views["DualSense"] = Hid(242, "054c0ce6");
		t.Guid["DualSense"] = DualSenseGuid;
		t.Ticks(3);
		t.CssOpen();
		t.CssPress("DualSense", GamepadButtons.A);
		Check(t.Slots.SlotOf(t.Device(6)) == 1, "css join: the physical DualSense takes P2 from the select screen");
		Check(t.Slots.TryJoin(1, MeleeGamepads.Devices) == ControllerSlots.JoinResult.Copy && t.Slots.SlotOf(t.Device(1)) < 0,
			"css join: ... Steam's copy of it takes none (one controller, one player)");
	}

	static void Consumers()
	{
		var d = UsersRoom();
		d.Ticks(3);
		// prompts: the family of an SDL entry comes from its own API, not the primary list's
		Check(MeleeGamepads.RouteOf(0) == GamepadRoute.XInput && MeleeGamepads.RouteOf(6) == GamepadRoute.Fna && MeleeGamepads.RouteOf(2) == GamepadRoute.None, "consumers: each index has its own API");
		// the face letters of the extras: a Nintendo pad beside XInput keeps its own letters (positions, once)
		var s = new Desk();
		s.XInput[0] = "Xbox";
		s.XIds["Xbox"] = (0x045E, 0x02FF, 0);
		s.Fna[0] = "Xbox@s";
		s.Views["Xbox@s"] = XUser(0, 151);
		s.Fna[1] = "Pro";
		s.Views["Pro"] = Hid(152, "057e2009");
		s.Guid["Pro"] = SwitchProGuid;
		s.Ticks(2);
		Check(MeleeGamepads.GetRaw(5).Labels == FaceLabels.Nintendo, "consumers: an extra Nintendo pad is given its letters like any other (PadFaces)");
	}

	// ------------------------------------------------------------------ nothing depends on timing, on what the pads press, or on SDL's order

	static void Determinism()
	{
		var rng = new Random(20261023);
		int rooms = 0, bad = 0, badMask = 0;
		string firstBad = null, firstBadMask = null;
		string[] pool = { "054c0ce6", "057e2009", "057e0337", "0f0d00c1" };
		string[] guids = { "4c05e60c", "7e050920", "7e053703", "0d0fc100" };
		for (int round = 0; round < 150; round++)
		{
			// a random room: XInput's users, SDL's own devices, and SDL's views of XInput's pads (by user or by interface)
			var userOn = new bool[4];
			for (int u = 0; u < 4; u++)
				userOn[u] = rng.Next(3) != 0;
			int xCount = userOn.Count(x => x);
			var own = Enumerable.Range(0, pool.Length).OrderBy(_ => rng.Next()).Take(rng.Next(0, 4)).ToList();
			var how = new int[4];   // 0: no SDL view of that XInput pad, 1: XInput#u, 2: its IG_ interface
			int mirrorCount = 0;
			for (int u = 0; u < 4; u++)
				if (userOn[u] && (how[u] = rng.Next(3)) != 0)
					mirrorCount++;
			if (mirrorCount + own.Count > 4)
				continue;   // FNA has four slots
			rooms++;
			// the expected inventory, from the facts alone: XInput's pads, then SDL's own devices (beside XInput's list, or the list itself when XInput has none)
			var want = new List<string>();
			for (int u = 0; u < 4; u++)
				if (userOn[u])
					want.Add("x:" + (0x2DC8 + u).ToString("x4") + ":3106");
			foreach (int p in own)
				want.Add("s:" + pool[p].Substring(0, 4) + ":" + pool[p].Substring(4));
			want.Sort(StringComparer.Ordinal);
			// the same room under three enumeration orders, clocks and presses
			for (int variant = 0; variant < 3; variant++)
			{
				var d = new Desk();
				long instance = 300;
				var views = new List<(string name, SdlView view)>();
				for (int u = 0; u < 4; u++)
				{
					if (!userOn[u])
						continue;
					d.XInput[u] = "X" + u;
					d.XIds["X" + u] = ((ushort)(0x2DC8 + u), 0x3106, 0);
					if (how[u] == 1)
						views.Add(("X" + u + "@s", XUser(u, ++instance)));
					else if (how[u] == 2)
						views.Add(("X" + u + "@r", Interface(++instance)));
				}
				foreach (int p in own)
				{
					views.Add(("Own" + p, Hid(++instance, pool[p])));
					d.Guid["Own" + p] = guids[p];
				}
				var order = Enumerable.Range(0, 4).OrderBy(_ => variant == 0 ? 0 : rng.Next()).ToList();
				int slot = 0, ownMask = 0;
				foreach (var v in views.OrderBy(_ => variant == 0 ? 0 : rng.Next()))
				{
					if (v.name.StartsWith("Own"))
						ownMask |= 1 << order[slot];
					d.Fna[order[slot++]] = v.name;
					d.Views[v.name] = v.view;
				}
				if (variant == 1)
					foreach (string n in d.XInput.Concat(d.Fna))
						if (n != null)
							d.Held[n.Split('@')[0]] = GamepadButtons.A | GamepadButtons.Start;
				d.Ticks(rng.Next(2, 30), variant == 2 ? 97 : 16);
				var got = new List<string>();
				for (int i = 0; i < MeleeGamepads.MaxPads; i++)
					if (MeleeGamepads.IsPresent(i))
						got.Add((MeleeGamepads.IdentityOf(i).Origin == PadOrigin.XInput ? "x:" : "s:") + MeleeGamepads.IdentityOf(i).RealKey);
				got.Sort(StringComparer.Ordinal);
				// what plays is the old single-path list: XInput's users at their own index, or - with no XInput pad - SDL's own devices at their FNA index
				int wantMask = xCount > 0 ? Enumerable.Range(0, 4).Where(u => userOn[u]).Sum(u => 1 << u) : ownMask;
				if (MeleeGamepads.ConnectedMask != wantMask)
				{
					badMask++;
					firstBadMask ??= $"room {round} variant {variant}: want {Convert.ToString(wantMask, 2)} got {Convert.ToString(MeleeGamepads.ConnectedMask, 2)}";
				}
				if (!got.SequenceEqual(want))
				{
					bad++;
					firstBad ??= $"room {round} variant {variant}: want [{string.Join(", ", want)}] got [{string.Join(", ", got)}]";
				}
			}
		}
		Check(rooms >= 100, "determinism: at least a hundred random rooms (" + rooms + ")");
		Check(bad == 0, "determinism: the same inventory whatever SDL's order, the clock or the presses (" + (firstBad ?? "all equal") + ")");
		Check(badMask == 0, "determinism: what plays is the old single-path list, XInput's users at their index or, with none, SDL's own devices at theirs (" + (firstBadMask ?? "all equal") + ")");
	}

	// ------------------------------------------------------------------ the Controllers screen lists up to eight waiting controllers

	sealed class Recorder : ICssCanvas, IPromptIconCanvas
	{
		public readonly List<(string S, float X, float Size, float Align)> Texts = new();
		public void Rect(float x, float y, float w, float h, CssColor c) { }
		public void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom) { }
		public void Circle(float cx, float cy, float r, CssColor c) { }
		public void Ring(float cx, float cy, float r, float thickness, CssColor c) { }
		public void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c) { }
		public void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline) => Texts.Add((s, x, sizePx, align));
		public float TextWidth(string s, float sizePx) => s == null ? 0f : s.Length * sizePx * 0.5f;
		public bool Image(string key, float x, float y, float w, float h, CssColor tint) => false;
		public void Clip(float x, float y, float w, float h) { }
		public void Unclip() { }
		public bool DrawIcon(PromptIcon icon, float x, float y, float height, int alpha) => true;
	}

	sealed class WideView : IPadDeviceView
	{
		public readonly long[] Device = new long[8];
		public long DeviceAt(int i) => (uint)i < 8 ? Device[i] : 0;
		public PadIdentity IdentityAt(int i) => (uint)i < 8 && Device[i] != 0 ? PadIdentity.FromFnaGuid(DualSenseGuid) : PadIdentity.Unknown();
	}

	static void WaitingStrip()
	{
		bool fits = true, ordered = true;
		string where = "";
		for (int count = 1; count <= 8; count++)
		{
			var view = new WideView();
			for (int i = 0; i < count; i++)
				view.Device[i] = 100 + i;
			var screen = new ControllersScreen(new ControllerSlots());
			var padKinds = new ControllerKind?[8];
			for (int i = 0; i < 8; i++)
				padKinds[i] = view.Device[i] != 0 ? ControllerKinds.Of(view.IdentityAt(i)) : null;
			var canvas = new Recorder();
			ControllersPainter.Draw(canvas, screen, view, new ControllerKind?[4], padKinds, new CssView(0, 0, 1920, 1080), 1920, 1080);
			float last = float.MinValue;
			int names = 0;
			foreach (var t in canvas.Texts)
			{
				float w = canvas.TextWidth(t.S, t.Size);
				float left = t.X - w * t.Align, right = left + w;
				if (t.S == ControllersPainter.WaitingTitle || t.S == "DualSense")
				{
					if (left < 0 || right > 1920)
					{
						fits = false;
						where += $" [{count}: '{t.S}' {left:F0}..{right:F0}]";
					}
				}
				if (t.S == "DualSense")
				{
					names++;
					if (t.X < last + 150f)
						ordered = false;
					last = t.X;
				}
			}
			if (names != count)
				ordered = false;
		}
		Check(fits, "strip: the title and every name of up to eight waiting controllers stay inside the screen" + where);
		Check(ordered, "strip: one name per waiting controller, in order, not on top of each other");
	}

	// ------------------------------------------------------------------ the whole reader allocates nothing per read (Sol: no measurement was given)

	sealed class QuietRoom : ISdlViews
	{
		public readonly bool[] XOn = new bool[4], FOn = new bool[4];
		public readonly SdlView[] Views = new SdlView[4];
		public long Ms = 1000;
		public GamepadSample Sample = new GamepadSample { Connected = true, Buttons = GamepadButtons.A, LeftX = 0.5f };
		public SdlView View(int i) => Views[i];
		public bool TryX(int i, out GamepadSample s) { s = Sample; return XOn[i]; }
		public bool TryF(int i, out GamepadSample s) { s = Sample; return FOn[i]; }
	}

	static readonly IReadOnlyDictionary<int, SteamPadInfo> NoSteam = new Dictionary<int, SteamPadInfo>();

	static void Allocations()
	{
		var room = new QuietRoom();
		room.XOn[0] = room.XOn[1] = true;
		room.FOn[0] = room.FOn[1] = room.FOn[2] = room.FOn[3] = true;
		room.Views[0] = XUser(0, 301);
		room.Views[1] = Interface(302);
		room.Views[2] = Hid(303, "054c0ce6");
		room.Views[3] = Hid(304, "057e0337");
		const string guid = DualSenseGuid;
		MeleeGamepads.Source = new SystemGamepadSource(() => true, room.TryX, room.TryF, () => room.Ms, room);
		MeleeGamepads.Identifier = new PadIdentifier((int i, out ushort vid, out ushort pid, out uint unk2, out ushort flags) =>
		{
			vid = (ushort)(0x045E + i);
			pid = 0x02FF;
			unk2 = 0;
			flags = 0;
			return true;
		}, i => guid, () => NoSteam, i => true);
		MeleeGamepads.ClockMs = () => room.Ms;
		MeleeGamepads.Focused = null;
		MeleeGamepads.Log = null;
		MeleeGamepads.ResetForTests();
		var slots = new ControllerSlots();
		MeleeGamepads.Admitted = d => slots.SlotOf(d) >= 0;
		MeleeGamepads.LegacyRules = () => !slots.Explicit;
		ulong tick = 0;
		for (int i = 0; i < 120; i++)
		{
			room.Ms += 16;
			MeleeGamepads.Poll(++tick);
			slots.Update(MeleeGamepads.Devices, MeleeGamepads.PresentMask, MeleeGamepads.Resolve(0));
		}
		slots.TryJoin(6, MeleeGamepads.Devices);   // an SDL pad beside XInput's list holds a slot
		Check(MeleeGamepads.PresentMask == Bits(0, 1, 6, 7) && MeleeGamepads.IsConnected(6) && !MeleeGamepads.IsConnected(7), "allocations: setup, XInput's two pads and SDL's two, one of them assigned");
		long before = GC.GetAllocatedBytesForCurrentThread();
		int sink = 0;
		for (int i = 0; i < 600; i++)
		{
			room.Ms += 16;
			MeleeGamepads.Poll(++tick);
			slots.Update(MeleeGamepads.Devices, MeleeGamepads.PresentMask, MeleeGamepads.Resolve(0));
			sink += MeleeGamepads.ConnectedMask + (MeleeGamepads.Get(6).Connected ? 1 : 0) + (int)MeleeGamepads.DeviceAt(7) + (int)MeleeGamepads.RouteOf(6);
		}
		long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		Check(bytes == 0 && sink != 0, "allocations: ten seconds of reads (XInput, FNA, SDL's answers, the device tracker, the published views) allocate nothing after warm-up (" + bytes + " bytes)");
	}

	static void Logging()
	{
		var d = UsersRoom();
		d.Ticks(200);
		int lines = d.LogLines.Count(l => l.StartsWith("[input] controllers:"));
		Check(lines == 1, "log: one line for the whole inventory, not one per read (" + lines + ")");
		string line = d.LogLines.First(l => l.StartsWith("[input] controllers:"));
		Check(line.Contains("beside XInput's list") && line.Contains("XInput#0") && line.Contains("instance 13") && line.Contains("hid#vid_054c"),
			"log: the line says which controllers are SDL's own and what SDL said of every view (path, instance, driver)");
		Check(d.LogLines.Any(l => l.StartsWith("[input] controller 6:") && l.Contains("plays only in a slot")), "log: an extra's device line says it plays only in a slot");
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

	static void Glue(string common, string which)
	{
		string css = Read(common, "UI", "Css", "CssSystem.cs");
		css = Cut(which, "screen-mask", css, "ConnectedMask = MeleeGamepads.PresentMask,");
		Check(css.Contains("ConnectedMask = MeleeGamepads.PresentMask,"), "glue screen-mask: the Controllers screen sees every present controller");
		css = Cut(which, "screen-raw", css, "input.Pads[k] = MeleeGamepads.GetRaw(k).Unmapped();");
		Check(css.Contains("input.Pads[k] = MeleeGamepads.GetRaw(k).Unmapped();") && css.Contains("if (!MeleeGamepads.IsPresent(k))"), "glue screen-raw: ... and reads their raw samples (an unassigned entry has to be seen to join)");

		string system = Read(common, "Input", "ControllerSlotsSystem.cs");
		system = Cut(which, "admit", system, "MeleeGamepads.Admitted = Admits;");
		Check(system.Contains("MeleeGamepads.Admitted = Admits;"), "glue admit: an SDL-only entry plays only while it holds a slot");
		system = Cut(which, "admits-rule", system, "Slots.SlotOf(device) >= 0; // dr-admit");
		Check(system.Contains("public static bool Admits(long device) => device != 0 && Slots.SlotOf(device) >= 0; // dr-admit"), "glue admits-rule: the slots decide who plays");
		system = Cut(which, "admits-rule", system, "Slots.SlotOf(device) >= 0; // dr-admit");
		Check(system.Contains("public static bool Admits(long device) => device != 0 && Slots.SlotOf(device) >= 0; // dr-admit"), "glue admits-rule: the slots decide who plays");
		system = Cut(which, "pair", system, "MeleeGamepads.IsPresent(k) && ControllerSlots.HoldsPair(MeleeGamepads.GetRaw(k))");
		Check(system.Contains("MeleeGamepads.IsPresent(k) && ControllerSlots.HoldsPair(MeleeGamepads.GetRaw(k))"), "glue pair: LB + RB on an unassigned entry is seen (it takes back a waiting slot)");
		system = Cut(which, "outside-echo", system, "int asks = Echo.Step(MeleeGamepads.Devices, rising, rising & ~seated, seated); // outside-echo");
		Check(system.Contains("int asks = Echo.Step(MeleeGamepads.Devices, rising, rising & ~seated, seated); // outside-echo"), "glue outside-echo: a player's own pad seen twice does not take a waiting slot (astra-m2)");
		system = Cut(which, "update", system, "Slots.Update(MeleeGamepads.Devices, MeleeGamepads.PresentMask, P1Index());");
		Check(system.Contains("Slots.Update(MeleeGamepads.Devices, MeleeGamepads.PresentMask, P1Index());"), "glue update: the slots look at the whole inventory");

		string prompts = Read(common, "UI", "Prompts", "InputPrompts.cs");
		prompts = Cut(which, "family", prompts, "bool xinput = MeleeGamepads.RouteOf(pad) == GamepadRoute.XInput;");
		Check(prompts.Contains("bool xinput = MeleeGamepads.RouteOf(pad) == GamepadRoute.XInput;") && prompts.Contains("MeleeGamepads.FnaIndexOf(index)"),
			"glue family: the prompts' family and name come from the controller's own API");
		string mech = Read(common, "Mechanisms", "MechanismSystem.cs");
		mech = Cut(which, "mech", mech, "MeleeGamepads.RouteOf(index) == GamepadRoute.XInput)   // each controller has its own API (dual reader)");
		Check(mech.Contains("MeleeGamepads.RouteOf(index) == GamepadRoute.XInput)   // each controller has its own API (dual reader)") && mech.Contains("MeleeGamepads.FnaIndexOf(index)"),
			"glue mech: the mechanisms' family comes from the controller's own API");

		string setup = Read(common, "Multiplayer", "MeleeMatchSetup.cs");
		setup = Cut(which, "primary", setup, "for (int i = 0; i < MeleeGamepads.PrimaryPads; i++)\n\t\t\t\tif (Connected(i) && !HeldByHuman(i))");
		Check(setup.Replace("\r\n", "\n").Contains("for (int i = 0; i < MeleeGamepads.PrimaryPads; i++)\n\t\t\t\tif (Connected(i) && !HeldByHuman(i))"),
			"glue primary: the automatic rules know the primary list only");

		string host = Read(common, "UI", "Css", "CssHost.cs");
		host = Cut(which, "css-unassigned", host, "_unassigned.Step(MeleeGamepads.PresentMask, MeleeGamepads.ConnectedMask, _unHeld, _unPair); // css-unassigned");
		Check(host.Contains("_unassigned.Step(MeleeGamepads.PresentMask, MeleeGamepads.ConnectedMask, _unHeld, _unPair); // css-unassigned") && host.Contains("JoinUnassigned(s, asks & ~connected);"),
			"glue css-unassigned: the select screen reads the requests of the controllers that do not play");
		host = Cut(which, "css-unassigned-join", host, "AskSlots(s, k, SlotJoinUnassigned); // css-unassigned-join");
		Check(host.Contains("AskSlots(s, k, SlotJoinUnassigned); // css-unassigned-join"), "glue css-unassigned-join: ... and passes them through the slots");
		string css2 = Read(common, "UI", "Css", "CssSystem.cs");
		css2 = Cut(which, "css-hook", css2, "Host.SlotJoinUnassigned = ControllerSlotsSystem.CssJoinUnassigned;");
		Check(css2.Split("Host.SlotJoinUnassigned = ControllerSlotsSystem.CssJoinUnassigned;").Length == 3, "glue css-hook: both ways the select screen opens have the hook");
		string sys2 = Read(common, "Input", "ControllerSlotsSystem.cs");
		sys2 = Cut(which, "legacy", sys2, "MeleeGamepads.LegacyRules = NotInCharge;");
		Check(sys2.Contains("MeleeGamepads.LegacyRules = NotInCharge;") && sys2.Contains("public static bool NotInCharge() => !Slots.Explicit; // dr-legacy"),
			"glue legacy: the old rules for SDL's primary pads end when the slots take charge");
		const string joinAny = "ControllerSlots.JoinResult r = Slots.TryJoinDoor(k, MeleeGamepads.Devices, cpuDoors, hands, out slot);\n\t\t\tLog($\"select screen: unassigned";
		sys2 = Cut(which, "join-any", sys2.Replace("\r\n", "\n"), joinAny);
		Check(sys2.Contains(joinAny), "glue join-any: an unassigned controller's request takes the lowest free slot whether or not the slots are in charge");

		string reader = Read(common, "Input", "MeleeGamepads.cs");
		reader = Cut(which, "dual-source", reader, "Source is IDualPadSource dual && route == GamepadRoute.XInput");
		Check(reader.Contains("Source is IDualPadSource dual && route == GamepadRoute.XInput"), "glue dual-source: the reader asks the source for SDL's own devices beside XInput's list");
		reader = Cut(which, "keys", reader, "_devices.Observe(Route, present, _pads, now, Identifier, _keys);");
		Check(reader.Contains("_devices.Observe(Route, present, _pads, now, Identifier, _keys);"), "glue keys: the device tracker gets SDL's instance ids");
		reader = Cut(which, "system-bridge", reader, "TryReadFna, () => Environment.TickCount64, SdlPads.Instance)");
		Check(reader.Contains("TryReadFna, () => Environment.TickCount64, SdlPads.Instance)"), "glue system-bridge: the real reader asks SDL for each view");
	}
}
