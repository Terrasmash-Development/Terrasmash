// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Combat
{
	/// <summary>Identities read from PlMt.dat and ftMewtwo/forward.h; no catch element affects other moves.</summary>
	internal static class NpcStunHits
	{
		internal const int Mewtwo = 16, SpecialS = 351, SpecialAirS = 352;
		internal static bool IsConfusion(int ownerKind, int fighter, int motion, uint element)
			=> ownerKind == 0 && fighter == Mewtwo && (motion == SpecialS || motion == SpecialAirS) && element == 8;
		internal static bool IsSleep(uint element) => element == 6 || element == 7;
		internal static bool MayAffectNpc(int slot, bool human) => slot < 0 || slot == 0 || (slot < 4 && human);
	}
}
