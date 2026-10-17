// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace MeleeTerraria
{
	public class MeleeTerraria : Mod
	{
		/// <summary>Shared name for the three blank equip textures that erase the vanilla body.</summary>
		public const string BlankEquip = "MeleeBlank";

		public override void Load()
		{
			Common.Input.MeleeControls.Register(this);

			// Equip textures are a client concept; the server never loads them.
			if (Main.netMode == NetmodeID.Server)
				return;

			// Registered WITHOUT a ModItem. Nothing has to be equipped for these to apply --
			// ModPlayer.FrameEffects forces the slots directly. That is what lets a mode
			// toggle hide the vanilla body without inventing a costume accessory.
			EquipLoader.AddEquipTexture(this, "MeleeTerraria/Assets/Blank_Head", EquipType.Head, null, BlankEquip);
			EquipLoader.AddEquipTexture(this, "MeleeTerraria/Assets/Blank_Body", EquipType.Body, null, BlankEquip);
			EquipLoader.AddEquipTexture(this, "MeleeTerraria/Assets/Blank_Legs", EquipType.Legs, null, BlankEquip);
		}

		public override void Unload()
		{
			Common.Input.MeleeControls.Unregister();
		}
	}
}
