// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// Draws Melee's off-screen magnifier with FNA (docs/RENDER_BUGS.md "Encuadre y lupa"). Two steps, as ifmagnify.c does:
	///  1. <see cref="RenderPicture"/> (ifMagnify_802FBBDC): the picture render target is erased with the stage colour and
	///     the fighter is drawn into it by an orthographic camera centred on its camera point with half extents
	///     <see cref="MagnifierMath.OrthoHalf"/>. The fighter is the 3D renderer's own image of it this frame (its view render
	///     target, premultiplied alpha, mapped by the view's centre and texel density), resampled into the picture.
	///  2. <see cref="DrawBubble"/> (ifMagnify_802FB8C0 + the HUD camera): the "lupe" model from the user's IfAll file, its
	///     root moved to the bubble's place, its arrow turned towards the fighter; the arrow and the ring in the port's colour
	///     (RENDER_CONSTANT: the material's diffuse), the disc showing the picture (GX_LINEAR, clamp). No blending (the
	///     model's PE has none) and no depth: the parts lie side by side on z = 0.
	/// Terraria-free (FNA only): the offline host draws the very same code into PNGs.
	/// </summary>
	public sealed class MagnifierPainter : IDisposable
	{
		private readonly BasicEffect _flat, _tex;
		private VertexPositionColor[] _col = new VertexPositionColor[192];
		private VertexPositionTexture[] _uv = new VertexPositionTexture[192];
		private readonly SamplerState _linearClamp = SamplerState.LinearClamp;

		public MagnifierPainter(GraphicsDevice gd)
		{
			_flat = new BasicEffect(gd) { VertexColorEnabled = true, TextureEnabled = false, LightingEnabled = false, FogEnabled = false };
			_tex = new BasicEffect(gd) { VertexColorEnabled = false, TextureEnabled = true, LightingEnabled = false, FogEnabled = false };
		}

		public void Dispose()
		{
			_flat.Dispose();
			_tex.Dispose();
		}

		/// <summary>
		/// Step 1 into <paramref name="picture"/> (the caller sets and restores the device's targets and states): erase with
		/// <paramref name="erase"/>, then, if there is one, the fighter's image <paramref name="fighter"/> whose centre is at
		/// (<paramref name="srcCxU"/>, <paramref name="srcCyU"/>) Melee units with <paramref name="srcTexelsPerUnit"/> texels per
		/// unit, placed so that the camera point (boneX, boneY) is the picture's centre and the picture spans 2 * half units.
		/// </summary>
		public void RenderPicture(GraphicsDevice gd, SpriteBatch sb, RenderTarget2D picture, Color erase, Texture2D fighter,
			float srcCxU, float srcCyU, float srcTexelsPerUnit, float boneX, float boneY, float halfX, float halfY)
		{
			gd.SetRenderTarget(picture);
			gd.Viewport = new Viewport(0, 0, picture.Width, picture.Height);
			gd.ScissorRectangle = gd.Viewport.Bounds;
			gd.Clear(erase);
			if (fighter == null || fighter.IsDisposed || !(srcTexelsPerUnit > 0f) || !(halfX > 0f) || !(halfY > 0f))
				return;
			float kx = picture.Width / (2f * halfX), ky = picture.Height / (2f * halfY);   // picture texels per unit
			float wU = fighter.Width / srcTexelsPerUnit, hU = fighter.Height / srcTexelsPerUnit;
			float left = srcCxU - wU * 0.5f, top = srcCyU + hU * 0.5f;
			var pos = new Vector2((left - (boneX - halfX)) * kx, ((boneY + halfY) - top) * ky);
			var scale = new Vector2(kx / srcTexelsPerUnit, ky / srcTexelsPerUnit);
			// The view keeps premultiplied colour: AlphaBlend (One, InverseSourceAlpha) puts the fighter over the erase colour.
			sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, _linearClamp, DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
			sb.Draw(fighter, pos, null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
			sb.End();
		}

		/// <summary>
		/// Step 2 on the current target (<paramref name="targetW"/> x <paramref name="targetH"/> pixels, top-left origin): the
		/// bubble whose root is at (hudX, hudY) HUD units, its arrow at <paramref name="arrowRadians"/>, mapped by
		/// <see cref="MagnifierMath.HudToPixels"/> (view rectangle and HUD half height). Saves and restores the blend, depth,
		/// rasterizer and first sampler states.
		/// </summary>
		public void DrawBubble(GraphicsDevice gd, MagnifierModel m, Texture2D picture, float viewX, float viewY, float viewW, float viewH,
			float halfHeight, float hudX, float hudY, float arrowRadians, Color portColor, int targetW, int targetH)
		{
			if (m == null || targetW <= 0 || targetH <= 0)
				return;
			BlendState pb = gd.BlendState;
			DepthStencilState pd = gd.DepthStencilState;
			RasterizerState pr = gd.RasterizerState;
			SamplerState ps = gd.SamplerStates[0];
			Viewport pv = gd.Viewport;
			Rectangle psc = gd.ScissorRectangle;
			try
			{
				// Vertices are in full-target pixels, including the centered ultrawide HUD offset.
				gd.Viewport = new Viewport(0, 0, targetW, targetH);
				gd.ScissorRectangle = gd.Viewport.Bounds;
				gd.BlendState = BlendState.Opaque;
				gd.DepthStencilState = DepthStencilState.None;
				gd.RasterizerState = RasterizerState.CullNone;
				Matrix proj = Matrix.CreateOrthographicOffCenter(0f, targetW, targetH, 0f, 0f, 1f);
				_flat.World = _tex.World = Matrix.Identity;
				_flat.View = _tex.View = Matrix.Identity;
				_flat.Projection = _tex.Projection = proj;
				var root = (hudX, hudY, 0f);
				// Joint order (the tree's draw order): the arrow, then the ring, then the picture disc.
				FlatPart(gd, m, m.Arrow, m.ArrowJoint, arrowRadians, root, portColor, viewX, viewY, viewW, viewH, halfHeight);
				FlatPart(gd, m, m.Ring, m.PictureJoint, null, root, portColor, viewX, viewY, viewW, viewH, halfHeight);
				if (picture != null && !picture.IsDisposed)
					TexturedPart(gd, m, m.Disc, m.PictureJoint, root, picture, viewX, viewY, viewW, viewH, halfHeight);
			}
			finally
			{
				gd.BlendState = pb;
				gd.DepthStencilState = pd;
				gd.RasterizerState = pr;
				gd.SamplerStates[0] = ps;
				gd.Viewport = pv;
				gd.ScissorRectangle = psc;
			}
		}

		private static void ToPixels(MagnifierModel m, in MagnifierModel.Srt joint, float? rz, (float, float, float) root, MagnifierModel.Vertex v,
			float viewX, float viewY, float viewW, float viewH, float halfHeight, out float px, out float py)
		{
			MagnifierModel.Apply(joint, v.X, v.Y, v.Z, rz, null, out float jx, out float jy, out float jz);
			MagnifierModel.Apply(m.Root, jx, jy, jz, null, root, out float hx, out float hy, out _);
			MagnifierMath.HudToPixels(viewX, viewY, viewW, viewH, halfHeight, hx, hy, out px, out py);
		}

		private void FlatPart(GraphicsDevice gd, MagnifierModel m, MagnifierModel.Vertex[] tris, in MagnifierModel.Srt joint, float? rz,
			(float, float, float) root, Color c, float viewX, float viewY, float viewW, float viewH, float halfHeight)
		{
			int n = tris.Length - tris.Length % 3;
			if (n == 0) return;
			if (_col.Length < n) _col = new VertexPositionColor[n];
			for (int i = 0; i < n; i++)
			{
				ToPixels(m, joint, rz, root, tris[i], viewX, viewY, viewW, viewH, halfHeight, out float px, out float py);
				_col[i] = new VertexPositionColor(new Vector3(px, py, 0f), c);
			}
			foreach (EffectPass p in _flat.CurrentTechnique.Passes)
			{
				p.Apply();
				gd.DrawUserPrimitives(PrimitiveType.TriangleList, _col, 0, n / 3);
			}
		}

		private void TexturedPart(GraphicsDevice gd, MagnifierModel m, MagnifierModel.Vertex[] tris, in MagnifierModel.Srt joint,
			(float, float, float) root, Texture2D picture, float viewX, float viewY, float viewW, float viewH, float halfHeight)
		{
			int n = tris.Length - tris.Length % 3;
			if (n == 0) return;
			if (_uv.Length < n) _uv = new VertexPositionTexture[n];
			for (int i = 0; i < n; i++)
			{
				ToPixels(m, joint, null, root, tris[i], viewX, viewY, viewW, viewH, halfHeight, out float px, out float py);
				_uv[i] = new VertexPositionTexture(new Vector3(px, py, 0f), new Vector2(tris[i].U, tris[i].V));
			}
			_tex.Texture = picture;
			foreach (EffectPass p in _tex.CurrentTechnique.Passes)
			{
				p.Apply();
				gd.SamplerStates[0] = _linearClamp;
				gd.DrawUserPrimitives(PrimitiveType.TriangleList, _uv, 0, n / 3);
			}
			_tex.Texture = null;
		}
	}
}
