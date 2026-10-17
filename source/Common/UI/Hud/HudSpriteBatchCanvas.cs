// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// <see cref="IHudCanvas"/> on an FNA SpriteBatch that is already begun (alpha-blended, premultiplied textures). The
	/// coordinates it gets are backbuffer pixels; <paramref name="matrixScale"/> is the scale of the batch's transform (the
	/// UI layer's Main.UIScaleMatrix), divided out so the HUD lands on the same pixels at any UI scale. A converted picture
	/// is drawn tinted as GX's MODULATE does (colour * diffuse, alpha * material alpha); stand-ins use the font (Terraria's
	/// in game, a block font in the offscreen tests). Terraria-free.
	/// </summary>
	public sealed class HudSpriteBatchCanvas : IHudCanvas, IDisposable
	{
		private readonly SpriteBatch _sb;
		private readonly HudAssets _assets;
		private readonly ICssFont _font;
		private readonly Texture2D _pixel;
		private float _inv = 1f;

		public HudSpriteBatchCanvas(SpriteBatch sb, GraphicsDevice gd, HudAssets assets, ICssFont font)
		{
			_sb = sb;
			_assets = assets;
			_font = font;
			_pixel = new Texture2D(gd, 1, 1);
			_pixel.SetData(new[] { Color.White });
		}

		/// <summary>The current batch's transform scale (1 for an identity batch).</summary>
		public void SetMatrixScale(float s) => _inv = s > 0.0001f && float.IsFinite(s) ? 1f / s : 1f;

		private static Color Tint(HudColor c, int alpha) => new Color(c.R, c.G, c.B) * (Math.Clamp(alpha, 0, 255) / 255f);

		public bool Picture(string key, float x, float y, float w, float h, float u0, float v0, float u1, float v1, HudColor tint, int alpha)
		{
			Texture2D t = _assets?.Get(key);
			if (t == null)
				return false;
			var fx = SpriteEffects.None;
			if (u1 < u0)
			{
				(u0, u1) = (u1, u0);
				fx |= SpriteEffects.FlipHorizontally;
			}
			if (v1 < v0)
			{
				(v0, v1) = (v1, v0);
				fx |= SpriteEffects.FlipVertically;
			}
			int sx0 = (int)MathF.Floor(u0 * t.Width + 1e-3f), sy0 = (int)MathF.Floor(v0 * t.Height + 1e-3f);
			int sx1 = (int)MathF.Ceiling(u1 * t.Width - 1e-3f), sy1 = (int)MathF.Ceiling(v1 * t.Height - 1e-3f);
			sx0 = Math.Clamp(sx0, 0, t.Width - 1);
			sy0 = Math.Clamp(sy0, 0, t.Height - 1);
			sx1 = Math.Clamp(sx1, sx0 + 1, t.Width);
			sy1 = Math.Clamp(sy1, sy0 + 1, t.Height);
			var src = new Rectangle(sx0, sy0, sx1 - sx0, sy1 - sy0);
			var scale = new Vector2(w / src.Width, h / src.Height) * _inv;
			_sb.Draw(t, new Vector2(x, y) * _inv, src, Tint(tint, alpha), 0f, Vector2.Zero, scale, fx, 0f);
			return true;
		}

		public void Rect(float x, float y, float w, float h, HudColor c, int alpha)
		{
			if (w <= 0f || h <= 0f)
				return;
			_sb.Draw(_pixel, new Vector2(x, y) * _inv, null, Tint(c, alpha), 0f, Vector2.Zero, new Vector2(w, h) * _inv, SpriteEffects.None, 0f);
		}

		public void Text(string s, float x, float y, float height, HudColor c, int alpha)
		{
			if (_font == null || string.IsNullOrEmpty(s))
				return;
			Color col = Tint(c, alpha);
			Color shadow = new Color(0, 0, 0) * (Math.Clamp(alpha, 0, 255) / 255f);
			float o = Math.Max(1f, height * 0.06f);
			_font.Draw(_sb, s, new Vector2(x + o, y + o) * _inv, shadow, height * _inv);
			_font.Draw(_sb, s, new Vector2(x, y) * _inv, col, height * _inv);
		}

		public float TextWidth(string s, float height) => _font == null || string.IsNullOrEmpty(s) ? 0f : _font.Width(s, height);

		public void Dispose()
		{
			HudAssets.Unbind(_pixel);
			_pixel.Dispose();
		}
	}
}
