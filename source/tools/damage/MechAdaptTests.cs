// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria;
using TMain = Terraria.Main;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Debug;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Mechanisms;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Results;

// traps-switches round 3: the real adapters (MechanismSystem, MeleeControls, LocalPads) against small stubs.
// A control that deletes an integration call must fail. Exit 0 = every TEST passed. The coordinator runs this; do not shell it.
static class MechAdaptTests
{
	static int _n, _fail;
	static MechanismSystem _sys;

	static void Test(string name, bool ok)
	{
		_n++;
		Console.WriteLine((ok ? "TEST PASS " : "TEST FAIL ") + name);
		if (!ok)
			_fail++;
	}

	static int KeyOf(int index)
	{
		ButtonMap map = ButtonMap.Default;
		return MechanismSystem.DeviceKey(index, map);
	}

	static void PlaceSwitch()
	{
		Tile t = TMain.tile[25, 23];
		t.HasTile = true;
		t.TileType = MechanismGeometry.TileSwitch;
		t.TileFrameX = 0;
		t.TileFrameY = 0;
		t.IsActuated = false;
	}

	static void Reset()
	{
		_sys.OnWorldLoad();
		TMain.GameUpdateCount = 0;
		TMain.dedServ = false;
		TMain.gameMenu = TMain.gamePaused = TMain.ingameOptionsWindow = TMain.inFancyUI = false;
		TMain.playerInventory = TMain.drawingPlayerChat = TMain.editSign = TMain.editChest = TMain.blockInput = false;
		TMain.hasFocus = true;
		TMain.myPlayer = 0;
		TMain.netMode = 0;
		TMain.LocalPlayer.dead = false;
		TMain.LocalPlayer.whoAmI = 0;
		LabScript.Driving = false;
		LabSystem.AcceptsRealInput = true;
		CssSystem.IsOpen = false;
		CssMatchStart.InputLocked = false;
		CharacterSelectSystem.IsOpen = false;
		StageSelectSystem.IsOpen = false;
		PauseMenuSystem.IsOpen = false;
		ResultsSystem.Active = false;
		MeleeCursorSystem.Active = false;
		MeleeGamepads.LastPollFocused = true;
		MeleeGamepads.Route = GamepadRoute.XInput;
		MeleeGamepads.ConnectedMask = 1;
		for (int i = 0; i < MeleeGamepads.MaxPads; i++)
			MeleeGamepads.Samples[i] = default;
		GamePad.GuidOf = _ => "";
		EngineDriver.GaveUp = false;
		EngineDriver.P1Active = true;
		EngineDriver.CompanionsOnly = false;
		EngineDriver.TargetFeet = new Vector2(400f, 400f);
		var s = new EngineSession();
		s.Mesh.OriginPxX = 0;
		s.Mesh.OriginPxY = 0;
		s.HasFighter = true;
		s.State.Exists = 1;
		s.State.ActionState = 20;
		s.State.PosX = 400f;
		s.State.PosY = 400f;
		s.OtherStates[1].Exists = 1;
		s.OtherStates[1].ActionState = 20;
		s.OtherStates[1].PosX = 400f;
		s.OtherStates[1].PosY = 400f;
		s.Human[1] = s.Planned[1] = s.OtherLive[1] = true;
		EngineDriver.Session = s;
		PlaceSwitch();
		ControlsConfig cfg = ModContent.GetInstance<ControlsConfig>();
		cfg.FighterSwitches = true;
		cfg.KeyboardMeleeFighter = false;
		EngineConfig eng = ModContent.GetInstance<EngineConfig>();
		eng.DirectControllerInput = true;
		EngineConfig.Enabled = true;
		var plan = new TerrasmashMatchPlan();
		plan.PadOf[1] = 1;
		TerrasmashSystem.Plan = plan;
		MeleeMatchSetup.Current = null;
		MeleeMatchSetup.Resolve = (setup, preferred) => preferred;
		if (MeleeControls.Jump != null)
			MeleeControls.Jump.Current = false;
		LocalPads.Reset();
		for (int i = 0; i < 4; i++)
		{
			NativeNana.Code[i] = -9;
			NativeNana.Partner[i] = default;
		}
		Collision.SwitchCalls = 0;
	}

	static void World()
	{
		TMain.BuildWorld();
		_sys = new MechanismSystem();
		MeleeControls.Register(new global::MeleeTerraria.MeleeTerraria());
		Reset();
	}

	static MtbFighterState Awake(float x, float y)
		=> new MtbFighterState { Exists = 1, ActionState = 14, PosX = x, PosY = y };

	/// <summary>
	/// No UpdateUI between the empty read and the down edge. CloseFrame would arm the skip barrier and the held button would
	/// fail for that reason even if the empty GUID had wiped the stored id.
	/// </summary>
	static void EmptyGuid()
	{
		Reset();
		int toggles = MechanismSystem.Toggles;
		MeleeGamepads.Route = GamepadRoute.Fna;
		MeleeGamepads.ConnectedMask = 1;
		GamePad.GuidOf = _ => "guid-a";
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 1;
		PressSources.Result up = MechanismSystem.Decide(0, false, false, KeyOf(0), 0);
		Test("the release after the opening frame is not a toggle", !up.Activate && MechanismSystem.Toggles == toggles);
		GamePad.GuidOf = _ => "";
		TMain.GameUpdateCount = 2;
		PressSources.Result still = MechanismSystem.Decide(0, false, false, KeyOf(0), 0);
		Test("an empty GUID while the button is up does not toggle", !still.Activate && MechanismSystem.Toggles == toggles);
		GamePad.GuidOf = _ => "guid-b";
		TMain.GameUpdateCount = 3;
		PressSources.Result across = MechanismSystem.Decide(0, true, false, KeyOf(0), 0);
		Test("GUID A, then empty, then GUID B does not toggle the held button", !across.Activate && MechanismSystem.Toggles == toggles);
		TMain.GameUpdateCount = 4;
		MechanismSystem.Decide(0, false, false, KeyOf(0), 0);
		TMain.GameUpdateCount = 5;
		PressSources.Result again = MechanismSystem.Decide(0, true, false, KeyOf(0), 0);
		Test("a new press on that pad toggles", again.Activate && MechanismSystem.Toggles == toggles + 1);
	}

	/// <summary>
	/// UpdateUI is the start of the frame and runs before <see cref="MeleeControls.Read"/>, including on a frame whose Read
	/// returns before Decide (the start lock). CloseFrame only arms a slot that was not seen since the previous close, so the
	/// locked frame has to be closed out before the held button is sampled again. Putting the skipped Read in the same window
	/// as the last Decide leaves <c>_seen</c> set and the held edge looks new.
	/// </summary>
	static void Barrier()
	{
		Reset();
		int toggles = MechanismSystem.Toggles;
		MeleeGamepads.Samples[0] = new GamepadSample { Connected = true };
		// Playing, button up. The opening close arms every slot; this release clears it and marks the slot seen.
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 1;
		MeleeControls.Read(TMain.LocalPlayer);
		// Start lock, button down. This close saw the previous Decide, so it does not arm. Read returns before Decide.
		CssMatchStart.InputLocked = true;
		MeleeGamepads.Samples[0].Buttons = GamepadButtons.X;
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 2;
		MeleeControls.Read(TMain.LocalPlayer);
		// Lock ends, button still held. This close sees the skip and arms. A held button is not a new press.
		CssMatchStart.InputLocked = false;
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 3;
		MeleeControls.Read(TMain.LocalPlayer);
		Test("a press held across a skipped Decide does not toggle", MechanismSystem.Toggles == toggles);
		// Release, then a new press. Each is its own frame, close first, so the arm ends only on the real release.
		MeleeGamepads.Samples[0].Buttons = 0;
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 4;
		MeleeControls.Read(TMain.LocalPlayer);
		MeleeGamepads.Samples[0].Buttons = GamepadButtons.X;
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 5;
		MeleeControls.Read(TMain.LocalPlayer);
		Test("a new press after that release toggles", MechanismSystem.Toggles == toggles + 1);
	}

	static void SuppressPad()
	{
		Reset();
		int toggles = MechanismSystem.Toggles;
		ModContent.GetInstance<ControlsConfig>().KeyboardMeleeFighter = false;
		MeleeControls.Jump.Current = false;
		MeleeGamepads.Samples[0] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 1;
		MeleeControls.Read(TMain.LocalPlayer);
		_sys.UpdateUI(null);
		MeleeGamepads.Samples[0].Buttons = GamepadButtons.X | GamepadButtons.A;
		TMain.GameUpdateCount = 2;
		MeleePad pad = MeleeControls.Read(TMain.LocalPlayer);
		Test("the pad's left button is taken out and the other face button stays",
			!pad.Held(PadButton.Y) && pad.Held(PadButton.B) && MechanismSystem.Toggles == toggles + 1);
	}

	static void SuppressKey()
	{
		Reset();
		int toggles = MechanismSystem.Toggles;
		ModContent.GetInstance<ControlsConfig>().KeyboardMeleeFighter = true;
		MeleeMatchSetup.Resolve = (setup, preferred) => -1;
		MeleeControls.Jump.Current = false;
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 1;
		MeleeControls.Read(TMain.LocalPlayer);
		_sys.UpdateUI(null);
		MeleeControls.Jump.Current = true;
		TMain.GameUpdateCount = 2;
		MeleePad pad = MeleeControls.Read(TMain.LocalPlayer);
		Test("the keyboard jump is taken out when it toggles", !pad.Held(PadButton.X) && MechanismSystem.Toggles == toggles + 1);
	}

	static void Ports()
	{
		Reset();
		int toggles = MechanismSystem.Toggles;
		EngineDriver.P1Active = false;
		EngineDriver.CompanionsOnly = true;
		MeleeGamepads.ConnectedMask = 1 | 2;
		MeleeGamepads.Samples[1] = new GamepadSample { Connected = true, Buttons = GamepadButtons.A };
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 1;
		LocalPads.Feed(EngineDriver.Session);
		_sys.UpdateUI(null);
		MeleeGamepads.Samples[1].Buttons = GamepadButtons.X | GamepadButtons.A;
		TMain.GameUpdateCount = 2;
		LocalPads.Feed(EngineDriver.Session);
		uint buttons = EngineDriver.Session.OtherPads[1].Buttons;
		Test("P2 toggles while P1 has no fighter, and his left button is stripped",
			MechanismSystem.Toggles == toggles + 1 && (buttons & (uint)PadButton.Y) == 0 && (buttons & (uint)PadButton.B) != 0);

		Reset();
		toggles = MechanismSystem.Toggles;
		EngineDriver.P1Active = false;
		EngineDriver.CompanionsOnly = false;
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 1;
		MechanismSystem.Decide(0, false, false, KeyOf(0), 0);
		TMain.GameUpdateCount = 2;
		PressSources.Result p1 = MechanismSystem.Decide(0, true, false, KeyOf(0), 0);
		Test("P1 without a fighter does not toggle", !p1.Activate && MechanismSystem.Toggles == toggles);

		Reset();
		toggles = MechanismSystem.Toggles;
		EngineDriver.Session.OtherStates[1].Exists = 0;
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 1;
		MechanismSystem.Decide(1, false, false, KeyOf(1), 1);
		TMain.GameUpdateCount = 2;
		PressSources.Result body = MechanismSystem.Decide(1, true, false, KeyOf(1), 1);
		Test("a bodyless P2 does not toggle", !body.Activate && MechanismSystem.Toggles == toggles);

		Reset();
		toggles = MechanismSystem.Toggles;
		TMain.gameMenu = true;
		_sys.UpdateUI(null);
		TMain.GameUpdateCount = 1;
		PressSources.Result menu = MechanismSystem.Decide(0, true, false, KeyOf(0), 0);
		Test("the menu blocks a press", !menu.Activate && MechanismSystem.Toggles == toggles);
	}

	static void Nana()
	{
		Reset();
		EngineDriver.P1Active = false;
		EngineDriver.CompanionsOnly = true;
		EngineDriver.Session.OtherStates[1].Exists = 0;
		NativeNana.Code[1] = 0;
		NativeNana.Partner[1] = Awake(400f, 400f);
		int plates = MechanismSystem.PlateCalls;
		int switches = Collision.SwitchCalls;
		_sys.PostUpdatePlayers();
		Test("Nana steps a plate while her leader is bodyless",
			MechanismSystem.PlateCalls == plates + 1 && Collision.SwitchCalls == switches + 1);

		Reset();
		EngineDriver.P1Active = false;
		EngineDriver.CompanionsOnly = true;
		NativeNana.Code[1] = 0;
		NativeNana.Partner[1] = Awake(400f, 400f);
		plates = MechanismSystem.PlateCalls;
		switches = Collision.SwitchCalls;
		_sys.PostUpdatePlayers();
		Test("a healthy leader and Nana each step",
			MechanismSystem.PlateCalls == plates + 2 && Collision.SwitchCalls == switches + 2);

		Reset();
		EngineDriver.P1Active = false;
		EngineDriver.CompanionsOnly = true;
		EngineDriver.Session.OtherStates[1].Exists = 0;
		NativeNana.Code[1] = -9;
		plates = MechanismSystem.PlateCalls;
		switches = Collision.SwitchCalls;
		_sys.PostUpdatePlayers();
		Test("a dead Nana and a bodyless leader step nothing",
			MechanismSystem.PlateCalls == plates && Collision.SwitchCalls == switches);

		Reset();
		EngineDriver.Session.Planned[1] = false;
		EngineDriver.Session.OtherLive[1] = false;
		EngineDriver.Session.OtherStates[1].Exists = 0;
		EngineDriver.P1Active = true;
		EngineDriver.Session.State.Exists = 0;
		EngineDriver.Session.HasFighter = true;
		EngineDriver.Session.LocalDetached = false;
		NativeNana.Code[0] = 0;
		NativeNana.Partner[0] = Awake(400f, 400f);
		plates = MechanismSystem.PlateCalls;
		switches = Collision.SwitchCalls;
		_sys.PostUpdatePlayers();
		Test("P1 bodyless still steps Nana and not his own body",
			MechanismSystem.PlateCalls == plates + 1 && Collision.SwitchCalls == switches + 1);
	}

	static int Main()
	{
		World();
		EmptyGuid();
		Barrier();
		SuppressPad();
		SuppressKey();
		Ports();
		Nana();
		Console.WriteLine(_fail == 0 ? "TEST PASS" : "TEST FAIL");
		Console.WriteLine("mechadapt: " + (_n - _fail) + "/" + _n + " TEST passed");
		return _fail == 0 ? 0 : 1;
	}
}
