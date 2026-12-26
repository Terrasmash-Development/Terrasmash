// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Players;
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
	///
	/// terrarian-p1, P1 playing the Terrarian next to engine partners (P2-P4 on their own controllers; TerrarianPads): the controllers are
	/// NOT captured (the Terrarian needs Terraria's own gamepad input), but Terraria is shown P1's controller only. An IL edit of
	/// GamePadInput sends its GamePad.GetState(PlayerIndex) calls through <see cref="VanillaPadState"/>: index 0 is P1's controller as the
	/// mod read it this tick (the device linked for P1, LocalPads.Links, turned into FNA's own view: TerrarianPads.ToVanilla), every other index is
	/// disconnected. Nothing is guessed about FNA's order. Without that edit (it did not apply), every controller is captured while
	/// partners play, also inside Terraria's options window (TerrarianPads.ShouldCapture decides that first), so a partner's or another
	/// controller can never drive the Terrarian or his menus (keyboard and mouse still do).
	/// </summary>
	public class GamepadCapture : ModSystem
	{
		private static bool _wasCaptured;
		private static readonly ControllerJoinGate Join = new();
		private static readonly int[] _seatPads = new int[MeleeMatchSetup.PortCount];
		// Round 3: whether ForwardStart may hand a held Start to Terraria this tick (PauseStartGate: not while typing, and after typing
		// only once a release was seen). Stepped every tick the capture code runs, whether or not the controllers are captured.
		private static readonly PauseStartGate PauseGate = new();
		private static bool _pauseStartOpen = true;
		public override void OnWorldLoad() { Join.Reset(); PauseGate.Reset(); _pauseStartOpen = true; ForgetTerrarianPad(); }

		/// <summary>True on the ticks Terraria's own gamepad input is skipped.</summary>
		public static bool Captured { get; private set; }

		public override void Load()
		{
			On_PlayerInput.GamePadInput += SkipWhileCaptured;
			if (!Main.dedServ)
				InstallVanillaFilter();
		}

		public override void Unload()
		{
			On_PlayerInput.GamePadInput -= SkipWhileCaptured;
			_vanillaFilterHook?.Dispose();
			_vanillaFilterHook = null;
			VanillaFilterInstalled = false;
			_filterActive = false;
			MeleeGamepads.ClearHolds();
			Join.Reset();
			PauseGate.Reset();
			_pauseStartOpen = true;
			_wasCaptured = false;
			Captured = false;
			ForgetTerrarianPad();
		}

		public override void OnWorldUnload()
		{
			MeleeGamepads.ClearHolds();
			Join.Reset();
			PauseGate.Reset();
			_pauseStartOpen = true;
			ForgetTerrarianPad();
		}

		/// <summary>terrarian-p1: a new world (or none) links nothing: the players' controllers come from the next Start only.</summary>
		private static void ForgetTerrarianPad()
		{
			LocalPads.Links.Forget();
			_padNotice = null;
		}

		private static bool SkipWhileCaptured(On_PlayerInput.orig_GamePadInput orig)
		{
			// Before every other question of this method: the controllers as they are in this frame, paused or not.
			if (!Main.dedServ && !Main.gameMenu)
			{
				MeleeGamepads.PollFrame(Main.GameUpdateCount); // pp-read
				// fix-1225-aa: before anything looks for Start below, a player's controller that is back takes its slot, or it does not play yet
				ControllerSlotsSystem.TakeBackReturning(); // pp-take-back
			}
			UpdateVanillaFilter();
			bool capture = ShouldCapture();
			if (!Main.dedServ && !Main.gameMenu)
			{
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
				int players = ControllerSlotsSystem.PlayersPads(_seatPads); // join-seats
				if (Join.Step(MeleeGamepads.ConnectedMask, start, Common.UI.Css.CssMatchStart.ScreenOpen, allowed, Main.hasFocus && MeleeGamepads.LastPollFocused, _seatPads, players))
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
			if (TerrarianPads.ForwardsStart(Main.ingameOptionsWindow, Main.inFancyUI))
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

		/// <summary>The rule is TerrarianPads.ShouldCapture (the Terrarian's fallback first, then the exceptions that give Terraria the controllers).</summary>
		private static bool ShouldCapture()
		{
			if (Main.dedServ || Main.gameMenu)
				return false;
			MeleeGamepads.Poll(Main.GameUpdateCount);
			return TerrarianPads.ShouldCapture(Main.dedServ, Main.gameMenu, Main.ingameOptionsWindow, Main.inFancyUI, MeleeControls.ControllersDirect,
				MeleeGamepads.AnyConnected, MeleeGamepads.Holds, MatchModeSystem.MatchActive, _filterActive, VanillaFilterInstalled);
		}

		// ---------------------------------------------------------------- terrarian-p1: Terraria reads P1's controller only

		private static ILHook _vanillaFilterHook;

		/// <summary>The IL edit of PlayerInput.GamePadInput applied (its GamePad.GetState calls go through <see cref="VanillaPadState"/>).</summary>
		public static bool VanillaFilterInstalled { get; private set; }

		private static bool _filterActive, _filterLogged, _p1Connected;
		private static int _p1Pad = -1, _loggedPad = int.MinValue;

		private static void InstallVanillaFilter()
		{
			try
			{
				MethodInfo gamePadInput = typeof(PlayerInput).GetMethod("GamePadInput", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
				MethodInfo filter = typeof(GamepadCapture).GetMethod(nameof(VanillaPadState), BindingFlags.Static | BindingFlags.Public);
				if (gamePadInput == null || filter == null)
					throw new MissingMethodException("PlayerInput.GamePadInput or GamepadCapture.VanillaPadState");
				int patched = 0;
				_vanillaFilterHook = new ILHook(gamePadInput, il =>
				{
					var cursor = new ILCursor(il);
					while (cursor.TryGotoNext(MoveType.Before, IsGetStateOfOneIndex))
					{
						cursor.Next.Operand = il.Module.ImportReference(filter);
						patched++;
						cursor.Index++;
					}
					if (patched == 0)
						throw new InvalidOperationException("no GamePad.GetState(PlayerIndex) call in PlayerInput.GamePadInput");
				});
				VanillaFilterInstalled = patched > 0;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[input] the Terrarian's controller filter is installed ({patched} GamePad.GetState call(s) of GamePadInput)");
			}
			catch (Exception e)
			{
				_vanillaFilterHook?.Dispose();
				_vanillaFilterHook = null;
				VanillaFilterInstalled = false;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[input] the Terrarian's controller filter could not be installed (" + e.Message +
					"): while P1 is the Terrarian with partners, Terraria reads no controller (keyboard and mouse only)");
			}
		}

		/// <summary>FNA's one-argument GamePad.GetState(PlayerIndex) (the dead-zone overload is left alone).</summary>
		private static bool IsGetStateOfOneIndex(Instruction instruction)
			=> (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt) && instruction.Operand is MethodReference m
			   && m.Name == nameof(GamePad.GetState) && m.DeclaringType.FullName == typeof(GamePad).FullName
			   && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == typeof(PlayerIndex).FullName;

		/// <summary>
		/// What PlayerInput.GamePadInput sees of controller <paramref name="index"/>: the controller itself, except while the filter is
		/// active (P1 is the Terrarian next to partners): then index 0 is P1's controller as the mod read it this tick, in FNA's own view
		/// (the public GamePadState constructor adds the trigger and stick buttons exactly as FNA's read does), and every other index is
		/// disconnected. Public: the patched method lives in Terraria's assembly.
		/// </summary>
		public static GamePadState VanillaPadState(PlayerIndex index)
		{
			switch (TerrarianPads.SourceOf((int)index, _filterActive, _p1Pad, _p1Connected))
			{
				case TerrarianPads.VanillaSource.Real:
					return GamePad.GetState(index);
				case TerrarianPads.VanillaSource.P1:
					TerrarianPads.VanillaView v = TerrarianPads.ToVanilla(MeleeGamepads.Get(_p1Pad).Unmapped()); // tp1-own-buttons: a saved mapping knows no LB, B or Select
					return new GamePadState(new GamePadThumbSticks(new Vector2(v.LeftX, v.LeftY), new Vector2(v.RightX, v.RightY)),
						new GamePadTriggers(v.LeftTrigger, v.RightTrigger), new GamePadButtons((Buttons)v.Buttons),
						new GamePadDPad(Pressed(v.DPadUp), Pressed(v.DPadDown), Pressed(v.DPadLeft), Pressed(v.DPadRight)));
				default:
					return default;
			}
		}

		private static ButtonState Pressed(bool down) => down ? ButtonState.Pressed : ButtonState.Released;

		/// <summary>
		/// Once per GamePadInput, before it reads: is the filter needed, and which controller is P1's (the device linked for him, after his
		/// LB + RB link if he makes one: LocalPads.StepTerrarianPad). Nothing may escape Terraria's input update: an error leaves
		/// Terraria reading no controller for that tick while partners play (a lone Terrarian keeps Terraria's own reading) and is logged
		/// once.
		/// </summary>
		private static void UpdateVanillaFilter()
		{
			try
			{
				UpdateVanillaFilterCore();
			}
			catch (Exception e)
			{
				_filterActive = EngineDriver.CompanionsOnly;   // only while partners play: a lone Terrarian keeps Terraria's own reading
				_p1Pad = -1;
				_p1Connected = false;
				if (!_filterFailed)
					ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[input] the Terrarian's controller filter failed this tick (" + e.Message + "): Terraria reads no controller");
				_filterFailed = true;
			}
		}

		private static bool _filterFailed;

		private static void UpdateVanillaFilterCore()
		{
			Player host = Main.gameMenu || Main.dedServ ? null : Main.LocalPlayer;
			bool terrarian = host != null && host.active && host.GetModPlayer<MeleePlayer>().TerrarianSelected;
			_filterActive = TerrarianPads.FilterActive(!Main.gameMenu && !Main.dedServ, terrarian, EngineDriver.CompanionsOnly);
			if (!_filterActive)
			{
				_p1Pad = -1;
				_p1Connected = false;
				_filterLogged = false;
				return;
			}
			MeleeGamepads.Poll(Main.GameUpdateCount);
			IMeleeMatchSetup setup = MeleeMatchSetup.Current;
			Common.Terrasmash.TerrasmashMatchPlan plan = Common.Terrasmash.TerrasmashSystem.Plan;
			// Only P1's linked DEVICE (never one lent to port 0 since: Astra review 4, R4-1; never an index another device took: reviews 5
			// and 6), wherever it is now. A player without his controller links one again with LB + RB (round 7: PadLinks).
			_p1Pad = LocalPads.StepTerrarianPad(setup, plan, out PadLinks.Change change, out int changed);
			_p1Connected = _p1Pad >= 0;
			int shown = _p1Pad;
			string who = changed == 0 ? "The Terrarian" : $"P{changed + 1}";
			if (change == PadLinks.Change.Linked)
				ShowPadNotice($"{who} plays with controller {LocalPads.Links.IndexOf(changed, MeleeGamepads.Devices) + 1} now.", 2500);
			else if (change == PadLinks.Change.Unlinked)
				ShowPadNotice($"{who} has no controller (it is gone or was replaced). {(changed == 0 ? "P1" : who)}: hold LB + RB (L1 + R1; GameCube: L + R) on yours to link it.", 8000);
			else if (change == PadLinks.Change.Several)
				ShowPadNotice("Several players lost their controllers. Pause and go back to the character select to pick them again.", 10000);
			if (!_filterLogged || shown != _loggedPad || change != PadLinks.Change.None)
			{
				_filterLogged = true;
				_loggedPad = shown;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[input] the Terrarian plays next to partners: Terraria reads " +
					(!VanillaFilterInstalled ? "no controller (the filter is not installed: keyboard and mouse only, the options window included)"
					: shown >= 0 ? $"P1's controller only (controller {shown}: {MeleeGamepads.IdentityOf(shown)}, device #{LocalPads.Links.DeviceOf(0)})"
					: change == PadLinks.Change.Linked && changed == 0 ? "nothing until LB and RB are let go (P1 just linked his controller)"
					: (LocalPads.Links.LostPorts(MeleeGamepads.Devices) & 1) != 0 ? "no controller (P1's device is gone or was replaced; LB + RB held on his controller links it)"
					: "no controller (P1 on keyboard and mouse)") +
					$"; partners' controllers {MeleeGamepads.MaskText(LocalPads.PartnerPadMask(setup, plan))}" +
					(change == PadLinks.Change.None ? "" : $"; {change} {(changed >= 0 ? "P" + (changed + 1) : "")}".TrimEnd()) +
					(change == PadLinks.Change.Several ? $" (players without a controller: {MeleeGamepads.MaskText(LocalPads.Links.LostPorts(MeleeGamepads.Devices))} as ports 0-3)" : ""));
			}
		}

		// ---------------------------------------------------------------- terrarian-p1: the notice of the Terrarian's controller (on the screen, not the chat)

		private static string _padNotice;
		private static long _padNoticeUntilMs;

		private static void ShowPadNotice(string text, long ms)
		{
			_padNotice = text;
			_padNoticeUntilMs = Environment.TickCount64 + ms;
		}

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			if (Main.dedServ || _padNotice == null)
				return;
			if (Environment.TickCount64 - _padNoticeUntilMs >= 0 || !_filterActive)
			{
				_padNotice = null;
				return;
			}
			int index = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
			var layer = new LegacyGameInterfaceLayer("MeleeTerraria: Terrarian controller notice", DrawPadNotice, InterfaceScaleType.UI);
			if (index >= 0)
				layers.Insert(index, layer);
			else
				layers.Add(layer);
		}

		private static bool DrawPadNotice()
		{
			string text = _padNotice;
			if (string.IsNullOrEmpty(text))
				return true;
			try
			{
				Utils.DrawBorderString(Main.spriteBatch, text, new Vector2(Main.screenWidth / 2f, 128f), Color.White, 1f, 0.5f, 0f);
			}
			catch (Exception) { }
			return true;
		}
	}
}
