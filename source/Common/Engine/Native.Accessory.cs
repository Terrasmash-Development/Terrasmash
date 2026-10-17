// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// MTB v2.19 (melee_core.dll, mtb.h block "accessory and chain links (v2.19)"; docs/ARTICLES_MODELS.md "Rayo de agarre
	/// completo"): the poses of two joint trees Melee draws that mtb_read_pose / mtb_read_item_pose never return.
	///   mtb_read_accessory_pose(slot, what, buf, cap): the fighter's accessory (fp->x20A0_accessory: Samus's grapple beam
	///     during her throws, ...). Pose v1.1 layout with header_size 96 (MtbPoseHeaderExt2 at 80), source 4, id = slot,
	///     draw_flags DRAWN / NO_DRAW. Article ext: Samus's beam = art_source 0, art_index 4 (Pl??_art4.mtbm). An entry with
	///     JOBJ_INSTANCE (pose flag 0x10) has part = the entry it draws again. No accessory: E_NO_FIGHTER (-9).
	///   mtb_count_item_links(uid): links of a chain item (Samus's grapple, Link's / Young Link's hookshot, Sheik's chain,
	///     Ness's yo-yo, the Ice Climbers' belay string); 0 for other kinds.
	///   mtb_read_link_pose(uid, link, what, buf, cap): one link's tree, source 5. Article ext: art_source 4
	///     (ArtFighterSpec) + ext2 art_offset = the joint pointer's offset in the article's special attributes (the
	///     converter's Pl??_art{index}_spec{offset:X2}.mtbm), or art_source 0 for a link made from the item's own model.
	///     ext2 link_flags bit 0 = the game draws it this frame.
	/// Optional exports found by name in the DLL MeleeCore already loaded (TryLoad of the same path returns the same
	/// module), as NativeNana does: a DLL without them keeps working and these models are simply not drawn. Pure reads;
	/// single-threaded by contract (the game thread). Never throws. Terraria-free.
	/// </summary>
	public static class NativeAccessory
	{
		public const int PoseSourceAccessory = 4, PoseSourceLink = 5;
		public const int ArtFighter = 0, ArtFighterSpec = 4;
		public const int HeaderV12 = 96;                    // header_size of these snapshots (MtbPoseHeaderExt2 at 80)
		public const uint LinkDrawn = 0x1, LinkShown = 0x2, LinkAlways = 0x4;
		public const uint PoseJointInstance = 0x10;         // MTB_PJ_INSTANCE
		public const uint PoseHeaderAccessory = 0x8;        // MTB_PH_ACCESSORY (fighter and accessory snapshots)
		/// <summary>MtbAbiV2.reserved0 of the DLL that brought these exports (informative: the host finds them by name).</summary>
		public const uint MinorVersion = 19;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadAccFn(int slot, uint what, [In, Out] byte[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CountLinksFn(uint uid);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadLinkFn(uint uid, int link, uint what, [In, Out] byte[] buf, int cap);

		private static ReadAccFn _readAcc;
		private static CountLinksFn _countLinks;
		private static ReadLinkFn _readLink;
		private static string _boundPath;
		private static bool _bound;

		/// <summary>Why the last binding failed, or null.</summary>
		public static string BindError { get; private set; }

		private static void Bind()
		{
			string path = MeleeCore.IsLoaded ? MeleeCore.LoadedPath : null;
			if (_bound && string.Equals(path, _boundPath, StringComparison.OrdinalIgnoreCase))
				return;
			_readAcc = null;
			_countLinks = null;
			_readLink = null;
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
				if (NativeLibrary.TryGetExport(h, "mtb_read_accessory_pose", out IntPtr a))
					_readAcc = Marshal.GetDelegateForFunctionPointer<ReadAccFn>(a);
				if (NativeLibrary.TryGetExport(h, "mtb_count_item_links", out IntPtr c) && NativeLibrary.TryGetExport(h, "mtb_read_link_pose", out IntPtr l))
				{
					_countLinks = Marshal.GetDelegateForFunctionPointer<CountLinksFn>(c);
					_readLink = Marshal.GetDelegateForFunctionPointer<ReadLinkFn>(l);
				}
			}
			catch (Exception e)
			{
				_readAcc = null;
				_countLinks = null;
				_readLink = null;
				BindError = $"binding the v2.19 accessory / link exports failed: {e.GetType().Name}: {e.Message}";
			}
		}

		/// <summary>True when the loaded melee_core.dll exports mtb_read_accessory_pose.</summary>
		public static bool HasAccessory
		{
			get { Bind(); return _readAcc != null; }
		}

		/// <summary>True when the loaded melee_core.dll exports mtb_count_item_links and mtb_read_link_pose.</summary>
		public static bool HasLinks
		{
			get { Bind(); return _readLink != null; }
		}

		/// <summary>Bytes the snapshot needs; writes only when cap >= that (all or nothing). E_STATE without the export.</summary>
		public static int ReadAccessoryPose(int slot, uint what, byte[] buf, int cap)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			if (_readAcc == null) return MeleeCore.E_STATE;
			if (buf == null) cap = 0;
			else if (cap > buf.Length) cap = buf.Length;
			return _readAcc(slot, what, buf, cap);
		}

		/// <summary>Links of item uid now (0 for a kind without links), or a negative MeleeCore.E_*.</summary>
		public static int CountItemLinks(uint uid)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			return _countLinks != null ? _countLinks(uid) : MeleeCore.E_STATE;
		}

		/// <summary>Bytes link's snapshot needs; writes only when cap >= that. E_STATE without the export.</summary>
		public static int ReadLinkPose(uint uid, int link, uint what, byte[] buf, int cap)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			if (_readLink == null) return MeleeCore.E_STATE;
			if (buf == null) cap = 0;
			else if (cap > buf.Length) cap = buf.Length;
			return _readLink(uid, link, what, buf, cap);
		}

		/// <summary>Forgets the binding (the mod unloads; the DLL itself stays loaded, as MeleeCore documents).</summary>
		public static void Forget()
		{
			_readAcc = null;
			_countLinks = null;
			_readLink = null;
			_boundPath = null;
			_bound = false;
			BindError = null;
		}
	}
}
