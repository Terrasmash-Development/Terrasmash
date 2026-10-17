// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>Optional MTB v2.31 atomic status + hit submission. Old DLLs retain the original hit path.</summary>
	public static class HitEffectsNative
	{
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ApplyFn(ref MtbIncomingHit hit, uint effect);
		private static ApplyFn _apply;
		private static string _path;
		public static bool Available
		{
			get
			{
				if (!MeleeCore.IsLoaded) return false;
				if (_path != MeleeCore.LoadedPath)
				{
					_path = MeleeCore.LoadedPath;
					_apply = null;
					try
					{
						IntPtr module = NativeLibrary.Load(_path);
						if (NativeLibrary.TryGetExport(module, "mtb_apply_hit_effect", out IntPtr fn))
							_apply = Marshal.GetDelegateForFunctionPointer<ApplyFn>(fn);
					}
					catch (Exception) { }
				}
				return _apply != null;
			}
		}
		public static int Apply(in MtbIncomingHit hit, uint effect)
		{
			MtbIncomingHit copy = hit;
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			if (effect == 0 || !Available) return HitBridgeNative.ApplyHit(ref copy);
			HitBridgeNative.Stamp(ref copy);
			return _apply(ref copy, effect);
		}
	}
}
