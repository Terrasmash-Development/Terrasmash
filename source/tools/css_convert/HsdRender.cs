// SPDX-License-Identifier: GPL-3.0-or-later
// HsdRender -- agent:w1-css. A small software renderer for HSD scenes (the menus of the user's own Melee disc):
// joints with their animation at a frame, rigid display-list meshes, materials with their material/texture animation,
// HSD's texture stages (the colour/alpha map operations of sysdolphin tobj.c, including the per-texture TEV block with
// its konst / tev0 / tev1 registers), alpha blending, a depth buffer, linear fog, and the perspective camera of the
// menu. Enough for the flat, unlit-or-simply-lit 2D-in-3D of a character select screen; it is not a GX emulator.
using System;
using System.Collections.Generic;
using System.Linq;
using HSDRaw;
using HSDRaw.Common;
using HSDRaw.Common.Animation;
using HSDRaw.GX;
using HSDRaw.Tools;

namespace CssConvert
{
	/// <summary>An RGBA float image (premultiplied) with a depth buffer.</summary>
	sealed class Img
	{
		public readonly int W, H;
		public readonly float[] Px;
		public readonly float[] Depth;

		public Img(int w, int h)
		{
			W = w;
			H = h;
			Px = new float[w * h * 4];
			Depth = new float[w * h];
		}

		public void Clear(float r, float g, float b, float a)
		{
			for (int i = 0; i < W * H; i++)
			{
				Px[i * 4] = r * a;
				Px[i * 4 + 1] = g * a;
				Px[i * 4 + 2] = b * a;
				Px[i * 4 + 3] = a;
				Depth[i] = 0f;
			}
		}

		/// <summary>8-bit straight RGBA.</summary>
		public byte[] ToRgba8()
		{
			var o = new byte[W * H * 4];
			for (int i = 0; i < W * H; i++)
			{
				float a = Px[i * 4 + 3];
				float k = a > 1e-6f ? 1f / a : 0f;
				o[i * 4] = B8(Px[i * 4] * k);
				o[i * 4 + 1] = B8(Px[i * 4 + 1] * k);
				o[i * 4 + 2] = B8(Px[i * 4 + 2] * k);
				o[i * 4 + 3] = B8(a);
			}
			return o;
		}

		static byte B8(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

		/// <summary>The bounding box of pixels with alpha above a threshold, or null.</summary>
		public (int X, int Y, int W, int H)? OpaqueBounds(float threshold = 0.004f)
		{
			int x0 = W, y0 = H, x1 = -1, y1 = -1;
			for (int y = 0; y < H; y++)
				for (int x = 0; x < W; x++)
					if (Px[(y * W + x) * 4 + 3] > threshold)
					{
						if (x < x0) x0 = x;
						if (y < y0) y0 = y;
						if (x > x1) x1 = x;
						if (y > y1) y1 = y;
					}
			return x1 < 0 ? null : (x0, y0, x1 - x0 + 1, y1 - y0 + 1);
		}
	}

	/// <summary>
	/// The menu camera mapped onto an image: a box of CSS units at z = 0 (+Y up) fills the image; a point at depth z is
	/// scaled by D / (D - z) around the camera axis (perspective, eye at z = D looking down -Z).
	/// The caller passes D from the file's own camera. There is no backup distance.
	/// </summary>
	sealed class Cam
	{
		public float D;
		public float L, R, T, B;
		public int W, Hh;

		public Cam(float l, float r, float t, float b, int w, int h, float d)
		{
			L = l; R = r; T = t; B = b; W = w; Hh = h; D = d;
		}

		/// <summary>(pixel x, pixel y, k = D/(D-z)); k &lt;= 0 means behind the eye.</summary>
		public (float X, float Y, float K) Project(float x, float y, float z)
		{
			float dz = D - z;
			float k = dz > 1e-3f ? D / dz : -1f;
			return ((x * k - L) / (R - L) * W, (T - y * k) / (T - B) * Hh, k);
		}
	}

	/// <summary>A 4x3 affine matrix (rows), p' = M * [x y z 1].</summary>
	struct M43
	{
		public float A, B, C, D, E, F, G, H, I, J, K, L;

		public static M43 Identity => new() { A = 1, F = 1, K = 1 };

		/// <summary>HSD's joint matrix: translate * rotate(Z*Y*X) * scale.</summary>
		public static M43 Srt(float sx, float sy, float sz, float rx, float ry, float rz, float tx, float ty, float tz)
		{
			float sX = MathF.Sin(rx), cX = MathF.Cos(rx), sY = MathF.Sin(ry), cY = MathF.Cos(ry), sZ = MathF.Sin(rz), cZ = MathF.Cos(rz);
			return new M43
			{
				A = sx * (cY * cZ), E = sx * (cY * sZ), I = sx * (-sY),
				B = sy * (sX * sY * cZ - cX * sZ), F = sy * (sX * sY * sZ + cX * cZ), J = sy * (sX * cY),
				C = sz * (cX * sY * cZ + sX * sZ), G = sz * (cX * sY * sZ - sX * cZ), K = sz * (cX * cY),
				D = tx, H = ty, L = tz,
			};
		}

		public static M43 operator *(M43 x, M43 y) => new()
		{
			A = x.A * y.A + x.B * y.E + x.C * y.I, B = x.A * y.B + x.B * y.F + x.C * y.J, C = x.A * y.C + x.B * y.G + x.C * y.K, D = x.A * y.D + x.B * y.H + x.C * y.L + x.D,
			E = x.E * y.A + x.F * y.E + x.G * y.I, F = x.E * y.B + x.F * y.F + x.G * y.J, G = x.E * y.C + x.F * y.G + x.G * y.K, H = x.E * y.D + x.F * y.H + x.G * y.L + x.H,
			I = x.I * y.A + x.J * y.E + x.K * y.I, J = x.I * y.B + x.J * y.F + x.K * y.J, K = x.I * y.C + x.J * y.G + x.K * y.K, L = x.I * y.D + x.J * y.H + x.K * y.L + x.L,
		};

		public (float, float, float) P(float x, float y, float z) => (A * x + B * y + C * z + D, E * x + F * y + G * z + H, I * x + J * y + K * z + L);

		public (float, float, float) N(float x, float y, float z)
		{
			float nx = A * x + B * y + C * z, ny = E * x + F * y + G * z, nz = I * x + J * y + K * z;
			float l = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
			return l > 1e-6f ? (nx / l, ny / l, nz / l) : (0, 0, 1);
		}
	}

	/// <summary>A decoded texture (straight RGBA floats) with its wrap modes.</summary>
	sealed class Tex
	{
		public int W, H;
		public float[] Px;
		public GXWrapMode WrapS, WrapT;

		static readonly Dictionary<string, Tex> Cache = new();

		public static Tex From(HSD_Image img, HSD_Tlut tlut, GXWrapMode ws, GXWrapMode wt)
		{
			if (img == null)
				return null;
			string key = $"{img._s.GetHashCode()}:{tlut?._s.GetHashCode()}:{ws}:{wt}";
			if (Cache.TryGetValue(key, out Tex t))
				return t;
			byte[] bgra = tlut != null
				? GXImageConverter.DecodeTPL(img.Format, img.Width, img.Height, img.ImageData, tlut.Format, tlut.ColorCount, tlut.TlutData)
				: GXImageConverter.DecodeTPL(img.Format, img.Width, img.Height, img.ImageData);
			t = new Tex { W = img.Width, H = img.Height, WrapS = ws, WrapT = wt, Px = new float[img.Width * img.Height * 4] };
			for (int i = 0; i < t.W * t.H && i * 4 + 3 < bgra.Length; i++)
			{
				t.Px[i * 4] = bgra[i * 4 + 2] / 255f;
				t.Px[i * 4 + 1] = bgra[i * 4 + 1] / 255f;
				t.Px[i * 4 + 2] = bgra[i * 4] / 255f;
				t.Px[i * 4 + 3] = bgra[i * 4 + 3] / 255f;
			}
			Cache[key] = t;
			return t;
		}

		static int Wrap(int i, int n, GXWrapMode m)
		{
			if (m == GXWrapMode.CLAMP)
				return Math.Clamp(i, 0, n - 1);
			if (m == GXWrapMode.MIRROR)
			{
				int p = ((i % (2 * n)) + 2 * n) % (2 * n);
				return p < n ? p : 2 * n - 1 - p;
			}
			return ((i % n) + n) % n;
		}

		/// <summary>Bilinear sample at (u, v), GX convention (v = 0 is the top row).</summary>
		public void Sample(float u, float v, out float r, out float g, out float b, out float a)
		{
			float x = u * W - 0.5f, y = v * H - 0.5f;
			int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
			float fx = x - x0, fy = y - y0;
			r = g = b = a = 0f;
			for (int k = 0; k < 4; k++)
			{
				int xi = Wrap(x0 + (k & 1), W, WrapS), yi = Wrap(y0 + (k >> 1), H, WrapT);
				float w = ((k & 1) == 0 ? 1 - fx : fx) * ((k >> 1) == 0 ? 1 - fy : fy);
				int o = (yi * W + xi) * 4;
				float pa = Px[o + 3];
				r += Px[o] * pa * w;
				g += Px[o + 1] * pa * w;
				b += Px[o + 2] * pa * w;
				a += pa * w;
			}
			if (a > 1e-6f)
			{
				r /= a;
				g /= a;
				b /= a;
			}
		}
	}

	/// <summary>Evaluates tracks at a frame.</summary>
	static class Tracks
	{
		public static Dictionary<int, float> Eval(HSD_AOBJ aobj, float frame)
		{
			var d = new Dictionary<int, float>();
			if (aobj == null)
				return d;
			float f = Math.Min(frame, aobj.EndFrame);
			for (HSD_FOBJDesc fo = aobj.FObjDesc; fo != null; fo = fo.Next)
			{
				try
				{
					var p = new FOBJ_Player(fo);
					if (p.Keys != null && p.Keys.Count > 0)
						d[fo.TrackType] = p.GetValue(f);
				}
				catch (Exception)
				{
					// an unsupported track: ignored
				}
			}
			return d;
		}
	}

	/// <summary>Options of one render: which joints and display objects are drawn, and at which frame.</summary>
	sealed class RenderSpec
	{
		public float Frame;

		/// <summary>Per joint index: the frame its joint / material / texture animation is evaluated at (default Frame).</summary>
		public Func<int, float> FrameOf;

		/// <summary>Joint index (tree order) -> drawn? Children of a skipped joint are still visited. Default all.</summary>
		public Func<int, bool> Joint;

		/// <summary>(joint, dobj index) -> drawn? Default all.</summary>
		public Func<int, int, bool> Dobj;

		/// <summary>Moves the whole model (added to the root's translation).</summary>
		public float OffsetX, OffsetY, OffsetZ;

		/// <summary>Extra uniform scale of the whole model around its root.</summary>
		public float Scale = 1f;

		/// <summary>Multiplies every pixel's alpha.</summary>
		public float Alpha = 1f;
	}

	/// <summary>One model (a joint tree with its animations) and its renderer.</summary>
	sealed class HsdModel
	{
		public readonly HSD_JOBJ Root;
		public readonly HSD_AnimJoint Anim;
		public readonly HSD_MatAnimJoint MatAnim;
		public readonly List<HSD_JOBJ> Joints;
		public readonly int[] Parent;
		readonly List<HSD_AnimJoint> _anims;
		readonly List<HSD_MatAnimJoint> _mats;

		/// <summary>Linear fog (start, end, colour) in camera depth; null = none.</summary>
		public (float Start, float End, float R, float G, float B)? Fog;

		public HsdModel(HSD_JOBJ root, HSD_AnimJoint anim, HSD_MatAnimJoint mat)
		{
			Root = root;
			Anim = anim;
			MatAnim = mat;
			Joints = root.TreeList;
			_anims = anim?.TreeList;
			_mats = mat?.TreeList;
			Parent = new int[Joints.Count];
			var idx = new Dictionary<HSD_JOBJ, int>();
			for (int i = 0; i < Joints.Count; i++)
			{
				idx[Joints[i]] = i;
				Parent[i] = -1;
			}
			for (int i = 0; i < Joints.Count; i++)
				for (HSD_JOBJ c = Joints[i].Child; c != null; c = c.Next)
					if (idx.TryGetValue(c, out int ci))
						Parent[ci] = i;
		}

		public M43[] World(RenderSpec spec)
		{
			var w = new M43[Joints.Count];
			for (int i = 0; i < Joints.Count; i++)
			{
				HSD_JOBJ j = Joints[i];
				float f = spec.FrameOf?.Invoke(i) ?? spec.Frame;
				Dictionary<int, float> t = _anims != null && i < _anims.Count ? Tracks.Eval(_anims[i].AOBJ, f) : new();
				float V(JointTrackType k, float def) => t.TryGetValue((int)k, out float v) ? v : def;
				M43 local = M43.Srt(V(JointTrackType.HSD_A_J_SCAX, j.SX), V(JointTrackType.HSD_A_J_SCAY, j.SY), V(JointTrackType.HSD_A_J_SCAZ, j.SZ),
				                    V(JointTrackType.HSD_A_J_ROTX, j.RX), V(JointTrackType.HSD_A_J_ROTY, j.RY), V(JointTrackType.HSD_A_J_ROTZ, j.RZ),
				                    V(JointTrackType.HSD_A_J_TRAX, j.TX), V(JointTrackType.HSD_A_J_TRAY, j.TY), V(JointTrackType.HSD_A_J_TRAZ, j.TZ));
				if (Parent[i] >= 0)
					w[i] = w[Parent[i]] * local;
				else
				{
					M43 top = M43.Srt(spec.Scale, spec.Scale, spec.Scale, 0, 0, 0, spec.OffsetX, spec.OffsetY, spec.OffsetZ);
					w[i] = top * local;
				}
			}
			return w;
		}

		HSD_MatAnim MatAnimOf(int joint, int dobj)
		{
			if (_mats == null || joint >= _mats.Count)
				return null;
			HSD_MatAnim m = _mats[joint].MaterialAnimation;
			for (int k = 0; k < dobj && m != null; k++)
				m = m.Next;
			return m;
		}

        public bool Under(int joint, int ancestor)
        {
            for (int i = joint; i >= 0; i = Parent[i]) if (i == ancestor) return true;
            return false;
        }

        /// <summary>Projected mesh bounds at z=0, including transparent texture margins.</summary>
        public bool Bounds(RenderSpec spec, float distance, out float l, out float r, out float t, out float b)
        {
            l = b = float.PositiveInfinity; r = t = float.NegativeInfinity;
            var world = World(spec);
            for (int i = 0; i < Joints.Count; i++)
            {
                if (spec.Joint != null && !spec.Joint(i)) continue;
                int di = 0;
                for (var d = Joints[i].Dobj; d != null; d = d.Next, di++)
                {
                    if (spec.Dobj != null && !spec.Dobj(i, di)) continue;
                    for (var p = d.Pobj; p != null; p = p.Next)
                    {
                        if ((p.Flags & (POBJ_FLAG.ENVELOPE | POBJ_FLAG.SHAPEANIM)) != 0) continue;
                        foreach (var v in p.ToDisplayList().Vertices)
                        {
                            var (x, y, z) = world[i].P(v.POS.X, v.POS.Y, v.POS.Z);
                            float k = distance / (distance-z);
                            if (!float.IsFinite(k) || k <= 0) continue;
                            x *= k; y *= k;
                            l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Max(t, y); b = Math.Min(b, y);
                        }
                    }
                }
            }
            return r > l && t > b;
        }

		/// <summary>Draws the model; returns the number of triangles drawn.</summary>
		public int Render(Img img, Cam cam, RenderSpec spec)
		{
			M43[] world = World(spec);
			int tris = 0;
			// OPA first, then XLU, each in joint order (HSD's render passes).
			for (int pass = 0; pass < 2; pass++)
			{
				for (int i = 0; i < Joints.Count; i++)
				{
					if (spec.Joint != null && !spec.Joint(i))
						continue;
					HSD_JOBJ j = Joints[i];
					if ((j.Flags & JOBJ_FLAG.HIDDEN) != 0)
						continue;
					int di = 0;
					for (HSD_DOBJ d = j.Dobj; d != null; d = d.Next, di++)
					{
						if (spec.Dobj != null && !spec.Dobj(i, di))
							continue;
						bool xlu = d.Mobj != null && (d.Mobj.RenderFlags & RENDER_MODE.XLU) != 0;
						if ((pass == 1) != xlu)
							continue;
						float f = spec.FrameOf?.Invoke(i) ?? spec.Frame;
						tris += DrawDobj(img, cam, world[i], d, MatAnimOf(i, di), f, spec.Alpha);
					}
				}
			}
			return tris;
		}

		// ------------------------------------------------------------------------------------------- one display object

		sealed class Stage
		{
			public Tex Tex;
			public HSD_TOBJ T;
			public float Blend;
			public float Su = 1, Sv = 1, Tu, Tv;
			public float[] Konst = new float[4], Tev0 = new float[4], Tev1 = new float[4];
			public bool CustomColor, CustomAlpha;
		}

		int DrawDobj(Img img, Cam cam, M43 m, HSD_DOBJ d, HSD_MatAnim ma, float frame, float alphaMul)
		{
			HSD_MOBJ mobj = d.Mobj;
			if (mobj == null || d.Pobj == null)
				return 0;
			RENDER_MODE rf = mobj.RenderFlags;
			HSD_Material mat = mobj.Material;
			float dr = (mat?.DIF_R ?? 255) / 255f, dg = (mat?.DIF_G ?? 255) / 255f, db = (mat?.DIF_B ?? 255) / 255f;
			float alpha = mat?.Alpha ?? 1f;
			Dictionary<int, float> mt = Tracks.Eval(ma?.AnimationObject, frame);
			if (mt.TryGetValue((int)MatTrackType.HSD_A_M_DIFFUSE_R, out float v)) dr = v;
			if (mt.TryGetValue((int)MatTrackType.HSD_A_M_DIFFUSE_G, out v)) dg = v;
			if (mt.TryGetValue((int)MatTrackType.HSD_A_M_DIFFUSE_B, out v)) db = v;
			if (mt.TryGetValue((int)MatTrackType.HSD_A_M_ALPHA, out v)) alpha = 1f - v;   // sysdolphin mobj.c MObjUpdateFunc: mat->alpha = 1.0F - val->fv
			alpha *= alphaMul;
			if (alpha <= 0.002f)
				return 0;

			// Texture stages, with the texture animation of each map id.
			var stages = new List<Stage>();
			int texIndex = 0;
			for (HSD_TOBJ t = mobj.Textures; t != null; t = t.Next, texIndex++)
			{
				var tf = t.Flags;
				if ((tf & (TOBJ_FLAGS.LIGHTMAP_SPECULAR | TOBJ_FLAGS.LIGHTMAP_EXT | TOBJ_FLAGS.LIGHTMAP_SHADOW)) != 0 && (tf & TOBJ_FLAGS.LIGHTMAP_DIFFUSE) == 0)
					continue;
				var st = new Stage { T = t, Blend = t.Blending, Su = t.RepeatS / (Math.Abs(t.SX) < 1e-6f ? 1f : t.SX), Sv = t.RepeatT / (Math.Abs(t.SY) < 1e-6f ? 1f : t.SY), Tu = t.TX, Tv = t.TY };
				HSD_Image image = t.ImageData;
				HSD_Tlut tlut = t.TlutData;
				HSD_TOBJ_TEV tev = t.TEV;
				if (tev != null)
				{
					st.Konst = new[] { tev.constant.R / 255f, tev.constant.G / 255f, tev.constant.B / 255f, tev.constantAlpha / 255f };
					st.Tev0 = new[] { tev.tev0.R / 255f, tev.tev0.G / 255f, tev.tev0.B / 255f, tev.tev0Alpha / 255f };
					st.Tev1 = new[] { tev.tev1.R / 255f, tev.tev1.G / 255f, tev.tev1.B / 255f, tev.tev1Alpha / 255f };
					uint active = (uint)tev.active;
					st.CustomColor = (active & (1u << 30)) != 0;
					st.CustomAlpha = (active & (1u << 31)) != 0;
				}
				for (HSD_TexAnim ta = ma?.TextureAnimation; ta != null; ta = ta.Next)
				{
					if ((int)ta.GXTexMapID != texIndex)
						continue;
					Dictionary<int, float> tt = Tracks.Eval(ta.AnimationObject, frame);
					if (tt.TryGetValue((int)TexTrackType.HSD_A_T_TIMG, out float ti) && ta.ImageCount > 0)
						image = ta.ImageBuffers[Math.Clamp((int)ti, 0, ta.ImageCount - 1)].Data;
					if (tt.TryGetValue((int)TexTrackType.HSD_A_T_TCLT, out float tl) && ta.TlutCount > 0)
						tlut = ta.TlutBuffers[Math.Clamp((int)tl, 0, ta.TlutCount - 1)].Data;
					void Reg(float[] r, TexTrackType a, TexTrackType b, TexTrackType c, TexTrackType e)
					{
						if (tt.TryGetValue((int)a, out float x)) r[0] = x;
						if (tt.TryGetValue((int)b, out x)) r[1] = x;
						if (tt.TryGetValue((int)c, out x)) r[2] = x;
						if (tt.TryGetValue((int)e, out x)) r[3] = x;
					}
					Reg(st.Konst, TexTrackType.HSD_A_T_KONST_R, TexTrackType.HSD_A_T_KONST_G, TexTrackType.HSD_A_T_KONST_B, TexTrackType.HSD_A_T_KONST_A);
					Reg(st.Tev0, TexTrackType.HSD_A_T_TEV0_R, TexTrackType.HSD_A_T_TEV0_G, TexTrackType.HSD_A_T_TEV0_B, TexTrackType.HSD_A_T_TEV0_A);
					Reg(st.Tev1, TexTrackType.HSD_A_T_TEV1_R, TexTrackType.HSD_A_T_TEV1_G, TexTrackType.HSD_A_T_TEV1_B, TexTrackType.HSD_A_T_TEV1_A);
					if (tt.TryGetValue((int)TexTrackType.HSD_A_T_BLEND, out float bl)) st.Blend = bl;
					if (tt.TryGetValue((int)TexTrackType.HSD_A_T_TRAU, out float tu)) st.Tu = tu;
					if (tt.TryGetValue((int)TexTrackType.HSD_A_T_TRAV, out float tv)) st.Tv = tv;
					if (tt.TryGetValue((int)TexTrackType.HSD_A_T_SCAU, out float su) && Math.Abs(su) > 1e-6f) st.Su = t.RepeatS / su;
					if (tt.TryGetValue((int)TexTrackType.HSD_A_T_SCAV, out float sv) && Math.Abs(sv) > 1e-6f) st.Sv = t.RepeatT / sv;
				}
				st.Tex = Tex.From(image, tlut, t.WrapS, t.WrapT);
				if (st.Tex != null)
					stages.Add(st);
			}

			bool useVtxColor = (rf & RENDER_MODE.VERTEX) != 0;
			bool lit = (rf & RENDER_MODE.DIFFUSE) != 0 && (rf & RENDER_MODE.CONSTANT) == 0 && !useVtxColor;
			bool zTest = (rf & RENDER_MODE.ZMODE_ALWAYS) == 0;
			bool zWrite = (rf & RENDER_MODE.NO_ZUPDATE) == 0 && (rf & RENDER_MODE.XLU) == 0;
			HSD_PEDesc pe = mobj.PEDesc;
			int src = 4, dst = 5;       // SRCALPHA, INVSRCALPHA
			if (pe != null && (int)pe.BlendMode == 1)
			{
				src = (int)pe.SrcFactor;
				dst = (int)pe.DstFactor;
			}

			int tris = 0;
			for (HSD_POBJ p = d.Pobj; p != null; p = p.Next)
			{
				if ((p.Flags & (POBJ_FLAG.ENVELOPE | POBJ_FLAG.SHAPEANIM)) != 0)
					continue;
				GX_DisplayList dl;
				try
				{
					dl = p.ToDisplayList();
				}
				catch (Exception)
				{
					continue;
				}
				bool hasClr = dl.Attributes.Any(a => a.AttributeName == GXAttribName.GX_VA_CLR0);
				var verts = dl.Vertices;
				int off = 0;
				foreach (GX_PrimitiveGroup g in dl.Primitives)
				{
					int n = g.Count;
					var idx = new List<int>();
					switch (g.PrimitiveType)
					{
						case GXPrimitiveType.Triangles:
							for (int k = 0; k + 2 < n; k += 3) idx.AddRange(new[] { off + k, off + k + 1, off + k + 2 });
							break;
						case GXPrimitiveType.TriangleStrip:
							for (int k = 0; k + 2 < n; k++) idx.AddRange((k & 1) == 0 ? new[] { off + k, off + k + 1, off + k + 2 } : new[] { off + k + 1, off + k, off + k + 2 });
							break;
						case GXPrimitiveType.TriangleFan:
							for (int k = 1; k + 1 < n; k++) idx.AddRange(new[] { off, off + k, off + k + 1 });
							break;
						case GXPrimitiveType.Quads:
							for (int k = 0; k + 3 < n; k += 4) idx.AddRange(new[] { off + k, off + k + 1, off + k + 2, off + k, off + k + 2, off + k + 3 });
							break;
					}
					off += n;
					for (int k = 0; k + 2 < idx.Count; k += 3)
					{
						var vv = new Vx[3];
						bool ok = true;
						for (int q = 0; q < 3; q++)
						{
							if (idx[k + q] >= verts.Count) { ok = false; break; }
							GX_Vertex x = verts[idx[k + q]];
							var (wx, wy, wz) = m.P(x.POS.X, x.POS.Y, x.POS.Z);
							var (sx, sy, kk) = cam.Project(wx, wy, wz);
							if (kk <= 0) { ok = false; break; }
							float cr = dr, cg = dg, cb = db, ca = alpha;
							if (useVtxColor && hasClr)
							{
								cr = x.CLR0.R; cg = x.CLR0.G; cb = x.CLR0.B;
								ca = alpha * x.CLR0.A;
							}
							if (lit)
							{
								var (nx, ny, nz) = m.N(x.NRM.X, x.NRM.Y, x.NRM.Z);
								float l = 0.55f + 0.45f * Math.Max(0f, 0.35f * nx + 0.45f * ny + 0.82f * nz);
								cr *= l; cg *= l; cb *= l;
							}
							vv[q] = new Vx { X = sx, Y = sy, K = kk, U = x.TEX0.X, V = x.TEX0.Y, R = cr, G = cg, B = cb, A = ca, Depth = cam.D - wz };
						}
						if (!ok)
							continue;
						Raster(img, vv, stages, zTest, zWrite, src, dst);
						tris++;
					}
				}
			}
			return tris;
		}

		struct Vx
		{
			public float X, Y, K, U, V, R, G, B, A, Depth;
		}

		static float Sel(int inp, float[] tex, float[] prev, Stage s, int ch)
		{
			// Colour inputs of the TObj TEV block (TOBJ_TEV_CC) for one channel ch (0..2).
			switch (inp)
			{
				case 8: return tex[ch];                   // GX_CC_TEXC
				case 9: return tex[3];                    // GX_CC_TEXA
				case 12: return 1f;                       // ONE
				case 13: return 0.5f;                     // HALF
				case 15: return 0f;                       // ZERO
				case 0x80: return s.Konst[ch];            // KONST_RGB
				case 0x81: return s.Konst[0];
				case 0x82: return s.Konst[1];
				case 0x83: return s.Konst[2];
				case 0x84: return s.Konst[3];
				case 0x85: return s.Tev0[ch];             // TEX0_RGB (register tev0)
				case 0x86: return s.Tev0[3];
				case 0x87: return s.Tev1[ch];
				case 0x88: return s.Tev1[3];
				default: return 0f;
			}
		}

		static float SelA(int inp, float[] tex, Stage s)
		{
			switch (inp)
			{
				case 4: return tex[3];                    // GX_CA_TEXA
				case 7: return 0f;                        // ZERO
				case 0x40: return s.Konst[0];
				case 0x41: return s.Konst[1];
				case 0x42: return s.Konst[2];
				case 0x43: return s.Konst[3];
				case 0x44: return s.Tev0[3];
				case 0x45: return s.Tev1[3];
				default: return 0f;
			}
		}

		static float TevOp(float a, float b, float c, float d, int op, int bias, int scale, bool clamp)
		{
			float lerp = (1 - c) * a + c * b;
			float r = op == 1 ? d - lerp : d + lerp;
			r += bias == 1 ? 0.5f : bias == 2 ? -0.5f : 0f;
			r *= scale == 1 ? 2f : scale == 2 ? 4f : scale == 3 ? 0.5f : 1f;
			return clamp ? Math.Clamp(r, 0f, 1f) : r;
		}

		static void Shade(Stage s, float u, float v, float[] prev)
		{
			HSD_TOBJ t = s.T;
			float uu = (u - s.Tu) * s.Su, vv = (v - s.Tv - (t.WrapT == GXWrapMode.MIRROR ? 1f / s.Sv : 0f)) * s.Sv;
			s.Tex.Sample(uu, vv, out float tr, out float tg, out float tb, out float ta);
			float[] tex = { tr, tg, tb, ta };
			float[] src = tex;
			HSD_TOBJ_TEV tev = t.TEV;
			if (tev != null && (s.CustomColor || s.CustomAlpha))
			{
				src = (float[])tex.Clone();
				if (s.CustomColor)
					for (int ch = 0; ch < 3; ch++)
						src[ch] = TevOp(Sel(tev._s.GetByte(0x08), tex, prev, s, ch), Sel(tev._s.GetByte(0x09), tex, prev, s, ch), Sel(tev._s.GetByte(0x0A), tex, prev, s, ch),
						                Sel(tev._s.GetByte(0x0B), tex, prev, s, ch), (int)tev.color_op, (int)tev.color_bias, (int)tev.color_scale, tev.color_clamp);
				if (s.CustomAlpha)
					src[3] = TevOp(SelA(tev._s.GetByte(0x0C), tex, s), SelA(tev._s.GetByte(0x0D), tex, s), SelA(tev._s.GetByte(0x0E), tex, s), SelA(tev._s.GetByte(0x0F), tex, s),
					               (int)tev.alpha_op, (int)tev.alpha_bias, (int)tev.alpha_scale, tev.alpha_clamp);
			}
			// sysdolphin tobj.c TObjMakeTExp: the colour map, then the alpha map.
			switch (t.ColorOperation)
			{
				case COLORMAP.ALPHA_MASK: for (int ch = 0; ch < 3; ch++) prev[ch] = prev[ch] + (src[ch] - prev[ch]) * src[3]; break;
				case COLORMAP.RGB_MASK: for (int ch = 0; ch < 3; ch++) prev[ch] = prev[ch] + (src[ch] - prev[ch]) * src[ch]; break;
				case COLORMAP.BLEND: for (int ch = 0; ch < 3; ch++) prev[ch] = prev[ch] + (src[ch] - prev[ch]) * s.Blend; break;
				case COLORMAP.MODULATE: for (int ch = 0; ch < 3; ch++) prev[ch] *= src[ch]; break;
				case COLORMAP.REPLACE: for (int ch = 0; ch < 3; ch++) prev[ch] = src[ch]; break;
				case COLORMAP.ADD: for (int ch = 0; ch < 3; ch++) prev[ch] = Math.Clamp(prev[ch] + src[ch], 0f, 1f); break;
				case COLORMAP.SUB: for (int ch = 0; ch < 3; ch++) prev[ch] = Math.Clamp(prev[ch] - src[ch], 0f, 1f); break;
			}
			switch (t.AlphaOperation)
			{
				case ALPHAMAP.ALPHA_MASK: prev[3] = prev[3] + (src[3] - prev[3]) * src[3]; break;
				case ALPHAMAP.BLEND: prev[3] = prev[3] + (src[3] - prev[3]) * s.Blend; break;
				case ALPHAMAP.MODULATE: prev[3] *= src[3]; break;
				case ALPHAMAP.REPLACE: prev[3] = src[3]; break;
				case ALPHAMAP.ADD: prev[3] = Math.Clamp(prev[3] + src[3], 0f, 1f); break;
				case ALPHAMAP.SUB: prev[3] = Math.Clamp(prev[3] - src[3], 0f, 1f); break;
			}
		}

		void Raster(Img img, Vx[] v, List<Stage> stages, bool zTest, bool zWrite, int srcF, int dstF)
		{
			float minX = MathF.Min(v[0].X, MathF.Min(v[1].X, v[2].X)), maxX = MathF.Max(v[0].X, MathF.Max(v[1].X, v[2].X));
			float minY = MathF.Min(v[0].Y, MathF.Min(v[1].Y, v[2].Y)), maxY = MathF.Max(v[0].Y, MathF.Max(v[1].Y, v[2].Y));
			int x0 = Math.Max(0, (int)MathF.Floor(minX)), x1 = Math.Min(img.W - 1, (int)MathF.Ceiling(maxX));
			int y0 = Math.Max(0, (int)MathF.Floor(minY)), y1 = Math.Min(img.H - 1, (int)MathF.Ceiling(maxY));
			if (x0 > x1 || y0 > y1)
				return;
			float area = (v[1].X - v[0].X) * (v[2].Y - v[0].Y) - (v[2].X - v[0].X) * (v[1].Y - v[0].Y);
			if (MathF.Abs(area) < 1e-6f)
				return;
			var prev = new float[4];
			for (int y = y0; y <= y1; y++)
			{
				float py = y + 0.5f;
				for (int x = x0; x <= x1; x++)
				{
					float px = x + 0.5f;
					float w0 = ((v[1].X - px) * (v[2].Y - py) - (v[2].X - px) * (v[1].Y - py)) / area;
					float w1 = ((v[2].X - px) * (v[0].Y - py) - (v[0].X - px) * (v[2].Y - py)) / area;
					float w2 = 1f - w0 - w1;
					if (w0 < -1e-5f || w1 < -1e-5f || w2 < -1e-5f)
						continue;
					// Perspective-correct: interpolate attr * k and k.
					float k = w0 * v[0].K + w1 * v[1].K + w2 * v[2].K;
					if (k <= 0)
						continue;
					int pi = y * img.W + x;
					if (zTest && k < img.Depth[pi] - 1e-6f)
						continue;
					float P(Func<Vx, float> f) => (w0 * f(v[0]) * v[0].K + w1 * f(v[1]) * v[1].K + w2 * f(v[2]) * v[2].K) / k;
					prev[0] = P(q => q.R);
					prev[1] = P(q => q.G);
					prev[2] = P(q => q.B);
					prev[3] = P(q => q.A);
					if (stages.Count > 0)
					{
						float u = P(q => q.U), vv = P(q => q.V);
						foreach (Stage s in stages)
							Shade(s, u, vv, prev);
					}
					if (Fog is { } fog && fog.End > fog.Start)
					{
						float depth = P(q => q.Depth);
						float ff = Math.Clamp((depth - fog.Start) / (fog.End - fog.Start), 0f, 1f);
						prev[0] += (fog.R - prev[0]) * ff;
						prev[1] += (fog.G - prev[1]) * ff;
						prev[2] += (fog.B - prev[2]) * ff;
					}
					float sa = Math.Clamp(prev[3], 0f, 1f);
					if (sa <= 0.001f)
						continue;
					int o = pi * 4;
					float dr = img.Px[o], dg = img.Px[o + 1], db = img.Px[o + 2], da = img.Px[o + 3];
					float r = Math.Clamp(prev[0], 0f, 1f), g = Math.Clamp(prev[1], 0f, 1f), b = Math.Clamp(prev[2], 0f, 1f);
					if (srcF == 4 && dstF == 5)
					{
						img.Px[o] = r * sa + dr * (1 - sa);
						img.Px[o + 1] = g * sa + dg * (1 - sa);
						img.Px[o + 2] = b * sa + db * (1 - sa);
						img.Px[o + 3] = sa + da * (1 - sa);
					}
					else
					{
						// Other blend factors (additive glows...), on premultiplied destination colours.
						float Fs(int f, int ch) => f switch { 0 => 0, 1 => 1, 4 => sa, 5 => 1 - sa, 6 => da, 7 => 1 - da, 2 => ch == 0 ? r : ch == 1 ? g : b, 3 => 1 - (ch == 0 ? r : ch == 1 ? g : b), _ => 1 };
						float Fd(int f, int ch) => f switch { 0 => 0, 1 => 1, 4 => sa, 5 => 1 - sa, 6 => da, 7 => 1 - da, _ => 1 };
						float[] sc = { r, g, b };
						float[] dc = { dr, dg, db };
						for (int ch = 0; ch < 3; ch++)
							img.Px[o + ch] = Math.Clamp(sc[ch] * Fs(srcF, ch) + dc[ch] * Fd(dstF, ch), 0f, 1f);
						img.Px[o + 3] = Math.Clamp(Math.Max(da, sa * Fs(srcF, 0)), 0f, 1f);
					}
					if (zWrite)
						img.Depth[pi] = k;
				}
			}
		}
	}
}
