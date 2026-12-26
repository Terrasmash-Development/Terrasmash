// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.UI.Gamepad;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Results;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// The host of <see cref="AnchorFlow"/> (R13, U19; docs in AnchorFlow.cs):
	///  - R13, G or a Select tap with Main menu (ControlsConfig.MainMenuButton, the default; a saved Fast Melee Anchor bool is not
	///    kept): a Terraria window asks <see cref="AnchorPrompt.Question"/> with the answers Yes / No, the world paused.
	///    Yes opens Melee's mode menu (CssSystem.OpenMenu, the one at world entry) and then ends the fight, including an
	///    anchor already placed (D16: no results, no trip to the spawn). No changes nothing, so that anchor stays.
	///    Fast anchor, the dedicated Fast anchor key, and holding Select place or remove the anchor at once.
	///    When the menu cannot open, that same toggle remains.
	///  - U19: the Start menu (Terraria's settings window, SmashPauseMenu) shows <see cref="MainScreenReturn.Label"/> under its
	///    panel (mouse, and one more gamepad stop under the left column). Picking it closes the window and, once the button is
	///    released, opens that same mode menu and only then ends the fight. Back at the VS. Mode list does not leave the menu (g56).
	///  - pause-menu: the Terrasmash pause menu (PauseMenuSystem; G or a Select tap with Pause menu, the default) hands its "Main
	///    screen" (that same mode menu) and "Back to character selection" (Melee's character screen in the match's mode, with the
	///    match's ports and picks, as after the results) to this transaction: <see cref="RequestFromPauseMenu"/>. The fight ends
	///    once the screen is up, as for the pause row.
	/// Both wait, the world paused, until every button that answered is seen up with focus (no time limit; after a second a
	/// line asks to release them), so the answer is never a press for the fighter or for the next screen. Right before the
	/// screens open, the pending match state is copied (<see cref="Snapshot"/>: the shared match setup's
	/// doors and controllers, the select screen's last plan, "a fighter was picked"); a transaction that ends without a start
	/// puts it back as soon as no Melee screen is up (review R1 finding 2). Custom Rules are saved immediately,
	/// including on cancellation, as in Melee (user direction R4 / question 39). Single player only (the Melee screens are);
	/// elsewhere G and Select keep the old toggle.
	/// </summary>
	public class AnchorFlowSystem : ModSystem
	{
		/// <summary>The transaction (one per client).</summary>
		public static readonly AnchorFlow Flow = new();

		/// <summary>Gamepad stops of Terraria's settings window's left column (UILinksInitializer page 1001: points 2900..2929).</summary>
		private const int LeftLinkBase = 2900, LeftLinkCount = 30;

		/// <summary>Terraria's settings window (IngameOptions.Draw): a 670 x 480 panel centred on the UI-scaled screen, framed by 20 px.</summary>
		private const float OptionsHalfHeight = 240f, OptionsFrame = 20f;

		private static Mod _mod;
		private static AnchorPrompt _prompt;
		private static int _hovered = -1, _clicked = -1;
		private static bool _holdingPads, _goBackHover, _drawFailed, _linkFailed;
		private static Vector2 _goBackCentre;

		/// <summary>
		/// What the screens of a transaction may write before a start (review R1 finding 2), copied right before they open:
		/// the shared match setup (MeleeMatchSetup.Capture: doors, controllers, pinned flags, port 0's history), the select
		/// screen's last plan / mode (a Start of an original mode keeps them while the stage select is up) and "a fighter was
		/// picked". Custom Rules are deliberately excluded: saved at once even on cancellation (user direction R4 / question 39).
		/// </summary>
		private sealed class Snapshot
		{
			public MeleeMatchSetup Setup;
			public MeleeMatchSetup.State SetupState;
			public IReadOnlyList<CssParticipant> LastPlan;
			public TerrasmashMatchPlan LastMatchPlan;
			public TerrasmashMode Rules;
			public bool FighterPicked;

			public static Snapshot Take()
			{
				var setup = MeleeMatchSetup.Current as MeleeMatchSetup;
				return new Snapshot
				{
					Setup = setup,
					SetupState = setup?.Capture(),
					LastPlan = CssMatchStart.LastPlan,
					LastMatchPlan = CssMatchStart.LastMatchPlan,
					Rules = CssMatchStart.Rules,
					FighterPicked = CssSystem.FighterPicked,
				};
			}

			public void Apply()
			{
				// The same published setup only (a world change withdraws it; a screen's private setup is thrown away anyway).
				if (Setup != null && ReferenceEquals(Setup, MeleeMatchSetup.Current))
					Setup.Restore(SetupState);
				CssMatchStart.LastPlan = LastPlan;
				CssMatchStart.LastMatchPlan = LastMatchPlan;
				CssMatchStart.Rules = Rules;
				CssSystem.FighterPicked = FighterPicked;
			}
		}

		/// <summary>The snapshot of the transaction in progress (null before its screens open, and after it ends).</summary>
		private static Snapshot _snapshot;

		/// <summary>A snapshot to put back as soon as no Melee screen is up (a transaction ended without a start).</summary>
		private static Snapshot _pendingRestore;

		/// <summary>R13: where the stage select of key G's transaction starts its ring (null: its usual start).</summary>
		public static (int X, int Y)? StageStart => Flow.StageStart;

		public override void Load()
		{
			_mod = Mod;
			if (Main.dedServ)
				return;
			On_Main.CanPauseGame += PauseWhileAsking;
			On_Main.DoUpdate_Enter_ToggleChat += NoChatWhileAsking;
			On_Player.ToggleInv += EscapeIsNo;
			On_IngameOptions.Draw += DrawOptionsWithReturn;
		}

		public override void Unload()
		{
			if (!Main.dedServ)
			{
				On_Main.CanPauseGame -= PauseWhileAsking;
				On_Main.DoUpdate_Enter_ToggleChat -= NoChatWhileAsking;
				On_Player.ToggleInv -= EscapeIsNo;
				On_IngameOptions.Draw -= DrawOptionsWithReturn;
			}
			Reset("the mod was unloaded", worldGone: true);
			_mod = null;
		}

		public override void OnWorldLoad() => Reset("a world was loaded", worldGone: true);

		public override void OnWorldUnload() => Reset("the world was left", worldGone: true);

		private static void Log(string s) => _mod?.Logger.Info("[anchor-flow] " + s);

		/// <param name="worldGone">The world (and its published setup) is gone: nothing is left to restore.</param>
		private static void Reset(string why, bool worldGone = false)
		{
			if (Flow.Busy)
			{
				Flow.Invalidate(why);
				Log(Flow.LastEnd);
			}
			AfterFlowEnd();
			if (worldGone)
				_snapshot = _pendingRestore = null;
			_prompt = null;
			_hovered = _clicked = -1;
			_goBackHover = false;
			ReleasePads();
		}

		/// <summary>After any step that may end the transaction: an end without a start schedules the snapshot's restore.</summary>
		private static void AfterFlowEnd()
		{
			if (Flow.TakeRestore() && _snapshot != null)
			{
				_pendingRestore = _snapshot;
				Log("the transaction ended without a start: what its screens changed is put back once no Melee screen is up");
			}
			if (!Flow.Busy)
				_snapshot = null;
		}

		/// <summary>Puts the pending snapshot back once no Melee screen uses the setup any more.</summary>
		private static void RestoreIfDue()
		{
			if (_pendingRestore == null || CssSystem.IsOpen || StageSelectSystem.IsOpen)
				return;
			Snapshot s = _pendingRestore;
			_pendingRestore = null;
			s.Apply();
			Log("restored: the match setup's doors and controllers, the select screen's last plan and 'a fighter was picked' are as before the transaction");
		}

		// ---------------------------------------------------------------- key G and Select (from ModesPlayer.ProcessTriggers)

		/// <summary>
		/// G and Select do nothing in Terraria's menus, on a Melee screen (mode menu or character select), on the stage
		/// select, during results, or while a question is already open. The stage select does not set ScreenOpen, so it is named here.
		/// </summary>
		public static bool BlocksAnchorButton()
			=> Main.gameMenu || Main.ingameOptionsWindow || Main.inFancyUI
			   || AnchorSelect.Blocked(CssSystem.IsOpen || CssMatchStart.ScreenOpen, CharacterSelectSystem.IsOpen,
				   StageSelectSystem.IsOpen, ResultsSystem.Active || ResultsSystem.SuddenDeathRunning, Flow.Busy || PauseMenuSystem.Busy);

		/// <summary>
		/// A press that passed the key's own gates. Returns what the caller does: PlaceAnchorNow / RemoveAnchorNow =
		/// MeleeModes.ToggleAnchor as always; Ask = the question window is up; Ignore = nothing.
		/// <paramref name="forceFast"/> true is the dedicated key and a Select hold (always the fast path). Null reads the option.
		/// </summary>
		public static KeyGAction OnKeyG(Player p, Vector2 feet, bool? forceFast = null)
		{
			// Null config is the default, Main menu, not Fast anchor. A forced fast press does not read the option.
			bool fast = forceFast ?? (ControlsConfig.Get?.MainMenuButton == MainMenuButtonBehavior.FastAnchor);
			// Ready / GO: opening the menus would stop it for good, and a No could not give it back. Main menu waits, even
			// when an anchor is already placed (asking, or removing it, over GO). Fast anchor still places or removes at once.
			if (!fast && !Flow.Busy
			    && (!CssMatchStart.HudVisible || CssMatchStart.InputLocked || CssMatchStart.ReadyStepsLeft > 0))
			{
				Log("key G: ignored during the match start's Ready / GO");
				return KeyGAction.Ignore;
			}
			bool menus = !Main.dedServ && !Main.gameMenu && Main.netMode == NetmodeID.SinglePlayer && p != null && p.active && !p.dead
			             && !CssSystem.IsOpen && !StageSelectSystem.IsOpen && !ResultsSystem.Active;
			// Feet tile, for the log only. Main menu does not pin a ring there (AnchorFlow.KeyG stores -1).
			int tx = (int)Math.Floor(feet.X / 16f), ty = (int)Math.Floor((feet.Y + 1f) / 16f);
			// User rule 2026-10-22: the fast anchor works only in Terrasmash (Flow.KeyG ignores the immediate toggle elsewhere).
			bool fastAllowed = TerrasmashModes.TerrasmashOnlyAllowed(TerrasmashSystem.Mode);
			KeyGAction action = Flow.KeyG(fast, MeleeModes.AnchorActive, menus, tx, ty, fastAllowed);
			if (action == KeyGAction.Ignore && !fastAllowed && !Flow.Busy)
				Log($"key G: the fast anchor works {TerrasmashModes.TerrasmashOnlyRefusal(TerrasmashSystem.Mode)} (mode {TerrasmashModes.Name(TerrasmashSystem.Mode)}): ignored");
			else if (action == KeyGAction.Ask)
			{
				_prompt = new AnchorPrompt();
				_hovered = _clicked = -1;
				HoldPads();
				if (Main.drawingPlayerChat)
					Main.drawingPlayerChat = false;
				Log($"key G: the question is up (feet tile ({tx}, {ty}); Main menu)");
			}
			else if (action == KeyGAction.PlaceAnchorNow && !fast)
				Log("key G: the Main Menu cannot open now (not single player, or a Melee screen is up): the anchor goes at the feet at once");
			return action;
		}

		/// <summary>
		/// The Terrasmash pause menu's "Main screen" (<see cref="FlowScreen.ModeMenu"/>) or "Back to character selection"
		/// (<see cref="FlowScreen.TerrasmashCharacterScreen"/>), after the menu's own release guard. False when the transaction
		/// cannot begin (one is running, or the screens are refused now: the reason goes to the log).
		/// </summary>
		public static bool RequestFromPauseMenu(FlowScreen screen)
		{
			string what = screen == FlowScreen.TerrasmashCharacterScreen ? "back to character selection" : "main screen";
			string refusal = GoBackRefusal();
			if (refusal != null || !Flow.RequestFromPauseMenu(screen))
			{
				Log("pause menu: " + what + " refused: " + (refusal ?? "a transaction is already running"));
				return false;
			}
			HoldPads();
			if (Main.drawingPlayerChat)
				Main.drawingPlayerChat = false;
			Log($"pause menu: {what} (mode {TerrasmashModes.Name(TerrasmashSystem.Mode)}, anchor {(MeleeModes.AnchorActive ? "placed" : "none")}); " +
			    "the screen opens once the buttons are released");
			return true;
		}

		/// <summary>Why the pause menu's Main screen / Back to character selection are not offered now (the U19 row's rules), or null.</summary>
		internal static string ScreensRefusal() => GoBackRefusal();

		/// <summary>A start of the screens (TERRASMASH Start, a stage confirmed): the transaction is committed.</summary>
		public static void Commit(string what)
		{
			// A start makes the screens' state the game's: nothing is put back, also after an invalidated transaction whose
			// screens stayed up and started.
			_pendingRestore = null;
			if (Flow.State != AnchorFlowState.InMenus)
				return;
			Flow.Commit(what);
			AfterFlowEnd();
			Log(Flow.LastEnd);
		}

		// ---------------------------------------------------------------- per frame (the UI update runs while the world is paused)

		public override void UpdateUI(GameTime gameTime)
		{
			if (Main.dedServ)
				return;
			if (Main.gameMenu)
			{
				if (Flow.Busy || _pendingRestore != null)
					Reset("back in the main menu", worldGone: true);
				return;
			}
			try
			{
				RestoreIfDue();
				switch (Flow.State)
				{
					case AnchorFlowState.Asking:
						StepPrompt();
						break;
					case AnchorFlowState.Closing:
						StepClosing();
						break;
					case AnchorFlowState.InMenus:
						// Back out of the mode menu, a screen that could not open: no Melee screen is up any more and nothing started.
						Flow.Watch(CssSystem.IsOpen || StageSelectSystem.IsOpen);
						if (!Flow.Busy)
						{
							Log(Flow.LastEnd);
							AfterFlowEnd();
							RestoreIfDue();
						}
						break;
				}
			}
			catch (Exception e)
			{
				// nothing may escape UpdateUI: the transaction ends and nothing more is changed
				Log("failed, the transaction ends: " + e);
				Reset("an error");
			}
		}

		private static void StepPrompt()
		{
			Player p = Main.LocalPlayer;
			if (_prompt == null || p == null || !p.active || p.dead)
			{
				Reset("the player is gone or dead");
				return;
			}
			var input = new PromptInput { Focus = Main.hasFocus, Hovered = _hovered, Clicked = _clicked };
			_clicked = -1;
			if (input.Focus)
			{
				KeyboardState k = Keyboard.GetState();
				input.Left = k.IsKeyDown(Keys.Left) || k.IsKeyDown(Keys.A);
				input.Right = k.IsKeyDown(Keys.Right) || k.IsKeyDown(Keys.D);
				input.Confirm = k.IsKeyDown(Keys.Enter) || k.IsKeyDown(Keys.Space) || k.IsKeyDown(Keys.X);
				input.Cancel = k.IsKeyDown(Keys.Z) || k.IsKeyDown(Keys.Back);
				ReadPads(ref input.Left, ref input.Right, ref input.Confirm, ref input.Cancel);
				input.Focus = MeleeGamepads.LastPollFocused;
			}
			_prompt.Step(input);
			PlaySounds(_prompt.Sounds);
			if (!_prompt.Finished)
				return;
			Flow.Answer(_prompt.Yes);
			Log($"answer: {(_prompt.Yes ? AnchorPrompt.Answers[0] : AnchorPrompt.Answers[1])} (the world stays paused until the buttons are released)");
			_prompt = null;
		}

		private static void StepClosing()
		{
			// U19: the settings window goes at once; the world stays paused by this system until the click is released.
			if (Flow.Origin == AnchorFlowOrigin.StartMenu && Main.ingameOptionsWindow)
			{
				IngameOptions.Close();
				Main.playerInventory = false;   // IngameOptions.Close goes back to the inventory: not for a fighter
			}
			bool held = AnyAnswerButtonHeld();
			switch (Flow.ReleaseStep(held, Main.hasFocus && MeleeGamepads.LastPollFocused))
			{
				case ReleaseResult.RolledBack:
					ReleasePads();
					Log(Flow.LastEnd);
					AfterFlowEnd();
					break;
				case ReleaseResult.OpenMainScreen:
					ReleasePads();
					OpenMainScreen();
					break;
			}
		}

		/// <summary>Yes / Go back, the buttons released: the Terrasmash Main Menu opens, then the fight ends.</summary>
		private static void OpenMainScreen()
		{
			bool goBack = Flow.Origin == AnchorFlowOrigin.StartMenu;
			bool pause = Flow.Origin == AnchorFlowOrigin.PauseMenu;
			bool characterScreen = Flow.ScreenToOpen == FlowScreen.TerrasmashCharacterScreen;
			Player p = Main.LocalPlayer;
			string refusal = p == null || !p.active || p.dead ? "the player is gone or dead"
				: goBack || pause ? GoBackRefusal(ignoreFlow: true) : null;
			// g57: key G's Yes and the pause row open the mode menu (ScreenToOpen). The pause menu's "Back to character selection"
			// opens the character screen in the match's mode with the match's ports and picks (its plan, as after the results).
			TerrasmashMatchPlan resume = characterScreen ? TerrasmashSystem.Plan ?? CssMatchStart.LastMatchPlan : null;
			if (refusal == null)
				_snapshot = Snapshot.Take();   // review R1 finding 2: before the screens can write anything
			string why = goBack ? "Start menu: " + MainScreenReturn.Label
				: pause ? (characterScreen ? "pause menu: back to character selection" : "pause menu: main screen")
				: "key G: Yes";
			bool opened = refusal == null && (characterScreen
				? CssSystem.Open(why, resume, resume?.Mode ?? TerrasmashSystem.Mode)
				: CssSystem.OpenMenu(why));
			if (refusal == null && !opened)
				refusal = "the Melee screen could not open (another Melee screen is up, or not single player)";
			if (refusal != null)
			{
				Flow.MenusOpened(false, refusal);
				Log(Flow.LastEnd);
				AfterFlowEnd();
				// g70: the one allowed chat line of this refusal is key G's and the Start menu's Main Menu. The pause menu showed its entries'
				// refusals already (dimmed, with the reason), so both of its screens say it in client.log only (Grok review).
				if (!characterScreen && !pause)
					Main.NewText("The Terrasmash Main Menu cannot open now: " + refusal + ".", new Color(255, 170, 120));
				return;
			}
			Flow.MenusOpened(true);
			Log(characterScreen
				? why + ": the character screen is up (" + (resume != null ? "the match's ports and picks, mode " + TerrasmashModes.Name(resume.Mode) : "no plan yet: the setup's ports") + ")"
				: goBack ? "Start menu: the Terrasmash Main Menu is up" : pause ? "pause menu: the Terrasmash Main Menu is up" : "key G: the Terrasmash Main Menu is up");
			if (Flow.EndsFightWhenOpened)
				Log("the fight in progress: " + EndFightForMainScreen());
		}

		/// <summary>
		/// D16 default: the fight in progress ends as a match end does (TerrasmashSystem.EndMatch: Final Destination and the anchor
		/// go, Terrasmash again, the player's config numbers back), without Melee's results and without the trip to the spawn
		/// (FinishMatch's respawn is not called); the anchor's removal makes the next creation a fresh life (no stock or percent
		/// kept). A key-G anchor in Terrasmash is removed the same way. Nothing to end in Terrasmash without an anchor.
		/// </summary>
		private static string EndFightForMainScreen() => EndFightNow("the player went back to the Terrasmash Main Menu");

		/// <summary>
		/// Ends the fight in progress the D16 way (see <see cref="EndFightForMainScreen"/>) and says what ended. The pause menu's
		/// "Start boss fight here" uses it before its own anchor goes down.
		/// </summary>
		internal static string EndFightNow(string reason)
		{
			TerrasmashMode mode = TerrasmashSystem.Mode;
			if (TerrasmashModes.Arena(mode) == ArenaKind.MapAnchor)
			{
				TerrasmashSystem.EndMatch(reason);
				if (MeleeModes.AnchorActive)
					MeleeModes.RemoveAnchor();
				return $"the {TerrasmashModes.Name(mode)} match ended (no results, no respawn at the spawn point)";
			}
			if (MeleeModes.AnchorActive)
			{
				MeleeModes.RemoveAnchor();
				return "the key-G arena anchor was removed";
			}
			return "none (Terrasmash without an anchor)";
		}

		// ---------------------------------------------------------------- input

		private static void ReadPads(ref bool left, ref bool right, ref bool confirm, ref bool cancel)
		{
			MeleeGamepads.PollFresh();
			for (int i = 0; i < MeleeGamepads.MaxPads; i++)
			{
				if (!MeleeGamepads.IsConnected(i))
					continue;
				MeleePad pad = GamepadMapping.ToMeleePad(MeleeGamepads.Get(i).Unmapped(), UI.Prompts.MenuPad.MapForPad(i));   // menu-ab: that controller's printed letters
				left |= pad.StickX < -40 || (pad.Buttons & PadButton.DPadLeft) != 0;
				right |= pad.StickX > 40 || (pad.Buttons & PadButton.DPadRight) != 0;
				confirm |= (pad.Buttons & (PadButton.A | PadButton.Start)) != 0;
				cancel |= (pad.Buttons & PadButton.B) != 0;
			}
		}

		/// <summary>Any button that can answer the window or click the Start menu's option is down.</summary>
		private static bool AnyAnswerButtonHeld()
		{
			KeyboardState k = Keyboard.GetState();
			MouseState m = Mouse.GetState();
			bool l = false, r = false, confirm = false, cancel = false;
			ReadPads(ref l, ref r, ref confirm, ref cancel);
			return confirm || cancel || m.LeftButton == ButtonState.Pressed || m.RightButton == ButtonState.Pressed
			       || k.IsKeyDown(Keys.Enter) || k.IsKeyDown(Keys.Space) || k.IsKeyDown(Keys.X) || k.IsKeyDown(Keys.Z)
			       || k.IsKeyDown(Keys.Back) || k.IsKeyDown(Keys.Escape);
		}

		private static void HoldPads()
		{
			if (_holdingPads)
				return;
			try { MeleeGamepads.Hold(); _holdingPads = true; }
			catch (Exception) { }
		}

		private static void ReleasePads()
		{
			if (!_holdingPads)
				return;
			try { MeleeGamepads.Unhold(); }
			catch (Exception) { }
			_holdingPads = false;
		}

		private static void PlaySounds(List<int> sounds)
		{
			foreach (int s in sounds)
				SoundEngine.PlaySound(s switch { 0 => SoundID.MenuClose, 1 => SoundID.MenuOpen, _ => SoundID.MenuTick });
		}

		// ---------------------------------------------------------------- the question window (a Terraria window: its panel and fonts)

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			if (Main.dedServ)
				return;
			bool asking = Flow.State == AnchorFlowState.Asking && _prompt != null;
			bool waiting = Flow.State == AnchorFlowState.Closing && Flow.ClosingFrames >= AnchorFlow.ReleaseHintFrames;
			if (!asking && !waiting)
				return;
			int index = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
			var layer = new LegacyGameInterfaceLayer("MeleeTerraria: Anchor Question", asking ? DrawPrompt : DrawReleaseHint, InterfaceScaleType.UI);
			if (index >= 0)
				layers.Insert(index, layer);
			else
				layers.Add(layer);
		}

		private static bool DrawPrompt()
		{
			AnchorPrompt prompt = _prompt;
			if (prompt == null)
				return true;
			try
			{
				SpriteBatch sb = Main.spriteBatch;
				DynamicSpriteFont text = FontAssets.MouseText.Value, big = FontAssets.DeathText.Value;
				ButtonMap map = UI.Prompts.MenuPad.Map();
				string hint = MenuButtonHints.Anchor(map);
				const float hintScale = 0.85f;
				Vector2 q = text.MeasureString(AnchorPrompt.Question);
				Vector2 hintSize = UI.Prompts.InputPrompts.MeasureBorder(hint, hintScale);   // button-icons: the pictures are counted
				float w = Math.Max(Math.Max(q.X, hintSize.X) + 64f, 380f), h = 178f;
				float x = Main.screenWidth / 2f - w / 2f, y = Main.screenHeight / 2f - h / 2f;
				Utils.DrawInvBG(sb, x, y, w, h);
				Utils.DrawBorderString(sb, AnchorPrompt.Question, new Vector2(x + w / 2f, y + 38f), Color.White, 1f, 0.5f, 0.5f);
				int hovered = -1;
				for (int i = 0; i < AnchorPrompt.Answers.Length; i++)
				{
					string a = AnchorPrompt.Answers[i];
					bool selected = prompt.Selected == i;
					float scale = selected ? 0.72f : 0.62f;
					Vector2 size = big.MeasureString(a) * scale;
					var centre = new Vector2(x + w / 2f + (i == 0 ? -80f : 80f), y + 104f);
					var r = new Rectangle((int)(centre.X - size.X / 2f - 14f), (int)(centre.Y - size.Y / 2f - 6f), (int)(size.X + 28f), (int)(size.Y + 12f));
					if (r.Contains(Main.mouseX, Main.mouseY))
						hovered = i;
					Utils.DrawBorderStringBig(sb, a, centre, selected ? Color.Gold : Color.Gray, scale, 0.5f, 0.5f);
				}
				UI.Prompts.InputPrompts.DrawBorder(sb, hint, new Vector2(x + w / 2f, y + h - 18f), Color.LightGray, hintScale, 0.5f, 0.5f, w - 24f);
				if (new Rectangle((int)x, (int)y, (int)w, (int)h).Contains(Main.mouseX, Main.mouseY))
					Main.LocalPlayer.mouseInterface = true;
				_hovered = hovered;
				// A click is a press of the left button over an answer, with the window's focus (a lost focus never answers).
				if (hovered >= 0 && Main.hasFocus && Main.mouseLeft && Main.mouseLeftRelease)
				{
					_clicked = hovered;
					Main.mouseLeftRelease = false;
				}
			}
			catch (Exception e)
			{
				if (!_drawFailed)
					Log("drawing the question failed: " + e.Message);
				_drawFailed = true;
			}
			return true;
		}

		/// <summary>The world stays paused until the buttons are released (no time limit): after a second, say so.</summary>
		private static bool DrawReleaseHint()
		{
			try
			{
				Utils.DrawBorderString(Main.spriteBatch, ReleaseHint, new Vector2(Main.screenWidth / 2f, Main.screenHeight / 2f),
					Color.White, 1f, 0.5f, 0.5f);
			}
			catch (Exception) { }
			return true;
		}

		/// <summary>The line shown while the world waits for the answer's buttons to be released (English, visible).</summary>
		public const string ReleaseHint = "Release the buttons to continue.";

		// ---------------------------------------------------------------- U19: the Start menu's option

		/// <summary>Why <see cref="MainScreenReturn.Label"/> is not offered now, or null.</summary>
		private static string GoBackRefusal(bool ignoreFlow = false)
			=> MainScreenReturn.Refusal(Main.netMode == NetmodeID.SinglePlayer && !Main.gameMenu, TerrariaLockout.BlocksLocal,
				!ignoreFlow && Flow.Busy, CssSystem.IsOpen || StageSelectSystem.IsOpen || CssMatchStart.ScreenOpen,
				ResultsSystem.Active || ResultsSystem.SuddenDeathRunning);

		/// <summary>
		/// Terraria's settings window plus the option under its panel. The option is drawn BEFORE the window (outside its panel),
		/// so the window's own cursor (IngameOptions.Draw ends with Main.DrawCursor) stays on top; the gamepad stop is added after
		/// it, because the window sets its left column's count (Shortcuts.INGAMEOPTIONS_BUTTONS_LEFT) every frame: one more
		/// point there joins the column's own up / down chain (UILinksInitializer, page 1001's update), and A on it is the
		/// window's MouseLeft, the click below.
		/// </summary>
		private static void DrawOptionsWithReturn(On_IngameOptions.orig_Draw orig, Main self, SpriteBatch sb)
		{
			bool shown = false;
			try { shown = DrawGoBack(sb); }
			catch (Exception e)
			{
				if (!_drawFailed)
					Log("drawing the Start menu's option failed: " + e.Message);
				_drawFailed = true;
			}
			orig(self, sb);
			if (!shown)
				return;
			try
			{
				int n = UILinkPointNavigator.Shortcuts.INGAMEOPTIONS_BUTTONS_LEFT;
				if (n > 0 && n < LeftLinkCount && UILinkPointNavigator.Points.ContainsKey(LeftLinkBase + n))
				{
					UILinkPointNavigator.SetPosition(LeftLinkBase + n, _goBackCentre);
					UILinkPointNavigator.Shortcuts.INGAMEOPTIONS_BUTTONS_LEFT = n + 1;
				}
			}
			catch (Exception e)
			{
				if (!_linkFailed)
					Log("the Start menu option's gamepad stop could not be added (the mouse still works): " + e.Message);
				_linkFailed = true;
			}
		}

		private static bool DrawGoBack(SpriteBatch sb)
		{
			if (!Main.ingameOptionsWindow || GoBackRefusal() != null)
			{
				_goBackHover = false;
				return false;
			}
			string label = MainScreenReturn.Label;
			DynamicSpriteFont big = FontAssets.DeathText.Value;
			Vector2 size = big.MeasureString(label) * 0.6f;
			float w = size.X + 48f, h = size.Y + 14f;
			float x = Main.screenWidth / 2f - w / 2f;
			float y = Math.Min(Main.screenHeight / 2f + OptionsHalfHeight + OptionsFrame + 10f, Main.screenHeight - h - 6f);
			Utils.DrawInvBG(sb, x, y, w, h, new Color(33, 15, 91, 255) * 0.685f);
			_goBackCentre = new Vector2(Main.screenWidth / 2f, y + h / 2f);
			bool hover = new Rectangle((int)x, (int)y, (int)w, (int)h).Contains(Main.mouseX, Main.mouseY);
			if (hover && !_goBackHover)
				SoundEngine.PlaySound(SoundID.MenuTick);
			_goBackHover = hover;
			Utils.DrawBorderStringBig(sb, label, _goBackCentre + new Vector2(0f, 4f), hover ? Color.White : Color.Gray, hover ? 0.6f : 0.55f, 0.5f, 0.5f);
			if (!hover)
				return true;
			Main.LocalPlayer.mouseInterface = true;
			// A press over it with the window's focus; the settings window's own Back / Close Menu / Esc never get here.
			if (Main.hasFocus && Main.mouseLeft && Main.mouseLeftRelease)
			{
				Main.mouseLeftRelease = false;
				if (Flow.RequestGoBack())
				{
					SoundEngine.PlaySound(SoundID.MenuClose);
					HoldPads();
					Log($"Start menu: {label} picked (mode {TerrasmashModes.Name(TerrasmashSystem.Mode)}, anchor {(MeleeModes.AnchorActive ? "placed" : "none")}); " +
					    "the Main Menu opens once the button is released");
				}
			}
			return true;
		}

		// ---------------------------------------------------------------- detours

		private static bool PauseWhileAsking(On_Main.orig_CanPauseGame orig)
			=> orig() || (Flow.PausesWorld && Main.netMode == NetmodeID.SinglePlayer);

		private static void NoChatWhileAsking(On_Main.orig_DoUpdate_Enter_ToggleChat orig)
		{
			if (!Flow.PausesWorld)
			{
				orig();
				return;
			}
			Main.chatRelease = false;
		}

		/// <summary>Terraria's inventory key (Escape) while the question is up: No. While the guard waits: nothing.</summary>
		private static void EscapeIsNo(On_Player.orig_ToggleInv orig, Player self)
		{
			if (!Flow.PausesWorld)
			{
				orig(self);
				return;
			}
			if (Flow.State == AnchorFlowState.Asking && _prompt != null)
			{
				_prompt.Leave();
				PlaySounds(_prompt.Sounds);
				_prompt.Sounds.Clear();
			}
		}
	}
}
