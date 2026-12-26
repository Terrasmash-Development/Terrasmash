// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>One item's extra state (mtb.h MtbItemExt, 48 B; MTB v2.20, docs/ITEMS_TERRARIA.md "Ronda 3").</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbItemExt
	{
		public uint Size;          //  0 in: sizeof; out: bytes written
		public uint Uid;           //  4
		public int Kind;           //  8
		public byte Misc0, Misc1, Misc2, Misc3; // 12 Slippi item-update misc bytes (misc[1] = the turnip's face)
		public int Variant;        // 16 turnip face 0..7, else -1
		public int BaseDamage;     // 20 turnip: the face's damage, else -1
		public int HolderSlot;     // 24 slot whose fighter holds it, else -1
		public uint Flags;         // 28 NativeItems.Ix*
		public float DamageTaken;  // 32
		public int HoldKind;       // 36
		public uint Reserved0, Reserved1; // 40
	}

	/// <summary>
	/// MTB v2.20 (melee_core.dll, mtb.h block "items (v2.20)"; docs/ITEMS_TERRARIA.md "Ronda 3: objetos de Peach"): what the
	/// host needs from the items Peach's down-B pulls (turnips with their 8 faces, the Bob-omb, Mr. Saturn, the Beam Sword).
	///   mtb_read_item_ext(uid, out): pure read; the turnip's face (Variant), the Slippi misc bytes, the holder slot.
	///   mtb_note_item_hit_npc(uid, damage, x, y): the hit bridge struck an NPC with that item's hitbox; the engine runs the
	///     item's own reaction (a thrown turnip or Beam Sword bounces, a Bob-omb explodes, Mr. Saturn bounces) at the start
	///     of the next step, as Melee does when an item strikes another item. 1 queued, 0 not applied by rule (held item, or
	///     a kind outside IxNoteOk), negative MeleeCore.E_*.
	///   mtb_read_item_note_stats(out3): queued / applied / dropped.
	/// Optional exports found by name in the DLL MeleeCore already loaded (as NativeAccessory does): a DLL without them keeps
	/// working; then every turnip shows the file's own face and items pass through NPCs as before. Single-threaded by
	/// contract (the game thread). Never throws. Terraria-free.
	/// </summary>
	public static class NativeItems
	{
		public const int ExtSize = 48;
		public const uint IxHeld = 0x1, IxGrabbable = 0x2, IxHitlag = 0x4, IxNoteOk = 0x8;
		/// <summary>MtbAbiV2.reserved0 of the DLL that brought these exports (informative: the host finds them by name).</summary>
		public const uint MinorVersion = 20;
		public const int KindTurnip = 99, KindBombHei = 6, KindDosei = 7, KindSword = 12;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadExtFn(uint uid, ref MtbItemExt ext);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NoteFn(uint uid, float damage, float x, float y);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NoteStatsFn([Out] uint[] out3);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SeedFn(uint seed);

		private static ReadExtFn _readExt;
		private static NoteFn _note;
		private static NoteStatsFn _noteStats;
		private static SeedFn _seed;
		private static string _boundPath;
		private static bool _bound;

		/// <summary>Why the last binding failed, or null.</summary>
		public static string BindError { get; private set; }

		private static void Bind()
		{
			string path = MeleeCore.IsLoaded ? MeleeCore.LoadedPath : null;
			if (_bound && string.Equals(path, _boundPath, StringComparison.OrdinalIgnoreCase))
				return;
			_readExt = null;
			_note = null;
			_noteStats = null;
			_seed = null;
			_boundPath = path;
			_bound = path != null;
			BindError = null;
			if (path == null)
				return;
			try
			{
				// the layout test of mtb.h (MTB_ASSERT_SIZE / MTB_ASSERT_OFF of MtbItemExt)
				if (Marshal.SizeOf<MtbItemExt>() != ExtSize || (int)Marshal.OffsetOf<MtbItemExt>(nameof(MtbItemExt.Misc0)) != 12
				    || (int)Marshal.OffsetOf<MtbItemExt>(nameof(MtbItemExt.Variant)) != 16 || (int)Marshal.OffsetOf<MtbItemExt>(nameof(MtbItemExt.Flags)) != 28
				    || (int)Marshal.OffsetOf<MtbItemExt>(nameof(MtbItemExt.HoldKind)) != 36)
				{
					BindError = $"MtbItemExt layout differs from mtb.h (size {Marshal.SizeOf<MtbItemExt>()}, want {ExtSize})";
					return;
				}
				if (MeleeCore.TryGetLoadedExport("mtb_read_item_ext", out IntPtr r))
					_readExt = Marshal.GetDelegateForFunctionPointer<ReadExtFn>(r);
				if (MeleeCore.TryGetLoadedExport("mtb_note_item_hit_npc", out IntPtr n))
					_note = Marshal.GetDelegateForFunctionPointer<NoteFn>(n);
				if (MeleeCore.TryGetLoadedExport("mtb_read_item_note_stats", out IntPtr s))
					_noteStats = Marshal.GetDelegateForFunctionPointer<NoteStatsFn>(s);
				if (MeleeCore.TryGetLoadedExport("mtb_set_rng_seed", out IntPtr sd))   // MTB v2 (every DLL): ItemsLab only
					_seed = Marshal.GetDelegateForFunctionPointer<SeedFn>(sd);
			}
			catch (Exception e)
			{
				_readExt = null;
				_note = null;
				_noteStats = null;
				_seed = null;
				BindError = $"binding the v2.20 item exports failed: {e.GetType().Name}: {e.Message}";
			}
		}

		/// <summary>True when the loaded melee_core.dll exports mtb_read_item_ext.</summary>
		public static bool HasExt
		{
			get { Bind(); return _readExt != null; }
		}

		/// <summary>True when the loaded melee_core.dll exports mtb_note_item_hit_npc.</summary>
		public static bool HasNote
		{
			get { Bind(); return _note != null; }
		}

		/// <summary>MeleeCore.OK and ext filled, or a negative MeleeCore.E_* (E_STATE without the export).</summary>
		public static int ReadExt(uint uid, out MtbItemExt ext)
		{
			ext = new MtbItemExt { Size = ExtSize, Variant = -1, BaseDamage = -1, HolderSlot = -1 };
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			if (_readExt == null) return MeleeCore.E_STATE;
			return _readExt(uid, ref ext);
		}

		/// <summary>The slot whose fighter holds item uid (MtbItemExt.HolderSlot, -1 when no fighter does), or <paramref name="unknown"/> when the export or the item is missing.</summary>
		public static int HolderOf(uint uid, int unknown) => ReadExt(uid, out MtbItemExt e) == MeleeCore.OK ? e.HolderSlot : unknown;

		/// <summary>The turnip's face 0..7 of item uid, or -1 (another kind, no export, no such item).</summary>
		public static int Variant(uint uid) => ReadExt(uid, out MtbItemExt e) == MeleeCore.OK ? e.Variant : -1;

		/// <summary>1 queued, 0 not applied by rule, negative MeleeCore.E_* (E_STATE without the export).</summary>
		public static int NoteHitNpc(uint uid, float damage, float x, float y)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			return _note != null ? _note(uid, damage, x, y) : MeleeCore.E_STATE;
		}

		/// <summary>queued, applied, dropped; false without the export.</summary>
		public static bool NoteStats(out uint queued, out uint applied, out uint dropped)
		{
			queued = applied = dropped = 0;
			if (!MeleeCore.EnterLive()) return false;
			Bind();
			if (_noteStats == null) return false;
			var o = new uint[3];
			if (_noteStats(o) != MeleeCore.OK) return false;
			queued = o[0]; applied = o[1]; dropped = o[2];
			return true;
		}

		/// <summary>LAB ONLY (ItemsLab, MELEE_LAB_PULL_SEED): writes the game's RNG seed (mtb_set_rng_seed). E_STATE without it.</summary>
		public static int SetRngSeedForLab(uint seed)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			return _seed != null ? _seed(seed) : MeleeCore.E_STATE;
		}

		/// <summary>Forgets the binding (the mod unloads; the DLL itself stays loaded, as MeleeCore documents).</summary>
		public static void Forget()
		{
			_readExt = null;
			_note = null;
			_noteStats = null;
			_seed = null;
			_boundPath = null;
			_bound = false;
			BindError = null;
		}
	}
}
