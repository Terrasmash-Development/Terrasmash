// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MeleeTerraria.Common.Engine
{
	// The reflect / absorb / counter seam of melee_core.dll, MTB v2.47 (minor 47): mtb.h, block "d2d-reflect (v2.47)" (task
	// d2d-reflect, TASK_REPORT.md sections 9 and "Fase 2"). Additive like the other seams: MTB_VERSION stays 2, the exports are found
	// BY NAME, and a DLL without them (minor 46 and older) leaves the seam off while everything else keeps working.
	// Every field is 4 bytes, no pointers: LayoutKind.Sequential gives the C offsets, checked by CheckLayout().
	//
	// THIS FILE MUST STAY TERRARIA-FREE (like Native.HitBridge.cs): the harness and the tests compile it as-is.

	/// <summary>A fighter's reflect / absorb / counter bubbles after the last step (mtb.h MtbDeflectState, 96 B). Positions in Melee units.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbDeflectState
	{
		public uint Size, Version, Frame;
		public int Slot;
		public uint Flags;
		public int FighterKind, MotionId;
		public float Facing;
		public float ReflectX, ReflectY, ReflectZ, ReflectSize;
		public int ReflectMaxDamage;
		public float ReflectDamageMul, ReflectSpeedMul;
		public float AbsorbX, AbsorbY, AbsorbZ, AbsorbSize;
		public float ScaleY;
		public float ShieldX, ShieldY, ShieldSize;
		public uint Reserved;
	}

	/// <summary>A host projectile's motion this update, for the engine's own sphere test (mtb.h MtbDeflectProbe, 32 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbDeflectProbe
	{
		public uint Size, Version;
		public int Slot;
		public float X0, Y0, X1, Y1, Radius;
	}

	/// <summary>One reflect or absorb the host did (mtb.h MtbDeflect, 64 B). mtb_notify_deflect only queues it.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbDeflect
	{
		public uint Magic, Version, Size, UnitsId, ApplyFrame;
		public int Slot;
		public uint Kind;
		public float Damage, SrcX, SrcY, VelX, VelY;
		public uint Counts;
		public int VictimIndex;
		public uint VictimGen, Seq;
	}

	/// <summary>The seam's counters (mtb.h MtbDeflectStats, 64 B), global (slot -1) or per victim slot.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbDeflectStats
	{
		public uint Size, Frame, Queued, Reflected, Over, Absorbed, AbsorbedCounted, StaleBubble, Duplicate, Refused, RefusedSlot,
			Expired, Countered, LastFrame, FeedbackFlags, Pending;
	}

	/// <summary>
	/// P/Invoke of the deflect seam. Bound lazily from the module MeleeCore already loaded, never throws: a missing export comes back
	/// as <see cref="Available"/> false plus <see cref="Why"/>. Single-threaded, the game thread, like every MTB call.
	/// </summary>
	public static class DeflectNative
	{
		public const uint DeflectMagic = 0x4442544D;   // bytes "M T B D"
		public const uint DeflectVersion = 1;
		public const int StateSize = 96, ProbeSize = 32, DeflectSize = 64, StatsSize = 64;
		public const uint KindReflect = 1, KindAbsorb = 2;
		public const int Duplicate = 1;
		// MtbDeflectState.Flags (MTB_DFS_*)
		public const uint FlagReflect = 0x01, FlagAbsorb = 0x02, FlagAbsorbReflectables = 0x04, FlagKeepOwner = 0x08, FlagBehavior = 0x10,
			FlagCounter = 0x20, FlagFrontOnly = 0x40, FlagStale = 0x80;
		/// <summary>mtb_set_victim_feedback: counters answer host hits.</summary>
		public const uint FeedbackCounter = 0x1;
		// Return codes of v2.47 (mtb.h): -78..-81 (v2.46 uses -74..-77).
		public const int E_DEFLECT = -78, E_DEFLECT_LATE = -79, E_DEFLECT_QUEUE = -80, E_DEFLECT_SLOT = -81;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadFn(int slot, ref MtbDeflectState state);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TestFn(ref MtbDeflectProbe probe, out uint flags);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NotifyFn(ref MtbDeflect d);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StatsFn(int slot, ref MtbDeflectStats stats);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FeedbackFn(uint flags);

		private static ReadFn _read;
		private static TestFn _test;
		private static NotifyFn _notify;
		private static StatsFn _stats;
		private static FeedbackFn _feedback;
		private static string _boundPath;

		/// <summary>True once the five exports are bound from the loaded melee_core.dll and the layouts check.</summary>
		public static bool Available { get; private set; }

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
			return BindFrom(_boundPath);
		}

		/// <summary>Binds from an explicit DLL path (the headless harness; the mod always goes through <see cref="TryBind"/>).</summary>
		public static bool BindFrom(string path)
		{
			Available = false;
			_read = null; _test = null; _notify = null; _stats = null; _feedback = null;
			string layout = CheckLayout();
			if (layout != null)
			{
				Why = "C# layout differs from mtb.h: " + layout;
				return false;
			}
			IntPtr h;
			try
			{
				h = NativeLibrary.Load(path);   // the same module MeleeCore loaded: one more reference, never freed
			}
			catch (Exception e)
			{
				Why = $"NativeLibrary.Load failed: {e.GetType().Name}: {e.Message}";
				return false;
			}
			_read = TryBindExport<ReadFn>(h, "mtb_read_deflect");
			_test = TryBindExport<TestFn>(h, "mtb_test_deflect");
			_notify = TryBindExport<NotifyFn>(h, "mtb_notify_deflect");
			_stats = TryBindExport<StatsFn>(h, "mtb_read_deflect_stats");
			_feedback = TryBindExport<FeedbackFn>(h, "mtb_set_victim_feedback");
			if (_read == null || _test == null || _notify == null || _stats == null || _feedback == null)
			{
				Why = "melee_core.dll has no deflect exports (mtb_read_deflect / mtb_test_deflect / mtb_notify_deflect / " +
				      "mtb_read_deflect_stats / mtb_set_victim_feedback: an MTB v2.47 DLL is needed)";
				_read = null; _test = null; _notify = null; _stats = null; _feedback = null;
				return false;
			}
			Why = null;
			Available = true;
			return true;
		}

		private static T TryBindExport<T>(IntPtr h, string name) where T : Delegate
			=> NativeLibrary.TryGetExport(h, name, out IntPtr fn) ? Marshal.GetDelegateForFunctionPointer<T>(fn) : null;

		/// <summary>The bubbles of slot's fighter (PURE). 0 or a negative MTB code.</summary>
		public static int Read(int slot, out MtbDeflectState state)
		{
			state = default;
			state.Size = StateSize;
			if (MeleeCore.Hidden(slot)) return MeleeCore.E_NO_FIGHTER;   // R16: the phantom victim is nobody's bubble
			return MeleeCore.EnterLive() && Available ? _read(slot, ref state) : MeleeCore.E_STATE;
		}

		/// <summary>The engine's own sphere test of a probe against slot's active bubbles (PURE): flags MTB_DFS_REFLECT / _ABSORB / _STALE.</summary>
		public static int Test(int slot, float x0, float y0, float x1, float y1, float radius, out uint flags)
		{
			flags = 0;
			if (!MeleeCore.EnterLive() || !Available)
				return MeleeCore.E_STATE;
			var p = new MtbDeflectProbe { Size = ProbeSize, Version = DeflectVersion, Slot = slot, X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Radius = radius };
			return _test(ref p, out flags);
		}

		/// <summary>Queues one reflect / absorb (fills magic, version, size and units first). 0, 1 (duplicate) or a negative MTB code.</summary>
		public static int Notify(ref MtbDeflect d)
		{
			if (!MeleeCore.EnterLive() || !Available)
				return MeleeCore.E_STATE;
			d.Magic = DeflectMagic;
			d.Version = DeflectVersion;
			d.Size = DeflectSize;
			d.UnitsId = MeleeCore.UnitsId;
			return _notify(ref d);
		}

		public static int ReadStats(int slot, out MtbDeflectStats stats)
		{
			stats = default;
			stats.Size = StatsSize;
			return MeleeCore.EnterLive() && Available ? _stats(slot, ref stats) : MeleeCore.E_STATE;
		}

		/// <summary>0 or <see cref="FeedbackCounter"/>. 0 or a negative MTB code.</summary>
		public static int SetVictimFeedback(uint flags) => MeleeCore.EnterLive() && Available ? _feedback(flags) : MeleeCore.E_STATE;

		public static string Describe(int rc) => rc switch
		{
			Duplicate => "MTB_DEFLECT_DUPLICATE (1, already applied or queued)",
			E_DEFLECT => "MTB_E_DEFLECT (-78, a field was refused)",
			E_DEFLECT_LATE => "MTB_E_DEFLECT_LATE (-79, the step already ran)",
			E_DEFLECT_QUEUE => "MTB_E_DEFLECT_QUEUE (-80, the queue is full)",
			E_DEFLECT_SLOT => "MTB_E_DEFLECT_SLOT (-81, the slot is not a declared human)",
			MeleeCore.E_UNSUPPORTED => "MTB_E_UNSUPPORTED (-16: a DLL built without the hitacc tag)",
			_ => MeleeCore.Describe(rc),
		};

		// ---------------------------------------------------------------- layout check (mtb.h _Static_asserts)

		private static readonly (string Field, int Offset)[] StateOffsets =
		{
			("Size", 0), ("Version", 4), ("Frame", 8), ("Slot", 12), ("Flags", 16), ("FighterKind", 20), ("MotionId", 24), ("Facing", 28),
			("ReflectX", 32), ("ReflectY", 36), ("ReflectZ", 40), ("ReflectSize", 44), ("ReflectMaxDamage", 48), ("ReflectDamageMul", 52),
			("ReflectSpeedMul", 56), ("AbsorbX", 60), ("AbsorbY", 64), ("AbsorbZ", 68), ("AbsorbSize", 72), ("ScaleY", 76), ("ShieldX", 80),
			("ShieldY", 84), ("ShieldSize", 88), ("Reserved", 92),
		};

		private static readonly (string Field, int Offset)[] ProbeOffsets =
		{
			("Size", 0), ("Version", 4), ("Slot", 8), ("X0", 12), ("Y0", 16), ("X1", 20), ("Y1", 24), ("Radius", 28),
		};

		private static readonly (string Field, int Offset)[] DeflectOffsets =
		{
			("Magic", 0), ("Version", 4), ("Size", 8), ("UnitsId", 12), ("ApplyFrame", 16), ("Slot", 20), ("Kind", 24), ("Damage", 28),
			("SrcX", 32), ("SrcY", 36), ("VelX", 40), ("VelY", 44), ("Counts", 48), ("VictimIndex", 52), ("VictimGen", 56), ("Seq", 60),
		};

		private static readonly (string Field, int Offset)[] StatsOffsets =
		{
			("Size", 0), ("Frame", 4), ("Queued", 8), ("Reflected", 12), ("Over", 16), ("Absorbed", 20), ("AbsorbedCounted", 24),
			("StaleBubble", 28), ("Duplicate", 32), ("Refused", 36), ("RefusedSlot", 40), ("Expired", 44), ("Countered", 48),
			("LastFrame", 52), ("FeedbackFlags", 56), ("Pending", 60),
		};

		/// <summary>Null if the C# structs match mtb.h's offsets and sizes exactly; otherwise what differs.</summary>
		public static string CheckLayout()
		{
			var sb = new StringBuilder();
			Check<MtbDeflectState>(StateSize, StateOffsets, sb);
			Check<MtbDeflectProbe>(ProbeSize, ProbeOffsets, sb);
			Check<MtbDeflect>(DeflectSize, DeflectOffsets, sb);
			Check<MtbDeflectStats>(StatsSize, StatsOffsets, sb);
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
