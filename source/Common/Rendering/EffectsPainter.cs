// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>An effect model read this frame: its record, its pose snapshot (pose v1.1) and its materials.</summary>
	public sealed class FxModelInstance
	{
		public MtbEffect Effect;
		public byte[] Pose = new byte[16 * 1024];
		public int PoseLength;
		public MtbFxMaterial[] Materials = new MtbFxMaterial[64];
		public int MaterialCount;
		/// <summary>agent:renderer-2: the MTB v2.21 draw state of this effect (DrawState), when the model has an RBILLBOARD
		/// joint and the DLL gives it: the joints' own rotate.z. DrawLength 0 = none (the angle is deduced from the matrices).</summary>
		public byte[] Draw = new byte[4 * 1024];
		public int DrawLength;
	}

	/// <summary>Everything the engine says about the effects of one frame (EffectsRenderer fills it from melee_core.dll).</summary>
	public sealed class EffectsFrame
	{
		public MtbParticle[] Particles = new MtbParticle[1024];
		public int ParticleCount;
		public readonly List<FxModelInstance> Models = new();
		public int ModelCount;
		public readonly Dictionary<int, string> BankStems = new();   // efAsync bank index -> file stem ("EfCoData")

		public FxModelInstance ModelSlot(int i)
		{
			while (Models.Count <= i) Models.Add(new FxModelInstance());
			return Models[i];
		}
	}

	/// <summary>
	/// Draws Melee's effects from what melee_core.dll reads (docs/MELEE_EFFECTS.md "Implementación"), with the formulas of
	/// Melee's own display code, into the render target the caller set (Terraria-free: FNA only, so a test host renders the
	/// same frames offscreen). The camera is the mod's: orthographic, looking down -Z, +X right and +Y up, Melee units (the
	/// fighters' camera, FighterRenderer.DrawView), so Melee's view plane is the XY plane.
	///  * Particles: psDispSub / psDispSubAppSRT. The quad has corners c - P, c - Q, c + P, c + Q (a Trail's first and last
	///    at the previous point), P = (sx, sy), Q = (sx, -sy), turned by the particle's angle (rotate; with Trail/DirVec the
	///    screen direction of its motion); texture corners from HSD_PSDisp_8040C340; Mirror S/T wrap. Colour: psdisptev.c
	///    psSetupTev per kind bits (A, B, M of the shader), alpha compare, blend (kind >> 22 &amp; 3: 0 alpha, 1 additive);
	///    z test always, z write only in the TEXEDGE pass. Draw order: the DLL's (psDispParticles').
	///  * Effect models: skinned like the fighters (W from mtb_read_effect_pose x the file's IBM), each visible DObj with
	///    its material of this frame (MatAnim: colour, alpha, image, UV scroll) through mobj.c / tobj.c's TEV chain; PE
	///    blend (GX_BL_SRCALPHA / GX_BL_ONE = additive), XLU without z write. Models first, then particles (gx link 7:
	///    the effect GObjs before the particle GObj).
	/// The render target keeps PREMULTIPLIED colour (like FighterRenderer's): "over" = colour src*a + dst*(1-a), alpha
	/// src + dst*(1-a); "add" = colour src*a + dst, alpha unchanged. The draw layer paints it with Terraria's premultiplied
	/// alpha blend, so additive effects add light over the world.
	/// </summary>
	public static class EffectsPainter
	{
		private static readonly float[] _bbW = new float[12], _bbP = new float[12], _bbD = new float[12];
		// HSD_ParticleKind (psstructs.h)
		private const uint Tornado = 1u << 2, TexEdge = 1u << 3, MirrorS = 1u << 5, MirrorT = 1u << 6, PrimEnv = 1u << 7,
			TexInterpNear = 1u << 9, DispTexture = 1u << 10, Trail = 1u << 20, DirVec = 1u << 21, DispLighting = 1u << 31;
		// psdisp.c HSD_PSDisp_8040C340: (s, t) of the four corners, from index (kind >> 16) & 0xC.
		private static readonly byte[] CornerUv = { 0, 1, 0, 0, 1, 0, 1, 1, 1, 1, 1, 0, 0, 0, 0, 1, 0, 0, 0, 1, 1, 1, 1, 0, 1, 0, 1, 1, 0, 1, 0, 0 };
		// A GX point is "size" pixels of the GameCube's 640-wide frame; about this many Melee units each on Final Destination
		// (APPROXIMATE: the mod's camera is orthographic).
		private const float PointUnitsPerPixel = 0.18f;
		private const float FltMin = 1.17549435e-38f;

		public static BlendState BlendOver { get; } = new BlendState
		{
			ColorSourceBlend = Blend.SourceAlpha, ColorDestinationBlend = Blend.InverseSourceAlpha,
			AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.InverseSourceAlpha,
		};
		public static BlendState BlendAdd { get; } = new BlendState
		{
			ColorSourceBlend = Blend.SourceAlpha, ColorDestinationBlend = Blend.One,
			AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One,
		};
		private static SamplerState[] _samplers;   // [wrapS * 3 + wrapT] linear, then +9 point
		private static FxParticleVertex[] _pv = new FxParticleVertex[6 * 256];
		private static float[] _s = new float[12 * 64];

		public struct Stats
		{
			public int Particles, ParticleDraws, Models, Meshes, MissingTextures, SkippedModels;
		}

		private static SamplerState Sampler(int wrapS, int wrapT, bool point)
		{
			if (_samplers == null)
			{
				_samplers = new SamplerState[18];
				var modes = new[] { TextureAddressMode.Clamp, TextureAddressMode.Wrap, TextureAddressMode.Mirror };
				for (int p = 0; p < 2; p++)
				for (int s = 0; s < 3; s++)
				for (int t = 0; t < 3; t++)
					_samplers[p * 9 + s * 3 + t] = new SamplerState
					{
						Filter = p == 0 ? TextureFilter.Linear : TextureFilter.Point,
						AddressU = modes[s], AddressV = modes[t], AddressW = TextureAddressMode.Clamp,
					};
			}
			return _samplers[(point ? 9 : 0) + Math.Clamp(wrapS, 0, 2) * 3 + Math.Clamp(wrapT, 0, 2)];
		}

		public static void DisposeStatics()
		{
			if (_samplers != null) foreach (var s in _samplers) s?.Dispose();
			_samplers = null;
			foreach (var b in PeBlends.Values) b.Dispose();
			PeBlends.Clear();
		}

		private static Vector4 Rgba(uint c) => new((c & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, (c >> 24) / 255f);
		private static Color Col(Vector4 v) => new(v);

		/// <summary>Layer of a depth: 0 behind the fighters (z &lt; 0: Melee's camera looks from +Z), 1 in front.</summary>
		public static int LayerOf(float z) => z < 0f ? 0 : 1;

		/// <summary>Guard growth, hold, stun and reflect overlay the fighter even when their root drifts behind the XY plane.
		/// So does Fox's and Falco's Reflector (EfFxData m0..m2: ftfoxspeciallw.c efSync 1160..1162 -> efalt.c 0xBB8..0xBBA),
		/// pinned by position to HipN: its root z is the hip's, which changes sign with the facing (below 0 facing right).</summary>
		public static int LayerOf(EffectsFrame f, FxModelInstance mi)
		{
			if (f.BankStems.TryGetValue(mi.Effect.Bank, out string stem)
			    && ((stem == "EfCoData" && mi.Effect.Model >= 11 && mi.Effect.Model <= 14)
			        || (stem == "EfFxData" && mi.Effect.Model >= 0 && mi.Effect.Model <= 2)))
				return 1;
			return LayerOf(RootZ(mi));
		}

		// ---------------------------------------------------------------- bounds

		/// <summary>The XY box (Melee units) of what DrawLayer would draw in layer (0 back, 1 front, -1 both); false if nothing.</summary>
		public static bool Bounds(EffectsFrame f, EffectsAssets a, int layer, out Vector4 box)
		{
			box = new Vector4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
			for (int i = 0; i < f.ParticleCount; i++)
			{
				ref MtbParticle p = ref f.Particles[i];
				if ((p.Flags & NativeEffects.PDrawn) == 0 || (layer >= 0 && LayerOf(p.PosZ) != layer)) continue;
				float r = ParticleExtent(p) * 1.5f;
				Grow(ref box, p.PosX, p.PosY, r);
				if ((p.Kind & Trail) != 0) Grow(ref box, p.PrevX, p.PrevY, r);
			}
			for (int i = 0; i < f.ModelCount; i++)
			{
				FxModelInstance mi = f.Models[i];
				if (!ModelReady(f, a, mi, out FxModel model) || (layer >= 0 && LayerOf(f, mi) != layer)) continue;
				SkinAll(mi, model, ref box, true);
			}
			return box.X <= box.Z;
		}

		private static void Grow(ref Vector4 b, float x, float y, float r)
		{
			if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(r)) return;
			b.X = Math.Min(b.X, x - r); b.Y = Math.Min(b.Y, y - r); b.Z = Math.Max(b.Z, x + r); b.W = Math.Max(b.W, y + r);
		}

		private static float ParticleExtent(in MtbParticle p)
		{
			float s = p.Size * Math.Max(p.ScaleX, p.ScaleY);
			if ((p.Flags & NativeEffects.PPoint) != 0) s = p.Size * 0.5f * PointUnitsPerPixel;
			return Math.Abs(s);
		}

		// ---------------------------------------------------------------- the draw

		/// <summary>
		/// Draws one layer (0 back, 1 front, -1 both) into the current render target. The caller has set the target, cleared
		/// it (colour and depth) and the viewport; the camera is centred on (cx, cy) Melee units and covers wU x hU units.
		/// Changes BlendState, DepthStencilState, RasterizerState and SamplerStates[0..1]: the caller restores them.
		/// </summary>
		public static Stats DrawLayer(GraphicsDevice gd, Effect fx, EffectsFrame f, EffectsAssets a, int layer, float cx, float cy, float wU, float hU)
		{
			var st = new Stats();
			Matrix view = Matrix.CreateLookAt(new Vector3(cx, cy, 1000f), new Vector3(cx, cy, 0f), Vector3.Up);
			Matrix proj = Matrix.CreateOrthographic(wU, hU, 1f, 2000f);
			fx.Parameters["WorldViewProj"].SetValue(view * proj);
			gd.RasterizerState = RasterizerState.CullNone;

			// Effect models (gx link 7, render priority 1, before the particle GObj), in the gx list order.
			fx.CurrentTechnique = fx.Techniques["Model"];
			for (int i = 0; i < f.ModelCount; i++)
			{
				FxModelInstance mi = f.Models[i];
				if (!ModelReady(f, a, mi, out FxModel model)) { st.SkippedModels++; continue; }
				if (layer >= 0 && LayerOf(f, mi) != layer) continue;
				var dummy = new Vector4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
				SkinAll(mi, model, ref dummy, false);
				DrawModel(gd, fx, f, a, mi, model, ref st);
				st.Models++;
			}

			// Particles, in psDispParticles' order (TEXEDGE pass first).
			fx.CurrentTechnique = fx.Techniques["Particle"];
			int n = 0;
			Texture2D curTex = null;
			BlendState curBlend = null;
			SamplerState curSamp = null;
			bool curEdge = false;
			for (int i = 0; i < f.ParticleCount; i++)
			{
				ref MtbParticle p = ref f.Particles[i];
				if ((p.Flags & NativeEffects.PDrawn) == 0) continue;
				if (layer >= 0 && LayerOf(p.PosZ) != layer) continue;
				Texture2D tex;
				if ((p.Kind & DispTexture) != 0)
				{
					f.BankStems.TryGetValue((int)(p.Tex & 0xFF), out string stem);
					tex = a.Bank(stem)?.Particle((int)((p.Tex >> 8) & 0xFF), (int)((p.Tex >> 16) & 0xFF), (int)(p.Tex >> 24));
					if (tex == null) { st.MissingTextures++; continue; }
				}
				else tex = a.White;
				BlendState blend = ((p.Kind >> 22) & 3) == 1 ? BlendAdd : BlendOver;
				SamplerState samp = Sampler((p.Kind & MirrorS) != 0 ? 2 : 0, (p.Kind & MirrorT) != 0 ? 2 : 0, (p.Kind & TexInterpNear) != 0);
				bool edge = (p.Flags & NativeEffects.PEdgePass) != 0;
				if (n > 0 && (tex != curTex || blend != curBlend || samp != curSamp || edge != curEdge || n + 6 > _pv.Length))
				{
					Flush(gd, fx, curTex, curBlend, curSamp, curEdge, n, ref st);
					n = 0;
				}
				curTex = tex; curBlend = blend; curSamp = samp; curEdge = edge;
				if (Quad(p, _pv, n)) { n += 6; st.Particles++; }
			}
			if (n > 0) Flush(gd, fx, curTex, curBlend, curSamp, curEdge, n, ref st);
			return st;
		}

		private static void Flush(GraphicsDevice gd, Effect fx, Texture2D tex, BlendState blend, SamplerState samp, bool edge, int n, ref Stats st)
		{
			gd.BlendState = blend;
			gd.DepthStencilState = edge ? DepthStencilState.Default : DepthStencilState.DepthRead;
			fx.Parameters["Tex0"].SetValue(tex);
			fx.CurrentTechnique.Passes[0].Apply();
			gd.SamplerStates[0] = samp;
			gd.DrawUserPrimitives(PrimitiveType.TriangleList, _pv, 0, n / 3);
			st.ParticleDraws++;
		}

		/// <summary>The six vertices (two triangles) of one particle at _pv[o..o+5]; false if it degenerates.</summary>
		private static bool Quad(in MtbParticle p, FxParticleVertex[] v, int o)
		{
			bool appsrt = (p.Flags & NativeEffects.PAppSrt) != 0;
			float sx = p.Size * p.ScaleX, sy = p.Size * p.ScaleY;
			if ((p.Flags & NativeEffects.PPoint) != 0) sx = sy = p.Size * 0.5f * PointUnitsPerPixel;
			if (!float.IsFinite(sx) || !float.IsFinite(sy) || !float.IsFinite(p.PosX) || !float.IsFinite(p.PosY)) return false;

			// The angle, in each display path's own convention (psDispSub turns clockwise, psDispSubAppSRT counter-clockwise).
			float angle;
			if ((p.Kind & (Trail | DirVec)) != 0)
			{
				float dx = p.PosX - p.PrevX, dy = p.PosY - p.PrevY;
				if (appsrt) angle = Math.Abs(dy) < FltMin ? (-dx >= 0f ? 1.5707964f : -1.5707964f) : MathF.Atan2(-dx, dy);
				else angle = Math.Abs(dy) < FltMin ? (dx >= 0f ? 1.5707964f : -1.5707964f) : MathF.Atan2(dx, dy);
				if ((p.Kind & DirVec) != 0) angle += p.Rotate;
			}
			else angle = p.Rotate;
			float ccw = Math.Abs(angle) > 0.01f ? (appsrt ? angle : -angle) : 0f;
			float c = MathF.Cos(ccw), s = MathF.Sin(ccw);
			var P = new Vector2(c * sx - s * sy, s * sx + c * sy);       // (sx, sy) turned
			var Q = new Vector2(c * sx + s * sy, s * sx - c * sy);       // (sx, -sy) turned

			var cur = new Vector3(p.PosX, p.PosY, p.PosZ);
			bool trail = (p.Kind & Trail) != 0;
			var tail = trail ? new Vector3(p.PrevX, p.PrevY, p.PrevZ) : cur;
			Vector3 v0 = tail - new Vector3(P, 0), v1 = cur - new Vector3(Q, 0), v2 = cur + new Vector3(P, 0), v3 = tail + new Vector3(Q, 0);

			// Colours (psdisptev.c psSetupTev by kind & 0x80100480; the lit channel taken as full light, APPROXIMATE).
			Vector4 prim = Rgba(p.Prim), env = Rgba(p.Env), mat = Rgba(p.Mat);
			bool tex = (p.Kind & DispTexture) != 0, pe = (p.Kind & PrimEnv) != 0, lit = (p.Kind & DispLighting) != 0;
			Vector4 A = prim, B = Vector4.Zero, M = Vector4.One;
			if (!lit)
			{
				if (tex && pe) B = env;
			}
			else if (tex && pe) { B = env; M = new Vector4(mat.X, mat.Y, mat.Z, mat.W); }
			else if (tex) { A = Vector4.One; M = new Vector4(mat.X * prim.X, mat.Y * prim.Y, mat.Z * prim.Z, mat.W * prim.W); }
			else M = new Vector4(mat.X, mat.Y, mat.Z, mat.W);
			// Trail: the tail's alpha x pp->trail (getClrTrail on the vertex colour / RASA).
			Vector4 Mtail = trail ? new Vector4(M.X, M.Y, M.Z, M.W * Math.Clamp(p.Trail, 0f, 1f)) : M;

			uint mode = p.Acmp & 0xFF;
			var cmp = new Vector4((p.Acmp >> 8) & 0xFF, (p.Acmp >> 16) & 0xFF, ((mode >> 3) & 7) + 8 * (mode & 7), (mode >> 6) & 3);

			int bi = (int)((p.Kind >> 16) & 0xC);
			float ss = (p.Kind & MirrorS) != 0 ? 2f : 1f, ts = (p.Kind & MirrorT) != 0 ? 2f : 1f, to = (p.Kind & MirrorT) != 0 ? 1f : 0f;
			Vector2 Uv(int k) => new(CornerUv[(bi + k) * 2] * ss, CornerUv[(bi + k) * 2 + 1] * ts + to);
			Color a = Col(A), b = Col(B);
			FxParticleVertex V(Vector3 pos, int k, Vector4 m) => new() { Position = pos, A = a, B = b, Uv = Uv(k), M = m, Cmp = cmp };
			FxParticleVertex q0 = V(v0, 0, Mtail), q1 = V(v1, 1, M), q2 = V(v2, 2, M), q3 = V(v3, 3, Mtail);
			v[o] = q0; v[o + 1] = q1; v[o + 2] = q2;
			v[o + 3] = q0; v[o + 4] = q2; v[o + 5] = q3;
			return true;
		}

		// ---------------------------------------------------------------- effect models

		private static int H(byte[] b, int off) => BitConverter.ToInt32(b, off);

		/// <summary>The model file of an effect, if its snapshot is a usable effect pose whose tree matches the file.</summary>
		private static bool ModelReady(EffectsFrame f, EffectsAssets a, FxModelInstance mi, out FxModel model)
		{
			model = null;
			MtbEffect e = mi.Effect;
			// A hidden root does not hide the model: HSD_JObjDispAll walks the children anyway and only HSD_JObjDispDObj tests
			// JOBJ_HIDDEN, per joint (the pose's MTB_PD_VISIBLE already carries it for each DObj).
			if (e.Bank < 0 || e.Model < 0 || mi.PoseLength < 80) return false;
			if (!f.BankStems.TryGetValue(e.Bank, out string stem)) return false;
			model = a.Bank(stem)?.Model(e.Model);
			if (model == null) return false;
			int nj = H(mi.Pose, 36), nd = H(mi.Pose, 40);
			if (nj != model.JointCount || nd != model.Meshes.Length)
			{
				a.Warn($"tree{stem}{e.Model}", $"effect {stem} m{e.Model}: the engine's tree has {nj} joints / {nd} DObjs, the file {model.JointCount} / {model.Meshes.Length}: not drawn");
				return false;
			}
			return true;
		}

		/// <summary>Root joint world z (the layer of an effect model).</summary>
		private static float RootZ(FxModelInstance mi) => mi.PoseLength >= 80 + 64 ? BitConverter.ToSingle(mi.Pose, H(mi.Pose, 8) + 44) : 0f;

		/// <summary>CPU skinning of every mesh: v = sum w * (W[j] * IBM[j]) * v_bind (the MTBM rule); box grows if asked.</summary>
		private static void SkinAll(FxModelInstance mi, FxModel model, ref Vector4 box, bool boundsOnly)
		{
			int hs = H(mi.Pose, 8), nj = model.JointCount;
			if (_s.Length < nj * 12) _s = new float[nj * 12];
			bool liveRz = mi.DrawLength > 0 && DrawState.Valid(mi.Draw, mi.DrawLength, nj, model.Meshes.Length);
			for (int e = 0; e < nj; e++)
			{
				int o = hs + e * 64;
				float[] I = model.Ibm[e];
				float[] W = _bbW;
				for (int k = 0; k < 12; k++) W[k] = BitConverter.ToSingle(mi.Pose, o + k * 4);
				// HSD billboards (displayfunc.c HSD_JObjMakePositionMtx), applied at display time, which the DLL never runs
				// (agent:renderer-2: the same rule as the articles; 47 effect models have billboard joints, all rigid).
				if (model.AnyBillboard && (model.JointFlags[e] & HsdMaterial.JobjBillboardField) != 0)
				{
					int pe = H(mi.Pose, o + 56);
					float[] par = null;
					if (pe >= 0 && pe < nj) { int po = hs + pe * 64; for (int k = 0; k < 12; k++) _bbP[k] = BitConverter.ToSingle(mi.Pose, po + k * 4); par = _bbP; }
					if (HsdMaterial.Billboard(W, 0, par, 0, model.JointFlags[e], liveRz ? DrawState.RotZ(mi.Draw, e) : float.NaN, _bbD)) W = _bbD;
				}
				for (int r = 0; r < 3; r++)
				{
					float w0 = W[r * 4], w1 = W[r * 4 + 1], w2 = W[r * 4 + 2], w3 = W[r * 4 + 3];
					for (int c = 0; c < 4; c++)
						_s[e * 12 + r * 4 + c] = w0 * I[c] + w1 * I[4 + c] + w2 * I[8 + c] + (c == 3 ? w3 : 0f);
				}
			}
			int dob = hs + nj * 64;
			for (int d = 0; d < model.Meshes.Length; d++)
			{
				if ((BitConverter.ToUInt32(mi.Pose, dob + d * 16 + 12) & MeleeCore.PdVisible) == 0) continue;
				FxMesh me = model.Meshes[d];
				for (int v = 0; v < me.VertexCount; v++)
				{
					float x = me.Pos[v * 3], y = me.Pos[v * 3 + 1], z = me.Pos[v * 3 + 2], rx = 0, ry = 0, rz = 0;
					for (int k = 0; k < 8; k++)
					{
						float w = me.Weights[v * 8 + k];
						if (w == 0f) continue;
						int j = me.Joints[v * 8 + k];
						if (j >= nj) continue;
						int b = j * 12;
						rx += w * (_s[b] * x + _s[b + 1] * y + _s[b + 2] * z + _s[b + 3]);
						ry += w * (_s[b + 4] * x + _s[b + 5] * y + _s[b + 6] * z + _s[b + 7]);
						rz += w * (_s[b + 8] * x + _s[b + 9] * y + _s[b + 10] * z + _s[b + 11]);
					}
					if (boundsOnly) Grow(ref box, rx, ry, 0f);
					else me.Skinned[v].Position = new Vector3(rx, ry, rz);
				}
			}
		}

		// HSD (mobj.h, tobj.h) flags.
		private const uint RenderVertex = 1u << 1, RenderXlu = 1u << 30, RenderNoZUpdate = 1u << 29;
		private const uint LightmapColour = (1u << 4) | (1u << 6) | (1u << 7);   // DIFFUSE, AMBIENT, EXT

		private static void DrawModel(GraphicsDevice gd, Effect fx, EffectsFrame f, EffectsAssets a, FxModelInstance mi, FxModel model, ref Stats st)
		{
			int hs = H(mi.Pose, 8), nj = model.JointCount, dob = hs + nj * 64;
			f.BankStems.TryGetValue(mi.Effect.Bank, out string stem);
			FxBankAssets bank = a.Bank(stem);
			// Opaque DObjs first, translucent (RENDER_XLU) ones after, as HSD's OPA / XLU passes.
			for (int pass = 0; pass < 2; pass++)
			for (int d = 0; d < model.Meshes.Length && d < mi.MaterialCount; d++)
			{
				if ((BitConverter.ToUInt32(mi.Pose, dob + d * 16 + 12) & MeleeCore.PdVisible) == 0) continue;
				ref MtbFxMaterial m = ref mi.Materials[d];
				bool xlu = (m.RenderMode & RenderXlu) != 0;
				if (xlu != (pass == 1)) continue;
				if (!Material(fx, gd, bank, in m, ref st)) continue;
				gd.DepthStencilState = xlu && (m.RenderMode & RenderNoZUpdate) != 0 ? DepthStencilState.DepthRead : DepthStencilState.Default;
				gd.BlendState = PeBlend(in m, model.Meshes[d]);
				fx.CurrentTechnique.Passes[0].Apply();
				// Sampler states after Apply (FNA applies them at the draw).
				gd.SamplerStates[0] = TexSampler(in m.Tex0);
				gd.SamplerStates[1] = TexSampler(in m.Tex1);
				FxMesh me = model.Meshes[d];
				if (me.Indices16 != null)
					gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, me.Skinned, 0, me.VertexCount, me.Indices16, 0, me.TriangleCount);
				else
					gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, me.Skinned, 0, me.VertexCount, me.Indices32, 0, me.TriangleCount);
				st.Meshes++;
			}
		}

		private static readonly System.Collections.Generic.Dictionary<int, BlendState> PeBlends = new();

		/// <summary>HSD_PEDesc blend (agent:renderer-2: every GX_BL factor, as the articles' ModelPainter.PeBlend): the DLL's live
		/// PE, else the file's. GX_BM_BLEND SRCALPHA / ONE adds, SRCALPHA / INVSRCALPHA is "over"; any other pair keeps the
		/// RT's coverage. Without a PE (or not GX_BM_BLEND): "over".</summary>
		private static BlendState PeBlend(in MtbFxMaterial m, FxMesh file)
		{
			int type, src, dst;
			if ((m.Flags & NativeEffects.MPe) != 0) { type = (int)(m.Pe1 & 0xFF); src = (int)((m.Pe1 >> 8) & 0xFF); dst = (int)((m.Pe1 >> 16) & 0xFF); }
			else if (file != null && file.PeType >= 0) { type = file.PeType; src = file.PeSrc; dst = file.PeDst; }
			else return BlendOver;
			if (type != 1) return BlendOver;
			if (src == 4 && dst == 1) return BlendAdd;
			if (src == 4 && dst == 5) return BlendOver;
			int key = (src & 7) * 8 + (dst & 7);
			if (!PeBlends.TryGetValue(key, out BlendState b))
			{
				Blend[] sf = { Blend.Zero, Blend.One, Blend.DestinationColor, Blend.InverseDestinationColor, Blend.SourceAlpha, Blend.InverseSourceAlpha, Blend.DestinationAlpha, Blend.InverseDestinationAlpha };
				Blend[] df = { Blend.Zero, Blend.One, Blend.SourceColor, Blend.InverseSourceColor, Blend.SourceAlpha, Blend.InverseSourceAlpha, Blend.DestinationAlpha, Blend.InverseDestinationAlpha };
				b = new BlendState { ColorSourceBlend = sf[src & 7], ColorDestinationBlend = df[dst & 7], AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One };
				PeBlends[key] = b;
			}
			return b;
		}

		private static SamplerState TexSampler(in MtbFxTex t)
			=> Sampler((int)(t.Sampling & 0xFF), (int)((t.Sampling >> 8) & 0xFF), ((t.Sampling >> 16) & 0xFF) == 0);

		/// <summary>The shader constants of one DObj's material (mobj.c MObjMakeTExp + tobj.c TObjMakeTExp). False: skip it.</summary>
		private static bool Material(Effect fx, GraphicsDevice gd, FxBankAssets bank, in MtbFxMaterial m, ref Stats st)
		{
			Vector4 dif = Rgba(m.Diffuse);
			fx.Parameters["Base"].SetValue(new Vector4(dif.X, dif.Y, dif.Z, Math.Clamp(m.Alpha, 0f, 1f)));
			bool vtx = (m.RenderMode & RenderVertex) != 0;
			fx.Parameters["UseVertex"].SetValue(vtx ? 1f : 0f);
			fx.Parameters["UseVertexA"].SetValue(vtx && ((m.RenderMode >> 13) & 3) != 1 ? 1f : 0f);
			int used = 0;
			for (int k = 0; k < (int)Math.Min(m.NTex, 2u); k++)
			{
				MtbFxTex t = k == 0 ? m.Tex0 : m.Tex1;
				if ((t.TobjFlags & LightmapColour) == 0 || (t.TobjFlags & 0xF) != 0) continue;   // colour stages, UV coord only
				if ((t.Flags & NativeEffects.TImage) == 0 || bank == null) { st.MissingTextures++; return false; }
				Texture2D tex = bank.Image(t.ImageHash);
				if (tex == null) { st.MissingTextures++; return false; }
				SetStage(fx, used, in t, tex);
				used++;
			}
			for (int k = used; k < 2; k++) fx.Parameters[k == 0 ? "Tex0On" : "Tex1On"].SetValue(0f);
			return true;
		}

		private static void SetStage(Effect fx, int k, in MtbFxTex t, Texture2D tex)
		{
			string p = k == 0 ? "0" : "1";
			float b = t.Blending;
			Vector4 cw = Vector4.Zero; float cw4 = 0f;
			switch ((t.TobjFlags >> 16) & 0xF)
			{
				case 1: cw = new Vector4(1, 0, -1, 0); cw4 = 1; break;      // ALPHA_MASK: lerp(prev, tex, tex.a)
				case 2: cw = new Vector4(1, -1, 0, 1); break;               // RGB_MASK (approximate: lerp(prev, 1, tex))
				case 3: cw = new Vector4(1 - b, 0, 0, b); break;            // BLEND: lerp(prev, tex, blending)
				case 4: cw = new Vector4(0, 1, 0, 0); break;                // MODULATE: prev x tex
				case 5: cw = new Vector4(0, 0, 0, 1); break;                // REPLACE: tex
				case 7: cw = new Vector4(1, 0, 0, 1); break;                // ADD
				case 8: cw = new Vector4(1, 0, 0, -1); break;               // SUB
				default: cw = new Vector4(1, 0, 0, 0); break;               // NONE / PASS
			}
			Vector4 aw;
			switch ((t.TobjFlags >> 20) & 0xF)
			{
				case 1: aw = new Vector4(1, -1, 0, 1); break;               // ALPHA_MASK
				case 2: aw = new Vector4(1 - b, 0, b, 0); break;            // BLEND
				case 3: aw = new Vector4(0, 1, 0, 0); break;                // MODULATE
				case 4: aw = new Vector4(0, 0, 1, 0); break;                // REPLACE
				case 6: aw = new Vector4(1, 0, 1, 0); break;                // ADD
				case 7: aw = new Vector4(1, 0, -1, 0); break;               // SUB
				default: aw = new Vector4(1, 0, 0, 0); break;               // NONE / PASS
			}
			// tobj.c MakeTextureMtx: uv' = S * R * T * (u, v, 1): S = repeat / scale, R = rotation by -rz, T = -(translate)
			// (t also minus 1 / (repeat_t / scale_t) with mirror wrap in T).
			float reps = t.RepeatSrc & 0xFF, rept = (t.RepeatSrc >> 8) & 0xFF;
			float su = Math.Abs(t.SX) < 1.1920929e-7f ? 0f : reps / t.SX, sv = Math.Abs(t.SY) < 1.1920929e-7f ? 0f : rept / t.SY;
			float tx = t.TX, ty = t.TY + (((t.Sampling >> 8) & 0xFF) == 2 && sv != 0f ? 1f / sv : 0f);
			float rz = -t.RZ, c = MathF.Cos(rz), s = MathF.Sin(rz);
			var r0 = new Vector4(su * c, -su * s, su * (-c * tx + s * ty), 0);
			var r1 = new Vector4(sv * s, sv * c, sv * (-s * tx - c * ty), 0);
			fx.Parameters["C" + p + "w"].SetValue(cw);
			fx.Parameters["C" + p + "w4"].SetValue(cw4);
			fx.Parameters["A" + p + "w"].SetValue(aw);
			fx.Parameters["T" + p + "r0"].SetValue(r0);
			fx.Parameters["T" + p + "r1"].SetValue(r1);
			fx.Parameters["Tex" + p + "On"].SetValue(1f);
			fx.Parameters["Tex" + p + "Src"].SetValue(((t.RepeatSrc >> 16) & 0xFF) == 5 ? 1f : 0f);
			fx.Parameters["Tex" + p].SetValue(tex);
			SetTObjTev(fx, p, in t);
		}

		/// <summary>The texture's own TEV stage (tobj.c MakeColorGenTExp) as the shader's TObjTev constants.</summary>
		private static void SetTObjTev(Effect fx, string p, in MtbFxTex t)
		{
			bool onC = (t.TevActive & (1u << 30)) != 0, onA = (t.TevActive & 0x80000000u) != 0;
			fx.Parameters["Tev" + p + "C"].SetValue(onC ? 1f : 0f);
			fx.Parameters["Tev" + p + "A"].SetValue(onA ? 1f : 0f);
			if (!onC && !onA) return;
			Vector4 k = Rgba(t.Konst), r0 = Rgba(t.Tev0), r1 = Rgba(t.Tev1);
			var cT = Vector4.Zero; var cA = Vector4.Zero; var ck = new Vector4[4];
			for (int i = 0; i < 4; i++)
			{
				uint code = (t.TevCin >> (8 * i)) & 0xFF;
				Vector3 c = Vector3.Zero;
				switch (code)
				{
					case 8: SetW(ref cT, i, 1f); break;                     // GX_CC_TEXC
					case 9: SetW(ref cA, i, 1f); break;                     // GX_CC_TEXA
					case 12: c = Vector3.One; break;                         // GX_CC_ONE
					case 13: c = new Vector3(0.5f); break;                   // GX_CC_HALF
					case 0x80: c = new Vector3(k.X, k.Y, k.Z); break;        // TOBJ_TEV_CC_KONST_RGB
					case 0x81: c = new Vector3(k.X); break;                  // KONST_RRR
					case 0x82: c = new Vector3(k.Y); break;                  // KONST_GGG
					case 0x83: c = new Vector3(k.Z); break;                  // KONST_BBB
					case 0x84: c = new Vector3(k.W); break;                  // KONST_AAA
					case 0x85: c = new Vector3(r0.X, r0.Y, r0.Z); break;     // TEX0_RGB (the tev0 register)
					case 0x86: c = new Vector3(r0.W); break;                 // TEX0_AAA
					case 0x87: c = new Vector3(r1.X, r1.Y, r1.Z); break;     // TEX1_RGB
					case 0x88: c = new Vector3(r1.W); break;                 // TEX1_AAA
				}
				ck[i] = new Vector4(c, 0f);
			}
			var aT = Vector4.Zero; var aK = Vector4.Zero;
			for (int i = 0; i < 4; i++)
			{
				uint code = (t.TevAin >> (8 * i)) & 0xFF;
				float c = 0f;
				switch (code)
				{
					case 4: SetW(ref aT, i, 1f); break;                     // GX_CA_TEXA
					case 0x40: c = k.X; break;                              // TOBJ_TEV_CA_KONST_R
					case 0x41: c = k.Y; break;
					case 0x42: c = k.Z; break;
					case 0x43: c = k.W; break;                              // KONST_A
					case 0x44: c = r0.W; break;                             // TEX0_A
					case 0x45: c = r1.W; break;                             // TEX1_A
				}
				SetW(ref aK, i, c);
			}
			fx.Parameters["Tc" + p + "T"].SetValue(cT);
			fx.Parameters["Tc" + p + "A"].SetValue(cA);
			fx.Parameters["Tc" + p + "Ka"].SetValue(ck[0]);
			fx.Parameters["Tc" + p + "Kb"].SetValue(ck[1]);
			fx.Parameters["Tc" + p + "Kc"].SetValue(ck[2]);
			fx.Parameters["Tc" + p + "Kd"].SetValue(ck[3]);
			fx.Parameters["Ta" + p + "T"].SetValue(aT);
			fx.Parameters["Ta" + p + "K"].SetValue(aK);
			fx.Parameters["Tc" + p + "Op"].SetValue(TevOp(t.TevOps & 0xFF, (t.TevOps >> 16) & 0xFF, t.TevScale & 0xFF, (t.TevScale >> 16) & 0xFF));
			fx.Parameters["Ta" + p + "Op"].SetValue(TevOp((t.TevOps >> 8) & 0xFF, (t.TevOps >> 24) & 0xFF, (t.TevScale >> 8) & 0xFF, (t.TevScale >> 24) & 0xFF));
		}

		private static void SetW(ref Vector4 v, int i, float x)
		{
			if (i == 0) v.X = x; else if (i == 1) v.Y = x; else if (i == 2) v.Z = x; else v.W = x;
		}

		/// <summary>GXTevOp (0 add, 1 sub; the compare ops are taken as add), GXTevBias, GXTevScale, clamp: (sign, bias, scale, clamp).</summary>
		private static Vector4 TevOp(uint op, uint bias, uint scale, uint clamp)
			=> new(op == 1 ? -1f : 1f, bias == 1 ? 0.5f : bias == 2 ? -0.5f : 0f, scale == 1 ? 2f : scale == 2 ? 4f : scale == 3 ? 0.5f : 1f, clamp != 0 ? 1f : 0f);
	}
}
