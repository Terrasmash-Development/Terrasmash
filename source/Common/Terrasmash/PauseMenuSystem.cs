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
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Social.Steam;
using Terraria.UI;
using MeleeTerraria.Common.Audio;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Results;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// The host of the Terrasmash pause menu (<see cref="PauseMenu"/>, Terraria-free). G, or a tap of Select on a controller, while a
	/// fighter plays and General - Controls &gt; Main menu button behavior is Pause menu (the default) opens it (ModesPlayer); a Select
	/// tap of a local human P2-P4 opens it for that port. While it is up, or waits for its buttons to be released, the world is
	/// PAUSED (Main.CanPauseGame, single player: every local fighter stops, as with Melee's START), Enter does not open the chat and
	/// Escape closes it. Only the port that opened it drives it: its controller, plus the keyboard and the mouse when that port is P1
	/// (or when its controller is gone). Insert (Fast anchor), holding Select (the anchor) and the "no controller" line are unchanged.
	///
	/// When it closes, the world stays paused until every button that could have closed it is up (<see cref="PauseReleaseGuard"/>;
	/// "Release the buttons to continue." after a second), then its entry runs:
	///  - Main screen / Back to character selection: AnchorFlowSystem.RequestFromPauseMenu (the mode menu, or Melee's character screen
	///    in the match's mode with the match's ports and picks; the fight ends once the screen is up; nothing changes when it is left
	///    without a start).
	///  - Fast anchor: the Fast anchor key's toggle (ModesPlayer.FastAnchorFromPauseMenu).
	///  - Start boss fight here: CssSystem.OpenBossPickerHere, Boss Rush's own screen (same choice, rules, songs and saved picks),
	///    driven by the same port; its Start begins a Boss Rush fight where the player stands, with no stage select; its B brings this
	///    menu back on that entry.
	///  - Melee settings / Cheats (pages of the menu): <see cref="PauseConfigRows"/>, the real config pages, saved through
	///    ModConfig.SaveChanges when the page is left or the menu closes.
	///  - Save and exit (the last row): Terraria's own Save &amp; Exit (<see cref="SaveAndExitNow"/>), once the menu is closed and its buttons are up.
	/// Single player only (the Melee screens are); elsewhere the button keeps Main menu's old answer.
	/// Fast anchor and Cheats work only in Terrasmash (user rule 2026-10-22): in any other mode both rows are refused (dimmed, with
	/// "only in Terrasmash mode", <see cref="PauseMenu.ModeRefusal"/>).
	/// </summary>
	public class PauseMenuSystem : ModSystem
	{
		private static Mod _mod;
		private static PauseMenu _menu;
		private static PauseConfigRows _settings, _cheats;
		private static bool _closing;
		private static PauseAction _pending;
		private static PauseReleaseGuard _guard;
		private static int _ownerPort, _ownerPad = -1;
		private static bool _ownerKeyboard;
		private static bool _holdingPads, _drawFailed, _escWas;
		private static int _hovered = -1, _click, _wheelWas;
		private static bool _wheelKnown, _mouseKnown, _mouseMoved;
		private static int _mouseX, _mouseY;
		private static LegacyGameInterfaceLayer _layer;

		/// <summary>The menu is on screen (not closing).</summary>
		public static bool IsOpen => _menu != null && !_closing;

		/// <summary>controllers-screen: the page shown now (the menus' mouse hand starts over on each page), -1 when closed.</summary>
		public static int PageNow => _menu != null ? (int)_menu.Page : -1;

		/// <summary>The menu is on screen or waits for its buttons to be released: the world is paused, G and Select do nothing else.</summary>
		public static bool Busy => _menu != null;

		public override void Load()
		{
			_mod = Mod;
			if (Main.dedServ)
				return;
			On_Main.CanPauseGame += PauseWhileOpen;
			On_Main.DoUpdate_Enter_ToggleChat += NoChatWhileOpen;
			On_Player.ToggleInv += EscapeCloses;
		}

		public override void Unload()
		{
			if (!Main.dedServ)
			{
				On_Main.CanPauseGame -= PauseWhileOpen;
				On_Main.DoUpdate_Enter_ToggleChat -= NoChatWhileOpen;
				On_Player.ToggleInv -= EscapeCloses;
			}
			Reset("the mod was unloaded", save: false);
			_mod = null;
			_layer = null;
		}

		public override void OnWorldLoad() => Reset("a world was loaded", save: true);

		public override void OnWorldUnload() => Reset("the world was left", save: true);

		private static void Log(string s) => _mod?.Logger.Info("[pause menu] " + s);

		private static void Reset(string why, bool save)
		{
			if (_menu != null)
				Log("closed: " + why);
			if (save)
				SaveRows(why);
			else
			{
				_settings?.Discard();
				_cheats?.Discard();
			}
			_menu = null;
			_settings = _cheats = null;
			_closing = false;
			_pending = PauseAction.None;
			_guard = default;
			_hovered = -1;
			_click = 0;
			ReleasePads();
		}

		// ---------------------------------------------------------------- opening (ModesPlayer, and the boss picker's B)

		/// <summary>
		/// Opens the menu for <paramref name="port"/> (0..3): <paramref name="pad"/> is its controller (-1: none; P1's is looked up),
		/// <paramref name="keyboard"/> lets the keyboard and the mouse drive it too (P1). False when it cannot open now: not single
		/// player, a Melee screen, a question or Terraria's settings are up, the player is dead, or the match start's Ready / GO runs.
		/// </summary>
		public static bool Open(int port, int pad, bool keyboard, string why, PauseEntry start = PauseEntry.MainScreen)
		{
			if (Main.dedServ || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer || Busy)
				return false;
			Player p = Main.LocalPlayer;
			if (p == null || !p.active || p.dead || AnchorFlowSystem.BlocksAnchorButton())
				return false;
			// Ready / GO: the match start's countdown runs with the world; pausing over it would hand a held button to the fighter at GO.
			if (!CssMatchStart.HudVisible || CssMatchStart.InputLocked || CssMatchStart.ReadyStepsLeft > 0)
			{
				Log("not opened during the match start's Ready / GO (" + why + ")");
				return false;
			}
			if (port == 0)
			{
				keyboard = true;
				if (pad < 0)
					pad = MeleeMatchSetup.ResolveLocalPad(MeleeMatchSetup.Current, MeleeControls.PreferredControllerIndex);
			}
			_settings = PauseConfigRows.General(Log);
			_cheats = PauseConfigRows.Cheats(Log);
			_menu = new PauseMenu(port, _settings, _cheats, Refusal, start);
			_ownerPort = Math.Clamp(port, 0, 3);
			_ownerPad = pad;
			_ownerKeyboard = keyboard;
			_closing = false;
			_pending = PauseAction.None;
			_guard = default;
			_hovered = -1;
			_click = 0;
			_wheelKnown = false;
			_mouseKnown = _mouseMoved = false;   // a mouse left where the menu appears does not take the cursor
			_escWas = true;   // an Escape held at the opening is not a press
			_drawFailed = false;
			HoldPads();
			if (Main.drawingPlayerChat)
				Main.drawingPlayerChat = false;
			PlayMenuSound(1);
			Log($"opened by P{_ownerPort + 1} ({why}): controller {(_ownerPad >= 0 ? _ownerPad.ToString() : "none")}, keyboard and mouse {(_ownerKeyboard ? "yes" : "no")}; " +
			    $"mode {TerrasmashModes.Name(TerrasmashSystem.Mode)}, anchor {(MeleeModes.AnchorActive ? "placed" : "none")}; " +
			    $"{_settings.OptionCount} Melee settings, {_cheats.OptionCount} cheats");
			return true;
		}

		/// <summary>The boss picker's B: the menu comes back for the same port, on "Start boss fight here".</summary>
		private static void BackFromPicker(int port, int pad, bool keyboard)
		{
			if (!Open(port, pad, keyboard, "back from the boss picker", PauseEntry.BossFightHere))
				Log("could not come back after the boss picker (the world goes on)");
		}

		/// <summary>Why an entry cannot be used now (null: it can). Read every frame while the menu is up.</summary>
		private static string Refusal(PauseEntry e)
		{
			string modeWhy = PauseMenu.ModeRefusal(e, TerrasmashSystem.Mode);   // Fast anchor and Cheats: Terrasmash only (user rule 2026-10-22)
			if (modeWhy != null)
				return modeWhy;
			switch (e)
			{
				case PauseEntry.MainScreen:
				case PauseEntry.CharacterSelect:
					return AnchorFlowSystem.ScreensRefusal();
				case PauseEntry.BossFightHere:
					if (Main.netMode != NetmodeID.SinglePlayer)
						return BossFightHere.MultiplayerRefusal;   // the pause menu does not even open in multiplayer; the reason is kept for the tests and the notes
					if (ResultsSystem.Active || ResultsSystem.SuddenDeathRunning)
						return "the match end (GAME! / results / Sudden Death) is running";
					// Outside Terrasmash the fight is a Boss Rush run on the arena that is up: it cannot start while a boss of Terraria is alive
					// (the stage select's rule, MatchEnvironmentSystem.StartRefusal; Grok review). In Terrasmash it only summons.
					if (BossFightHere.KindFor(TerrasmashSystem.Mode) == BossHereKind.KeepArenaRun)
						return global::MeleeTerraria.Common.Modes.MatchEnvironmentSystem.StartRefusal();
					return null;
				case PauseEntry.MeleeSettings:
					return _settings != null && _settings.OptionCount > 0 ? null : "no option to show";
				case PauseEntry.Cheats:
					return _cheats != null && _cheats.OptionCount > 0 ? null : "no option to show";
				default:
					return null;
			}
		}

		// ---------------------------------------------------------------- per frame (the UI update runs while the world is paused)

		public override void UpdateUI(GameTime gameTime)
		{
			if (Main.dedServ || _menu == null)
				return;
			if (Main.gameMenu)
			{
				Reset("back in the main menu", save: true);
				return;
			}
			try
			{
				Player p = Main.LocalPlayer;
				if (p == null || !p.active || p.dead)
				{
					Reset("the player is gone or dead", save: true);
					return;
				}
				if (_closing)
					StepClosing();
				else
					StepMenu();
			}
			catch (Exception e)
			{
				// nothing may escape UpdateUI: the menu closes and the world goes on
				Log("failed, the menu closes: " + e);
				Reset("an error", save: true);
			}
		}

		private static void StepMenu()
		{
			PauseMenuInput input = ReadInput(out bool escape);
			PadReleaseMask.WhileOpen();
			if (escape)
				_menu.Leave();
			else
				_menu.Step(input);
			foreach (int s in _menu.Sounds)
				PlayMenuSound(s);
			if (_menu.PageLeft.HasValue)
				SaveRows(_menu.PageLeft == PausePage.Cheats ? "Cheats page left" : "Melee settings page left");
			if (_menu.Finished)
			{
				_closing = true;
				_pending = _menu.Action;
				_guard = default;
				Log("closing: " + _pending + " once the buttons are released");
			}
		}

		private static void StepClosing()
		{
			bool focus = Main.hasFocus && MeleeGamepads.LastPollFocused;
			bool held = AnyButtonHeld();
			PadReleaseMask.WhileOpen();
			if (!_guard.Step(held, focus))
				return;
			PadReleaseMask.Arm();   // a fight action still held (a saved mapping puts them on any button) is not the fighter's until it is let go
			PauseAction action = _pending;
			int port = _ownerPort, pad = _ownerPad;
			bool keyboard = _ownerKeyboard;
			SaveRows("the menu closed");
			_menu = null;
			_settings = _cheats = null;
			_closing = false;
			_pending = PauseAction.None;
			ReleasePads();
			Run(action, port, pad, keyboard);
		}

		/// <summary>The entry's job, the menu gone and its buttons up (the world resumes unless the job opens a screen). One hook per action (<see cref="PauseActionHooks"/>).</summary>
		private static void Run(PauseAction action, int port, int pad, bool keyboard)
		{
			// g70: no chat lines. The menu showed each entry's refusal (dimmed, with its reason) before it was picked, so a refusal
			// here is a change between the two frames: it goes to client.log (AnchorFlowSystem / CssSystem say why).
			var hooks = new PauseActionHooks
			{
				MainScreen = () => AnchorFlowSystem.RequestFromPauseMenu(FlowScreen.ModeMenu),
				CharacterSelect = () => AnchorFlowSystem.RequestFromPauseMenu(FlowScreen.TerrasmashCharacterScreen),
				FastAnchor = () =>
				{
					Log("fast anchor");
					ModesPlayer.FastAnchorFromPauseMenu(Main.LocalPlayer);
				},
				BossFightHere = () =>
				{
					if (!CssSystem.OpenBossPickerHere($"pause menu of P{port + 1}: start boss fight here", pad, keyboard, () => BackFromPicker(port, pad, keyboard)))
						Log("the boss picker could not open (another Melee screen is up, or not single player)");
				},
				SaveAndExit = SaveAndExitNow,
				Resumed = () => Log("resumed"),
			};
			if (!hooks.Run(action))
				Log("resumed");
		}

		/// <summary>
		/// Terraria's own Save &amp; Exit, the steps IngameOptions.Draw runs for its "Save &amp; Exit" button (Lang.inter[35], decompiled 2026-10-23), without that
		/// window. Melee's fight song, menu song, victory fanfare and fight sound stop on this thread first (the world's unload can run on the save
		/// worker, which only queues that dispose). Then the Steam play time stops, every mod system's PreSaveAndQuit runs (the stage Terrasmash built leaves the world BEFORE it is saved), the settings
		/// are saved (what IngameOptions.Close does besides reopening the inventory, which a fighter does not want), then WorldGen.SaveAndQuit saves the player and
		/// the world on its own thread and brings the title screen up; OnWorldUnload then resets every Melee system, the fight's song included. Nothing is open by
		/// now: the menu is closed, its controllers are released and the buttons that closed it are up (the guard in <see cref="StepClosing"/>). The menu opens in
		/// single player only; WorldGen.SaveAndQuitCallBack is the one that would disconnect a client the vanilla way.
		/// </summary>
		private static void SaveAndExitNow()
		{
			Log("save and exit (Terraria's own steps)");
			try
			{
				Main.ingameOptionsWindow = false;
				SaveAndExitOrder.Run(
					StopMeleeAudioNow,
					() => { SteamedWraps.StopPlaytimeTracking(); },
					() => { SystemLoader.PreSaveAndQuit(); },
					() => { Main.SaveSettings(); },
					() => { Main.menuMode = 10; },
					() => { Main.gameMenu = true; },
					() => { WorldGen.SaveAndQuit(); });
			}
			catch (Exception e)
			{
				Log("save and exit failed: " + e);
			}
		}

		/// <summary>Melee's songs and the fight's sound stop on this thread. One failure does not skip the others, nor the save.</summary>
		private static void StopMeleeAudioNow()
		{
			try { FightMusicSystem.StopForQuit(); }
			catch (Exception e) { Log("stopping the fight song failed: " + e); }
			try { CssSystem.StopMusicNow(); }
			catch (Exception e) { Log("stopping the menu song failed: " + e); }
			try { ResultsSystem.StopForQuit(); }
			catch (Exception e) { Log("stopping the fanfare failed: " + e); }
			try { MeleeAudioSystem.StopForQuit(); }
			catch (Exception e) { Log("stopping the fight sound failed: " + e); }
		}

		private static void SaveRows(string why)
		{
			try
			{
				if (_settings?.Dirty == true)
					_settings.SaveAll(why);
				if (_cheats?.Dirty == true)
					_cheats.SaveAll(why);
			}
			catch (Exception e)
			{
				Log("saving the options failed: " + e.Message);
			}
		}

		// ---------------------------------------------------------------- input

		/// <summary>The owner's controller is connected (else the keyboard and the mouse drive the menu, whoever opened it).</summary>
		private static bool OwnerPadConnected => _ownerPad >= 0 && MeleeGamepads.IsConnected(_ownerPad);

		private static bool KeyboardDrives => _ownerKeyboard || !OwnerPadConnected;

		private static PauseMenuInput ReadInput(out bool escape)
		{
			escape = false;
			var input = new PauseMenuInput { Focus = Main.hasFocus, Hovered = _hovered, Click = _click, MouseStill = !_mouseMoved };
			_mouseMoved = false;
			_click = 0;
			MouseState m = Mouse.GetState();
			int wheel = m.ScrollWheelValue;
			bool wheelKnown = _wheelKnown;
			_wheelKnown = true;
			int wheelWas = _wheelWas;
			_wheelWas = wheel;
			KeyboardState k = Keyboard.GetState();
			bool esc = k.IsKeyDown(Keys.Escape);
			bool escEdge = esc && !_escWas;
			_escWas = esc;
			MeleeGamepads.PollFresh();
			if (!input.Focus)
				return input;
			if (KeyboardDrives)
			{
				input.Up = k.IsKeyDown(Keys.Up) || k.IsKeyDown(Keys.W);
				input.Down = k.IsKeyDown(Keys.Down) || k.IsKeyDown(Keys.S);
				input.Left = k.IsKeyDown(Keys.Left) || k.IsKeyDown(Keys.A);
				input.Right = k.IsKeyDown(Keys.Right) || k.IsKeyDown(Keys.D);
				input.Confirm = k.IsKeyDown(Keys.Enter) || k.IsKeyDown(Keys.Space) || k.IsKeyDown(Keys.X);
				input.Cancel = k.IsKeyDown(Keys.Z) || k.IsKeyDown(Keys.Back);
				input.Toggle = AnchorKeyDown(k);
				if (wheelKnown)
					input.Wheel = (wheel - wheelWas) / 120;
			}
			else
			{
				input.Hovered = -1;
				input.Click = 0;
			}
			// Escape always closes it (Terraria's own way out of a window), whoever opened it.
			escape = escEdge;
			if (OwnerPadConnected)
			{
				ButtonMap map = UI.Prompts.MenuPad.MapForPad(_ownerPad);   // menu-ab: that controller's printed letters
				GamepadSample g = MeleeGamepads.Get(_ownerPad).Unmapped();
				MeleePad pad = GamepadMapping.ToMeleePad(g, map);
				input.Up |= pad.StickY > 40 || (pad.Buttons & PadButton.DPadUp) != 0;
				input.Down |= pad.StickY < -40 || (pad.Buttons & PadButton.DPadDown) != 0;
				input.Left |= pad.StickX < -40 || (pad.Buttons & PadButton.DPadLeft) != 0;
				input.Right |= pad.StickX > 40 || (pad.Buttons & PadButton.DPadRight) != 0;
				input.Confirm |= (pad.Buttons & PadButton.A) != 0;
				input.Cancel |= (pad.Buttons & PadButton.B) != 0;
				// the button a saved mapping gives to pause opened this menu, and closes it too
				input.Start |= (pad.Buttons & PadButton.Start) != 0 || (pad.Buttons & (PadButton.A | PadButton.B)) == 0 && MeleeGamepads.Get(_ownerPad).Held(GamepadButtons.Start);
				input.Toggle |= g.Held(GamepadButtons.Back);
			}
			input.Focus = MeleeGamepads.LastPollFocused;
			return input;
		}

		/// <summary>The keys of the "Place arena anchor" keybind (G by default), read straight from the keyboard.</summary>
		private static bool AnchorKeyDown(KeyboardState k)
		{
			bool any = false;
			try
			{
				List<string> keys = ModesSystem.PlaceArenaAnchor?.GetAssignedKeys(InputMode.Keyboard);
				if (keys != null)
					foreach (string name in keys)
						if (Enum.TryParse(name, out Keys key))
						{
							any = true;
							if (k.IsKeyDown(key))
								return true;
						}
			}
			catch (Exception) { }
			return !any && k.IsKeyDown(ModesSystem.DefaultAnchorKey);
		}

		/// <summary>Any button that can drive or close the menu is down (the owner's controller, the keyboard, the mouse).</summary>
		private static bool AnyButtonHeld()
		{
			KeyboardState k = Keyboard.GetState();
			MouseState m = Mouse.GetState();
			MeleeGamepads.PollFresh();
			bool held = m.LeftButton == ButtonState.Pressed || m.RightButton == ButtonState.Pressed
			            || k.IsKeyDown(Keys.Enter) || k.IsKeyDown(Keys.Space) || k.IsKeyDown(Keys.X) || k.IsKeyDown(Keys.Z)
			            || k.IsKeyDown(Keys.Back) || k.IsKeyDown(Keys.Escape) || AnchorKeyDown(k);
			if (OwnerPadConnected)
			{
				ButtonMap map = UI.Prompts.MenuPad.MapForPad(_ownerPad);   // menu-ab: that controller's printed letters
				GamepadSample g = MeleeGamepads.Get(_ownerPad).Unmapped();
				MeleePad pad = GamepadMapping.ToMeleePad(g, map);
				held |= (pad.Buttons & (PadButton.A | PadButton.B | PadButton.Start)) != 0 || g.Held(GamepadButtons.Back)
				        || MeleeGamepads.Get(_ownerPad).Held(GamepadButtons.Start);
			}
			return held;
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

		/// <summary>Melee's own menu sounds when the audio piece is there (0 back, 1 forward, 2 move, 3 error), else Terraria's.</summary>
		private static void PlayMenuSound(int which)
		{
			ICssSoundSink sink = CssMatchStart.Sound;
			if (sink != null)
			{
				try
				{
					sink.PlayMenuSound(which);
					return;
				}
				catch (Exception) { }
			}
			SoundEngine.PlaySound(which switch { 0 => SoundID.MenuClose, 1 => SoundID.MenuOpen, 3 => SoundID.MenuClose, _ => SoundID.MenuTick });
		}

		// ---------------------------------------------------------------- drawing (a Terraria window: its panel and fonts)

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			if (Main.dedServ || _menu == null)
				return;
			if (_closing && _guard.Frames < AnchorFlow.ReleaseHintFrames)
				return;
			int index = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
			_layer ??= new LegacyGameInterfaceLayer("MeleeTerraria: Pause Menu", Draw, InterfaceScaleType.UI);
			if (index >= 0)
				layers.Insert(index, _layer);
			else
				layers.Add(_layer);
		}

		private static bool Draw()
		{
			PauseMenu menu = _menu;
			if (menu == null)
				return true;
			try
			{
				if (_closing)
				{
					Utils.DrawBorderString(Main.spriteBatch, AnchorFlowSystem.ReleaseHint, new Vector2(Main.screenWidth / 2f, Main.screenHeight / 2f),
						Color.White, 1f, 0.5f, 0.5f);
					return true;
				}
				DrawMenu(menu);
			}
			catch (Exception e)
			{
				if (!_drawFailed)
					Log("drawing failed: " + e.Message);
				_drawFailed = true;
			}
			return true;
		}

		private static void DrawMenu(PauseMenu menu)
		{
			SpriteBatch sb = Main.spriteBatch;
			DynamicSpriteFont font = FontAssets.MouseText.Value;
			bool main = menu.Page == PausePage.Main;
			int rows = Math.Max(0, menu.VisibleRowCount);
			float w = main ? 600f : 820f, rowH = main ? 46f : 32f;
			const float titleH = 70f, descH = 58f, hintH = 34f;
			float h = titleH + Math.Max(rows, 1) * rowH + 14f + descH + hintH;
			float x = Main.screenWidth / 2f - w / 2f, y = Main.screenHeight / 2f - h / 2f;
			Utils.DrawInvBG(sb, x, y, w, h);
			string title = menu.Title + (_ownerPort != 0 ? $"  (P{_ownerPort + 1})" : "");
			Utils.DrawBorderStringBig(sb, title, new Vector2(x + w / 2f, y + 38f), Color.White, 0.75f, 0.5f, 0.5f);
			int hovered = -1;
			for (int i = 0; i < rows; i++)
			{
				int row = menu.Top + i;
				float ry = y + titleH + i * rowH;
				var rect = new Rectangle((int)(x + 18f), (int)ry, (int)(w - 36f), (int)rowH);
				bool header = menu.IsHeader(row);
				bool selected = row == menu.Cursor && !header;
				bool enabled = menu.Enabled(row);
				if (!header && rect.Contains(Main.mouseX, Main.mouseY))
					hovered = row;
				if (selected)
					Utils.DrawInvBG(sb, rect.X, rect.Y + 3, rect.Width, rect.Height - 6, new Color(73, 94, 171, 255) * 0.75f);
				float cy = ry + rowH / 2f;
				if (main)
				{
					Color c = !enabled ? new Color(115, 115, 115) : selected ? Color.Gold : new Color(230, 230, 230);
					Utils.DrawBorderStringBig(sb, menu.Label(row), new Vector2(x + w / 2f, cy + 4f), c, selected ? 0.56f : 0.5f, 0.5f, 0.5f);
				}
				else if (header)
					Utils.DrawBorderString(sb, menu.Label(row), new Vector2(x + 30f, cy + 2f), new Color(255, 205, 90), 0.95f, 0f, 0.5f);
				else
				{
					Color c = selected ? Color.Gold : new Color(235, 235, 235);
					Utils.DrawBorderString(sb, menu.Label(row), new Vector2(x + 50f, cy + 2f), c, 0.88f, 0f, 0.5f);
					string v = menu.Value(row);
					if (v != null)
						Utils.DrawBorderString(sb, selected ? "<  " + v + "  >" : v, new Vector2(x + w - 44f, cy + 2f), c, 0.88f, 1f, 0.5f);
				}
			}
			if (!main && menu.Top > 0)
				Utils.DrawBorderString(sb, "...", new Vector2(x + w / 2f, y + titleH - 10f), Color.LightGray, 0.8f, 0.5f, 0.5f);
			if (!main && menu.Top + rows < menu.RowCount)
				Utils.DrawBorderString(sb, "...", new Vector2(x + w / 2f, y + titleH + rows * rowH + 4f), Color.LightGray, 0.8f, 0.5f, 0.5f);
			// the highlighted row's description, two lines at most
			float descY = y + titleH + Math.Max(rows, 1) * rowH + 14f;
			string desc = menu.Description ?? "";
			const float descScale = 0.82f;
			string[] lines = Utils.WordwrapString(desc, font, (int)((w - 56f) / descScale), 2, out _);
			int drawn = 0;
			foreach (string line in lines)
			{
				if (string.IsNullOrWhiteSpace(line) || drawn >= 2)
					continue;
				Utils.DrawBorderString(sb, line.Trim(), new Vector2(x + w / 2f, descY + drawn * 22f), new Color(205, 205, 205), descScale, 0.5f, 0f);
				drawn++;
			}
			UI.Prompts.InputPrompts.DrawBorder(sb, Hint(main), new Vector2(x + w / 2f, y + h - 18f), Color.LightGray, 0.78f, 0.5f, 0.5f, w - 24f, OwnerContext());   // button-icons
			if (KeyboardDrives)
			{
				if (new Rectangle((int)x, (int)y, (int)w, (int)h).Contains(Main.mouseX, Main.mouseY))
					Main.LocalPlayer.mouseInterface = true;
				_hovered = hovered;
				// Compared here only: Main.mouseX is in the interface's scale while the layer draws and in pixels in the update.
				if (_mouseKnown && Main.hasFocus && (Main.mouseX != _mouseX || Main.mouseY != _mouseY))
					_mouseMoved = true;
				_mouseKnown = true;
				_mouseX = Main.mouseX;
				_mouseY = Main.mouseY;
				// A click is a press over a row, with the window's focus (a lost focus never clicks).
				if (hovered >= 0 && Main.hasFocus)
				{
					if (Main.mouseLeft && Main.mouseLeftRelease)
					{
						_click = 1;
						Main.mouseLeftRelease = false;
					}
					else if (Main.mouseRight && Main.mouseRightRelease)
					{
						_click = -1;
						Main.mouseRightRelease = false;
					}
				}
			}
			else
				_hovered = -1;
		}

		/// <summary>The controls line (English, visible): the owner's device, its buttons by that controller's menu map (menu-ab).</summary>
		private static string Hint(bool main)
		{
			bool pad = OwnerPadConnected;
			ButtonMap map = pad ? UI.Prompts.MenuPad.MapForPad(_ownerPad) : UI.Prompts.MenuPad.Map();
			return MenuButtonHints.PauseMenu(map, main, UI.Prompts.InputPrompts.DeviceOfPort(_ownerPort, _ownerPad));
		}

		/// <summary>The pictures and the device of the port that opened the menu. Its family, not the global one (that one can still be another player's pad).</summary>
		private static UI.Prompts.PromptContext OwnerContext()
		{
			UI.Prompts.PromptFamily family = OwnerPadConnected ? UI.Prompts.InputPrompts.PictureFamilyOfPad(_ownerPad) : UI.Prompts.PromptStyle.Family;
			return new UI.Prompts.PromptContext(family, UI.Prompts.InputPrompts.DeviceOfPort(_ownerPort, _ownerPad));
		}

		// ---------------------------------------------------------------- detours

		private static bool PauseWhileOpen(On_Main.orig_CanPauseGame orig)
			=> orig() || (_menu != null && Main.netMode == NetmodeID.SinglePlayer);

		private static void NoChatWhileOpen(On_Main.orig_DoUpdate_Enter_ToggleChat orig)
		{
			if (_menu == null)
			{
				orig();
				return;
			}
			Main.chatRelease = false;
		}

		/// <summary>Terraria's inventory key while the menu is up: nothing (UpdateUI reads Escape itself and closes the menu).</summary>
		private static void EscapeCloses(On_Player.orig_ToggleInv orig, Player self)
		{
			if (_menu == null)
			{
				orig(self);
				return;
			}
		}
	}
}
