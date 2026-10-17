// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Mewtwo down special (Disable) does not launch Terraria NPCs. Identity is the original engine's,
	/// counted from the closed decomp enums (not a nearby move): Ft_Kind_Mewtwo = 16,
	/// It_Kind_Mewtwo_Disable = 110, ftMt_MS_SpecialLw = 359, ftMt_MS_SpecialAirLw = 360
	/// (ftCo_MS_Count is 341 and Mewtwo's SpecialLw offset is 18). Shadow Ball is kind 112 and is not this move.
	/// Item kind comes from the same-step mtb_read_items snapshot, matched by uid. A missing uid, or the same uid
	/// stored twice with two different kinds, does not suppress. Damage and hit effects stay with the caller.
	/// </summary>
	public static class MewtwoDisableNpcLaunch
	{
		public const int FighterKindMewtwo = 16;
		public const int ItemKindDisable = 110;
		public const int MotionSpecialLw = 359;
		public const int MotionSpecialAirLw = 360;
		public const int OwnerFighter = 0;
		public const int OwnerItem = 1;

		public readonly struct ItemKindRow
		{
			public readonly uint Uid;
			public readonly int Kind;

			public ItemKindRow(uint uid, int kind)
			{
				Uid = uid;
				Kind = kind;
			}
		}

		public enum KindLookup { Missing, Found, Ambiguous }

		public static KindLookup TryResolveKind(uint uid, System.ReadOnlySpan<ItemKindRow> rows, out int kind)
		{
			kind = 0;
			bool found = false;
			int seen = 0;
			for (int i = 0; i < rows.Length; i++)
			{
				if (rows[i].Uid != uid)
					continue;
				if (!found)
				{
					found = true;
					seen = rows[i].Kind;
					continue;
				}
				if (rows[i].Kind != seen)
				{
					kind = 0;
					return KindLookup.Ambiguous;
				}
			}
			if (!found)
				return KindLookup.Missing;
			kind = seen;
			return KindLookup.Found;
		}

		public static bool SuppressItem(KindLookup lookup, int kind)
			=> lookup == KindLookup.Found && kind == ItemKindDisable;

		/// <summary>Body capsules only while this fighter is actually in the down-special motions.</summary>
		public static bool SuppressBody(bool ownerStateKnown, int fighterKind, int actionState)
			=> ownerStateKnown && fighterKind == FighterKindMewtwo
				&& (actionState == MotionSpecialLw || actionState == MotionSpecialAirLw);

		public static bool Suppress(int ownerKind, KindLookup itemLookup, int itemKind, bool ownerStateKnown, int fighterKind, int actionState)
		{
			if (ownerKind == OwnerItem)
				return SuppressItem(itemLookup, itemKind);
			if (ownerKind == OwnerFighter)
				return SuppressBody(ownerStateKnown, fighterKind, actionState);
			return false;
		}
	}
}
