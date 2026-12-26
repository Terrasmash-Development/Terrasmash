// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// controllers-screen (the user's rule, 2026-10-23): with the keyboard and the mouse, Melee's hand is the mouse cursor in the Melee menus,
	/// but ONLY after the mouse really moved: a player who only uses a controller never sees it, and a click without a move does not show it
	/// either (round 2, Sol S4). It hides again as soon as a controller is used, and after <see cref="IdleHideMs"/> without the mouse moving.
	/// Every change of screen or menu (<see cref="SetScreen"/>) starts over hidden. A window without the focus shows no hand; the first look
	/// after the focus comes back, or after a change of screen, only records where the mouse is. Pure (the host gives it the mouse, the
	/// controllers' use, the screen and a clock).
	/// </summary>
	public sealed class MouseHandPolicy
	{
		/// <summary>A move of at least this many pixels (from where the mouse was last taken as still) is a real move (the device tracker's 3 px).</summary>
		public const int MovePixels = InputDeviceTracker.MouseMovePixels;

		/// <summary>The hand hides after this long without a move or a click.</summary>
		public const long IdleHideMs = 4000;

		public bool Visible { get; private set; }

		/// <summary>The mouse, in backbuffer pixels (where the fingertip goes).</summary>
		public int X { get; private set; }
		public int Y { get; private set; }

		private bool _known;
		private int _anchorX, _anchorY, _screen = int.MinValue;
		private long _lastMs;

		public void Reset()
		{
			Visible = false;
			_known = false;
		}

		/// <summary>The screen or menu now (any number that changes when it changes): a change starts the hand over, hidden.</summary>
		public void SetScreen(int screen)
		{
			if (screen == _screen)
				return;
			_screen = screen;
			Reset(); // hand-screen
		}

		/// <param name="padUsed">A controller showed new input this frame (<see cref="PadUseWatch"/>).</param>
		public void Step(int mouseX, int mouseY, bool padUsed, bool focused, long nowMs)
		{
			if (!focused)
			{
				Visible = false; // hand-focus
				_known = false;
				return;
			}
			X = mouseX;
			Y = mouseY;
			if (!_known)
			{
				// the first look (a menu opening, the focus coming back) only records where the mouse is
				_known = true;
				_anchorX = mouseX;
				_anchorY = mouseY;
				return;
			}
			bool moved = Math.Abs(mouseX - _anchorX) >= MovePixels || Math.Abs(mouseY - _anchorY) >= MovePixels; // hand-move
			if (padUsed) // hand-pad
			{
				Visible = false;
				_anchorX = mouseX;
				_anchorY = mouseY;
				return;
			}
			if (moved)
			{
				Visible = true;
				_lastMs = nowMs;
				_anchorX = mouseX;
				_anchorY = mouseY;
			}
			else if (Visible && nowMs - _lastMs > IdleHideMs) // hand-idle
				Visible = false;
		}
	}

	/// <summary>
	/// "A controller was used this frame" for <see cref="MouseHandPolicy"/>, the way the device tracker counts it: a button newly pressed, a
	/// stick pushed past <see cref="InputDeviceTracker.StickOn"/> (back under <see cref="InputDeviceTracker.StickOff"/> to count again), a
	/// trigger pulled past <see cref="InputDeviceTracker.TriggerOn"/>. A held button, a stick at rest and its drift are not use. Pure.
	/// </summary>
	public sealed class PadUseWatch
	{
		private readonly GamepadButtons[] _buttons = new GamepadButtons[InputDeviceTracker.PadCount];
		private readonly bool[] _stick = new bool[InputDeviceTracker.PadCount];
		private readonly bool[] _trigger = new bool[InputDeviceTracker.PadCount];
		private bool _known;

		public bool Step(GamepadSample[] pads)
		{
			bool used = false;
			int n = Math.Min(pads?.Length ?? 0, _buttons.Length);
			for (int i = 0; i < _buttons.Length; i++)
			{
				GamepadSample p = i < n ? pads[i] : default;
				if (!p.Connected)
				{
					_buttons[i] = GamepadButtons.None;
					_stick[i] = _trigger[i] = false;
					continue;
				}
				float stick = Math.Max(Math.Max(Math.Abs(p.LeftX), Math.Abs(p.LeftY)), Math.Max(Math.Abs(p.RightX), Math.Abs(p.RightY)));
				bool stickNow = _stick[i] ? stick >= InputDeviceTracker.StickOff : stick >= InputDeviceTracker.StickOn;
				bool triggerNow = Math.Max(p.LeftTrigger, p.RightTrigger) >= InputDeviceTracker.TriggerOn;
				if (_known && ((p.Buttons & ~_buttons[i]) != GamepadButtons.None || stickNow && !_stick[i] || triggerNow && !_trigger[i]))
					used = true;
				_buttons[i] = p.Buttons;
				_stick[i] = stickNow;
				_trigger[i] = triggerNow;
			}
			_known = true;
			return used;
		}

		public void Reset()
		{
			Array.Clear(_buttons);
			Array.Clear(_stick);
			Array.Clear(_trigger);
			_known = false;
		}
	}

	/// <summary>
	/// Melee's hand as a picture (the select screen's own "hand/0" pointing pose and P1's "handbadge/0", converted from the user's disc), with its
	/// fingertip on a point: the Controllers screen's P1 hand and the menus' mouse hand. Without the converted pictures a stand-in glove, the
	/// select screen's own. Terraria-free.
	/// </summary>
	public static class MenuHandPicture
	{
		private static readonly string[] HandKey = { "hand/0", "hand/1", "hand/2" };
		private static readonly string[] BadgeKey = { "handbadge/0", "handbadge/1", "handbadge/2", "handbadge/3" };
		private static readonly string[] PortWord = { "P1", "P2", "P3", "P4" };

		/// <summary>The select screen's hand in its own units (CssGeometry.HandWidth x HandHeight at the hand's depth) and its fingertip (CssSession).</summary>
		public static float HandW => CssGeometry.HandWidth;
		public static float HandH => CssGeometry.HandHeight;

		/// <summary>
		/// Draws the hand with its fingertip at (<paramref name="tipX"/>, <paramref name="tipY"/>) pixels; <paramref name="unit"/> is the pixels of
		/// one select-screen unit at the hand's depth (the select screen: its view's scale times DepthScale(HandZ)). <paramref name="pose"/>: 0
		/// pointing, 1 holding, 2 open. <paramref name="port"/> &lt; 0 draws no badge.
		/// </summary>
		public static void Draw(ICssCanvas c, float tipX, float tipY, float unit, int pose = 0, int port = 0, int alpha = 255)
		{
			float x = tipX - CssSession.FingertipDx * unit, y = tipY + CssSession.FingertipDy * unit;
			float w = CssGeometry.HandWidth * unit, h = CssGeometry.HandHeight * unit;
			var white = new CssColor(255, 255, 255, alpha);
			if (!c.Image(HandKey[Math.Clamp(pose, 0, 2)], x, y, w, h, white))
			{
				float palmX = x + 3.3f * unit, palmY = y + 5.4f * unit;
				CssColor glove = new(246, 246, 250, alpha), edge = new(40, 40, 52, alpha);
				c.Line(palmX, palmY, tipX, tipY, 1.5f * unit + 3f, edge);
				c.Circle(palmX, palmY, 2.5f * unit + 1.5f, edge);
				c.Circle(tipX, tipY, 0.75f * unit + 1.5f, edge);
				c.Line(palmX, palmY, tipX, tipY, 1.5f * unit, glove);
				c.Circle(palmX, palmY, 2.5f * unit, glove);
				c.Circle(tipX, tipY, 0.75f * unit, glove);
			}
			if (port < 0)
				return;
			float bx = x + CssGeometry.HandBadgeDx * unit, by = y - CssGeometry.HandBadgeDy * unit;
			float bw = CssGeometry.HandBadgeW * unit, bh = CssGeometry.HandBadgeH * unit;
			if (!c.Image(BadgeKey[port & 3], bx, by, bw, bh, white))
			{
				c.Rect(bx, by, bw, bh, CssPainter.PortColor[port & 3]);
				c.Text(PortWord[port & 3], bx + bw * 0.5f, by + bh * 0.06f, bh * 0.82f, new CssColor(255, 255, 255, alpha), 0.5f, true);
			}
		}

		/// <summary>The size of one select-screen hand unit for a view <paramref name="viewHeight"/> pixels tall (the select screen's own hand size).</summary>
		public static float UnitFor(float viewHeight) => viewHeight / (2f * CssGeometry.HalfHeight) * CssGeometry.DepthScale(CssGeometry.HandZ);
	}
}
