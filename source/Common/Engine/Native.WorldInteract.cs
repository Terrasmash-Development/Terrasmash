// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
	// Additive MTB v2.28. CollectHeart returns 1 only when health changed, 0 at full health.
	public static class WorldInteractNative
	{
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CollectFn(int slot);
		private static CollectFn _collect;
		private static string _path;
		public static bool Available
		{
			get
			{
				if (!MeleeCore.IsLoaded) return false;
				if (_path != MeleeCore.LoadedPath)
				{
					_path = MeleeCore.LoadedPath;
					_collect = null;
					try
					{
						if (NativeLibrary.TryGetExport(NativeLibrary.Load(_path), "mtb_collect_heart", out var fn))
							_collect = Marshal.GetDelegateForFunctionPointer<CollectFn>(fn);
					}
					catch (Exception) { }
				}
				return _collect != null;
			}
		}
		public static int CollectHeart(int slot) => MeleeCore.EnterLive() && Available ? _collect(slot) : MeleeCore.E_UNSUPPORTED;
	}
}
