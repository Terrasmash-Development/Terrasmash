// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// kirby-stuck (user, 2026-10-23: "despues de usar mucho a kirby ya no me deja mover del punto en el que estoy ... use muchos grabs"):
	/// the pure rules of the phantom pool's bookkeeping, Terraria-free (tools/damage/KirbyStuckTests.cs).
	///
	/// 1. <see cref="OutcomeOf"/>: what a forced or normal park came to. PhantomPool.Park used to throw its answer away, so a release that
	///    the engine refused looked exactly like one that worked (and the lease ended all the same).
	/// 2. <see cref="Classify"/>: the pool invariant "nobody holds a parked phantom" read from the engine's own pool entry (MTB_PHE_* of
	///    mtb_read_phantom_pool2). A phantom that is parked has been put to Sleep far away; a holder still linked to it is a fighter
	///    whose throw / catch state points at a corpse. The watchdog releases such a holder through the engine's own exit.
	/// 3. <see cref="Gate"/>: one log line per fault, again only after a while if the fault is still there.
	/// </summary>
	public static class PhantomLinkPolicy
	{
		/// <summary>MtbPhantomEntry.flags (mtb.h MTB_PHE_*).</summary>
		public const uint EntryMade = 0x1u, EntryParked = 0x2u, EntryHeld = 0x4u;

		public enum Fault : byte { None, ParkedButHeld }

		/// <summary>The invariant: a made phantom that is parked is held by nobody.</summary>
		public static Fault Classify(uint entryFlags)
			=> (entryFlags & EntryMade) != 0 && (entryFlags & EntryParked) != 0 && (entryFlags & EntryHeld) != 0 ? Fault.ParkedButHeld : Fault.None;

		public enum ParkOutcome : byte
		{
			/// <summary>The engine parked it (or it was parked already).</summary>
			Parked,
			/// <summary>The handle names no phantom of this session (nothing was asked).</summary>
			NotAPhantom,
			/// <summary>The engine seam is not there (nothing was asked).</summary>
			NoEngine,
			/// <summary>The engine answered with an error code: the phantom may still be awake and its holder still linked.</summary>
			Refused,
		}

		/// <summary>The answer of a park. <paramref name="rc"/> is the engine's last code (0 or negative); ignored unless the call was made.</summary>
		public static ParkOutcome OutcomeOf(bool isPhantom, bool engineAvailable, int rc)
			=> !isPhantom ? ParkOutcome.NotAPhantom : !engineAvailable ? ParkOutcome.NoEngine : rc == 0 ? ParkOutcome.Parked : ParkOutcome.Refused;

		/// <summary>True when the lease may be ended as if the phantom were let go: it was parked, or there was nothing to park.</summary>
		public static bool Released(ParkOutcome o) => o != ParkOutcome.Refused;

		/// <summary>
		/// The one line of a lease that ended with its identity read BEFORE the lease is cleared (the old log read the name and the NPC
		/// index after the clearing, so it always said "#-1"), and what the park answered.
		/// </summary>
		public static string ReleaseLine(int slot, int sub, string npcName, int npcIndex, uint serial, string why, ParkOutcome park, int parkCode, string parkText)
		{
			string who = string.IsNullOrEmpty(npcName) ? "no enemy" : $"{npcName} #{npcIndex} (serial {serial})";
			string grabber = $"slot {slot}{(sub == 1 ? " (Nana)" : "")}";
			string parked = park == ParkOutcome.Parked ? "phantom parked"
				: park == ParkOutcome.Refused ? $"phantom NOT parked: {parkText ?? parkCode.ToString()}"
				: park == ParkOutcome.NoEngine ? "no engine to park with"
				: "no phantom";
			return $"[npc grab] {grabber}: {who}: {why}; {parked}";
		}

		/// <summary>
		/// Logs once per key and again only after <c>repeatTicks</c> if the key keeps coming (a fault that stays does not flood the log; one
		/// that goes away and returns is told again after the pause). The key is any int the caller derives from what is wrong.
		/// </summary>
		public sealed class Gate
		{
			private readonly Dictionary<int, uint> _told = new();

			public bool Allow(int key, uint now, uint repeatTicks)
			{
				if (_told.TryGetValue(key, out uint last) && unchecked(now - last) < repeatTicks)
					return false;
				_told[key] = now;
				return true;
			}

			public void Clear() => _told.Clear();
		}

		/// <summary>The gate key of a link fault: the phantom handle and the holder.</summary>
		public static int LinkKey(int handle, int holderSlot, int holderSub) => (handle & 0xFF) | ((holderSlot & 0xF) << 8) | ((holderSub & 0x3) << 12);

		public static string LinkLine(int handle, uint entryFlags, int holderSlot, int holderSub, int holderMotion, int phantomMotion, string released)
			=> $"[phantom] invariant: the {(holderSub == 1 ? "Nana" : "fighter")} of slot {holderSlot} (action {holderMotion}) still holds the phantom of handle {handle} " +
			   $"(action {phantomMotion}, entry flags 0x{entryFlags:X}) although it is parked; {released}";
	}
}
