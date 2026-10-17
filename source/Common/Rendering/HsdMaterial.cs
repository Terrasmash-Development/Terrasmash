// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// HSD (sysdolphin) display-time rules the DLL never runs, as pure math (no XNA, no Terraria) so an offline harness can
	/// link this exact file (agent:articles-render, docs/ARTICLES_MODELS.md, "Arreglo: bola de carga y rayo de Samus"):
	///  - joint billboards (displayfunc.c HSD_JObjMakePositionMtx: mkBillBoardMtx / mkVBillBoardMtx / mkHBillBoardMtx /
	///    mkRBillBoardMtx). The pose the DLL publishes is jobj->mtx after HSD_JObjSetupMatrix, which has no billboard: HSD
	///    applies it only when it draws the joint's DObjs, in view space. Our view looks down -Z with +Y up and no rotation,
	///    so view space has the world's axes and the rules apply to the world matrix directly;
	///  - the TObj texture matrix (tobj.c MakeTextureMtx): uv' = S * R * T * (u, v, 1), S = repeat / scale,
	///    T = -translate, and T's t also minus scale_t / repeat_t when wrap_t is GX_MIRROR;
	///  - the two-texture chain "BLEND (or REPLACE) colour, then MODULATE colour and alpha" baked into one texture.
	/// Matrices are 3x4 row-major (p' = M * [x y z 1]), as the pose and the .mtbm keep them.
	/// </summary>
	public static class HsdMaterial
	{
		public const uint JobjBillboardField = 0xE00, JobjBillboard = 0x200, JobjVBillboard = 0x400, JobjHBillboard = 0x600,
			JobjRBillboard = 0x800;
		public const int GxMirror = 2;

		/// <summary>The joint's matrix as HSD draws its DObjs: w (3x4 at wo) with the billboard of jflags applied; parent
		/// (3x4 at po, or null for a root) is only read by RBILLBOARD, for the joint's own rotate.z. Returns false (dst
		/// untouched) when jflags has no billboard.</summary>
		public static bool Billboard(float[] w, int wo, float[] parent, int po, uint jflags, float[] dst)
			=> Billboard(w, wo, parent, po, jflags, float.NaN, dst);

		/// <summary>As above; rotZ = the joint's own jobj->rotate.z when the engine published it (MTB v2.21
		/// mtb_read_draw_state, agent:renderer-2): HSD's mkRBillBoardMtx uses exactly that angle. NaN = deduce it from the
		/// matrices (LocalRotateZ), which is ambiguous when the joint also turns in X/Y.</summary>
		public static bool Billboard(float[] w, int wo, float[] parent, int po, uint jflags, float rotZ, float[] dst)
		{
			uint kind = jflags & JobjBillboardField;
			if (kind == 0) return false;
			float c0x = w[wo], c0y = w[wo + 4], c0z = w[wo + 8];
			float c1x = w[wo + 1], c1y = w[wo + 5], c1z = w[wo + 9];
			float c2x = w[wo + 2], c2y = w[wo + 6], c2z = w[wo + 10];
			float sx = Mag(c0x, c0y, c0z), sy = Mag(c1x, c1y, c1z), sz = Mag(c2x, c2y, c2z);
			float ax, ay, az, bx, by, bz, zx, zy, zz;
			switch (kind)
			{
				case JobjBillboard:
				{
					// ax = ay x z; ay = z x ax; az = z (JOBJ_PBILLBOARD's perspective variant has no meaning in an ortho view).
					Cross(c1x, c1y, c1z, 0f, 0f, 1f, out ax, out ay, out az);
					Cross(0f, 0f, 1f, ax, ay, az, out bx, out by, out bz);
					float mx = Mag(ax, ay, az), my = Mag(bx, by, bz);
					float kx = mx > 1e-12f ? sx / mx : 0f, ky = my > 1e-12f ? sy / my : 0f;
					Set(dst, kx * ax, kx * ay, kx * az, ky * bx, ky * by, ky * bz, 0f, 0f, sz, w, wo);
					return true;
				}
				case JobjVBillboard:
				{
					// keeps the Y axis; ax = ay x z; az = ax x ay.
					Cross(c1x, c1y, c1z, 0f, 0f, 1f, out ax, out ay, out az);
					Cross(ax, ay, az, c1x, c1y, c1z, out zx, out zy, out zz);
					float mx = Mag(ax, ay, az), mz = Mag(zx, zy, zz);
					float kx = mx > 1e-12f ? sx / mx : 0f, kz = mz > 1e-12f ? sz / mz : 0f;
					Set(dst, kx * ax, kx * ay, kx * az, c1x, c1y, c1z, kz * zx, kz * zy, kz * zz, w, wo);
					return true;
				}
				case JobjHBillboard:
				{
					// keeps the X axis; az = ax x y; ay = az x ax.
					Cross(c0x, c0y, c0z, 0f, 1f, 0f, out zx, out zy, out zz);
					Cross(zx, zy, zz, c0x, c0y, c0z, out bx, out by, out bz);
					float my = Mag(bx, by, bz), mz = Mag(zx, zy, zz);
					float ky = my > 1e-12f ? sy / my : 0f, kz = mz > 1e-12f ? sz / mz : 0f;
					Set(dst, c0x, c0y, c0z, ky * bx, ky * by, ky * bz, kz * zx, kz * zy, kz * zz, w, wo);
					return true;
				}
				case JobjRBillboard:
				{
					// RotZ(jobj->rotate.z) * Scale(column magnitudes): faces the camera, keeps its own spin about Z.
					float rz = float.IsFinite(rotZ) ? rotZ : LocalRotateZ(w, wo, parent, po);
					float c = MathF.Cos(rz), s = MathF.Sin(rz);
					Set(dst, c * sx, s * sx, 0f, -s * sy, c * sy, 0f, 0f, 0f, sz, w, wo);
					return true;
				}
				default:
					return false;
			}
		}

		/// <summary>The joint's local rotate.z from its world matrix and its parent's: L = inverse(P) * W; HSD's rotation is
		/// Rz * Ry * Rx, so the first column of L is (cz cy, sz cy, -sy) times the X scale.</summary>
		public static float LocalRotateZ(float[] w, int wo, float[] p, int po)
		{
			float l0 = w[wo], l1 = w[wo + 4];
			if (p != null)
			{
				float a = p[po], b = p[po + 1], c = p[po + 2], d = p[po + 4], e = p[po + 5], f = p[po + 6], g = p[po + 8], h = p[po + 9], i = p[po + 10];
				float A = e * i - f * h, B = -(d * i - f * g), C = d * h - e * g;
				float det = a * A + b * B + c * C;
				if (MathF.Abs(det) > 1e-20f)
				{
					// rows 0 and 1 of inverse(P) times W's first column
					float x = w[wo], y = w[wo + 4], z = w[wo + 8];
					float r00 = A / det, r01 = -(b * i - c * h) / det, r02 = (b * f - c * e) / det;
					float r10 = B / det, r11 = (a * i - c * g) / det, r12 = -(a * f - c * d) / det;
					l0 = r00 * x + r01 * y + r02 * z;
					l1 = r10 * x + r11 * y + r12 * z;
				}
			}
			return MathF.Atan2(l1, l0);
		}

		/// <summary>tobj.c MakeTextureMtx without rotation (no converted model has a rotated TObj): the GX texture
		/// coordinate of a raw UV. us/vs = repeat / scale (0 when the scale is 0), tx/ty = translate.</summary>
		public static void TexCoord(float u, float v, float us, float vs, float tx, float ty, int wrapT, out float s, out float t)
		{
			float ty2 = ty + (wrapT == GxMirror && vs != 0f ? 1f / vs : 0f);
			s = us * (u - tx);
			t = vs * (v - ty2);
		}

		/// <summary>tobj.c MakeTextureMtx WITH the rotation (agent:renderer-2: a TObj animated by MatAnim may turn):
		/// uv' = S * R(-rz) * T * (u, v): s = us * (c (u - tx) - s (v - ty)), t = vs * (s (u - tx) + c (v - ty)) with
		/// c = cos(-rz), s = sin(-rz) (EffectsPainter.SetStage's matrix). rz = 0 is TexCoord exactly.</summary>
		public static void TexCoord(float u, float v, float us, float vs, float tx, float ty, float rz, int wrapT, out float s, out float t)
		{
			if (rz == 0f) { TexCoord(u, v, us, vs, tx, ty, wrapT, out s, out t); return; }
			float ty2 = ty + (wrapT == GxMirror && vs != 0f ? 1f / vs : 0f);
			float c = MathF.Cos(-rz), n = MathF.Sin(-rz), du = u - tx, dv = v - ty2;
			s = us * (c * du - n * dv);
			t = vs * (n * du + c * dv);
		}

		/// <summary>tobj.c MakeTextureMtx's S: repeat / scale, 0 when |scale| &lt; FLT_EPSILON (HSD), as the DLL's MatAnim leaves it.</summary>
		public static float RepeatOverScale(int repeat, float scale) => MathF.Abs(scale) < 1.00000001335e-10f ? 0f : repeat / scale;

		/// <summary>HSD's TEV stage of one TObj (tobj.c TObjMakeTExp) as the weights of out = prev * (w0 + w1 * tex + w2 * texA)
		/// + tex * (w3 + w4 * texA) for the colour (w4=-1 selects prev*(1-tex)+tex*tex), and prev * (a0 + a1 * texA) + texA * (a2 + a3 * texA) for the alpha (the
		/// effects shader's and ModelTev's Stage); colormap / alphamap = TOBJ COLORMAP / ALPHAMAP, b = tobj->blending.</summary>
		public static void TevWeights(int colormap, int alphamap, float b, float[] cw5, float[] aw4)
		{
			switch (colormap)
			{
				case 1: Set5(cw5, 1, 0, -1, 0, 1); break;          // ALPHA_MASK: lerp(prev, tex, tex.a)
				case 2: Set5(cw5, 1, -1, 0, 0, -1); break;         // RGB_MASK: cw4=-1 selects tex squared in ModelTev
				case 3: Set5(cw5, 1 - b, 0, 0, b, 0); break;       // BLEND: lerp(prev, tex, blending)
				case 4: Set5(cw5, 0, 1, 0, 0, 0); break;           // MODULATE: prev x tex
				case 5: Set5(cw5, 0, 0, 0, 1, 0); break;           // REPLACE: tex
				case 7: Set5(cw5, 1, 0, 0, 1, 0); break;           // ADD
				case 8: Set5(cw5, 1, 0, 0, -1, 0); break;          // SUB
				default: Set5(cw5, 1, 0, 0, 0, 0); break;          // NONE / PASS
			}
			switch (alphamap)
			{
				case 1: Set4(aw4, 1, -1, 0, 1); break;             // ALPHA_MASK
				case 2: Set4(aw4, 1 - b, 0, b, 0); break;          // BLEND
				case 3: Set4(aw4, 0, 1, 0, 0); break;              // MODULATE
				case 4: Set4(aw4, 0, 0, 1, 0); break;              // REPLACE
				case 6: Set4(aw4, 1, 0, 1, 0); break;              // ADD
				case 7: Set4(aw4, 1, 0, -1, 0); break;             // SUB
				default: Set4(aw4, 1, 0, 0, 0); break;             // NONE / PASS
			}
		}

		private static void Set5(float[] a, float x, float y, float z, float w, float v) { a[0] = x; a[1] = y; a[2] = z; a[3] = w; a[4] = v; }
		private static void Set4(float[] a, float x, float y, float z, float w) { a[0] = x; a[1] = y; a[2] = z; a[3] = w; }

		/// <summary>Bakes "colour from base (BLEND 1.0 / REPLACE), then x layer colour; alpha from base (or 1), then x layer
		/// alpha" into dst, texel by texel: what GX's TEV gives when both stages sample the same coordinates. RGBA8,
		/// non-premultiplied, same size.</summary>
		public static void BakeModulate(byte[] baseRgba, byte[] layerRgba, bool baseAlpha, bool layerColor, bool layerAlpha, byte[] dst)
		{
			for (int k = 0; k < dst.Length; k += 4)
			{
				for (int c = 0; c < 3; c++)
					dst[k + c] = layerColor ? (byte)((baseRgba[k + c] * layerRgba[k + c] + 127) / 255) : baseRgba[k + c];
				int a = baseAlpha ? baseRgba[k + 3] : 255;
				dst[k + 3] = layerAlpha ? (byte)((a * layerRgba[k + 3] + 127) / 255) : (byte)a;
			}
		}

		/// <summary>agent:n11-attack-colors: the colour half of a TObj's own TEV stage (tobj.c MakeColorGenTExp, HSD_TObjTev with
		/// TOBJ_TEVREG_ACTIVE_COLOR_TEV) baked texel by texel, as EffectsPainter.SetTObjTev / MeleeEffects.fx TObjTev compute it:
		/// rgb = (d +- lerp(a, b, c) + bias) * scale, clamped; each input is the texel's colour (GX_CC_TEXC) or alpha (TEXA), the
		/// konst / tev0 / tev1 register or 1, 1/2, 0. This is how Melee tints its I4 / IA4 / I8 / IA8 (grey) article textures
		/// (Ness's PK Fire / Thunder / Flash, Pikachu's thunder: lerp(tev0, konst, texc)). The alpha stays the texel's (the
		/// ALPHA_TEV half is not baked). Registers packed r | g &lt;&lt; 8 | b &lt;&lt; 16 | a &lt;&lt; 24, inputs / ops / scale as
		/// MtbFxTex packs them. False (dst untouched) for a compare op (GX_TEV_COMP_*: none in the game's files).
		/// rgba / dst: RGBA8, non-premultiplied, same size.</summary>
		public static bool BakeTObjTevColor(byte[] rgba, uint cin, uint ops, uint scale, uint konst, uint tev0, uint tev1, byte[] dst)
		{
			uint op = ops & 0xFF, bias = (ops >> 16) & 0xFF, sc = scale & 0xFF;
			if (op > 1) return false;
			float sign = op == 1 ? -1f : 1f, b0 = bias == 1 ? 0.5f : bias == 2 ? -0.5f : 0f, s0 = sc == 1 ? 2f : sc == 2 ? 4f : sc == 3 ? 0.5f : 1f;
			// per input: 0 constant (k[i]), 1 texel colour, 2 texel alpha
			Span<int> kind = stackalloc int[4];
			Span<float> k = stackalloc float[12];
			for (int i = 0; i < 4; i++)
			{
				uint code = (cin >> (8 * i)) & 0xFF;
				kind[i] = code == 8 ? 1 : code == 9 ? 2 : 0;
				uint reg = code == 0x80 || code == 0x81 || code == 0x82 || code == 0x83 || code == 0x84 ? konst
					: code == 0x85 || code == 0x86 ? tev0 : code == 0x87 || code == 0x88 ? tev1 : 0u;
				for (int ch = 0; ch < 3; ch++)
				{
					float v = code switch
					{
						12 => 1f,                                                      // GX_CC_ONE
						13 => 0.5f,                                                    // GX_CC_HALF
						0x80 or 0x85 or 0x87 => ((reg >> (8 * ch)) & 0xFF) / 255f,     // KONST_RGB, TEX0_RGB, TEX1_RGB (the registers)
						0x81 => (reg & 0xFF) / 255f,                                   // KONST_RRR
						0x82 => ((reg >> 8) & 0xFF) / 255f,                            // KONST_GGG
						0x83 => ((reg >> 16) & 0xFF) / 255f,                           // KONST_BBB
						0x84 or 0x86 or 0x88 => (reg >> 24) / 255f,                    // KONST_AAA, TEX0_AAA, TEX1_AAA
						_ => 0f,                                                       // GX_CC_ZERO (and any other code, as the shader)
					};
					k[i * 3 + ch] = v;
				}
			}
			for (int p = 0; p < dst.Length; p += 4)
			{
				float ta = rgba[p + 3] / 255f;
				for (int ch = 0; ch < 3; ch++)
				{
					float tc = rgba[p + ch] / 255f;
					float a = kind[0] == 1 ? tc : kind[0] == 2 ? ta : k[ch];
					float b = kind[1] == 1 ? tc : kind[1] == 2 ? ta : k[3 + ch];
					float c = kind[2] == 1 ? tc : kind[2] == 2 ? ta : k[6 + ch];
					float d = kind[3] == 1 ? tc : kind[3] == 2 ? ta : k[9 + ch];
					// clamped with or without the TEV's clamp bit: an RGBA8 texel holds 0..1 (every game TEV found clamps)
					float r = Math.Clamp((d + sign * (a + (b - a) * c) + b0) * s0, 0f, 1f);
					dst[p + ch] = (byte)(r * 255f + 0.5f);
				}
				dst[p + 3] = rgba[p + 3];
			}
			return true;
		}

		private static float Mag(float x, float y, float z) => MathF.Sqrt(x * x + y * y + z * z);

		private static void Cross(float ax, float ay, float az, float bx, float by, float bz, out float cx, out float cy, out float cz)
		{
			cx = ay * bz - az * by;
			cy = az * bx - ax * bz;
			cz = ax * by - ay * bx;
		}

		/// <summary>dst = [c0 c1 c2 | w's translation], 3x4 row-major.</summary>
		private static void Set(float[] dst, float x0, float y0, float z0, float x1, float y1, float z1, float x2, float y2, float z2, float[] w, int wo)
		{
			dst[0] = x0; dst[1] = x1; dst[2] = x2; dst[3] = w[wo + 3];
			dst[4] = y0; dst[5] = y1; dst[6] = y2; dst[7] = w[wo + 7];
			dst[8] = z0; dst[9] = z1; dst[10] = z2; dst[11] = w[wo + 11];
		}
	}
}
