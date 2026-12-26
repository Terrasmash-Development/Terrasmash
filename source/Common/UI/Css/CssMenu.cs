// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Text.Json;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Terrasmash;
using BR = MeleeTerraria.Common.BossRush;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// The rules Melee keeps in its save and edits in Custom Rules (mnmainrule.c): the rule type (gm rules mode 0 time /
	/// 1 stock), the stock count and the time limit. The mode menu edits them, the player's save keeps them, the select
	/// screen's marquee names them and the match plays them. Melee's own ranges: stocks 1..99, time 1..99 minutes or no
	/// limit; Melee's defaults are Time, 2 minutes, 3 stocks (gmMainLib_DefaultGameRules); MOD: this one starts on Stock with
	/// ModesConfig's 4 stocks (<see cref="Defaults"/>).
	/// </summary>
	public sealed class MeleeRules
	{
		/// <summary>True = Stock (Melee's rules mode 1), false = Time (mode 0).</summary>
		public bool StockMode = true;

		public int Stocks = 4;

		public bool FriendlyFire;

		/// <summary>Minutes, 0 = no time limit (the marquee then says "An endless KO fest!").</summary>
		public int TimeLimitMinutes = 2;

		public int TimeLimitSeconds => TimeLimitMinutes * 60;

		/// <summary>The select screen mode "Melee" plays with these rules.</summary>
		public TerrasmashMode MeleeMode => StockMode ? TerrasmashMode.Stock : TerrasmashMode.Time;

		public MeleeRules Clone() => new() { StockMode = StockMode, Stocks = Stocks, TimeLimitMinutes = TimeLimitMinutes, FriendlyFire = FriendlyFire };

		/// <summary>
		/// The rules of a character with none saved: Stock with ModesConfig's stocks (the mod's default rule type), and Melee's
		/// own time limit of 2 minutes (gmMainLib_DefaultGameRules: time_limit 2). ModesConfig.TimeLimitSeconds is the arena
		/// key's Smash timer (0 = none), not TIME's limit: reading it here made every new character's TIME endless (B.5).
		/// </summary>
		public static MeleeRules Defaults(int configStocks)
			=> new() { StockMode = true, Stocks = Math.Clamp(configStocks, 1, 99), TimeLimitMinutes = TerrasmashModes.DefaultTimeLimitSeconds / 60 };
	}

	/// <summary>
	/// Which saves carry the screen's state (CssSystem's statics: the rules, the menu cursor, "a fighter was picked"): only the
	/// save of the Player object that entered the world. Verification B.7, with the IL: creating a character runs
	/// UICharacterCreation.FinishCreatingCharacter -> PlayerFileData.CreateAndSave(the NEW player) -> Player.SavePlayer ->
	/// InternalSavePlayerFile(playerFile.Player, no clone) -> PlayerIO.SaveData -> ModPlayer.SaveData, with whoAmI 0 ==
	/// Main.myPlayer in the menu, so "whoAmI == myPlayer" leaked the last match's state into every new character. "!gameMenu"
	/// is no fix: WorldGen.SaveAndQuitCallBack sets Main.gameMenu = true (IL_0046) BEFORE Player.SavePlayer (IL_007F), the save
	/// that matters. The player in the world IS the saved object (PlayerFileData.SetAsActive: Main.player[myPlayer] =
	/// data.Player), so identity tells them apart. Terraria-free (the fire tests run it).
	/// </summary>
	public static class CssRulesSave
	{
		/// <param name="localPlayer">The saved player is this client's (whoAmI == Main.myPlayer).</param>
		/// <param name="savedPlayer">The Player object being saved.</param>
		/// <param name="worldPlayer">The Player object that entered the world last (CssPlayer.OnEnterWorld), or null.</param>
		public static bool CopiesScreen(bool localPlayer, object savedPlayer, object worldPlayer)
			=> localPlayer && worldPlayer != null && ReferenceEquals(savedPlayer, worldPlayer);
	}

	/// <summary>The menus before the character screen, as Melee lays them out: VS. Mode's list, Special Melee's and Custom Rules.</summary>
	public enum MenuScreen
	{
		/// <summary>TERRASMASH / Melee / Special Melee / Custom Rules / Controllers.</summary>
		Top,
		/// <summary>Stamina Mode, Boss Rush (g16).</summary>
		Special,
		/// <summary>Mode (Stock / Time), Stock, Time Limit; then (U16) Fight Music, Smash Song, Terraria Song.</summary>
		Rules,
		/// <summary>Special Melee > Boss Rush: which bosses to fight (Common/BossRush/BossRushMenu.cs, g16).</summary>
		BossRush,
		/// <summary>U16: one catalog's songs (Smash or Terraria), a scrolled list opened from Custom Rules' song rows.</summary>
		SongList,
	}

	/// <summary>One frame of the mode menu's input (any controller, the keyboard, the mouse): held buttons; the session makes the edges.</summary>
	public struct MenuInput
	{
		public bool Focus;
		public bool Up, Down, Left, Right, Confirm, Cancel;
		/// <summary>The mouse moved: the pointer is at (PointerX, PointerY) in menu units.</summary>
		public bool PointerMoved;
		public float PointerX, PointerY;
		/// <summary>The mouse's left button is down (a click on a bar confirms it).</summary>
		public bool Click;
		/// <summary>br-music-font (Boss Rush screen): the wheel's notches this frame (+ = up); LB / Q (previous boss tab) and RB / E (next) held.</summary>
		public int Wheel;
		public bool TabPrev, TabNext;
		/// <summary>br-music-font: this frame's keys came from a controller / from the keyboard (the tab hint names the device the player uses).</summary>
		public bool PadActive, KeyActive;

		/// <summary>
		/// One controller's buttons, read through <paramref name="map"/> (menu-ab: the MENU map of that controller, <see cref="MenuButtonMaps.ForMenus"/>, so accept is its
		/// printed A and back its printed B, whatever the fight's layout is). A and Start confirm, B cancels, the D-pad and the left stick move, LB / RB are the tabs.
		/// Added to what the keyboard gave (a pad never takes a press away).
		/// </summary>
		public void AddPad(in GamepadSample sample, in ButtonMap map)
		{
			MeleePad pad = GamepadMapping.ToMeleePad(sample, map);
			Up |= pad.StickY > 40 || (pad.Buttons & PadButton.DPadUp) != 0;
			Down |= pad.StickY < -40 || (pad.Buttons & PadButton.DPadDown) != 0;
			Left |= pad.StickX < -40 || (pad.Buttons & PadButton.DPadLeft) != 0;
			Right |= pad.StickX > 40 || (pad.Buttons & PadButton.DPadRight) != 0;
			Confirm |= (pad.Buttons & (PadButton.A | PadButton.Start)) != 0;
			Cancel |= (pad.Buttons & PadButton.B) != 0;
			// br-music-font: LB / RB as the controller itself reports them (not through the player's Melee button map): the boss tabs
			TabPrev |= sample.Held(GamepadButtons.LeftShoulder);
			TabNext |= sample.Held(GamepadButtons.RightShoulder);
			PadActive |= pad.StickX < -40 || pad.StickX > 40 || pad.StickY < -40 || pad.StickY > 40 || pad.Buttons != 0
			             || sample.Held(GamepadButtons.LeftShoulder) || sample.Held(GamepadButtons.RightShoulder);
		}
	}

	/// <summary>
	/// Melee's VS. Mode menus before the character screen, as a pure state machine (Terraria-free): a column of option
	/// bars, one highlighted; the stick or the arrows move the highlight (with Melee's hold-to-repeat), A / Enter / a
	/// click picks it, B / Escape goes back one level (at the VS. Mode list it does nothing). TERRASMASH comes first and is the
	/// default; "Melee" is Melee's VS mode with the rules of Custom Rules (Stock or Time with its number); "Special
	/// Melee" opens the list of special modes (Stamina Mode: 1 stock and 150 HP, forced like gmstamina.c); "Custom Rules"
	/// edits the rule type and its numbers with left / right. The picked mode and the rules go to the character screen.
	/// Layout in the main menu scene's units. The camera height, the bar size and the label inset are read from
	/// css_geometry.json (tools/css_convert measured them on the player's MnMaAll). Missing numbers are 0, except the
	/// label inset, which is a plain margin so a missing file still draws a word on the bar.
	/// </summary>
	public sealed class ModeMenuSession
	{
		public static float HalfHeight => MenuDisc.HalfHeight;
		public const float BarLeft = -25f; // Authored layout of this mod's mode menu.
		public static float BarWidth => MenuDisc.BarWidth;
		public static float BarHeight => MenuDisc.BarHeight;
		public const float BarGap = 0.25f;
		public const float BarTop = 12.2f;

		/// <summary>
		/// Fractions of the bar picture that the label occupies. When css_geometry.json has no inset, this is a plain
		/// margin (0.1), not a measurement from the disc.
		/// </summary>
		public static void LabelInset(out float x, out float w, out float y, out float h) => MenuDisc.Inset(out x, out w, out y, out h);

		/// <summary>Frames a direction is held before it repeats, and between repeats (Melee's menu cursor: 0x14 then 4).</summary>
		public const int RepeatDelay = 20, RepeatEvery = 4;

		/// <summary>Sounds this frame asked for: 0 back, 1 forward, 2 move, 3 error (lbAudioAx_80024030's four).</summary>
		public readonly List<int> Sounds = new();

		public MenuScreen Screen { get; private set; } = MenuScreen.Top;

		/// <summary>The highlighted row of the current screen.</summary>
		public int Cursor { get; private set; }

		public readonly MeleeRules Rules;

		public int Frame { get; private set; }

		public bool Finished { get; private set; }

		public bool RequireModeChoice { get; set; }

		/// <summary>
		/// The Terrasmash pause menu's "Start boss fight here": the session opens on the Boss Rush screen and is only that screen.
		/// Its Start finishes with <see cref="TerrasmashMode.BossRush"/> (the host starts the fight where the player stands, no
		/// character screen, no stage select); B or Escape on its main page leaves (<see cref="Picked"/> null) instead of going to
		/// Special Melee.
		/// </summary>
		public bool BossOnly { get; private set; }

		/// <summary>Turns this new session into the boss picker alone (<see cref="BossOnly"/>).</summary>
		public void OpenBossOnly()
		{
			BossOnly = true;
			BossRush.StartsHere = true;
			Screen = MenuScreen.BossRush;
			Cursor = 0;
		}

		/// <summary>Set when <see cref="Finished"/>: the mode to open the character screen in, or null = back out of the menus.</summary>
		public TerrasmashMode? Picked { get; private set; }

		private bool _prevUp, _prevDown, _prevLeft, _prevRight, _prevConfirm, _prevCancel, _prevClick, _prevTabPrev, _prevTabNext;
		/// <summary>br-music-font: the last input was a controller's (else the keyboard's or the mouse's).</summary>
		private bool _padLast;
		private int _holdFrames;
		private int _holdDir;
		private int _topCursor, _specialCursor, _rulesCursor, _rulesTop;

		public readonly BR.BossRushMenu BossRush;
		/// <summary>U16: the music rows' choice and the two catalogs (CssSystem builds them from CssConfig and the user's disc).</summary>
		public readonly FightMusicMenu Music;

		public ModeMenuSession(MeleeRules rules, int topCursor = 0, FightMusicMenu music = null, BR.BossRushMenu bossRush = null)
		{
			Rules = rules ?? new MeleeRules();
			BossRush = bossRush ?? new BR.BossRushMenu(BR.BossRushRoster.Default);
			Music = music ?? new FightMusicMenu(null, null, null);
			_topCursor = Math.Clamp(topCursor, 0, TopCount - 1);
			Cursor = _topCursor;
		}

		public const int TopCount = 5, SpecialCount = 2, RulesCount = 7;

		/// <summary>
		/// U16: bars on screen at once. Custom Rules (7 rows with the music ones) and the song lists scroll in a window of this
		/// many, so every screen keeps Melee's four-bar layout and its description line where it was.
		/// </summary>
		public const int MaxVisibleRows = 4;

		/// <summary>
		/// Rows of the top screen, in Melee's VS. Mode order with TERRASMASH first; controllers-screen: "Controllers" last, where Melee's own
		/// list has its fifth row (Name Entry).
		/// </summary>
		public enum TopRow { Terrasmash = 0, Melee = 1, SpecialMelee = 2, CustomRules = 3, Controllers = 4 }

		/// <summary>
		/// controllers-screen: A on "Controllers" asks the host for the Controllers screen (ControllersScreen; the host runs it and comes back to
		/// this list on that row). The session stays on the top screen meanwhile; the host clears the request when it opens the screen.
		/// </summary>
		public bool ControllersRequested { get; set; }

		/// <summary>The words the mode menu draws in Melee's own letters (CssAssets composes them from the user's disc): key, word.</summary>
		public static readonly (string Key, string Word)[] ComposedWords = { ("menu/label/controllers", "Controllers") };

		/// <summary>Rows of Special Melee: Melee's Stamina Mode, and the mod's Boss Rush (g16).</summary>
		public enum SpecialRow { Stamina = 0, BossRush = 1 }

		/// <summary>Custom Rules' rows; FightMusic..TerrariaSong are U16's (<see cref="FightMusicMenu.Row"/> + FightMusic).</summary>
		public enum RulesRow { Mode = 0, Stock = 1, TimeLimit = 2, FriendlyFire = 3, FightMusic = 4, SmashSong = 5, TerrariaSong = 6 }

		public int RowCount => Screen switch
		{
			MenuScreen.Top => TopCount,
			MenuScreen.Special => SpecialCount,
			MenuScreen.BossRush => 0,
			MenuScreen.SongList => Music.List.Count,
			_ => RulesCount,
		};

		/// <summary>The first row on screen (Custom Rules and a song list scroll; the other screens show all their rows).</summary>
		public int FirstRow => Screen == MenuScreen.SongList ? Music.ListTop : Screen == MenuScreen.Rules ? _rulesTop : 0;

		/// <summary>Rows on screen, drawn at bars 0.. from <see cref="FirstRow"/>. The top screen shows its five (Melee's VS. Mode list has five bars too).</summary>
		public int VisibleRowCount => Screen == MenuScreen.Top ? RowCount : Math.Min(MaxVisibleRows, RowCount);

		/// <summary>A U16 music row of Custom Rules: its row of <see cref="FightMusicMenu"/>, else -1.</summary>
		private int MusicRow(int row) => Screen == MenuScreen.Rules && row >= (int)RulesRow.FightMusic ? row - (int)RulesRow.FightMusic : -1;

		/// <summary>The label of a row (English, visible): the menu label picture's key is <see cref="LabelKey"/>.</summary>
		public string Label(int row)
		{
			if (MusicRow(row) >= 0)
				return Music.Label(false, MusicRow(row));
			if (Screen == MenuScreen.SongList)
				return Music.Label(true, row);

			switch (Screen)
			{
				case MenuScreen.Top:
					return row switch { 0 => CssMenuLabel.Word, 1 => "Melee", 2 => "Special Melee", 3 => "Custom Rules", 4 => "Controllers", _ => "" };
				case MenuScreen.Special:
					return row switch { 0 => "Stamina Mode", 1 => "Boss Rush", _ => "" };
				case MenuScreen.BossRush:
					return "";
				default:
					return row switch
					{
						0 => "Mode: " + (Rules.StockMode ? "Stock" : "Time"),
						1 => "Stock: " + Rules.Stocks,
						2 => "Time Limit: " + (Rules.TimeLimitMinutes > 0 ? Rules.TimeLimitMinutes + " min" : "None"),
						3 => "Friendly Fire: " + (Rules.FriendlyFire ? "On" : "Off"),
						_ => "",
					};
			}
		}

		/// <summary>The converted label picture of a row (Melee's own menu label textures; "terrasmash" is composed from them), or null.</summary>
		public string LabelKey(int row)
		{
			switch (Screen)
			{
				case MenuScreen.Top:
					return row switch { 0 => "menu/label/terrasmash", 1 => "menu/label/melee", 2 => "menu/label/special", 3 => "menu/label/rules", 4 => "menu/label/controllers", _ => null };
				case MenuScreen.Special:
					// "menu/label/bossrush" has no converted picture (Melee has no such label): the text is drawn
					return row == 0 ? "menu/label/stamina" : "menu/label/bossrush";
				default:
					return null;
			}
		}

		/// <summary>The one-line description of the highlighted row (Melee's own lines where it has them, SdMenu 0x8E-0x91).</summary>
		public string Description
		{
			get
			{
				switch (Screen)
				{
					case MenuScreen.Top:
						return Cursor switch
						{
							0 => "An endless battle in your Terraria world.",
							1 => "A standard Smash battle for 1 to 4 players.",
							2 => "A melee with special rules.",
							3 => "Change the melee rules here.",
							4 => "Choose which controller plays as P1 to P4.",
							_ => "",
						};
					case MenuScreen.Special:
						return Cursor == 1 ? "Terraria's bosses one after another, from King Slime to the Moon Lord."
							: "Fight to your last breath! 150 HP, one life.";
					case MenuScreen.BossRush:
						return BossRush.Description;
					case MenuScreen.SongList:
						// g58c: the frame's map, the one CssSystem copies onto the boss menu before this line is drawn.
						return Music.Description(true, Cursor, BossRush.Buttons);
					default:
						if (MusicRow(Cursor) >= 0)
							return Music.Description(false, MusicRow(Cursor), BossRush.Buttons);
						return Cursor switch
						{
							0 => Rules.StockMode ? "Survive with a set number of lives." : "Compete for points based on KOs and Falls in a timed battle.",
							1 => "Set the number of stock lives.",
							2 => "Set the time limit from 1 to 99 minutes, or turn it off.",
						3 => "Allow attacks to hit your teammates in Team Battle.",
							_ => "",
						};
				}
			}
		}

		/// <summary>The title of the current screen (English, visible).</summary>
		public string Title => Screen switch
		{
			MenuScreen.Top => "VS. Mode",
			MenuScreen.Special => "Special Melee",
			MenuScreen.BossRush => BossRush.Title,   // hotfix-bossrush (item 4): Boss Rush, Boss Rush Rules, its songs
			MenuScreen.SongList => $"{Music.Title(true)}  {Cursor + 1}/{RowCount}",
			_ => "Custom Rules",
		};

		/// <summary>The box of a row's bar, in menu units (+Y up).</summary>
		public static CssBox BarBox(int row)
		{
			float top = BarTop - row * (BarHeight + BarGap);
			return new CssBox(BarLeft, BarLeft + BarWidth, top, top - BarHeight);
		}

		/// <summary>The row whose bar contains the point, or -1.</summary>
		public int RowAt(float x, float y)
		{
			for (int r = 0; r < VisibleRowCount; r++)
				if (BarBox(r).Contains(x, y))
					return FirstRow + r;
			return -1;
		}

		public void Step(in MenuInput input)
		{
			Sounds.Clear();
			if (Finished)
				return;
			Frame++;
			if (!input.Focus)
			{
				// Without the window's focus nothing is a press: whatever is held when it comes back must be released first.
				_prevUp = _prevDown = _prevLeft = _prevRight = _prevConfirm = _prevCancel = _prevClick = _prevTabPrev = _prevTabNext = true;
				_holdDir = 0;
				return;
			}
			bool up = input.Up && !_prevUp, down = input.Down && !_prevDown;
			bool left = input.Left && !_prevLeft, right = input.Right && !_prevRight;
			bool confirm = input.Confirm && !_prevConfirm;
			bool cancel = input.Cancel && !_prevCancel;
			bool click = input.Click && !_prevClick;
			bool tabPrev = input.TabPrev && !_prevTabPrev, tabNext = input.TabNext && !_prevTabNext;
			_prevUp = input.Up; _prevDown = input.Down; _prevLeft = input.Left; _prevRight = input.Right;
			_prevConfirm = input.Confirm; _prevCancel = input.Cancel; _prevClick = input.Click;
			_prevTabPrev = input.TabPrev; _prevTabNext = input.TabNext;
			if (input.PadActive)
				_padLast = true;
			else if (input.KeyActive || input.PointerMoved || input.Click || input.Wheel != 0)
				_padLast = false;

			// Hold-to-repeat on the vertical axis (and on left / right in Custom Rules).
			int dir = input.Up ? -1 : input.Down ? 1 : 0;
			int hdir = input.Left ? -1 : input.Right ? 1 : 0;
			if (dir != 0 && dir == _holdDir || hdir != 0 && hdir * 2 == _holdDir)
			{
				_holdFrames++;
				if (_holdFrames >= RepeatDelay && (_holdFrames - RepeatDelay) % RepeatEvery == 0)
				{
					if (dir != 0) { up = dir < 0; down = dir > 0; }
					else { left = hdir < 0; right = hdir > 0; }
				}
			}
			else
			{
				_holdDir = dir != 0 ? dir : hdir * 2;
				_holdFrames = 0;
			}

			if (Screen == MenuScreen.BossRush)
			{
				// g16: the boss grid has its own cursor rules; the edges and the hold-to-repeat are this session's.
				BossRush.Step(new BR.BossMenuInput
				{
					Up = up, Down = down, Left = left, Right = right, Confirm = confirm, Cancel = cancel,
					PointerMoved = input.PointerMoved, Click = click, PointerX = input.PointerX, PointerY = input.PointerY,
					ClickHeld = input.Click, Wheel = input.Wheel, TabPrev = tabPrev, TabNext = tabNext, Controller = _padLast,
				});
				Sounds.AddRange(BossRush.Sounds);
				if (BossRush.Started)
					Finish(TerrasmashMode.BossRush);
				else if (BossRush.WentBack && BossOnly)
				{
					Finished = true;   // the pause menu's picker: B on its main page leaves it
					Picked = null;
				}
				else if (BossRush.WentBack)
				{
					Screen = MenuScreen.Special;
					Cursor = _specialCursor;
				}
				return;
			}
			if (input.PointerMoved)
			{
				int r = RowAt(input.PointerX, input.PointerY);
				if (r >= 0 && r != Cursor)
				{
					Cursor = r;
					Sounds.Add(2);
				}
			}
			if (click)
			{
				int r = RowAt(input.PointerX, input.PointerY);
				if (r >= 0)
				{
					Cursor = r;
					confirm = true;
				}
			}
			if (up || down)
			{
				int n = RowCount;
				int next = (Cursor + (down ? 1 : n - 1)) % n;
				if (next != Cursor)
				{
					Cursor = next;
					Sounds.Add(2);
				}
			}
			if (Screen == MenuScreen.Rules && (left || right))
				AdjustRule(right ? 1 : -1);
			else if (Screen == MenuScreen.SongList && (left || right))
				PageList(right ? 1 : -1);
			ScrollToCursor();

			if (confirm)
			{
				Pick();
				return;
			}
			if (cancel)
				BackOut();
		}

		private void AdjustRule(int delta)
		{
			switch ((RulesRow)Cursor)
			{
				case RulesRow.FriendlyFire:
					Rules.FriendlyFire = !Rules.FriendlyFire;
					break;
				case RulesRow.Mode:
					Rules.StockMode = !Rules.StockMode;
					break;
				case RulesRow.Stock:
					Rules.Stocks = Math.Clamp(Rules.Stocks + delta, 1, 99);
					break;
				case RulesRow.TimeLimit:
					Rules.TimeLimitMinutes = Math.Clamp(Rules.TimeLimitMinutes + delta, 0, 99);
					break;
				case RulesRow.FightMusic:
				case RulesRow.SmashSong:
				case RulesRow.TerrariaSong:
					// U16: the source flips, a song steps through its catalog.
					Music.Adjust(MusicRow(Cursor), delta);
					break;
			}
			Sounds.Add(2);
		}

		/// <summary>Left / right in a song list: one screen of songs up or down.</summary>
		private void PageList(int delta)
		{
			int next = Math.Clamp(Cursor + delta * MaxVisibleRows, 0, RowCount - 1);
			if (next == Cursor)
				return;
			Cursor = next;
			Sounds.Add(2);
		}

		/// <summary>Keeps the cursor inside the window of a screen that scrolls (Custom Rules, a song list).</summary>
		private void ScrollToCursor()
		{
			if (Screen == MenuScreen.SongList)
				Music.Scroll(Cursor);
			else if (Screen == MenuScreen.Rules)
			{
				if (Cursor < _rulesTop)
					_rulesTop = Cursor;
				else if (Cursor >= _rulesTop + MaxVisibleRows)
					_rulesTop = Cursor - MaxVisibleRows + 1;
				_rulesTop = Math.Clamp(_rulesTop, 0, Math.Max(0, RulesCount - MaxVisibleRows));
			}
		}

		private void Pick()
		{
			switch (Screen)
			{
				case MenuScreen.SongList:
					// U16: A chooses the song and goes back to Custom Rules, on the row of the list.
					if (!Music.Pick(Cursor))
					{
						Cursor = 0;
						Sounds.Add(1);
						return;
					}
					Screen = MenuScreen.Rules;
					Cursor = _rulesCursor;
					ScrollToCursor();
					Sounds.Add(1);
					return;
				case MenuScreen.Top:
					_topCursor = Cursor;
					switch ((TopRow)Cursor)
					{
						case TopRow.Terrasmash:
							Finish(TerrasmashMode.Terrasmash);
							return;
						case TopRow.Melee:
							Finish(Rules.MeleeMode);
							return;
						case TopRow.SpecialMelee:
							Screen = MenuScreen.Special;
							Cursor = _specialCursor;
							Sounds.Add(1);
							return;
						case TopRow.Controllers:
							ControllersRequested = true; // controllers-row
							Sounds.Add(1);
							return;
						default:
							Screen = MenuScreen.Rules;
							Cursor = _rulesCursor;
							ScrollToCursor();
							Sounds.Add(1);
							return;
					}
				case MenuScreen.Special:
					_specialCursor = Cursor;
					if ((SpecialRow)Cursor == SpecialRow.BossRush)
					{
						// g16: the boss selection first; its START picks the mode (the character screen follows).
						Screen = MenuScreen.BossRush;
						Sounds.Add(1);
						return;
					}
					Finish(TerrasmashMode.Stamina);
					return;
				default:
					if (Cursor == (int)RulesRow.SmashSong || Cursor == (int)RulesRow.TerrariaSong)
					{
						// U16: A on a song row opens that catalog's list on the current song.
						_rulesCursor = Cursor;
						Screen = MenuScreen.SongList;
						Cursor = Music.OpenList(_rulesCursor == (int)RulesRow.SmashSong);
						Sounds.Add(1);
						return;
					}
					// A on a rule row steps it, like right.
					AdjustRule(1);
					return;
			}
		}

		public void BackOut()
		{
			// g56: Melee B (and Escape, which calls this) at the VS. Mode list does nothing.
			// The menus leave only when a mode is picked. Every deeper screen still goes back one level.
			if (Screen == MenuScreen.Top)
				return; // g56-root: back at the VS list does not close the menus
			if (Screen == MenuScreen.BossRush)
			{
				// hotfix-bossrush (item 4): Escape goes one page back inside Boss Rush (its songs, its rules) before it leaves the screen
				bool left = BossRush.Back();
				Sounds.AddRange(BossRush.Sounds);
				if (left && BossOnly)
				{
					Finished = true;   // the pause menu's picker: Escape on its main page leaves it
					Picked = null;
				}
				else if (left)
				{
					Screen = MenuScreen.Special;
					Cursor = _specialCursor;
				}
				return;
			}
			Sounds.Add(0);
			switch (Screen)
			{
				case MenuScreen.Top:
					Finished = true;
					Picked = null;
					return;
				case MenuScreen.Special:
					_specialCursor = Cursor;
					break;
				case MenuScreen.SongList:
					if (Music.BackToGroups(out int groupCursor))
					{
						Cursor = groupCursor;
						return;
					}
					// U16: one level back, to Custom Rules on the row of the list (nothing chosen).
					Screen = MenuScreen.Rules;
					Cursor = _rulesCursor;
					ScrollToCursor();
					return;
				default:
					_rulesCursor = Cursor;
					break;
			}
			Screen = MenuScreen.Top;
			Cursor = _topCursor;
		}

		private void Finish(TerrasmashMode mode)
		{
			Finished = true;
			Picked = mode;
			Sounds.Add(1);
		}

		/// <summary>
		/// controllers-screen: back from a screen the host ran over this one (Controllers): whatever is held now is not a press here, so the B
		/// that left that screen, or an A a joining player still holds, does nothing on this list.
		/// </summary>
		public void Prime(in MenuInput input)
		{
			_prevUp = input.Up; _prevDown = input.Down; _prevLeft = input.Left; _prevRight = input.Right;
			_prevConfirm = input.Confirm; _prevCancel = input.Cancel; _prevClick = input.Click;
			_prevTabPrev = input.TabPrev; _prevTabNext = input.TabNext;
			_holdDir = 0;
			_holdFrames = 0;
		}

		/// <summary>Leave the menus without picking (Escape from the keyboard).</summary>
		public void Leave()
		{
			if (Finished || RequireModeChoice)
				return;
			Finished = true;
			Picked = null;
			Sounds.Add(0);
		}

		/// <summary>The top screen's row to highlight next time (Melee keeps the cursor where it was).</summary>
		public int TopCursor => Screen == MenuScreen.Top ? Cursor : _topCursor;

		/// <summary>The row of the top screen that opens a mode: TERRASMASH 0, Stock / Time 1, Stamina and Boss Rush 2 (for the saved cursor).</summary>
		public static int TopRowOf(TerrasmashMode m) => m == TerrasmashMode.Terrasmash ? 0 : m == TerrasmashMode.Stamina || m == TerrasmashMode.BossRush ? 2 : 1;

		/// <summary>The one short controls line (English, visible) for the default layout (Nintendo). The live menu passes <see cref="MenuButtonHints.ModeMenu"/> of the active map.</summary>
		public static string Hint => MenuButtonHints.ModeMenu(ButtonMap.Default);
	}

	/// <summary>
	/// The pixel mapping of the mode menu: the 16:9 view (<see cref="CssView"/>, the same letterbox as the character
	/// screen) with the main menu scene's camera height instead of the character screen's.
	/// </summary>
	public readonly struct MenuView
	{
		public readonly CssView View;
		public readonly float Scale;

		public MenuView(CssView v)
		{
			View = v;
			float hh = ModeMenuSession.HalfHeight;
			Scale = hh > 1e-3f && v.Height > 0f ? v.Height / (2f * hh) : 0f;
		}

		public (float Px, float Py) ToScreen(float x, float y) => (View.CenterX + x * Scale, View.CenterY - y * Scale);

		public (float X, float Y) FromScreen(float px, float py)
		{
			if (!(Scale > 0f))
				return (0f, 0f);
			return ((px - View.CenterX) / Scale, (View.CenterY - py) / Scale);
		}

		public (float Px, float Py, float W, float H) ToScreen(in CssBox b)
		{
			var (x0, y0) = ToScreen(b.Left, b.Top);
			var (x1, y1) = ToScreen(b.Right, b.Bottom);
			return (x0, y0, x1 - x0, y1 - y0);
		}
	}

	/// <summary>
	/// Draws the mode menu from a <see cref="ModeMenuSession"/>: Melee's main menu background (the user's MnMaAll, converted
	/// by tools/css_convert: "menu/bg"), the option bars ("menu/bar/on" for the highlighted row, "menu/bar/off" for the
	/// rest) with Melee's own label pictures ("menu/label/*", the TERRASMASH one composed from Melee's letters) or the
	/// label text when a picture is missing, the screen's title, the highlighted row's one-line description under the
	/// bars (where Melee writes its descriptions) and a short controls line that fades out. Terraria-free.
	/// </summary>
	public static class ModeMenuPainter
	{
		public const int HintFrames = 300;

		/// <summary>
		/// Melee's menu label gray, as 0..255 (the outline of its black letters): the label joint of MnMaAll's MenMainCursor_Top draws it with TEV0 = 0.6
		/// (the label texture animation's colour tracks, constant from frame 3 on, so at every frame mnmain.c requests: menu start
		/// frame + 2 * row), and 0.6 * 255 = 153. Melee uses it for every row, highlighted or not (the bar carries the highlight).
		/// </summary>
		public const int LabelGrayLevel = 153;

		/// <summary>The ink of a label that is not highlighted: Melee's own label gray.</summary>
		public static readonly CssColor LabelIdle = new(LabelGrayLevel, LabelGrayLevel, LabelGrayLevel);

		/// <summary>
		/// The ink of the highlighted row's label: the same gray, as in Melee (the gold bar marks the row; user's decision, N05 R2).
		/// A separate field only so it stays a one-line change.
		/// </summary>
		public static readonly CssColor LabelSelected = LabelIdle;

		/// <summary>
		/// Custom Rules rows (text only). Melee's Rules screen (mnmainrule.c: rule label frame 2 * row idle, 2 * row + 1 highlighted)
		/// tints its rule names with the material colour of MnMaAll's MenMainCursorRl_Top joint 7: 0.4 (102) on idle rows and 0 on
		/// the highlighted row, black on the lit bar, with no outline (its I4 letters have none).
		/// </summary>
		public static readonly CssColor RulesIdle = new(102, 102, 102), RulesSelected = new(0, 0, 0);

		/// <param name="sprites">g16: the boss sprites of the Boss Rush screen (Terraria's textures through the adapter); null draws stand-ins.</param>
		public static void Draw(ICssCanvas c, ModeMenuSession s, CssView view, int backbufferW, int backbufferH, string hint = null,
		                        BR.IBossSpriteCanvas sprites = null)
		{
			var v = new MenuView(view);
			c.Rect(0, 0, backbufferW, backbufferH, CssColor.Black);
			c.Clip(view.X, view.Y, view.Width, view.Height);
			if (!c.Image("menu/bg", view.X, view.Y, view.Width, view.Height, CssColor.White))
			{
				c.Gradient(view.X, view.Y, view.Width, view.Height, new CssColor(6, 8, 28), new CssColor(18, 22, 70));
				var (gx, gy) = v.ToScreen(8f, -2f);
				for (int k = 0; k < 3; k++)
					c.Ring(gx, gy, v.Scale * (9f + 6f * k), v.Scale * 0.4f, new CssColor(90, 110, 220, 40));
			}

			// Title, top left, above the bars.
			var (tx, ty) = v.ToScreen(ModeMenuSession.BarLeft, ModeMenuSession.BarTop + 5.2f);
			c.Text(s.Title, tx, ty, v.Scale * 2.6f, new CssColor(235, 238, 255), 0f, true);

			if (s.Screen == MenuScreen.BossRush)
				BR.BossRushMenuPainter.Draw(c, sprites, s.BossRush, v);

			for (int i = 0; i < s.VisibleRowCount; i++)
			{
				int r = s.FirstRow + i;
				bool on = r == s.Cursor;
				var (x, y, w, h) = v.ToScreen(ModeMenuSession.BarBox(i));
				if (!c.Image(on ? "menu/bar/on" : "menu/bar/off", x, y, w, h, CssColor.White))
				{
					float inset = h * 0.26f;
					CssColor fill = on ? new CssColor(255, 214, 0, 240) : new CssColor(60, 60, 70, 235);
					CssColor edge = on ? new CssColor(255, 240, 150) : new CssColor(200, 150, 40);
					c.Rect(x + inset, y + inset * 0.5f, w - inset * 1.6f, h - inset, edge);
					c.Rect(x + inset + 2, y + inset * 0.5f + 2, w - inset * 1.6f - 4, h - inset - 4, fill);
					c.Circle(x + w - inset * 1.5f, y + h * 0.5f, h * 0.22f, on ? new CssColor(255, 250, 170) : new CssColor(230, 230, 120));
				}
				// The label: Melee's picture inside the bar, placed by menu.inset, else text. Every
				// label picture has a white base (CssAssets), so the picture and the text share one ink: Melee's gray on every row.
				CssColor ink = on ? LabelSelected : LabelIdle;
				string key = s.LabelKey(r);
				ModeMenuSession.LabelInset(out float ix, out float iw, out float iy, out float ih);
				float lx = x + w * ix, lw = w * iw, ly = y + h * iy, lh = h * ih;
				if (key == null || !c.Image(key, lx, ly, lw, lh, ink))
				{
					string label = s.Label(r);
					float size = h * 0.42f;
					if (c.TextWidth(label, size) > w * 0.66f)
						size *= w * 0.66f / c.TextWidth(label, size);
					bool rules = s.Screen == MenuScreen.Rules || s.Screen == MenuScreen.SongList;
					c.Text(label, x + w * 0.43f, y + h * 0.5f - size * 0.55f, size, rules ? (on ? RulesSelected : RulesIdle) : ink, 0.5f, !rules);
				}
				// In Custom Rules the highlighted row shows the arrows that change it.
				if (s.Screen == MenuScreen.Rules && on)
				{
					float a = h * 0.3f;
					c.Text("<", x - a * 1.2f, y + h * 0.5f - a * 0.6f, a * 1.2f, new CssColor(255, 230, 120), 1f, true);
					c.Text(">", x + w + a * 0.4f, y + h * 0.5f - a * 0.6f, a * 1.2f, new CssColor(255, 230, 120), 0f, true);
				}
			}

			// U16: a screen that scrolls (Custom Rules, a song list) shows a small chevron where more rows are hidden.
			if (s.FirstRow > 0)
				Chevron(c, v, ModeMenuSession.BarBox(0).Top + 0.9f, true);
			if (s.FirstRow + s.VisibleRowCount < s.RowCount)
				Chevron(c, v, ModeMenuSession.BarBox(s.VisibleRowCount - 1).Bottom - 0.7f, false);

			// The description, under the bars (Melee's grey description line); under the boss grid on the Boss Rush screen.
			var (dx, dy) = v.ToScreen(ModeMenuSession.BarLeft + 1f,
				s.Screen == MenuScreen.BossRush ? -ModeMenuSession.HalfHeight + 3.6f : ModeMenuSession.BarBox(Math.Max(3, s.VisibleRowCount - 1)).Bottom - 1.6f);
			CssPrompt.Text(c, s.Description, dx, dy, v.Scale * 1.25f, new CssColor(190, 196, 215), 0f, true, view.X + view.Width - dx - v.Scale);   // button-icons: "A: toggle." shows the A

			int hintAlpha = s.Frame < HintFrames ? 200 : Math.Max(0, 200 - (s.Frame - HintFrames) * 2);
			if (!string.IsNullOrEmpty(hint) && hintAlpha > 0)
			{
				var (hx, hy) = v.ToScreen(0f, -ModeMenuSession.HalfHeight + 1.3f);
				CssPrompt.Text(c, hint, hx, hy, Math.Max(10f, v.Scale * 0.8f), new CssColor(190, 196, 220, hintAlpha), 0.5f, true, view.Width * 0.96f);
			}
			c.Unclip();
		}

		/// <summary>U16: a small chevron centred on the bars' column at menu height <paramref name="y"/>, pointing up or down (hotfix-bossrush: Boss Rush's songs page too).</summary>
		internal static void Chevron(ICssCanvas c, MenuView v, float y, bool up)
		{
			float cx = ModeMenuSession.BarLeft + ModeMenuSession.BarWidth * 0.5f, dx = 0.7f, dy = up ? 0.35f : -0.35f;
			var (x0, y0) = v.ToScreen(cx - dx, y - dy);
			var (x1, y1) = v.ToScreen(cx, y + dy);
			var (x2, y2) = v.ToScreen(cx + dx, y - dy);
			var color = new CssColor(255, 230, 120);
			c.Line(x0, y0, x1, y1, Math.Max(2f, v.Scale * 0.18f), color);
			c.Line(x1, y1, x2, y2, Math.Max(2f, v.Scale * 0.18f), color);
		}
	}

	/// <summary>The mode-menu measurements in css_geometry.json. Loaded once. A missing file is all zeros plus the label stand-in.</summary>
	static class MenuDisc
	{
		public static readonly float HalfHeight, BarWidth, BarHeight;
		static readonly float Ix, Iy, Iw, Ih;
		static readonly bool HasInset;

		static MenuDisc()
		{
			if (!DiscData.TryJson("css", "css_geometry.json", out JsonElement root))
				return;
			HalfHeight = DiscData.Num(root, 0f, "menu", "half_height");
			BarWidth = DiscData.Num(root, 0f, "menu", "width");
			BarHeight = DiscData.Num(root, 0f, "menu", "height");
			HasInset = DiscData.Has(root, "menu", "inset");
			if (!HasInset)
				return;
			float[] a = DiscData.Nums(root, "menu", "inset");
			if (a == null || a.Length < 4)
			{
				HasInset = false;
				return;
			}
			Ix = a[0];
			Iw = a[1];
			Iy = a[2];
			Ih = a[3];
		}

		public static void Inset(out float x, out float w, out float y, out float h)
		{
			if (!HasInset)
			{
				x = y = 0.1f;
				w = h = 0.8f;
				return;
			}
			x = Ix;
			w = Iw;
			y = Iy;
			h = Ih;
		}
	}
}
