// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
	// The match statistics of melee_core.dll, MTB v2.24 (agent:match-end; ~/melee-pc/core-match-end/src/mtb.h, block "match
	// statistics (v2.24)"; docs/TERRASMASH_MODES.md, "Final de partida como Melee"). Additive and optional: the export is
	// found BY NAME; a DLL without it (every DLL before v2.24) leaves Available false and the results screen counts what it
	// sees itself (MatchStatsTracker). Every field is 4 bytes, little-endian x64, no pointers.
	//
	// THIS FILE MUST STAY TERRARIA-FREE (like MeleeCore.cs): a bench can compile it as-is.
	public static class MatchStatsNative
	{
		/// <summary>mtb_read_slot_stats: a PURE read of the counters Melee's results read (gm_80166378), after the last step.</summary>
		[StructLayout(LayoutKind.Sequential)]
		public struct MtbSlotStats
		{
			public uint Size;
			public int Falls, SelfDestructs, MatchFrames;
			public int Ko0, Ko1, Ko2, Ko3, Ko4, Ko5;
			public int DamageGiven, DamageTaken, PeakDamage, DamageRecovered;
			public int FrameCount, Reserved;
		}

		public const int SlotStatsSize = 64;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
		private delegate int ReadSlotStatsFn(int slot, ref MtbSlotStats st);

		private static ReadSlotStatsFn _read;
		private static string _boundPath;

		public static bool Available { get; private set; }

		/// <summary>Binds the export from the DLL MeleeCore loaded (cheap after the first call per DLL).</summary>
		public static bool TryBind()
		{
			if (!MeleeCore.IsLoaded)
				return false;
			if (_boundPath != null && string.Equals(_boundPath, MeleeCore.LoadedPath, StringComparison.OrdinalIgnoreCase))
				return Available;
			_boundPath = MeleeCore.LoadedPath;
			Available = false;
			_read = null;
			if (Marshal.SizeOf<MtbSlotStats>() != SlotStatsSize)
				return false;
			try
			{
				IntPtr h = NativeLibrary.Load(_boundPath);
				if (NativeLibrary.TryGetExport(h, "mtb_read_slot_stats", out IntPtr fn))
					_read = Marshal.GetDelegateForFunctionPointer<ReadSlotStatsFn>(fn);
			}
			catch (Exception)
			{
				_read = null;
			}
			Available = _read != null;
			return Available;
		}

		/// <summary>0 or a negative MTB code (MeleeCore.E_*).</summary>
		public static int ReadSlotStats(int slot, out MtbSlotStats st)
		{
			st = default;
			st.Size = SlotStatsSize;
			if (MeleeCore.Hidden(slot)) return MeleeCore.E_NO_FIGHTER;   // R16: the phantom victim has no results
			return MeleeCore.EnterLive() && Available ? _read(slot, ref st) : MeleeCore.E_STATE;
		}

		public static int[] Kills(in MtbSlotStats st) => new[] { st.Ko0, st.Ko1, st.Ko2, st.Ko3, st.Ko4, st.Ko5 };
	}
}
