// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Prompts
{
	/// <summary>
	/// One look at the inputs per UI frame (menu-ab2). The update and every drawer of that frame pass the same id from
	/// <see cref="PromptUiFrames"/> and share the sample. A new id is a new sample at once: a pause (where the world tick
	/// stands still) still advances, and the time between the two looks does not.
	/// </summary>
	public sealed class PromptSampleClock
	{
		public uint Frame { get; private set; }

		private bool _seen;
		private uint _gen;

		public uint At(uint frame)
		{
			if (!_seen || frame != _gen) // menu-ab2-frame
			{
				_seen = true;
				_gen = frame;
				Frame++;
			}
			return Frame;
		}
	}

	/// <summary>
	/// The id of one UI frame. The first look of the update opens it; the draw of that frame keeps it; <see cref="Close"/>
	/// (the end of the draw) makes the next look a new frame. A draw with no update (the title screen: UpdateUI does not
	/// run there) opens its own id.
	/// </summary>
	public sealed class PromptUiFrames
	{
		public uint Current { get; private set; }

		private bool _open;

		public uint Update()
		{
			if (!_open)
			{
				Current++;
				_open = true;
			}
			return Current;
		}

		public uint Draw()
		{
			if (!_open) // menu-ab2-drawframe
			{
				Current++;
				_open = true;
			}
			return Current;
		}

		public void Close() => _open = false; // menu-ab2-closeframe
	}

	/// <summary>
	/// The keys that are down, once per frame, in one buffer every reader shares (menu-ab2). The host asks each key and <see cref="Add"/> stores the code.
	/// <see cref="Begin"/> of a frame already begun does not clear it.
	/// </summary>
	public static class PromptKeyScan
	{
		public const int MaxKey = 255;

		private static readonly int[] Buffer = new int[MaxKey + 1];
		private static int _count;
		private static uint _frame = uint.MaxValue;

		public static int Scans;

		/// <summary>True when this frame has not been scanned yet: the buffer is empty and the host should fill it.</summary>
		public static bool Begin(uint frame)
		{
			if (frame == _frame) // menu-ab2-share
				return false;
			_frame = frame;
			_count = 0;
			Scans++;
			return true;
		}

		public static void Add(int code)
		{
			if ((uint)_count >= (uint)Buffer.Length)
				return;
			Buffer[_count++] = code;
		}

		public static void Keys(out int[] keys, out int count)
		{
			keys = Buffer;
			count = _count;
		}
	}
}
