// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// The boss sprites of the selection screen from Terraria's own textures at runtime (no image file of the mod): frame 0
	/// of the NPC's texture (TextureAssets.Npc, Main.npcFrameCount frames stacked vertically), fitted into the cell with its
	/// aspect kept; the map's boss head (TextureAssets.NpcHeadBoss by NPCID.Sets.BossHeadTextures) when the NPC texture is
	/// not there. Draws on the same SpriteBatch the menu canvas uses (the interface layer's batch, already begun). Vanilla
	/// NPC textures load on demand (Main.LoadNPC, the game's own request); until one is loaded the stand-in is drawn.
	/// </summary>
	public sealed class BossSpriteCanvas : IBossSpriteCanvas
	{
		private readonly SpriteBatch _sb;

		public BossSpriteCanvas(SpriteBatch sb) => _sb = sb;

		public bool Sprite(int npcType, float x, float y, float w, float h, CssColor tint)
		{
			if (_sb == null || w <= 0 || h <= 0)
				return false;
			try
			{
				if (TryNpcFrame(npcType, out Texture2D tex, out Rectangle src) || TryBossHead(npcType, out tex, out src))
				{
					float k = Math.Min(w / src.Width, h / src.Height);
					if (k > 3f) k = 3f;   // pixel art: never blown up past 3x
					float dw = src.Width * k, dh = src.Height * k;
					var dest = new Rectangle((int)(x + (w - dw) * 0.5f), (int)(y + (h - dh) * 0.5f), (int)dw, (int)dh);
					_sb.Draw(tex, dest, src, Color.FromNonPremultiplied(tint.R, tint.G, tint.B, tint.A));
					return true;
				}
			}
			catch (Exception)
			{
				// a texture that cannot be read this frame: the stand-in
			}
			return false;
		}

		private static bool TryNpcFrame(int type, out Texture2D tex, out Rectangle src)
		{
			tex = null;
			src = default;
			if (type <= 0 || type >= TextureAssets.Npc.Length)
				return false;
			Asset<Texture2D> a = TextureAssets.Npc[type];
			if (a == null)
				return false;
			if (!a.IsLoaded)
			{
				Main.instance.LoadNPC(type);
				if (!a.IsLoaded)
					return false;
			}
			tex = a.Value;
			if (tex == null || tex.IsDisposed)
				return false;
			int frames = Math.Max(1, type < Main.npcFrameCount.Length ? Main.npcFrameCount[type] : 1);
			src = new Rectangle(0, 0, tex.Width, tex.Height / frames);
			return src.Width > 0 && src.Height > 0;
		}

		private static bool TryBossHead(int type, out Texture2D tex, out Rectangle src)
		{
			tex = null;
			src = default;
			if (type <= 0 || type >= NPCID.Sets.BossHeadTextures.Length)
				return false;
			int head = NPCID.Sets.BossHeadTextures[type];
			if (head < 0 || head >= TextureAssets.NpcHeadBoss.Length)
				return false;
			Asset<Texture2D> a = TextureAssets.NpcHeadBoss[head];
			if (a == null || !a.IsLoaded)
				return false;
			tex = a.Value;
			if (tex == null || tex.IsDisposed)
				return false;
			src = new Rectangle(0, 0, tex.Width, tex.Height);
			return true;
		}
	}
}
