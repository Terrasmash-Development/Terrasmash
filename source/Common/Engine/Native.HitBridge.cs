// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace MeleeTerraria.Common.Engine
{
	// The hit bridge of melee_core.dll, MTB v2.6 (minor 6): ~/melee-pc/core-hit3/src/mtb.h, block "hit bridge (v2.6)",
	// and docs/HIT_BRIDGE.md (last section). Additive: MTB_VERSION stays 2, the exports are found BY NAME, and a DLL
	// without them (v2.5 and older) leaves the bridge off while everything else keeps working.
	// Every field is 4 bytes, little-endian x64, no pointers: LayoutKind.Sequential gives the C offsets, and
	// CheckLayout() proves it against the table below before the first call.
	//
	// THIS FILE MUST STAY TERRARIA-FREE (like MeleeCore.cs): a bench can compile it as-is.

	/// <summary>One live hit capsule of a fighter or an item after the last step (mtb.h MtbHitbox, 128 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbHitbox
	{
		public uint Size;
		public int OwnerKind, OwnerSlot;
		public uint ItemUid;
		public int Index, State;
		public uint Group, Activation;
		public float Damage, Radius;
		public int KbAngle;
		public uint KbGrowth, SetKb, BaseKb, Element;
		public int ShieldDamage;
		public uint Flags, UnkCount;
		public float PosX, PosY, PosZ, PrevX, PrevY, PrevZ;
		public float NpcKb, NpcLaunchSpeed;
		public uint AttackId, AttackInstance, Victims, Frame, Reserved0, Reserved1;
	}

	/// <summary>One Terraria hit for the engine (mtb.h MtbIncomingHit, 96 B). mtb_apply_hit only queues it.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbIncomingHit
	{
		public uint Magic, Version, Size, UnitsId, ApplyFrame;
		public int VictimSlot, VictimSub;
		public float Damage;
		public int KbAngle;
		public uint KbGrowth, SetKb, BaseKb, Element;
		public int HurtHeight;
		public float SrcX, SrcY, SrcVelX, SrcVelY;
		public uint Flags, SourceKind;
		public int SourceIndex;
		public uint SourceGen, Seq, Reserved;
	}

	/// <summary>The bridge's counters (mtb.h MtbHitStats, 64 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbHitStats
	{
		public uint Size, Frame, Queued, Applied, Shielded, Intangible, Invincible, LogFull, Expired, Refused, Pending;
		public float ItemDirThreshold, TipThreshold, KbToSpeed;
		/// <summary>native-v249 (row 18, MTB v2.49): ShieldRecorded counts the HiShieldOnly hits recorded on a raised Guard shield (Melee's
		/// shield damage and shieldstun); 0 before v2.49 (the field was reserved).</summary>
		public uint LastAppliedFrame, ShieldRecorded;
	}

	/// <summary>
	/// P/Invoke of the hit bridge. Bound lazily from the module MeleeCore already loaded (NativeLibrary.Load of the same
	/// path returns the same module; it is never freed, like MeleeCore's). Never throws: a missing export comes back as
	/// <see cref="Available"/> false plus <see cref="Why"/>. Single-threaded, the game thread, like every MTB call.
	/// </summary>
	public static class HitBridgeNative
	{
		public const uint HitMagic = 0x4842544D;   // bytes "M T B H"
		public const uint HitVersion = 1;
		public const int HitboxSize = 128, IncomingSize = 96, StatsSize = 64;
		public const int QueueMax = 32, Pool = 20;
		public const uint AllItems = 0xFFFFFFFF;
		public const int OwnerFighter = 0, OwnerItem = 1;
		// MtbHitbox.Flags
		public const uint HbAerial = 0x1, HbGrounded = 0x2, HbFighters = 0x4, HbGrabOnly = 0x8, HbCatch = 0x10, HbInert = 0x20,
			HbNew = 0x40, HbThrown = 0x80;
		/// <summary>MTB v2.45 (task d2e-native): a capsule of the slot's sub-fighter (the Ice Climbers' Nana); OwnerSlot is the slot.</summary>
		public const uint HbSub = 0x100;
		// MtbIncomingHit.Flags
		public const uint HiProjectile = 0x1, HiContact = 0x2, HiEnvironment = 0x4;
		/// <summary>native-v249 (row 18, MTB v2.49): offered only because the victim's shield is up: recorded on a raised Guard shield
		/// (Melee's shield damage + shieldstun) or dropped; never damage. A DLL before v2.49 ignores the flag: <see cref="ShieldOnlyAvailable"/>.</summary>
		public const uint HiShieldOnly = 0x8;
		public const uint ShieldOnlyMinor = 49;
		// Return codes of v2.6 (mtb.h): -61..-63, chosen away from the other wave-1 pieces.
		public const int E_HIT = -61, E_HIT_LATE = -62, E_HIT_QUEUE = -63;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadHbFn(int slot, [In, Out] MtbHitbox[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadItemHbFn(uint uid, [In, Out] MtbHitbox[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ApplyFn(ref MtbIncomingHit hit);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StatsFn(ref MtbHitStats stats);

		private static ReadHbFn _readHb;
		private static ReadItemHbFn _readItemHb;
		private static ApplyFn _apply;
		private static StatsFn _stats;
		private static string _boundPath;

		/// <summary>True once the four exports are bound from the loaded melee_core.dll and the layouts check.</summary>
		public static bool Available { get; private set; }

		/// <summary>native-v249 (row 18): the bound DLL is MTB v2.49 or later: <see cref="HiShieldOnly"/> hits are recorded on the shield.</summary>
		public static bool ShieldOnlyAvailable { get; private set; }

		/// <summary>nana-hits: the bound DLL takes VictimSub 1, the slot's Nana (MTB v2.50 r4, found by its two reads); an older one answers MTB_E_HIT.</summary>
		public static bool PartnerAvailable { get; private set; }

		/// <summary>Why the bridge is off (null while it was never tried or when it is on).</summary>
		public static string Why { get; private set; }

		/// <summary>
		/// Binds the exports from the DLL MeleeCore loaded. False while MeleeCore has no DLL (try again later), or for
		/// good when the DLL lacks the exports (<see cref="Why"/> says so). Cheap after the first call.
		/// </summary>
		public static bool TryBind()
		{
			if (!MeleeCore.IsLoaded)
				return false;
			if (_boundPath != null && string.Equals(_boundPath, MeleeCore.LoadedPath, StringComparison.OrdinalIgnoreCase))
				return Available;
			_boundPath = MeleeCore.LoadedPath;
			Available = false;
			ShieldOnlyAvailable = PartnerAvailable = false;
			_readHb = null; _readItemHb = null; _apply = null; _stats = null;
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
			_readHb = TryBindExport<ReadHbFn>(h, "mtb_read_hitboxes");
			_readItemHb = TryBindExport<ReadItemHbFn>(h, "mtb_read_item_hitboxes");
			_apply = TryBindExport<ApplyFn>(h, "mtb_apply_hit");
			_stats = TryBindExport<StatsFn>(h, "mtb_read_hit_stats");
			if (_readHb == null || _readItemHb == null || _apply == null || _stats == null)
			{
				Why = "melee_core.dll has no hit-bridge exports (mtb_read_hitboxes / mtb_read_item_hitboxes / mtb_apply_hit / " +
				      "mtb_read_hit_stats: an MTB v2.6 DLL is needed)";
				_readHb = null; _readItemHb = null; _apply = null; _stats = null;
				return false;
			}
			Why = null;
			Available = true;
			PartnerAvailable = NativeLibrary.TryGetExport(h, "mtb_read_hurtboxes_sub", out _) && NativeLibrary.TryGetExport(h, "mtb_read_hit_stats_sub", out _);
			ShieldOnlyAvailable = MeleeCore.AbiV2(out MtbAbiV2 abi) >= 0 && abi.Reserved0 >= ShieldOnlyMinor;   // native-v249 (row 18)
			return true;
		}

		private static T TryBindExport<T>(IntPtr h, string name) where T : Delegate
			=> NativeLibrary.TryGetExport(h, name, out IntPtr fn) ? Marshal.GetDelegateForFunctionPointer<T>(fn) : null;

		/// <summary>Live capsules of slot's fighter: the count (copies up to buf.Length), or a negative MTB code.</summary>
		public static int ReadHitboxes(int slot, MtbHitbox[] buf)
			=> MeleeCore.Hidden(slot) ? MeleeCore.E_NO_FIGHTER : MeleeCore.EnterLive() && Available ? _readHb(slot, buf, buf?.Length ?? 0) : MeleeCore.E_STATE;

		/// <summary>
		/// Task d2c-swallow: the live capsules of the HIDDEN phantom slot, which <see cref="ReadHitboxes"/> never returns. Only the
		/// star Kirby spits (the phantom in ThrownKirbyStar carries a damage capsule) is read through this; any other slot: E_SLOT.
		/// phantoms-unlimited (MTB v2.50): a phantom is a pool handle (64..79, outside player_slots), never a slot.
		/// </summary>
		public static int ReadPhantomHitboxes(int slot, MtbHitbox[] buf)
			=> !(IsPhantomHandle(slot) || MeleeCore.Hidden(slot)) ? MeleeCore.E_SLOT : MeleeCore.EnterLive() && Available ? _readHb(slot, buf, buf?.Length ?? 0) : MeleeCore.E_STATE;

		/// <summary>phantoms-unlimited: mtb.h MTB_PHANTOM_HANDLE_BASE .. + MTB_PHANTOM_POOL_MAX (the pool outside player_slots).</summary>
		public static bool IsPhantomHandle(int id) => id >= 64 && id < 64 + 16;

		/// <summary>Live capsules of one item (uid) or of every item (<see cref="AllItems"/>).</summary>
		public static int ReadItemHitboxes(uint uid, MtbHitbox[] buf)
			=> MeleeCore.EnterLive() && Available ? _readItemHb(uid, buf, buf?.Length ?? 0) : MeleeCore.E_STATE;

		/// <summary>The five header fields queue_hit checks before any other field (mtb_hit.c). Reserved stays 0.</summary>
		public static void Stamp(ref MtbIncomingHit hit)
		{
			hit.Magic = HitMagic;
			hit.Version = HitVersion;
			hit.Size = IncomingSize;
			hit.UnitsId = MeleeCore.UnitsId;
			hit.Reserved = 0;
		}

		/// <summary>Queues one hit (stamps the header first). 0 or a negative MTB code.</summary>
		public static int ApplyHit(ref MtbIncomingHit hit)
		{
			if (!MeleeCore.EnterLive() || !Available)
				return MeleeCore.E_STATE;
			Stamp(ref hit);
			return _apply(ref hit);
		}

		public static int ReadStats(out MtbHitStats stats)
		{
			stats = default;
			stats.Size = StatsSize;
			return MeleeCore.EnterLive() && Available ? _stats(ref stats) : MeleeCore.E_STATE;
		}

		public static string Describe(int rc) => rc switch
		{
			E_HIT => "MTB_E_HIT (-61, a field of the hit was refused)",
			E_HIT_LATE => "MTB_E_HIT_LATE (-62, the step already ran)",
			E_HIT_QUEUE => "MTB_E_HIT_QUEUE (-63, the queue is full)",
			MeleeCore.E_UNSUPPORTED => "MTB_E_UNSUPPORTED (-16: this melee_core.dll was built without the hitacc tag, so it cannot apply hits)",
			_ => MeleeCore.Describe(rc),
		};

		// ---------------------------------------------------------------- layout check (mtb.h _Static_asserts)

		private static readonly (string Field, int Offset)[] HitboxOffsets =
		{
			("Size", 0), ("OwnerKind", 4), ("OwnerSlot", 8), ("ItemUid", 12), ("Index", 16), ("State", 20), ("Group", 24),
			("Activation", 28), ("Damage", 32), ("Radius", 36), ("KbAngle", 40), ("KbGrowth", 44), ("SetKb", 48), ("BaseKb", 52),
			("Element", 56), ("ShieldDamage", 60), ("Flags", 64), ("UnkCount", 68), ("PosX", 72), ("PosY", 76), ("PosZ", 80),
			("PrevX", 84), ("PrevY", 88), ("PrevZ", 92), ("NpcKb", 96), ("NpcLaunchSpeed", 100), ("AttackId", 104),
			("AttackInstance", 108), ("Victims", 112), ("Frame", 116), ("Reserved0", 120), ("Reserved1", 124),
		};

		private static readonly (string Field, int Offset)[] IncomingOffsets =
		{
			("Magic", 0), ("Version", 4), ("Size", 8), ("UnitsId", 12), ("ApplyFrame", 16), ("VictimSlot", 20), ("VictimSub", 24),
			("Damage", 28), ("KbAngle", 32), ("KbGrowth", 36), ("SetKb", 40), ("BaseKb", 44), ("Element", 48), ("HurtHeight", 52),
			("SrcX", 56), ("SrcY", 60), ("SrcVelX", 64), ("SrcVelY", 68), ("Flags", 72), ("SourceKind", 76), ("SourceIndex", 80),
			("SourceGen", 84), ("Seq", 88), ("Reserved", 92),
		};

		private static readonly (string Field, int Offset)[] StatsOffsets =
		{
			("Size", 0), ("Frame", 4), ("Queued", 8), ("Applied", 12), ("Shielded", 16), ("Intangible", 20), ("Invincible", 24),
			("LogFull", 28), ("Expired", 32), ("Refused", 36), ("Pending", 40), ("ItemDirThreshold", 44), ("TipThreshold", 48),
			("KbToSpeed", 52), ("LastAppliedFrame", 56), ("ShieldRecorded", 60),
		};

		/// <summary>Null if the C# structs match mtb.h's offsets and sizes exactly; otherwise what differs.</summary>
		public static string CheckLayout()
		{
			var sb = new StringBuilder();
			Check<MtbHitbox>(HitboxSize, HitboxOffsets, sb);
			Check<MtbIncomingHit>(IncomingSize, IncomingOffsets, sb);
			Check<MtbHitStats>(StatsSize, StatsOffsets, sb);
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

	/// <summary>
	/// Why <c>queue_hit</c> returned MTB_E_HIT (-61): the first comparison that fails, in the native order
	/// (magic, version, size, units, reserved, victim slot and sub, damage, angle, the three knockbacks, element,
	/// hurt height, src, src velocity, then apply_frame more than <see cref="MaxAhead"/> past the next step).
	/// One counter per reason. The first two of a reason are logged, then every <see cref="Period"/>, so a stream
	/// refused every tick does not fill the log and a later reason is not hidden behind one "(logged once)" line.
	/// </summary>
	public static class HitRefusalLog
	{
		public const int FirstLogged = 2, Period = 600;
		/// <summary>mtb.h MTB_HIT_MAX_AHEAD. apply_frame may be at most this many steps after s_next_frame.</summary>
		public const uint MaxAhead = 4;
		// lb/forward.h HitElement: Normal, Fire, Electric, Slash, Coin, Ice.
		const uint ElNormal = 0, ElFire = 1, ElElectric = 2, ElIce = 5;

		static readonly Dictionary<string, int> _counts = new();

		public static void Reset() => _counts.Clear();

		public static int Count(string reason) => _counts.TryGetValue(reason, out int n) ? n : 0;

		/// <summary>Counts this -61. The line to log, or null when this repeat stays quiet.</summary>
		public static string Note(in MtbIncomingHit hit, uint nextFrame)
		{
			string reason = First(in hit, nextFrame);
			int n = Count(reason) + 1;
			_counts[reason] = n;
			if (n <= FirstLogged || n % Period == 0)
				return $"mtb_apply_hit: {HitBridgeNative.Describe(HitBridgeNative.E_HIT)}: {reason} (count {n})";
			return null;
		}

		/// <summary>
		/// The first failing field. <paramref name="effect"/> is queue_hit's effect (0 for mtb_apply_hit): Ice is allowed
		/// only when it is 2 or 3. <paramref name="nextFrame"/> is MtbHitStats.Frame, the native s_next_frame.
		/// </summary>
		public static string First(in MtbIncomingHit h, uint nextFrame, uint effect = 0)
		{
			if (h.Magic != HitBridgeNative.HitMagic) return "magic";
			if (h.Version != HitBridgeNative.HitVersion) return "version";
			if (h.Size != (uint)HitBridgeNative.IncomingSize) return "size";
			if (h.UnitsId != MeleeCore.UnitsId) return "units";
			if (h.Reserved != 0) return "reserved";
			if (h.VictimSlot < 0 || h.VictimSlot >= MeleeCore.MaxSlots) return "victim_slot";
			if (h.VictimSub < 0 || h.VictimSub > (HitBridgeNative.PartnerAvailable ? 1 : 0)) return "victim_sub";
			if (!float.IsFinite(h.Damage) || !(h.Damage > 0f) || h.Damage > 500f) return "damage";
			if (h.KbAngle < 0 || h.KbAngle > 361) return "angle";
			if (h.KbGrowth > 500) return "kb_growth";
			if (h.SetKb > 500) return "set_kb";
			if (h.BaseKb > 500) return "base_kb";
			bool ice = (effect == 2 || effect == 3) && h.Element == ElIce;
			if (h.Element != ElNormal && h.Element != ElFire && h.Element != ElElectric && !ice) return "element";
			if (h.HurtHeight < -1 || h.HurtHeight > 2) return "hurt_height";
			if (!float.IsFinite(h.SrcX) || !float.IsFinite(h.SrcY)) return "src";
			if (!float.IsFinite(h.SrcVelX) || !float.IsFinite(h.SrcVelY)) return "src_vel";
			if (Math.Abs(h.SrcX) > 1.0e6f || Math.Abs(h.SrcY) > 1.0e6f) return "src";
			if (Math.Abs(h.SrcVelX) > 1.0e4f || Math.Abs(h.SrcVelY) > 1.0e4f) return "src_vel";
			if (h.ApplyFrame > nextFrame + MaxAhead) return "apply_frame";
			return "unspecified";
		}
	}
}
