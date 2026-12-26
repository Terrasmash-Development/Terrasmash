// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Prompts;

// traps-switches: the left face button per controller family and layout. The decision is taken on the controller sample, by physical position,
// before GamepadMapping.ToMeleePad: Xbox X, PlayStation Square and Switch Y are the same position (GamepadButtons.X) under every preset; a
// GameCube pad interacts with Y. Stripping it removes exactly what that button writes in the layout (a jump in Nintendo and Xbox, the special
// on an Xbox pad with the GameCube preset, any custom bit) and nothing else. The prompt names that same position's picture. run_private.py runs
// this as "mechlayout-new"; the ml-* controls put one rule back and must fail. Exit 0 = every TEST passed.

static class MechLayoutTests
{
	static int _n, _fail;

	static void Test(string name, bool ok)
	{
		_n++;
		Console.WriteLine((ok ? "TEST PASS " : "TEST FAIL ") + name);
		if (!ok)
			_fail++;
	}

	static GamepadSample Pad(GamepadButtons b) => new GamepadSample { Connected = true, Buttons = b };

	// What Melee receives from the left button alone, and after the mechanism took it.
	static PadButton Mapped(PromptFamily family, ButtonMap map, out PadButton afterStrip, GamepadButtons alsoHeld = GamepadButtons.None)
	{
		GamepadButtons left = MechanismButtons.Physical(family);
		GamepadSample s = Pad(left | alsoHeld);
		afterStrip = GamepadMapping.ToMeleePad(MechanismButtons.Without(s, left), map).Buttons;
		return GamepadMapping.ToMeleePad(s, map).Buttons;
	}

	static int Main()
	{
		Test("Xbox, PlayStation and Switch pads interact with the left position (Xbox X / Square / Switch Y)",
			MechanismButtons.Physical(PromptFamily.Xbox) == GamepadButtons.X && MechanismButtons.Physical(PromptFamily.PlayStation) == GamepadButtons.X
			&& MechanismButtons.Physical(PromptFamily.Switch) == GamepadButtons.X);
		Test("a GameCube pad interacts with Y (its leftmost button is B, the special)", MechanismButtons.Physical(PromptFamily.GameCube) == GamepadButtons.Y);
		Test("an unknown device is an Xbox position", MechanismButtons.Physical(PromptFamily.None) == GamepadButtons.X);

		PadButton b, after;
		b = Mapped(PromptFamily.Xbox, ButtonMap.Nintendo, out after);
		Test("Xbox pad, Nintendo layout: the left button is Melee Y (a jump) and the strip removes it", b == PadButton.Y && after == PadButton.None);
		b = Mapped(PromptFamily.Xbox, ButtonMap.Xbox, out after);
		Test("Xbox pad, Xbox layout: the left button is Melee X (a jump) and the strip removes it", b == PadButton.X && after == PadButton.None);
		b = Mapped(PromptFamily.PlayStation, ButtonMap.Nintendo, out after);
		Test("PlayStation pad: Square is Melee Y with Nintendo (a jump)", b == PadButton.Y && after == PadButton.None);
		b = Mapped(PromptFamily.PlayStation, ButtonMap.Xbox, out after);
		Test("PlayStation pad: Square is Melee X with Xbox (a jump)", b == PadButton.X && after == PadButton.None);
		b = Mapped(PromptFamily.Switch, ButtonMap.Nintendo, out after);
		Test("Switch pad, Nintendo layout: Y (left) is Melee Y, never swapped twice", b == PadButton.Y && after == PadButton.None);
		b = Mapped(PromptFamily.Switch, ButtonMap.Xbox, out after);
		Test("Switch pad, Xbox layout: Y (left) is still the left position, Melee X", b == PadButton.X && after == PadButton.None);
		b = Mapped(PromptFamily.GameCube, ButtonMap.GameCube, out after);
		Test("GameCube pad, GameCube layout: Y is Melee Y (a jump), B (special) untouched", b == PadButton.Y && after == PadButton.None);
		b = Mapped(PromptFamily.Xbox, ButtonMap.GameCube, out after);
		Test("Xbox pad with the GameCube preset: the left button keeps its configured action (Melee B)", b == PadButton.B && after == PadButton.None);
		var custom = ButtonMap.Nintendo;
		custom.XboxX = GameCubeButton.Z;
		b = Mapped(PromptFamily.Xbox, custom, out after);
		Test("custom layout: the left button is whatever it was set to (Z here) and only that leaves", b == PadButton.Z && after == PadButton.None);

		// The other jump button and everything else stay.
		Mapped(PromptFamily.Xbox, ButtonMap.Nintendo, out after, GamepadButtons.Y | GamepadButtons.B);
		Test("Nintendo: the top jump (Xbox Y = Melee X) and the attack (Xbox B = Melee A) stay", after == (PadButton.X | PadButton.A));
		Mapped(PromptFamily.Xbox, ButtonMap.Xbox, out after, GamepadButtons.Y);
		Test("Xbox: the top jump (Melee Y) stays", after == PadButton.Y);
		Mapped(PromptFamily.GameCube, ButtonMap.GameCube, out after, GamepadButtons.X | GamepadButtons.B);
		Test("GameCube: B (Xbox X position = Melee B) and X (Xbox B position) stay", after == (PadButton.B | PadButton.X));
		var stick = new GamepadSample { Connected = true, Buttons = GamepadButtons.X, LeftX = 0.75f, LeftTrigger = 1f };
		var mp = GamepadMapping.ToMeleePad(MechanismButtons.Without(stick, GamepadButtons.X), ButtonMap.Nintendo);
		Test("the stick and the triggers are untouched", mp.StickX == GamepadMapping.StickToRaw(0.75f) && mp.TriggerL == GamepadMapping.TriggerToRaw(1f) && (mp.Buttons & PadButton.L) != 0);

		// The prompt shows the same position's picture in the family's atlas.
		Test("the prompt key is the left position (PadX) on Xbox, PlayStation and Switch, Y on GameCube",
			MechanismButtons.PromptKeyFor(PromptFamily.Xbox) == PromptKey.PadX && MechanismButtons.PromptKeyFor(PromptFamily.PlayStation) == PromptKey.PadX
			&& MechanismButtons.PromptKeyFor(PromptFamily.Switch) == PromptKey.PadX && MechanismButtons.PromptKeyFor(PromptFamily.GameCube) == PromptKey.PadY);
		PromptAtlas.TryGet(PromptFamily.Xbox, MechanismButtons.PromptKeyFor(PromptFamily.Xbox), out PromptIcon xi);
		PromptAtlas.TryGet(PromptFamily.PlayStation, MechanismButtons.PromptKeyFor(PromptFamily.PlayStation), out PromptIcon pi);
		PromptAtlas.TryGet(PromptFamily.Switch, MechanismButtons.PromptKeyFor(PromptFamily.Switch), out PromptIcon si);
		PromptAtlas.TryGet(PromptFamily.GameCube, MechanismButtons.PromptKeyFor(PromptFamily.GameCube), out PromptIcon gi);
		Test("Xbox draws X (6,0), PlayStation the square (21,16 + 22,16), Switch the printed Y (16,0), GameCube Y (2,18)",
			xi.Equals(new PromptIcon(6, 0)) && pi.Equals(new PromptIcon(21, 16, overCol: 22, overRow: 16)) && si.Equals(new PromptIcon(16, 0)) && gi.Equals(new PromptIcon(2, 18)));
		foreach (PromptFamily f in new[] { PromptFamily.Xbox, PromptFamily.PlayStation, PromptFamily.Switch, PromptFamily.GameCube })
		{
			var parts = PromptTokenizer.Parse(MechanismButtons.PromptWordFor(f) + ": Activate");
			Test($"{f}: the prompt line's first part is the button's picture key", parts.Count == 2 && parts[0].Key == MechanismButtons.PromptKeyFor(f) && parts[1].Text == ": Activate");
		}
		var shared = PromptTokenizer.Parse("P2  X: On/Off");
		Test("with the port in front the button is still a picture", shared.Count == 3 && shared[1].Key == PromptKey.PadX);
		var keyboard = PromptTokenizer.Parse("SPACE: Activate");
		Test("the keyboard's key stays text", keyboard.Count == 1 && !keyboard[0].IsKey);

		// The device decides the button, never the Button icons option: the family comes from the device id.
		Test("a Nintendo pad by its GUID is the Switch family, a Sony one PlayStation, the GameCube adapter GameCube",
			PromptFamilies.Classify("030000007e0500000920000000006800") == PromptFamily.Switch
			&& PromptFamilies.Classify("030000004c050000e60c000000006800") == PromptFamily.PlayStation
			&& PromptFamilies.Classify("030000007e0500003703000000006800") == PromptFamily.GameCube);
		Test("O16-H1: FNA's real 8 digit GUIDs: Switch Pro, DualSense and the GameCube adapter are their families",
			PromptFamilies.Classify("7e050920") == PromptFamily.Switch && PromptFamilies.Classify("4c05e60c") == PromptFamily.PlayStation
			&& PromptFamilies.Classify("7e053703") == PromptFamily.GameCube);
		Test("O16-H1: the GameCube adapter by its real GUID interacts with Y", MechanismButtons.Physical(PromptFamilies.Classify("7e053703")) == GamepadButtons.Y);
		// O16-H1: the game's own reading (identity first): a third party adapter is what it stands for
		PromptFamily Dev(string g) => PromptDeviceFamilies.Of(PadIdentity.FromFnaGuid(g), g);
		Test("Mayflash and PowerA GameCube pads interact with Y, a HORI Switch pad with its printed Y (the left position)",
			MechanismButtons.Physical(Dev("79004318")) == GamepadButtons.Y && MechanismButtons.Physical(Dev("d62011a7")) == GamepadButtons.Y
			&& Dev("0d0fc100") == PromptFamily.Switch && MechanismButtons.Physical(Dev("0d0fc100")) == GamepadButtons.X);
		Test("XInput (no id) is an Xbox position", PromptFamilies.Classify(null) == PromptFamily.Xbox);

		Console.WriteLine($"mechlayout: {_n - _fail}/{_n} TEST passed");
		return _fail == 0 ? 0 : 1;
	}
}
