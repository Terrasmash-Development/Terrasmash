// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>Tells the Melee HUD where Terraria drew a boss life bar this frame (BossBarClearance).</summary>
	public sealed class BossBarHud : GlobalBossBar
	{
		public override void PostDraw(SpriteBatch spriteBatch, NPC npc, BossBarDrawParams drawParams)
			=> BossBarClearance.Note(drawParams.BarCenter.Y, Main.UIScaleMatrix.M22);
	}
}
