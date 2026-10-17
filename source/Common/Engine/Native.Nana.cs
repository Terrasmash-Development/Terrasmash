// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// MTB v2.8 (melee_core.dll, mtb.h block "nana (v2.8)"; docs/FIGHTERS_3D.md "Nana: implementación"): a player slot's
	/// sub-fighter, the Ice Climbers' Nana.
	///   mtb_read_pose_sub(slot, sub, what, buf, cap): sub 0 is exactly mtb_read_pose; sub 1 is Nana's snapshot (the same
	///     layout, pure, all-or-nothing, size query with buf null or cap too small), header source 2, id = slot, kind 11.
	///     No Nana (another fighter, Zelda/Sheik's inactive form, Nana dead): MTB_E_NO_FIGHTER (-9), nothing written.
	///   mtb_read_state_sub(slot, sub, out): Nana's MtbFighterState (112 B); sub 0 is exactly mtb_read_state_slot.
	/// Both exports are optional and found by name in the DLL MeleeCore already loaded (TryLoad of the same path returns the
	/// same module): a DLL without them keeps working and Popo is drawn alone. MeleeCore is not a partial class and is not
	/// edited; this class binds on its own and re-binds if MeleeCore's DLL changes. Terraria-free, like MeleeCore.
	/// Single-threaded by contract (the game thread), like every MTB call. Never throws.
	/// </summary>
	public static class NativeNana
	{
		public const int SubMain = 0, SubPartner = 1;
		/// <summary>MtbPoseHeader.source (offset 20): 0 fighter, 1 item, 2 a slot's partner (Nana).</summary>
		public const int PoseSourceSub = 2;
		public const int FighterKindPopo = 10, FighterKindNana = 11;
		/// <summary>MtbAbiV2.reserved0 of the DLL that brought these exports (informative: the host finds them by name).</summary>
		public const uint MinorVersion = 8;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadPoseSubFn(int slot, int sub, uint what, [In, Out] byte[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadStateSubFn(int slot, int sub, out MtbFighterState state);

		private static ReadPoseSubFn _readPoseSub;
		private static ReadStateSubFn _readStateSub;
		private static string _boundPath;
		private static bool _bound;

		/// <summary>Why the last binding failed, or null.</summary>
		public static string BindError { get; private set; }

		private static void Bind()
		{
			string path = MeleeCore.IsLoaded ? MeleeCore.LoadedPath : null;
			if (_bound && string.Equals(path, _boundPath, StringComparison.OrdinalIgnoreCase))
				return;
			_readPoseSub = null;
			_readStateSub = null;
			_boundPath = path;
			_bound = path != null;
			BindError = null;
			if (path == null)
				return;
			try
			{
				if (!NativeLibrary.TryLoad(path, out IntPtr h))
				{
					BindError = $"NativeLibrary.TryLoad('{path}') failed";
					return;
				}
				if (NativeLibrary.TryGetExport(h, "mtb_read_pose_sub", out IntPtr p))
					_readPoseSub = Marshal.GetDelegateForFunctionPointer<ReadPoseSubFn>(p);
				if (NativeLibrary.TryGetExport(h, "mtb_read_state_sub", out IntPtr s))
					_readStateSub = Marshal.GetDelegateForFunctionPointer<ReadStateSubFn>(s);
			}
			catch (Exception e)
			{
				_readPoseSub = null;
				_readStateSub = null;
				BindError = $"binding mtb_read_pose_sub / mtb_read_state_sub failed: {e.GetType().Name}: {e.Message}";
			}
		}

		/// <summary>True when the loaded melee_core.dll exports mtb_read_pose_sub.</summary>
		public static bool HasPoseSub
		{
			get { Bind(); return _readPoseSub != null; }
		}

		/// <summary>True when the loaded melee_core.dll exports mtb_read_state_sub.</summary>
		public static bool HasStateSub
		{
			get { Bind(); return _readStateSub != null; }
		}

		/// <summary>Bytes the snapshot needs; writes only when cap >= that (all or nothing). E_STATE without the export.</summary>
		public static int ReadPoseSub(int slot, int sub, uint what, byte[] buf, int cap)
		{
			if (MeleeCore.Hidden(slot)) return MeleeCore.E_NO_FIGHTER;   // R16: the phantom victim is never read here
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			if (_readPoseSub == null) return MeleeCore.E_STATE;
			if (buf == null) cap = 0;
			else if (cap > buf.Length) cap = buf.Length;
			return _readPoseSub(slot, sub, what, buf, cap);
		}

		/// <summary>The partner's state. E_NO_FIGHTER (exists 0) without one; E_STATE without the export.</summary>
		public static int ReadStateSub(int slot, int sub, out MtbFighterState s)
		{
			s = default;
			if (MeleeCore.Hidden(slot)) return MeleeCore.E_NO_FIGHTER;   // R16: the phantom victim is never read here
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			return _readStateSub != null ? _readStateSub(slot, sub, out s) : MeleeCore.E_STATE;
		}

		/// <summary>Forgets the binding (the mod unloads; the DLL itself stays loaded, as MeleeCore documents).</summary>
		public static void Forget()
		{
			_readPoseSub = null;
			_readStateSub = null;
			_boundPath = null;
			_bound = false;
			BindError = null;
		}
	}
}
