// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// The textures of the button pictures (button-icons). <see cref="Get"/> gives one picture rendered <paramref name="scale"/> times (1 to 4, by
	/// replicating pixels, so the pixel art stays crisp), or null when the tilemap is not loaded. The mod implements it; the canvas only draws it.
	/// </summary>
	public interface IPromptTextureSource
	{
		Texture2D Get(PromptIcon icon, int scale);
	}

	/// <summary>
	/// controller-pictures: the Controllers screen's pictures (Assets/UI/Controllers). <see cref="Get"/> gives a family's picture, loaded once by the mod
	/// (ControllerPictureSystem), or null when it is not loaded. The mod implements it; the canvas only draws it.
	/// </summary>
	public interface IControllerPictureSource
	{
		Texture2D Get(ControllerFamily family);
	}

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
	public sealed class CssSpriteBatchCanvas : ICssCanvas, IPromptIconCanvas, IControllerPictureCanvas, ICssCropCanvas, IDisposable
	{
		/// <summary>The button pictures, set once by the mod (InputPrompts). Null (tests, headless hosts): <see cref="DrawIcon"/> draws nothing and the text stays.</summary>
		public static IPromptTextureSource PromptTextures;

		/// <summary>controller-pictures: the controller pictures, set once by the mod (ControllerPictureSystem). Null (headless hosts): the cards draw their stand-in shapes.</summary>
		public static IControllerPictureSource ControllerPictureSource;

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
				// controllers-screen (round 2): four calls, no array per text
				_font.Draw(_sb, s, pos + new Vector2(-o, 0), oc, sizePx);
				_font.Draw(_sb, s, pos + new Vector2(o, 0), oc, sizePx);
				_font.Draw(_sb, s, pos + new Vector2(0, -o), oc, sizePx);
				_font.Draw(_sb, s, pos + new Vector2(0, o), oc, sizePx);
			}
			_font.Draw(_sb, s, pos, C(c), sizePx);
		}

		public float TextWidth(string s, float sizePx) => string.IsNullOrEmpty(s) || _font == null ? 0f : _font.Width(s, sizePx);

		/// <summary>A button picture with its top left at (x, y) and <paramref name="height"/> pixels tall (alpha 0..255 of the line it is in).</summary>
		public bool DrawIcon(PromptIcon icon, float x, float y, float height, int alpha)
		{
			IPromptTextureSource source = PromptTextures;
			if (source == null || height < 4f || alpha <= 0)
				return false;
			int scale = Math.Clamp((int)Math.Ceiling(height / (16f * icon.Rows)), 1, 4);
			Texture2D t = source.Get(icon, scale);
			if (t == null || t.IsDisposed)
				return false;
			float w = height * icon.Aspect;
			// Premultiplied texture, so the alpha is a multiply of the whole colour. The corner is rounded so the pixels of the art stay on the grid.
			var pos = new Vector2(MathF.Round(x), MathF.Round(y));
			_sb.Draw(t, pos, null, Color.White * (Math.Min(255, alpha) / 255f), 0f, Vector2.Zero, new Vector2(w / t.Width, height / t.Height), SpriteEffects.None, 0f);
			return true;
		}

		private static Texture2D Picture(ControllerFamily family)
		{
			Texture2D t = ControllerPictureSource?.Get(family);
			return t != null && !t.IsDisposed && t.Width > 0 && t.Height > 0 ? t : null;
		}

		/// <summary>controller-pictures: a controller picture's size in its own pixels; false while it is not loaded (the stand-in is drawn).</summary>
		public bool PictureSize(ControllerFamily family, out int width, out int height)
		{
			Texture2D t = Picture(family);
			width = t?.Width ?? 0;
			height = t?.Height ?? 0;
			return t != null;
		}

		/// <summary>
		/// controller-pictures: a controller picture with its top left at (x, y), <paramref name="scale"/> screen pixels per picture pixel (a whole number:
		/// ControllerPictures.FitScale), POINT sampled so every picture pixel stays a sharp square. The batch is flushed and begun again around it with the
		/// same blend, clip and matrix, only the sampler changed, then back to the linear sampler the other drawings use.
		/// </summary>
		public bool DrawPicture(ControllerFamily family, float x, float y, float scale, int alpha)
		{
			Texture2D t = Picture(family);
			if (t == null || alpha <= 0 || !(scale > 0f))
				return false;
			_sb.End();
			Begin(SamplerState.PointClamp); // point-sampled
			// Premultiplied texture, so the alpha is a multiply of the whole colour. The corner on whole pixels keeps the art on the screen's grid.
			_sb.Draw(t, new Vector2(MathF.Round(x), MathF.Round(y)), null, Color.White * (Math.Min(255, alpha) / 255f), 0f, Vector2.Zero, scale,
				SpriteEffects.None, 0f);
			_sb.End();
			Begin(SamplerState.LinearClamp);
			return true;
		}

		/// <summary>Begins the batch as <see cref="Clip"/> (inside a clip) or <see cref="Unclip"/> (outside) begin it, with <paramref name="sampler"/>.</summary>
		private void Begin(SamplerState sampler)
		{
			if (_clipped)
				_sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, sampler, DepthStencilState.None, ScissorState, null, Matrix.Identity);
			else
				_sb.Begin(SpriteSortMode.Deferred, null, sampler, null, null, null, Matrix.Identity);
		}

		public bool TryCrop(string key, out float x, out float y, out float w, out float h)
		{
			x = y = 0f;
			w = h = 1f;
			if (_assets == null || _assets.Get(key, out var crop) == null)
				return false;
			(x, y, w, h) = crop;
			return true;
		}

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
