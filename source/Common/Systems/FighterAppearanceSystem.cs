// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Systems
{
	/// <summary>
	/// Flips the vanilla ArmorIDs flags that erase the player's drawn body.
	/// This is the same mechanism ExampleMod's Blocky costume uses -- plain vanilla
	/// arrays, so unlike HideDrawLayers it cannot interfere with other mods.
	/// </summary>
	public class FighterAppearanceSystem : ModSystem
	{
		public static int HeadSlot { get; private set; } = -1;
		public static int BodySlot { get; private set; } = -1;
		public static int LegsSlot { get; private set; } = -1;

		public override void PostSetupContent()
		{
			if (Main.dedServ)
				return;

			HeadSlot = EquipLoader.GetEquipSlot(Mod, MeleeTerraria.BlankEquip, EquipType.Head);
			BodySlot = EquipLoader.GetEquipSlot(Mod, MeleeTerraria.BlankEquip, EquipType.Body);
			LegsSlot = EquipLoader.GetEquipSlot(Mod, MeleeTerraria.BlankEquip, EquipType.Legs);

			ArmorIDs.Head.Sets.DrawHead[HeadSlot] = false;        // no head, no hair
			ArmorIDs.Body.Sets.HidesTopSkin[BodySlot] = true;     // no torso skin
			ArmorIDs.Body.Sets.HidesArms[BodySlot] = true;        // no arms
			ArmorIDs.Legs.Sets.HidesBottomSkin[LegsSlot] = true;  // no leg skin
		}
	}
}
