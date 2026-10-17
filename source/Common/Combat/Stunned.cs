// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	public class Stunned : ModBuff
	{
		public override string Texture => "Terraria/Images/Buff_" + BuffID.Confused;
		public override void SetStaticDefaults()
		{
			Main.debuff[Type] = true;
			Main.buffNoSave[Type] = true;
		}
	}
}
