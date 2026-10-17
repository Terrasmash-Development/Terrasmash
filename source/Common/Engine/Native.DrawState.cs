// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// MTB v2.21 (melee_core.dll, mtb.h block "draw state (v2.21)"; agent:renderer-2, docs/ARTICLES_MODELS.md "Ronda 2 del
	/// renderer"): what HSD's display reads besides the pose matrices, for any pose source.
	///   mtb_read_draw_state(source, id, link, buf, cap): source 0 fighter (id = slot), 1 item (id = uid), 2 partner (id =
	///     slot), 3 effect (id = uid), 4 accessory (id = slot), 5 link (id = the item's uid, link = its index; -1 otherwise).
	///     MtbDrawHeader (48 B), then per joint MtbDrawJoint (48 B: rotate x y z w, scale, translate, flags), then per DObj
	///     MtbFxMaterial (256 B: the MatAnim'ed material and up to two TObjs), in the joint / DObj order of the same
	///     source's pose snapshot. Returns the bytes it needs and writes only when cap >= that (all or nothing).
	/// Optional export found by name in the DLL MeleeCore already loaded (as NativeAccessory): a DLL without it keeps working
	/// and the renderer draws the file's materials and deduces RBILLBOARD's rotate.z from the matrices, as before. Pure read;
	/// single-threaded by contract (the game thread). Never throws. Terraria-free.
	/// </summary>
	public static class NativeDrawState
	{
		public const int SourceFighter = 0, SourceItem = 1, SourceSub = 2, SourceEffect = 3, SourceAccessory = 4, SourceLink = 5;
		/// <summary>MtbAbiV2.reserved0 of the DLL that brought this export (informative: the host finds it by name).</summary>
		public const uint MinorVersion = 21;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadDrawFn(int source, uint id, int link, [In, Out] byte[] buf, int cap);

		private static ReadDrawFn _read;
		private static string _boundPath;
		private static bool _bound;

		/// <summary>Why the last binding failed, or null.</summary>
		public static string BindError { get; private set; }

		private static void Bind()
		{
			string path = MeleeCore.IsLoaded ? MeleeCore.LoadedPath : null;
			if (_bound && string.Equals(path, _boundPath, StringComparison.OrdinalIgnoreCase))
				return;
			_read = null;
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
				if (NativeLibrary.TryGetExport(h, "mtb_read_draw_state", out IntPtr a))
					_read = Marshal.GetDelegateForFunctionPointer<ReadDrawFn>(a);
			}
			catch (Exception e)
			{
				_read = null;
				BindError = $"binding the v2.21 draw state export failed: {e.GetType().Name}: {e.Message}";
			}
		}

		/// <summary>True when the loaded melee_core.dll exports mtb_read_draw_state.</summary>
		public static bool Available
		{
			get { Bind(); return _read != null; }
		}

		/// <summary>Bytes the snapshot needs; writes only when cap >= that (all or nothing). E_STATE without the export.</summary>
		public static int Read(int source, uint id, int link, byte[] buf, int cap)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			if (_read == null) return MeleeCore.E_STATE;
			if (buf == null) cap = 0;
			else if (cap > buf.Length) cap = buf.Length;
			return _read(source, id, link, buf, cap);
		}

		/// <summary>Forgets the binding (the mod unloads; the DLL itself stays loaded, as MeleeCore documents).</summary>
		public static void Forget()
		{
			_read = null;
			_boundPath = null;
			_bound = false;
			BindError = null;
		}
	}
}
