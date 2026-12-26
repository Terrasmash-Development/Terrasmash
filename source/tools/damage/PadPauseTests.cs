// SPDX-License-Identifier: GPL-3.0-or-later
// padpause: the controller around Terraria's options window (the one Start opens in a match). The mod's REAL code runs: GamepadCapture's detour
// of GamePadInput, SmashPauseMenu's open / close, MeleeGamepads' per-tick cache and the pause Start gate. Only Terraria's loop is modelled, in
// Main.DoUpdate's order (tModLoader's IL): UpdateUIStates -> PlayerInput (GamePadInput, then the triggers' JustPressed) -> CanPauseGame ->
// paused: ToggleInv, UpdateAutopause | running: the player (triggers, engine step), then GameUpdateCount++. A paused frame keeps the count.
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.GameInput;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Systems;

static partial class Program
{
	static int total, failed;
	static void Check(bool ok, string name) { total++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	const GamepadButtons Start = GamepadButtons.Start;

	/// <summary>The physical controllers: 0 is the one both the mod's reader and Terraria see, 3 is another player's. It counts the mod's reads.</summary>
	sealed class Pad : IGamepadSource
	{
		public GamepadButtons Held, Fourth;
		/// <summary>Fna: SDL's pads, which play only through a slot once the slots are in charge (as beside XInput's list).</summary>
		public GamepadRoute Route = GamepadRoute.XInput;
		public float LeftTrigger;
		/// <summary>What a saved mapping makes of controller 0 (Controllers - Set up).</summary>
		public Func<GamepadSample, GamepadSample> Mapping;
		public bool Plugged = true, FourthPlugged;
		/// <summary>Three controllers of one model: 1 and 2 as Windows shows them, 3 through Steam (<see cref="Fourth"/>).</summary>
		public bool OneModel;
		public int Reads;

		public GamepadRoute ReadAll(GamepadSample[] pads, ulong tick)
		{
			Reads++;
			Array.Clear(pads);
			if (!Plugged)
				return GamepadRoute.None;
			pads[0] = new GamepadSample { Connected = true, Buttons = Held, LeftTrigger = LeftTrigger };
			if (Mapping != null)
			{
				PadPhysical own = PadPhysical.Of(pads[0]);
				pads[0] = Mapping(pads[0]);
				pads[0].Physical = own;
			}
			if (OneModel)
				pads[1] = pads[2] = new GamepadSample { Connected = true };
			if (FourthPlugged || OneModel)
				pads[3] = new GamepadSample { Connected = true, Buttons = Fourth };
			return Route;
		}
	}

	sealed class Ids(Pad pad) : IPadIdentifier
	{
		public PadIdentity Identify(GamepadRoute route, int index)
			=> index > 0 && pad.OneModel ? index < 3 ? PadIdentity.FromXInput(0x2DC8, 0x3106, 0, 0, null)
				: new PadIdentity(PadOrigin.SteamVirtual, 0x28DE, 0x11FF, 1, 7, 0x2DC8, 0x3106, null)
			: index == 3 ? PadIdentity.FromFnaGuid("4c05e60c") : PadIdentity.FromXInput(0x045E, 0x0B12, 0, 0, null);
	}

	sealed class Game
	{
		public readonly Pad Pad = new();
		public readonly GamepadCapture Capture = new();
		public readonly SmashPauseMenuSystem Menus = new();
		public readonly SmashPauseMenuPlayer Player = new();
		public readonly ControllerSlotsSystem SlotSystem = new();
		public long Ms = 1000;
		public bool Focus = true, OtherPause;
		/// <summary>The fourth controller's fighter is in play: only then does LocalPads.Feed read it.</summary>
		public bool FourthLive = true;
		/// <summary>"Close Menu" clicked: Terraria's draw closes the window at the end of this frame.</summary>
		public bool ClickClose;
		/// <summary>What controller 0 held in the engine's latest step, and how many steps ran.</summary>
		public GamepadButtons EnginePad;
		/// <summary>The same for controller 3, and controller 0's analog trigger.</summary>
		public GamepadButtons EngineFourth, EngineFourthPressed;
		public float EngineTrigger;
		public bool EngineSwitch;
		public int Steps;
		/// <summary>Buttons that went down between two engine steps (what the fighter takes for a new press).</summary>
		public GamepadButtons EnginePressed;
		public int ReadsThisFrame;
		private int _frame;

		public Game()
		{
			Main.gameMenu = Main.dedServ = Main.drawingPlayerChat = Main.editSign = Main.editChest = Main.blockInput = false;
			Main.ingameOptionsWindow = Main.inFancyUI = Main.playerInventory = false;
			Main.hasFocus = true;
			Main.GameUpdateCount = 500;
			Main.netMode = 0;
			Main.LocalPlayer = new Player();
			IngameOptions.Opened = IngameOptions.Closed = 0;
			PlayerInput.Triggers = new TriggersPack();
			TerrariaLockout.Fighter = true;
			SmashPauseMenuPlayer.HeldSinceSelectScreen = false;
			PadReleaseMask.Reset();
			MeleeGamepads.ResetForTests();
			MeleeGamepads.Source = Pad;
			MeleeGamepads.Identifier = new Ids(Pad);
			MeleeTerraria.Common.UI.Css.CssSystem.CharacterScreenOpen = false;
			MeleeGamepads.ClockMs = () => Ms;
			MeleeGamepads.Focused = () => Main.hasFocus;
			MeleeGamepads.Log = null;
			SlotSystem.Unload();
			SlotSystem.Load();
			MeleeTerraria.Common.Multiplayer.MeleeMatchSetup.Seats = new[] { 0, -1, -1, -1 };
			Capture.Unload();
			Capture.Load();
			Capture.OnWorldLoad();
			Menus.Unload();
			Menus.Load();
			Player.Player = Main.LocalPlayer;
		}

		/// <summary>Terraria's own GamePadInput (only when the capture lets it run): Start = MapFull; Y = Inventory, B too in the menus.</summary>
		private bool TerrariaReadsPad()
		{
			if (!Main.hasFocus || !Pad.Plugged)
				return false;
			InputMode mode = Main.ingameOptionsWindow ? InputMode.XBoxGamepadUI : InputMode.XBoxGamepad;
			void Write(string key)
			{
				PlayerInput.Triggers.Current.KeyStatus[key] = true;
				PlayerInput.Triggers.Current.LatestInputMode[key] = mode;
			}
			if ((Pad.Held & Start) != 0)
				Write("MapFull");
			if ((Pad.Held & GamepadButtons.Y) != 0 || (Main.ingameOptionsWindow && (Pad.Held & GamepadButtons.B) != 0))
				Write("Inventory");
			return true;
		}

		public void Frame(GamepadButtons held = GamepadButtons.None)
		{
			Pad.Held = held;
			Ms += 16 + (_frame++ % 3 == 0 ? 1 : 0);
			Main.hasFocus = Focus;
			int reads = Pad.Reads;

			SlotSystem.UpdateUI(null);                                  // UpdateUIStates comes before PlayerInput
			Menus.UpdateUI(null);

			PlayerInput.Triggers.Reset();
			On_PlayerInput.Invoke(TerrariaReadsPad);
			PlayerInput.Triggers.Update();

			Player p = Main.LocalPlayer;
			TriggersSet current = PlayerInput.Triggers.Current;
			if (Main.ingameOptionsWindow || OtherPause)
			{
				p.controlInv = current.Inventory;                       // Main.DoUpdate_WhilePaused
				if (!p.controlInv)
					p.releaseInventory = true;
				else if (p.releaseInventory)
				{
					if (Main.ingameOptionsWindow)
						IngameOptions.Close();                          // Player.ToggleInv
					p.releaseInventory = false;
				}
				Player.UpdateAutopause();
			}
			else
			{
				Player.ProcessTriggers(current);                        // Player.Update
				p.controlInv = current.Inventory;
				Player.SetControls();
				if (!p.controlInv)
					p.releaseInventory = true;
				MeleeGamepads.Poll(Main.GameUpdateCount);               // MeleeControls.ReadController, then the engine step
				GamepadSample engine = PadReleaseMask.Filter(0, MeleeGamepads.Get(0));   // MeleeControls.ReadController
				GamepadButtons now = engine.Buttons;
				EngineTrigger = engine.LeftTrigger;
				EngineSwitch = engine.LeftTriggerSwitch;
				PadReleaseMask.StepAll();                                                 // LocalPads.Feed: every controller, then the live ones
				GamepadButtons fourth = FourthLive ? PadReleaseMask.Filter(3, MeleeGamepads.Get(3)).Buttons : GamepadButtons.None;
				EngineFourthPressed |= fourth & ~EngineFourth;
				EngineFourth = fourth;
				EnginePressed |= now & ~EnginePad;
				EnginePad = now;
				Steps++;
				Main.GameUpdateCount++;
			}

			if (ClickClose)
			{
				ClickClose = false;
				IngameOptions.Close();                                  // IngameOptions.Draw
			}
			ReadsThisFrame = Pad.Reads - reads;
		}

		public void Frames(int n, GamepadButtons held = GamepadButtons.None)
		{
			for (int i = 0; i < n; i++)
				Frame(held);
		}

		/// <summary>A match running, then Start pressed and let go: the options window is up and the world paused.</summary>
		public void OpenWithStart()
		{
			Frames(10);
			Frames(6, Start);
			Frames(10);
		}
	}

	public static int Run()
	{
		StartClosesTheWindow();
		StartOpensTheWindow();
		OneReadAFrame();
		FreshBeforeTheOtherQuestions();
		ClosingButtonStaysOffTheFighter();
		TheOtherControllers();
		ClosingWithoutAButton();
		TheModsOwnMenus();
		WhoseStart();
		FirstStartOfAPadThatIsBack();
		ARequestDoesNotOutliveTheScreen();
		Console.WriteLine($"PADPAUSE TESTS {total - failed}/{total}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	/// <summary>The reported bug: with the window up, one normal Start press (67-200 ms) closes it and it stays closed.</summary>
	static void StartClosesTheWindow()
	{
		var game = new Game();
		game.OpenWithStart();
		Check(Main.ingameOptionsWindow && IngameOptions.Opened == 1, "setup: Start in a match opens the options window");

		int cases = 0, reopened = 0, stillOpen = 0;
		for (int wait = 0; wait < 20; wait++)
			for (int hold = 4; hold <= 12; hold++)
			{
				game = new Game();
				game.OpenWithStart();
				game.Frames(wait);
				int opened = IngameOptions.Opened;
				game.Frames(hold, Start);
				game.Frames(30);
				cases++;
				if (IngameOptions.Opened != opened) reopened++;
				if (Main.ingameOptionsWindow) stillOpen++;
			}
		Check(reopened == 0, $"one Start press closes the window and nothing reopens it: reopened in {reopened}/{cases} cases (hold 67-200 ms)");
		Check(stillOpen == 0, $"one Start press leaves the window closed: still open in {stillOpen}/{cases} cases");

		game = new Game();
		game.OpenWithStart();
		game.Frames(90, Start);
		Check(!Main.ingameOptionsWindow && IngameOptions.Opened == 1 && IngameOptions.Closed == 1, "Start held 1.5 s closes the window once, no more");
		game.Frames(10);
		game.Frames(6, Start);
		Check(Main.ingameOptionsWindow && IngameOptions.Opened == 2, "after letting go, the next Start opens it again");
	}

	static void StartOpensTheWindow()
	{
		var game = new Game();
		game.Frames(10);
		game.Frames(60, Start);
		Check(Main.ingameOptionsWindow && IngameOptions.Opened == 1 && IngameOptions.Closed == 0, "a held Start opens the window and does not close it");
		game.Frames(20);
		Check(Main.ingameOptionsWindow, "the window stays up after Start is let go");
	}

	/// <summary>Normal play reads the controllers once a frame (GamepadCapture's read serves the engine of that tick); so does a paused frame.</summary>
	static void OneReadAFrame()
	{
		var game = new Game();
		game.Frames(5);
		var counts = new SortedSet<int>();
		int steps = game.Steps;
		for (int i = 0; i < 90; i++)
		{
			game.Frame(i % 7 == 0 ? GamepadButtons.A : GamepadButtons.None);
			counts.Add(game.ReadsThisFrame);
		}
		Check(game.Steps == steps + 90, "setup: the engine stepped every frame");
		Check(counts.Count == 1 && counts.Min == 1, "normal play: exactly one controller read a frame and a tick: " + string.Join(",", counts));
		game.Frame(GamepadButtons.X);
		Check(game.EnginePad == GamepadButtons.X, "the engine steps with the sample read in that same frame");

		game.OpenWithStart();
		ulong tick = Main.GameUpdateCount;
		counts.Clear();
		for (int i = 0; i < 40; i++)
		{
			game.Frame();
			counts.Add(game.ReadsThisFrame);
		}
		Check(Main.GameUpdateCount == tick && Main.ingameOptionsWindow, "setup: paused, the tick stands still");
		Check(counts.Count == 1 && counts.Min == 1, "paused: exactly one fresh read a frame, the tick standing still: " + string.Join(",", counts));
	}

	/// <summary>The fresh read comes before every other question of the frame: the capture itself answers for the controllers of now.</summary>
	static void FreshBeforeTheOtherQuestions()
	{
		var game = new Game();
		game.Frames(5);
		game.OtherPause = true;
		game.Frames(3);
		Check(GamepadCapture.Captured, "setup: a fighter with a controller, paused for another reason: captured");
		game.Pad.Plugged = false;
		game.Frame();
		Check(!GamepadCapture.Captured, "a controller unplugged while the tick stands still: the capture knows in that same frame");
		game.Pad.Plugged = true;
		game.Frame();
		Check(GamepadCapture.Captured, "and plugged back in, in that same frame");
	}
}

static partial class Program
{
	/// <summary>
	/// The window closes on a press with the button still down. The fighter's last step had it up, so an unfiltered step would act on it.
	/// B and Y close it here through the harness's Inventory trigger; A and RB stand for a click bound to them (ClickClose).
	/// </summary>
	static void ClosingButtonStaysOffTheFighter()
	{
		foreach (GamepadButtons button in new[] { GamepadButtons.B, GamepadButtons.Y, GamepadButtons.A, GamepadButtons.RightShoulder, GamepadButtons.LeftStick })
		{
			bool click = button is not (GamepadButtons.B or GamepadButtons.Y);
			int leaked = 0, waited = 0, open = 0, deaf = 0, late = 0;
			for (int hold = 2; hold <= 30; hold++)
			{
				var game = new Game();
				game.OpenWithStart();
				int steps = game.Steps;
				game.EnginePressed = GamepadButtons.None;
				game.ClickClose = click;
				game.Frames(hold, button);
				if (Main.ingameOptionsWindow) open++;
				if (game.Steps < steps + hold - 1) waited++;
				game.Frames(6);
				if ((game.EnginePressed & button) != 0) leaked++;
				game.Frames(4, button);
				if ((game.EnginePressed & button) == 0) deaf++;

				// the mod's read of the closing frame saw it up; Terraria's own read, a moment later, saw it down and closed the window
				game = new Game();
				game.OpenWithStart();
				game.EnginePressed = GamepadButtons.None;
				game.ClickClose = true;
				game.Frame();
				game.Frames(hold, button);
				if (game.EnginePressed != 0) late++;
			}
			Check(open == 0, $"{button} closes the options window: still open in {open}/29 cases");
			Check(waited == 0, $"{button} held after closing: the match runs at once (it waited in {waited}/29 cases)");
			Check(leaked == 0, $"the {button} that closed the window never reaches the fighter: it did in {leaked}/29 cases");
			Check(late == 0, $"nor when only Terraria's later read saw it: it did in {late}/29 cases");
			Check(deaf == 0, $"the next {button} press is the fighter's again ({deaf}/29 cases lost it)");
		}

		// another button is the fighter's while the closer is still down
		var other = new Game();
		other.OpenWithStart();
		other.EnginePressed = GamepadButtons.None;
		other.Frames(5, GamepadButtons.B);
		other.Frames(3, GamepadButtons.B | GamepadButtons.X);
		Check(other.EnginePressed == GamepadButtons.X, "a new press while the closer is still held reaches the fighter, alone");

		// the analog trigger too
		var trigger = new Game();
		trigger.OpenWithStart();
		trigger.ClickClose = true;
		trigger.Pad.LeftTrigger = 1f;
		trigger.Frames(10);
		Check(trigger.EngineTrigger == 0f, "a trigger bound to the click does not shield");
		trigger.Pad.LeftTrigger = 0f;
		trigger.Frames(2);
		trigger.Pad.LeftTrigger = 0.5f;
		trigger.Frames(2);
		Check(trigger.EngineTrigger == 0.5f, "let go and pulled again, it does");

		// the focus is lost as the window closes: the neutral samples do not use up the filter
		var away = new Game();
		away.OpenWithStart();
		away.EnginePressed = GamepadButtons.None;
		away.ClickClose = true;
		away.Frame(GamepadButtons.B);
		away.Focus = false;
		away.Frames(20, GamepadButtons.B);
		away.Focus = true;
		away.Frames(5, GamepadButtons.B);
		Check(away.EnginePressed == GamepadButtons.None, "focus lost and back with the button still down: still not a press");

		// the same a moment later, once the filter has already taken the closing press
		away = new Game();
		away.OpenWithStart();
		away.EnginePressed = GamepadButtons.None;
		away.Frames(4, GamepadButtons.B);
		away.Focus = false;
		away.Frames(20, GamepadButtons.B);
		away.Focus = true;
		away.Frames(5, GamepadButtons.B);
		Check(away.EnginePressed == GamepadButtons.None, "focus lost after the first filtered step: the closing button is still not a press");
		away.Frames(2);
		away.Frames(2, GamepadButtons.B);
		Check(away.EnginePressed == GamepadButtons.B, "and the next press is");

		// a shield held since before the pause, the focus lost as the window closes
		away = new Game();
		away.Pad.LeftTrigger = 1f;
		away.OpenWithStart();
		away.ClickClose = true;
		away.Frame();
		away.Focus = false;
		away.Frames(20);
		away.Focus = true;
		away.Frames(3);
		Check(away.EngineTrigger == 1f, "a shield held since before the pause survives a lost focus");

		// held before the pause, let go in the menu, pressed again to close it: a menu press
		var again = new Game();
		again.Pad.LeftTrigger = 1f;
		again.OpenWithStart();
		again.Pad.LeftTrigger = 0f;
		again.Frames(5);
		again.Pad.LeftTrigger = 1f;
		again.ClickClose = true;
		again.Frames(5);
		Check(again.EngineTrigger == 0f, "a trigger let go in the menu and pulled again to close it does not shield");
	}

	/// <summary>A controller that did not close the window neither stops the match nor loses what it was holding.</summary>
	static void TheOtherControllers()
	{
		var game = new Game();
		game.Pad.FourthPlugged = true;
		game.Pad.Fourth = GamepadButtons.X;
		game.OpenWithStart();
		Check(game.EngineFourth == GamepadButtons.X, "setup: the fourth controller holds X in the match");
		game.EngineFourthPressed = game.EnginePressed = GamepadButtons.None;
		int steps = game.Steps;
		game.ClickClose = true;                  // the mouse, or Esc
		game.Frame();
		game.Frames(90);
		Check(game.Steps == steps + 90, $"another controller holding a button does not hold the match: {game.Steps - steps}/90 steps");
		Check(game.EngineFourth == GamepadButtons.X && game.EngineFourthPressed == GamepadButtons.None, "a button held since before the pause stays held (a shield, a charge) and is no new press");
		game.Frame(GamepadButtons.A);
		Check((game.EnginePressed & GamepadButtons.A) != 0, "player one's one-frame tap is not lost");

		game = new Game();
		game.Pad.FourthPlugged = true;
		game.OpenWithStart();
		game.EngineFourthPressed = GamepadButtons.None;
		game.Pad.Fourth = GamepadButtons.X;      // pressed inside the menu
		game.ClickClose = true;
		game.Frames(10);
		Check(game.EngineFourthPressed == GamepadButtons.None, "a press another controller made while the window was up is not the fighter's");
		game.Pad.Fourth = GamepadButtons.None;
		game.Frame();
		game.Pad.Fourth = GamepadButtons.X;
		game.Frame();
		Check(game.EngineFourthPressed == GamepadButtons.X, "its next one is");

		// its fighter is out while the window closes and comes back later: what it holds then was pressed in the match
		game = new Game();
		game.Pad.FourthPlugged = true;
		game.FourthLive = false;
		game.OpenWithStart();
		game.ClickClose = true;
		game.Frames(30);
		game.Pad.Fourth = GamepadButtons.X;
		game.Frames(10);
		game.FourthLive = true;
		game.Frame();
		Check(game.EngineFourth == GamepadButtons.X, "a button pressed while its fighter was out, long after the pause, is not hidden when it comes back");
	}

	/// <summary>Nothing held, or nothing of the fighter's: the close costs no extra paused frame.</summary>
	static void ClosingWithoutAButton()
	{
		var game = new Game();
		game.OpenWithStart();
		int steps = game.Steps;
		game.ClickClose = true;                  // the mouse on "Close Menu"
		game.Frame();
		game.Frame();
		Check(game.Steps == steps + 1, "closed with the mouse: the very next frame runs");

		game = new Game();
		game.OpenWithStart();
		steps = game.Steps;
		game.Frames(6, Start);
		Check(!Main.ingameOptionsWindow && game.Steps == steps + 5, "closed with Start: the match runs from the next frame, Start still down");

		game = new Game();
		game.OpenWithStart();
		game.Frames(3, GamepadButtons.B);
		game.Menus.OnWorldUnload();
		game.EnginePressed = GamepadButtons.None;
		game.Frame(GamepadButtons.B);
		Check(game.EnginePressed == GamepadButtons.B, "a world unloaded forgets the filter");
	}

	/// <summary>
	/// astra-r2: the mod's pause menu and the stage select close when the buttons they read are up. A controller set up with Y to attack and LB to
	/// shield is still holding a fight action then: not the fighter's until it is let go. Their calls, in their order (PauseMenuTests reads them).
	/// </summary>
	static void TheModsOwnMenus()
	{
		foreach (var (button, action) in new[] { (GamepadButtons.Y, GamepadButtons.A), (GamepadButtons.LeftShoulder, GamepadButtons.None) })
		{
			var game = new Game();
			game.Pad.Mapping = s => new GamepadSample
			{
				Connected = true, ActionMapped = true, HasTriggerSwitches = true, Buttons = s.Held(GamepadButtons.Y) ? GamepadButtons.A : GamepadButtons.None,
				LeftTrigger = s.Held(GamepadButtons.LeftShoulder) ? 1f : 0f, LeftTriggerSwitch = s.Held(GamepadButtons.LeftShoulder),
			};
			bool Plays() => action != GamepadButtons.None ? game.EnginePad == action : game.EngineTrigger > 0f || game.EngineSwitch;
			void Menu(int frames, GamepadButtons held)
			{
				game.OtherPause = true;
				for (int i = 0; i < frames; i++)
				{
					game.Frame(held);
					PadReleaseMask.WhileOpen();
				}
				PadReleaseMask.Arm();
				game.OtherPause = false;
			}
			game.Frames(10);
			game.Frame(button);
			Check(Plays(), $"setup: {button} plays its action");
			game.Frames(3);
			Menu(5, button);
			game.EnginePressed = GamepadButtons.None;
			game.Frames(20, button);
			Check(!Plays() && game.EnginePressed == GamepadButtons.None, $"the mod's menu closed with {button} pressed in it: the fighter gets nothing while it stays down");
			game.Frame();
			game.Frame(button);
			Check(Plays(), $"... and its next press plays ({button})");
			Menu(5, button);
			game.Frame(button);
			Check(Plays(), $"held since before the menu, {button} goes on");
		}
	}

	/// <summary>fix-1225-t (O16-H2): a player's controller that dropped and is back pauses with Start; only a new one's Start opens the select screen.</summary>
	static void WhoseStart()
	{
		foreach (string who in new[] { "new", "port", "slot" })
		{
			var game = new Game();
			MeleeTerraria.Common.Multiplayer.MeleeMatchSetup.Seats = new[] { 0, who == "port" ? 3 : -1, -1, -1 };
			game.Pad.FourthPlugged = who != "new";
			game.Frames(30);
			if (who == "slot")
				Check(ControllerSlotsSystem.Slots.TryJoin(3, MeleeGamepads.Devices) == ControllerSlots.JoinResult.Joined, "setup: the fourth pad holds a slot");
			game.Pad.FourthPlugged = false;
			game.Frames(30);
			game.Pad.FourthPlugged = true;
			game.Frames(30);
			MeleeTerraria.Common.UI.Css.CssSystem.Asked = 0;
			game.Pad.Fourth = Start;
			game.Frame();
			Check(MeleeTerraria.Common.UI.Css.CssSystem.Asked == (who == "new" ? 1 : 0), $"Start of a controller that is back ({who}): select screen asked {MeleeTerraria.Common.UI.Css.CssSystem.Asked} times");
			Check(who == "new" || Main.ingameOptionsWindow, $"Start of a player's controller that is back ({who}): the pause");
		}
	}

	/// <summary>
	/// fix-1225-aa: a controller that plays only through its slot is back: its very first Start pauses, however short the press, although the slot is
	/// given back by that same press.
	/// </summary>
	static void FirstStartOfAPadThatIsBack()
	{
		foreach (int hold in new[] { 1, 6 })
		{
			var game = new Game();
			game.Pad.Route = GamepadRoute.Fna;
			game.Pad.FourthPlugged = true;
			game.Frames(10);
			Check(ControllerSlotsSystem.Slots.TryJoin(3, MeleeGamepads.Devices) == ControllerSlots.JoinResult.Joined, "setup: the fourth pad joins a slot");
			game.Frames(10);
			game.Pad.FourthPlugged = false;
			game.Frames(30);
			game.Pad.FourthPlugged = true;
			game.Frames(30);
			Check(MeleeGamepads.IsPresent(3) && !MeleeGamepads.IsConnected(3), "setup: back, it waits for a button");
			MeleeTerraria.Common.UI.Css.CssSystem.Asked = 0;
			game.Pad.Fourth = Start;
			game.Frames(hold);
			game.Pad.Fourth = GamepadButtons.None;
			game.Frames(5);
			Check(Main.ingameOptionsWindow && IngameOptions.Opened == 1, $"a pad back in its slot, its first Start held {hold} frame(s): the pause (opened {IngameOptions.Opened})");
			Check(MeleeTerraria.Common.UI.Css.CssSystem.Asked == 0, "... and no select screen");
			Check(ControllerSlotsSystem.Slots.IndexOfSlot(1, MeleeGamepads.Devices) == 3, "... and it has its slot again");
		}
	}
}

static partial class Program
{
	/// <summary>
	/// astra-r2: an LB + RB for a slot whose controller is gone waits a few frames for the same press on the other kind of entry (JoinEcho). A
	/// screen that opens meanwhile answers the joins itself: the request does not come true after it, nor does a pair pressed on it.
	/// </summary>
	static void ARequestDoesNotOutliveTheScreen()
	{
		const GamepadButtons Pair = GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder;
		Game Lost()
		{
			var game = new Game();
			game.Pad.FourthPlugged = true;
			game.Frames(10);
			Check(ControllerSlotsSystem.Slots.TryJoin(3, MeleeGamepads.Devices) == ControllerSlots.JoinResult.Joined, "setup: the fourth pad holds a slot");
			game.Pad.FourthPlugged = false;
			game.Frames(30);
			game.Pad.OneModel = true;
			game.Frames(30);
			return game;
		}
		bool Took() => ControllerSlotsSystem.Slots.IndexOfSlot(1, MeleeGamepads.Devices) == 3;

		Game g = Lost();
		Check(!Took(), "setup: the slot waits for a controller");
		g.Pad.Fourth = Pair;
		g.Frames(3);
		Check(!Took(), "setup: the request waits for its echo");
		g.Frames(JoinEcho.Frames + 2);
		Check(Took(), "LB + RB takes the waiting slot when no echo comes");

		g = Lost();
		g.Pad.Fourth = Pair;
		g.Frames(3);
		g.Pad.Fourth = GamepadButtons.None;
		MeleeTerraria.Common.UI.Css.CssSystem.CharacterScreenOpen = true;
		g.Frames(20);
		MeleeTerraria.Common.UI.Css.CssSystem.CharacterScreenOpen = false;
		g.Frames(20);
		Check(!Took(), "a request that waited when the select screen opened takes no slot after it");
		g.Pad.Fourth = Pair;
		g.Frames(JoinEcho.Frames + 5);
		Check(Took(), "... and a new press does");

		g = Lost();
		ControllerSlotsSystem.ScreenOpen = true;
		g.Frames(5);
		g.Pad.Fourth = Pair;
		g.Frames(5);
		ControllerSlotsSystem.ScreenOpen = false;
		g.Frames(20);
		Check(!Took(), "LB + RB pressed on the Controllers screen and still held when it closes takes no slot");
		g.Pad.Fourth = GamepadButtons.None;
		g.Frames(3);
		g.Pad.Fourth = Pair;
		g.Frames(JoinEcho.Frames + 5);
		Check(Took(), "... let go and pressed again it does");
	}
}

static class Entry
{
	static int Main() => Program.Run();
}
