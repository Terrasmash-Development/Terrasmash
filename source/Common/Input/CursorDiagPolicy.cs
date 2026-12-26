// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Text;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// One reading of everything that decides which cursor marks Terraria draws (CursorDiagSystem fills it just before the "Vanilla: Cursor" layer;
	/// a plain struct, so reading it allocates nothing).
	/// </summary>
	public struct CursorSnapshot
	{
		/// <summary>The local player is the Terrarian (Terraria's own player).</summary>
		public bool Terrarian;
		/// <summary>PlayerInput.UsingGamepad: XBoxGamepad and XBoxGamepadUI both (the last input is a controller).</summary>
		public bool UsingGamepad;
		/// <summary>PlayerInput.UsingGamepadUI: the controller is navigating a menu.</summary>
		public bool UsingGamepadUI;
		/// <summary>PlayerInput.CurrentInputMode by name (an array lookup, not a ToString).</summary>
		public string Mode;
		/// <summary>Main.SmartCursorIsUsed and the two preferences it chooses from (Main.SmartCursorWanted_Mouse / _GamePad).</summary>
		public bool SmartCursorUsed, SmartWantMouse, SmartWantPad;
		/// <summary>PlayerInput.SettingsForUI.ShowGamepadCursor.</summary>
		public bool ShowGamepadCursor;
		/// <summary>Main.mouseX / Y when the cursor layer is about to draw (UI space).</summary>
		public int MouseX, MouseY;
		/// <summary>PlayerInput.MouseX / Y, the processed position the gamepad also writes.</summary>
		public int InputMouseX, InputMouseY;
		/// <summary>PlayerInput.MouseInfo.X / Y, the physical mouse.</summary>
		public int RawMouseX, RawMouseY;
		/// <summary>PlayerInput.smartSelectPointer.GetPointerPosition(): where the gamepad's smart pointer is.</summary>
		public float SmartX, SmartY;
		public float Zoom, UiScale;
		public int ScreenW, ScreenH;
		/// <summary>Main.playerInventory, Main.inFancyUI, Main.ingameOptionsWindow.</summary>
		public bool Inventory, FancyUi, OptionsWindow;

		public float Distance
		{
			get
			{
				float dx = MouseX - SmartX, dy = MouseY - SmartY;
				return MathF.Sqrt(dx * dx + dy * dy);
			}
		}

		/// <summary>
		/// Vanilla's Main.DrawCursor draws a second mark when Smart Cursor is in use and the smart pointer is at least one pixel from Main.mouseX / Y:
		/// Cursors[17] at the original mouse position and Cursors[13] at the pointer (Sol's reading of the IL, INVESTIGACION_SOL_DOBLE_CURSOR_20261023).
		/// </summary>
		public bool SecondMark => SmartCursorUsed && Distance >= 1f;   // cd-second
	}

	/// <summary>
	/// When the "[cursor]" line is written (2026-10-23, the user: with a controller the Terrarian keeps a second cursor mark frozen where the mouse was).
	/// Only while the local player is the Terrarian and the last input is a controller. A line when the state changes meaningfully (a flag, the
	/// input mode, the zoom, a menu; or Main.mouseX / Y moves a long way), at most every <see cref="MinGapMs"/>; and, while vanilla would draw two
	/// marks, one line every <see cref="HeartbeatMs"/> whatever happens, so a frozen mouse position shows as the same numbers line after line (and one every
	/// <see cref="QuietBeatMs"/> in the single-mark state). A line when the spell ends. Allocation free: a struct in, an enum out; the text is built only when a line is due.
	/// </summary>
	public sealed class CursorDiagPolicy
	{
		public enum Reason { None, Enter, Change, MouseMoved, Heartbeat, Leave }

		public const long MinGapMs = 250;
		public const long HeartbeatMs = 3000;
		/// <summary>One line this often even when only one mark would be drawn, so the state at the moment the user sees two marks is on record whatever the model says.</summary>
		public const long QuietBeatMs = 20000;
		public const int MouseMovePx = 24;
		public const long MouseMoveGapMs = 1500;
		public const float ZoomEpsilon = 0.001f;

		private bool _active, _haveLast;
		private CursorSnapshot _last;
		private long _lastMs;

		public void Reset()
		{
			_active = _haveLast = false;
			_lastMs = 0;
			_last = default;
		}

		private static bool SameState(in CursorSnapshot a, in CursorSnapshot b)
			=> a.Terrarian == b.Terrarian && a.UsingGamepad == b.UsingGamepad && a.UsingGamepadUI == b.UsingGamepadUI
			   && string.Equals(a.Mode, b.Mode, StringComparison.Ordinal)
			   && a.SmartCursorUsed == b.SmartCursorUsed && a.SmartWantMouse == b.SmartWantMouse && a.SmartWantPad == b.SmartWantPad
			   && a.ShowGamepadCursor == b.ShowGamepadCursor && a.SecondMark == b.SecondMark
			   && MathF.Abs(a.Zoom - b.Zoom) < ZoomEpsilon && MathF.Abs(a.UiScale - b.UiScale) < ZoomEpsilon
			   && a.ScreenW == b.ScreenW && a.ScreenH == b.ScreenH
			   && a.Inventory == b.Inventory && a.FancyUi == b.FancyUi && a.OptionsWindow == b.OptionsWindow;

		/// <summary>One look at the cursor state. <paramref name="nowMs"/> is a monotonic clock in milliseconds.</summary>
		public Reason Step(in CursorSnapshot s, long nowMs)
		{
			bool active = s.Terrarian && s.UsingGamepad;   // cd-active
			if (!active)
			{
				if (!_active)
					return Reason.None;
				_active = false;
				if (nowMs - _lastMs < MinGapMs)   // cd-leave
					return Reason.None;   // too soon after the last line: a flapping input writes neither the leave nor the enter
				_last = s;
				_lastMs = nowMs;
				_haveLast = true;
				return Reason.Leave;
			}
			if (!_active)
			{
				if (_haveLast && nowMs - _lastMs < MinGapMs)   // cd-enter-gap
					return Reason.None;   // flapping between pad and mouse: try again once the gap has passed
				_active = true;
				_haveLast = true;
				_last = s;
				_lastMs = nowMs;
				return Reason.Enter;
			}
			long gap = nowMs - _lastMs;
			Reason reason = Reason.None;
			if (gap >= MinGapMs && !SameState(in s, in _last))   // cd-gap
				reason = Reason.Change;
			else if (s.SecondMark && gap >= HeartbeatMs)   // cd-heartbeat
				reason = Reason.Heartbeat;
			else if (gap >= MouseMoveGapMs && (Math.Abs(s.MouseX - _last.MouseX) >= MouseMovePx || Math.Abs(s.MouseY - _last.MouseY) >= MouseMovePx))   // cd-move
				reason = Reason.MouseMoved;
			else if (gap >= QuietBeatMs)   // cd-quiet
				reason = Reason.Heartbeat;
			if (reason == Reason.None)
				return Reason.None;
			_last = s;
			_lastMs = nowMs;
			return reason;
		}
	}

	/// <summary>The text of a "[cursor]" line.</summary>
	public static class CursorDiagFormat
	{
		private static CultureInfo C => CultureInfo.InvariantCulture;

		private static string Name(CursorDiagPolicy.Reason r) => r switch
		{
			CursorDiagPolicy.Reason.Enter => "enter",
			CursorDiagPolicy.Reason.Change => "change",
			CursorDiagPolicy.Reason.MouseMoved => "mouse-moved",
			CursorDiagPolicy.Reason.Heartbeat => "heartbeat",
			CursorDiagPolicy.Reason.Leave => "leave",
			_ => "none",
		};

		public static string Line(in CursorSnapshot s, CursorDiagPolicy.Reason reason, uint frame)
		{
			var sb = new StringBuilder(420);
			sb.Append("[cursor] ").Append(Name(reason)).Append(" f=").Append(frame.ToString(C));
			sb.Append(" terrarian=").Append(s.Terrarian ? "True" : "False").Append(" pad=").Append(s.UsingGamepad ? "True" : "False").Append(" padUI=").Append(s.UsingGamepadUI ? "True" : "False");
			sb.Append(" mode=").Append(s.Mode ?? "?");
			sb.Append(" mouse=(").Append(s.MouseX.ToString(C)).Append(',').Append(s.MouseY.ToString(C)).Append(')');
			sb.Append(" input=(").Append(s.InputMouseX.ToString(C)).Append(',').Append(s.InputMouseY.ToString(C)).Append(')');
			sb.Append(" raw=(").Append(s.RawMouseX.ToString(C)).Append(',').Append(s.RawMouseY.ToString(C)).Append(')');
			sb.Append(" smart=(").Append(s.SmartX.ToString("0.0", C)).Append(',').Append(s.SmartY.ToString("0.0", C)).Append(')');
			sb.Append(" dist=").Append(s.Distance.ToString("0.0", C));
			bool second = s.SecondMark;
			sb.Append(" second=").Append(second ? "True" : "False");
			if (second)
				sb.Append(" marks=17@(").Append(s.MouseX.ToString(C)).Append(',').Append(s.MouseY.ToString(C)).Append(")+13@(")
					.Append(MathF.Round(s.SmartX).ToString("0", C)).Append(',').Append(MathF.Round(s.SmartY).ToString("0", C)).Append(')');
			else
				sb.Append(" marks=1");
			sb.Append(" smartUsed=").Append(s.SmartCursorUsed ? "True" : "False");
			sb.Append(" wants=mouse:").Append(s.SmartWantMouse ? "True" : "False").Append(",pad:").Append(s.SmartWantPad ? "True" : "False");
			sb.Append(" padCursor=").Append(s.ShowGamepadCursor ? "True" : "False");
			sb.Append(" zoom=").Append(s.Zoom.ToString("0.00", C)).Append(" ui=").Append(s.UiScale.ToString("0.00", C));
			sb.Append(" screen=").Append(s.ScreenW.ToString(C)).Append('x').Append(s.ScreenH.ToString(C));
			sb.Append(" menu=inv:").Append(s.Inventory ? "True" : "False").Append(",fancy:").Append(s.FancyUi ? "True" : "False").Append(",opts:").Append(s.OptionsWindow ? "True" : "False");
			return sb.ToString();
		}
	}
}
