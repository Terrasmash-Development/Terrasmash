// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>The rows of the Terrasmash pause menu's first page, in order.</summary>
	public enum PauseEntry
	{
		MainScreen = 0,
		CharacterSelect = 1,
		FastAnchor = 2,
		BossFightHere = 3,
		MeleeSettings = 4,
		Cheats = 5,
		/// <summary>The last row: Terraria's own Save &amp; Exit (the world and the character are saved, back to the title screen).</summary>
		SaveAndExit = 6,
	}

	/// <summary>The pages of the pause menu.</summary>
	public enum PausePage
	{
		Main = 0,
		MeleeSettings = 1,
		Cheats = 2,
	}

	/// <summary>What the host does once the menu closed and every button that closed it is up.</summary>
	public enum PauseAction
	{
		None,
		/// <summary>B on the first page, Select / G, Start or Escape: the match goes on.</summary>
		Resume,
		/// <summary>The Terrasmash Main Menu (the same transaction as Main menu's Yes: AnchorFlow, then the fight ends).</summary>
		MainScreen,
		/// <summary>Melee's character screen in the match's mode, with the match's ports and picks (then the fight ends).</summary>
		CharacterSelect,
		/// <summary>The Fast anchor key's toggle (place the arena anchor at the feet, or remove the one placed).</summary>
		FastAnchor,
		/// <summary>The Boss Rush boss picker without the stage select; its Start begins the fight where the player stands.</summary>
		BossFightHere,
		/// <summary>Terraria's own Save &amp; Exit (WorldGen.SaveAndQuit with the vanilla steps around it): the world is saved and the title screen comes up.</summary>
		SaveAndExit,
	}

	/// <summary>
	/// The jobs the host does for each <see cref="PauseAction"/> once the menu is closed and its buttons are up, as delegates (the host, PauseMenuSystem, gives Terraria's
	/// calls; the tests give counters). <see cref="Run"/> calls exactly one of them: the one of the action, once; None calls none.
	/// </summary>
	public sealed class PauseActionHooks
	{
		public Action MainScreen, CharacterSelect, FastAnchor, BossFightHere, SaveAndExit, Resumed;

		/// <summary>Runs the action's job. True when a job ran (None runs nothing).</summary>
		public bool Run(PauseAction action)
		{
			Action job = action switch
			{
				PauseAction.MainScreen => MainScreen,
				PauseAction.CharacterSelect => CharacterSelect,
				PauseAction.FastAnchor => FastAnchor,
				PauseAction.BossFightHere => BossFightHere,
				PauseAction.SaveAndExit => SaveAndExit,
				PauseAction.Resume => Resumed,
				_ => null,
			};
			job?.Invoke();
			return job != null;
		}
	}

	/// <summary>One frame of the pause menu's input: held buttons (the menu makes the edges), plus the mouse from the drawing.</summary>
	public struct PauseMenuInput
	{
		public bool Focus;
		public bool Up, Down, Left, Right, Confirm, Cancel;
		/// <summary>Select of the owner's controller, or G: closes the menu from any page.</summary>
		public bool Toggle;
		/// <summary>The owner's Start: closes the menu from any page, as Melee's START leaves its pause.</summary>
		public bool Start;
		/// <summary>The row under the mouse on the page on screen (-1 none), from the drawing.</summary>
		public int Hovered;
		/// <summary>The mouse has not moved since the last frame: the row under it, if it changed, changed because the page did.</summary>
		public bool MouseStill;
		/// <summary>A left (+1) or right (-1) click on <see cref="Hovered"/> this frame, 0 none.</summary>
		public int Click;
		/// <summary>The wheel's notches this frame (+ = up).</summary>
		public int Wheel;
	}

	/// <summary>A page of option rows (Melee settings, Cheats). The host binds them to the config pages (PauseConfigRows).</summary>
	public interface IPauseRows
	{
		int Count { get; }
		/// <summary>A section title (the config page's name): drawn, never selected.</summary>
		bool IsHeader(int row);
		string Label(int row);
		string Value(int row);
		string Description(int row);
		/// <summary>Steps the option (left -1, right / A / a click +1, a right click -1). False when nothing changed.</summary>
		bool Adjust(int row, int delta);
	}

	/// <summary>
	/// The Terrasmash pause menu as a state machine (Terraria-free; the host is PauseMenuSystem). G or a Select tap opens it while
	/// a fighter plays (Main menu button behavior = Pause menu, the default) and the world pauses as with Melee's START.
	/// First page: Main screen, Back to character selection, Fast anchor, Start boss fight here, Melee settings, Cheats, Save and exit.
	/// Up / down choose (held: Melee's repeat, 20 frames then every 4), A / Enter / a click pick, B / Escape one page back
	/// (from the first page: resume), Select / G / Start close it from any page. On an option page left / right (and A, a click)
	/// change the highlighted option; the host saves a page's changes the way the Mod Configuration screen does when the page is
	/// left (<see cref="PageLeft"/>). An entry the host refuses (<see cref="Refusal"/>) stays on screen, dimmed, with the reason
	/// as its description, and A on it is the error sound. Every press is an edge: what is held when the menu opens, or when the
	/// window's focus comes back, counts only once released.
	/// </summary>
	public sealed class PauseMenu
	{
		/// <summary>Frames a direction is held before it repeats, and between repeats (Melee's menu cursor: 0x14 then 4).</summary>
		public const int RepeatDelay = 20, RepeatEvery = 4;

		/// <summary>Option rows on screen at once (the option pages scroll; the first page has seven rows).</summary>
		public const int VisibleRows = 9;

		public const int EntryCount = 7;

		/// <summary>The first page's rows (English, visible), in <see cref="PauseEntry"/> order.</summary>
		public static readonly string[] EntryLabels =
		{
			"Main screen", "Back to character selection", "Fast anchor", "Start boss fight here", "Melee settings", "Cheats", "Save and exit",
		};

		/// <summary>The one-line description of each first-page row (English, visible).</summary>
		public static readonly string[] EntryDescriptions =
		{
			"Go back to the Terrasmash Main Menu. The fight in progress ends.",
			"Go back to Melee's character screen with the same players. The fight in progress ends.",
			"Place the arena anchor at your feet, or remove the one placed (the Fast anchor key).",
			"Choose bosses as in Boss Rush. In Terrasmash they simply appear around you; in the other modes a Boss Rush starts on this arena.",
			"The Melee options of the General pages of Mod Configuration.",
			"Infinite air jumps and immunity to everything.",
			"Save the world and your character and go back to Terraria's title screen, as Terraria's own Save & Exit does. The fight in progress ends.",
		};

		public const string MainTitle = "Pause";

		/// <summary>
		/// User rule (2026-10-22): Fast anchor and Cheats work only in Terrasmash. In Melee's original modes (and Boss Rush) the host
		/// refuses both rows: dimmed, not selectable, with this reason ("Not now: only in Terrasmash mode."). Null = the mode allows it.
		/// </summary>
		public static string ModeRefusal(PauseEntry e, TerrasmashMode mode)
			=> e == PauseEntry.FastAnchor || e == PauseEntry.Cheats ? TerrasmashModes.TerrasmashOnlyRefusal(mode) : null;

		public PausePage Page { get; private set; }

		/// <summary>The highlighted row of the page on screen.</summary>
		public int Cursor { get; private set; }

		/// <summary>The first row on screen (the option pages scroll).</summary>
		public int Top { get; private set; }

		public bool Finished { get; private set; }

		/// <summary>Set when <see cref="Finished"/>.</summary>
		public PauseAction Action { get; private set; }

		/// <summary>The option page left in this frame (the host saves its changes), else null.</summary>
		public PausePage? PageLeft { get; private set; }

		/// <summary>The port (0..3) whose controller opened the menu; only it drives the menu.</summary>
		public int OwnerPort { get; }

		/// <summary>Sounds this frame asked for: 0 back, 1 forward, 2 move, 3 error.</summary>
		public readonly List<int> Sounds = new();

		private readonly IPauseRows _settings, _cheats;
		private readonly Func<PauseEntry, string> _refusal;
		// Held when the menu opens (the G or Select that opened it): nothing counts until released.
		private bool _prevUp = true, _prevDown = true, _prevLeft = true, _prevRight = true, _prevConfirm = true, _prevCancel = true,
			_prevToggle = true, _prevStart = true;
		private int _holdDir, _holdFrames;
		// The directions pressed since the menu opened (or the focus came back): only these repeat while held.
		private bool _repUp, _repDown, _repLeft, _repRight;
		private bool _wheeled;   // the wheel scrolled the page in the last frame: the row it brought under the mouse is the mouse's choice
		private int _mainCursor;

		/// <param name="refusal">Why an entry cannot be used now (null = it can); read every frame (the facts change while open).</param>
		public PauseMenu(int ownerPort, IPauseRows settings, IPauseRows cheats, Func<PauseEntry, string> refusal, PauseEntry start = PauseEntry.MainScreen)
		{
			OwnerPort = Math.Clamp(ownerPort, 0, 3);
			_settings = settings;
			_cheats = cheats;
			_refusal = refusal;
			Page = PausePage.Main;
			Cursor = _mainCursor = Math.Clamp((int)start, 0, EntryCount - 1);
		}

		/// <summary>The rows of the option page on screen (null on the first page).</summary>
		public IPauseRows Rows => Page switch
		{
			PausePage.MeleeSettings => _settings,
			PausePage.Cheats => _cheats,
			_ => null,
		};

		public int RowCount => Page == PausePage.Main ? EntryCount : Rows?.Count ?? 0;

		/// <summary>Rows drawn from <see cref="Top"/>.</summary>
		public int VisibleRowCount => Math.Min(Page == PausePage.Main ? EntryCount : VisibleRows, RowCount - Top);

		public string Title => Page switch
		{
			PausePage.MeleeSettings => EntryLabels[(int)PauseEntry.MeleeSettings],
			PausePage.Cheats => EntryLabels[(int)PauseEntry.Cheats],
			_ => MainTitle,
		};

		public bool IsHeader(int row) => Page != PausePage.Main && Rows != null && row >= 0 && row < Rows.Count && Rows.IsHeader(row);

		/// <summary>Why a first-page entry is not available now, or null.</summary>
		public string Refusal(PauseEntry e) => _refusal?.Invoke(e);

		/// <summary>A row the player can use now (first page: not refused; option pages: not a header).</summary>
		public bool Enabled(int row) => Page == PausePage.Main ? row >= 0 && row < EntryCount && Refusal((PauseEntry)row) == null : !IsHeader(row);

		public string Label(int row) => Page == PausePage.Main ? (row >= 0 && row < EntryCount ? EntryLabels[row] : "") : Rows?.Label(row) ?? "";

		/// <summary>The value drawn at the right of an option row (null on the first page and on headers).</summary>
		public string Value(int row) => Page == PausePage.Main || IsHeader(row) ? null : Rows?.Value(row);

		/// <summary>The description line of the highlighted row (a refused entry says why).</summary>
		public string Description
		{
			get
			{
				if (Page != PausePage.Main)
					return Rows == null || Cursor < 0 || Cursor >= Rows.Count ? "" : Rows.Description(Cursor) ?? "";
				string why = Refusal((PauseEntry)Cursor);
				return why != null ? "Not now: " + why + "." : EntryDescriptions[Cursor];
			}
		}

		public void Step(in PauseMenuInput input)
		{
			Sounds.Clear();
			PageLeft = null;
			if (Finished)
				return;
			if (!input.Focus)
			{
				// Without the window's focus nothing is a press: whatever is held when it comes back must be released first.
				_prevUp = _prevDown = _prevLeft = _prevRight = _prevConfirm = _prevCancel = _prevToggle = _prevStart = true;
				_repUp = _repDown = _repLeft = _repRight = _wheeled = false;
				_holdDir = 0;
				return;
			}
			bool up = input.Up && !_prevUp, down = input.Down && !_prevDown;
			bool left = input.Left && !_prevLeft, right = input.Right && !_prevRight;
			bool confirm = input.Confirm && !_prevConfirm, cancel = input.Cancel && !_prevCancel;
			bool toggle = input.Toggle && !_prevToggle, start = input.Start && !_prevStart;
			_prevUp = input.Up; _prevDown = input.Down; _prevLeft = input.Left; _prevRight = input.Right;
			_prevConfirm = input.Confirm; _prevCancel = input.Cancel; _prevToggle = input.Toggle; _prevStart = input.Start;

			if (toggle || start)
			{
				Close(PauseAction.Resume, 0);
				return;
			}

			// Hold-to-repeat: up / down everywhere, left / right on the option pages.
			_repUp = input.Up && (_repUp || up); _repDown = input.Down && (_repDown || down);
			_repLeft = input.Left && (_repLeft || left); _repRight = input.Right && (_repRight || right);
			int dir = _repUp ? -1 : _repDown ? 1 : 0;
			int hdir = _repLeft ? -1 : _repRight ? 1 : 0;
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

			bool wheeled = _wheeled;
			int top = Top;
			if (input.Wheel != 0)
				ScrollView(-input.Wheel);
			_wheeled = Top != top;   // Hovered is still the row before this scroll
			// The mouse: the row it moves on is highlighted (a still mouse never fights the keyboard or the controller).
			if ((!input.MouseStill || wheeled) && !_wheeled && ValidRow(input.Hovered) && !IsHeader(input.Hovered) && input.Hovered != Cursor)
			{
				Cursor = input.Hovered;
				Sounds.Add(2);
			}
			if (up) Move(-1);
			if (down) Move(1);
			if (input.Click != 0 && ValidRow(input.Hovered) && !IsHeader(input.Hovered))
			{
				Cursor = input.Hovered;
				if (Page == PausePage.Main)
				{
					if (input.Click > 0)
						confirm = true;
				}
				else
					Adjust(input.Click);
			}
			if (Page != PausePage.Main && (left || right))
				Adjust(right ? 1 : -1);
			if (confirm)
				Pick();
			else if (cancel)
				Back();
		}

		/// <summary>Escape from the keyboard: the menu closes from any page (an option page's changes are saved).</summary>
		public void Leave()
		{
			Sounds.Clear();
			PageLeft = null;
			if (!Finished)
				Close(PauseAction.Resume, 0);
		}

		private bool ValidRow(int row) => row >= 0 && row < RowCount;

		private void Move(int dir)
		{
			int n = RowCount;
			if (n <= 0)
				return;
			int was = Cursor;
			for (int k = 1; k <= n; k++)
			{
				int next = ((Cursor + dir * k) % n + n) % n;
				if (!IsHeader(next))
				{
					Cursor = next;
					break;
				}
			}
			FollowCursor();
			if (Cursor != was)
				Sounds.Add(2);
		}

		/// <summary>The view follows the cursor; the first row of a section brings its title on screen with it.</summary>
		private void FollowCursor()
		{
			if (Page == PausePage.Main)
			{
				Top = 0;
				return;
			}
			if (Cursor < Top)
				Top = Cursor;
			if (Cursor == Top && Top > 0 && IsHeader(Top - 1))
				Top--;
			if (Cursor >= Top + VisibleRows)
				Top = Cursor - VisibleRows + 1;
			Top = Math.Clamp(Top, 0, Math.Max(0, RowCount - VisibleRows));
		}

		/// <summary>The wheel moves the view by rows; the cursor stays on screen.</summary>
		private void ScrollView(int rows)
		{
			if (Page == PausePage.Main)
				return;
			int top = Math.Clamp(Top + rows, 0, Math.Max(0, RowCount - VisibleRows));
			if (top == Top)
				return;
			Top = top;
			if (Cursor < Top || Cursor >= Top + VisibleRows)
			{
				int target = Math.Clamp(Cursor, Top, Top + VisibleRows - 1);
				int step = target <= Cursor ? -1 : 1;
				for (int r = target; r >= Top && r < Top + VisibleRows && r < RowCount; r += step)
					if (!IsHeader(r)) { Cursor = r; break; }
				// a page of headers only cannot happen (a page without options is refused), so Cursor is on an option here
				Sounds.Add(2);
			}
		}

		private void Adjust(int delta)
		{
			IPauseRows rows = Rows;
			if (rows == null || IsHeader(Cursor))
				return;
			Sounds.Add(rows.Adjust(Cursor, delta) ? 2 : 3);
		}

		private void Pick()
		{
			if (Page != PausePage.Main)
			{
				Adjust(1);
				return;
			}
			var entry = (PauseEntry)Cursor;
			if (Refusal(entry) != null)
			{
				Sounds.Add(3);
				return;
			}
			switch (entry)
			{
				case PauseEntry.MeleeSettings:
				case PauseEntry.Cheats:
					OpenPage(entry == PauseEntry.MeleeSettings ? PausePage.MeleeSettings : PausePage.Cheats);
					return;
				case PauseEntry.MainScreen:
					Close(PauseAction.MainScreen, 1);
					return;
				case PauseEntry.CharacterSelect:
					Close(PauseAction.CharacterSelect, 1);
					return;
				case PauseEntry.FastAnchor:
					Close(PauseAction.FastAnchor, 1);
					return;
				case PauseEntry.SaveAndExit:
					Close(PauseAction.SaveAndExit, 1);
					return;
				default:
					Close(PauseAction.BossFightHere, 1);
					return;
			}
		}

		private void OpenPage(PausePage page)
		{
			_mainCursor = Cursor;
			IPauseRows rows = page == PausePage.MeleeSettings ? _settings : _cheats;
			int first = -1;
			for (int r = 0; rows != null && r < rows.Count; r++)
				if (!rows.IsHeader(r)) { first = r; break; }
			if (first < 0)
			{
				Sounds.Add(3);   // nothing to show (the host refuses such a page anyway)
				return;
			}
			Page = page;
			_wheeled = false;
			Top = 0;
			Cursor = first;
			FollowCursor();
			Sounds.Add(1);
		}

		/// <summary>B: an option page goes back to the first page on its entry; on the first page the menu closes (resume).</summary>
		private void Back()
		{
			if (Page == PausePage.Main)
			{
				Close(PauseAction.Resume, 0);
				return;
			}
			PageLeft = Page;
			Page = PausePage.Main;
			_wheeled = false;
			Top = 0;
			Cursor = _mainCursor;
			Sounds.Add(0);
		}

		private void Close(PauseAction action, int sound)
		{
			if (Page != PausePage.Main)
				PageLeft = Page;   // the host saves that page before anything else happens
			Finished = true;
			Action = action;
			Sounds.Add(sound);
		}
	}

	/// <summary>
	/// After the menu closed: the world stays paused until every button that could have closed it is seen up, with the window's
	/// focus, however long that takes (the AnchorFlow rule: a held button never reaches the fighter or the next screen).
	/// </summary>
	public struct PauseReleaseGuard
	{
		/// <summary>Frames counted with focus (the host shows "release the buttons" after <see cref="AnchorFlow.ReleaseHintFrames"/>).</summary>
		public int Frames;

		/// <summary>True once everything is up (with focus): the host runs the menu's action now.</summary>
		public bool Step(bool anyHeld, bool focus)
		{
			if (!focus)
				return false;
			Frames++;
			return !anyHeld;
		}
	}

	/// <summary>
	/// The value steps of the option pages (Terraria-free): what one press of left / right does to a value of a config page,
	/// with the limits tModLoader's own config screen uses when a member has no [Range] / [Increment]
	/// (floats 0..1 by 0.01, integers 0..100 by 1).
	/// </summary>
	public static class PauseOptionValues
	{
		public const float FloatMin = 0f, FloatMax = 1f, FloatStep = 0.01f;
		public const int IntMin = 0, IntMax = 100, IntStep = 1;

		/// <summary>The kinds of member an option page can edit with left / right. Text (folders, file names) is left out.</summary>
		public static bool Editable(Type t) => t == typeof(bool) || t == typeof(int) || t == typeof(float) || t == typeof(double) || (t != null && t.IsEnum);

		/// <summary>The next value: a bool flips, an enum steps through its values (wrapping), a number moves by its step inside its range.</summary>
		public static object Step(Type t, object current, int delta, object min = null, object max = null, object increment = null)
		{
			if (t == typeof(bool))
				return !(current is bool b && b);
			if (t.IsEnum)
				return CycleEnum(t, current, delta);
			if (t == typeof(int))
			{
				int lo = ToInt(min, IntMin), hi = ToInt(max, IntMax), step = Math.Max(1, Math.Abs(ToInt(increment, IntStep)));
				return StepInt(current is int i ? i : lo, delta, step, lo, hi);
			}
			if (t == typeof(float) || t == typeof(double))
			{
				float lo = ToFloat(min, FloatMin), hi = ToFloat(max, FloatMax), step = Math.Abs(ToFloat(increment, FloatStep));
				float v = current is float f ? f : current is double d ? (float)d : lo;
				float next = StepFloat(v, delta, step, lo, hi);
				return t == typeof(double) ? (object)(double)next : next;
			}
			return current;
		}

		public static int StepInt(int v, int delta, int step, int min, int max)
		{
			if (max < min) (min, max) = (max, min);
			long next = (long)v + (long)delta * Math.Max(1, step);
			return (int)Math.Clamp(next, min, max);
		}

		/// <summary>On the grid of <paramref name="step"/> from <paramref name="min"/> (a value between two marks goes to the next one), clamped.</summary>
		public static float StepFloat(float v, int delta, float step, float min, float max)
		{
			if (max < min) (min, max) = (max, min);
			if (!(step > 0f) || float.IsNaN(step))
				step = FloatStep;
			if (!float.IsFinite(v))
				v = min;
			double marks = (v - min) / (double)step;
			double nearest = Math.Round(marks);
			double from = Math.Abs(marks - nearest) < 1e-4 ? nearest : delta > 0 ? Math.Floor(marks) : Math.Ceiling(marks);
			double next = min + (from + delta) * step;
			next = Math.Clamp(next, min, max);
			return (float)Math.Round(next, 4);
		}

		public static object CycleEnum(Type t, object current, int delta)
		{
			Array values = Enum.GetValues(t);
			int n = values.Length;
			if (n == 0)
				return current;
			int at = -1;
			for (int i = 0; i < n; i++)
				if (Equals(values.GetValue(i), current)) { at = i; break; }
			int next = at < 0 ? 0 : ((at + Math.Sign(delta == 0 ? 1 : delta)) % n + n) % n;
			return values.GetValue(next);
		}

		/// <summary>
		/// The header of a page in "Melee settings", from the page's display name: "1. General - Camera" is "Camera" (the text after the
		/// group), and a page that has no group, "3. Experimental", is "Experimental" (only the number in front goes).
		/// </summary>
		public static string PageTitle(string displayName)
		{
			if (string.IsNullOrWhiteSpace(displayName))
				return "";
			string name = displayName.Trim();
			int dash = name.IndexOf(" - ", StringComparison.Ordinal);
			if (dash >= 0)
				return name.Substring(dash + 3).Trim();
			int dot = name.IndexOf(". ", StringComparison.Ordinal);
			if (dot > 0 && dot <= 2)
			{
				bool number = true;
				for (int i = 0; i < dot; i++)
					number &= char.IsDigit(name[i]);
				if (number && name.Length > dot + 2)
					return name.Substring(dot + 2).Trim();
			}
			return name;
		}

		/// <summary>How a value is written at the right of its row: On / Off, a number without trailing zeros, an enum's name.</summary>
		public static string Format(object v) => v switch
		{
			null => "",
			bool b => b ? "On" : "Off",
			float f => f.ToString("0.##", CultureInfo.InvariantCulture),
			double d => d.ToString("0.##", CultureInfo.InvariantCulture),
			int i => i.ToString(CultureInfo.InvariantCulture),
			_ => v.ToString(),
		};

		private static int ToInt(object o, int fallback) => o switch
		{
			int i => i,
			long l => (int)l,
			float f => (int)Math.Round(f),
			double d => (int)Math.Round(d),
			_ => fallback,
		};

		private static float ToFloat(object o, float fallback) => o switch
		{
			float f => f,
			double d => (float)d,
			int i => i,
			long l => l,
			_ => fallback,
		};
	}
}
