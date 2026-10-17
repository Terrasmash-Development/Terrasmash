// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// agent:ans-camera (row 42): Melee's blast-zone explosion WITHOUT a death, for the camera-limit KO (N13), whose death is the
	/// stamina collapse of mtb_queue_wof (it has no explosion: ft_0D31.c spawns efSync 0x42B only in DeadLeft / Right / Down / Up).
	/// The optional export, found BY NAME (candidate MTB v2.49: native-patch/ko-effect-v2.49.patch of this worktree, built by the
	/// coordinator's native batch; this task builds no DLL):
	///   int32_t mtb_spawn_ko_effect(int32_t slot, float x, float y, float angle, uint32_t flags)
	/// spawns spawnDeadEffect's effect (0x42B, or 0x42C when gm_801693BC, the slot's port colours, p_ftCommonData->x4F4 scale) at
	/// (x, y) Melee units turned by angle; flags 1 adds the side's KO sound (0x88 left, 0x89 right, 0x61 top / bottom), 2 the large
	/// quake. Visual and sound only: no state, no stock, no death. A DLL without it: nothing is spawned (one client.log line).
	/// THIS FILE IS TERRARIA-FREE.
	/// </summary>
	public static class KoEffectNative
	{
		public const string Export = "mtb_spawn_ko_effect";
		public const uint FlagSound = 0x1, FlagQuake = 0x2;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
		private delegate int SpawnFn(int slot, float x, float y, float angle, uint flags);

		private static IntPtr _address;
		private static SpawnFn _spawn;

		public static bool Available
		{
			get
			{
				if (!MeleeCore.TryGetLoadedExport(Export, out IntPtr address))
				{
					_address = IntPtr.Zero;
					_spawn = null;
					return false;
				}
				if (address != _address)
				{
					_spawn = Marshal.GetDelegateForFunctionPointer<SpawnFn>(address);
					_address = address;
				}
				return _spawn != null;
			}
		}

		/// <summary>The explosion of <paramref name="slot"/>'s port at <paramref name="spot"/>; MTB_E_UNSUPPORTED without the export.</summary>
		public static int Spawn(int slot, in KoBlastSpot spot, uint flags)
			=> MeleeCore.EnterLive() && Available ? _spawn(slot, spot.X, spot.Y, spot.Angle, flags) : MeleeCore.E_UNSUPPORTED;
	}
}
