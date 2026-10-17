// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MeleeTerraria.Common.Engine
{
	// The contact feedback seam of melee_core.dll, MTB v2.42 (minor 42): mtb.h, block "contact feedback (v2.42)", and
	// docs/D2_CONTACT_SEAM_DESIGN.md (task d2-contact-u06). Additive like the hit bridge: MTB_VERSION stays 2, the exports are
	// found BY NAME, and a DLL without them (minor 41 and older) leaves the seam off while everything else keeps working.
	// Every field is 4 bytes, no pointers: LayoutKind.Sequential gives the C offsets, checked by CheckLayout().
	//
	// THIS FILE MUST STAY TERRARIA-FREE (like Native.HitBridge.cs): a bench can compile it as-is.

	/// <summary>One contact of a fighter's capsule with a host victim (mtb.h MtbContact, 80 B). mtb_notify_contact only queues it.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbContact
	{
		public uint Magic, Version, Size, UnitsId, ApplyFrame;
		public int AttackerSlot, OwnerKind;
		public uint ItemUid;
		public int HitboxIndex;
		public uint Group, Activation, AttackId, AttackInstance;
		public float Damage;
		public uint VictimKind;
		public int VictimIndex;
		public uint VictimGen, Flags, Seq;
		public int ActionState;
	}

	/// <summary>The seam's counters (mtb.h MtbContactStats, 64 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbContactStats
	{
		public uint Size, Frame, Queued, Applied, StaleAction, StaleActivation, Duplicate, Refused, RefusedSlot, Expired, Pending,
			LastAppliedFrame, HumanMask;
		public float LastAppliedDamage;
		public uint Reserved0, Reserved1;
	}

	/// <summary>
	/// P/Invoke of the contact seam. Bound lazily from the module MeleeCore already loaded, never throws: a missing export comes
	/// back as <see cref="Available"/> false plus <see cref="Why"/>. Single-threaded, the game thread, like every MTB call.
	/// </summary>
	public static class ContactSeamNative
	{
		public const uint ContactMagic = 0x4342544D;   // bytes "M T B C"
		public const uint ContactVersion = 1;
		public const int ContactSize = 80, StatsSize = 64;
		public const int Duplicate = 1;
		public const uint VictimNpc = 1, VictimProjectile = 2;
		// Return codes of v2.42 (mtb.h): -64..-67.
		public const int E_CONTACT = -64, E_CONTACT_LATE = -65, E_CONTACT_QUEUE = -66, E_CONTACT_SLOT = -67;
		/// <summary>MtbContact.Flags, MTB v2.45 (task d2e-native): a DETECTION capsule (Inert, damage 0) touched the victim.</summary>
		public const uint ContactDetect = 0x1;
		/// <summary>The MtbAbiV2 minor that brought the detection contact (older DLLs refuse any flag with MTB_E_CONTACT).</summary>
		public const uint DetectMinor = 45;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NotifyFn(ref MtbContact c);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StatsFn(ref MtbContactStats stats);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SlotsFn(uint mask);

		private static NotifyFn _notify;
		private static StatsFn _stats;
		private static SlotsFn _slots;
		private static string _boundPath;

		/// <summary>True once the three exports are bound from the loaded melee_core.dll and the layouts check.</summary>
		public static bool Available { get; private set; }

		/// <summary>True when the bound DLL also takes detection contacts (ContactDetect): MtbAbiV2.reserved0 >= 45.</summary>
		public static bool DetectAvailable { get; private set; }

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
			DetectAvailable = false;
			_notify = null; _stats = null; _slots = null;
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
			_notify = TryBindExport<NotifyFn>(h, "mtb_notify_contact");
			_stats = TryBindExport<StatsFn>(h, "mtb_read_contact_stats");
			_slots = TryBindExport<SlotsFn>(h, "mtb_set_contact_slots");
			if (_notify == null || _stats == null || _slots == null)
			{
				Why = "melee_core.dll has no contact-seam exports (mtb_notify_contact / mtb_read_contact_stats / mtb_set_contact_slots: " +
				      "an MTB v2.42 DLL is needed)";
				_notify = null; _stats = null; _slots = null;
				return false;
			}
			Why = null;
			Available = true;
			DetectAvailable = MeleeCore.AbiV2(out MtbAbiV2 abi) >= 0 && abi.Reserved0 >= DetectMinor;   // v2.45: the detection contact
			return true;
		}

		private static T TryBindExport<T>(IntPtr h, string name) where T : Delegate
			=> NativeLibrary.TryGetExport(h, name, out IntPtr fn) ? Marshal.GetDelegateForFunctionPointer<T>(fn) : null;

		/// <summary>Queues one contact (fills magic, version, size and units first). 0, 1 (duplicate) or a negative MTB code.</summary>
		public static int Notify(ref MtbContact c)
		{
			if (!MeleeCore.EnterLive() || !Available)
				return MeleeCore.E_STATE;
			c.Magic = ContactMagic;
			c.Version = ContactVersion;
			c.Size = ContactSize;
			c.UnitsId = MeleeCore.UnitsId;
			c.Flags &= ContactDetect;   // v2.45: the only flag a contact may carry (a detection); everything else stays 0 as in v2.42
			return _notify(ref c);
		}

		public static int ReadStats(out MtbContactStats stats)
		{
			stats = default;
			stats.Size = StatsSize;
			return MeleeCore.EnterLive() && Available ? _stats(ref stats) : MeleeCore.E_STATE;
		}

		/// <summary>Bit i = slot i may receive contacts (the human fighters, R29). 0 or a negative MTB code.</summary>
		public static int SetSlots(uint humanMask) => MeleeCore.EnterLive() && Available ? _slots(humanMask) : MeleeCore.E_STATE;

		public static string Describe(int rc) => rc switch
		{
			Duplicate => "MTB_CONTACT_DUPLICATE (1, already applied or queued)",
			E_CONTACT => "MTB_E_CONTACT (-64, a field of the contact was refused)",
			E_CONTACT_LATE => "MTB_E_CONTACT_LATE (-65, the step already ran)",
			E_CONTACT_QUEUE => "MTB_E_CONTACT_QUEUE (-66, the queue is full)",
			E_CONTACT_SLOT => "MTB_E_CONTACT_SLOT (-67, the slot is not a declared human)",
			MeleeCore.E_UNSUPPORTED => "MTB_E_UNSUPPORTED (-16: an item or thrown hitbox, or a DLL built without the hitacc tag)",
			_ => MeleeCore.Describe(rc),
		};

		// ---------------------------------------------------------------- layout check (mtb.h _Static_asserts)

		private static readonly (string Field, int Offset)[] ContactOffsets =
		{
			("Magic", 0), ("Version", 4), ("Size", 8), ("UnitsId", 12), ("ApplyFrame", 16), ("AttackerSlot", 20), ("OwnerKind", 24),
			("ItemUid", 28), ("HitboxIndex", 32), ("Group", 36), ("Activation", 40), ("AttackId", 44), ("AttackInstance", 48),
			("Damage", 52), ("VictimKind", 56), ("VictimIndex", 60), ("VictimGen", 64), ("Flags", 68), ("Seq", 72), ("ActionState", 76),
		};

		private static readonly (string Field, int Offset)[] StatsOffsets =
		{
			("Size", 0), ("Frame", 4), ("Queued", 8), ("Applied", 12), ("StaleAction", 16), ("StaleActivation", 20), ("Duplicate", 24),
			("Refused", 28), ("RefusedSlot", 32), ("Expired", 36), ("Pending", 40), ("LastAppliedFrame", 44), ("HumanMask", 48),
			("LastAppliedDamage", 52), ("Reserved0", 56), ("Reserved1", 60),
		};

		/// <summary>Null if the C# structs match mtb.h's offsets and sizes exactly; otherwise what differs.</summary>
		public static string CheckLayout()
		{
			var sb = new StringBuilder();
			Check<MtbContact>(ContactSize, ContactOffsets, sb);
			Check<MtbContactStats>(StatsSize, StatsOffsets, sb);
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
