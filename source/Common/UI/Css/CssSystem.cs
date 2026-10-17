// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.UI;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// Melee's character select screen when a world opens, then Melee's match start (docs/CSS_MATCH_START.md,
	/// "Implementation" and "Attempt 2" sections). Option C of the design: the screen and its rules live in the host
	/// (CssSession, CssHost, CssPainter); pictures and the song come from the user's own disc (tools/css_convert,
	/// CssAssets, CssMusic); nothing of the game is in the mod.
	///
	/// Flow (agent:melee-ui, D-user purist flow: Melee's menus first, the character screen clean):
	///  0. Entering a world opens the MODE MENU (CssMenu: ModeMenuSession / ModeMenuPainter), Melee's VS. Mode list with
	///     TERRASMASH first: TERRASMASH, Melee (Stock or Time with the numbers of Custom Rules), Special Melee > Stamina
	///     Mode, Custom Rules. Its pick opens the character screen in that mode; Back at the VS. Mode list does nothing
	///     (a picked mode is the only way out). The character screen's BACK returns to it, as Melee returns to the VS menu. The rules are the player's
	///     (CssPlayer saves them; ModesConfig gives the defaults) and are pushed into ModesConfig for the match.
	///     G or a Select tap, with Main menu, asks and Yes opens this menu. The Start menu's "Go back to Terrasmash Main Menu" (U19)
	///     opens this same menu and then ends the fight (Common/Terrasmash/AnchorFlowSystem). Back at the VS. Mode list does not
	///     leave it (g56).
	///  1. Entering a world (single player, native engine on, option on, not a lab run) queues the menu and starts
	///     decoding the converted pictures on a worker thread. It opens once the multiplayer piece has published
	///     IMeleeMatchSetup (and the pictures are decoded, or 2 s passed), or after 4 s without the setup (then the ports
	///     are built here the same way, and kept private).
	///  2. While it is up the world is PAUSED (Main.CanPauseGame answers true), every vanilla interface layer is hidden,
	///     Terraria's music is silent, Enter does not open the chat and Escape (from the keyboard) is BACK. The screen
	///     fills the backbuffer: a centred 16:9 view, black bars around it otherwise. Everything between the devices and
	///     the session (controllers, joins, keyboard and mouse latches) is <see cref="CssHost"/>, Terraria-free.
	///  3. Start (or BACK) finishes the session. The screen stays up, and the world paused, until every button and key
	///     that could have closed it is released (CssHost's release guard): the Start that begins the match never opens
	///     Terraria's settings, Enter never opens the chat, a held A never becomes an attack.
	///     At Start: the mode goes to the damage-modes piece (MeleeModes: SMASH places the arena anchor at the player's
	///     feet; HP and 200% remove it and pick the mode), the fighters go to IMeleeMatchSetup (RequestStart for a match
	///     starter, multiplayer part 4) or, when no starter takes it, the local fighter goes through the existing route
	///     (CharacterSelectState.Select), and one re-creation of the fighter is requested (CssMatchStart's hook 9).
	///  4. The world resumes and Melee's start runs: "Ready" with its gauge (85 frames), then "GO!" (40), the voices
	///     through <see cref="CssMatchStart.Sound"/>, input locked during Ready and the HUD hidden until GO ends (hooks 1
	///     and 2 of <see cref="CssMatchStart"/>).
	/// </summary>
	public class CssSystem : ModSystem
	{
		/// <summary>Frames to wait for IMeleeMatchSetup before opening with ports built here.</summary>
		public const int MaxWaitForSetup = 240;

		/// <summary>Frames to wait for the pictures' decoding (with the setup ready) before opening with stand-ins.</summary>
		public const int MaxWaitForPictures = 120;

		private static Mod _mod;
		private static readonly CssHost Host = new();
		private static bool _queued;
		private static int _waited;
		private static readonly CssCountdown Countdown = new();
		private static CssMusic _music;

		/// <summary>The menu owns its song through the closing fade, even after its screen closes.</summary>
		internal static bool OwnsMusic => _music != null;
		private static CssAssets _assets;
		private static bool _assetsLogged;
		private static CssSpriteBatchCanvas _canvas;
		private static bool _holdingPads;
		private static bool _startPending;
		private static readonly HashSet<int> LoggedSounds = new();

		// The mode menu (CssMenu.cs): up before the character screen, and again after its BACK.
		private static ModeMenuSession _menu;
		private static bool _menuClosing, _backToMenu;
		private static int _menuClosingFrames;
		private static TerrasmashMode? _menuPicked;
		// g16: the boss rush picked on the mode menu's Boss Rush screen, carried into the plan at Start; the sprites of that screen.
		private static global::MeleeTerraria.Common.BossRush.BossRushPlan _menuBossRush;
		private static global::MeleeTerraria.Common.BossRush.BossSpriteCanvas _bossSprites;
		private static IMeleeMatchSetup _menuSetup;
		private static int _menuMouseX, _menuMouseY, _menuWheel;
		private static bool _menuWheelKnown;
		private static bool _menuMouseKnown;
		private static ulong _menuPollFlip;

		/// <summary>The rules Custom Rules edits (the local player's; CssPlayer saves them; ModesConfig gives the defaults).</summary>
		public static MeleeRules Rules = new();

		/// <summary>The row of the mode menu's top screen to highlight next time (Melee keeps its cursor).</summary>
		public static int MenuTopCursor;

		/// <summary>
		/// The local player has started a match from this screen before (CssPlayer saves it). Melee places a port's token
		/// on the fighter its save remembers and leaves it in the hand on a fresh save (gm_SetupPlayerDefaults: ckind
		/// None): so the first visit shows no fighter chosen, later visits the last one (agent:melee-ui, play-test point 4).
		/// </summary>
		public static bool FighterPicked;

		/// <summary>The mode menu or the character screen is up (or closing): the world stays paused and the layers hidden.</summary>
		public static bool IsOpen => Host.IsOpen || _menu != null;

		public static bool MenuOpen => _menu != null;

		public static CssSession Session => Host.Session;

		// ---------------------------------------------------------------- lifecycle

		public override void Load()
		{
			_mod = Mod;
			Host.Log = Log;
			if (Main.dedServ)
				return;
			On_Main.CanPauseGame += PauseWhileOpen;
			On_Main.DoUpdate_Enter_ToggleChat += NoChatWhileOpen;
			On_Player.ToggleInv += EscapeIsBack;
			On_Main.UpdateAudio_DecideOnNewMusic += SilenceWhileOpen;
			On_Main.UpdateAudio_DecideOnTOWMusic += SilenceWhileOpenTow;
		}

		public override void Unload()
		{
			if (!Main.dedServ)
			{
				On_Main.CanPauseGame -= PauseWhileOpen;
				On_Main.DoUpdate_Enter_ToggleChat -= NoChatWhileOpen;
				On_Player.ToggleInv -= EscapeIsBack;
				On_Main.UpdateAudio_DecideOnNewMusic -= SilenceWhileOpen;
				On_Main.UpdateAudio_DecideOnTOWMusic -= SilenceWhileOpenTow;
			}
			ResetAll();
			CssPlayer.ForgetWorldPlayer();
			Host.Log = null;
			CssAssets assets = _assets;
			CssSpriteBatchCanvas canvas = _canvas;
			_assets = null;
			_canvas = null;
			if (assets != null || canvas != null)
				Main.QueueMainThreadAction(() =>
				{
					assets?.Dispose();
					canvas?.Dispose();
				});
			_mod = null;
		}

		public override void OnWorldLoad() => ResetAll();

		public override void OnWorldUnload() => ResetAll();

		internal static void ReleaseForTerrarian() => ResetAll();

		private static void ResetAll()
		{
			if (Host.IsOpen || _menu != null)
				ReleasePads();
			_menu = null;
			_menuClosing = false;
			_backToMenu = false;
			_menuSetup = null;
			Host.Reset();
			_queued = false;
			_startPending = false;
			_pendingAnchorPlan = null;
			Countdown.Stop();
			CssMatchStart.ReadyStepsLeft = 0;
			CssMatchStart.ScreenOpen = false;
			CssMatchStart.InputLocked = false;
			CssMatchStart.HudVisible = true;
			_music?.Dispose();
			_music = null;
		}

		private static void Log(string s) => _mod?.Logger.Info("[css] " + s);

		// ---------------------------------------------------------------- opening

		/// <summary>True when the screen may open by itself in this world (and why not, for the log).</summary>
		private static bool AutoOpenAllowed(out string why)
		{
			why = null;
			if (Main.dedServ || Main.netMode != NetmodeID.SinglePlayer)
				why = "not single player";
			else if (!EngineConfig.Enabled)
				why = "the native engine is off (Engine Config > Use Melee Engine)";
			else if (CssConfig.Get?.ShowSelectScreenOnWorldEntry == false)
				why = "the option Show Select Screen On World Entry is off";
			else if (string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB"), "1", StringComparison.Ordinal)
			         && !string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB_CSS"), "1", StringComparison.Ordinal))
				why = "a lab run (MELEE_LAB=1; MELEE_LAB_CSS=1 shows it)";
			return why == null;
		}

		/// <summary>From the local player's OnEnterWorld.</summary>
		internal static void QueueAtWorldEntry()
		{
			if (Main.LocalPlayer.GetModPlayer<MeleePlayer>().TerrarianSelected)
				return;
			if (!AutoOpenAllowed(out string why))
			{
				Log("not shown on world entry: " + why);
				return;
			}
			BeginAssets();
			_queued = true;
			_waited = 0;
		}

		/// <summary>
		/// Opens the screen now (the /meleecss command, the queued world entry, or the stage select's Back). False when it
		/// cannot. <paramref name="resume"/>: the plan of the Start the stage select went back from; the screen reopens in
		/// its mode with every door's kind and fighter as they were (play-test round B3).
		/// </summary>
		public static bool Open(string reason, TerrasmashMatchPlan resume = null, TerrasmashMode? mode = null)
		{
			if (Main.dedServ || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer || Host.IsOpen || _menu != null)
				return false;
			Player player = Main.LocalPlayer;
			if (player == null || !player.active)
				return false;
			_queued = false;
			_startPending = false;
			Countdown.Stop();
			CssMatchStart.ReadyStepsLeft = 0;
			CssMatchStart.InputLocked = false;
			CssMatchStart.HudVisible = true;
			// The chat that sent /meleecss is done; the screen never shares the keyboard with it.
			if (Main.drawingPlayerChat)
				Main.drawingPlayerChat = false;

			IMeleeMatchSetup setup = MeleeMatchSetup.Current;
			bool local = setup == null;
			if (local)
			{
				// Not published (the 16:9 step is off or late): the same defaults, built here and kept private.
				PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
				MeleeGamepads.Poll(CssHost.PollKeyBase);
				setup = new MeleeMatchSetup(pp.BackBufferWidth, pp.BackBufferHeight, false, MeleeGamepads.ConnectedMask,
				                            () => ModContent.GetInstance<EngineConfig>()?.GetButtonMap() ?? ButtonMap.Default);
			}

			string saved = player.GetModPlayer<MeleePlayer>().EngineFighter;
			var cells = new int[CssSession.PortCount];
			PortBinding[] ports = setup.Ports;
			for (int i = 0; i < cells.Length; i++)
			{
				cells[i] = -1;
				if (i == 0)
					cells[i] = FighterPicked ? CssGrid.IndexOfRoster(saved) : -1;
				else if (ports[i].CharKind >= 0)
				{
					int r = MeleeRoster.IndexOfCss(ports[i].CharKind);
					cells[i] = r >= 0 ? CssGrid.IndexOfRoster(MeleeRoster.All[r].Name) : -1;
				}
			}

			// The mode the screen shows is the one of the match in progress (TERRASMASH! by default; the key-G anchor
			// outside a match counts as STOCK).
			TerrasmashMode rules = mode ?? (TerrasmashSystem.Plan != null ? TerrasmashSystem.Mode
				: MeleeModes.AnchorActive ? TerrasmashMode.Stock : TerrasmashModes.Default);
			if (resume != null)
			{
				// Back from the stage select: nothing of that Start reached the setup or the saved fighter yet (HandOver
				// runs after the stage select confirms), so the mode, the kinds and the picks come from its plan.
				rules = resume.Mode;
				cells = CssStart.ResumeCells(resume);
				for (int i = 0; i < CssSession.PortCount; i++)
					if (setup.Ports[i].Kind != resume.Kinds[i])
						setup.SetPortKind(i, resume.Kinds[i]);
			}

			Host.Map = ButtonMapNow();
			Host.PreferredPad = MeleeControls.PreferredControllerIndex;
			ApplyKeyboardFighter();
			Host.View = View(setup, global::MeleeTerraria.Common.Camera.ViewportMath.ForcesWidescreen(rules));
			// Back from the stage select: the costumes and team battle of that Start come back too (verification B.1).
			Host.Open(setup, local, cells, rules, ReadRaw(), resume);
			// The numbers of Custom Rules (the player's saved rules): the marquee shows them, the plan carries them, and
			// TerrasmashSystem.Begin hands them to the engine and the HUD for that match only.
			var mc = ModContent.GetInstance<ModesConfig>();
			// Boss Rush v2: the run's own lives (its Custom Rules), not Melee's stocks.
			Host.Session.StocksOption = rules == TerrasmashMode.BossRush ? global::MeleeTerraria.Common.BossRush.BossRushSystem.Rules.Stock : Math.Clamp(Rules.Stocks, 1, 99);
			Host.Session.TimeLimitOption = Rules.TimeLimitSeconds;
			Host.Session.FriendlyFireOption = Rules.FriendlyFire;
			Host.Session.StaminaHpOption = Math.Clamp(mc?.StaminaHp ?? TerrasmashModes.StaminaHpDefault, 1, 999);
			CssMatchStart.ScreenOpen = true;
			HoldPads();
			BeginAssets();
			CompleteAssets();
			StartMusic(force: false);
			FightMusicSystem.PremeasureSongs();
			HandleEvents(Host.Events);
			Log($"opened ({reason}): view {DescribeView()}; hands {HandsText()}; free controllers {MeleeGamepads.MaskText(Host.FreeMask)}; " +
			    $"setup {(local ? "not published: built here with the same defaults" : "published")} ({(setup as MeleeMatchSetup)?.Describe()}); " +
			    $"saved fighter {saved}; mode {rules}; CPU slots {Host.Session.CpuSupported}; " +
			    $"pictures {(_assets?.Completed == true ? _assets.Summary : "still decoding (stand-ins until then)")}");
			return true;
		}

		private static ButtonMap ButtonMapNow() => ModContent.GetInstance<EngineConfig>()?.GetButtonMap() ?? ButtonMap.Default;

		/// <summary>The keyboard and mouse of this frame. Focus is the window's; the chat cannot be open with the screen.</summary>
		private static CssRawInput ReadRaw()
		{
			KeyboardState k = Keyboard.GetState();
			MouseState m = Mouse.GetState();
			return new CssRawInput
			{
				Focus = Main.hasFocus,
				Left = k.IsKeyDown(Keys.Left) || k.IsKeyDown(Keys.A),
				Right = k.IsKeyDown(Keys.Right) || k.IsKeyDown(Keys.D),
				Up = k.IsKeyDown(Keys.Up) || k.IsKeyDown(Keys.W),
				Down = k.IsKeyDown(Keys.Down) || k.IsKeyDown(Keys.S),
				KeyConfirm = k.IsKeyDown(Keys.X) || k.IsKeyDown(Keys.Space),
				KeyCancel = k.IsKeyDown(Keys.Z) || k.IsKeyDown(Keys.Back),
				KeyEnter = k.IsKeyDown(Keys.Enter),
				KeyEscape = k.IsKeyDown(Keys.Escape),
				KeyColorNext = k.IsKeyDown(Keys.E),
				KeyColorPrev = k.IsKeyDown(Keys.Q),
				MouseLeft = m.LeftButton == ButtonState.Pressed,
				MouseRight = m.RightButton == ButtonState.Pressed,
				MouseX = m.X,
				MouseY = m.Y,
				MouseWheel = m.ScrollWheelValue,
			};
		}

		private static string HandsText()
		{
			int[] h = Host.Hands;
			bool keys = KeyboardFighter.NamesKeyboard;
			return string.Join(", ", Enumerable.Range(0, 4).Select(i =>
				$"P{i + 1} {(i == 0 ? KeyboardFighter.Port0Device(h[i], keys) : (h[i] < 0 ? "none" : "pad " + h[i]))}"));
		}

		/// <summary>Publishes the fighter keyboard option and whether port 0's hand may be shared with it. The select keys stay.</summary>
		private static void ApplyKeyboardFighter()
		{
			ControlsConfig cfg = ControlsConfig.Get;
			if (cfg == null)
				return;
			KeyboardFighter.Publish(cfg.KeyboardMeleeFighter);
			Host.KeyboardDrivesFighter = cfg.KeyboardMeleeFighter;
		}

		private static void HoldPads()
		{
			if (_holdingPads)
				return;
			try
			{
				Host.Setup.HoldControllers();
				_holdingPads = true;
			}
			catch (Exception e)
			{
				Log("could not hold the controllers: " + e.Message);
			}
		}

		private static void ReleasePads()
		{
			if (!_holdingPads)
				return;
			try
			{
				(Host.Setup ?? _menuSetup)?.ReleaseControllers();
			}
			catch (Exception e)
			{
				Log("could not release the controllers: " + e.Message);
			}
			_holdingPads = false;
		}

		// ---------------------------------------------------------------- the pictures

		private static void BeginAssets()
		{
			global::MeleeTerraria.Common.Configs.FirstRunNotice.ShowSetupIfMissing();
			if (_assets == null)
			{
				_assets = new CssAssets(
					global::MeleeTerraria.Common.Configs.TerrasmashLocations.Css(CssConfig.Get?.ConvertedFilesFolder),
					global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ModContent.GetInstance<EngineConfig>()?.MeleeFilesDir));
				_assetsLogged = false;
			}
			_assets.BeginLoad();
		}

		/// <summary>Makes the textures once the worker is done (game thread; never waits).</summary>
		private static void CompleteAssets()
		{
			if (_assets == null || !_assets.TryComplete(Main.graphics.GraphicsDevice) || _assetsLogged)
				return;
			_assetsLogged = true;
			Countdown.ReadyFrames = _assets.LayoutInt("countdown.ready_frames", CssCountdown.DefaultReadyFrames);
			Countdown.GoFrames = _assets.LayoutInt("countdown.go_frames", CssCountdown.DefaultGoFrames);
			Log("pictures: " + _assets.Summary);
			foreach (string bad in _assets.Refused)
				Log("  refused picture (its stand-in is drawn): " + bad);
		}

		/// <summary>Drops the converted pictures and reads them again (the command's "reload").</summary>
		public static void ReloadAssets()
		{
			_canvas?.Dispose();
			_canvas = null;
			_assets?.Dispose();
			_assets = null;
			BeginAssets();
			_assets.Load(Main.graphics.GraphicsDevice);
			CompleteAssets();
		}

		private static void StartMusic(bool force = true)
		{
			FightMusicSystem.YieldToScreen();   // U16: a fight song stops before the menu song (never two songs at once)
			if (!force && _music != null && !_music.Finished && _music.Failure == null)
				return;   // the mode menu's song goes on into the character screen (Melee plays one song through both)
			_music?.Dispose();
			_music = null;
			CssConfig cfg = CssConfig.Get;
			if (cfg != null && !cfg.MenuMusic)
				return;
			string file = string.IsNullOrWhiteSpace(cfg?.MenuSongFile) ? "menu01.hps" : cfg.MenuSongFile;
			string why1 = null, why2 = null;
			string css = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Css(cfg?.ConvertedFilesFolder);
			_music = CssMusic.TryOpen(Path.Combine(css, file), out why1);
			if (_music == null)
			{
				string files = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ModContent.GetInstance<EngineConfig>()?.MeleeFilesDir);
				_music = CssMusic.TryOpen(Path.Combine(files, file), out why2);
			}
			if (_music == null)
			{
				Log($"menu song: none ({why1 ?? "no converted folder"}; {why2 ?? "no Melee Files Dir"}): the screen is silent");
				return;
			}
			try
			{
				_music.Play(Main.musicVolume * (cfg?.MenuMusicVolume ?? 1f));
				if (_music.Failure != null)
					throw new InvalidDataException(_music.Failure);
				Log($"menu song: {_music.Path} ({_music.Stream.SampleRate} Hz, {_music.Stream.Channels} ch, {_music.Stream.Blocks.Count} blocks, loops at block {_music.Stream.LoopBlock})");
			}
			catch (Exception e)
			{
				Log("menu song could not play: " + e.Message);
				_music.Dispose();
				_music = null;
			}
		}

		// ---------------------------------------------------------------- per frame (UI update runs while paused)

		public override void UpdateUI(GameTime gameTime)
		{
			if (Main.dedServ)
				return;
			CompleteAssets();
			if (_queued)
			{
				_waited++;
				bool setupReady = MeleeMatchSetup.Current != null;
				bool picturesReady = _assets == null || _assets.Decoded;
				if (Main.gameMenu)
					_queued = false;
				else if ((setupReady && (picturesReady || _waited > MaxWaitForPictures)) || _waited > MaxWaitForSetup)
				{
					if (!setupReady)
						Log($"IMeleeMatchSetup was not published after {MaxWaitForSetup} frames: opening with ports built here");
					OpenMenu("world entry");
					return;                               // the opening frame only primes what is held
				}
			}
			if (_menu != null)
			{
				if (Main.gameMenu)
					ResetAll();
				else
					StepMenu();
			}
			if (Host.IsOpen)
			{
				if (Main.gameMenu)
					ResetAll();
				else
					StepScreen();
			}
			if (_music != null)
			{
				// CssMusic catches its own errors; this is the last net (nothing may escape UpdateUI: verification N-2).
				try
				{
					float vol = Main.musicVolume * (CssConfig.Get?.MenuMusicVolume ?? 1f);
					_music.Update(vol, Main.hasFocus || Main.instance.IsActive);
				}
				catch (Exception e)
				{
					Log($"menu song stopped: {e.GetType().Name}: {e.Message}");
					_music.Dispose();
				}
				if (_music.Failure != null)
					Log($"menu song stopped: {_music.Failure} (a damaged file?): the screen goes on in silence");
				if (_music.Finished)
					_music = null;
			}
		}

		private static void StepScreen()
		{
			ApplyKeyboardFighter();
			Host.Map = ButtonMapNow();
			Host.PreferredPad = MeleeControls.PreferredControllerIndex;
			Host.View = View(Host.Setup, ScreenIsBossRush());
			if (Main.drawingPlayerChat)
				Main.drawingPlayerChat = false;
			Host.Frame(ReadRaw());
			HandleEvents(Host.Events);
			if (Host.StartedThisFrame)
				OnStarted(Host.Session);
			else if (Host.BackThisFrame)
				OnBack();
			if (Host.ClosedThisFrame)
				EndClose();
		}

		/// <summary>The view of the character select screen and of the match start (READY / GO). agent:ans-camera (row 24): 4:3 only in
		/// the 4:3 modes (a 4:3 screen, or Camera > Aspect ratio 4:3), 16:9 otherwise, exactly as before (MeleeCameraSystem.MenuViewport).
		/// Round 2 (answer 118): <paramref name="bossRush"/> = the screen shows Boss Rush (its own rules), which is always 16:9; null =
		/// the match being played decides (the countdown runs after TerrasmashSystem.Begin).</summary>
		private static CssView View(IMeleeMatchSetup setup, bool? bossRush)
		{
			PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
			PixelRect r = global::MeleeTerraria.Common.Camera.MeleeCameraSystem.MenuViewport(pp.BackBufferWidth, pp.BackBufferHeight, bossRush);
			if (r.Width > 0 && r.Height > 0)
				return new CssView(r.X, r.Y, r.Width, r.Height);
			return ModeMenuView(setup);
		}

		/// <summary>Round 2 (answer 118): the open character screen shows Boss Rush (its session's rules, which the screen may change).</summary>
		private static bool ScreenIsBossRush()
			=> Host.Session != null && global::MeleeTerraria.Common.Camera.ViewportMath.ForcesWidescreen(Host.Session.Rules);

		/// <summary>The view of the mode menus before the character screen: always 16:9 (their layout, the Boss Rush grid included,
		/// spans the 16:9 width of MnMaAll's camera).</summary>
		private static CssView ModeMenuView(IMeleeMatchSetup setup)
		{
			PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
			int w = pp.BackBufferWidth, h = pp.BackBufferHeight;
			if (setup != null && setup.BackBufferWidth == w && setup.BackBufferHeight == h)
			{
				PixelRect r = setup.MeleeViewport;
				if (r.Width > 0 && r.Height > 0)
					return new CssView(r.X, r.Y, r.Width, r.Height);
			}
			return CssView.ForBackbuffer(w, h);
		}

		private static string DescribeView()
		{
			PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
			CssView v = Host.View;
			return $"backbuffer {pp.BackBufferWidth}x{pp.BackBufferHeight}, view {v.Width}x{v.Height} at ({v.X},{v.Y}), {v.Scale:0.##} px per unit";
		}

		// ---------------------------------------------------------------- events and sounds

		private static void HandleEvents(List<CssEvent> events)
		{
			foreach (CssEvent e in events)
			{
				switch (e.Kind)
				{
					case CssEventKind.Sound:
						PlaySound(e.Id, e.Arg);
						break;
					case CssEventKind.MenuSound:
						PlayMenuSound(e.Id);
						break;
					case CssEventKind.ModeVoice:
						if (e.Id >= 0)
							PlaySound(e.Id, 0);
						break;
					case CssEventKind.KindChanged:
						Log($"P{e.Port + 1} is now {(PortKind)e.Id}; hands {HandsText()}");
						break;
					case CssEventKind.RulesChanged:
						Log("mode on the screen: " + TerrasmashModes.Name((TerrasmashMode)e.Id));
						break;
				}
			}
		}

		internal static void PlaySound(int id, int arg)
		{
			ICssSoundSink sink = CssMatchStart.Sound;
			if (sink != null)
			{
				try
				{
					sink.PlaySound(id, arg);
					return;
				}
				catch (Exception ex)
				{
					Log($"sound 0x{id:X} failed in the audio piece: {ex.Message}");
				}
			}
			if (LoggedSounds.Add(id))
				Log($"sound 0x{id:X}{(arg != 0 ? $" (arg 0x{arg:X})" : "")} requested: no Melee audio path is registered yet (CssMatchStart.Sound)");
		}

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
				catch (Exception ex)
				{
					Log($"menu sound {which} failed in the audio piece: {ex.Message}");
				}
			}
			// Stand-ins until the audio piece plays Melee's own (ids 0xAC..0xAF).
			SoundStyle style = which switch
			{
				0 => SoundID.MenuClose,
				1 => SoundID.MenuOpen,
				_ => SoundID.MenuTick,
			};
			SoundEngine.PlaySound(style);
		}

		// ---------------------------------------------------------------- start / back / close

		private static void OnBack()
		{
			_startPending = false;
			_backToMenu = true;
			Log("BACK: the screen closes (once the buttons are released) and the mode menu comes back, as Melee returns to its VS menu");
		}

		/// <summary>
		/// Start. TERRASMASH! (the whole world is the arena): everything is handed over now, the world still paused, and
		/// the countdown begins at the close. An original mode (STOCK, TIME, STAMINA): the plan waits for the stage select,
		/// which opens at the close and asks where the arena goes (docs/TERRASMASH_MODES.md); the hand-over and the
		/// countdown follow its confirm, and its Back reopens this screen.
		/// </summary>
		private static void OnStarted(CssSession s)
		{
			_music?.FadeOut(30);
			List<CssParticipant> plan = CssStart.Plan(s);
			TerrasmashMatchPlan matchPlan = CssStart.PlanOf(s);
			if (s.Rules == TerrasmashMode.BossRush)
			{
				// g16: the menu's choice; without one (the screen opened by itself in this mode), the player's remembered choice and rules.
				matchPlan.BossRush = _menuBossRush ?? global::MeleeTerraria.Common.BossRush.BossRushPlan.FromSelection(
					global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedSelection ?? global::MeleeTerraria.Common.BossRush.BossRushSystem.SelectionForWorld(),
					global::MeleeTerraria.Common.BossRush.BossRushSystem.Rules.SmashMusicWins, global::MeleeTerraria.Common.BossRush.BossRushSystem.Rules);
				matchPlan.Stocks = matchPlan.BossRush.Stock;   // v2: the run's own lives, never Terrasmash's / Melee's stocks
			}
			CssMatchStart.LastPlan = plan;
			CssMatchStart.LastMatchPlan = matchPlan;
			CssMatchStart.Rules = s.Rules;
			FighterPicked = true;
			Log($"START by P{s.StartedBy + 1}: {string.Join("; ", plan)}; mode {TerrasmashModes.Name(s.Rules)}");
			if (TerrasmashModes.Arena(s.Rules) == ArenaKind.MapAnchor)
			{
				_pendingAnchorPlan = matchPlan;
				_startPending = false;
				Log("the stage select opens when the screen closes: the arena anchor is picked on the map");
				return;
			}
			TerrasmashSystem.Begin(matchPlan);
			HandOver(matchPlan, plan);
			_startPending = true;
			AnchorFlowSystem.Commit("Terrasmash Start: the fighters change where the player stands");
		}

		private static TerrasmashMatchPlan _pendingAnchorPlan;

		/// <summary>The fighters go to the match setup (RequestStart) or, when no starter takes them, to the select panel's route; then one re-creation.</summary>
		private static void HandOver(TerrasmashMatchPlan matchPlan, List<CssParticipant> plan)
		{
			IMeleeMatchSetup setup = Host.Setup ?? MeleeMatchSetup.Current;
			bool taken = false;
			if (setup != null && !Host.SetupIsLocal)
			{
				for (int i = 0; i < 4; i++)
				{
					setup.SetPortKind(i, matchPlan.Kinds[i]);
					CssParticipant? who = plan.FirstOrDefault(x => x.Port == i) is { Roster: not null } x0 ? x0 : null;
					setup.SetFighter(i, who?.CharKind ?? -1, who?.Costume ?? 0);
					if (matchPlan.Kinds[i] == PortKind.Cpu)
						setup.SetCpuLevel(i, matchPlan.CpuLevels[i]);
				}
				taken = setup.RequestStart(out string why);
				if (!taken)
					Log("IMeleeMatchSetup.RequestStart: " + why + " -> the local fighter is created through the select panel's route");
			}

			if (!taken && plan.Count > 0)
			{
				// The local fighter: P1's, else the first human's (a CPU's only when CPU slots exist: the screen needs a human then).
				CssParticipant local = plan.FirstOrDefault(x => x.Port == 0 && x.Kind != PortKind.Cpu) is { Roster: not null } p0 ? p0
					: plan.FirstOrDefault(x => x.Kind != PortKind.Cpu) is { Roster: not null } h0 ? h0 : plan[0];
				CharacterSelectState.Select(MeleeRoster.ByName(local.Roster));
				var others = plan.Where(x => x.Port != local.Port).ToList();
				if (others.Count > 0)
				{
					// A CPU joins as a DUMMY of its fighter until the Melee AI exists (agent:cpu-dummy: the engine creates it from
					// TerrasmashSystem.Plan, Common/Engine/CpuDummies.cs); a second human (agent:fable-p2, local multiplayer) is created
					// by the same creation in its own engine slot and driven by its own controller (LocalPads). Either way the match
					// starts (play-test round: a CPU on the screen used to lock Start).
					var cpus = others.Where(x => x.Kind == PortKind.Cpu).ToList();
					var humans = others.Where(x => x.Kind != PortKind.Cpu).ToList();
					string Names(List<CssParticipant> l) => string.Join(", ", l.Select(x => $"P{x.Port + 1} {x.Roster}"));
					// The ports and the picked fighters stay in client.log. Terrasmash's HandOverNotice is empty, so that mode logs no dummy sentence.
					string cpuNotice = cpus.Count > 0 ? global::MeleeTerraria.Common.Engine.CpuDummies.HandOverNotice(Names(cpus), cpus.Count) : null;
					string humanNotice = humans.Count > 0
						? $"{Names(humans)} {(humans.Count == 1 ? "joins" : "join")} on {(humans.Count == 1 ? "its own controller" : "their own controllers")}."
						: null;
					Log((!string.IsNullOrEmpty(cpuNotice) ? cpuNotice + " " : "") +
					    (!string.IsNullOrEmpty(humanNotice) ? humanNotice + " " : "") +
					    (!string.IsNullOrEmpty(cpuNotice) ? "CPU dummies: " + Names(cpus) + " (no CPU AI yet: neutral pads); " : "") +
					    (humans.Count > 0 ? "local humans: " + string.Join(", ", humans.Select(x => $"P{x.Port + 1} {x.Roster} on controller {matchPlan.PadOf[x.Port]}")) : ""));
				}
			}

			CssMatchStart.RaiseRulesChosen(matchPlan.Mode);
			// Every Start is a new match: one re-creation, even with the same fighter (the damage-modes piece listens).
			if (CssMatchStart.HasRecreateHandler)
			{
				CssMatchStart.RaiseRecreate("match start");
				Log("fighter re-creation requested (CssMatchStart.FighterRecreateRequested)");
			}
			else
				Log("CssMatchStart.FighterRecreateRequested has no subscriber (Common/Modes/SelectScreenLink did not link): with the same " +
				    "fighter as before, the mode applies at the next creation (a fighter change, key G, a resync, or the next life)");
		}

		/// <summary>The stage select confirmed the arena (the anchor is placed, Final Destination built if asked): the match starts.</summary>
		private static void OnStageConfirmed(TerrasmashMatchPlan matchPlan)
		{
			CssMatchStart.LastMatchPlan = matchPlan;
			TerrasmashSystem.Begin(matchPlan);
			HandOver(matchPlan, CssMatchStart.LastPlan as List<CssParticipant> ?? new List<CssParticipant>(CssMatchStart.LastPlan));
			BeginCountdown();
			AnchorFlowSystem.Commit($"{TerrasmashModes.Name(matchPlan.Mode)} arena confirmed");
		}

		/// <summary>The stage select went back: the character select opens again with the same mode, doors and picks (its plan).</summary>
		private static void OnStageBack()
		{
			if (!Open("stage select back", CssMatchStart.LastMatchPlan))
				Log("the character select could not reopen after the stage select's Back");
		}

		/// <summary>Every button that closed the screen is up: the world resumes (the countdown, or the stage select, after a Start).</summary>
		private static void EndClose()
		{
			CssMatchStart.ScreenOpen = false;
			ReleasePads();
			if (_backToMenu)
			{
				_backToMenu = false;
				if (!OpenMenu("character screen back"))
					Log("the mode menu could not reopen after BACK: the world goes on with the fighter it had");
				return;
			}
			if (_pendingAnchorPlan != null)
			{
				TerrasmashMatchPlan plan = _pendingAnchorPlan;
				_pendingAnchorPlan = null;
				// R13: from key G's question the ring starts on the anchor tile under the feet, on the terrain (confirm at once).
				(int X, int Y)? start = AnchorFlowSystem.StageStart;
				if (!StageSelectSystem.Open(plan, OnStageConfirmed, OnStageBack, start, start.HasValue ? false : null))
				{
					Log("the stage select could not open: the match starts on the terrain where the player stands");
					var p = Main.LocalPlayer;
					if (p != null)
						MeleeModes.PlaceAnchor(new Vector2(p.position.X + p.width * 0.5f, p.position.Y + p.height));
					OnStageConfirmed(plan);
				}
				return;
			}
			if (!_startPending)
				return;
			_startPending = false;
			BeginCountdown();
		}

		/// <summary>Melee's "Ready" / "GO!" (once, at the match start: never at a TERRASMASH! respawn), input locked until GO.</summary>
		private static void BeginCountdown()
		{
			if (CssConfig.Get?.MatchStartCountdown != false)
			{
				Countdown.Start();
				global::MeleeTerraria.Common.Engine.EngineDriver.Session?.DisarmStartLock();
				CssMatchStart.HudVisible = false;
				CssMatchStart.InputLocked = true;
				CssMatchStart.ReadyStepsLeft = Countdown.ReadyFrames + 1;   // the first Step (this tick or the next) sets it right
			}
			else
				TerrasmashSystem.StartClock();
		}

		/// <summary>
		/// br-rounds-results (Boss Rush): Melee's "Ready" is on (the fighters are locked, the HUD hidden); false from "GO!" on and when no
		/// countdown runs. The encounter director holds the next boss back while it is true.
		/// </summary>
		internal static bool ReadyRunning => Countdown.Phase == CountdownPhase.Ready;

		/// <summary>
		/// br-rounds-results (Boss Rush): the match start's "Ready" / "GO!" again, between two bosses, exactly as <see cref="BeginCountdown"/>
		/// starts it (same sign, voices, locked input, hidden HUD; the engine's start lock is armed by the carried re-creation that
		/// follows). False, and nothing started, when the countdown is off (Css > Match Start Countdown) or a Melee screen is up.
		/// </summary>
		internal static bool BeginRoundCountdown()
		{
			if (Main.dedServ || Main.gameMenu || IsOpen || CssConfig.Get?.MatchStartCountdown == false)
				return false;
			BeginCountdown();
			Log("round countdown: Ready / GO! again between two bosses");
			return true;
		}

		/// <summary>
		/// br-rounds-results round 2 (review finding A): the countdown stops where it is and leaves the match-start state clean (input
		/// not locked, no start-lock frames left, the HUD visible). The Boss Rush calls it when a run ends (a run lost or won in READY / GO!
		/// must not draw the countdown over the results), when a round is skipped, and the results call it again on the way out. True when
		/// a countdown was running. Idempotent.
		/// </summary>
		internal static bool StopRoundCountdown()
		{
			bool was = Countdown.Running;
			Countdown.Stop();
			CssMatchStart.ReadyStepsLeft = 0;
			CssMatchStart.InputLocked = false;
			CssMatchStart.HudVisible = true;
			return was;
		}

		// ---------------------------------------------------------------- the countdown, on world ticks

		public override void PreUpdatePlayers()
		{
			if (!Countdown.Running || Main.dedServ)
				return;
			CountdownCue cue = Countdown.Step();
			// docs/ENGINE_READY_INPUT.md: Ready's steps left until GO (this tick's included); with the engine's own start lock
			// armed the real pads go through (Melee keeps the last pad seen while the input is off), else neutral pads.
			CssMatchStart.ReadyStepsLeft = Countdown.Phase == CountdownPhase.Ready ? Math.Max(1, Countdown.ReadyFrames - Countdown.PhaseFrame) : 0;
			CssMatchStart.InputLocked = Countdown.InputLocked && !global::MeleeTerraria.Common.Engine.EngineDriver.StartLockArmed;
			if ((cue & CountdownCue.StartVoice) != 0)
				PlaySound(CssCountdown.StartVoice, 0);
			if ((cue & CountdownCue.InputOn) != 0)
			{
				Log($"GO: input on at frame {Countdown.Total}");
				TerrasmashSystem.StartClock();
			}
			if ((cue & CountdownCue.GoVoice) != 0)
				PlaySound(CssCountdown.GoVoice, 0);
			if ((cue & CountdownCue.HudOn) != 0)
			{
				CssMatchStart.HudVisible = true;
				Log($"HUD on at frame {Countdown.Total}");
			}
		}

		// ---------------------------------------------------------------- drawing

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			if (Main.dedServ)
				return;
			if (_menu != null)
			{
				foreach (GameInterfaceLayer layer in layers)
					layer.Active = false;
				layers.Add(new LegacyGameInterfaceLayer("MeleeTerraria: Melee Mode Menu", DrawMenu, InterfaceScaleType.None));
				return;
			}
			if (Host.IsOpen && Host.Session != null)
			{
				foreach (GameInterfaceLayer layer in layers)
					layer.Active = false;
				layers.Add(new LegacyGameInterfaceLayer("MeleeTerraria: Melee Select Screen", DrawScreen, InterfaceScaleType.None));
				return;
			}
			if (Countdown.Running)
			{
				int index = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
				var layer = new LegacyGameInterfaceLayer("MeleeTerraria: Match Start", DrawCountdown, InterfaceScaleType.None);
				if (index >= 0)
					layers.Insert(index, layer);
				else
					layers.Add(layer);
			}
		}

		private static CssSpriteBatchCanvas Canvas()
		{
			BeginAssets();
			return _canvas ??= new CssSpriteBatchCanvas(Main.spriteBatch, Main.graphics.GraphicsDevice, _assets, new CssTerrariaFont());
		}

		private static bool DrawScreen()
		{
			CssSession s = Host.Session;
			if (s == null)
				return true;
			try
			{
				PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
				ButtonMap map = ButtonMapNow();
				CssPainter.Draw(Canvas(), s, View(Host.Setup, global::MeleeTerraria.Common.Camera.ViewportMath.ForcesWidescreen(s.Rules)), pp.BackBufferWidth, pp.BackBufferHeight, MenuButtonHints.CharacterSelect(map), map);
			}
			catch (Exception e)
			{
				Log("drawing failed: " + e);
				_canvas?.Unclip();
			}
			return true;
		}

		private static bool DrawCountdown()
		{
			try
			{
				CssCountdownPainter.Draw(Canvas(), Countdown, View(Host.Setup ?? MeleeMatchSetup.Current, null));
			}
			catch (Exception e)
			{
				Log("countdown drawing failed: " + e.Message);
			}
			return true;
		}

		// ---------------------------------------------------------------- detours (only while the screen is up)

		private static bool PauseWhileOpen(On_Main.orig_CanPauseGame orig)
			=> orig() || (IsOpen && Main.netMode == NetmodeID.SinglePlayer);

		/// <summary>No chat while the screen is up or closing (the Enter that started stays held: verification M1).</summary>
		private static void NoChatWhileOpen(On_Main.orig_DoUpdate_Enter_ToggleChat orig)
		{
			if (!IsOpen)
			{
				orig();
				return;
			}
			Main.chatRelease = false;
		}

		/// <summary>
		/// Terraria's inventory key while the screen is up: from the keyboard (Escape) it is BACK; from a controller (its
		/// Y / B when Terraria reads controllers) it is swallowed, the screen reads that controller itself. While the
		/// screen is closing it is swallowed too.
		/// </summary>
		private static void EscapeIsBack(On_Player.orig_ToggleInv orig, Player self)
		{
			if (_menu != null)
			{
				// The mode menu: Escape is B (one level back; at the VS. Mode list it does nothing).
				if (!_menuClosing && !FromGamepad("Inventory"))
					MenuBackOut();
				return;
			}
			if (!Host.IsOpen || Host.Session == null)
			{
				orig(self);
				return;
			}
			if (Host.Closing || FromGamepad("Inventory"))
				return;
			if (Host.Escape())
			{
				HandleEvents(Host.Events);
				OnBack();
			}
		}

		private static bool FromGamepad(string trigger)
		{
			try
			{
				TriggersSet t = PlayerInput.Triggers.Current;
				if (t?.LatestInputMode == null || !t.LatestInputMode.TryGetValue(trigger, out InputMode mode))
					return false;
				return mode == InputMode.XBoxGamepad || mode == InputMode.XBoxGamepadUI;
			}
			catch (Exception)
			{
				return false;
			}
		}

		private static void SilenceWhileOpen(On_Main.orig_UpdateAudio_DecideOnNewMusic orig, Main self)
		{
			orig(self);
			if (IsOpen)
				Main.newMusic = 0;
		}

		private static void SilenceWhileOpenTow(On_Main.orig_UpdateAudio_DecideOnTOWMusic orig, Main self)
		{
			orig(self);
			if (IsOpen)
				Main.newMusic = 0;
		}

		// ---------------------------------------------------------------- the mode menu (CssMenu.cs)

		/// <summary>The setup the menu holds the controllers through (the published one, or a private one with the same defaults).</summary>
		private static IMeleeMatchSetup SetupForMenu()
		{
			IMeleeMatchSetup setup = MeleeMatchSetup.Current;
			if (setup != null)
				return setup;
			PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
			MeleeGamepads.Poll(CssHost.PollKeyBase + 4);
			return new MeleeMatchSetup(pp.BackBufferWidth, pp.BackBufferHeight, false, MeleeGamepads.ConnectedMask,
			                           () => ModContent.GetInstance<EngineConfig>()?.GetButtonMap() ?? ButtonMap.Default);
		}

		/// <summary>Opens Melee's mode menu (VS. Mode's list with TERRASMASH first). False when it cannot.</summary>
		public static bool OpenMenu(string reason)
		{
			if (Main.dedServ || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer || Host.IsOpen || _menu != null)
				return false;
			Player player = Main.LocalPlayer;
			if (player == null || !player.active)
				return false;
			_queued = false;
			_startPending = false;
			Countdown.Stop();
			CssMatchStart.ReadyStepsLeft = 0;
			CssMatchStart.InputLocked = false;
			CssMatchStart.HudVisible = true;
			if (Main.drawingPlayerChat)
				Main.drawingPlayerChat = false;
			_menuSetup = SetupForMenu();
			try { _menuSetup.HoldControllers(); _holdingPads = true; }
			catch (Exception e) { Log("could not hold the controllers for the menu: " + e.Message); }
			// g16 / v2: the Boss Rush screen reopens with the player's last choice and rules (the first time: every boss, this world's
			// evil one only), the sections of the mods with bosses (none without them) and their localized warning.
			_menu = new ModeMenuSession(Rules, MenuTopCursor, FightMusicSystem.MenuFromConfig(), new global::MeleeTerraria.Common.BossRush.BossRushMenu(
				global::MeleeTerraria.Common.BossRush.BossRushRoster.Default,
				global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedSelection ?? global::MeleeTerraria.Common.BossRush.BossRushSystem.SelectionForWorld(),
				global::MeleeTerraria.Common.BossRush.BossRushSystem.Rules.Clone(),
				global::MeleeTerraria.Common.BossRush.BossRushSystem.ModdedSections(),
				global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedModIds,
				global::MeleeTerraria.Common.BossRush.BossRushSystem.ModsWarning,
				global::MeleeTerraria.Common.BossRush.BossRushSystem.BossChecklistTip,   // v2.3: null when Boss Checklist is loaded
				FightMusicSystem.SmashSongsOnDisc()));   // hotfix-bossrush (item 4): Boss Rush Rules > Songs lists the disc's songs
			_menu.RequireModeChoice = AnchorFlowSystem.Flow.Origin == AnchorFlowOrigin.StartMenu;
			_menuClosing = false;
			_menuClosingFrames = 0;
			_menuPicked = null;
			_menuMouseKnown = false;
			_menuWheelKnown = false;
			CssMatchStart.ScreenOpen = true;
			BeginAssets();
			CompleteAssets();
			StartMusic(force: false);
			Log($"mode menu opened ({reason}): rules {(Rules.StockMode ? "stock" : "time")} {Rules.Stocks} stocks {Rules.TimeLimitMinutes} min; cursor {MenuTopCursor}");
			return true;
		}

		/// <summary>The menu's input of this frame: the keyboard, the mouse and every connected controller (any pad drives Melee's menus).</summary>
		private static MenuInput ReadMenuInput()
		{
			CssRawInput raw = ReadRaw();
			var input = new MenuInput { Focus = raw.Focus };
			int wheelNow = raw.MouseWheel, wheelWas = _menuWheel;
			bool wheelKnown = _menuWheelKnown;
			_menuWheel = wheelNow;
			_menuWheelKnown = true;
			if (!raw.Focus)
				return input;
			if (wheelKnown)
				input.Wheel = (wheelNow - wheelWas) / 120;
			input.KeyActive = raw.Up || raw.Down || raw.Left || raw.Right || raw.KeyConfirm || raw.KeyEnter || raw.KeyCancel || raw.KeyColorPrev || raw.KeyColorNext;
			// br-music-font: the Boss Rush screen's tabs: Q / E, the keyboard's way to the shoulder buttons (the select screen's costume keys)
			input.TabPrev = raw.KeyColorPrev;
			input.TabNext = raw.KeyColorNext;
			input.Up = raw.Up;
			input.Down = raw.Down;
			input.Left = raw.Left;
			input.Right = raw.Right;
			input.Confirm = raw.KeyConfirm || raw.KeyEnter;
			input.Cancel = raw.KeyCancel;
			input.Click = raw.MouseLeft;
			if (_menuMouseKnown && (raw.MouseX != _menuMouseX || raw.MouseY != _menuMouseY) || raw.MouseLeft)
			{
				var mv = new MenuView(ModeMenuView(_menuSetup));
				var (px, py) = mv.FromScreen(raw.MouseX, raw.MouseY);
				input.PointerMoved = _menuMouseKnown && (raw.MouseX != _menuMouseX || raw.MouseY != _menuMouseY);
				input.PointerX = px;
				input.PointerY = py;
			}
			_menuMouseX = raw.MouseX;
			_menuMouseY = raw.MouseY;
			_menuMouseKnown = true;
			_menuPollFlip ^= 1;
			MeleeGamepads.Poll(CssHost.PollKeyBase + 6 + _menuPollFlip);
			ButtonMap map = ButtonMapNow();
			for (int k = 0; k < MeleeGamepads.MaxPads; k++)
			{
				if (!MeleeGamepads.IsConnected(k))
					continue;
				MeleePad pad = GamepadMapping.ToMeleePad(MeleeGamepads.Get(k), map);
				input.Up |= pad.StickY > 40 || (pad.Buttons & PadButton.DPadUp) != 0;
				input.Down |= pad.StickY < -40 || (pad.Buttons & PadButton.DPadDown) != 0;
				input.Left |= pad.StickX < -40 || (pad.Buttons & PadButton.DPadLeft) != 0;
				input.Right |= pad.StickX > 40 || (pad.Buttons & PadButton.DPadRight) != 0;
				input.Confirm |= (pad.Buttons & (PadButton.A | PadButton.Start)) != 0;
				input.Cancel |= (pad.Buttons & PadButton.B) != 0;
				// br-music-font: LB / RB as the controller itself reports them (not through the player's Melee button map): the boss tabs
				GamepadSample sample = MeleeGamepads.Get(k);
				input.TabPrev |= sample.Held(GamepadButtons.LeftShoulder);
				input.TabNext |= sample.Held(GamepadButtons.RightShoulder);
				input.PadActive |= pad.StickX < -40 || pad.StickX > 40 || pad.StickY < -40 || pad.StickY > 40 || pad.Buttons != 0
				                   || sample.Held(GamepadButtons.LeftShoulder) || sample.Held(GamepadButtons.RightShoulder);
			}
			return input;
		}

		private static void StepMenu()
		{
			MenuInput input = ReadMenuInput();
			if (Main.drawingPlayerChat)
				Main.drawingPlayerChat = false;
			if (_menuClosing)
			{
				if (!input.Focus || !MeleeGamepads.LastPollFocused)
					return;
				_menuClosingFrames++;
				// Only once released, with focus, however long it takes (review g9 R1 finding 3: no time limit hands a held
				// button to the fighter or to the next screen).
				if (!(input.Confirm || input.Cancel || input.Click))
					EndMenu();
				return;
			}
			_menu.BossRush.Buttons = ButtonMapNow();
			_menu.Step(input);
			foreach (int snd in _menu.Sounds)
				PlayMenuSound(snd);
			if (_menu.Finished)
				BeginMenuClose();
		}

		/// <summary>Escape in the menu: one level back (at the VS. Mode list it does nothing).</summary>
		private static void MenuBackOut()
		{
			_menu.BackOut();
			foreach (int snd in _menu.Sounds)
				PlayMenuSound(snd);
			if (_menu.Finished)
				BeginMenuClose();
		}

		private static void BeginMenuClose()
		{
			_menuPicked = _menu.Picked;
			MenuTopCursor = _menu.TopCursor;
			if (_menuPicked == TerrasmashMode.BossRush)
			{
				// g16 / v2: the choice and the rules go with the Start (the plan) and stay the player's (CssPlayer saves them).
				_menuBossRush = _menu.BossRush.Plan();
				global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedSelection = (bool[])_menu.BossRush.Selected.Clone();
				global::MeleeTerraria.Common.BossRush.BossRushSystem.Rules = _menu.BossRush.Rules.Clone();
				global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedModIds.Clear();
				foreach (var st in _menu.BossRush.SelectedModded())
					global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedModIds.Add(st.Id);
				Log("boss rush picked: " + _menuBossRush);
			}
			FightMusicSystem.SaveChoice(_menu.Music.Choice);   // U16: Custom Rules' music choice (CssConfig)
			_menuClosing = true;
			_menuClosingFrames = 0;
			Log(_menuPicked.HasValue
				? $"mode menu: {TerrasmashModes.Name(_menuPicked.Value)} picked; the character screen opens once the buttons are released"
				: "mode menu: back out; the world goes on");
		}

		/// <summary>Every button that closed the menu is up: the character screen opens in the picked mode, or the world resumes.</summary>
		private static void EndMenu()
		{
			TerrasmashMode? picked = _menuPicked;
			_menu = null;
			_menuClosing = false;
			_menuPicked = null;
			ReleasePads();
			_menuSetup = null;
			if (picked.HasValue)
			{
				if (!Open("mode menu", null, picked.Value))
				{
					CssMatchStart.ScreenOpen = false;
					Log("the character screen could not open after the mode menu");
				}
				return;
			}
			CssMatchStart.ScreenOpen = false;
			_music?.FadeOut(30);
		}

		// The player's rules reach the match through the plan (CssStart.PlanOf: Stocks, TimeLimitSeconds by mode); the live
		// ModesConfig gets them only while that match is on (TerrasmashSystem.Begin / EndMatch). Verification B.6: they used to
		// be written into it at every menu close and screen opening, and a Mod Config save could keep them.

		private static bool DrawMenu()
		{
			ModeMenuSession m = _menu;
			if (m == null)
				return true;
			try
			{
				PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
				_bossSprites ??= new global::MeleeTerraria.Common.BossRush.BossSpriteCanvas(Main.spriteBatch);
				ButtonMap map = ButtonMapNow();
				m.BossRush.Buttons = map;
				ModeMenuPainter.Draw(Canvas(), m, ModeMenuView(_menuSetup), pp.BackBufferWidth, pp.BackBufferHeight, MenuButtonHints.ModeMenu(map), _bossSprites);
			}
			catch (Exception e)
			{
				Log("menu drawing failed: " + e);
				_canvas?.Unclip();
			}
			return true;
		}
	}

	/// <summary>
	/// Queues the menus when the local player enters a world, and keeps the player's Custom Rules (Melee keeps them in
	/// its save): the rule type, the stock count, the time limit and the mode menu's cursor.
	/// </summary>
	public class CssPlayer : ModPlayer
	{
		private bool _hasRules, _picked;
		private bool _stockMode = true, _friendlyFire;
		private int _stocks = 4, _timeMinutes = 2, _cursor;
		// Boss Rush v2: its own Custom Rules and choice (lives, lives regained per boss, music, Terraria's bosses in or out, the bosses).
		private bool _hasBossRush, _bossRushMusic, _bossRushVanilla = true;
		private int _bossRushStock = global::MeleeTerraria.Common.BossRush.BossRushRules.DefaultStock, _bossRushRegain = global::MeleeTerraria.Common.BossRush.BossRushRules.DefaultRegain;
		private int _bossRushMode = (int)global::MeleeTerraria.Common.BossRush.BossRushRules.DefaultMode;   // v2.1: 0 Stock, 1 Stamina
		// hotfix-bossrush (items 3 and 4): Boss Rush Rules > Songs (Random, or the chosen songs); a save without them keeps the default, Final Destination only.
		private bool _hasBossRushSongs, _bossRushSongRandom;
		private string _bossRushSongs = SmashFightSongs.FinalDestination;
		/// <summary>The Boss Rush save's layout (BossRushRules.SaveVersion): 1 = v2 (Regain 0..Lives), 2 = v2.1 (Regain All or 0..Lives, Mode).</summary>
		private const int BossRushSaveVersion = global::MeleeTerraria.Common.BossRush.BossRushRules.SaveVersion;
		private string _bossRushBosses = "";

		/// <summary>The Player object that entered the world (the only one whose save takes the screen's state: CssRulesSave).</summary>
		private static Player _worldPlayer;

		internal static void ForgetWorldPlayer() => _worldPlayer = null;

		public override void OnEnterWorld()
		{
			if (Player.whoAmI != Main.myPlayer)
				return;
			_worldPlayer = Player;
			var mc = ModContent.GetInstance<ModesConfig>();
			CssSystem.Rules = _hasRules
				? new MeleeRules { StockMode = _stockMode, Stocks = Math.Clamp(_stocks, 1, 99), TimeLimitMinutes = Math.Clamp(_timeMinutes, 0, 99), FriendlyFire = _friendlyFire }
				: MeleeRules.Defaults(mc?.Stocks ?? 4);
			CssSystem.MenuTopCursor = Math.Clamp(_cursor, 0, ModeMenuSession.TopCount - 1);
			CssSystem.FighterPicked = _picked;
			// Boss Rush v2: the player's own rules and choice (the defaults, and this world's evil boss, without a save).
			var br = global::MeleeTerraria.Common.BossRush.BossRushSystem.Rules;
			global::MeleeTerraria.Common.BossRush.BossRushSystem.Rules = _hasBossRush
				? global::MeleeTerraria.Common.BossRush.BossRushRules.FromSaved(_bossRushStock, _bossRushRegain, _bossRushMusic, _bossRushVanilla, _bossRushMode)
					.WithSavedSongs(_hasBossRushSongs, _bossRushSongRandom, _bossRushSongs)
				: global::MeleeTerraria.Common.BossRush.BossRushRules.Defaults();
			global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedSelection = null;
			global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedModIds.Clear();
			if (_hasBossRush)
			{
				var roster = global::MeleeTerraria.Common.BossRush.BossRushRoster.Default;
				var ids = new HashSet<string>((_bossRushBosses ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries));
				var sel = new bool[roster.Count];
				for (int i = 0; i < sel.Length; i++) sel[i] = ids.Contains(roster[i].Id);
				global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedSelection = sel;
				foreach (string id in ids)
					if (id.StartsWith(global::MeleeTerraria.Common.BossRush.ModdedBossCatalog.IdPrefix, StringComparison.Ordinal))
						global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedModIds.Add(id);
			}
			CssSystem.QueueAtWorldEntry();
		}

		public override void SaveData(TagCompound tag)
		{
			// Only the character in the world (its autosaves and the save on quitting) takes the screen's state; a character
			// created in the menu after a match is saved with its own (none): verification B.7.
			if (CssRulesSave.CopiesScreen(Player.whoAmI == Main.myPlayer, Player, _worldPlayer) && CssSystem.Rules != null)
			{
				_hasRules = true;
				_stockMode = CssSystem.Rules.StockMode;
				_stocks = CssSystem.Rules.Stocks;
				_timeMinutes = CssSystem.Rules.TimeLimitMinutes;
				_friendlyFire = CssSystem.Rules.FriendlyFire;
				_cursor = CssSystem.MenuTopCursor;
				_picked = CssSystem.FighterPicked;
				// Boss Rush v2: the rules and the choice of the screen, like Custom Rules (only once the screen was visited: RememberedSelection).
				var br = global::MeleeTerraria.Common.BossRush.BossRushSystem.Rules;
				var sel = global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedSelection;
				if (br != null && sel != null)
				{
					_hasBossRush = true;
					_bossRushStock = br.Stock;
					_bossRushRegain = br.Regain;
					_bossRushMusic = br.SmashMusicWins;
					_bossRushVanilla = br.IncludeVanilla;
					_bossRushMode = (int)br.Mode;
					if (br.Songs != null)
					{
						_hasBossRushSongs = true;
						_bossRushSongRandom = br.Songs.Random;
						_bossRushSongs = br.Songs.FilesField;
					}
					var ids = new List<string>();
					var roster = global::MeleeTerraria.Common.BossRush.BossRushRoster.Default;
					for (int i = 0; i < roster.Count && i < sel.Length; i++) if (sel[i]) ids.Add(roster[i].Id);
					ids.AddRange(global::MeleeTerraria.Common.BossRush.BossRushSystem.RememberedModIds);
					_bossRushBosses = string.Join(",", ids);
				}
			}
			tag["cssPicked"] = _picked;
			if (_hasBossRush)
			{
				tag["cssBossRushVersion"] = BossRushSaveVersion;
				tag["cssBossRushStock"] = _bossRushStock;
				tag["cssBossRushRegain"] = _bossRushRegain;
				tag["cssBossRushMusic"] = _bossRushMusic;
				tag["cssBossRushVanilla"] = _bossRushVanilla;
				tag["cssBossRushMode"] = _bossRushMode;
				tag["cssBossRushBosses"] = _bossRushBosses ?? "";
				if (_hasBossRushSongs)
				{
					tag["cssBossRushSongRandom"] = _bossRushSongRandom;
					tag["cssBossRushSongs"] = _bossRushSongs ?? SmashFightSongs.FinalDestination;
				}
			}
			if (!_hasRules)
				return;
			tag["cssRulesStock"] = _stockMode;
			tag["cssFriendlyFire"] = _friendlyFire;
			tag["cssStocks"] = _stocks;
			tag["cssTimeMinutes"] = _timeMinutes;
			tag["cssMenuCursor"] = _cursor;
		}

		public override void LoadData(TagCompound tag)
		{
			_picked = tag.ContainsKey("cssPicked") && tag.GetBool("cssPicked");
			_hasBossRush = tag.ContainsKey("cssBossRushStock");
			if (_hasBossRush)
			{
				// v2.1 (save version 2): Regain can be All (-1) and is the default. A save of the v2 builds (no version) keeps every other
				// choice and gets the new default Regain All (its Regain 1 was that build's default, never a choice the screen offered).
				int version = tag.ContainsKey("cssBossRushVersion") ? tag.GetInt("cssBossRushVersion") : 1;
				_bossRushStock = tag.GetInt("cssBossRushStock");
				_bossRushRegain = global::MeleeTerraria.Common.BossRush.BossRushRules.SavedRegain(version, tag.ContainsKey("cssBossRushRegain"),
					tag.ContainsKey("cssBossRushRegain") ? tag.GetInt("cssBossRushRegain") : 0);
				_bossRushMusic = tag.ContainsKey("cssBossRushMusic") && tag.GetBool("cssBossRushMusic");
				_bossRushVanilla = !tag.ContainsKey("cssBossRushVanilla") || tag.GetBool("cssBossRushVanilla");
				_bossRushMode = tag.ContainsKey("cssBossRushMode") ? tag.GetInt("cssBossRushMode") : (int)global::MeleeTerraria.Common.BossRush.BossRushRules.DefaultMode;
				_bossRushBosses = tag.ContainsKey("cssBossRushBosses") ? tag.GetString("cssBossRushBosses") : "";
				// hotfix-bossrush (items 3 and 4): new keys; an older save has none and keeps the default (Final Destination only)
				_hasBossRushSongs = tag.ContainsKey("cssBossRushSongs");
				_bossRushSongRandom = _hasBossRushSongs && tag.ContainsKey("cssBossRushSongRandom") && tag.GetBool("cssBossRushSongRandom");
				_bossRushSongs = _hasBossRushSongs ? tag.GetString("cssBossRushSongs") : SmashFightSongs.FinalDestination;
			}
			_hasRules = tag.ContainsKey("cssStocks");
			if (!_hasRules)
				return;
			_stockMode = tag.GetBool("cssRulesStock");
			_friendlyFire = tag.ContainsKey("cssFriendlyFire") && tag.GetBool("cssFriendlyFire");
			_stocks = tag.GetInt("cssStocks");
			_timeMinutes = tag.GetInt("cssTimeMinutes");
			_cursor = tag.GetInt("cssMenuCursor");
		}
	}

	/// <summary>/meleecss: opens Melee's select screen again (single player, in a world). "/meleecss reload" re-reads the converted pictures.</summary>
	public class CssCommand : ModCommand
	{
		public override CommandType Type => CommandType.Chat;
		public override string Command => "meleecss";
		public override string Usage => "/meleecss [reload]";
		public override string Description => "Opens Melee's mode menu and character select screen (reload: re-read the converted pictures)";

		public override void Action(CommandCaller caller, string input, string[] args)
		{
			if (args.Length > 0 && string.Equals(args[0], "reload", StringComparison.OrdinalIgnoreCase))
			{
				CssSystem.ReloadAssets();
				caller.Reply("Melee select screen pictures reloaded.", Color.LightGreen);
				return;
			}
			if (!CssSystem.OpenMenu("/meleecss"))
				caller.Reply("The Melee menus open only in single player, in a world.", Color.Orange);
		}
	}
}
