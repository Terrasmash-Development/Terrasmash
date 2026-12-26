// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	internal enum AdapterReadResult { Data, Timeout, Disconnected }

	/// <summary>The transport owns the USB interface. The reader sees only the 0x21 input reports.</summary>
	internal interface IWup028Reports : IDisposable
	{
		bool StartInput();
		AdapterReadResult Read(byte[] buffer, out int count);
	}

	internal sealed class Wup028Reader
	{
		internal const int Ports = 4, PacketLength = 37;
		private readonly IWup028Reports _reports;
		private readonly GameCubeUsbPad[] _calibration = new GameCubeUsbPad[Ports];
		private readonly byte[] _buffer = new byte[PacketLength];
		private readonly Func<long> _allocateKey;
		private long _lastReport;
		private bool _started, _startRequested;

		internal readonly GamepadSample[] Samples = new GamepadSample[Ports];
		internal readonly long[] Keys = new long[Ports];

		internal Wup028Reader(IWup028Reports reports, Func<long> allocateKey)
		{
			_reports = reports;
			_allocateKey = allocateKey;
		}

		internal bool Start()
		{
			if (!_startRequested)
			{
				_startRequested = true;
				_started = _reports.StartInput();
			}
			return _started;
		}

		internal bool Poll(long now)
		{
			if (!_started)
				return false;
			AdapterReadResult result = _reports.Read(_buffer, out int count);
			if (result == AdapterReadResult.Disconnected)
			{
				for (int i = 0; i < Ports; i++)
					Disconnect(i);
				return false;
			}
			if (result == AdapterReadResult.Data && count == PacketLength && _buffer[0] == 0x21)
			{
				_lastReport = now;
				for (int i = 0; i < Ports; i++)
					DecodePort(i, _buffer.AsSpan(1 + i * 9, 9));
			}
			else if (now - _lastReport >= 150)
			{
				for (int i = 0; i < Ports; i++)
					Samples[i] = new GamepadSample { Connected = Keys[i] != 0 };
			}
			return true;
		}

		private void DecodePort(int index, ReadOnlySpan<byte> port)
		{
			if ((port[0] & 0x30) == 0)
			{
				Disconnect(index);
				return;
			}
			if (Keys[index] == 0)
				Keys[index] = _allocateKey();
			GameCubeUsbPad calibration = _calibration[index] ??= new GameCubeUsbPad();
			int b1 = port[1], b2 = port[2];
			GamepadButtons buttons = GamepadButtons.None;
			if ((b1 & 0x01) != 0) buttons |= GamepadButtons.A;
			if ((b1 & 0x02) != 0) buttons |= GamepadButtons.X;
			if ((b1 & 0x04) != 0) buttons |= GamepadButtons.B;
			if ((b1 & 0x08) != 0) buttons |= GamepadButtons.Y;
			if ((b1 & 0x10) != 0) buttons |= GamepadButtons.DPadLeft;
			if ((b1 & 0x20) != 0) buttons |= GamepadButtons.DPadRight;
			if ((b1 & 0x40) != 0) buttons |= GamepadButtons.DPadDown;
			if ((b1 & 0x80) != 0) buttons |= GamepadButtons.DPadUp;
			if ((b2 & 0x01) != 0) buttons |= GamepadButtons.Start;
			if ((b2 & 0x02) != 0) buttons |= GamepadButtons.RightShoulder;
			var sample = new GamepadSample
			{
				Connected = true, Buttons = buttons, ActionMapped = true, GameCubeTriggerUnits = true,
				LeftX = Axis(port[3]), LeftY = Axis(port[4]), RightX = Axis(port[5]), RightY = Axis(port[6]),
				LeftTrigger = Math.Min((int)port[7], 140) / 140f, RightTrigger = Math.Min((int)port[8], 140) / 140f,
			};
			calibration.Apply(ref sample, (b2 & 0x08) != 0, (b2 & 0x04) != 0);
			Samples[index] = sample;
		}

		private static float Axis(byte value) => (value - 128) / 128f;

		private void Disconnect(int index)
		{
			Samples[index] = default;
			Keys[index] = 0;
			_calibration[index] = null;
		}
	}
}
