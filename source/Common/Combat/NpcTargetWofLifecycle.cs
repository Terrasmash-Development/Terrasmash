// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("WofLifecycleHost")]

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Host note of a WOF death that the native queue accepted. The engine frame stored here is the
	/// frame of the command, which is the frame before the step. After the step, State.Frame is that
	/// value plus one. Frame 0 is a real death frame, so absence is null, not zero.
	/// A negative queue result is recorded per slot and does not clear anyone else's note.
	/// </summary>
	internal static class NpcTargetWofLifecycle
	{
		private static readonly uint?[] DeathFrame = new uint?[4];
		private static readonly int[] Rejects = new int[4];

		internal static int RespawnSuppressions { get; private set; }

		internal static void NoteRejected(int slot)
		{
			if ((uint)slot < 4) Rejects[slot]++;
		}

		internal static int RejectsOf(int slot) => (uint)slot < 4 ? Rejects[slot] : 0;

		internal static void NoteDeath(int slot, uint frame)
		{
			if ((uint)slot < 4) DeathFrame[slot] = frame;
		}

		internal static bool SuppressRespawn(int slot, uint engineFrame)
		{
			if ((uint)slot >= 4 || DeathFrame[slot] is not uint queued) return false;
			return engineFrame == queued + 1u;
		}

		internal static void NoteSuppressed() => RespawnSuppressions++;

		internal static void Clear()
		{
			Array.Clear(DeathFrame, 0, DeathFrame.Length);
			Array.Clear(Rejects, 0, Rejects.Length);
			RespawnSuppressions = 0;
		}
	}
}
