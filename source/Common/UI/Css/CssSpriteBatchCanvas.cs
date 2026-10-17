// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>Text for <see cref="CssSpriteBatchCanvas"/>: the mod passes Terraria's fonts (CssTerrariaFont), tests a stand-in.</summary>
	public interface ICssFont
	{
		float Width(string s, float sizePx);

		/// <summary>Draws <paramref name="s"/> with its top left corner at <paramref name="pos"/>.</summary>
		void Draw(SpriteBatch sb, string s, Vector2 pos, Color premultiplied, float sizePx);
	}

	/// <summary>
	/// <see cref="ICssCanvas"/> on an FNA SpriteBatch, in backbuffer pixels (the screen's interface layer is
	/// InterfaceScaleType.None: identity matrix, no UI scale, so one CSS unit is exactly <see cref="CssView.Scale"/>
	/// pixels). Plain shapes come from textures made here once (a white pixel, an alpha ramp, a disc); text goes through
	/// <see cref="ICssFont"/> (Terraria's own fonts in the game); images are the converted ones of <see cref="CssAssets"/>.
	/// Terraria-free (the FNA test host draws with it). Main thread only.
	/// </summary>
	public sealed class CssSpriteBatchCanvas : ICssCanvas, IDisposable
	{
		private readonly SpriteBatch _sb;
		private readonly GraphicsDevice _gd;
		private readonly CssAssets _assets;
		private readonly ICssFont _font;
		private Texture2D _pixel, _ramp, _disc;
		private bool _clipped;
		private Rectangle _savedScissor;

		private static readonly RasterizerState ScissorState = new() { CullMode = CullMode.None, ScissorTestEnable = true };

		public CssSpriteBatchCanvas(SpriteBatch sb, GraphicsDevice gd, CssAssets assets, ICssFont font)
		{
			_sb = sb;
			_gd = gd;
			_assets = assets;
			_font = font;
		}

		private void EnsureTextures()
		{
			if (_pixel != null && !_pixel.IsDisposed)
				return;
			_pixel = new Texture2D(_gd, 1, 1);
			_pixel.SetData(new[] { Color.White });
			// A vertical ramp, transparent at the top to opaque at the bottom (premultiplied white).
			const int rh = 64;
			_ramp = new Texture2D(_gd, 1, rh);
			var ramp = new Color[rh];
			for (int i = 0; i < rh; i++)
			{
				int a = i * 255 / (rh - 1);
				ramp[i] = new Color(a, a, a, a);
			}
			_ramp.SetData(ramp);
			// An anti-aliased disc (premultiplied white).
			const int d = 128;
			_disc = new Texture2D(_gd, d, d);
			var disc = new Color[d * d];
			float r = d * 0.5f;
			for (int y = 0; y < d; y++)
				for (int x = 0; x < d; x++)
				{
					float dx = x + 0.5f - r, dy = y + 0.5f - r;
					float a = Math.Clamp(r - MathF.Sqrt(dx * dx + dy * dy), 0f, 1f);
					int v = (int)(a * 255);
					disc[y * d + x] = new Color(v, v, v, v);
				}
			_disc.SetData(disc);
		}

		private static Color C(CssColor c) => Color.FromNonPremultiplied(c.R, c.G, c.B, c.A);

		public void Rect(float x, float y, float w, float h, CssColor c)
		{
			if (w <= 0 || h <= 0 || c.A == 0)
				return;
			EnsureTextures();
			_sb.Draw(_pixel, new Vector2(x, y), null, C(c), 0f, Vector2.Zero, new Vector2(w, h), SpriteEffects.None, 0f);
		}

		public void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom)
		{
			if (w <= 0 || h <= 0)
				return;
			EnsureTextures();
			Rect(x, y, w, h, top);
			// The bottom colour fades in over the top one.
			_sb.Draw(_ramp, new Vector2(x, y), null, C(bottom), 0f, Vector2.Zero, new Vector2(w, h / _ramp.Height), SpriteEffects.None, 0f);
		}

		public void Circle(float cx, float cy, float r, CssColor c)
		{
			if (r <= 0 || c.A == 0)
				return;
			EnsureTextures();
			float s = 2f * r / _disc.Width;
			_sb.Draw(_disc, new Vector2(cx - r, cy - r), null, C(c), 0f, Vector2.Zero, s, SpriteEffects.None, 0f);
		}

		public void Ring(float cx, float cy, float r, float thickness, CssColor c)
		{
			if (r <= 0 || c.A == 0)
				return;
			int segments = Math.Clamp((int)(r / 3f), 24, 128);
			float step = MathF.Tau / segments;
			for (int i = 0; i < segments; i++)
			{
				float a0 = i * step, a1 = a0 + step;
				Line(cx + r * MathF.Cos(a0), cy + r * MathF.Sin(a0), cx + r * MathF.Cos(a1), cy + r * MathF.Sin(a1), thickness, c);
			}
		}

		public void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c)
		{
			float dx = x1 - x0, dy = y1 - y0;
			float len = MathF.Sqrt(dx * dx + dy * dy);
			if (len <= 0.01f || c.A == 0)
				return;
			EnsureTextures();
			_sb.Draw(_pixel, new Vector2(x0, y0), null, C(c), MathF.Atan2(dy, dx), new Vector2(0f, 0.5f),
			         new Vector2(len, Math.Max(1f, thickness)), SpriteEffects.None, 0f);
		}

		public void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline)
		{
			if (string.IsNullOrEmpty(s) || c.A == 0 || sizePx <= 1f || _font == null)
				return;
			float w = _font.Width(s, sizePx);
			var pos = new Vector2(x - w * align, y);
			if (outline)
			{
				var oc = Color.FromNonPremultiplied(0, 0, 0, c.A * 3 / 4);
				float o = Math.Max(1f, sizePx / 16f);
				foreach (Vector2 d in new[] { new Vector2(-o, 0), new Vector2(o, 0), new Vector2(0, -o), new Vector2(0, o) })
					_font.Draw(_sb, s, pos + d, oc, sizePx);
			}
			_font.Draw(_sb, s, pos, C(c), sizePx);
		}

		public float TextWidth(string s, float sizePx) => string.IsNullOrEmpty(s) || _font == null ? 0f : _font.Width(s, sizePx);

		public bool Image(string key, float x, float y, float w, float h, CssColor tint)
		{
			if (_assets == null)
				return false;
			Texture2D t = _assets.Get(key, out var crop);
			if (t == null)
				return false;
			float cx = x + crop.X * w, cy = y + crop.Y * h, cw = crop.W * w, ch = crop.H * h;
			_sb.Draw(t, new Vector2(cx, cy), null, C(tint), 0f, Vector2.Zero, new Vector2(cw / t.Width, ch / t.Height), SpriteEffects.None, 0f);
			return true;
		}

		public void Clip(float x, float y, float w, float h)
		{
			_sb.End();
			_savedScissor = _gd.ScissorRectangle;
			Rectangle vp = _gd.Viewport.Bounds;
			var r = Rectangle.Intersect(new Rectangle((int)x, (int)y, (int)Math.Ceiling(w), (int)Math.Ceiling(h)), vp);
			_gd.ScissorRectangle = r;
			_clipped = true;
			_sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, ScissorState, null, Matrix.Identity);
		}

		public void Unclip()
		{
			if (!_clipped)
				return;
			_sb.End();
			_gd.ScissorRectangle = _savedScissor;
			_clipped = false;
			// Back to what the interface layer began with (InterfaceScaleType.None).
			_sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Matrix.Identity);
		}

		public void Dispose()
		{
			_pixel?.Dispose();
			_ramp?.Dispose();
			_disc?.Dispose();
			_pixel = _ramp = _disc = null;
		}
	}
}
