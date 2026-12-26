// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Input;

// padfaces (run_private.py): the user's rule of 2026-10-23, "the Nintendo layout stays as Nintendo is, and it must not change when the
// option is off either". A controller the system names as Nintendo keeps the Nintendo layout and a GameCube one the GameCube layout,
// whether Controller layout is Nintendo or Xbox, through Steam Input too; every other controller follows Controller layout as before.
// Real code: GamepadSample, GamepadMapping (ToMeleePad, ButtonMap.ForLabels), PadFaces, PadFacesOptions, PadIdentity, PadDevices and
// MeleeGamepads (driven through a fake source and fake identities). The controls pf-* (padfaces_mutations.py) must make this fail.
static class PadFacesTests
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

	static int Main()
	{
		Positions();
		Profiles();
		PrintedLetters();
		NoRegression();
		Reader();
		Console.WriteLine(failed == 0 ? $"PAD FACES TESTS passed ({checks})" : $"PAD FACES TESTS failed {failed}/{checks}");
		return failed == 0 ? 0 : 1;
	}

	// ------------------------------------------------------------------ the controllers (their identities as the system gives them)

	static readonly Dictionary<int, SteamPadInfo> Steam = SteamVirtualPads.Parse(
		"[slot 0]\nname=Pro Controller\nVID=0x057e\nPID=0x2009\ntype=switchpro\nhandle=5\n[slot 1]\nname=DualSense\nVID=0x054c\nPID=0x0ce6\ntype=ps5\nhandle=6\n");

	static readonly PadIdentity SwitchProSdl = PadIdentity.FromFnaGuid("7e050920");            // 057E:2009 through FNA/SDL
	static readonly PadIdentity SwitchProSteam = PadIdentity.FromXInput(0x28DE, 0x11FF, 0, 0, Steam);   // Steam's virtual pad of slot 0
	static readonly PadIdentity EightBitDoSwitchMode = PadIdentity.FromFnaGuid("7e050920");     // an 8BitDo in Switch mode says 057E:2009
	static readonly PadIdentity EightBitDoXInput = PadIdentity.FromXInput(0x2DC8, 0x3106, 0, 0, null);  // the user's, in X-input mode
	static readonly PadIdentity GameCubeAdapter = PadIdentity.FromFnaGuid("7e053703");         // WUP-028, 057E:0337
	static readonly PadIdentity Mayflash1843 = PadIdentity.FromFnaGuid("79004318");
	static readonly PadIdentity Mayflash1844 = PadIdentity.FromFnaGuid("79004418");
	static readonly PadIdentity NsoN64 = PadIdentity.FromFnaGuid("7e051920");                  // 057E:2019
	static readonly PadIdentity NsoMegaDrive = PadIdentity.FromFnaGuid("7e051e20");            // 057E:201E
	static readonly PadIdentity NsoNes = PadIdentity.FromFnaGuid("7e050720", noSticks: true);  // an NES controller: a Joy-Con (R)'s ids, no stick
	static readonly PadIdentity NsoHvc = PadIdentity.FromFnaGuid("7e050620", noSticks: true);  // a Famicom (HVC) controller: a Joy-Con (L)'s ids, no stick
	static readonly PadIdentity JoyConR = PadIdentity.FromFnaGuid("7e050720");                 // a real Joy-Con (R): it has a stick
	static readonly PadIdentity Xbox = PadIdentity.FromXInput(0x045E, 0x02FF, 0, 0, null);
	static readonly PadIdentity DualSenseSteam = PadIdentity.FromXInput(0x28DE, 0x11FF, 1, 0, Steam);
	static readonly PadIdentity DualSenseSdl = PadIdentity.FromFnaGuid("4c05e60c");
	static readonly PadIdentity SteamWithoutFile = PadIdentity.FromXInput(0x28DE, 0x11FF, 3, 0, Steam);
	static readonly PadIdentity Unknown = PadIdentity.Unknown(PadOrigin.XInput);

	static FaceProfile On(in PadIdentity id, bool steamLayout = true) => PadFaces.Classify(id, true, steamLayout, false);

	static void Positions()
	{
		bool involution = true, onlyFaces = true, gcOnlyBX = true;
		const GamepadButtons faces = GamepadButtons.A | GamepadButtons.B | GamepadButtons.X | GamepadButtons.Y;
		for (int v = 0; v <= 0xFFFF; v++)
		{
			var b = (GamepadButtons)v;
			foreach (FaceDelivery d in new[] { FaceDelivery.NintendoLabels, FaceDelivery.GameCubeLabels })
			{
				GamepadButtons p = PadFaces.ToPositional(b, d);
				involution &= PadFaces.ToPositional(p, d) == b;
				onlyFaces &= (p & ~faces) == (b & ~faces);
			}
			GamepadButtons g = PadFaces.ToPositional(b, FaceDelivery.GameCubeLabels);
			gcOnlyBX &= (g & (GamepadButtons.A | GamepadButtons.Y)) == (b & (GamepadButtons.A | GamepadButtons.Y));
		}
		Check(involution && onlyFaces && gcOnlyBX, "turning letters into positions twice gives the buttons back; only A/B/X/Y move (GameCube: only B and X)");
		Check(PadFaces.ToPositional(GamepadButtons.A, FaceDelivery.NintendoLabels) == GamepadButtons.B && PadFaces.ToPositional(GamepadButtons.X, FaceDelivery.NintendoLabels) == GamepadButtons.Y
			&& PadFaces.ToPositional(GamepadButtons.B, FaceDelivery.GameCubeLabels) == GamepadButtons.X && PadFaces.ToPositional(GamepadButtons.A, FaceDelivery.Positional) == GamepadButtons.A,
			"a Nintendo pad's letters: A is the right position (B bit), X the top one (Y bit); a GameCube pad's B is the left one (X bit)");
	}

	static void Profiles()
	{
		void Is(in PadIdentity id, FaceLabels labels, FaceDelivery delivery, string what, bool steamLayout = true)
		{
			FaceProfile f = On(id, steamLayout);
			Check(f.Labels == labels && f.Delivery == delivery, what + " -> " + f);
		}
		Is(SwitchProSdl, FaceLabels.Nintendo, FaceDelivery.Positional, "Switch Pro through FNA/SDL: Nintendo letters, by position (FNA forces SDL's hint to 0)");
		Is(SwitchProSteam, FaceLabels.Nintendo, FaceDelivery.NintendoLabels, "Switch Pro through Steam Input with its Nintendo button layout: by letters");
		Is(SwitchProSteam, FaceLabels.Nintendo, FaceDelivery.Positional, "Switch Pro through Steam Input without it: by position", false);
		Is(EightBitDoSwitchMode, FaceLabels.Nintendo, FaceDelivery.Positional, "an 8BitDo in Switch mode (057E:2009): a Nintendo controller");
		Is(EightBitDoXInput, FaceLabels.Unknown, FaceDelivery.Positional, "the 8BitDo Ultimate in X-input mode (2DC8:3106) does not say it is Nintendo: the layout");
		Is(GameCubeAdapter, FaceLabels.GameCube, FaceDelivery.Positional, "GameCube adapter WUP-028: GameCube letters (not Nintendo), by position");
		Is(Mayflash1843, FaceLabels.GameCube, FaceDelivery.Positional, "Mayflash 0079:1843: GameCube, by position");
		Is(Mayflash1844, FaceLabels.GameCube, FaceDelivery.GameCubeLabels, "Mayflash 0079:1844: GameCube, SDL by letters");
		Is(NsoN64, FaceLabels.Nintendo, FaceDelivery.NintendoLabels, "NSO N64 pad: SDL always by letters");
		Is(NsoMegaDrive, FaceLabels.Nintendo, FaceDelivery.NintendoLabels, "NSO Mega Drive pad: SDL always by letters");
		Is(NsoNes, FaceLabels.Nintendo, FaceDelivery.NintendoLabels, "NSO NES controller (Joy-Con ids, no stick): SDL always by letters (Sol's review)");
		Is(NsoHvc, FaceLabels.Nintendo, FaceDelivery.NintendoLabels, "NSO Famicom (HVC) controller: SDL always by letters");
		Is(JoyConR, FaceLabels.Nintendo, FaceDelivery.Positional, "a Joy-Con (R) with its stick: by position");
		var asked = new PadIdentifier(null, i => "7e050720", null, i => i != 2);
		Check(!asked.Identify(GamepadRoute.Fna, 0).NoSticks && asked.Identify(GamepadRoute.Fna, 2).NoSticks
			&& !asked.Identify(GamepadRoute.Fna, 0).SameAs(asked.Identify(GamepadRoute.Fna, 2)),
			"the identifier asks FNA whether the controller has a stick; a Joy-Con and an NES controller are not the same identity");
		Is(Xbox, FaceLabels.Xbox, FaceDelivery.Positional, "Xbox One pad: Xbox letters, the layout");
		Is(DualSenseSteam, FaceLabels.Unknown, FaceDelivery.Positional, "DualSense through Steam Input: not Nintendo, the layout");
		Is(DualSenseSdl, FaceLabels.Unknown, FaceDelivery.Positional, "DualSense through SDL: the layout");
		Is(SteamWithoutFile, FaceLabels.Unknown, FaceDelivery.Positional, "Steam's virtual pad whose real controller is unknown: the layout, as today");
		Is(Unknown, FaceLabels.Unknown, FaceDelivery.Positional, "identity unknown: the layout, as today");
		FaceProfile env = PadFaces.Classify(SwitchProSdl, true, true, true);
		Check(env.Labels == FaceLabels.Nintendo && env.Delivery == FaceDelivery.NintendoLabels && PadFaces.Classify(GameCubeAdapter, true, true, true).Delivery == FaceDelivery.GameCubeLabels,
			"FNA_GAMEPAD_IGNORE_PHYSICAL_LAYOUT=1: SDL delivers Nintendo and GameCube controllers by their letters");
		bool off = true;
		foreach (PadIdentity id in new[] { SwitchProSdl, SwitchProSteam, GameCubeAdapter, Mayflash1844, NsoN64, Xbox })
		{
			FaceProfile f = PadFaces.Classify(id, false, true, false);
			off &= f.Labels == FaceLabels.Unknown && f.Delivery == FaceDelivery.Positional;
		}
		Check(off, "own letters off: every controller is Unknown and by position, exactly as before");
	}

	// ------------------------------------------------------------------ the property: a Nintendo or GameCube controller's printed letter does that Melee button

	/// <summary>What the printed button <paramref name="letter"/> of a controller of <paramref name="family"/> sends, delivered that way.</summary>
	static GamepadButtons Sends(FaceLabels family, FaceDelivery delivery, char letter)
	{
		if (delivery != FaceDelivery.Positional)
			return Letter(letter);
		// By position, as Xbox bits: a Nintendo pad has A right, B bottom, X top, Y left; a GameCube pad A in the middle-bottom, B left, X right, Y top.
		return family == FaceLabels.GameCube
			? letter switch { 'A' => GamepadButtons.A, 'B' => GamepadButtons.X, 'X' => GamepadButtons.B, _ => GamepadButtons.Y }
			: letter switch { 'A' => GamepadButtons.B, 'B' => GamepadButtons.A, 'X' => GamepadButtons.Y, _ => GamepadButtons.X };
	}

	static GamepadButtons Letter(char c) => c switch { 'A' => GamepadButtons.A, 'B' => GamepadButtons.B, 'X' => GamepadButtons.X, _ => GamepadButtons.Y };

	static PadButton Melee(char c) => c switch { 'A' => PadButton.A, 'B' => PadButton.B, 'X' => PadButton.X, _ => PadButton.Y };

	/// <summary>What Melee button a printed letter gives: the read as MeleeGamepads does it (to positions, letters set), then the layout.</summary>
	static PadButton Gives(in PadIdentity id, FaceDelivery really, char letter, ButtonMap layout, bool ownLetters = true, bool steamLayout = true)
	{
		FaceProfile f = PadFaces.Classify(id, ownLetters, steamLayout, false);
		var s = new GamepadSample { Connected = true, Buttons = PadFaces.ToPositional(Sends(f.Labels == FaceLabels.Unknown ? FaceLabels.Nintendo : f.Labels, really, letter), f.Delivery), Labels = f.Labels };
		return GamepadMapping.ToMeleePad(s, layout).Buttons & (PadButton.A | PadButton.B | PadButton.X | PadButton.Y);
	}

	static bool OwnLetters(in PadIdentity id, FaceDelivery really, ButtonMap layout, bool steamLayout = true)
	{
		bool ok = true;
		foreach (char c in "ABXY")
			ok &= Gives(id, really, c, layout, true, steamLayout) == Melee(c);
		return ok;
	}

	static void PrintedLetters()
	{
		ButtonMap nintendo = ButtonMap.Nintendo, xbox = ButtonMap.Xbox;
		foreach ((string name, ButtonMap layout) in new[] { ("Controller layout Nintendo", nintendo), ("Controller layout Xbox (the Nintendo layout option off)", xbox) })
		{
			Check(OwnLetters(SwitchProSdl, FaceDelivery.Positional, layout), name + ": a Switch Pro through SDL, printed A/B/X/Y are Melee A/B/X/Y");
			Check(OwnLetters(SwitchProSteam, FaceDelivery.NintendoLabels, layout), name + ": a Switch Pro through Steam Input (Nintendo button layout on): the same");
			Check(OwnLetters(SwitchProSteam, FaceDelivery.Positional, layout, steamLayout: false), name + ": a Switch Pro through Steam Input with that layout off (and the option off): the same");
			Check(OwnLetters(EightBitDoSwitchMode, FaceDelivery.Positional, layout), name + ": an 8BitDo in Switch mode: the same");
			Check(OwnLetters(NsoN64, FaceDelivery.NintendoLabels, layout), name + ": an NSO N64 pad (SDL by letters): the same");
			Check(OwnLetters(NsoMegaDrive, FaceDelivery.NintendoLabels, layout) && OwnLetters(NsoNes, FaceDelivery.NintendoLabels, layout)
				&& OwnLetters(NsoHvc, FaceDelivery.NintendoLabels, layout), name + ": NSO Mega Drive, NES and Famicom (HVC) pads (SDL by letters): the same");
			Check(OwnLetters(GameCubeAdapter, FaceDelivery.Positional, layout), name + ": a GameCube pad on the WUP-028 adapter: the big A is Melee A, B is B, X is X, Y is Y");
			Check(OwnLetters(Mayflash1844, FaceDelivery.GameCubeLabels, layout), name + ": a GameCube pad on the Mayflash 1844 (SDL by letters): the same");
			var gc = new GamepadSample { Connected = true, Buttons = GamepadButtons.RightShoulder, Labels = On(GameCubeAdapter).Labels };
			Check((GamepadMapping.ToMeleePad(gc, layout).Buttons & PadButton.Z) != 0, name + ": the GameCube pad's Z (RB through SDL) is Melee Z");
		}
		// Controls: what the user's rule changes, and what it leaves.
		Check(Gives(SwitchProSdl, FaceDelivery.Positional, 'A', xbox, ownLetters: false) == PadButton.B,
			"control: before the rule (own letters off) the Xbox layout made a Switch Pro's printed A the special");
		Check(Gives(SwitchProSteam, FaceDelivery.Positional, 'A', nintendo, steamLayout: true) == PadButton.B,
			"control: Steam's Nintendo layout turned off in Steam but left on in the game: the printed A specials (the tooltip says to change both)");
		var xboxA = new GamepadSample { Connected = true, Buttons = GamepadButtons.A, Labels = On(Xbox).Labels };
		Check((GamepadMapping.ToMeleePad(xboxA, nintendo).Buttons & PadButton.B) != 0 && (GamepadMapping.ToMeleePad(xboxA, xbox).Buttons & PadButton.A) != 0,
			"an Xbox pad still follows the layout: its A is Melee B with Nintendo, Melee A with Xbox");
		foreach (PadIdentity other in new[] { DualSenseSteam, DualSenseSdl, EightBitDoXInput, Unknown })
		{
			var s = new GamepadSample { Connected = true, Buttons = GamepadButtons.A, Labels = On(other).Labels };
			Check((GamepadMapping.ToMeleePad(s, nintendo).Buttons & PadButton.B) != 0 && (GamepadMapping.ToMeleePad(s, xbox).Buttons & PadButton.A) != 0,
				"a controller that is not Nintendo (" + other + ") follows the layout");
		}
		// Sol's review: the explicit layouts (GameCube/Dolphin, Custom) are kept for every controller, also a Custom whose buttons equal
		// Nintendo or Xbox (it stays Custom).
		ButtonMap changed = nintendo;
		changed.XboxB = GameCubeButton.Y;
		ButtonMap customXbox = ButtonMap.For(ControllerPreset.Custom, xbox), customNintendo = ButtonMap.For(ControllerPreset.Custom, nintendo);
		foreach (ButtonMap explicitMap in new[] { ButtonMap.For(ControllerPreset.GameCubeDolphin, nintendo), ButtonMap.For(ControllerPreset.Custom, changed), customXbox, customNintendo })
			Check(explicitMap.Explicit && explicitMap.ForLabels(FaceLabels.Nintendo).SameAs(explicitMap) && explicitMap.ForLabels(FaceLabels.GameCube).SameAs(explicitMap),
				"the GameCube/Dolphin and the Custom layouts are explicit choices by position: kept for every controller");
		Check(customXbox.SameAs(xbox) && Gives(SwitchProSdl, FaceDelivery.Positional, 'A', customXbox) == PadButton.B
			&& Gives(SwitchProSdl, FaceDelivery.Positional, 'B', customXbox) == PadButton.A,
			"a Custom equal to Xbox stays Custom on a Switch Pro: its bottom button (printed B) is Melee A, as the Custom says");
		var bigA = new GamepadSample { Connected = true, Buttons = GamepadButtons.A, Labels = FaceLabels.GameCube };
		Check((GamepadMapping.ToMeleePad(bigA, customNintendo).Buttons & PadButton.B) != 0, "a Custom equal to Nintendo stays Custom on a GameCube pad: its big A is what the Custom says (Melee B)");
		Check(!ButtonMap.For(ControllerPreset.NintendoSwitch, changed).Explicit && !ButtonMap.For(ControllerPreset.Xbox, changed).Explicit,
			"the Nintendo and Xbox layouts are not explicit: the rule applies to them");
	}

	static void NoRegression()
	{
		ButtonMap custom = ButtonMap.Xbox;
		custom.XboxA = GameCubeButton.Z;
		custom.Back = GameCubeButton.Start;
		bool same = true;
		foreach (ButtonMap layout in new[] { ButtonMap.Nintendo, ButtonMap.Xbox, ButtonMap.GameCube, custom })
		{
			same &= layout.ForLabels(FaceLabels.Unknown).SameAs(layout) && layout.ForLabels(FaceLabels.Xbox).SameAs(layout);
			for (int bit = 0; bit < 16; bit++)
			{
				var b = (GamepadButtons)(1 << bit);
				var s = new GamepadSample { Connected = true, Buttons = b };
				PadButton expected = b switch
				{
					GamepadButtons.A => GamepadMapping.Bit(layout.XboxA), GamepadButtons.B => GamepadMapping.Bit(layout.XboxB),
					GamepadButtons.X => GamepadMapping.Bit(layout.XboxX), GamepadButtons.Y => GamepadMapping.Bit(layout.XboxY),
					GamepadButtons.LeftShoulder => GamepadMapping.Bit(layout.LeftBumper), GamepadButtons.RightShoulder => GamepadMapping.Bit(layout.RightBumper),
					GamepadButtons.LeftStick => GamepadMapping.Bit(layout.LeftStickClick), GamepadButtons.RightStick => GamepadMapping.Bit(layout.RightStickClick),
					GamepadButtons.Back => GamepadMapping.Bit(layout.Back), GamepadButtons.Start => GamepadMapping.Bit(layout.Start),
					GamepadButtons.DPadUp => PadButton.DPadUp, GamepadButtons.DPadDown => PadButton.DPadDown,
					GamepadButtons.DPadLeft => PadButton.DPadLeft, GamepadButtons.DPadRight => PadButton.DPadRight,
					_ => PadButton.None,
				};
				same &= GamepadMapping.ToMeleePad(s, layout).Buttons == expected;
			}
		}
		Check(same, "a controller whose letters are unknown (or Xbox): every button under every layout gives exactly what it gave before");
	}

	// ------------------------------------------------------------------ MeleeGamepads.Read applies it (a fake source and fake identities)

	sealed class Source : IGamepadSource
	{
		public readonly GamepadSample[] Pads = new GamepadSample[4];

		public GamepadRoute ReadAll(GamepadSample[] pads, ulong tick)
		{
			Array.Copy(Pads, pads, 4);
			return GamepadRoute.XInput;
		}
	}

	sealed class Identifier : IPadIdentifier
	{
		public readonly PadIdentity[] Ids = new PadIdentity[4];
		public int Asked;

		public PadIdentity Identify(GamepadRoute route, int index)
		{
			Asked++;
			return Ids[index];
		}
	}

	static void Reader()
	{
		var source = new Source();
		var ids = new Identifier();
		long ms = 1000;
		ulong tick = 0;
		bool focused = true;
		MeleeGamepads.Source = source;
		MeleeGamepads.Identifier = ids;
		MeleeGamepads.ClockMs = () => ms;
		MeleeGamepads.Focused = () => focused;
		MeleeGamepads.Log = null;
		MeleeGamepads.ResetForTests();
		PadFacesOptions.Publish(true, true);
		void Read(GamepadButtons slot0, GamepadButtons slot1)
		{
			source.Pads[0] = new GamepadSample { Connected = true, Buttons = slot0 };
			source.Pads[1] = new GamepadSample { Connected = true, Buttons = slot1 };
			ms += 16;
			MeleeGamepads.Poll(++tick);
		}
		ids.Ids[0] = SwitchProSteam;
		ids.Ids[1] = Xbox;
		Read(GamepadButtons.A, GamepadButtons.A);   // Steam's Nintendo layout: the Switch Pro's printed A arrives as the A bit
		GamepadSample pro = MeleeGamepads.Get(0), pad = MeleeGamepads.Get(1);
		Check(pro.Buttons == GamepadButtons.B && pro.Labels == FaceLabels.Nintendo && pad.Buttons == GamepadButtons.A && pad.Labels == FaceLabels.Xbox,
			"the reader turns the Switch Pro's letters into positions (its A is the right button) and marks its letters; the Xbox pad is untouched");
		Check((GamepadMapping.ToMeleePad(pro, ButtonMap.Xbox).Buttons & PadButton.A) != 0 && (GamepadMapping.ToMeleePad(pro, ButtonMap.Nintendo).Buttons & PadButton.A) != 0,
			"the Switch Pro's printed A attacks with either layout");
		Check((GamepadMapping.ToMeleePad(pad, ButtonMap.Xbox).Buttons & PadButton.A) != 0 && (GamepadMapping.ToMeleePad(pad, ButtonMap.Nintendo).Buttons & PadButton.B) != 0,
			"the Xbox pad's A follows the layout");
		bool steady = true;
		for (int k = 0; k < 100; k++)
		{
			Read(GamepadButtons.A, GamepadButtons.None);
			steady &= MeleeGamepads.Get(0).Buttons == GamepadButtons.B && MeleeGamepads.Get(0).Labels == FaceLabels.Nintendo;
		}
		Check(steady, "100 ticks: the same profile every tick");
		PadFacesOptions.Publish(true, false);
		Read(GamepadButtons.B, GamepadButtons.None);   // Steam's Nintendo layout off: the printed A (right) arrives as the B bit
		Check(MeleeGamepads.Get(0).Buttons == GamepadButtons.B && (GamepadMapping.ToMeleePad(MeleeGamepads.Get(0), ButtonMap.Xbox).Buttons & PadButton.A) != 0,
			"the option changed: worked out again at once, and the printed A still attacks");
		PadFacesOptions.Publish(false, true);
		Read(GamepadButtons.A, GamepadButtons.None);
		Check(MeleeGamepads.Get(0).Buttons == GamepadButtons.A && MeleeGamepads.Get(0).Labels == FaceLabels.Unknown, "own letters off: the buttons as they come, letters unknown (as before)");
		PadFacesOptions.Publish(true, true);
		Read(GamepadButtons.A, GamepadButtons.None);
		focused = false;
		Read(GamepadButtons.A, GamepadButtons.None);
		Check(MeleeGamepads.Get(0).IsNeutral && MeleeGamepads.Get(0).Labels == FaceLabels.Nintendo, "without the focus the controller is neutral and keeps its letters");
		focused = true;
		ids.Ids[0] = Unknown;
		source.Pads[0] = default;
		ms += 16;
		MeleeGamepads.Poll(++tick);
		Read(GamepadButtons.A, GamepadButtons.None);
		Check(MeleeGamepads.Get(0).Buttons == GamepadButtons.A && MeleeGamepads.Get(0).Labels == FaceLabels.Unknown, "another controller whose identity is unknown on that index: as today");
		MeleeGamepads.Focused = null;
		MeleeGamepads.Identifier = null;
		MeleeGamepads.ResetForTests();
	}
}
