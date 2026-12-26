// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.Input
{
	/// <summary>One look at the keyboard and the mouse: the keys that are down (XNA key codes), the pointer, the buttons and the wheel.</summary>
	public struct KeyboardMouseFrame
	{
		public int[] Keys;
		public int KeyCount;
		public int MouseX, MouseY, Wheel;
		public bool Left, Right, Middle;
	}

	/// <summary>
	/// Which device the player touched last (menu-ab): the prompts name only that device's controls. A press of a key or of a mouse button, the wheel, or a real
	/// move of the pointer (3 pixels in a frame) makes the keyboard and mouse the device; a pressed button of a pad, a stick pushed past 60 %, or a trigger pulled past 60 %
	/// (the first frame of each: a held button, a stick at rest and its drift are not input) makes that pad the device, and its index the last pad. The first look
	/// only records what is already held; the device before any input is the pad when one is connected, else the keyboard. No pad connected at all is the keyboard.
	/// Each port resolves its own device from the pad assigned to it (<see cref="Assign"/>): the keyboard and the mouse belong to P1 only, so another port's pad
	/// never flips P1's prompts. Terraria-free: the host gives it frames, the tests give it sequences.
	/// </summary>
	public sealed class InputDeviceTracker
	{
		public const float StickOn = 0.6f, StickOff = 0.4f, TriggerOn = 0.6f;
		public const int MouseMovePixels = 3;

		/// <summary>The controllers the mod reads (MeleeGamepads.MaxPads: 0..3 the primary list, 4..7 SDL's own devices beside XInput's).</summary>
		public const int PadCount = 8;

		/// <summary>The players' ports.</summary>
		public const int PortCount = 4;

		/// <summary>The device used last; never <see cref="PromptDevice.Both"/>.</summary>
		public PromptDevice Device { get; private set; } = PromptDevice.Pad;

		/// <summary>The pad touched last (-1: none yet, or none connected).</summary>
		public int LastPad { get; private set; } = -1;

		private bool _known;
		private int[] _keys = new int[16];
		private int _keyCount;
		private int _mouseX, _mouseY, _wheel;
		private bool _left, _right, _middle;
		private int _clock, _keyStamp;
		private readonly int[] _padStamp = new int[PadCount];
		private readonly int[] _assigned = { 0, 1, 2, 3 };   // by port, PortCount of them: the controller index each port reads
		private readonly GamepadButtons[] _buttons = new GamepadButtons[PadCount];
		private readonly bool[] _stick = new bool[PadCount];
		private readonly bool[] _trigger = new bool[PadCount];

		/// <summary>The controller index port <paramref name="port"/> reads (-1: none). Default: port i reads pad i. The host overwrites it with the real assignment.</summary>
		public void Assign(int port, int pad)
		{
			if ((uint)port >= PortCount)
				return;
			_assigned[port] = (uint)pad < PadCount ? pad : -1;
		}

		/// <summary>controllers-screen: the controller index port <paramref name="port"/> reads (<see cref="Assign"/>), -1: none.</summary>
		public int AssignedPad(int port) => (uint)port < PortCount ? _assigned[port] : -1;

		/// <summary>The device a port's prompts speak for. Ports 1-3 have their pad only. Port 0 uses the pad assigned to it, and the keyboard and mouse belong to it alone.</summary>
		public PromptDevice ForPort(int port) => port > 0 ? PromptDevice.Pad : Port0();

		/// <summary>P1: the keyboard when it was used after the assigned pad, the pad when that pad was used after the keyboard, else the device chosen so far.</summary>
		private PromptDevice Port0()
		{
			int owned = _assigned[0]; // menu-ab2-owned
			if (owned < 0)
				return PromptDevice.Keyboard;
			int padStamp = _padStamp[owned];
			if (_keyStamp > padStamp)
				return PromptDevice.Keyboard;
			if (padStamp > _keyStamp)
				return PromptDevice.Pad;
			return Device;
		}

		public void Reset()
		{
			_known = false;
			_keyCount = 0;
			_clock = 0;
			_keyStamp = 0;
			Array.Clear(_padStamp);
			for (int i = 0; i < PortCount; i++)
				_assigned[i] = i;
			Device = PromptDevice.Pad;
			LastPad = -1;
		}

		private static bool Contains(int[] keys, int count, int key)
		{
			for (int i = 0; i < count; i++)
				if (keys[i] == key)
					return true;
			return false;
		}

		/// <summary>Takes one look. True when the device (or the pad) changed.</summary>
		public bool Step(in KeyboardMouseFrame kb, GamepadSample[] pads)
		{
			PromptDevice was = Device;
			int wasPad = LastPad;
			bool known = _known;
			bool keyboard = false;
			int padActive = -1;
			int activeMask = 0;
			int connected = -1;
			int n = Math.Min(pads?.Length ?? 0, _buttons.Length);
			for (int i = 0; i < n; i++)
			{
				if (!pads[i].Connected)
				{
					_buttons[i] = GamepadButtons.None;
					_stick[i] = _trigger[i] = false;
					continue;
				}
				if (connected < 0)
					connected = i;
				GamepadSample p = pads[i];
				float stick = Math.Max(Math.Max(Math.Abs(p.LeftX), Math.Abs(p.LeftY)), Math.Max(Math.Abs(p.RightX), Math.Abs(p.RightY)));
				bool stickNow = _stick[i] ? stick >= StickOff : stick >= StickOn;
				bool triggerNow = Math.Max(p.LeftTrigger, p.RightTrigger) >= TriggerOn;
				if (_known && (((p.Buttons & ~_buttons[i]) != GamepadButtons.None) || stickNow && !_stick[i] || triggerNow && !_trigger[i]))
				{
					padActive = i;
					activeMask |= 1 << i;
				}
				_buttons[i] = p.Buttons;
				_stick[i] = stickNow;
				_trigger[i] = triggerNow;
			}
			if (_known)
			{
				for (int i = 0; i < kb.KeyCount && !keyboard; i++)
					if (!Contains(_keys, _keyCount, kb.Keys[i]))
						keyboard = true;
				if (kb.Left && !_left || kb.Right && !_right || kb.Middle && !_middle || kb.Wheel != _wheel)
					keyboard = true;
				if (Math.Abs(kb.MouseX - _mouseX) >= MouseMovePixels || Math.Abs(kb.MouseY - _mouseY) >= MouseMovePixels)
					keyboard = true;
			}
			if (_keys.Length < kb.KeyCount)
				_keys = new int[Math.Max(kb.KeyCount, _keys.Length * 2)];
			for (int i = 0; i < kb.KeyCount; i++)
				_keys[i] = kb.Keys[i];
			_keyCount = kb.KeyCount;
			_mouseX = kb.MouseX;
			_mouseY = kb.MouseY;
			_wheel = kb.Wheel;
			_left = kb.Left;
			_right = kb.Right;
			_middle = kb.Middle;
			if (!_known)
			{
				_known = true;
				Device = connected >= 0 ? PromptDevice.Pad : PromptDevice.Keyboard;
				LastPad = connected;
			}
			else if (padActive >= 0 && !keyboard)
			{
				Device = PromptDevice.Pad;
				LastPad = padActive;
			}
			else if (keyboard && padActive < 0)
				Device = PromptDevice.Keyboard;
			// both in one frame: nothing says which came last; the device in use stays
			if (known)
				NoteActivity(keyboard, activeMask);

			if (connected < 0)
			{
				Device = PromptDevice.Keyboard;
				LastPad = -1;
				_keyStamp = ++_clock;
			}
			else if (LastPad < 0 || !pads[LastPad].Connected)
				LastPad = connected;
			return Device != was || LastPad != wasPad;
		}

		/// <summary>Keyboard activity is P1's. A pad's activity belongs to whichever port that pad is assigned to, read later by <see cref="ForPort"/>.</summary>
		private void NoteActivity(bool keyboard, int activeMask)
		{
			int owned = _assigned[0];
			bool ownedActive = owned >= 0 && (activeMask & (1 << owned)) != 0;
			for (int i = 0; i < PadCount; i++)
				if (i != owned && (activeMask & (1 << i)) != 0)
					_padStamp[i] = ++_clock;
			if (ownedActive && keyboard)
				return; // P1's pad and P1's keyboard in one frame: P1's device stays
			if (ownedActive)
				_padStamp[owned] = ++_clock;
			else if (keyboard)
				_keyStamp = ++_clock;
		}
	}
}
