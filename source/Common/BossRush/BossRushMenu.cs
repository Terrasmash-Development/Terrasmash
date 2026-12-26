// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Prompts;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>Draws a vanilla NPC's sprite (its own texture) for the selection screen; false = draw the stand-in.</summary>
	public interface IBossSpriteCanvas
	{
		bool Sprite(int npcType, float x, float y, float w, float h, CssColor tint);
	}

	/// <summary>The edges of one frame of the selection screen's input (the mode menu session makes them).</summary>
	public struct BossMenuInput
	{
		public bool Up, Down, Left, Right, Confirm, Cancel;
		public bool PointerMoved, Click;
		/// <summary>The pointer in menu units (the mode menu's: +Y up, the scene's camera).</summary>
		public float PointerX, PointerY;
		/// <summary>br-music-font (boss list): the left button is held (a drag on the scroll bar); the wheel's notches of this frame (+ = up).</summary>
		public bool ClickHeld;
		public int Wheel;
		/// <summary>br-music-font (boss tabs): LB / Q = the previous mod tab, RB / E = the next one (the edge of this frame).</summary>
		public bool TabPrev, TabNext;
		/// <summary>br-music-font: the last input the player used was a controller (the tab hint then names LB / RB, else Q / E).</summary>
		public bool Controller;
	}

	/// <summary>
	/// Special Melee > Boss Rush, the selection screen as a pure state machine (Terraria-free; v2 of 2026-10-15).
	/// Sections: "Terraria" (the vanilla roster) and one per mod with bosses (ModdedBossCatalog.Sections, lowest life first); the
	/// header above the grid names the section and left / right there switch it. The grid shows the section's bosses (sprites by
	/// <see cref="IBossSpriteCanvas"/>), on or off; an unavailable mod boss is dimmed with its reason. Bars: All / Clear (the
	/// section), Boss Rush Rules, Start. The warning of the mod sections (localized by CssSystem) shows at the top right whenever a
	/// mod section exists.
	/// hotfix-bossrush (item 4, user request 2026-10-15: the main screen was saturated): the settings moved to a page of their own,
	/// "Boss Rush Rules" (<see cref="Page.Rules"/>: Mode, Music, Songs, Lives, Regain, Terraria, the same values and the same keys as
	/// before), and its Songs row opens the songs page (<see cref="Page.Songs"/>): Custom Rules' own song picker (FightMusicMenu: the
	/// disc's songs by series / source) with several songs at once (SongPicks: Random, or one or several songs; br-music-font: a song
	/// plays until it ends, then another of the choice follows). Same controls on every page: up / down choose, left / right change (a page of songs at a time on the songs page),
	/// A / Enter / a click pick, B / Escape one page back (from the main page: Special Melee).
	/// Layout in the mode menu's units (a 16:9 view spans x +-34.4, y +-19.34; the menu's bars at x -25..-8.8).
	/// </summary>
	public sealed class BossRushMenu
	{
		public const int Columns = 5;
		public const float GridLeft = -6f, GridRight = 33.5f, GridTop = 13.2f, CellGap = 0.5f, MaxCellSize = 7f;
		public const float HeaderTop = 15.5f, HeaderHeight = 2.1f, HeaderArrowWidth = 4f;
		public const float WarningY = 18.4f;
		/// <summary>The main page's bars.</summary>
		public const int BarCount = 4;
		public const float BarTop = 12.2f, BarHeight = 3.15f, BarGap = 0.25f;

		public enum Bar { All = 0, Clear = 1, Rules = 2, Start = 3 }

		/// <summary>hotfix-bossrush (item 4): the pages of the screen.</summary>
		public enum Page { Main = 0, Rules = 1, Songs = 2 }

		/// <summary>hotfix-bossrush (item 4): the rows of the Boss Rush Rules page (every setting the main page had, and the songs).</summary>
		public const int RuleCount = 6;

		public enum Rule { Mode = 0, Music = 1, Songs = 2, Lives = 3, Regain = 4, Terraria = 5 }

		/// <summary>Rows a page shows at once: the bar column holds eight above the description line; the songs page scrolls.</summary>
		public const int MaxRows = 8;

		/// <summary>One section of the grid: Terraria's roster or one mod's bosses.</summary>
		public sealed class Section
		{
			public string Key, Title;
			public bool IsVanilla;
			public IReadOnlyList<BossStage> Stages;
			public bool[] Selected;

			public int SelectedCount
			{
				get { int n = 0; foreach (bool b in Selected) if (b) n++; return n; }
			}
		}

		/// <summary>The words the painter draws in Melee's own letters (CssAssets composes them from the user's disc): key, word.</summary>
		public static readonly (string Key, string Word)[] ComposedWords =
		{
			("menu/label/bossrush", "Boss Rush"), ("bossrush/word/all", "All"), ("bossrush/word/clear", "Clear"),
			("bossrush/word/mode", "Mode"), ("bossrush/word/music", "Music"), ("bossrush/word/lives", "Lives"),
			("bossrush/word/regain", "Regain"), ("bossrush/word/terraria", "Terraria"), ("bossrush/word/start", "Start"),
			// hotfix-bossrush (item 4); a word wider than a label texture is not composed and the painter draws its text
			("bossrush/word/rules", "Boss Rush Rules"), ("bossrush/word/songs", "Songs"),
		};

		public readonly List<Section> Sections = new();
		public readonly BossRushRules Rules;
		/// <summary>hotfix-bossrush (item 4): the songs page, Custom Rules' picker on the disc's songs with several songs at once (Rules.Songs).</summary>
		public readonly FightMusicMenu SongMenu;
		/// <summary>The localized warning of the mod sections (null = none shown).</summary>
		public string Warning;
		/// <summary>v2.3: the plain-text tip under the warning (null = none): "enable Boss Checklist ..." while it is not loaded.</summary>
		public string Tip;
		/// <summary>How far under the warning line the tip sits (menu units).</summary>
		public const float TipDrop = 1.5f;

		/// <summary>The disc's songs were given (CssSystem): a chosen song the disc lacks shows as missing. Without them nothing is called missing.</summary>
		private readonly bool _songsKnown;

		/// <summary>The tip to show: the text while Boss Checklist is not loaded, nothing when it is (the screen adds "only with mod sections").</summary>
		public static string TipFor(bool bossChecklistLoaded, string text) => bossChecklistLoaded || string.IsNullOrEmpty(text) ? null : text;

		/// <summary>The tip is drawn only when mod bosses exist (a mod section) and Boss Checklist is not loaded (a tip was given).</summary>
		public bool ShowTip => HasModSections && !string.IsNullOrEmpty(Tip);

		public int SectionIndex { get; private set; }
		public bool OnBars { get; private set; }
		public bool OnHeader { get; private set; }
		/// <summary>The bar, or the stage index inside the section (see <see cref="OnBars"/> / <see cref="OnHeader"/>); on another page, its highlighted row.</summary>
		public int Cursor { get; private set; }
		/// <summary>hotfix-bossrush (item 4): the page on screen.</summary>
		public Page CurrentPage { get; private set; }

		/// <summary>
		/// br-music-font (boss list): the first grid row on screen. The grid shows <see cref="VisibleGridRows"/> rows at once; a section with
		/// more bosses scrolls (the cursor, the wheel and the scroll bar move it; the cursor's row is always on screen). 0 for a section
		/// that fits, so those look and move exactly as before.
		/// </summary>
		public int RowTop { get; private set; }

		/// <summary>br-music-font (boss tabs): the last input was a controller, so the tab hint names LB / RB (else Q / E).</summary>
		public bool ControllerHint { get; private set; }

		/// <summary>g56: the layout the select words in <see cref="Description"/> name. Default is Nintendo. LB / RB tab hints stay physical and do not use this map.</summary>
		public ButtonMap Buttons = ButtonMap.Default;

		private bool _dragging;

		/// <summary>The scroll bar is held by the mouse (the painter lights the thumb).</summary>
		public bool Dragging => _dragging;

		/// <summary>Sounds this frame asked for: 0 back, 1 forward, 2 move, 3 error (the mode menu's four).</summary>
		public readonly List<int> Sounds = new();
		public bool Started { get; private set; }
		/// <summary>The Terrasmash pause menu's "Start boss fight here": Start fights where the player stands (no character screen next).</summary>
		public bool StartsHere;

		/// <summary>
		/// The pause menu's "Start boss fight here" in Terrasmash: Start only summons the chosen bosses (BossHere), so the wording says so and
		/// more than <see cref="MaxSpawnAtOnce"/> at once is refused (the first choice is every boss).
		/// </summary>
		public bool SpawnOnly;

		/// <summary>The most bosses one spawn may summon at once (BossFightHere.MaxSpawnAtOnce).</summary>
		public const int MaxSpawnAtOnce = 6;
		/// <summary>B / Escape on the main page: the screen is left (Special Melee). Never set by going back from a page to the one before.</summary>
		public bool WentBack { get; private set; }

		/// <summary>The vanilla roster alone (the mode menu's default and the tests).</summary>
		public BossRushMenu(IReadOnlyList<BossStage> stages, bool[] remembered = null, bool smashMusicWins = false)
			: this(stages, remembered, BossRushRules.FromSaved(BossRushRules.DefaultStock, BossRushRules.DefaultRegain, smashMusicWins), null, null, null) { }

		/// <param name="modSections">The mod sections (ModdedBossCatalog.Sections), or null.</param>
		/// <param name="rememberedModIds">The mod bosses chosen last time (stage ids), or null.</param>
		/// <param name="smashSongs">hotfix-bossrush (item 4): Random first, then the Melee songs the disc has (FightMusicSystem.SmashSongsOnDisc), or null.</param>
		public BossRushMenu(IReadOnlyList<BossStage> stages, bool[] remembered, BossRushRules rules,
		                    IReadOnlyList<ModdedBossCatalog.ModSection> modSections, ICollection<string> rememberedModIds, string warning, string tip = null,
		                    IReadOnlyList<FightSong> smashSongs = null)
		{
			Rules = rules ?? BossRushRules.Defaults();
			Rules.Songs ??= new SongPicks();
			Warning = warning;
			Tip = tip;
			_songsKnown = smashSongs != null;
			SongMenu = new FightMusicMenu(null, smashSongs, null) { VisibleRows = MaxRows, Multi = Rules.Songs };
			var vanilla = new Section { Key = "terraria", Title = "Terraria", IsVanilla = true, Stages = stages ?? Array.Empty<BossStage>() };
			vanilla.Selected = new bool[vanilla.Stages.Count];
			for (int i = 0; i < vanilla.Selected.Length; i++)
				vanilla.Selected[i] = remembered != null && remembered.Length == vanilla.Selected.Length ? remembered[i] : vanilla.Stages[i].DefaultSelected;
			Sections.Add(vanilla);
			if (modSections != null)
				foreach (ModdedBossCatalog.ModSection m in modSections)
				{
					var sec = new Section { Key = m.ModName, Title = m.Title, Stages = m.Stages, Selected = new bool[m.Stages.Count] };
					for (int i = 0; i < sec.Selected.Length; i++)
						sec.Selected[i] = rememberedModIds != null && rememberedModIds.Contains(m.Stages[i].Id) && m.Stages[i].Available;
					Sections.Add(sec);
				}
			SectionIndex = 0;
			OnBars = false;
			OnHeader = false;
			Cursor = 0;
			CurrentPage = Page.Main;
		}

		public Section Current => Sections[SectionIndex];
		public Section Vanilla => Sections[0];
		public bool HasModSections => Sections.Count > 1;
		public bool[] Selected => Vanilla.Selected;
		public bool SmashMusicWins { get => Rules.SmashMusicWins; set => Rules.SmashMusicWins = value; }
		public int Rows => (Current.Stages.Count + Columns - 1) / Columns;

		/// <summary>Bosses the run would play: the vanilla ones only when Terraria's bosses are in, plus every chosen (available) mod boss.</summary>
		public int SelectedCount
		{
			get
			{
				int n = Rules.IncludeVanilla ? Vanilla.SelectedCount : 0;
				for (int s = 1; s < Sections.Count; s++) n += Sections[s].SelectedCount;
				return n;
			}
		}

		/// <summary>The mod bosses chosen, sections in order, lowest life first inside each.</summary>
		public List<BossStage> SelectedModded()
		{
			var list = new List<BossStage>();
			for (int s = 1; s < Sections.Count; s++)
				for (int i = 0; i < Sections[s].Stages.Count; i++)
					if (Sections[s].Selected[i] && Sections[s].Stages[i].Available)
						list.Add(Sections[s].Stages[i]);
			return list;
		}

		public BossRushPlan Plan()
		{
			List<BossStage> modded = SelectedModded();
			var sel = new bool[modded.Count];
			Array.Fill(sel, true);
			return BossRushPlan.FromSelection(Vanilla.Selected, Rules.SmashMusicWins, Rules, modded, sel);
		}

		// ---------------------------------------------------------------- layout

		public static float CellSize => Math.Min((GridRight - GridLeft) / Columns, MaxCellSize);

		/// <summary>
		/// br-music-font (boss list): grid rows that fit above the description line (y -15.7): four of 7 units from y 13.2 to -14.8. Rows
		/// below were drawn over the description and off the screen, and the cursor could walk into them (a mod section with more than
		/// 20 bosses, e.g. Calamity, could not be scrolled).
		/// </summary>
		public const int VisibleGridRows = 4;

		/// <summary>The scroll bar's track, at the grid's right edge (menu units).</summary>
		public const float ScrollGap = 0.5f, ScrollWidth = 0.9f, ScrollGrab = 0.5f;

		/// <summary>The most the first visible row can be: 0 when every row of the section fits.</summary>
		public int MaxRowTop => Math.Max(0, Rows - VisibleGridRows);

		/// <summary>The section has more rows than the grid shows: the scroll bar is drawn and the wheel scrolls.</summary>
		public bool NeedsScroll => Rows > VisibleGridRows;

		/// <summary>The cell is in a row on screen.</summary>
		public bool CellVisible(int index)
		{
			int row = index / Columns;
			return index >= 0 && row >= RowTop && row < RowTop + VisibleGridRows;
		}

		/// <summary>The first and one past the last cell on screen.</summary>
		public (int First, int End) VisibleCells => (RowTop * Columns, Math.Min(Current.Stages.Count, (RowTop + VisibleGridRows) * Columns));

		public static CssBox ScrollTrack => new(GridLeft + Columns * CellSize + ScrollGap, GridLeft + Columns * CellSize + ScrollGap + ScrollWidth, GridTop, GridTop - VisibleGridRows * CellSize);

		/// <summary>The scroll bar's thumb: as tall as the share of the rows on screen (never under 2 units), at the first visible row's place.</summary>
		public CssBox ScrollThumb
		{
			get
			{
				CssBox t = ScrollTrack;
				float h = Math.Min(t.Height, Math.Max(2f, t.Height * VisibleGridRows / Math.Max(VisibleGridRows, Rows)));
				float top = MaxRowTop > 0 ? t.Top - (t.Height - h) * RowTop / MaxRowTop : t.Top;
				return new CssBox(t.Left, t.Right, top, top - h);
			}
		}

		public CssBox CellBox(int index)
		{
			int row = index / Columns - RowTop, col = index % Columns;
			float s = CellSize;
			float left = GridLeft + col * s + CellGap * 0.5f;
			float top = GridTop - row * s - CellGap * 0.5f;
			return new CssBox(left, left + s - CellGap, top, top - s + CellGap);
		}

		public static CssBox BarBox(int bar)
		{
			float top = BarTop - bar * (BarHeight + BarGap);
			return new CssBox(ModeMenuSession.BarLeft, ModeMenuSession.BarLeft + ModeMenuSession.BarWidth, top, top - BarHeight);
		}

		public static CssBox HeaderBox => new(GridLeft, GridRight, HeaderTop, HeaderTop - HeaderHeight);

		/// <summary>The main page's bar: its word (its composed picture key) and the value drawn after it as text (null = none).</summary>
		public (string Key, string Word, string Value) BarParts(int bar) => (Bar)bar switch
		{
			Bar.All => ("bossrush/word/all", "All", null),
			Bar.Clear => ("bossrush/word/clear", "Clear", null),
			Bar.Rules => ("bossrush/word/rules", "Boss Rush Rules", null),
			_ => ("bossrush/word/start", "Start", null),
		};

		/// <summary>hotfix-bossrush (item 4): a row of the Boss Rush Rules page, as <see cref="BarParts"/> (the values as text: "Stock" has a k the label bank lacks).</summary>
		public (string Key, string Word, string Value) RuleParts(int row) => (Rule)row switch
		{
			Rule.Mode => ("bossrush/word/mode", "Mode", BossRushRules.ModeName(Rules.Mode)),
			Rule.Music => ("bossrush/word/music", "Music", Rules.SmashMusicWins ? "Smash" : "Terraria"),
			Rule.Songs => ("bossrush/word/songs", "Songs", SongsValue),
			Rule.Lives => ("bossrush/word/lives", "Lives", Rules.Stock.ToString()),
			Rule.Regain => ("bossrush/word/regain", "Regain", BossRushRules.RegainName(Rules.Regain)),
			_ => ("bossrush/word/terraria", "Terraria", Rules.IncludeVanilla ? "On" : "Off"),
		};

		/// <summary>The row of the page on screen: a bar of the main page, a rule, or a line of the song picker (text only).</summary>
		public (string Key, string Word, string Value) RowParts(int row) => CurrentPage switch
		{
			Page.Rules => RuleParts(row),
			Page.Songs => (null, SongMenu.Label(true, row), null),
			_ => BarParts(row),
		};

		/// <summary>True when the disc has this song (always true while the disc's songs are unknown).</summary>
		public bool OnDisc(string file)
		{
			if (!_songsKnown)
				return true;
			foreach (FightSong s in SongMenu.Smash)
				if (!string.IsNullOrEmpty(s.File) && string.Equals(s.File, file, StringComparison.OrdinalIgnoreCase))
					return true;
			return false;
		}

		/// <summary>The Songs row's value: Random, the one song's title, or how many songs; songs the disc lacks are said missing.</summary>
		public string SongsValue
		{
			get
			{
				SongPicks p = Rules.Songs;
				if (p.Random)
					return "Random";
				int missing = 0;
				foreach (string f in p.Files)
					if (!OnDisc(f))
						missing++;
				if (p.Files.Count == 1)
					return SmashFightSongs.TitleOf(p.Files[0]) + (missing > 0 ? " (missing)" : "");
				return $"{p.Files.Count} songs" + (missing > 0 ? $" ({missing} missing)" : "");
			}
		}

		public string BarLabel(int bar)
		{
			var (_, word, value) = BarParts(bar);
			return value == null ? word : word + ": " + value;
		}

		/// <summary>hotfix-bossrush (item 4): a rule's label ("Lives: 3").</summary>
		public string RuleLabel(int row)
		{
			var (_, word, value) = RuleParts(row);
			return value == null ? word : word + ": " + value;
		}

		/// <summary>Rows of the page on screen (the main page: its bars).</summary>
		public int RowCount => CurrentPage switch
		{
			Page.Rules => RuleCount,
			Page.Songs => SongMenu.List.Count,
			_ => BarCount,
		};

		/// <summary>The first row drawn (the songs page scrolls; the other pages show every row).</summary>
		public int FirstRow => CurrentPage == Page.Songs ? SongMenu.ListTop : 0;

		/// <summary>Rows drawn, from <see cref="FirstRow"/>, at bars 0...</summary>
		public int VisibleRowCount => Math.Min(MaxRows, RowCount);

		/// <summary>The screen's title (the mode menu draws it): Boss Rush, Boss Rush Rules, or the song list with its position.</summary>
		public string Title => CurrentPage switch
		{
			Page.Rules => "Boss Rush Rules",
			Page.Songs => SongMenu.InGroup ? $"{SongMenu.Title(true)}  {Cursor + 1}/{RowCount}" : $"Boss Rush Songs  {Cursor + 1}/{RowCount}",
			_ => "Boss Rush",
		};

		public string Description
		{
			get
			{
				if (CurrentPage == Page.Rules)
					return (Rule)Cursor switch
					{
						Rule.Mode => Rules.Stamina ? "Stamina: 150 HP per life, KO at 0 HP or past the blast zones, back in 3 s."
							: "Stock: percent damage and knockback, KO past the blast zones; each life is a stock.",
						Rule.Music => Rules.SmashMusicWins ? "The Smash song keeps playing over the bosses." : "Terraria's boss music plays over the Smash song.",
						Rule.Songs => (Rules.Songs.Random ? "Random: any Melee song of your disc; when a song ends, another follows." : "When a song ends, another of your choice follows; a single song loops.") + " " + MenuButtonHints.AcceptWord(Buttons) + ": change.",
						Rule.Lives => "Lives of every player at the start (1 to 9).",
						Rule.Regain => "Lives every player gets back after each boss: All (back to Lives), or 0 (none) to Lives.",
						_ => Rules.IncludeVanilla ? "Terraria's bosses take part in their order; mod bosses join by their progression, or by life with a coin."
							: "Terraria's bosses sit out: a run of mod bosses only.",
					};
				if (CurrentPage == Page.Songs)
					return SongMenu.Description(true, Cursor, Buttons);
				if (OnBars)
					return (Bar)Cursor switch
					{
						Bar.All => "Choose every boss of this section.",
						Bar.Clear => "Clear this section's choice.",
						Bar.Rules => "Mode, music and songs, lives, regain and Terraria's bosses of the run.",
						_ => SpawnOnly ? (SelectedCount == 0 ? "Choose at least one boss."
							: SelectedCount > MaxSpawnAtOnce ? $"Too many to summon at once: {MaxSpawnAtOnce} at most. Clear the choice and pick fewer."
							: $"{SelectedCount} boss{(SelectedCount == 1 ? "" : "es")} appear{(SelectedCount == 1 ? "s" : "")} around you, as if summoned. Nothing else changes.")
						: SelectedCount > 0 ? $"Fight {SelectedCount} boss{(SelectedCount == 1 ? "" : "es")} in order. {(StartsHere ? "The fight starts where you stand." : "Choose your fighters next.")}" : "Choose at least one boss.",
					};
				if (OnHeader)
					return HasModSections ? "LEFT / RIGHT: another section. Mod bosses go from the lowest to the highest life." : "Terraria's bosses, in order.";
				Section sec = Current;
				if (Cursor < 0 || Cursor >= sec.Stages.Count)
					return "";
				BossStage s = sec.Stages[Cursor];
				if (!s.Available)
					return $"{s.Name}: not available ({s.UnavailableReason}).";
				string life = s.IsModded ? $" {s.LifeMax} HP." : "";
				string place = SpawnOnly ? SummonNeeds.Hint(SummonNeeds.Of(s)) : null;   // Terrasmash: Terraria's own summon needs the Golem's altar / Duke Fishron's bobber
				return $"{s.Name}: {(sec.Selected[Cursor] ? "ON" : "OFF")}{(string.IsNullOrEmpty(s.Note) ? "" : " (" + s.Note + ")")}.{life} " + (place != null ? place + " " : "") + MenuButtonHints.AcceptWord(Buttons) + ": toggle.";
			}
		}

		public int CellAt(float x, float y)
		{
			var (first, end) = VisibleCells;
			for (int i = first; i < end; i++)
				if (CellBox(i).Contains(x, y))
					return i;
			return -1;
		}

		public static int BarAt(float x, float y)
		{
			for (int b = 0; b < BarCount; b++)
				if (BarBox(b).Contains(x, y))
					return b;
			return -1;
		}

		/// <summary>The row of the page on screen under the point (<see cref="FirstRow"/> counted), or -1.</summary>
		public int RowAt(float x, float y)
		{
			for (int r = 0; r < VisibleRowCount; r++)
				if (BarBox(r).Contains(x, y))
					return FirstRow + r;
			return -1;
		}

		// ---------------------------------------------------------------- input

		public void Step(in BossMenuInput input)
		{
			Sounds.Clear();
			Started = false;
			WentBack = false;
			ControllerHint = input.Controller;
			if (CurrentPage != Page.Main)
			{
				StepPage(in input);
				return;
			}
			bool confirm = input.Confirm;
			// br-music-font: the scroll bar (a click grabs it, the drag follows the pointer), the wheel, LB / RB (Q / E) for the tabs
			if (!input.ClickHeld)
				_dragging = false;
			if (input.Click && NeedsScroll && ScrollHit(input.PointerX, input.PointerY))
				_dragging = true;
			if (_dragging)
				ScrollToPointer(input.PointerY);
			if (input.Wheel != 0)
				ScrollView(-input.Wheel);
			if (input.TabPrev != input.TabNext)
				GoToTab(input.TabNext ? 1 : -1);
			if (input.PointerMoved && !_dragging)
				Point(input.PointerX, input.PointerY, false);
			if (input.Click && !_dragging && Point(input.PointerX, input.PointerY, true))
			{
				// a click on a header arrow switches the section instead of confirming
				if (OnHeader && HasModSections && HeaderArrow(input.PointerX) != 0)
					SwitchSection(HeaderArrow(input.PointerX));
				else
					confirm = true;
			}
			if (input.Up) Move(0, -1);
			if (input.Down) Move(0, 1);
			if (input.Left) Move(-1, 0);
			if (input.Right) Move(1, 0);
			if (confirm)
				Pick();
			else if (input.Cancel)
				Back();
		}

		// ---------------------------------------------------------------- br-music-font: the boss list's scrolling and the mod tabs

		/// <summary>The cursor is on a boss cell of the grid (not on the bars or the header).</summary>
		private bool OnCell => !OnBars && !OnHeader && Cursor >= 0 && Cursor < Current.Stages.Count;

		/// <summary>A click or a press on the scroll bar's track (a little wider than drawn, for the mouse).</summary>
		private static bool ScrollHit(float x, float y)
		{
			CssBox t = ScrollTrack;
			return x > t.Left - ScrollGrab && x < t.Right + ScrollGrab && y < t.Top + ScrollGrab && y > t.Bottom - ScrollGrab;
		}

		/// <summary>The scroll bar follows the pointer: the thumb's middle goes to its height.</summary>
		private void ScrollToPointer(float y)
		{
			CssBox t = ScrollTrack;
			float span = t.Height - ScrollThumb.Height;
			float k = span > 0f ? Math.Clamp((t.Top - ScrollThumb.Height * 0.5f - y) / span, 0f, 1f) : 0f;
			SetRowTop((int)MathF.Round(k * MaxRowTop));
		}

		/// <summary>The wheel (or the bar) moves the view by rows; the cursor stays on screen.</summary>
		private void ScrollView(int rows) => SetRowTop(RowTop + rows);

		private void SetRowTop(int top)
		{
			top = Math.Clamp(top, 0, MaxRowTop);
			if (top == RowTop)
				return;
			RowTop = top;
			// the selection is always visible: a cell that scrolled out of view moves to the nearest row on screen, same column
			if (OnCell && !CellVisible(Cursor))
			{
				int row = Math.Clamp(Cursor / Columns, RowTop, RowTop + VisibleGridRows - 1);
				Cursor = Math.Min(Current.Stages.Count - 1, row * Columns + Cursor % Columns);
				Sounds.Add(2);
			}
		}

		/// <summary>The view follows the cursor: its row is on screen after every move.</summary>
		private void FollowCursor()
		{
			if (!OnCell)
				return;
			int row = Cursor / Columns;
			if (row < RowTop)
				RowTop = row;
			else if (row >= RowTop + VisibleGridRows)
				RowTop = row - VisibleGridRows + 1;
			RowTop = Math.Clamp(RowTop, 0, MaxRowTop);
		}

		/// <summary>The tab LB / Q (-1) or RB / E (+1) goes to: wraps round the ends (as the header's arrows do).</summary>
		public int TabAfter(int delta) => Sections.Count == 0 ? 0 : ((SectionIndex + delta) % Sections.Count + Sections.Count) % Sections.Count;

		public string TabTitle(int delta) => Sections[TabAfter(delta)].Title;

		/// <summary>The hint's keys: the shoulder buttons while the player uses a controller, else Q and E.</summary>
		public string TabKey(int delta) => (PromptStyle.Device == PromptDevice.Both ? ControllerHint : PromptStyle.Device == PromptDevice.Pad) ? (delta < 0 ? "LB" : "RB") : (delta < 0 ? "Q" : "E");

		/// <summary>LB / RB (Q / E): the previous / next mod tab, wrapping; the cursor lands on its first boss and the list starts at the top.</summary>
		private void GoToTab(int delta)
		{
			if (!HasModSections)
				return;
			SectionIndex = TabAfter(delta);
			RowTop = 0;
			OnBars = false;
			Cursor = 0;
			OnHeader = Current.Stages.Count == 0;
			Sounds.Add(2);
		}

		private static int HeaderArrow(float x)
			=> x < GridLeft + HeaderArrowWidth ? -1 : x > GridRight - HeaderArrowWidth ? 1 : 0;

		private bool Point(float x, float y, bool click)
		{
			int cell = CellAt(x, y);
			if (cell >= 0)
			{
				if (OnBars || OnHeader || Cursor != cell) { OnBars = false; OnHeader = false; Cursor = cell; if (!click) Sounds.Add(2); }
				return true;
			}
			if (HeaderBox.Contains(x, y))
			{
				if (!OnHeader) { OnBars = false; OnHeader = true; if (!click) Sounds.Add(2); }
				return true;
			}
			int bar = BarAt(x, y);
			if (bar >= 0)
			{
				if (!OnBars || Cursor != bar) { OnBars = true; OnHeader = false; Cursor = bar; if (!click) Sounds.Add(2); }
				return true;
			}
			return false;
		}

		private void SwitchSection(int delta)
		{
			if (!HasModSections) return;
			SectionIndex = (SectionIndex + delta + Sections.Count) % Sections.Count;
			if (!OnBars && !OnHeader) Cursor = Math.Min(Cursor, Math.Max(0, Current.Stages.Count - 1));
			RowTop = 0;
			FollowCursor();
			Sounds.Add(2);
		}

		private void Move(int dx, int dy)
		{
			bool wasBars = OnBars, wasHeader = OnHeader;
			int was = Cursor, wasSection = SectionIndex;
			if (OnBars)
			{
				if (dy != 0) Cursor = (Cursor + dy + BarCount) % BarCount;
				else if (dx > 0)
				{
					OnBars = false;
					if (Current.Stages.Count == 0) OnHeader = true;
					else Cursor = Math.Min(Current.Stages.Count - 1, Math.Min(Rows - 1, RowTop + Cursor) * Columns);
				}
			}
			else if (OnHeader)
			{
				if (dx != 0) { SwitchSection(dx); return; }
				if (dy > 0 && Current.Stages.Count > 0) { OnHeader = false; Cursor = Math.Min(Current.Stages.Count - 1, RowTop * Columns); }
			}
			else
			{
				int n = Current.Stages.Count, row = Cursor / Columns, col = Cursor % Columns;
				if (dx < 0)
				{
					if (col == 0) { OnBars = true; Cursor = Math.Min(BarCount - 1, row - RowTop); }
					else Cursor--;
				}
				else if (dx > 0)
				{
					if (col < Columns - 1 && Cursor + 1 < n) Cursor++;
				}
				else if (dy < 0)
				{
					if (row == 0) OnHeader = true;
					else Cursor -= Columns;
				}
				else if (dy > 0)
				{
					int next = Cursor + Columns;
					if (next < n) Cursor = next;
					else if (row < Rows - 1) Cursor = n - 1;   // br-music-font: a short last row is reached from any column above it
				}
				FollowCursor();
			}
			if (wasBars != OnBars || wasHeader != OnHeader || was != Cursor || wasSection != SectionIndex)
				Sounds.Add(2);
		}

		private void ToggleMode()
		{
			Rules.Mode = Rules.Stamina ? BossRushMode.Stock : BossRushMode.Stamina;
			Sounds.Add(2);
		}

		private void Adjust(Rule rule, int delta)
		{
			if (rule == Rule.Lives) Rules.Stock += delta;
			else if (rule == Rule.Regain)
			{
				// the cycle All (-1), 0 (Off), 1 .. Lives, and around
				int next = Rules.Regain + delta;
				Rules.Regain = next < BossRushRules.RegainAll ? Rules.Stock : next > Rules.Stock ? BossRushRules.RegainAll : next;
			}
			Sounds.Add(2);
		}

		private void Pick()
		{
			if (OnHeader)
			{
				if (HasModSections) SwitchSection(1);
				return;
			}
			if (!OnBars)
			{
				Section sec = Current;
				if (Cursor >= 0 && Cursor < sec.Stages.Count)
				{
					if (!sec.Stages[Cursor].Available) { Sounds.Add(3); return; }
					sec.Selected[Cursor] = !sec.Selected[Cursor];
					Sounds.Add(2);
				}
				return;
			}
			switch ((Bar)Cursor)
			{
				case Bar.All:
					for (int i = 0; i < Current.Selected.Length; i++) Current.Selected[i] = Current.Stages[i].Available;
					Sounds.Add(2);
					break;
				case Bar.Clear:
					Array.Fill(Current.Selected, false);
					Sounds.Add(2);
					break;
				case Bar.Rules:
					CurrentPage = Page.Rules;
					Cursor = 0;
					Sounds.Add(1);
					break;
				default:
					if (SelectedCount == 0 || SpawnOnly && SelectedCount > MaxSpawnAtOnce) { Sounds.Add(3); return; }
					Started = true;
					Sounds.Add(1);
					break;
			}
		}

		// ---------------------------------------------------------------- hotfix-bossrush (item 4): the Rules and Songs pages

		private void StepPage(in BossMenuInput input)
		{
			bool confirm = input.Confirm;
			if (input.PointerMoved)
				PointRow(input.PointerX, input.PointerY, false);
			if (input.Click && PointRow(input.PointerX, input.PointerY, true))
				confirm = true;
			if (input.Up) MoveRow(-1);
			if (input.Down) MoveRow(1);
			if (input.Left || input.Right)
				ChangeRow(input.Right ? 1 : -1);
			if (confirm)
				PickRow();
			else if (input.Cancel)
				Back();
		}

		private bool PointRow(float x, float y, bool click)
		{
			int r = RowAt(x, y);
			if (r < 0)
				return false;
			if (Cursor != r)
			{
				Cursor = r;
				if (!click) Sounds.Add(2);
			}
			return true;
		}

		private void MoveRow(int dy)
		{
			int n = RowCount;
			if (n <= 0)
				return;
			int next = (Cursor + dy + n) % n;
			if (next == Cursor)
				return;
			Cursor = next;
			if (CurrentPage == Page.Songs)
				SongMenu.Scroll(Cursor);
			Sounds.Add(2);
		}

		/// <summary>Left / right: a rule changes (as on the old bars); on the songs page, a page of songs up or down (Custom Rules' lists do the same).</summary>
		private void ChangeRow(int delta)
		{
			if (CurrentPage == Page.Songs)
			{
				int next = Math.Clamp(Cursor + delta * MaxRows, 0, Math.Max(0, RowCount - 1));
				if (next == Cursor)
					return;
				Cursor = next;
				SongMenu.Scroll(Cursor);
				Sounds.Add(2);
				return;
			}
			switch ((Rule)Cursor)
			{
				case Rule.Mode: ToggleMode(); break;
				case Rule.Music: Rules.SmashMusicWins = !Rules.SmashMusicWins; Sounds.Add(2); break;
				case Rule.Lives:
				case Rule.Regain: Adjust((Rule)Cursor, delta); break;
				case Rule.Terraria: Rules.IncludeVanilla = !Rules.IncludeVanilla; Sounds.Add(2); break;
			}
		}

		private void PickRow()
		{
			if (CurrentPage == Page.Songs)
			{
				bool wasGroup = SongMenu.InGroup;
				SongMenu.Pick(Cursor);
				if (!wasGroup && SongMenu.InGroup)
				{
					Cursor = 0;
					SongMenu.Scroll(0);
					Sounds.Add(1);
				}
				else
					Sounds.Add(SongMenu.Refused ? 3 : 2);
				return;
			}
			switch ((Rule)Cursor)
			{
				case Rule.Mode: ToggleMode(); break;
				case Rule.Music: Rules.SmashMusicWins = !Rules.SmashMusicWins; Sounds.Add(2); break;
				case Rule.Songs:
					CurrentPage = Page.Songs;
					Cursor = SongMenu.OpenList(true);
					Sounds.Add(1);
					break;
				case Rule.Lives:
				case Rule.Regain: Adjust((Rule)Cursor, 1); break;
				default: Rules.IncludeVanilla = !Rules.IncludeVanilla; Sounds.Add(2); break;
			}
		}

		/// <summary>
		/// B / Escape: one page back (a song series to its list, the songs page to the rules, the rules to the main page, on the bar
		/// that opened them); on the main page the screen is left (<see cref="WentBack"/>, true is returned).
		/// </summary>
		public bool Back()
		{
			Sounds.Add(0);
			switch (CurrentPage)
			{
				case Page.Songs:
					if (SongMenu.BackToGroups(out int groupCursor))
						Cursor = groupCursor;
					else
					{
						CurrentPage = Page.Rules;
						Cursor = (int)Rule.Songs;
					}
					return false;
				case Page.Rules:
					CurrentPage = Page.Main;
					OnBars = true;
					OnHeader = false;
					Cursor = (int)Bar.Rules;
					return false;
				default:
					WentBack = true;
					return true;
			}
		}
	}
}
