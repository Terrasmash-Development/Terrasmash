// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MeleeTerraria.Common.Engine
{
	// The NPC-grab seam of melee_core.dll, MTB v2.44 (minor 44): mtb.h, block "NPC grabs, phantom victim and body block
	// (v2.44)", and docs/D2_CONTACT_SEAM_DESIGN.md sections 5-6 (task d2b-grabs). Additive like the contact seam: MTB_VERSION
	// stays 2, the exports are found BY NAME, and a DLL without them (minor 43 and older) leaves grabs and the body block off
	// while everything else keeps working. Every field is 4 bytes, no pointers: LayoutKind.Sequential gives the C offsets,
	// checked by CheckLayout().
	//
	// THIS FILE MUST STAY TERRARIA-FREE (like Native.HitBridge.cs): a bench can compile it as-is.

	/// <summary>One catch of a fighter's catch capsule on a host victim (mtb.h MtbGrab, 72 B). mtb_grab_phantom only queues it.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbGrab
	{
		public uint Magic, Version, Size, UnitsId, ApplyFrame;
		public int GrabberSlot, PhantomSlot, ActionState;
		public uint Group, Activation;
		public float X, Y, Percent;
		public uint VictimKind;
		public int VictimIndex;
		public uint VictimGen, Flags, Seq;
	}

	/// <summary>The grab-side state of one slot's fighter (mtb.h MtbGrabState, 128 B). A pure read.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbGrabState
	{
		public uint Size;
		public int Slot, Exists, MotionId, Grabbing, PartnerSlot, Held;
		public float GrabTimer, Percent, Facing, KbVelX, KbVelY, KbApplied;
		public int KbAngle;
		public float KbFacing, ThrowDamage;
		public int ThrowAngle;
		public uint ThrowKbg, ThrowSetKb, ThrowBkb, ThrowElement;
		public int CatchArmed;
		public uint CatchKind;
		public int IsPhantom, Parked, Sleeping, Airborne;
		public float PosX, PosY, BodyX, BodyHalf, Nudge;
	}

	/// <summary>A host body the engine pushes against (mtb.h MtbBody, 32 B); Push is what the fighters took from it (OUT).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbBody
	{
		public int Index;
		public uint Gen;
		public float X, HalfWidth, Y, Height;
		public uint Flags;
		public float Push;
	}

	/// <summary>The seam's counters (mtb.h MtbGrabStats, 64 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbGrabStats
	{
		public uint Size, Frame, Queued, Applied, Refused, RefusedSlot, Stale, Expired, Parks, Creates, Pushes, Bodies, Pending, HumanMask;
		public int PhantomSlot;
		public uint PhantomParked;
	}

	/// <summary>native-v249 (row 63, MTB v2.49): the engine's phantom pool (mtb.h MtbPhantomPool, 32 B). A pure read.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbPhantomPool
	{
		public uint Size, EngineSlots, PhantomMask, ParkedMask, HeldMask, BuryMask, FreeMask, Reserved;
	}

	/// <summary>phantoms-unlimited (MTB v2.50): the pool outside player_slots (mtb.h MtbPhantomPool2, 48 B). A pure read.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbPhantomPool2
	{
		public uint Size, Capacity;
		public int HandleBase, IdentitySlot;
		public uint MadeMask, ParkedMask, HeldMask, BuryMask, CameraFree, LogicalBuries, Refused, Parks;
	}

	/// <summary>phantoms-unlimited (MTB v2.50): one made entry of the pool (mtb.h MtbPhantomEntry, 32 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbPhantomEntry
	{
		public int Handle;
		public uint Flags, Generation;
		public int HolderSlot, HolderSub, MotionId;
		public uint ParkedFrame, Reserved;
	}

	/// <summary>
	/// P/Invoke of the grab seam. Bound lazily from the module MeleeCore already loaded, never throws: a missing export comes
	/// back as <see cref="Available"/> false plus <see cref="Why"/>. Single-threaded, the game thread, like every MTB call.
	/// </summary>
	public static class GrabSeamNative
	{
		public const uint GrabMagic = 0x4742544D;   // bytes "M T B G"
		public const uint GrabVersion = 1;
		public const int GrabSize = 72, StateSize = 128, BodySize = 32, StatsSize = 64;
		public const int MaxBodies = 32;
		public const uint BodyGrounded = 0x1;
		public const uint VictimNpc = 1;
		/// <summary>native-v249 (row 91, MTB v2.49): MtbGrab.flags, the grabber is the slot's partner (Nana).</summary>
		public const uint FlagSub = 0x2;
		/// <summary>native-v249 (row 63): the minor of the phantom pool (several phantoms, engine-only slots 4..5) and of Nana's grab.</summary>
		public const uint PoolMinor = 49;
		/// <summary>native-v249: Melee's player slots (MTB_ENGINE_SLOTS); 4..5 are engine-only (phantoms only).</summary>
		public const int EngineSlots = 6;
		public const int PoolSize = 32;
		/// <summary>phantoms-unlimited (MTB v2.50, mtb.h "phantoms-unlimited (v2.50)" 1): the phantoms live in an engine pool OUTSIDE
		/// player_slots, named by handles HandleBase + i (i 0..PoolCapacity-1); no engine slot ever holds one.</summary>
		public const uint UnlimitedMinor = 50;
		public const int HandleBase = 64, PoolCapacity = 16, Pool2Size = 48, PoolEntrySize = 32;
		// Return codes of v2.44 (mtb.h): -69..-73.
		public const int E_GRAB = -69, E_GRAB_LATE = -70, E_GRAB_BUSY = -71, E_GRAB_SLOT = -72, E_PHANTOM = -73;
		// Common motion ids (ft/kinds/ftCommon/forward.h) the host reads back.
		public const int MotionCatch = 212, MotionCatchDash = 214, MotionCatchWait = 216, MotionCatchAttack = 217, MotionCatchCut = 218,
			MotionThrowF = 219, MotionThrowB = 220, MotionThrowHi = 221, MotionThrowLw = 222, MotionCaptureCut = 229,
			MotionThrownF = 239, MotionThrownLw = 242, MotionDamageHi1 = 75, MotionDamageFlyRoll = 91, MotionDamageFall = 38;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SlotFn(int slot);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ParkFn(int slot, int force);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GrabFn(ref MtbGrab g);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadGrabFn(int slot, ref MtbGrabState s);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetBodiesFn([In] MtbBody[] b, int n, uint mask);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadBodiesFn([In, Out] MtbBody[] b, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StatsFn(ref MtbGrabStats s);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PoolFn(ref MtbPhantomPool p);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadGrabSubFn(int slot, int sub, ref MtbGrabState s);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Pool2Fn(ref MtbPhantomPool2 p, [In, Out] MtbPhantomEntry[] e, int cap);

		private static SlotFn _create;
		private static ParkFn _park;
		private static GrabFn _grab;
		private static ReadGrabFn _read;
		private static SetBodiesFn _setBodies;
		private static ReadBodiesFn _readBodies;
		private static StatsFn _stats;
		private static PoolFn _pool;               // native-v249 (v2.49): optional
		private static ReadGrabSubFn _readSub;     // native-v249 (v2.49): optional
		private static Pool2Fn _pool2;             // phantoms-unlimited (v2.50): optional
		private static string _boundPath;

		/// <summary>True once the seven exports are bound from the loaded melee_core.dll and the layouts check.</summary>
		public static bool Available { get; private set; }

		/// <summary>
		/// native-v249 (rows 63 and 91): the bound DLL is MTB v2.49 or later with mtb_read_phantom_pool and mtb_read_grab_sub: several
		/// phantoms at once (R2: only engine-only slots 4..5), and Nana's grab (FlagSub). Before it: one
		/// phantom in a free slot 1..3, Popo's grab only (v2.44's rules).
		/// </summary>
		public static bool PoolAvailable { get; private set; }

		/// <summary>
		/// phantoms-unlimited: the bound DLL is MTB v2.50 or later with mtb_read_phantom_pool2: the phantoms are the engine's pool
		/// outside player_slots (handles <see cref="HandleBase"/> + i). Before it the host makes no phantom (v2.49 put them in slots 4..5).
		/// </summary>
		public static bool UnlimitedAvailable { get; private set; }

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
			Clear();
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
			_create = TryBindExport<SlotFn>(h, "mtb_phantom_create");
			_park = TryBindExport<ParkFn>(h, "mtb_phantom_park");
			_grab = TryBindExport<GrabFn>(h, "mtb_grab_phantom");
			_read = TryBindExport<ReadGrabFn>(h, "mtb_read_grab");
			_setBodies = TryBindExport<SetBodiesFn>(h, "mtb_set_bodies");
			_readBodies = TryBindExport<ReadBodiesFn>(h, "mtb_read_bodies");
			_stats = TryBindExport<StatsFn>(h, "mtb_read_grab_stats");
			if (_create == null || _park == null || _grab == null || _read == null || _setBodies == null || _readBodies == null || _stats == null)
			{
				Why = "melee_core.dll has no NPC-grab exports (mtb_phantom_create / mtb_phantom_park / mtb_grab_phantom / mtb_read_grab / " +
				      "mtb_set_bodies / mtb_read_bodies / mtb_read_grab_stats: an MTB v2.44 DLL is needed)";
				Clear();
				return false;
			}
			Why = null;
			Available = true;
			_pool = TryBindExport<PoolFn>(h, "mtb_read_phantom_pool");
			_readSub = TryBindExport<ReadGrabSubFn>(h, "mtb_read_grab_sub");
			PoolAvailable = _pool != null && _readSub != null && MeleeCore.AbiV2(out MtbAbiV2 abi) >= 0 && abi.Reserved0 >= PoolMinor;
			_pool2 = TryBindExport<Pool2Fn>(h, "mtb_read_phantom_pool2");
			UnlimitedAvailable = PoolAvailable && _pool2 != null && MeleeCore.AbiV2(out MtbAbiV2 abi2) >= 0 && abi2.Reserved0 >= UnlimitedMinor;
			return true;
		}

		private static void Clear()
		{
			_create = null; _park = null; _grab = null; _read = null; _setBodies = null; _readBodies = null; _stats = null;
			_pool = null; _readSub = null; _pool2 = null;
			PoolAvailable = false;
			UnlimitedAvailable = false;
		}

		private static T TryBindExport<T>(IntPtr h, string name) where T : Delegate
			=> NativeLibrary.TryGetExport(h, name, out IntPtr fn) ? Marshal.GetDelegateForFunctionPointer<T>(fn) : null;

		/// <summary>Creates the phantom (a Sandbag) in a free slot 1..3 and parks it (v2.49 R2: only engine-only slots 4..5; v2.50: slot is a
		/// pool handle, HandleBase + i, outside player_slots). 0 or a negative MTB code.</summary>
		public static int PhantomCreate(int slot) => MeleeCore.EnterLive() && Available ? _create(slot) : MeleeCore.E_STATE;

		/// <summary>Parks the phantom again (force: the grabber lets go first). 0 or a negative MTB code.</summary>
		public static int PhantomPark(int slot, bool force) => MeleeCore.EnterLive() && Available ? _park(slot, force ? 1 : 0) : MeleeCore.E_STATE;

		/// <summary>Queues one catch (fills magic, version, size and units first). 0 or a negative MTB code.</summary>
		public static int GrabPhantom(ref MtbGrab g) => GrabPhantom(ref g, 0u);

		/// <summary>
		/// Queues one catch with MtbGrab.flags (task d2c-swallow, MTB v2.46: SwallowSeamNative.FlagSwallow lets Kirby's inhale and
		/// Yoshi's egg lay take the phantom; a v2.44 / v2.45 DLL refuses any flag with MTB_E_GRAB). 0 or a negative MTB code.
		/// </summary>
		public static int GrabPhantom(ref MtbGrab g, uint flags)
		{
			if (!MeleeCore.EnterLive() || !Available)
				return MeleeCore.E_STATE;
			g.Magic = GrabMagic;
			g.Version = GrabVersion;
			g.Size = GrabSize;
			g.UnitsId = MeleeCore.UnitsId;
			g.Flags = flags;
			return _grab(ref g);
		}

		public static int ReadGrab(int slot, out MtbGrabState s)
		{
			s = default;
			s.Size = StateSize;
			return MeleeCore.EnterLive() && Available ? _read(slot, ref s) : MeleeCore.E_STATE;
		}

		/// <summary>native-v249 (row 91): sub 0 = <see cref="ReadGrab"/>, sub 1 = the slot's Nana (Exists 0 without her). E_UNSUPPORTED before v2.49.</summary>
		public static int ReadGrabSub(int slot, int sub, out MtbGrabState s)
		{
			s = default;
			s.Size = StateSize;
			if (sub == 0)
				return ReadGrab(slot, out s);
			return MeleeCore.EnterLive() && Available && PoolAvailable ? _readSub(slot, sub, ref s) : MeleeCore.E_UNSUPPORTED;
		}

		/// <summary>native-v249 (row 63): the engine's pool of phantoms. E_UNSUPPORTED before v2.49.</summary>
		public static int ReadPool(out MtbPhantomPool p)
		{
			p = default;
			p.Size = PoolSize;
			return MeleeCore.EnterLive() && Available && PoolAvailable ? _pool(ref p) : MeleeCore.E_UNSUPPORTED;
		}

		/// <summary>phantoms-unlimited (v2.50): the pool outside player_slots: the number of made entries, or a negative MTB code
		/// (E_UNSUPPORTED before v2.50).</summary>
		public static int ReadPool2(out MtbPhantomPool2 p, MtbPhantomEntry[] entries = null)
		{
			p = default;
			p.Size = Pool2Size;
			return MeleeCore.EnterLive() && Available && UnlimitedAvailable ? _pool2(ref p, entries, entries?.Length ?? 0) : MeleeCore.E_UNSUPPORTED;
		}

		/// <summary>The bodies for the NEXT step (n 0 clears) and the slots they push. 0 or a negative MTB code.</summary>
		public static int SetBodies(MtbBody[] bodies, int n, uint slotMask) => MeleeCore.EnterLive() && Available ? _setBodies(bodies, n, slotMask) : MeleeCore.E_STATE;

		/// <summary>The bodies of the last step with their push results: the count, or a negative MTB code.</summary>
		public static int ReadBodies(MtbBody[] buf) => MeleeCore.EnterLive() && Available ? _readBodies(buf, buf?.Length ?? 0) : MeleeCore.E_STATE;

		public static int ReadStats(out MtbGrabStats stats)
		{
			stats = default;
			stats.Size = StatsSize;
			return MeleeCore.EnterLive() && Available ? _stats(ref stats) : MeleeCore.E_STATE;
		}

		public static string Describe(int rc) => rc switch
		{
			E_GRAB => "MTB_E_GRAB (-69, a field of the grab was refused, or the queue is full)",
			E_GRAB_LATE => "MTB_E_GRAB_LATE (-70, the step already ran)",
			E_GRAB_BUSY => "MTB_E_GRAB_BUSY (-71, the phantom is not parked)",
			E_GRAB_SLOT => "MTB_E_GRAB_SLOT (-72, the grabber is not a declared human, or the slot is not the phantom)",
			E_PHANTOM => "MTB_E_PHANTOM (-73, the handle is made already, the camera budget is spent, or an engine slot: v2.50 never puts a phantom in a slot)",
			MeleeCore.E_UNSUPPORTED => "MTB_E_UNSUPPORTED (-16: a DLL built without the grabacc tag)",
			_ => MeleeCore.Describe(rc),
		};

		// ---------------------------------------------------------------- layout check (mtb.h _Static_asserts)

		private static readonly (string Field, int Offset)[] GrabOffsets =
		{
			("Magic", 0), ("Version", 4), ("Size", 8), ("UnitsId", 12), ("ApplyFrame", 16), ("GrabberSlot", 20), ("PhantomSlot", 24),
			("ActionState", 28), ("Group", 32), ("Activation", 36), ("X", 40), ("Y", 44), ("Percent", 48), ("VictimKind", 52),
			("VictimIndex", 56), ("VictimGen", 60), ("Flags", 64), ("Seq", 68),
		};

		private static readonly (string Field, int Offset)[] StateOffsets =
		{
			("Size", 0), ("Slot", 4), ("Exists", 8), ("MotionId", 12), ("Grabbing", 16), ("PartnerSlot", 20), ("Held", 24), ("GrabTimer", 28),
			("Percent", 32), ("Facing", 36), ("KbVelX", 40), ("KbVelY", 44), ("KbApplied", 48), ("KbAngle", 52), ("KbFacing", 56),
			("ThrowDamage", 60), ("ThrowAngle", 64), ("ThrowKbg", 68), ("ThrowSetKb", 72), ("ThrowBkb", 76), ("ThrowElement", 80),
			("CatchArmed", 84), ("CatchKind", 88), ("IsPhantom", 92), ("Parked", 96), ("Sleeping", 100), ("Airborne", 104),
			("PosX", 108), ("PosY", 112), ("BodyX", 116), ("BodyHalf", 120), ("Nudge", 124),
		};

		private static readonly (string Field, int Offset)[] BodyOffsets =
		{
			("Index", 0), ("Gen", 4), ("X", 8), ("HalfWidth", 12), ("Y", 16), ("Height", 20), ("Flags", 24), ("Push", 28),
		};

		private static readonly (string Field, int Offset)[] StatsOffsets =
		{
			("Size", 0), ("Frame", 4), ("Queued", 8), ("Applied", 12), ("Refused", 16), ("RefusedSlot", 20), ("Stale", 24), ("Expired", 28),
			("Parks", 32), ("Creates", 36), ("Pushes", 40), ("Bodies", 44), ("Pending", 48), ("HumanMask", 52), ("PhantomSlot", 56), ("PhantomParked", 60),
		};

		private static readonly (string Field, int Offset)[] PoolOffsets =
		{
			("Size", 0), ("EngineSlots", 4), ("PhantomMask", 8), ("ParkedMask", 12), ("HeldMask", 16), ("BuryMask", 20), ("FreeMask", 24), ("Reserved", 28),
		};

		private static readonly (string Field, int Offset)[] Pool2Offsets =
		{
			("Size", 0), ("Capacity", 4), ("HandleBase", 8), ("IdentitySlot", 12), ("MadeMask", 16), ("ParkedMask", 20), ("HeldMask", 24),
			("BuryMask", 28), ("CameraFree", 32), ("LogicalBuries", 36), ("Refused", 40), ("Parks", 44),
		};

		private static readonly (string Field, int Offset)[] EntryOffsets =
		{
			("Handle", 0), ("Flags", 4), ("Generation", 8), ("HolderSlot", 12), ("HolderSub", 16), ("MotionId", 20), ("ParkedFrame", 24), ("Reserved", 28),
		};

		/// <summary>Null if the C# structs match mtb.h's offsets and sizes exactly; otherwise what differs.</summary>
		public static string CheckLayout()
		{
			var sb = new StringBuilder();
			Check<MtbGrab>(GrabSize, GrabOffsets, sb);
			Check<MtbGrabState>(StateSize, StateOffsets, sb);
			Check<MtbBody>(BodySize, BodyOffsets, sb);
			Check<MtbGrabStats>(StatsSize, StatsOffsets, sb);
			Check<MtbPhantomPool>(PoolSize, PoolOffsets, sb);
			Check<MtbPhantomPool2>(Pool2Size, Pool2Offsets, sb);       // phantoms-unlimited (v2.50)
			Check<MtbPhantomEntry>(PoolEntrySize, EntryOffsets, sb);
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
