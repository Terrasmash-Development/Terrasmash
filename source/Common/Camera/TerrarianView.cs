// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Camera
{
	internal static class TerrarianView
	{
		internal static bool Shared(Player p) => EngineDriver.CompanionsOnly && TerrarianDuel.Active &&
			HitBridgeConfig.Instance?.EnableHitBridge == true && p != null && p.active &&
			p.GetModPlayer<MeleePlayer>().TerrarianSelected && !Main.gameMenu;

		internal static CameraFrame Fit(CameraFrame f, in CameraRig.Inputs input, Player p)
		{
			var subjects = new TerrarianFraming();
			if (!TerrarianStock.Waiting && !p.dead) subjects.Add(p.position.X, p.position.Y, p.width, p.height, true);
			var s = EngineDriver.Session;
			if (s == null) return subjects.Fit(f, in input); // oo9-session
			for (int i = 1; i < MeleeCore.MaxSlots; i++)
			{
				if (!s.IsPlanned(i)) continue;
				var st = s.OtherStates[i];
				if ((CameraSubjects.AppliedMask & CameraSubjectPolicy.MainBit(i)) == 0) Add(ref subjects, in st);
				if (st.FighterKind == NativeNana.FighterKindPopo &&
					(CameraSubjects.AppliedMask & CameraSubjectPolicy.SecondBit(i)) == 0 &&
					NativeNana.ReadStateSub(i, NativeNana.SubPartner, out var nana) == 0) Add(ref subjects, in nana);
			}
			return subjects.Fit(f, in input);
		}

		private static void Add(ref TerrarianFraming subjects, in MtbFighterState st)
		{
			if (DummyBody.Bodyless(in st)) return;
			var feet = EngineDriver.UnitsToWorld(st.PosX, st.PosY);
			subjects.Add(feet.X - 24, feet.Y - 64, 48, 64);
		}
	}
}
