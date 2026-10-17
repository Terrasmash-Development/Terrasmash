// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria.GameContent;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>The screen's ASCII text in Terraria's own fonts: Death Text for large sizes, Mouse Text for small ones.</summary>
	public sealed class CssTerrariaFont : ICssFont
	{
		private static DynamicSpriteFont Font(float sizePx) => sizePx > 30f ? FontAssets.DeathText.Value : FontAssets.MouseText.Value;

		private static float Scale(DynamicSpriteFont f, float sizePx) => sizePx / Math.Max(1, f.LineSpacing);

		public float Width(string s, float sizePx)
		{
			DynamicSpriteFont f = Font(sizePx);
			return f.MeasureString(s).X * Scale(f, sizePx);
		}

		public void Draw(SpriteBatch sb, string s, Vector2 pos, Color premultiplied, float sizePx)
		{
			DynamicSpriteFont f = Font(sizePx);
			sb.DrawString(f, s, pos, premultiplied, 0f, Vector2.Zero, Scale(f, sizePx), SpriteEffects.None, 0f);
		}
	}
}
