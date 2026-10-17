// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Rendering;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// R14 correction 2 (the user: a player icon on the map, "la imagen de la cara de los luchadores que sale como vidas en el
	/// modo stock"): on the fullscreen map, the minimap and the overlay map, a player drawn as a Melee fighter is marked with
	/// its fighter's STOCK ICON, the picture the HUD's stock row draws (HudSystem.StockIcon). Its vanilla head is empty:
	/// FighterBuffVisuals hides every player layer of the shown fighter, and EphemeralAvatarGate skips the heads of the local
	/// P2-P4 fighters. A Terrarian keeps the vanilla head and gets no icon.
	///
	/// tModLoader's map layer (drawn by Main.DrawMap in the three map modes, with the map's position, zoom and clipping in
	/// MapOverlayDrawContext). Same players as the vanilla heads (Main.DrawMap's loops): active, not dead, on the same team
	/// or both non-hostile, and not the local player on the overlay map (vanilla draws no head for it there). The icon is
	/// centred on the player and drawn at the map's icon scale (context.DrawScale, the same scale the vanilla heads take):
	/// the 24 px picture is about a vanilla head's size and follows the map zoom. Hover text stays vanilla's (the name).
	/// Without the converted HUD pictures a square in the port's colour stands in, as in the HUD.
	/// </summary>
	public sealed class FighterMapLayer : ModMapLayer
	{
		private const float StandInPx = 16f;

		public override void Draw(ref MapOverlayDrawContext context, ref string text)
		{
			if (Main.dedServ || Main.gameMenu)
				return;
			bool overlay = !Main.mapFullscreen && Main.mapStyle == 2;
			Player me = Main.LocalPlayer;
			for (int i = 0; i < Main.maxPlayers; i++)
			{
				Player p = Main.player[i];
				if (p == null || !p.active || p.dead || (overlay && i == Main.myPlayer))
					continue;
				if (i != Main.myPlayer && (me.hostile || p.hostile) && (me.team != p.team || p.team == 0))
					continue;
				if (!IconOf(p, out Texture2D icon, out Color port))
					continue;
				Vector2 at = new Vector2(p.Center.X, p.Center.Y + p.gfxOffY) / 16f;   // tile coordinates
				if (icon != null)
				{
					context.Draw(icon, at, Color.White, new SpriteFrame(1, 1), 1f, 1f, Alignment.Center);
					continue;
				}
				Vector2 screen = (at - context.MapPosition) * context.MapScale + context.MapOffset;
				if (context.ClippingRectangle is Rectangle clip && !clip.Contains(screen.ToPoint()))
					continue;
				int size = (int)(StandInPx * context.DrawScale);
				Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle((int)screen.X - size / 2, (int)screen.Y - size / 2, size, size),
					new Rectangle(0, 0, 1, 1), port);
			}
		}

		/// <summary>
		/// Whether <paramref name="p"/> is marked as a Melee fighter, and with which picture (null: the stand-in) and port
		/// colour:
		///  - the local player while FighterRenderer.ShowsFighter (engine slot 0, as the HUD shows it);
		///  - a local P2-P4 fighter (LocalParticipantRegistry lease) with its engine slot's HUD panel;
		///  - another real player (online, later): its own pick (MeleePlayer.EngineFighter, first costume) while its Melee mode
		///    is known on this client. Nothing syncs MeleePlayer yet, so today that is never true and its vanilla head stays.
		/// </summary>
		internal static bool IconOf(Player p, out Texture2D icon, out Color port)
		{
			icon = null;
			port = Color.White;
			int slot;
			if (LocalParticipantRegistry.IsEphemeral(p))
			{
				slot = LocalParticipantRegistry.SlotOf(p);
				if (slot <= 0)
					return false;
			}
			else if (p.whoAmI == Main.myPlayer && ReferenceEquals(Main.player[p.whoAmI], p))
			{
				if (!FighterRenderer.ShowsFighter(p))
					return false;
				slot = 0;
			}
			else
			{
				MeleePlayer mp = p.GetModPlayer<MeleePlayer>();
				if (!mp.MeleeModeActive || mp.TerrarianSelected)
					return false;
				icon = HudSystem.StockIcon(MeleeRoster.ByName(mp.EngineFighter).Css, -1, 0);
				port = ToColor(HudMath.PortColor(0));
				return true;
			}
			if (!HudSystem.TryStockIconOfSlot(slot, out icon, out HudColor c))
				return false;
			port = ToColor(c);
			return true;
		}

		private static Color ToColor(HudColor c) => new Color(c.R, c.G, c.B);
	}
}
