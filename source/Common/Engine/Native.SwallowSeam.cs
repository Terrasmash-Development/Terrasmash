// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MeleeTerraria.Common.Engine
{
	// The swallow / copy / bury / heal seam of melee_core.dll, MTB v2.46 (minor 46): mtb.h, block "d2c-swallow (v2.46)", and the
	// task report of d2c-swallow (section 6). Additive like the grab seam (Native.GrabSeam.cs): MTB_VERSION stays 2, the exports
	// are found BY NAME, and a DLL without them (minor 45 and older) leaves R15 / U05 / U08 / U12 off while everything else keeps
	// working. Every field is 4 bytes, no pointers: LayoutKind.Sequential gives the C offsets, checked by CheckLayout().
	//
	// THIS FILE MUST STAY TERRARIA-FREE (like Native.GrabSeam.cs): the harness SwallowSeamTest compiles it as-is.

	/// <summary>One bury of the phantom (mtb.h MtbBury, 80 B). mtb_bury_phantom only queues it.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbBury
	{
		public uint Magic, Version, Size, UnitsId, ApplyFrame;
		public int AttackerSlot, PhantomSlot, ActionState;
		public uint Group, Activation;
		public float X, Y, Percent, Damage;
		public uint VictimKind;
		public int VictimIndex;
		public uint VictimGen, Flags, Seq, Reserved;
	}

	/// <summary>phantoms-unlimited (MTB v2.50): one logical bury record (mtb.h MtbBuryState, 64 B). A pure read (mtb_read_buries).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbBuryState
	{
		public uint Size;
		public int VictimIndex;
		public uint VictimGen;
		public int AttackerSlot;
		public uint Seq;
		public int State, MotionId;
		public float Timer, X, Y;
		public int FloorLine;
		public uint EnterFrame, EndFrame, ApplyFrame, Flags, Reserved;
	}

	/// <summary>A heal with the host's amounts through the hearts' lane (mtb.h MtbHealRequest, 48 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbHealRequest
	{
		public uint Size, Version, Generation, Frame;
		public int Slot;
		public uint Life, SourceLo, SourceHi, SourceType;
		public int AmountStamina, AmountPercent;
		public uint Reserved;
	}

	/// <summary>The seam's counters (mtb.h MtbSwallowStats, 64 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbSwallowStats
	{
		public uint Size, Frame, SwallowsQueued, SwallowsApplied, SwallowsRefused, CopySet, CopyApplied, CopyRefused, PreloadedMask,
			BuriesQueued, BuriesWoken, BuriesApplied, BuriesStale, BuriesNoFloor, HealsQueued;
		public int BuryState;
	}

	/// <summary>
	/// P/Invoke of the v2.46 seam. Bound lazily from the module MeleeCore already loaded, never throws: a missing export comes back
	/// as <see cref="Available"/> false plus <see cref="Why"/>. Single-threaded, the game thread, like every MTB call.
	/// </summary>
	public static class SwallowSeamNative
	{
		public const uint FlagSwallow = 0x1;                 // MTB_GRAB_FLAG_SWALLOW (MtbGrab.flags)
		public const uint BuryMagic = 0x5942544D;            // bytes "M T B Y"
		public const uint BuryVersion = 1, HealVersion = 1;
		public const uint HealSourceKirby = 1, HealSourceYoshi = 2;
		public const uint CopyKinds = 0x07FFF7EF;            // MTB_SWALLOW_COPY_KINDS
		public const int BurySize = 80, HealSize = 48, StatsSize = 64;
		public const int E_SWALLOW = -74, E_BURY = -75, E_BURY_FLOOR = -76, E_HEAL = -77;
		public const int HealQueued = 1, HealFull = 2, HealDuplicate = 3;
		// Motion ids (ft/kinds/ftCommon/forward.h; the phase-1 engine probe): the phantom's
		public const int MotionCaptureYoshi = 276, MotionYoshiEgg = 277, MotionCaptureKirby = 288, MotionCaptureWaitKirby = 289,
			MotionThrownKirbyStar = 290, MotionThrownCopyStar = 291, MotionThrownKirby = 292, MotionBury = 294, MotionBuryWait = 295,
			MotionBuryJump = 296, MotionCaptureCut = 229;
		// ... and the swallowers' (ftKirby / ftYoshi motion tables, probe)
		public const int MotionKirbyEatWait = 359, MotionKirbyDrink = 367, MotionKirbySpit = 369;
		// phantoms-unlimited (MTB v2.50, mtb.h "phantoms-unlimited (v2.50)" 2): the logical bury, no phantom at all
		public const uint LogicalMinor = 50;
		public const uint BuryFlagLogical = 0x1;             // MTB_BURY_FLAG_LOGICAL (MtbBury.flags, phantom_slot -1)
		public const int BuryStateSize = 64, LogicalMax = 200;
		public const int E_BURY_FULL = -82;
		public const int LBuryQueued = 1, LBuryLanding = 2, LBuryBury = 3, LBuryWait = 4, LBuryOut = 5, LBuryNoFloor = 6, LBuryStale = 7;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CopyFn(int slot, int kind);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PreloadFn(uint mask);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int BuryFn(ref MtbBury b);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int HealFn(ref MtbHealRequest q);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StatsFn(ref MtbSwallowStats s);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int BuriesFn([In, Out] MtbBuryState[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReleaseFn(int index, uint gen);

		private static CopyFn _copy;
		private static PreloadFn _preload;
		private static BuryFn _bury;
		private static HealFn _heal;
		private static StatsFn _stats;
		private static BuriesFn _buries;
		private static ReleaseFn _release;
		private static string _boundPath;

		/// <summary>True once the five exports are bound from the loaded melee_core.dll and the layouts check.</summary>
		public static bool Available { get; private set; }

		/// <summary>phantoms-unlimited: the logical bury (MTB v2.50: mtb_read_buries, mtb_bury_release, MtbBury.flags LOGICAL).
		/// False before v2.50: the host then buries nothing (the hit launches as before).</summary>
		public static bool LogicalAvailable { get; private set; }

		/// <summary>Why the seam is off (null while it was never tried or when it is on).</summary>
		public static string Why { get; private set; }

		/// <summary>Binds the exports from the DLL MeleeCore loaded; false while there is no DLL, or for good when it lacks them.</summary>
		public static bool TryBind()
		{
			if (!MeleeCore.IsLoaded)
				return false;
			if (_boundPath != null && string.Equals(_boundPath, MeleeCore.LoadedPath, StringComparison.OrdinalIgnoreCase))
				return Available;
			_boundPath = MeleeCore.LoadedPath;
			Available = false;
			LogicalAvailable = false;
			_copy = null; _preload = null; _bury = null; _heal = null; _stats = null; _buries = null; _release = null;
			string layout = CheckLayout();
			if (layout != null)
			{
				Why = "C# layout differs from mtb.h: " + layout;
				return false;
			}
			IntPtr h;
			try
			{
				h = NativeLibrary.Load(_boundPath);   // the same module MeleeCore loaded: one more reference, never freed
			}
			catch (Exception e)
			{
				Why = $"NativeLibrary.Load failed: {e.GetType().Name}: {e.Message}";
				return false;
			}
			_copy = Bind<CopyFn>(h, "mtb_set_swallow_copy");
			_preload = Bind<PreloadFn>(h, "mtb_kirby_preload_copies");
			_bury = Bind<BuryFn>(h, "mtb_bury_phantom");
			_heal = Bind<HealFn>(h, "mtb_queue_heal");
			_stats = Bind<StatsFn>(h, "mtb_read_swallow_stats");
			if (_copy == null || _preload == null || _bury == null || _heal == null || _stats == null)
			{
				Why = "melee_core.dll has no swallow exports (mtb_set_swallow_copy / mtb_kirby_preload_copies / mtb_bury_phantom / " +
				      "mtb_queue_heal / mtb_read_swallow_stats: an MTB v2.46 DLL is needed)";
				_copy = null; _preload = null; _bury = null; _heal = null; _stats = null;
				return false;
			}
			Why = null;
			Available = true;
			_buries = Bind<BuriesFn>(h, "mtb_read_buries");
			_release = Bind<ReleaseFn>(h, "mtb_bury_release");
			LogicalAvailable = _buries != null && _release != null && MeleeCore.AbiV2(out MtbAbiV2 abi) >= 0 && abi.Reserved0 >= LogicalMinor;
			return true;
		}

		private static T Bind<T>(IntPtr h, string name) where T : Delegate
			=> NativeLibrary.TryGetExport(h, name, out IntPtr fn) ? Marshal.GetDelegateForFunctionPointer<T>(fn) : null;

		/// <summary>The copy (a FighterKind, or -1 = Melee's rule) Kirby in that slot takes when he swallows the phantom. 0 or a negative MTB code.</summary>
		public static int SetSwallowCopy(int slot, int kind) => MeleeCore.EnterLive() && Available ? _copy(slot, kind) : MeleeCore.E_STATE;

		/// <summary>Loads the hats of the kinds of mask for every Kirby in the slots, between steps: the loaded mask, or a negative MTB code.</summary>
		public static int PreloadCopies(uint mask) => MeleeCore.EnterLive() && Available ? _preload(mask & CopyKinds) : MeleeCore.E_STATE;

		/// <summary>Queues one bury (fills magic, version, size and units first). 0 or a negative MTB code.</summary>
		public static int BuryPhantom(ref MtbBury b)
		{
			if (!MeleeCore.EnterLive() || !Available)
				return MeleeCore.E_STATE;
			b.Magic = BuryMagic;
			b.Version = BuryVersion;
			b.Size = BurySize;
			b.UnitsId = MeleeCore.UnitsId;
			b.Flags = 0;
			b.Reserved = 0;
			return _bury(ref b);
		}

		/// <summary>phantoms-unlimited (v2.50): queues one LOGICAL bury (no phantom: PhantomSlot -1, MTB_BURY_FLAG_LOGICAL). 0 or a negative MTB code.</summary>
		public static int BuryLogical(ref MtbBury b)
		{
			if (!MeleeCore.EnterLive() || !Available || !LogicalAvailable)
				return MeleeCore.E_UNSUPPORTED;
			b.Magic = BuryMagic;
			b.Version = BuryVersion;
			b.Size = BurySize;
			b.UnitsId = MeleeCore.UnitsId;
			b.PhantomSlot = -1;
			b.Flags = BuryFlagLogical;
			b.Reserved = 0;
			return _bury(ref b);
		}

		/// <summary>phantoms-unlimited (v2.50): the live logical bury records in their canonical order (copies up to buf.Length): the count, or a negative MTB code.</summary>
		public static int ReadBuries(MtbBuryState[] buf) => MeleeCore.EnterLive() && LogicalAvailable ? _buries(buf, buf?.Length ?? 0) : MeleeCore.E_UNSUPPORTED;

		/// <summary>phantoms-unlimited (v2.50): the host let the buried enemy go: its record and mound go at once. 0, or MTB_E_ARG when it has none.</summary>
		public static int ReleaseBury(int index, uint gen) => MeleeCore.EnterLive() && LogicalAvailable ? _release(index, gen) : MeleeCore.E_UNSUPPORTED;

		/// <summary>Queues one heal (fills size and version first): HealQueued / HealFull / HealDuplicate, or a negative MTB code.</summary>
		public static int QueueHeal(ref MtbHealRequest q)
		{
			if (!MeleeCore.EnterLive() || !Available)
				return MeleeCore.E_STATE;
			q.Size = HealSize;
			q.Version = HealVersion;
			q.Reserved = 0;
			if (!TileCollision.LabArmed) // at-p3-inert-healq
				return _heal(ref q);
			int rc = _heal(ref q);
			if (rc >= 0)
				HealsQueued++;
			return rc;
		}

		/// <summary>Heals the DLL accepted. Read only by the lab autotest host: a percent drop with a heal is not D14.</summary>
		public static int HealsQueued;

		public static int ReadStats(out MtbSwallowStats stats)
		{
			stats = default;
			stats.Size = StatsSize;
			return MeleeCore.EnterLive() && Available ? _stats(ref stats) : MeleeCore.E_STATE;
		}

		public static string Describe(int rc) => rc switch
		{
			E_SWALLOW => "MTB_E_SWALLOW (-74, not a copy Kirby can take)",
			E_BURY => "MTB_E_BURY (-75, a field of the bury was refused)",
			E_BURY_FLOOR => "MTB_E_BURY_FLOOR (-76, no floor under the victim)",
			E_HEAL => "MTB_E_HEAL (-77, a field of the heal was refused)",
			E_BURY_FULL => "MTB_E_BURY_FULL (-82, 200 logical buries live, or this enemy has one)",
			_ => GrabSeamNative.Describe(rc),
		};

		// ---------------------------------------------------------------- layout check (mtb.h MTB_ASSERT_*)

		private static readonly (string Field, int Offset)[] BuryOffsets =
		{
			("Magic", 0), ("Version", 4), ("Size", 8), ("UnitsId", 12), ("ApplyFrame", 16), ("AttackerSlot", 20), ("PhantomSlot", 24),
			("ActionState", 28), ("Group", 32), ("Activation", 36), ("X", 40), ("Y", 44), ("Percent", 48), ("Damage", 52), ("VictimKind", 56),
			("VictimIndex", 60), ("VictimGen", 64), ("Flags", 68), ("Seq", 72), ("Reserved", 76),
		};

		private static readonly (string Field, int Offset)[] HealOffsets =
		{
			("Size", 0), ("Version", 4), ("Generation", 8), ("Frame", 12), ("Slot", 16), ("Life", 20), ("SourceLo", 24), ("SourceHi", 28),
			("SourceType", 32), ("AmountStamina", 36), ("AmountPercent", 40), ("Reserved", 44),
		};

		private static readonly (string Field, int Offset)[] StatsOffsets =
		{
			("Size", 0), ("Frame", 4), ("SwallowsQueued", 8), ("SwallowsApplied", 12), ("SwallowsRefused", 16), ("CopySet", 20), ("CopyApplied", 24),
			("CopyRefused", 28), ("PreloadedMask", 32), ("BuriesQueued", 36), ("BuriesWoken", 40), ("BuriesApplied", 44), ("BuriesStale", 48),
			("BuriesNoFloor", 52), ("HealsQueued", 56), ("BuryState", 60),
		};

		private static readonly (string Field, int Offset)[] BuryStateOffsets =
		{
			("Size", 0), ("VictimIndex", 4), ("VictimGen", 8), ("AttackerSlot", 12), ("Seq", 16), ("State", 20), ("MotionId", 24), ("Timer", 28),
			("X", 32), ("Y", 36), ("FloorLine", 40), ("EnterFrame", 44), ("EndFrame", 48), ("ApplyFrame", 52), ("Flags", 56), ("Reserved", 60),
		};

		/// <summary>Null if the C# structs match mtb.h's offsets and sizes exactly; otherwise what differs.</summary>
		public static string CheckLayout()
		{
			var sb = new StringBuilder();
			Check<MtbBury>(BurySize, BuryOffsets, sb);
			Check<MtbHealRequest>(HealSize, HealOffsets, sb);
			Check<MtbSwallowStats>(StatsSize, StatsOffsets, sb);
			Check<MtbBuryState>(BuryStateSize, BuryStateOffsets, sb);   // phantoms-unlimited (v2.50)
			return sb.Length == 0 ? null : sb.ToString();
		}

		private static void Check<T>(int size, (string Field, int Offset)[] table, StringBuilder sb) where T : struct
		{
			int got = Marshal.SizeOf<T>();
			if (got != size) sb.Append($"{typeof(T).Name}: SizeOf {got} != {size}; ");
			if (typeof(T).GetFields().Length != table.Length)
				sb.Append($"{typeof(T).Name}: {typeof(T).GetFields().Length} fields, the table has {table.Length}; ");
			foreach (var (field, off) in table)
			{
				int o = (int)Marshal.OffsetOf<T>(field);
				if (o != off) sb.Append($"{typeof(T).Name}.{field}: offset {o} != {off}; ");
			}
		}
	}
}
