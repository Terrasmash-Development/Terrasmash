// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;

namespace MeleeTerraria.Common.Audio
{
	/// <summary>
	/// One accepted heal sounds as 15 onsets of SFX 125, one per 60 Hz engine frame, then stays busy
	/// while the last onset's sample is still playing. A heal for that player during the busy window
	/// is dropped: it does not start a second burst and it does not restart this one. Players 0..3
	/// each have their own window. The sample is the user's main.ssm at run time; nothing from the
	/// disc is stored in the mod. Terraria-free.
	/// </summary>
	public static class HealTickBurst
	{
		public const int SoundId = 125;
		public const int TicksPerHeal = 15;
		public const int Players = 4;
		public const int VideoHz = 60;
		/// <summary>Decoded length of SFX 125 in main.ssm (candidates.txt: 16000 Hz, 0.111625 s, no loop).</summary>
		public const int SampleMicroseconds = 111625;
		public const int SampleRateHz = 16000;
		/// <summary>ft_80088640's voice group is 0x5A + player * 2 + sub. Group 0 does not cut the previous voice.</summary>
		public const int HealTrackBase = 0x5A;
		/// <summary>Caller volume and pan of ft_80088640. mtb_audio_play_sound passes these itself.</summary>
		public const int CallerVolume = 0x7F;
		public const int CallerPan = 0x40;
		/// <summary>
		/// Frames after the onset frame during which the uncut sample is still audible.
		/// Frame k starts at k/60 s. k = 6 starts at 100000 µs, and the sample ends at 111625 µs.
		/// </summary>
		public const int TailFrames = 6;

		public const string MissingLine =
			"Heal tick off: main.ssm is missing under the English audio folder (audio/us). No heal sound.";

		struct Slot
		{
			public int Next;
			public int Tail;
			public bool Sounding;
		}

		static readonly Slot[] Slots = new Slot[Players];
		static bool _missingNoted;

		public static int MissingNotes { get; private set; }

		public static void Reset()
		{
			for (int i = 0; i < Slots.Length; i++) Slots[i] = default;
		}

		/// <summary>Test hook. A playing session keeps the one-time missing-file note across <see cref="Reset"/>.</summary>
		public static void ResetMissingNote()
		{
			_missingNoted = false;
			MissingNotes = 0;
		}

		public static bool Sounding(int player)
			=> (uint)player < (uint)Players && Slots[player].Sounding;

		public static int VoiceTrack(int player, int sub)
			=> HealTrackBase + player * 2 + (sub == 0 ? 0 : 1);

		/// <summary>Last frame index, after the onset, that still overlaps a sample of <paramref name="microseconds"/>.</summary>
		public static int TailFramesFor(int microseconds, int hz)
			=> microseconds <= 0 || hz <= 0 ? 0 : (microseconds * hz) / 1000000;

		public static string MainBankPath(string audioRoot)
		{
			if (string.IsNullOrWhiteSpace(audioRoot)) return null;
			return Path.Combine(audioRoot, "audio", "us", "main.ssm");
		}

		public static bool BankReady(string audioRoot)
		{
			try
			{
				string path = MainBankPath(audioRoot);
				return path != null && File.Exists(path);
			}
			catch (Exception)
			{
				return false;
			}
		}

		/// <summary>True only the first time the bank is missing. Later misses stay silent and do not log again.</summary>
		public static bool NoteMissingOnce()
		{
			if (_missingNoted) return false;
			_missingNoted = true;
			MissingNotes++;
			return true;
		}

		/// <summary>
		/// Arms one burst. False when the player is out of range, the bank is not ready, or this player
		/// is already sounding (the heal is dropped, and the current burst is left where it is).
		/// </summary>
		public static bool TryBegin(int player, bool sampleReady)
		{
			if ((uint)player >= (uint)Players) return false;
			if (!sampleReady) return false;
			if (Slots[player].Sounding) return false;
			Slots[player].Sounding = true;
			Slots[player].Next = 0;
			Slots[player].Tail = 0;
			return true;
		}

		/// <summary>One 60 Hz frame. Returns the onset index 0..14, or -1 when this frame posts nothing.</summary>
		public static int Advance(int player)
		{
			if ((uint)player >= (uint)Players) return -1;
			Slot slot = Slots[player];
			if (!slot.Sounding) return -1;
			int posted = -1;
			if (slot.Next < TicksPerHeal)
			{
				posted = slot.Next;
				slot.Next = posted + 1;
				if (slot.Next >= TicksPerHeal) slot.Tail = TailFrames;
			}
			else
			{
				if (slot.Tail > 0) slot.Tail--;
				if (slot.Tail == 0) slot.Sounding = false;
			}
			Slots[player] = slot;
			return posted;
		}

		public static void AdvanceAll(Action<int, int> post)
		{
			for (int player = 0; player < Players; player++)
			{
				int tick = Advance(player);
				if (tick >= 0 && post != null) post(player, tick);
			}
		}
	}
}
