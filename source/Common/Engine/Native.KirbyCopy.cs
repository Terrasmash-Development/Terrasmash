// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>mtb_read_kirby_copy's answer (32 B; TASK_REPORT u09b "native spec").</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbKirbyCopy
	{
		public uint Size;            // 32
		public int FighterKind;      // fp->kind of the slot's main fighter (4 = Kirby; the rest is 0 for any other kind)
		public int CopyKind;         // fp->u.kb.hat.kind: FighterKind of the copied fighter (4 = none)
		public uint Flags;           // NativeKirbyCopy.Hat* / Parts
		public int AttachPart;       // the fp->parts index ftKb_UnkMtxFunc0 copies the hat's matrix from (6)
		public uint Reserved0, Reserved1, Reserved2;
	}

	/// <summary>
	/// u09b: which copy Kirby wears, which the poses cannot say for the 20 hats (a separate tree, fp->u.kb.hat.jobj, that
	/// mtb_read_pose never returns). Optional export, found by name in the DLL MeleeCore already loaded (as NativeAccessory):
	/// without it the hats are simply not drawn (the parts copies need nothing from here: KirbyCopyModels reads them from
	/// the pose). Pure read; single-threaded by contract; never throws. Terraria-free.
	///   int32_t mtb_read_kirby_copy(int32_t slot, MtbKirbyCopy* out): 0, or E_STATE / E_SLOT / E_ARG / E_NO_FIGHTER.
	/// </summary>
	public static class NativeKirbyCopy
	{
		public const int Size = 32, FighterKindKirby = 4;
		/// <summary>fp->u.kb.hat.jobj != NULL (ftKb_LoadHat's tree).</summary>
		public const uint HatTree = 0x1;
		/// <summary>HatTree and fp->x2225_b2: ftKb_UnkMtxFunc0 draws the hat with the fighter (stone Kirby clears it).</summary>
		public const uint HatShown = 0x2;
		/// <summary>fp->u.kb.hat.x14.data != NULL with no hat tree (ftKb_LoadHatParts).</summary>
		public const uint Parts = 0x4;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadFn(int slot, out MtbKirbyCopy s);

		private static ReadFn _read;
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
				if (NativeLibrary.TryGetExport(h, "mtb_read_kirby_copy", out IntPtr f))
					_read = Marshal.GetDelegateForFunctionPointer<ReadFn>(f);
			}
			catch (Exception e)
			{
				_read = null;
				BindError = $"binding mtb_read_kirby_copy failed: {e.GetType().Name}: {e.Message}";
			}
		}

		/// <summary>True when the loaded melee_core.dll exports mtb_read_kirby_copy.</summary>
		public static bool Available
		{
			get { Bind(); return _read != null; }
		}

		/// <summary>The slot's copy; false without the export, on an error code, or an answer of another size.</summary>
		public static bool TryRead(int slot, out MtbKirbyCopy s)
		{
			s = default;
			if (!MeleeCore.EnterLive()) return false;
			Bind();
			if (_read == null) return false;
			try { return _read(slot, out s) >= 0 && s.Size == Size; }
			catch (Exception) { s = default; return false; }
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
