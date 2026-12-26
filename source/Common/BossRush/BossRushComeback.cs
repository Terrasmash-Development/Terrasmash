// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// How a fighter comes back after the host's wait (Boss Rush's lives). Stamina rules give a slot one stock: a KO at 0 HP keeps
	/// it, a blast-zone KO takes it, and mtb_respawn_percent refuses a slot with no stock. mtb_replace_slot (MTB v2.29) first gives
	/// such a slot a new fighter with the creation's stock while the other slots stay live; the respawn then puts it on the platform
	/// as after any other KO. Stock rules are left alone: their stocks are the run's lives.
	/// THIS FILE IS TERRARIA-FREE (tools/damage/stockreturn.csproj compiles it).
	/// </summary>
	public static class BossRushComeback
	{
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
		private delegate int ReplaceSlotFn(int slot, int kind, float x, float y, float facing);

		/// <summary>The engine calls a comeback makes (the DLL in the game, a fake in the tests).</summary>
		public interface IEngine
		{
			/// <summary>The slot's rules (stamina or not) and stocks, and the fighter it was created with; false when unreadable.</summary>
			bool TryRead(int slot, out bool stamina, out int stocks, out int charKind);
			int Replace(int slot, int charKind, float x, float y, float facing);
			int Respawn(int slot, float x, float y, float facing);
		}

		public static bool NeedsNewFighter(bool stamina, int stocks) => stamina && stocks <= 0;

		/// <summary>0 or the refusing call's MTB code.</summary>
		public static int Respawn(IEngine engine, int slot, float x, float y, float facing)
		{
			if (engine.TryRead(slot, out bool stamina, out int stocks, out int charKind) && NeedsNewFighter(stamina, stocks))
			{
				int rc = engine.Replace(slot, charKind, x, y, facing);
				if (rc < 0)
					return rc;
			}
			return engine.Respawn(slot, x, y, facing);
		}

		public static int Respawn(int slot, float x, float y, float facing) => Respawn(Live.Instance, slot, x, y, facing);

		private sealed class Live : IEngine
		{
			public static readonly Live Instance = new Live();

			public bool TryRead(int slot, out bool stamina, out int stocks, out int charKind)
			{
				stamina = false;
				stocks = 0;
				charKind = -1;
				if (MeleeModesNative.ReadSlotMatch(slot, out var m) < 0 || MeleeCore.ReadStateSlot(slot, out MtbFighterState s) < 0)
					return false;
				stamina = m.FlagsB2 != 0;
				stocks = m.StocksLeft;
				charKind = s.CharKind;
				return true;
			}

			// A DLL without the export answers E_STATE: the slot stays out, as before.
			public int Replace(int slot, int charKind, float x, float y, float facing)
				=> MeleeCore.EnterLive() && MeleeCore.TryGetLoadedExport("mtb_replace_slot", out IntPtr fn)
					? Marshal.GetDelegateForFunctionPointer<ReplaceSlotFn>(fn)(slot, charKind, x, y, facing)
					: MeleeCore.E_STATE;

			public int Respawn(int slot, float x, float y, float facing) => MeleeModesNative.RespawnPercent(slot, x, y, facing);
		}
	}
}
