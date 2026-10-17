// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>Position, normal, colour and TWO texture coordinates: 44 B. ModelTev's vertex (one coordinate set per TObj
	/// stage, each already through its own tobj.c MakeTextureMtx).</summary>
	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	public struct VertexPNCTT : IVertexType
	{
		public Vector3 Position;
		public Vector3 Normal;
		public Color Color;
		public Vector2 Tex0, Tex1;

		public static readonly VertexDeclaration Declaration = new(
			new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
			new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
			new VertexElement(24, VertexElementFormat.Color, VertexElementUsage.Color, 0),
			new VertexElement(28, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
			new VertexElement(36, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1));

		VertexDeclaration IVertexType.VertexDeclaration => Declaration;
	}

	/// <summary>The GPU objects one painter uses (FighterRenderer owns one; an offline harness makes its own).</summary>
	public sealed class ModelPaintContext : IDisposable
	{
		public GraphicsDevice Gd;
		public BasicEffect Fx;            // the rig's lights already applied (LightRig.ApplyTo), View / Projection set
		public Effect Tev;                // ModelTevShader (null: TEV meshes fall back to the passes, coverage passes skipped)
		public SamplerState[] Samplers;   // [wrapS * 3 + wrapT], linear
		public BlendState Over, Lerp, Mul, Add;
		public Vector3 UnlitTint = Vector3.One;
		public Vector3? CostumeColor;
		/// <summary>g23: set only while a metal fighter is drawn with its normal meshes (the metal material is not in the body
		/// file). Null on every other draw. Multiplies the lit colour and the unlit tint. It does not multiply the material
		/// again: a lit pre-texture mesh would be tinted twice.</summary>
		public Vector3? MetalTint;
        public Vector4 HealingOverlay; // selected original ColAnim8 only; never host-timed
		public readonly Dictionary<int, BlendState> PeBlends = new();
		public readonly Dictionary<int, DepthStencilState> PeDepths = new();
		/// <summary>The SRCCLR coverage pass: writes only the RT's alpha, "over" on alpha (a = a_src + a_dst (1 - a_src)).</summary>
		public BlendState CoverAlpha;
		public int TevMeshes, CoverPasses;  // this context's counts (diagnostics)

		public static ModelPaintContext Create(GraphicsDevice gd, BasicEffect fx, Effect tev)
		{
			var c = new ModelPaintContext { Gd = gd, Fx = fx, Tev = tev, Samplers = new SamplerState[9] };
			var modes = new[] { TextureAddressMode.Clamp, TextureAddressMode.Wrap, TextureAddressMode.Mirror };
			for (int s = 0; s < 3; s++)
			for (int t = 0; t < 3; t++)
				c.Samplers[s * 3 + t] = new SamplerState { Filter = TextureFilter.Linear, AddressU = modes[s], AddressV = modes[t], AddressW = TextureAddressMode.Clamp };
			// The RT keeps PREMULTIPLIED colour (FighterDrawLayer paints it with Terraria's premultiplied alpha blend):
			// "over" = colour src*a + dst*(1-a), alpha src + dst*(1-a).
			c.Over = new BlendState { ColorSourceBlend = Blend.SourceAlpha, ColorDestinationBlend = Blend.InverseSourceAlpha, AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.InverseSourceAlpha };
			// Extra texture passes change the colour of what the base pass wrote and keep its coverage (alpha).
			c.Lerp = new BlendState { ColorSourceBlend = Blend.SourceAlpha, ColorDestinationBlend = Blend.InverseSourceAlpha, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One };
			c.Mul = new BlendState { ColorSourceBlend = Blend.DestinationColor, ColorDestinationBlend = Blend.Zero, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One };
			c.Add = new BlendState { ColorSourceBlend = Blend.SourceAlpha, ColorDestinationBlend = Blend.One, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One };
			c.CoverAlpha = new BlendState
			{
				ColorWriteChannels = ColorWriteChannels.Alpha,
				ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.Zero,
				AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.InverseSourceAlpha,
			};
			return c;
		}

		public void Dispose()
		{
			if (Samplers != null) foreach (var s in Samplers) s?.Dispose();
			Samplers = null;
			Over?.Dispose(); Lerp?.Dispose(); Mul?.Dispose(); Add?.Dispose(); CoverAlpha?.Dispose();
			Over = Lerp = Mul = Add = CoverAlpha = null;
			foreach (var b in PeBlends.Values) b.Dispose();
			PeBlends.Clear();
			foreach (var d in PeDepths.Values) d.Dispose();
			PeDepths.Clear();
			Tev?.Dispose(); Tev = null;
		}
	}

	/// <summary>
	/// The mesh drawing of the 3D renderer (FighterRenderer.DrawModel, moved here by agent:renderer-2 so it is Terraria-free
	/// and an offline FNA harness runs THIS code): one pass of the visible meshes of a model, the opaque ones or the
	/// translucent ones, into the current render target, with the MObj's PE blend; extra textures as extra passes
	/// (MtbmLayer); the chains the passes cannot do (MtbmMesh.Tev) in ONE pass of ModelTev; a coverage pass after the meshes
	/// whose PE multiplies the destination by the source colour (MtbmMesh.DstColor); and this frame's material
	/// (MtbmMesh.Live*, DrawState) when the engine published it.
	/// </summary>
	public static class ModelPainter
	{
		private const int GxBmBlend = 1;
		private const uint PobjCullFront = 1u << 14, PobjCullBack = 1u << 15;   // sysdolphin forward.h

		/// <summary>pobj.c HSD_PObjDisp's cull mode for a TRANSLUCENT mesh (agent:renderer-2): POBJ_CULLBACK -> GX_CULL_BACK,
		/// which is FNA's CullCounterClockwise in this view (measured: Fox's whole body drawn with it is pixel-identical to
		/// CullNone, with CullClockwise 8962 px change), CULLFRONT the other one, both = not drawn (null). Opaque meshes stay
		/// two-sided (the depth test hides their back faces: no visible difference); a translucent one drawn two-sided adds a
		/// layer per back face that Melee never draws (the SRCCLR afterimages multiplied the background twice). The flags of
		/// the DObj's PObjs come OR-ed in the .mtbm (the converter), so a DObj mixing culled and two-sided PObjs is culled.</summary>
		public static RasterizerState CullOf(MtbmMesh me, bool xlu)
		{
			if (!xlu) return RasterizerState.CullNone;
			uint c = me.PobjFlags & (PobjCullFront | PobjCullBack);
			return c == PobjCullBack ? RasterizerState.CullCounterClockwise : c == PobjCullFront ? RasterizerState.CullClockwise : c == 0 ? RasterizerState.CullNone : null;
		}

		/// <summary>The MObj's PE blend (GX_BM_BLEND with its src/dst factors, mobj.c / HSD_PEDesc): Samus's charge-shot
		/// rings, Pikachu's and Pichu's thunder, Fox's and Falco's lasers, the fireballs' glow are SRCALPHA + ONE (additive).
		/// SRCALPHA / INVSRCALPHA is the usual "over". Any other pair keeps the RT's coverage (alpha) as the additive one does,
		/// so on screen (premultiplied) it adds to what is behind the fighter (DstColor meshes get the coverage pass).</summary>
		public static BlendState PeBlend(ModelPaintContext c, int src, int dst)
		{
			if (src == 4 && dst == 5) return c.Over;
			if (src == 4 && dst == 1) return c.Add;
			int key = (src & 7) * 8 + (dst & 7);
			if (!c.PeBlends.TryGetValue(key, out BlendState b))
			{
				Blend[] sf = { Blend.Zero, Blend.One, Blend.DestinationColor, Blend.InverseDestinationColor, Blend.SourceAlpha, Blend.InverseSourceAlpha, Blend.DestinationAlpha, Blend.InverseDestinationAlpha };
				Blend[] df = { Blend.Zero, Blend.One, Blend.SourceColor, Blend.InverseSourceColor, Blend.SourceAlpha, Blend.InverseSourceAlpha, Blend.DestinationAlpha, Blend.InverseDestinationAlpha };
				b = new BlendState { ColorSourceBlend = sf[src & 7], ColorDestinationBlend = df[dst & 7], AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One };
				c.PeBlends[key] = b;
			}
			return b;
		}

		/// <summary>Sphere map from the skinned normal (the camera looks down -Z, so view space = Melee space): an
		/// approximation of GX's reflection texgen (COORD_REFLECTION).</summary>
		public static void SphereUv(MtbmMesh me)
		{
			VertexPNCT[] o = me.Skinned;
			for (int v = 0; v < me.VertexCount; v++)
				o[v].Tex = new Vector2(0.5f + 0.5f * o[v].Normal.X, 0.5f - 0.5f * o[v].Normal.Y);
		}

		private static void SetUv(MtbmMesh me, Vector2[] uv)
		{
			VertexPNCT[] o = me.Skinned;
			for (int v = 0; v < me.VertexCount; v++) o[v].Tex = uv[v];
		}

		private static void Submit(GraphicsDevice gd, MtbmMesh me)
		{
			if (me.Indices16 != null)
				gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, me.Skinned, 0, me.VertexCount, me.Indices16, 0, me.TriangleCount);
			else
				gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, me.Skinned, 0, me.VertexCount, me.Indices32, 0, me.TriangleCount);
		}

		/// <summary>One pass of the visible meshes of a model: the opaque ones (xlu false) or the translucent ones. Adds the
		/// meshes and triangles drawn to the counters.</summary>
		public static void Draw(ModelPaintContext c, MtbmModel model, bool[] vis, bool xlu, ref int meshes, ref int tris)
		{
			GraphicsDevice gd = c.Gd;
			BasicEffect fx = c.Fx;
			try
			{
			for (int mi = 0; mi < model.Meshes.Length; mi++)
			{
				if (!vis[mi]) continue;
				MtbmMesh me = model.Meshes[mi];
				uint render = me.LiveRenderOn ? me.LiveRenderFlags : me.RenderFlags;
				bool liveXlu = me.LiveRenderOn ? (render & (1u << 30)) != 0 : me.Xlu;
				if (liveXlu != xlu) continue;
				RasterizerState cull = CullOf(me, xlu);
				if (cull == null) continue;   // POBJ_CULLFRONT | POBJ_CULLBACK: HSD draws nothing
				gd.RasterizerState = cull;
				Texture2D tex = me.Texture >= 0 ? (me.LiveOn && me.LiveTex != null ? me.LiveTex : model.Textures[me.Texture]) : null;
				uint colormap = (me.TexFlags >> 16) & 0xF;
				Vector3 dif = c.CostumeColor ?? (me.LiveOn ? me.LiveDiffuse : me.Diffuse.ToVector3());
				float matAlpha = me.LiveOn ? me.LiveAlpha : me.Alpha;
				bool defaultPe = me.LiveRenderOn && !me.LivePeOn;
				int peType = me.LivePeOn ? (int)(me.LivePe1 & 255) : defaultPe ? (xlu ? GxBmBlend : 0) : me.PeType;
				int peSrc = me.LivePeOn ? (int)((me.LivePe1 >> 8) & 255) : defaultPe ? 4 : me.PeSrc;
				int peDst = me.LivePeOn ? (int)((me.LivePe1 >> 16) & 255) : defaultPe ? 5 : me.PeDst;
				BlendState pe = peType == GxBmBlend ? PeBlend(c, peSrc, peDst) : (me.LivePeOn || defaultPe) && peType == 0 ? BlendState.Opaque : c.Over;
				DepthStencilState depth = DepthOf(c, me, render, xlu);
				// GX_NEVER rejects the entire composed fragment, including any fallback texture passes.
				if ((depth.DepthBufferEnable && depth.DepthBufferFunction == CompareFunction.Never) || (me.LivePeOn && AlphaRejectsAll(me.LivePe2))) continue;

				// HSD_MObjSetup composes all texture stages before PE; a second depth test cannot emulate GX_LESS.
				bool twoStages = me.Layers.Length == 1 && me.Layers[0].TObj != null;
				bool alphaTest = me.LivePeOn ? (me.LivePe2 & 0xFFFFFF00) != 0x07000700 : defaultPe && xlu && (render & (1u << 29)) == 0;
				bool healingTev = c.HealingOverlay.W > 0f && me.Layers.Length <= 1 && (tex == null || me.BaseTObj != null);
                if ((healingTev || me.Tev || me.BaseTObj?.ColorMap == 2 || twoStages || (me.Layers.Length == 0 && alphaTest)) && c.Tev != null && DrawTev(c, model, me, tex, dif, matAlpha, xlu, pe, depth, alphaOut: false))
				{
					meshes++;
					tris += me.TriangleCount;
					c.TevMeshes++;
					if (peType == GxBmBlend && (peDst == 2 || peDst == 3) && DrawTev(c, model, me, tex, dif, matAlpha, xlu, c.CoverAlpha, CoverageDepth(c, depth), alphaOut: true)) c.CoverPasses++;
					continue;
				}

				// Base pass.
				if (me.DynamicUv || me.LiveUvOn || me.UvWasLive)
				{
					bool live = me.LiveUvOn && me.LiveUv != null;
					if (tex != null && me.BaseCoord == 1) SphereUv(me); else SetUv(me, live ? me.LiveUv : me.Uv);
					me.UvWasLive = live;
				}
				gd.BlendState = pe;
				gd.DepthStencilState = depth;
				bool baseLit = me.Lit && !(me.BaseUnlit && tex != null);
				fx.LightingEnabled = baseLit;
				fx.TextureEnabled = tex != null;
				fx.Texture = tex;
				fx.VertexColorEnabled = me.UseVertexColor;
				// COLORMAP_REPLACE (most DObjs): the texture is the colour; MODULATE: texture x material.
				Vector3 col = tex == null ? dif : colormap == MtbmMesh.ColorMapModulate ? dif : Vector3.One;
				if (c.MetalTint.HasValue) col *= c.MetalTint.Value;   // g23: metal look, including REPLACE's white
				fx.DiffuseColor = baseLit ? col : col * c.UnlitTint;
				// The material alpha only blends in the translucent pass (HSD: no blending without RENDER_XLU). The engine's
				// live alpha is taken as it is (0 = invisible, as in Melee); the file's 0 keeps the old meaning (opaque).
				// agent:n11-attack-colors: except when the base TObj's ALPHAMAP replaces it (REPLACE, or BLEND at 1.0) and no lit
				// channel multiplies it back (mobj.c MObjMakeTExp: material alpha -> tobj.c TObjMakeTExp alphamap; the RAS alpha
				// only with RENDER_DIFFUSE, before the EXT stage): HSD then shows the texture's alpha, whatever the material's
				// (the yellow glow of Ness's PK Fire, the core of Mario's / Luigi's fireball have material alpha 0).
				bool texAlpha = tex != null && me.BaseTObj != null && (!me.Lit || !me.BaseTObj.Diffuse)
				                && (me.BaseTObj.AlphaMap == 4 || (me.BaseTObj.AlphaMap == 2 && me.BaseTObj.Blending >= 0.999f));
				fx.Alpha = !xlu || texAlpha ? 1f : me.LiveOn ? Math.Clamp(matAlpha, 0f, 1f) : matAlpha > 0f && matAlpha <= 1f ? matAlpha : 1f;
				fx.CurrentTechnique.Passes[0].Apply();
				gd.SamplerStates[0] = c.Samplers[Math.Clamp(me.WrapS, 0, 2) * 3 + Math.Clamp(me.WrapT, 0, 2)];
				Submit(gd, me);
				meshes++;
				tris += me.TriangleCount;

				// Extra textures: one more pass each, same triangles, depth test only (LessEqual on the same depths).
				for (int li = 0; li < me.Layers.Length; li++)
				{
					MtbmLayer l = me.Layers[li];
					Texture2D lt = me.LiveOn && me.LiveLayerTex != null && li < me.LiveLayerTex.Length && me.LiveLayerTex[li] != null ? me.LiveLayerTex[li] : model.Textures[l.Texture];
					if (lt == null) continue;
					if (l.Coord == 1) SphereUv(me);
					else SetUv(me, me.LiveOn && me.LiveLayerUvOn != null && li < me.LiveLayerUvOn.Length && me.LiveLayerUvOn[li] ? me.LiveLayerUv[li] : l.Uv);
					// DIFFUSE-stage textures are lit like the base; EXT-stage ones come after the light (unlit).
					bool lit = me.Lit && l.Lit;
					float alpha = 1f;
					switch (l.ColorMap)
					{
						case MtbmMesh.ColorMapBlend: gd.BlendState = c.Lerp; alpha = Math.Clamp(l.Blending, 0f, 1f); break;
						case MtbmMesh.ColorMapAlphaMask: gd.BlendState = c.Lerp; break;
						case MtbmMesh.ColorMapReplace: gd.BlendState = c.Lerp; break;
						case MtbmMesh.ColorMapModulate: gd.BlendState = c.Mul; lit = false; break;
						default: gd.BlendState = c.Add; lit = false; break; // ADD
					}
					if (alpha <= 0f) continue;
					gd.DepthStencilState = DepthStencilState.DepthRead;
					fx.LightingEnabled = lit;
					fx.TextureEnabled = true;
					fx.Texture = lt;
					fx.VertexColorEnabled = false;
					Vector3 layerCol = lit || l.ColorMap == MtbmMesh.ColorMapModulate ? Vector3.One : c.UnlitTint;
					if (c.MetalTint.HasValue) layerCol *= c.MetalTint.Value;
					fx.DiffuseColor = layerCol;
					fx.Alpha = alpha;
					fx.CurrentTechnique.Passes[0].Apply();
					gd.SamplerStates[0] = c.Samplers[Math.Clamp(l.WrapS, 0, 2) * 3 + Math.Clamp(l.WrapT, 0, 2)];
					Submit(gd, me);
				}

				// GX_BL_SRCCLR as the destination factor: the colour pass above multiplied what the RT holds; this pass makes the
				// RT's coverage carry the same product onto Terraria's scene (composite: scene * (1 - a) + rgb), with the mean of
				// the source colour (APPROXIMATE: one alpha channel cannot hold a per-channel product).
				if ((peType == GxBmBlend && (peDst == 2 || peDst == 3)) && c.Tev != null && DrawTev(c, model, me, tex, dif, matAlpha, xlu, c.CoverAlpha, depth, alphaOut: true))
					c.CoverPasses++;
			}
			}
			finally
			{
				// Same three assignments the success path always applied. A throw in Submit used to skip them.
				// Far DrawView and ResultsPose do not restore blend, depth or rasterizer around this call.
				gd.BlendState = c.Over;
				gd.DepthStencilState = DepthStencilState.Default;
				gd.RasterizerState = RasterizerState.CullNone;
			}
		}

		// HSD_SetupPEMode: a live PE overrides render-mode depth flags.
		public static DepthStencilState DepthOf(ModelPaintContext c, MtbmMesh me, uint render, bool xlu)
		{
			if (!me.LivePeOn && !me.LiveRenderOn) return xlu && me.NoZUpdate ? DepthStencilState.DepthRead : DepthStencilState.Default;
			bool enable = !me.LivePeOn || (me.LivePe0 & 0x10) != 0;
			bool write = me.LivePeOn ? (me.LivePe0 & 0x20) != 0 : (render & (1u << 29)) == 0;
			int func = me.LivePeOn ? (int)(me.LivePe2 & 7) : (render & (1u << 27)) != 0 ? 7 : 3;
			int key = func | (enable ? 8 : 0) | (write ? 16 : 0);
			if (!c.PeDepths.TryGetValue(key, out DepthStencilState d))
			{
				CompareFunction[] funcs = { CompareFunction.Never, CompareFunction.Less, CompareFunction.Equal, CompareFunction.LessEqual, CompareFunction.Greater, CompareFunction.NotEqual, CompareFunction.GreaterEqual, CompareFunction.Always };
				d = new DepthStencilState { DepthBufferEnable = enable, DepthBufferWriteEnable = write, DepthBufferFunction = funcs[func] };
				c.PeDepths[key] = d;
			}
			return d;
		}

		// Constant GX alpha tests can reject all fragments even on the legacy fallback path.
		private static bool AlphaRejectsAll(uint pe2)
		{
			int c0 = (int)((pe2 >> 8) & 7), c1 = (int)((pe2 >> 24) & 7), op = (int)((pe2 >> 16) & 3);
			if (op == 0) return c0 == 0 || c1 == 0;
			if (op == 1) return c0 == 0 && c1 == 0;
			if ((c0 != 0 && c0 != 7) || (c1 != 0 && c1 != 7)) return false;
			return op == 2 ? c0 == c1 : c0 != c1;
		}

		// A second coverage-only pass must not reject the depth just written by the colour pass.
		private static DepthStencilState CoverageDepth(ModelPaintContext c, DepthStencilState depth)
		{
			if (!depth.DepthBufferWriteEnable) return depth;
			int key = depth.DepthBufferEnable ? 32 : 33;
			if (!c.PeDepths.TryGetValue(key, out DepthStencilState d))
			{
				d = new DepthStencilState { DepthBufferEnable = depth.DepthBufferEnable, DepthBufferWriteEnable = false, DepthBufferFunction = CompareFunction.Equal };
				c.PeDepths[key] = d;
			}
			return d;
		}

		private static readonly float[] Cw = new float[5], Aw = new float[4];

		/// <summary>ModelTev: the base and (for a Tev chain) the layer as two TEV stages at their own coordinates, lit with the
		/// context's BasicEffect lights; or (alphaOut) the coverage pass of a DstColor mesh. False when it cannot draw.</summary>
		private static bool DrawTev(ModelPaintContext c, MtbmModel model, MtbmMesh me, Texture2D baseTex, Vector3 dif, float matAlpha, bool xlu,
		                            BlendState blend, DepthStencilState depth, bool alphaOut)
		{
			Effect e = c.Tev;
			GraphicsDevice gd = c.Gd;
			BasicEffect fx = c.Fx;
			MtbmLayer layer = me.Layers.Length == 1 ? me.Layers[0] : null;
			Texture2D lt = null;
			if (layer != null)
			{
				lt = me.LiveOn && me.LiveLayerTex != null && me.LiveLayerTex.Length > 0 && me.LiveLayerTex[0] != null ? me.LiveLayerTex[0] : model.Textures[layer.Texture];
				if (lt == null) return false;
			}
			bool stage0 = baseTex != null && me.BaseTObj != null;
			if (me.Tev && !stage0) return false;
			if (layer != null && layer.TObj == null) return false;
			Vector2[] uv0 = me.LiveUvOn && me.LiveUv != null ? me.LiveUv : me.Uv;
			Vector2[] uv1 = layer == null ? null : me.LiveOn && me.LiveLayerUvOn != null && me.LiveLayerUvOn.Length > 0 && me.LiveLayerUvOn[0] ? me.LiveLayerUv[0] : layer.Uv;
			if (me.TevVerts == null || me.TevVerts.Length != me.VertexCount) me.TevVerts = new VertexPNCTT[me.VertexCount];
			VertexPNCTT[] tv = me.TevVerts;
			VertexPNCT[] sk = me.Skinned;
			for (int v = 0; v < me.VertexCount; v++)
			{
				tv[v].Position = sk[v].Position;
				tv[v].Normal = sk[v].Normal;
				tv[v].Color = sk[v].Color;
				tv[v].Tex0 = me.BaseCoord == 1 ? new Vector2(0.5f + 0.5f * sk[v].Normal.X, 0.5f - 0.5f * sk[v].Normal.Y) : uv0 != null ? uv0[v] : Vector2.Zero;
				tv[v].Tex1 = layer?.Coord == 1 ? new Vector2(0.5f + 0.5f * sk[v].Normal.X, 0.5f - 0.5f * sk[v].Normal.Y) : uv1 != null ? uv1[v] : Vector2.Zero;
			}
			e.Parameters["WorldViewProj"].SetValue(fx.World * fx.View * fx.Projection);
			// g23: metal scales the lights and the flat tint only. Base (the material) is not scaled: a lit pre-texture
			// mesh would then be tinted twice. A post-texture REPLACE stage runs after this multiply and ignores it.
			Vector3 amb = fx.AmbientLightColor;
			Vector3 l0 = fx.DirectionalLight0.Enabled ? fx.DirectionalLight0.DiffuseColor : Vector3.Zero;
			Vector3 l1 = fx.DirectionalLight1.Enabled ? fx.DirectionalLight1.DiffuseColor : Vector3.Zero;
			Vector3 flat = c.UnlitTint;
			if (c.MetalTint is Vector3 mt) { amb *= mt; l0 *= mt; l1 *= mt; flat *= mt; }
			e.Parameters["Ambient"].SetValue(amb);
			e.Parameters["L0Dir"].SetValue(fx.DirectionalLight0.Direction);
			e.Parameters["L0Col"].SetValue(l0);
			e.Parameters["L1Dir"].SetValue(fx.DirectionalLight1.Direction);
			e.Parameters["L1Col"].SetValue(l1);
			e.Parameters["Lit"].SetValue(me.Lit ? 1f : 0f);
			e.Parameters["Flat"].SetValue(flat);
			float a = !xlu ? 1f : me.LiveOn ? Math.Clamp(matAlpha, 0f, 1f) : matAlpha > 0f && matAlpha <= 1f ? matAlpha : 1f;
			e.Parameters["HealingOverlay"].SetValue(c.HealingOverlay);
            e.Parameters["Base"].SetValue(new Vector4(dif, a));
			e.Parameters["UseVertex"].SetValue(me.UseVertexColor ? 1f : 0f);
			if (stage0)
			{
				MtbmTObj t = me.BaseTObj;
				HsdMaterial.TevWeights(t.ColorMap, t.AlphaMap, t.Blending, Cw, Aw);
				e.Parameters["C0w"].SetValue(new Vector4(Cw[0], Cw[1], Cw[2], Cw[3]));
				e.Parameters["C0w4"].SetValue(Cw[4]);
				e.Parameters["A0w"].SetValue(new Vector4(Aw[0], Aw[1], Aw[2], Aw[3]));
				e.Parameters["Tex0On"].SetValue(1f);
				e.Parameters["Tex0Pre"].SetValue(t.Diffuse ? 1f : 0f);
				e.Parameters["Tex0"].SetValue(baseTex);
			}
			else
			{
				e.Parameters["Tex0On"].SetValue(0f);
				e.Parameters["Tex0"].SetValue(baseTex);
			}
			if (layer != null)
			{
				MtbmTObj t = layer.TObj;
				HsdMaterial.TevWeights(t.ColorMap, t.AlphaMap, t.Blending, Cw, Aw);
				e.Parameters["C1w"].SetValue(new Vector4(Cw[0], Cw[1], Cw[2], Cw[3]));
				e.Parameters["C1w4"].SetValue(Cw[4]);
				e.Parameters["A1w"].SetValue(new Vector4(Aw[0], Aw[1], Aw[2], Aw[3]));
				e.Parameters["Tex1On"].SetValue(1f);
				e.Parameters["Tex1Pre"].SetValue(t.Diffuse ? 1f : 0f);
				e.Parameters["Tex1"].SetValue(lt);
			}
			else
			{
				e.Parameters["Tex1On"].SetValue(0f);
				e.Parameters["Tex1"].SetValue(lt ?? baseTex);
			}
			// state.c HSD_SetupPEMode: alpha compare sees the completed TEV alpha, before coverage conversion.
			int ac0 = 7, ac1 = 7, aop = 0, ref0 = 0, ref1 = 0;
			if (me.LivePeOn)
			{
				ac0 = (int)((me.LivePe2 >> 8) & 7); ac1 = (int)((me.LivePe2 >> 24) & 7);
				aop = (int)((me.LivePe2 >> 16) & 3); ref0 = (int)((me.LivePe0 >> 8) & 255); ref1 = (int)((me.LivePe0 >> 16) & 255);
			}
			else if (me.LiveRenderOn && xlu && (me.LiveRenderFlags & (1u << 29)) == 0) ac0 = ac1 = 4;
			e.Parameters["AlphaCompare"].SetValue(new Vector4(ac0, ref0, ac1, ref1));
			e.Parameters["AlphaOp"].SetValue((float)aop);
			e.Parameters["AlphaOut"].SetValue(alphaOut ? 1f : 0f);
			gd.BlendState = blend;
			gd.DepthStencilState = depth;
			e.CurrentTechnique = e.Techniques["Tev"];
			e.CurrentTechnique.Passes[0].Apply();
			// Sampler states after Apply (FNA applies them at the draw), one per stage's wrap.
			if (stage0) gd.SamplerStates[0] = c.Samplers[Math.Clamp(me.BaseTObj.WrapS, 0, 2) * 3 + Math.Clamp(me.BaseTObj.WrapT, 0, 2)];
			if (layer != null) gd.SamplerStates[1] = c.Samplers[Math.Clamp(layer.TObj.WrapS, 0, 2) * 3 + Math.Clamp(layer.TObj.WrapT, 0, 2)];
			if (me.Indices16 != null)
				gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, tv, 0, me.VertexCount, me.Indices16, 0, me.TriangleCount);
			else
				gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, tv, 0, me.VertexCount, me.Indices32, 0, me.TriangleCount);
			return true;
		}
	}
}
