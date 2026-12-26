// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>Where the transaction stands (see <see cref="AnchorFlow"/>).</summary>
	public enum AnchorFlowState
	{
		/// <summary>Nothing is going on: key G and the Start menu's option may begin one.</summary>
		Idle,
		/// <summary>Key G's question is on screen (the world paused).</summary>
		Asking,
		/// <summary>An answer was given: the window is gone and the world stays paused until every button that gave it is up.</summary>
		Closing,
		/// <summary>The Terrasmash main screen (mode menu), the character screen or the stage select of this transaction is up.</summary>
		InMenus,
	}

	/// <summary>What began the transaction.</summary>
	public enum AnchorFlowOrigin
	{
		None,
		/// <summary>G or a Select tap with Main menu: "Are you sure you want to go back to main menu?".</summary>
		KeyG,
		/// <summary>The pause menu's "Go back to Terrasmash Main Menu" (U19, g57).</summary>
		StartMenu,
		/// <summary>The Terrasmash pause menu (Common/Terrasmash/PauseMenu.cs): Main screen, or Back to character selection.</summary>
		PauseMenu,
	}

	/// <summary>What the host does with a press of key G.</summary>
	public enum KeyGAction
	{
		/// <summary>Nothing (a transaction is already running).</summary>
		Ignore,
		/// <summary>Fast anchor, or the menu cannot open and no anchor is placed: the arena anchor at the feet at once.</summary>
		PlaceAnchorNow,
		/// <summary>Fast anchor with an anchor already placed, or the menu cannot open: the anchor goes, without asking.</summary>
		RemoveAnchorNow,
		/// <summary>R13: the question window opens; the anchor snapshot is taken.</summary>
		Ask,
	}

	/// <summary>What the host does after a frame of <see cref="AnchorFlow.ReleaseStep"/>.</summary>
	public enum ReleaseResult
	{
		/// <summary>A button that gave the answer is still held: keep the world paused.</summary>
		Wait,
		/// <summary>Yes / Go back: open the Terrasmash main screen now, then report it with <see cref="AnchorFlow.MenusOpened"/>.</summary>
		OpenMainScreen,
		/// <summary>No: the transaction is over and nothing changed (rolled back).</summary>
		RolledBack,
	}

	/// <summary>The screen a transaction opens when its answer is applied.</summary>
	public enum FlowScreen
	{
		/// <summary>Key G's Yes: Melee's mode menu (VS. Mode: TERRASMASH / Melee / Special Melee / Custom Rules), as at the world's entry.</summary>
		ModeMenu,
		/// <summary>
		/// The character screen. g57 no longer opens it from the pause row (that row opens <see cref="ModeMenu"/>). The Terrasmash
		/// pause menu's "Back to character selection" opens it in the mode of the match, with the match's ports and picks.
		/// </summary>
		TerrasmashCharacterScreen,
	}

	/// <summary>
	/// R13 / U19 as one transaction (Terraria-free; the host is Common/Terrasmash/AnchorFlowSystem):
	///
	///   Idle --G or Select (Main menu, menus available)--> Asking. An anchor already placed still asks (Yes ends it).
	///   Asking --Yes / No--> Closing --every button up, seen with focus (no time limit)--> Yes: InMenus (the mode menu
	///        opens, then the fight ends) | No: Idle (an anchor that was placed stays)
	///   Idle --pause row "Go back to Terrasmash Main Menu"--> Closing --buttons up--> InMenus (the same mode menu;
	///        the fight in progress ends only once it is up)
	///   Idle --Terrasmash pause menu: Main screen / Back to character selection--> Closing --buttons up--> InMenus (the mode
	///        menu, or the character screen with the match's ports; the fight in progress ends only once it is up)
	///   InMenus --TERRASMASH Start / stage confirmed--> Idle (committed)   InMenus --no Melee screen up any more--> Idle
	///   any --Invalidate (world left, player dead, the main screen could not open)--> Idle
	///   InMenus reached, then an end without a commit --> RestoreDue: the host puts back what the screens changed
	///
	/// Nothing of the match (mode, anchor, fighter, plan) is applied before the commit: the screens build a new plan, which the
	/// existing match start applies at its Start / stage confirm. The screens do write some shared state on the way (review R1
	/// finding 2: the select screen sets the shared match setup's doors and controllers as players join or change a door, and
	/// the stage select's Back writes its plan's doors there; a Start remembers its plan). The host takes a snapshot of all of
	/// it right before the screens open (AnchorFlowSystem: MeleeMatchSetup.Capture and the select screen's last plan) and
	/// restores it whenever the transaction ends without a commit (<see cref="RestoreDue"/>). So "No", Back, focus loss or a
	/// closed screen leave the game as it was. Every answer is a press edge: a button held when the window opens, or when the
	/// focus comes back, is not an answer until it is released (AnchorPrompt), and the world stays paused after an answer until
	/// the buttons are seen up with focus, however long that takes (review R1 finding 3: no time limit hands a held button to
	/// the fighter).
	/// </summary>
	public sealed class AnchorFlow
	{
		/// <summary>Frames (with focus) the release guard waits before the host shows "release the buttons" (it never gives up).</summary>
		public const int ReleaseHintFrames = 60;

		public AnchorFlowState State { get; private set; }

		public AnchorFlowOrigin Origin { get; private set; }

		/// <summary>The answer the Closing state applies.</summary>
		public bool ChoseYes { get; private set; }

		/// <summary>The anchor tile under the feet when G was pressed (R13: where the stage select's ring starts), or -1.</summary>
		public int AnchorTileX { get; private set; } = -1;

		public int AnchorTileY { get; private set; } = -1;

		public int ClosingFrames { get; private set; }

		/// <summary>The screen a pause-menu transaction opens (<see cref="RequestFromPauseMenu"/>).</summary>
		private FlowScreen _pauseScreen = FlowScreen.ModeMenu;

		/// <summary>How the last transaction ended (for the log): "committed: ...", "rolled back: ...", "invalidated: ...".</summary>
		public string LastEnd { get; private set; }

		/// <summary>The screens were opened in this transaction (they may have written shared state since the snapshot).</summary>
		public bool ScreensReached { get; private set; }

		/// <summary>The last transaction reached the screens and ended without a commit: the snapshot must be restored.</summary>
		public bool RestoreDue { get; private set; }

		/// <summary>True once per <see cref="RestoreDue"/>: the host restores its snapshot now (or as soon as no screen is up).</summary>
		public bool TakeRestore()
		{
			bool due = RestoreDue;
			RestoreDue = false;
			return due;
		}

		/// <summary>The transitions taken, oldest first (tests and the log).</summary>
		public readonly List<string> Trace = new();

		public bool Busy => State != AnchorFlowState.Idle;

		/// <summary>The world stays paused (single player) while the question or the release guard is up.</summary>
		public bool PausesWorld => State == AnchorFlowState.Asking || State == AnchorFlowState.Closing;

		/// <summary>
		/// BACK on the screen the pause menu's "Back to character selection" opened leaves the screens (Grok review: it used to go to the mode
		/// menu, where B at the top of the list does nothing, so the transaction never ended and the next Start threw the snapshot away). The
		/// screen closes, <see cref="Watch"/> sees no screen up, and the snapshot is put back (<see cref="RestoreDue"/>).
		/// </summary>
		public bool BackLeavesScreens => State == AnchorFlowState.InMenus && Origin == AnchorFlowOrigin.PauseMenu && _pauseScreen == FlowScreen.TerrasmashCharacterScreen;

		/// <summary>
		/// The screen this transaction opens. g57: the pause row and Yes both open the mode menu. The Terrasmash pause menu
		/// opens the screen its entry named.
		/// </summary>
		public FlowScreen ScreenToOpen => Origin == AnchorFlowOrigin.PauseMenu ? _pauseScreen : FlowScreen.ModeMenu; // g57-menu: pause row and Yes open the mode menu

		/// <summary>Yes, the pause row and the pause menu's entries end the fight once that screen is up. Fast anchor never gets here.</summary>
		public bool EndsFightWhenOpened => Origin == AnchorFlowOrigin.KeyG || Origin == AnchorFlowOrigin.StartMenu || Origin == AnchorFlowOrigin.PauseMenu; // g57-fight

		/// <summary>R13: the stage select of this transaction starts on the anchor tile of key G (null: the screen's own default).</summary>
		public (int X, int Y)? StageStart
			=> State == AnchorFlowState.InMenus && Origin == AnchorFlowOrigin.KeyG && AnchorTileX >= 0 && AnchorTileY >= 0
				? (AnchorTileX, AnchorTileY) : null;

		/// <summary>
		/// A press that passed the key's own gates (no Melee screen up, the fighter active, the engine on).
		/// <paramref name="fast"/>: place or remove at once (the option is Fast anchor, the dedicated Fast anchor key, or Select was held).
		/// <paramref name="menusAvailable"/>: the main menu can open now (single player, no screen up);
		/// <paramref name="anchorActive"/>: an anchor is placed.
		/// Fast anchor places or removes at once. Main menu asks, even when an anchor is placed: Yes ends that fight,
		/// No leaves it. When the menu cannot open, the old toggle remains (there is no question to show).
		/// <paramref name="fastAllowed"/>: the fast anchor works in this mode (Terrasmash only, user rule 2026-10-22). When it does not,
		/// every press that would place or remove the anchor at once (the Fast anchor key, a Select hold, the pause menu's entry, the
		/// Fast anchor option, the toggle a Main menu press falls back to when the menus cannot open) is ignored. The question still opens.
		/// </summary>
		public KeyGAction KeyG(bool fast, bool anchorActive, bool menusAvailable, int feetTileX, int feetTileY, bool fastAllowed = true)
		{
			if (Busy)
				return KeyGAction.Ignore;
			if (fast || !menusAvailable)
				return !fastAllowed ? KeyGAction.Ignore : anchorActive ? KeyGAction.RemoveAnchorNow : KeyGAction.PlaceAnchorNow;
			Origin = AnchorFlowOrigin.KeyG;
			// Not a "fight here" ring. The next stage select starts where it usually does, as the pause row's does.
			AnchorTileX = AnchorTileY = -1;
			ChoseYes = false;
			Go(AnchorFlowState.Asking, $"main menu button at tile ({feetTileX}, {feetTileY})");
			return KeyGAction.Ask;
		}

		/// <summary>The question's answer (once). False when no question is up.</summary>
		public bool Answer(bool yes)
		{
			if (State != AnchorFlowState.Asking)
				return false;
			ChoseYes = yes;
			ClosingFrames = 0;
			Go(AnchorFlowState.Closing, yes ? "Yes" : "No");
			return true;
		}

		/// <summary>The pause row "Go back to Terrasmash Main Menu" was picked. False when a transaction is running.</summary>
		public bool RequestGoBack()
		{
			if (Busy)
				return false;
			Origin = AnchorFlowOrigin.StartMenu;
			AnchorTileX = AnchorTileY = -1;
			ChoseYes = true;
			ClosingFrames = 0;
			Go(AnchorFlowState.Closing, MainScreenReturn.Label);
			return true;
		}

		/// <summary>
		/// The Terrasmash pause menu's "Main screen" (<see cref="FlowScreen.ModeMenu"/>) or "Back to character selection"
		/// (<see cref="FlowScreen.TerrasmashCharacterScreen"/>). The menu already waited for its buttons; the release guard runs
		/// once more anyway (one frame when nothing is held). False when a transaction is running.
		/// </summary>
		public bool RequestFromPauseMenu(FlowScreen screen)
		{
			if (Busy)
				return false;
			Origin = AnchorFlowOrigin.PauseMenu;
			_pauseScreen = screen;
			AnchorTileX = AnchorTileY = -1;
			ChoseYes = true;
			ClosingFrames = 0;
			Go(AnchorFlowState.Closing, screen == FlowScreen.TerrasmashCharacterScreen ? "pause menu: back to character selection" : "pause menu: main screen");
			return true;
		}

		/// <summary>
		/// One frame of the release guard (Closing). Without the window's focus nothing is counted: a button cannot be seen
		/// released, and a lost focus never confirms. <paramref name="anyHeld"/>: any button that can answer is down.
		/// </summary>
		public ReleaseResult ReleaseStep(bool anyHeld, bool focus)
		{
			if (State != AnchorFlowState.Closing)
				return ReleaseResult.Wait;
			if (!focus)
				return ReleaseResult.Wait;
			ClosingFrames++;
			if (anyHeld)
				return ReleaseResult.Wait;
			if (!ChoseYes)
			{
				End("rolled back: No (nothing changed)");
				return ReleaseResult.RolledBack;
			}
			ScreensReached = true;
			Go(AnchorFlowState.InMenus, "buttons released: the main screen opens");
			return ReleaseResult.OpenMainScreen;
		}

		/// <summary>After <see cref="ReleaseResult.OpenMainScreen"/>: whether the main screen did open (false ends the transaction).</summary>
		public void MenusOpened(bool ok, string why = null)
		{
			if (State != AnchorFlowState.InMenus)
				return;
			if (!ok)
				End("rolled back: the main screen could not open" + (why != null ? " (" + why + ")" : ""));
			else
				Trace.Add("main screen up");
		}

		/// <summary>The screens started a match (TERRASMASH Start, a stage confirmed): the new plan is the game's now.</summary>
		public void Commit(string what)
		{
			if (State == AnchorFlowState.InMenus)
				End("committed: " + what, committed: true);
		}

		/// <summary>The screens closed without a start (Back out of the mode menu, a screen that could not open).</summary>
		public void MenusClosed(string why)
		{
			if (State == AnchorFlowState.InMenus)
				End("rolled back: " + why);
		}

		/// <summary>
		/// Once per frame while InMenus: <paramref name="anyScreenUp"/> = a Melee screen (mode menu, character screen, stage
		/// select) is up or closing. The screens hand over to each other within one frame (character screen Back -> mode menu,
		/// Start -> stage select, stage Back -> character screen), so only Back out of the mode menu leaves none up: the end.
		/// </summary>
		public void Watch(bool anyScreenUp)
		{
			if (State == AnchorFlowState.InMenus && !anyScreenUp)
				MenusClosed("the screens closed without a start");
		}

		/// <summary>The transaction cannot go on (the world was left, the player died, the window lost its world).</summary>
		public void Invalidate(string why)
		{
			if (Busy)
				End("invalidated: " + why);
		}

		private void Go(AnchorFlowState s, string why)
		{
			Trace.Add($"{State} -> {s} ({why})");
			State = s;
		}

		private void End(string how, bool committed = false)
		{
			Trace.Add($"{State} -> Idle ({how})");
			LastEnd = how;
			RestoreDue = ScreensReached && !committed;
			ScreensReached = false;
			State = AnchorFlowState.Idle;
			Origin = AnchorFlowOrigin.None;
			_pauseScreen = FlowScreen.ModeMenu;
			AnchorTileX = AnchorTileY = -1;
			ChoseYes = false;
			ClosingFrames = 0;
		}
	}

	/// <summary>One frame of the question window's input (held buttons; the window makes the edges).</summary>
	public struct PromptInput
	{
		public bool Focus;
		public bool Left, Right, Confirm, Cancel;
		/// <summary>The option under the mouse (0 Yes, 1 No, -1 none), from the drawing.</summary>
		public int Hovered;
		/// <summary>The option clicked this frame (a press of the left button over it, with the focus), or -1.</summary>
		public int Clicked;
	}

	/// <summary>
	/// R13's question window as a state machine (Terraria-free): the exact question and answers, a highlighted answer (Yes
	/// first), left / right or the mouse move the highlight, A / Enter / a click answers, B / Escape is No. Every answer is a
	/// press edge, so whatever is held when it opens (or when the focus comes back) must be released first.
	/// </summary>
	public sealed class AnchorPrompt
	{
		/// <summary>The question (g57). The user's wording, with the typo fixed.</summary>
		public const string Question = "Are you sure you want to go back to main menu?";

		/// <summary>The user's exact answers (R13), in their order.</summary>
		public static readonly string[] Answers = { "Yes", "No" };

		public int Selected { get; private set; }

		public bool Finished { get; private set; }

		/// <summary>The answer once <see cref="Finished"/>.</summary>
		public bool Yes { get; private set; }

		/// <summary>Sounds this frame asked for: 0 back, 1 forward, 2 move.</summary>
		public readonly List<int> Sounds = new();

		// Held when the window opens (key G's frame): nothing counts until released.
		private bool _prevLeft = true, _prevRight = true, _prevConfirm = true, _prevCancel = true;
		private int _lastHovered = -1;

		public void Step(in PromptInput input)
		{
			Sounds.Clear();
			if (Finished)
				return;
			if (!input.Focus)
			{
				_prevLeft = _prevRight = _prevConfirm = _prevCancel = true;
				return;
			}
			bool left = input.Left && !_prevLeft, right = input.Right && !_prevRight;
			bool confirm = input.Confirm && !_prevConfirm, cancel = input.Cancel && !_prevCancel;
			_prevLeft = input.Left; _prevRight = input.Right; _prevConfirm = input.Confirm; _prevCancel = input.Cancel;
			int before = Selected;
			if (input.Hovered != _lastHovered && input.Hovered >= 0 && input.Hovered < Answers.Length)
				Selected = input.Hovered;
			_lastHovered = input.Hovered;
			if (left)
				Selected = 0;
			if (right)
				Selected = Answers.Length - 1;
			if (Selected != before)
				Sounds.Add(2);
			if (input.Clicked >= 0 && input.Clicked < Answers.Length)
				Finish(input.Clicked == 0);
			else if (confirm)
				Finish(Selected == 0);
			else if (cancel)
				Finish(false);
		}

		/// <summary>Escape from the keyboard: No.</summary>
		public void Leave()
		{
			Sounds.Clear();
			if (!Finished)
				Finish(false);
		}

		private void Finish(bool yes)
		{
			Finished = true;
			Yes = yes;
			Sounds.Add(yes ? 1 : 0);
		}
	}

	/// <summary>U19: the Start menu's option (Terraria-free part).</summary>
	public static class MainScreenReturn
	{
		/// <summary>The pause-menu row (g57). It opens the Terrasmash Main Menu, the same screen Yes opens.</summary>
		public const string Label = "Go back to Terrasmash Main Menu";

		/// <summary>Why the option is not offered now, or null (the host passes its live facts in).</summary>
		public static string Refusal(bool singlePlayer, bool fighterActive, bool flowBusy, bool screenUp, bool matchEndRunning)
		{
			if (!singlePlayer)
				return "the Melee screens open in single player only";
			if (!fighterActive)
				return "no Melee fighter is playing";
			if (flowBusy)
				return "the main screen is already on its way";
			if (screenUp)
				return "a Melee screen is up";
			if (matchEndRunning)
				return "the match end (GAME! / results / Sudden Death) is running";
			return null;
		}
	}
}
