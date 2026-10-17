// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>native-v249 (row 63): the pool's pure rules (Terraria-free; tools/damage/V249Tests.cs).
	/// phantoms-unlimited (MTB v2.50): the phantoms are the engine's pool OUTSIDE player_slots, named by handles 64..79; no slot of a
	/// player or of the engine is ever a candidate (the user: "que sean fantasmas aparte y no interrumpan los espacios").</summary>
	public static class PhantomPoolPolicy
	{
		private static readonly int[] PoolOrder = Handles();
		private static readonly int[] OneOrder = System.Array.Empty<int>();

		private static int[] Handles()
		{
			var h = new int[GrabSeamNative.PoolCapacity];
			for (int i = 0; i < h.Length; i++) h[i] = GrabSeamNative.HandleBase + i;
			return h;
		}

		/// <summary>The candidates in the order the host takes them: v2.50's pool handles (unlimited = MTB v2.50 or later); an older DLL
		/// gets none (v2.49 could only put a phantom in engine slots 4..5, which v2.50 retired).</summary>
		public static int[] CandidateSlots(bool pool) => pool ? PoolOrder : OneOrder;

		/// <summary>A pool handle (never a player's slot, never an engine slot, whatever is planned).</summary>
		public static bool SlotFree(int slot, bool hostSlotPlanned)
			=> slot >= GrabSeamNative.HandleBase && slot < GrabSeamNative.HandleBase + GrabSeamNative.PoolCapacity;

		/// <summary>The pool index of a handle (0..PoolCapacity-1), -1 for anything else.</summary>
		public static int Index(int handle) => SlotFree(handle, false) ? handle - GrabSeamNative.HandleBase : -1;

		public static int Count(int mask)
		{
			int n = 0;
			for (; mask != 0; mask &= mask - 1) n++;
			return n;
		}
	}
}
