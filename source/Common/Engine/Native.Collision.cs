// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// The v2.7 collision export of melee_core.dll (core mtb.h "collision (v2.7)"; docs/COLLISION_MELEE.md, "Implementacion").
	/// Its own class because <see cref="MeleeCore"/> is not partial. Optional: a DLL without the export (v2.5 and older)
	/// keeps working through mtb_load_collision, which builds one joint (no ledge occlusion) from the same arrays.
	/// Single-threaded like MeleeCore: every call from the game thread.
	/// </summary>
	public static class MeleeCoreCollision
	{
		/// <summary>MtbAbiV2.reserved0 of a DLL that has this export (informative: the export is found by name).</summary>
		public const uint MinorVersion = 7;

		/// <summary>sizeof(MtbCollJoint) / 4 (C: MTB_ASSERT_SIZE(MtbCollJoint, 72)).</summary>
		public const int JointInts = TileCollision.JointInts;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
		private delegate int LoadExFn([In] float[] verts, int nverts, [In] int[] lines, int nlines,
			[In] int[] joints, int njoints, [In] int[] groupRanges);

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
		private delegate int StatsFn([Out] uint[] o, int n);

		private static LoadExFn _loadEx;
		private static LoadExFn _reload;
		private static StatsFn _stats;
		private static string _boundPath;

		/// <summary>Indices of <see cref="Stats"/> (core mtb.h MTB_CSTAT_*, attempt 3).</summary>
		public const int StatSqueezeMaxAir = 0, StatSqueezeMaxGround = 1, StatSqueezeCappedAir = 2, StatSqueezeCappedGround = 3,
			StatRemapKept = 4, StatRemapMoved = 5, StatRemapDisabled = 6, StatRemapLost = 7, StatGroundCollided = 8,
			StatGroundLeft = 9, StatLines = 10, StatCopies = 11, StatCount = 12;

		/// <summary>True when the DLL MeleeCore loaded exports mtb_load_collision_ex.</summary>
		public static bool HasLoadEx
		{
			get { Bind(); return _loadEx != null; }
		}

		/// <summary>Optional atomic reload; failed loads retain the complete native state.</summary>
		public static bool HasPreservingReload { get { Bind(); return _reload != null; } }

		public static int ReloadPreserving(CollisionMesh m, bool useEx)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_UNSUPPORTED;
			Bind();
			if (_reload == null) return MeleeCore.E_UNSUPPORTED;
			if (m == null) return MeleeCore.E_ARG;
			return _reload(m.Verts, m.VertCount, m.Lines, m.LineCount,
				useEx ? m.Joints : null, useEx ? m.JointCount : 0, useEx ? m.GroupRanges : null);
		}

		private static void Bind()
		{
			if (!MeleeCore.IsLoaded)
			{
				_loadEx = null;
				_reload = null;
				_boundPath = null;
				return;
			}
			if (_boundPath == MeleeCore.LoadedPath)
				return;
			_boundPath = MeleeCore.LoadedPath;
			_loadEx = null;
			_reload = null;
			_stats = null;
			// The module MeleeCore already loaded: TryLoad on the same path returns its handle (one more reference, never
			// freed, as MeleeCore never frees it either). Nothing of the game runs here.
			if (NativeLibrary.TryLoad(_boundPath, out IntPtr h) && NativeLibrary.TryGetExport(h, "mtb_load_collision_ex", out IntPtr fn))
				_loadEx = Marshal.GetDelegateForFunctionPointer<LoadExFn>(fn);
			if (MeleeCore.TryGetLoadedExport("mtb_reload_collision", out IntPtr fr))
				_reload = Marshal.GetDelegateForFunctionPointer<LoadExFn>(fr);
			if (NativeLibrary.TryLoad(_boundPath, out IntPtr h2) && NativeLibrary.TryGetExport(h2, "mtb_debug_collision_stats", out IntPtr fs))
				_stats = Marshal.GetDelegateForFunctionPointer<StatsFn>(fs);
		}

		/// <summary>
		/// Attempt 3: the DLL's collision counters since its init (mtb_debug_collision_stats, a pure read) into o
		/// (<see cref="StatCount"/> values, see the Stat* indices); false for a DLL without the export. The squeeze counters say
		/// whether Melee's air/ground squeeze loop ever had to be stopped (a body jammed in a tiny hole of tiles, which Melee's
		/// stages do not have), the ground counters whether a fighter on a removed floor went through its own collision.
		/// </summary>
		public static bool Stats(uint[] o)
		{
			if (!MeleeCore.EnterLive()) return false;
			Bind();
			return _stats != null && o != null && o.Length >= StatCount && _stats(o, StatCount) >= StatCount;
		}

		/// <summary>
		/// mtb_load_collision_ex with the mesh's verts, lines, joints and group ranges. E_UNSUPPORTED without the export,
		/// E_ARG for a mesh without joints; otherwise the DLL's code (it checks everything before writing).
		/// </summary>
		public static int LoadCollisionEx(CollisionMesh m)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_UNSUPPORTED;
			Bind();
			if (_loadEx == null)
				return MeleeCore.E_UNSUPPORTED;
			if (m == null || m.Joints == null || m.JointCount < 1 || m.GroupRanges == null || m.GroupRanges.Length != 10)
				return MeleeCore.E_ARG;
			return _loadEx(m.Verts, m.VertCount, m.Lines, m.LineCount, m.Joints, m.JointCount, m.GroupRanges);
		}
	}
}
