// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;
using MeleeTerraria.Common.Systems;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// Keeps controller 1 away from Terraria's own actions while the Melee fighter (or the select screen) has the
	/// controllers: docs/MULTIPLAYER_CAMERA_BLASTZONES.md 5.2.
	///
	/// How: a detour on PlayerInput.GamePadInput that returns false without reading anything, which is exactly the early
	/// exit Terraria takes itself when Main.SettingBlockGamepadsEntirely is true (IL of GamePadInput: the flag is tested
	/// right after the GetState loop and returns false). Doing it in the detour instead of writing the flag means
	/// Main.SaveSettings can never persist a forced value into config.json (it writes that flag, and the in-game
	/// options menu calls SaveSettings when it closes), and the user's own setting is never touched.
	///
	/// What it covers: every gamepad trigger of Terraria (movement, jump, use item, grapple, mount, inventory, map,
	/// hotbar, the gamepad cursor, the Melee keybinds bound to controller buttons) for the frames it is on.
	/// PlayerInput.UpdateInput clears both thumbsticks every tick before GamePadInput, so nothing stale survives.
	/// Keyboard and mouse are untouched: the inventory still opens with the mouse, Escape still opens the menu. The one
	/// thing passed through is the controller's Start, as Terraria's MapFull trigger (<see cref="ForwardStart"/>), for
	/// the pause menu of SmashPauseMenu. TerrariaLockout (agent w1-lockout) blocks the EFFECTS on the Player; this
	/// capture keeps the controller out of Terraria's input altogether, so the two never disagree.
	///
	/// When: "Direct Controller Input" on, a controller connected, in a world, and either the local fighter owns the
	/// input (MatchModeSystem.MatchActive: Melee mode on and Terraria not holding the player for a mount, a hook, a
	/// pulley, sleep or death) or a screen holds the controllers (MeleeGamepads.Hold, IMeleeMatchSetup.HoldControllers).
	/// The in-game options menu gives the controller back to Terraria. While that window is open a mostly-vertical left
	/// stick becomes one Up or Down step (<see cref="StepPauseStick"/>): GamePadInput's cone would otherwise drop it.
	/// While Terraria holds the player (mounted,
	/// hooked, dead) the controller is Terraria's, so it can dismount, unhook and respawn with it: the contract's
	/// hand-back.
	/// </summary>
	public class GamepadCapture : ModSystem
	{
		private static bool _wasCaptured;
		private static readonly ControllerJoinGate Join = new();
		// Round 3: whether ForwardStart may hand a held Start to Terraria this tick (PauseStartGate: not while typing, and after typing
		// only once a release was seen). Stepped every tick the capture code runs, whether or not the controllers are captured.
		private static readonly PauseStartGate PauseGate = new();
		private static bool _pauseStartOpen = true;
		public override void OnWorldLoad() { Join.Reset(); PauseGate.Reset(); _pauseStartOpen = true; }

		/// <summary>True on the ticks Terraria's own gamepad input is skipped.</summary>
		public static bool Captured { get; private set; }

		public override void Load()
		{
			On_PlayerInput.GamePadInput += SkipWhileCaptured;
		}

		public override void Unload()
		{
			On_PlayerInput.GamePadInput -= SkipWhileCaptured;
			MeleeGamepads.ClearHolds();
			Join.Reset();
			PauseGate.Reset();
			_pauseStartOpen = true;
			_wasCaptured = false;
			Captured = false;
		}

		public override void OnWorldUnload()
		{
			MeleeGamepads.ClearHolds();
			Join.Reset();
			PauseGate.Reset();
			_pauseStartOpen = true;
		}

		private static bool SkipWhileCaptured(On_PlayerInput.orig_GamePadInput orig)
		{
			bool capture = ShouldCapture();
			if (!Main.dedServ && !Main.gameMenu)
			{
				MeleeGamepads.Poll(Main.GameUpdateCount);
				int start = 0;
				for (int i = 0; i < MeleeGamepads.MaxPads; i++)
					if (MeleeGamepads.Get(i).Held(GamepadButtons.Start)) start |= 1 << i;
				// Round 3 (question 114): Start -> pause does nothing while typing and waits for a release after it. Named on purpose, like the
				// call below: tools/ui checks each argument against what it must read.
				_pauseStartOpen = PauseGate.Step(
					forwardable: ControllerJoinGate.PauseStartForwarded(
						chatOpen: Main.drawingPlayerChat, editingSign: Main.editSign, editingChest: Main.editChest, inputBlocked: Main.blockInput),
					startHeld: start != 0, focused: Main.hasFocus && MeleeGamepads.LastPollFocused);
				// Named on purpose: tools/ui checks each argument here against the flag it must read (row 8, round 2: typing blocks it).
				bool allowed = ControllerJoinGate.Allowed(
					direct: MeleeControls.ControllersDirect, engineOn: Common.Configs.EngineConfig.Enabled,
					optionsOpen: Main.ingameOptionsWindow, fancyUi: Main.inFancyUI,
					screenOpen: Common.UI.Css.CssMatchStart.ScreenOpen, inputLocked: Common.UI.Css.CssMatchStart.InputLocked,
					hudVisible: Common.UI.Css.CssMatchStart.HudVisible, resultsActive: Common.UI.Results.ResultsSystem.Active,
					flowBusy: Common.Terrasmash.AnchorFlowSystem.Flow.Busy,
					singlePlayer: Main.netMode == Terraria.ID.NetmodeID.SinglePlayer, dead: Main.LocalPlayer?.dead ?? true,
					chatOpen: Main.drawingPlayerChat, editingSign: Main.editSign, editingChest: Main.editChest, inputBlocked: Main.blockInput,
					inventoryOpen: Main.playerInventory, talkingToNpc: (Main.LocalPlayer?.talkNPC ?? -1) >= 0,
					npcChatShown: !string.IsNullOrEmpty(Main.npcChatText));
				if (Join.Step(MeleeGamepads.ConnectedMask, start, Common.UI.Css.CssMatchStart.ScreenOpen, allowed, Main.hasFocus && MeleeGamepads.LastPollFocused))
					capture = Common.UI.Css.CssSystem.Open("new controller Start") || capture;
			}
			Captured = capture;
			if (capture != _wasCaptured)
			{
				_wasCaptured = capture;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(capture
					? "[input] the controllers belong to Melee now: Terraria's own gamepad actions are off (keyboard and mouse still work)"
					: "[input] the controllers are Terraria's again (menu, mount, hook, death, or Melee mode off)");
			}
			if (!capture)
			{
				bool read = orig();
				// The options window is the one place the stick must drive Terraria's menu. orig() has already stored
				// GamepadThumbstickLeft; the cone inside it may have refused the step. Keyboard and mouse are not read.
				if (Main.ingameOptionsWindow)
					StepPauseStick();
				return read;
			}
			ForwardStart();
			return false;
		}

		/// <summary>
		/// One vertical step from the left stick while the pause menu (Main.ingameOptionsWindow) is open and the capture
		/// is off, so a stick that is down but not perfectly straight still reaches every row, including "Go back to
		/// Terrasmash Main Menu". Reads the stick Terraria just stored (no second Y flip, no second invert).
		///
		/// Writes Up or Down, never both, and does not also write MenuUp/MenuDown. The navigator moves only when Y is
		/// exactly -1 or +1 (UILinkPointNavigator.cs:250-257). GetNavigatorDirections is not in the IL dump; if it adds
		/// the Menu* family on top of Up/Down while this window is open, setting both makes Y = 2 and the row never
		/// changes. The d-pad stays on its own Menu* bindings. Left and Right are cleared on a vertical
		/// step so the same tilt cannot change column or grab a slider. A more-horizontal stick is not touched, so a
		/// slider still moves. UsedMovementKey and XBoxGamepadUI are set only on a vertical step: without them the
		/// navigator never runs and the pointer never sits on the row. Does not run while the capture is on.
		/// </summary>
		private static void StepPauseStick()
		{
			PlayerInputProfile profile = PlayerInput.CurrentProfile;
			if (profile == null)
				return;
			Vector2 stick = PlayerInput.GamepadThumbstickLeft;
			PauseStickStep.Decision step = PauseStickStep.Decide(stick.X, stick.Y, profile.LeftThumbstickDeadzoneY);
			if (!step.Vertical)
				return;
			TriggersSet t = PlayerInput.Triggers.Current;
			if (t?.KeyStatus == null)
				return;
			string vertical = step.Down ? "Down" : "Up";
			if (!t.KeyStatus.ContainsKey(vertical))
				return;
			t.KeyStatus[vertical] = true;
			if (t.LatestInputMode != null && t.LatestInputMode.ContainsKey(vertical))
				t.LatestInputMode[vertical] = InputMode.XBoxGamepadUI;
			if (step.ClearHorizontal)
			{
				if (t.KeyStatus.ContainsKey("Left"))
					t.KeyStatus["Left"] = false;
				if (t.KeyStatus.ContainsKey("Right"))
					t.KeyStatus["Right"] = false;
			}
			t.UsedMovementKey = true;
			PlayerInput.CurrentInputMode = InputMode.XBoxGamepadUI;
		}

		/// <summary>
		/// Captured, Terraria reads no controller, so the controller's Start would never reach Terraria's MapFull trigger,
		/// which SmashPauseMenu (agent w1-lockout) uses to open its pause menu ("the controller's Start opens the menu").
		/// So any connected controller's Start is written into this tick's triggers as MapFull, marked as gamepad input
		/// (TerrariaLockout.FromGamepad checks that), before TriggersPack.Update computes JustPressed. The menu opens on
		/// the press; with it open the capture is off and Terraria reads Start itself, so the same hold does not close it.
		/// Start never reaches the engine (MeleeControls strips it). While typing (chat, a sign, a chest name, Terraria's input block)
		/// nothing is forwarded, so the pad's Start does not open the pause menu either, and after typing nothing is forwarded until a
		/// release was seen, so a Start held from while typing does not open it when the chat closes (<see cref="PauseStartGate"/>).
		/// </summary>
		private static void ForwardStart()
		{
			// Integration (wave 1, docs/CSS_MATCH_START.md hook 11): a third lock, the select screen's Start is its own.
			if (Common.UI.Css.CssMatchStart.ScreenOpen)
				return;
			// Round 3 (question 114): typing owns the keyboard and a Start held from then must be released first (stepped in SkipWhileCaptured).
			if (!_pauseStartOpen)
				return;
			bool start = false;
			for (int i = 0; i < MeleeGamepads.MaxPads && !start; i++)
				start = MeleeGamepads.Get(i).Held(GamepadButtons.Start);
			if (!start)
				return;
			TriggersSet t = PlayerInput.Triggers.Current;
			if (t?.KeyStatus == null || !t.KeyStatus.ContainsKey("MapFull"))
				return;
			t.KeyStatus["MapFull"] = true;
			t.LatestInputMode["MapFull"] = InputMode.XBoxGamepad;
		}

		private static bool ShouldCapture()
		{
			if (Main.dedServ || Main.gameMenu || Main.ingameOptionsWindow || Main.inFancyUI)
				return false;
			if (!MeleeControls.ControllersDirect)
				return false;
			MeleeGamepads.Poll(Main.GameUpdateCount);
			if (!MeleeGamepads.AnyConnected)
				return false;
			return MeleeGamepads.Holds > 0 || MatchModeSystem.MatchActive;
		}
	}
}
