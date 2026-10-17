// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using MeleeTerraria.Common.Configs;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// N10: Melee's player tag over each fighter (ifnametag.c: the "1P".."4P" / "CP" label with the arrow under it), read at run
	/// time from the USER'S OWN IfAll.usd / IfAll.dat (public symbol "ScInfPnm_scene_models", the DynamicModelDesc un_802FCBA0
	/// loads): nothing of it is in the mod. The joint tree, its display objects (MagnifierModel's reader), their materials and
	/// textures and the material animation (diffuse colour, alpha, texture swap) that HSD_JObjReqAnimAll(jobj, frame) selects:
	/// every port colour and every label is a FRAME of that animation (<see cref="PlayerTagMath.Frame"/>, un_802FC9B4). In the
	/// user's file: joint 1 holds the label (32x44 IA4, seven pictures swapped by the texture animation), the arrow (16x44 IA4)
	/// and the name tag's backing bar (no texture, transparent outside the name tag frames 20..23 and 28).
	/// <see cref="Bake"/> draws one frame into premultiplied RGBA at a given number of pixels per unit, as GX draws it:
	/// RENDER_CONSTANT (the material's diffuse, no light), the texture's colour and alpha maps (MODULATE / REPLACE), the texture
	/// matrix, clamp / repeat / mirror wrap, GX_LINEAR (bilinear, each channel on its own) or GX_NEAR, XLU blending (source
	/// alpha) in display object order. Anything else in the file (a joint animation, light, vertex colours, a second texture, a
	/// TObj TEV, a palette, a skinned or shape-animated mesh) is refused with the reason: the caller then draws its stand-in.
	/// Pure: no Terraria, no FNA.
	/// </summary>
	public sealed class PlayerTagModel
	{
		public const string SymbolName = "ScInfPnm_scene_models";

		/// <summary>The largest picture side <see cref="Bake"/> makes, and the largest pixels per unit it accepts.</summary>
		public const int MaxSide = 2048;
		public const float MaxPxPerUnit = 200f;

		/// <summary>A decoded texture: straight RGBA, 8 bits per channel, rows top to bottom (GX's v = 0 is the top row).</summary>
		public sealed class Image
		{
			public int W, H, Format;
			public byte[] Rgba;
		}

		/// <summary>One display object, its triangles in model units (the joint chain applied, +Y up), material and texture.</summary>
		public sealed class Part
		{
			public MagnifierModel.Vertex[] Tris;
			public byte DifR, DifG, DifB;
			public float Alpha = 1f;
			public bool Textured;
			public Image Texture;
			public Image[] AnimImages = Array.Empty<Image>();
			public int WrapS, WrapT, MagFilter = 1;
			public float Su = 1f, Sv = 1f, Tu, Tv;
			public int ColorMap, AlphaMap;
			internal Track DifRTrack, DifGTrack, DifBTrack, AlphaTrack, ImageTrack;
		}

		/// <summary>A rasterised frame: <see cref="Rgba"/> premultiplied, the model's root at the pixel corner (OriginX, OriginY).</summary>
		public sealed class Picture
		{
			public int W, H, OriginX, OriginY;
			public float Frame, PxPerUnit;
			public byte[] Rgba;
		}

		public readonly List<Part> Parts = new();
		public string Source;
		/// <summary>The material animation's end frame (the user's file: 30).</summary>
		public float EndFrame;

		public string Summary
		{
			get
			{
				int tex = 0, anim = 0;
				foreach (Part p in Parts)
				{
					if (p.Textured) tex++;
					anim += p.AnimImages.Length;
				}
				return $"{Source}: {Parts.Count} display objects ({tex} textured, {anim} animation pictures), material animation to frame {EndFrame}";
			}
		}

		// ------------------------------------------------------------------------------------------------- loading

		/// <summary>IfAll.usd, else IfAll.dat, in <paramref name="filesDir"/> (the magnifier's files); null + why when unreadable.</summary>
		public static PlayerTagModel TryLoad(string filesDir, out string why)
		{
			why = null;
			try
			{
				string refused = null;
				foreach (string n in new[] { MagnifierModel.FileName, MagnifierModel.AltFileName })
				{
					string p = Path.Combine(filesDir ?? "", n);
					if (!File.Exists(p))
						continue;
					PlayerTagModel m = TryParse(File.ReadAllBytes(p), out why);
					if (m != null)
					{
						m.Source = p + (refused != null ? $" ({refused})" : "");
						why = null;
						return m;
					}
					refused = refused == null ? $"{n} refused: {why}" : $"{refused}; {n} refused: {why}";
				}
				why = refused ?? $"no {MagnifierModel.FileName} or {MagnifierModel.AltFileName} in {filesDir}";
				return null;
			}
			catch (Exception e)
			{
				why = e.GetType().Name + ": " + e.Message;
				return null;
			}
		}

		public static PlayerTagModel TryParse(byte[] d, out string why)
		{
			why = null;
			try
			{
				PlayerTagModel m = Parse(new MagnifierModel.Reader(d));
				// Every frame of the animation (and of PlayerTagMath's table, 0..27) once, so a damaged key stream is refused here
				// and never at draw time.
				for (int f = 0; f <= (int)Math.Min(Math.Max(m.EndFrame, 30f), 1000f); f++)
					foreach (Part p in m.Parts)
						m.Evaluate(p, f, out _, out _, out _, out _, out _);
				return m;
			}
			catch (MagnifierModel.BadFile e)
			{
				why = e.Message;
				return null;
			}
			catch (Exception e) when (e is IndexOutOfRangeException || e is ArgumentException || e is OverflowException)
			{
				why = "bad archive: " + e.Message;
				return null;
			}
		}

		private static MagnifierModel.BadFile Bad(string m) => new(SymbolName + ": " + m);

		private static PlayerTagModel Parse(MagnifierModel.Reader r)
		{
			// "ScInfPnm_scene_models" -> DynamicModelDesc*[] -> [0] { joint, anims[], matanims[], shapeanims[] } (un_802FCBA0)
			uint sym = r.Symbol(SymbolName);
			uint desc = r.U32(sym, 0);
			uint root = r.U32(desc, 0);
			uint anims = r.U32(desc, 4), matanims = r.U32(desc, 8), shapes = r.U32(desc, 0xC);
			if (anims != 0 && r.U32(anims, 0) != 0)
				throw Bad("a joint animation (not supported: the tag would move)");
			if (shapes != 0 && r.U32(shapes, 0) != 0)
				throw Bad("a shape animation (not supported)");
			uint matRoot = matanims != 0 ? r.U32(matanims, 0) : 0;
			var m = new PlayerTagModel();
			Visit(r, m, root, matRoot, new List<MagnifierModel.Srt>(), new HashSet<uint>(), 0);
			if (m.Parts.Count == 0)
				throw Bad("no display objects");
			return m;
		}

		private const uint JobjHidden = 1u << 4, JobjParticleOrSpline = 0x4000 | 0x20;

		/// <summary>
		/// N10 R2: the most nodes a file may have (the user's: 2 joints, 3 display objects of one mesh each, one texture animation,
		/// 3 or 4 tracks). A list that loops back on itself or still goes on past its limit is a damaged file: refused, never cut.
		/// </summary>
		public const int MaxJoints = 256, MaxDObjsPerJoint = 64, MaxMeshes = 64, MaxParts = 64, MaxTexAnims = 16, MaxTracks = 64;

		/// <summary>The nodes of a linked list whose next pointer is at +<paramref name="nextAt"/>, in order; throws when the list
		/// comes back to a node it already had, or has a node left after <paramref name="max"/>.</summary>
		private static List<uint> Chain(MagnifierModel.Reader r, uint first, int nextAt, int max, string what)
		{
			var l = new List<uint>();
			var seen = new HashSet<uint>();
			for (uint p = first; p != 0; p = r.U32(p, nextAt))
			{
				if (!seen.Add(p)) throw Bad($"the {what} list loops back on itself");
				if (l.Count == max) throw Bad($"the {what} list goes on past {max} nodes");
				l.Add(p);
			}
			return l;
		}

		/// <summary>Depth first, child before next, the joint tree and the material animation tree in step (HSD_JObjAddAnimAll).
		/// Every joint once: a joint met again (a next or child pointer back into the tree) or a tree of more than
		/// <see cref="MaxJoints"/> joints is refused.</summary>
		private static void Visit(MagnifierModel.Reader r, PlayerTagModel m, uint j, uint mj, List<MagnifierModel.Srt> chain, HashSet<uint> joints, int depth)
		{
			while (j != 0)
			{
				if (depth > 32) throw Bad("joint tree too deep");
				if (!joints.Add(j)) throw Bad("the joint tree loops back on itself");
				if (joints.Count > MaxJoints) throw Bad($"more than {MaxJoints} joints");
				chain.Add(MagnifierModel.ReadSrt(r, j));
				uint flags = r.U32(j, 4);
				if ((flags & (JobjHidden | JobjParticleOrSpline)) == 0)
				{
					List<uint> dobjs = Chain(r, r.U32(j, 0x10), 4, MaxDObjsPerJoint, "display object");
					uint ma = mj != 0 ? r.U32(mj, 8) : 0;
					Chain(r, ma, 0, MaxDObjsPerJoint, "material animation");
					foreach (uint dobj in dobjs)
					{
						Part p = ReadPart(r, m, dobj, ma, chain);
						if (p != null)
						{
							if (m.Parts.Count == MaxParts) throw Bad($"more than {MaxParts} display objects in the model");
							m.Parts.Add(p);
						}
						ma = ma != 0 ? r.U32(ma, 0) : 0;
					}
				}
				uint child = r.U32(j, 8);
				if (child != 0)
					Visit(r, m, child, mj != 0 ? r.U32(mj, 0) : 0, chain, joints, depth + 1);
				chain.RemoveAt(chain.Count - 1);
				j = r.U32(j, 0xC);
				mj = mj != 0 ? r.U32(mj, 4) : 0;
			}
		}

		// HSD render mode bits (mobj.h) and texture flags (tobj.h)
		private const uint RenderDiffuseVtx = 1u << 1, RenderDiffuseLit = 1u << 2, RenderSpecular = 1u << 3, RenderTex0 = 1u << 4,
			RenderTextures = 0xFFu << 4, RenderToon = 1u << 12;
		public const int MapNone = 0, MapModulate = 1, MapReplace = 2;

		private static Part ReadPart(MagnifierModel.Reader r, PlayerTagModel m, uint dobj, uint ma, List<MagnifierModel.Srt> chain)
		{
			uint mobj = r.U32(dobj, 8);
			if (mobj == 0)
				return null;
			uint rm = r.U32(mobj, 4);
			if ((rm & (RenderDiffuseVtx | RenderDiffuseLit | RenderSpecular | RenderToon)) != 0)
				throw Bad($"render mode 0x{rm:X8}: light or vertex colours (not supported)");
			if ((rm & RenderTextures & ~RenderTex0) != 0)
				throw Bad($"render mode 0x{rm:X8}: more than one texture (not supported)");
			// MagnifierModel.Triangles walks the same list (up to 64): it is checked whole here first
			foreach (uint p in Chain(r, r.U32(dobj, 0xC), 4, MaxMeshes, "mesh"))
			{
				if ((r.U16(p, 0xC) & 0x3000) != 0)
					throw Bad("a skinned or shape-animated mesh (not supported)");
				if (r.U32(p, 0x14) != 0)
					throw Bad("a mesh bound to another joint (not supported)");
			}
			uint pe = r.U32(mobj, 0x14);
			if (pe != 0 && !(r.U8(pe, 4) == 1 && r.U8(pe, 5) == 4 && r.U8(pe, 6) == 5))
				throw Bad("a blend other than source alpha (not supported)");
			var part = new Part();
			// the triangles in model units: each joint's scale / rotation / translation, innermost first
			MagnifierModel.Vertex[] tris = MagnifierModel.Triangles(r, dobj);
			for (int i = 0; i < tris.Length; i++)
			{
				float x = tris[i].X, y = tris[i].Y, z = tris[i].Z;
				for (int k = chain.Count - 1; k >= 0; k--)
					MagnifierModel.Apply(chain[k], x, y, z, null, null, out x, out y, out z);
				if (!float.IsFinite(x) || !float.IsFinite(y) || Math.Abs(x) > 1000f || Math.Abs(y) > 1000f
				    || !float.IsFinite(tris[i].U) || !float.IsFinite(tris[i].V) || Math.Abs(tris[i].U) > 64f || Math.Abs(tris[i].V) > 64f)
					throw Bad("a vertex out of range");
				tris[i].X = x;
				tris[i].Y = y;
				tris[i].Z = z;
			}
			part.Tris = tris;
			uint mat = r.U32(mobj, 0xC);
			if (mat != 0)
			{
				part.DifR = r.U8(mat, 4);
				part.DifG = r.U8(mat, 5);
				part.DifB = r.U8(mat, 6);
				part.Alpha = r.F32(mat, 0xC);
				if (!float.IsFinite(part.Alpha)) throw Bad("material alpha not finite");
			}
			else
				part.DifR = part.DifG = part.DifB = 255;
			uint tobj = (rm & RenderTex0) != 0 ? r.U32(mobj, 8) : 0;
			if (tobj != 0)
				ReadTexture(r, part, tobj);
			if (ma != 0)
			{
				uint aobj = r.U32(ma, 4);
				if (aobj != 0)
				{
					m.EndFrame = Math.Max(m.EndFrame, r.F32(aobj, 4));
					foreach (Track t in Tracks(r, aobj))
					{
						if (t.Type == 4) part.DifRTrack = t;          // HSD_A_M_DIFFUSE_R
						else if (t.Type == 5) part.DifGTrack = t;     // HSD_A_M_DIFFUSE_G
						else if (t.Type == 6) part.DifBTrack = t;     // HSD_A_M_DIFFUSE_B
						else if (t.Type == 10) part.AlphaTrack = t;   // HSD_A_M_ALPHA
					}
				}
				uint texMap = tobj != 0 ? r.U32(tobj, 8) : uint.MaxValue;
				foreach (uint ta in Chain(r, r.U32(ma, 8), 0, MaxTexAnims, "texture animation"))
				{
					if (r.U32(ta, 4) != texMap)
						continue;
					uint taObj = r.U32(ta, 8);
					if (taObj != 0)
					{
						m.EndFrame = Math.Max(m.EndFrame, r.F32(taObj, 4));
						foreach (Track t in Tracks(r, taObj))
							if (t.Type == 1)                           // HSD_A_T_TIMG
								part.ImageTrack = t;
					}
					int n = r.U16(ta, 0x14);
					uint tbl = r.U32(ta, 0xC);
					if (n > 64) throw Bad($"{n} animation pictures");
					part.AnimImages = new Image[tbl != 0 ? n : 0];
					for (int i = 0; i < part.AnimImages.Length; i++)
						part.AnimImages[i] = ReadImage(r, r.U32(tbl, 4 * i));
				}
			}
			if (!(m.EndFrame >= 0f && m.EndFrame <= 100000f)) throw Bad("animation end frame out of range");
			return part;
		}

		private static void ReadTexture(MagnifierModel.Reader r, Part part, uint t)
		{
			uint flags = r.U32(t, 0x40);
			if ((flags & 0xF) != 0) throw Bad("texture coordinates other than UV (not supported)");
			// TEX_LIGHTMAP_DIFFUSE 0x10 is the colour map; specular / ambient / ext / shadow maps and TEX_BUMP are not supported
			if ((flags & 0x10) == 0 && (flags & (0x20 | 0x40 | 0x80 | 0x100)) != 0 || (flags & (1u << 24)) != 0)
				throw Bad("a light map or bump texture (not supported)");
			int colorMap = (int)((flags >> 16) & 0xF), alphaMap = (int)((flags >> 20) & 0xF);
			// TEX_COLORMAP_NONE 0 / MODULATE 4 / REPLACE 5 / PASS 6; TEX_ALPHAMAP_NONE 0 / MODULATE 3 / REPLACE 4 / PASS 5
			part.ColorMap = colorMap == 4 ? MapModulate : colorMap == 5 ? MapReplace : colorMap == 0 || colorMap == 6 ? MapNone : -1;
			part.AlphaMap = alphaMap == 3 ? MapModulate : alphaMap == 4 ? MapReplace : alphaMap == 0 || alphaMap == 5 ? MapNone : -1;
			if (part.ColorMap < 0 || part.AlphaMap < 0) throw Bad($"texture flags 0x{flags:X8}: colour / alpha map not supported");
			if (r.F32(t, 0x10) != 0f || r.F32(t, 0x14) != 0f || r.F32(t, 0x18) != 0f) throw Bad("a rotated texture (not supported)");
			float sx = r.F32(t, 0x1C), sy = r.F32(t, 0x20);
			int repS = r.U8(t, 0x3C), repT = r.U8(t, 0x3D);
			// tobj.c: the texture matrix scales by repeat / scale after moving by -translate (MakeTextureMtx)
			part.Su = Math.Abs(sx) < 1e-6f ? 0f : repS / sx;
			part.Sv = Math.Abs(sy) < 1e-6f ? 0f : repT / sy;
			part.Tu = r.F32(t, 0x28);
			part.Tv = r.F32(t, 0x2C);
			part.WrapS = (int)r.U32(t, 0x34);
			part.WrapT = (int)r.U32(t, 0x38);
			if (part.WrapT == 2 && part.Sv != 0f) part.Tv += 1f / part.Sv;   // GX_MIRROR on t: tobj.c's extra translation
			part.MagFilter = (int)r.U32(t, 0x48);
			if (!float.IsFinite(part.Su) || !float.IsFinite(part.Sv) || !float.IsFinite(part.Tu) || !float.IsFinite(part.Tv)
			    || part.WrapS > 2 || part.WrapT > 2)
				throw Bad("texture matrix or wrap out of range");
			uint tev = r.U32(t, 0x58);
			if (tev != 0 && (r.U32(tev, 0x1C) & 0xC0000000u) != 0) throw Bad("a texture TEV block (not supported)");
			if (r.U32(t, 0x50) != 0) throw Bad("a palette texture (not supported)");
			part.Texture = ReadImage(r, r.U32(t, 0x4C));
			part.Textured = true;
		}

		/// <summary>HSD_ImageDesc { data, width, height, format }: GX I4 / I8 / IA4 / IA8, decoded texel for texel.</summary>
		private static Image ReadImage(MagnifierModel.Reader r, uint desc)
		{
			uint data = r.U32(desc, 0);
			int w = r.U16(desc, 4), h = r.U16(desc, 6), fmt = (int)r.U32(desc, 8);
			if (w < 1 || h < 1 || w > 1024 || h > 1024) throw Bad($"picture {w}x{h}");
			// block width x height and bits per texel: GX_TF_I4 0, I8 1, IA4 2, IA8 3
			int bw, bh, bits;
			switch (fmt)
			{
				case 0: bw = 8; bh = 8; bits = 4; break;
				case 1: bw = 8; bh = 4; bits = 8; break;
				case 2: bw = 8; bh = 4; bits = 8; break;
				case 3: bw = 4; bh = 4; bits = 16; break;
				default: throw Bad($"texture format {fmt} (not supported)");
			}
			var px = new byte[w * h * 4];
			int bytesPerBlock = bw * bh * bits / 8;
			int blocksX = (w + bw - 1) / bw, blocksY = (h + bh - 1) / bh;
			int k = 0;
			for (int by = 0; by < blocksY; by++)
				for (int bx = 0; bx < blocksX; bx++, k += bytesPerBlock)
					for (int t = 0; t < bw * bh; t++)
					{
						int x = bx * bw + t % bw, y = by * bh + t / bw;
						int i, a;
						switch (fmt)
						{
							case 0:
							{
								byte b = r.U8(data, k + t / 2);
								i = ((t & 1) == 0 ? b >> 4 : b & 15) * 17;
								a = i;   // GX I4 / I8: alpha = intensity
								break;
							}
							case 1:
								i = a = r.U8(data, k + t);
								break;
							case 2:
							{
								byte b = r.U8(data, k + t);
								a = (b >> 4) * 17;   // GX IA4: alpha in the high nibble, intensity in the low one
								i = (b & 15) * 17;
								break;
							}
							default:
								a = r.U8(data, k + 2 * t);   // GX IA8: alpha byte, then intensity
								i = r.U8(data, k + 2 * t + 1);
								break;
						}
						if (x >= w || y >= h)
							continue;
						int o = (y * w + x) * 4;
						px[o] = px[o + 1] = px[o + 2] = (byte)i;
						px[o + 3] = (byte)a;
					}
			return new Image { W = w, H = h, Format = fmt, Rgba = px };
		}

		private static List<Track> Tracks(MagnifierModel.Reader r, uint aobj)
		{
			var l = new List<Track>();
			foreach (uint f in Chain(r, r.U32(aobj, 8), 0, MaxTracks, "animation track"))
			{
				uint len = r.U32(f, 4), ad = r.U32(f, 0x10);
				if (len > 65536) throw Bad("animation track too long");
				var t = new Track
				{
					StartFrame = r.F32(f, 8), Type = r.U8(f, 0xC), FracValue = r.U8(f, 0xD), FracSlope = r.U8(f, 0xE), Data = new byte[len],
				};
				if (!float.IsFinite(t.StartFrame)) throw Bad("animation start frame not finite");
				for (int i = 0; i < len; i++)
					t.Data[i] = r.U8(ad, i);
				l.Add(t);
			}
			return l;
		}

		// ------------------------------------------------------------------------------------------------- one frame

		/// <summary>
		/// The material at <paramref name="frame"/> (HSD_JObjReqAnimAll + HSD_JObjAnimAll): mobj.c MObjUpdateFunc writes the diffuse
		/// as (u8)(255 * value) and the alpha as 1 - value; tobj.c's HSD_A_T_TIMG takes picture (int)value (an index past the table
		/// keeps the previous picture, as the PC port does).
		/// </summary>
		public void Evaluate(Part p, float frame, out byte r, out byte g, out byte b, out float alpha, out Image tex)
		{
			r = p.DifR; g = p.DifG; b = p.DifB; alpha = p.Alpha; tex = p.Texture;
			if (p.DifRTrack != null && p.DifRTrack.Eval(frame, out float v)) r = ToU8(v);
			if (p.DifGTrack != null && p.DifGTrack.Eval(frame, out v)) g = ToU8(v);
			if (p.DifBTrack != null && p.DifBTrack.Eval(frame, out v)) b = ToU8(v);
			if (p.AlphaTrack != null && p.AlphaTrack.Eval(frame, out v)) alpha = 1f - v;
			if (p.ImageTrack != null && p.ImageTrack.Eval(frame, out v))
			{
				int n = (int)v;
				if (n >= 0 && n < p.AnimImages.Length) tex = p.AnimImages[n];
			}
		}

		private static byte ToU8(float v)
		{
			double x = 255.0 * v;
			return x <= 0 ? (byte)0 : x >= 255 ? (byte)255 : (byte)(int)x;
		}

		/// <summary>
		/// One frame of the tag at <paramref name="pxPerUnit"/> pixels per model unit (+Y up becomes rows going down), with a
		/// one-pixel margin; null when nothing is visible at that frame or the size is out of range.
		/// </summary>
		public Picture Bake(float frame, float pxPerUnit, bool arrowOnly = false)
		{
			if (!(pxPerUnit >= 0.5f && pxPerUnit <= MaxPxPerUnit) || !float.IsFinite(frame))
				return null;
			var shown = new List<(Part P, float R, float G, float B, float A, Image T)>();
			float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
			foreach (Part p in Parts)
			{
				// ScInfPnm: the arrow uses the fixed 16x44 texture; the 32x44 label has seven animated images.
				if (arrowOnly && !(p.Textured && p.Texture?.W == 16 && p.Texture.H == 44 && p.AnimImages.Length == 0))
					continue;
				Evaluate(p, frame, out byte r, out byte g, out byte b, out float a, out Image t);
				if (!(a > 0f) || p.Tris.Length < 3 || (p.Textured && t == null))
					continue;
				shown.Add((p, r / 255f, g / 255f, b / 255f, Math.Min(a, 1f), t));
				foreach (MagnifierModel.Vertex v in p.Tris)
				{
					minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X);
					minY = Math.Min(minY, v.Y); maxY = Math.Max(maxY, v.Y);
				}
			}
			if (shown.Count == 0)
				return null;
			int left = (int)MathF.Floor(minX * pxPerUnit) - 1, right = (int)MathF.Ceiling(maxX * pxPerUnit) + 1;
			int bottom = (int)MathF.Floor(minY * pxPerUnit) - 1, top = (int)MathF.Ceiling(maxY * pxPerUnit) + 1;
			int w = right - left, h = top - bottom;
			if (w < 1 || h < 1 || w > MaxSide || h > MaxSide)
				return null;
			var pic = new Picture { W = w, H = h, OriginX = -left, OriginY = top, Frame = frame, PxPerUnit = pxPerUnit, Rgba = new byte[w * h * 4] };
			var acc = new float[w * h * 4];
			var covered = new bool[w * h];
			var uv = new float[w * h * 2];
			foreach (var s in shown)
			{
				Array.Clear(covered);
				MagnifierModel.Vertex[] tris = s.P.Tris;
				for (int i = 0; i + 2 < tris.Length; i += 3)
					Cover(pic, tris[i], tris[i + 1], tris[i + 2], covered, uv);
				for (int q = 0; q < covered.Length; q++)
				{
					if (!covered[q])
						continue;
					float cr = s.R, cg = s.G, cb = s.B, ca = s.A;
					if (s.P.Textured)
					{
						Sample(s.P, s.T, uv[2 * q], uv[2 * q + 1], out float tr, out float tg, out float tb, out float ta);
						if (s.P.ColorMap == MapModulate) { cr *= tr; cg *= tg; cb *= tb; }
						else if (s.P.ColorMap == MapReplace) { cr = tr; cg = tg; cb = tb; }
						if (s.P.AlphaMap == MapModulate) ca *= ta;
						else if (s.P.AlphaMap == MapReplace) ca = ta;
					}
					ca = Math.Clamp(ca, 0f, 1f);
					if (ca <= 0f)
						continue;
					int o = 4 * q;   // XLU: source alpha over what is already there (premultiplied)
					acc[o] = cr * ca + acc[o] * (1f - ca);
					acc[o + 1] = cg * ca + acc[o + 1] * (1f - ca);
					acc[o + 2] = cb * ca + acc[o + 2] * (1f - ca);
					acc[o + 3] = ca + acc[o + 3] * (1f - ca);
				}
			}
			for (int i = 0; i < acc.Length; i++)
				pic.Rgba[i] = (byte)Math.Clamp((int)MathF.Round(acc[i] * 255f), 0, 255);
			return pic;
		}

		/// <summary>Marks the pixels whose centre lies in the triangle (either winding) and keeps their texture coordinates.</summary>
		private static void Cover(Picture pic, in MagnifierModel.Vertex a, in MagnifierModel.Vertex b, in MagnifierModel.Vertex c, bool[] covered, float[] uv)
		{
			float k = pic.PxPerUnit;
			float ax = pic.OriginX + a.X * k, ay = pic.OriginY - a.Y * k;
			float bx = pic.OriginX + b.X * k, by = pic.OriginY - b.Y * k;
			float cx = pic.OriginX + c.X * k, cy = pic.OriginY - c.Y * k;
			float area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
			if (MathF.Abs(area) < 1e-6f)
				return;
			int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx)))), x1 = Math.Min(pic.W - 1, (int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx))));
			int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy)))), y1 = Math.Min(pic.H - 1, (int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy))));
			for (int y = y0; y <= y1; y++)
			{
				float py = y + 0.5f;
				for (int x = x0; x <= x1; x++)
				{
					int q = y * pic.W + x;
					if (covered[q])
						continue;
					float px = x + 0.5f;
					float w0 = ((bx - px) * (cy - py) - (cx - px) * (by - py)) / area;
					float w1 = ((cx - px) * (ay - py) - (ax - px) * (cy - py)) / area;
					float w2 = 1f - w0 - w1;
					if (w0 < -1e-5f || w1 < -1e-5f || w2 < -1e-5f)
						continue;
					covered[q] = true;
					uv[2 * q] = w0 * a.U + w1 * b.U + w2 * c.U;
					uv[2 * q + 1] = w0 * a.V + w1 * b.V + w2 * c.V;
				}
			}
		}

		/// <summary>The texture at (u, v) after the texture matrix, GX_LINEAR (each channel filtered on its own) or GX_NEAR.</summary>
		private static void Sample(Part p, Image t, float u, float v, out float r, out float g, out float b, out float a)
		{
			float uu = (u - p.Tu) * p.Su, vv = (v - p.Tv) * p.Sv;
			r = g = b = a = 0f;
			if (p.MagFilter == 0)
			{
				int o = (Wrap((int)MathF.Floor(vv * t.H), t.H, p.WrapT) * t.W + Wrap((int)MathF.Floor(uu * t.W), t.W, p.WrapS)) * 4;
				r = t.Rgba[o] / 255f; g = t.Rgba[o + 1] / 255f; b = t.Rgba[o + 2] / 255f; a = t.Rgba[o + 3] / 255f;
				return;
			}
			float x = uu * t.W - 0.5f, y = vv * t.H - 0.5f;
			int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
			float fx = x - ix, fy = y - iy;
			for (int n = 0; n < 4; n++)
			{
				int xi = Wrap(ix + (n & 1), t.W, p.WrapS), yi = Wrap(iy + (n >> 1), t.H, p.WrapT);
				float wgt = ((n & 1) == 0 ? 1f - fx : fx) * ((n >> 1) == 0 ? 1f - fy : fy);
				int o = (yi * t.W + xi) * 4;
				r += t.Rgba[o] / 255f * wgt;
				g += t.Rgba[o + 1] / 255f * wgt;
				b += t.Rgba[o + 2] / 255f * wgt;
				a += t.Rgba[o + 3] / 255f * wgt;
			}
		}

		/// <summary>GX_CLAMP 0, GX_REPEAT 1, GX_MIRROR 2.</summary>
		private static int Wrap(int i, int n, int mode)
		{
			if (mode == 1)
				return ((i % n) + n) % n;
			if (mode == 2)
			{
				int p = ((i % (2 * n)) + 2 * n) % (2 * n);
				return p < n ? p : 2 * n - 1 - p;
			}
			return Math.Clamp(i, 0, n - 1);
		}

		// ------------------------------------------------------------------------------------------------- the fighter's height

		private static readonly Dictionary<string, (float Height, string Why)> Heights = new();

		/// <summary>
		/// ftLib_GetNameTagHeight: name_tag_height, ftCo_DatAttrs +0xFC (ftData +0 -> attributes) of the USER'S OWN Pl{code}.dat,
		/// cached per path; NaN + why when unreadable. The run-time copy only differs from the file under a size change
		/// (ftchangeparam.c: a Super / Poison Mushroom), which the engine does not report.
		/// </summary>
		public static float NameTagHeight(string filesDir, string code, out string why)
		{
			string path = Path.Combine(filesDir ?? "", $"Pl{code}.dat");
			lock (Heights)
			{
				if (Heights.TryGetValue(path, out var hit))
				{
					why = hit.Why;
					return hit.Height;
				}
			}
			float h = float.NaN;
			why = null;
			try
			{
				if (!File.Exists(path))
					why = $"no {Path.GetFileName(path)} in {filesDir}";
				else
				{
					var r = new MagnifierModel.Reader(File.ReadAllBytes(path));
					uint ft = r.Symbol("ftData", prefix: true);
					float v = r.F32(r.U32(ft, 0), 0xFC);
					if (float.IsFinite(v) && v > 0f && v < 200f)
						h = v;
					else
						why = $"{Path.GetFileName(path)}: name tag height {v}";
				}
			}
			catch (Exception e)
			{
				why = $"{Path.GetFileName(path)}: {e.GetType().Name}: {e.Message}";
			}
			lock (Heights)
				Heights[path] = (h, why);
			return h;
		}

		// ------------------------------------------------------------------------------------------------- the key streams

		/// <summary>
		/// One animation track (HSD_FObjDesc), evaluated as sysdolphin's fobj.c does on a first play: HSD_FObjReqAnim at the frame
		/// (time = startframe + frame), then HSD_FObjInterpretAnim with rate 0 (HSD_AObjInterpretAnim's AOBJ_FIRST_PLAY), the
		/// same state machine, key parsers (little-endian values, packed counts, 7-bit waits) and interpolations (CON, LIN, SPL0,
		/// SPL, SLP, KEY; splGetHelmite). False when the track gives no value at that frame.
		/// </summary>
		internal sealed class Track
		{
			public int Type;
			public float StartFrame;
			public byte FracValue, FracSlope;
			public byte[] Data;

			public bool Eval(float frame, out float value)
			{
				value = 0f;
				byte[] d = Data;
				int ad = 0, op = 0, opIntrp = 0, flags = 0, nbPack = 0;
				float time = StartFrame + frame, fterm = 0f, p0 = 0f, p1 = 0f, d0 = 0f, d1 = 0f;
				bool updated = false;
				float result = 0f;

				byte Next()
				{
					if (ad >= d.Length) throw Bad("animation track read past its end");
					return d[ad++];
				}
				float ParseFloat(byte frac)
				{
					if (frac == 0)   // HSD_A_FRAC_FLOAT
						return BitConverter.Int32BitsToSingle(Next() | Next() << 8 | Next() << 16 | Next() << 24);
					float denom = 1 << (frac & 0x1F);
					switch (frac & 0xE0)
					{
						case 0x60: return (sbyte)Next() / denom;            // S8
						case 0x80: return Next() / denom;                   // U8
						case 0x20: return (short)(Next() | Next() << 8) / denom;   // S16
						case 0x40: return (ushort)(Next() | Next() << 8) / denom;  // U16
						default: return 0f;
					}
				}
				int PackInfo()
				{
					int b = Next(), nb = ((b >> 4) & 7) + 1, shift = 3;
					if ((b & 0x80) == 0) return nb;
					do
					{
						b = Next();
						nb += (b & 0x7F) << shift;
						shift += 7;
					} while ((b & 0x80) != 0 && shift < 32);
					return nb;
				}
				int Wait()
				{
					int w = 0, shift = 0, b;
					do
					{
						b = Next();
						w |= (b & 0x7F) << shift;
						shift += 7;
					} while ((b & 0x80) != 0 && shift < 32);
					return w;
				}
				void Launch()
				{
					if ((flags & 0x40) == 0) return;
					opIntrp = op;
					flags = (flags & ~0x40) | 0x80;
					p0 = p1;
				}
				void Update()
				{
					switch (opIntrp)
					{
						case 6:   // KEY
							if ((flags & 0x80) == 0) return;
							result = p0;
							flags &= ~0x80;
							break;
						case 1:   // CON
							result = time >= fterm ? p1 : p0;
							break;
						case 2:   // LIN
							if ((flags & 0x20) != 0)
							{
								flags &= ~0x20;
								if (fterm != 0f) d0 = (p1 - p0) / fterm;
								else { d0 = 0f; p0 = p1; }
							}
							result = d0 * time + p0;
							break;
						case 3: case 4: case 5:   // SPL0, SPL, SLP
							result = fterm != 0f ? Hermite(1f / fterm, time, p0, p1, d0, d1) : p1;
							break;
						default:
							return;
					}
					updated = true;
				}
				int LoadData(int st)
				{
					if (ad >= d.Length) return 6;
					opIntrp = op;
					if (nbPack == 0)
					{
						op = d[ad] & 0xF;
						nbPack = PackInfo();
					}
					nbPack--;
					int done = st == 1 ? 3 : 4;
					switch (op)
					{
						case 1: case 2:   // CON, LIN
							p0 = p1;
							p1 = ParseFloat(FracValue);
							if (opIntrp != 5) { d0 = d1; d1 = 0f; }
							return done;
						case 3:           // SPL0
							p0 = p1; d0 = d1;
							p1 = ParseFloat(FracValue);
							d1 = 0f;
							return done;
						case 4:           // SPL
							p0 = p1;
							p1 = ParseFloat(FracValue);
							d0 = d1;
							d1 = ParseFloat(FracSlope);
							return done;
						case 5:           // SLP
							d0 = d1;
							d1 = ParseFloat(FracSlope);
							return st;
						case 6:           // KEY
							Launch();
							p1 = ParseFloat(FracValue);
							flags |= 0x40;
							return done;
						default:
							return 0;
					}
				}

				if (d == null || d.Length == 0 || time < 0f)
					return false;
				int state = 1;
				float ft = 0f;
				for (int guard = 0; guard < 1 << 20; guard++)
				{
					switch (state)
					{
						case 6:
							time += ft;
							Launch();
							Update();
							value = result;
							return updated;
						case 1:
						case 2:
							state = LoadData(state);
							break;
						case 3:
							if ((flags & 0x80) != 0) Update();
							if (ad >= d.Length) { state = 6; break; }
							fterm = Wait();
							flags |= 0x20;
							state = 2;
							break;
						case 4:
							if (fterm <= time)
							{
								state = 3;
								ft = fterm;
								time -= fterm;
								break;
							}
							Update();
							value = result;
							return updated;
						default:
							value = result;
							return updated;
					}
				}
				throw Bad("animation track does not end");
			}

			/// <summary>spline.c splGetHelmite.</summary>
			private static float Hermite(float fterm, float time, float p0, float p1, float d0, float d1)
			{
				float t2 = time * time, tt = fterm * fterm, t2T = t2 * fterm, t3T2 = tt * (t2 * time);
				float a = 2f * t3T2 * fterm, b = 3f * t2 * tt;
				return d1 * (t3T2 - t2T) + (d0 * (time + ((t3T2 - t2T) - t2T)) + (p0 * (1f + (a - b)) + p1 * (-a + b)));
			}
		}
	}

	/// <summary>
	/// Which frame of the tag model a player gets, where its root goes and how big it is.
	/// The frame table and the screen height are read from player_tag.json (tools/hud_convert, from the player's DOL).
	/// A missing file uses frame 0, no anchor drop and scale 0. Pure.
	/// </summary>
	public static class PlayerTagMath
	{
		static readonly float[,] Frames = LoadFrames();
		static readonly TagDisc Tag = TagDisc.Load();

		/// <summary>The grey "CP" every CPU gets outside teams, from player_tag.json. Zero when that key was not written.</summary>
		public static float CpuFrame => Tag.CpuFrame;

		/// <summary>
		/// un_802FC9B4(slot, team, is_teams, slot_type) for a player without a name tag: outside teams a human gets his port's
		/// own colour (P1 red 0, P2 blue 5, P3 yellow 10, P4 green 15) and a CPU the grey "CP" (18); in teams a human his port's
		/// label in the team's colour and a CPU "CP" in the team's colour. The teammate-CPU heart (gm_8016B258 / gm_8016B0E8,
		/// modes the mod does not have) is never taken.
		/// </summary>
		public static float Frame(int padPort, int team, bool teams, bool cpu)
		{
			int p = Math.Clamp(padPort, 0, 3);
			if (teams)
			{
				int t = Math.Clamp(team, 0, 4);
				return cpu ? Frames[4, t] : Frames[p, t];
			}
			return cpu ? CpuFrame : Frames[p, 3];
		}

		/// <summary>The tag's root: the fighter plus name_tag_height, minus the drop in player_tag.json (0 when that key is absent).</summary>
		public static float AnchorY(float posY, float nameTagHeight) => posY + nameTagHeight - Tag.AnchorDrop;

		/// <summary>Model scale and the ortho camera height, from player_tag.json. Zero when they were not measured.</summary>
		public static float ModelScale => Tag.ModelScale;
		public static float ScreenHeight => Tag.ScreenHeight;

		/// <summary>Pixels per model unit for a game area <paramref name="viewHeightPx"/> pixels high. Zero when the screen height was not measured.</summary>
		public static float PxPerUnit(float viewHeightPx)
		{
			if (!(ScreenHeight > 0f))
				return 0f;
			return ModelScale * viewHeightPx / ScreenHeight;
		}

		/// <summary>
		/// PlayerTagSystem.DrawTag's placement: a picture of <paramref name="w"/> x <paramref name="h"/> with the model's root at
		/// its pixel corner (<paramref name="originX"/>, <paramref name="originY"/>), the root on the pixel corner nearest
		/// (<paramref name="rootX"/>, <paramref name="rootY"/>), texel for texel, cut to the game area (ax, ay, aw, ah). Out: the
		/// destination's corner (dx, dy), the source's (sx, sy) and the size both share. False when nothing of it is inside.
		/// </summary>
		public static bool Place(double rootX, double rootY, int originX, int originY, int w, int h, int ax, int ay, int aw, int ah,
			out int dx, out int dy, out int sx, out int sy, out int cw, out int ch)
		{
			dx = dy = sx = sy = cw = ch = 0;
			if (!double.IsFinite(rootX) || !double.IsFinite(rootY) || Math.Abs(rootX) > 1e6 || Math.Abs(rootY) > 1e6)
				return false;
			int x0 = (int)Math.Round(rootX) - originX, y0 = (int)Math.Round(rootY) - originY;
			int left = Math.Max(x0, ax), top = Math.Max(y0, ay), right = Math.Min(x0 + w, ax + aw), bottom = Math.Min(y0 + h, ay + ah);
			if (right <= left || bottom <= top)
				return false;
			dx = left; dy = top; sx = left - x0; sy = top - y0; cw = right - left; ch = bottom - top;
			return true;
		}

		/// <summary>25 frames, row-major port 0..4 by team 0..4. A missing or short array is all zeros.</summary>
		static float[,] LoadFrames()
		{
			var table = new float[5, 5];
			if (!DiscData.TryJson("hud", "player_tag.json", out JsonElement root))
				return table;
			float[] a = DiscData.Nums(root, "frames");
			if (a == null || a.Length != 25)
				return table;
			for (int i = 0; i < 25; i++)
				table[i / 5, i % 5] = a[i];
			return table;
		}

		sealed class TagDisc
		{
			public float CpuFrame, AnchorDrop, ModelScale, ScreenHeight;

			public static TagDisc Load()
			{
				var t = new TagDisc();
				if (!DiscData.TryJson("hud", "player_tag.json", out JsonElement root))
					return t;
				t.ScreenHeight = DiscData.Num(root, 0f, "screen_h");
				t.ModelScale = DiscData.Num(root, 0f, "model_scale");
				t.AnchorDrop = DiscData.Num(root, 0f, "anchor_drop");
				t.CpuFrame = DiscData.Num(root, 0f, "cpu_frame");
				return t;
			}
		}
	}

	/// <summary>
	/// N10 R2: what PlayerTagSystem looks up for every tag of every frame, so that nothing is allocated once each fighter and
	/// each label has been drawn once: the name tag height of every fighter kind of ONE files folder (its Pl??.dat read the first
	/// time; a failure is remembered and reported once) and one picture per frame of the model at ONE density (made once by
	/// <c>upload</c>; a frame that shows nothing is remembered; a new density hands every picture to <c>drop</c> first). Looked up
	/// by int, never through a string. Terraria-free: the synthetic test counts its allocations.
	/// </summary>
	public sealed class PlayerTagCache<T> where T : class
	{
		public struct Picture
		{
			public T Image;
			public int OriginX, OriginY, W, H;
		}

		public readonly PlayerTagModel Model;
		public readonly string FilesDir;
		private readonly string[] _codes;
		private readonly float[] _height;
		private readonly byte[] _heightState;   // 0 not read yet, 1 read, 2 unreadable (reported)
		/// <summary>N10 R3: one "reported" flag per unknown fighter kind 0..255; any kind outside that range shares the last one.</summary>
		private readonly bool[] _unknownKindReported = new bool[257];
		private readonly Dictionary<int, Picture> _pictures = new();
		private readonly HashSet<int> _empty = new();
		private float _ppu = float.NaN;

		public PlayerTagCache(PlayerTagModel model, string filesDir, string[] codeByFighterKind)
		{
			Model = model;
			FilesDir = filesDir;
			_codes = codeByFighterKind ?? Array.Empty<string>();
			_height = new float[_codes.Length];
			_heightState = new byte[_codes.Length];
		}

		/// <summary>The name tag height of fighter kind <paramref name="fighterKind"/>. False when it has none;
		/// <paramref name="report"/> says why the first time only (null otherwise).</summary>
		public bool TryHeight(int fighterKind, out float height, out string report)
		{
			report = null;
			height = float.NaN;
			if (fighterKind < 0 || fighterKind >= _codes.Length || _codes[fighterKind] == null)
			{
				int flag = fighterKind >= 0 && fighterKind < 256 ? fighterKind : 256;
				if (!_unknownKindReported[flag])
				{
					_unknownKindReported[flag] = true;
					report = $"fighter kind {fighterKind} has no Pl??.dat code: no tag for it";
				}
				return false;
			}
			if (_heightState[fighterKind] == 1)
			{
				height = _height[fighterKind];
				return true;
			}
			if (_heightState[fighterKind] == 2)
				return false;
			float h = PlayerTagModel.NameTagHeight(FilesDir, _codes[fighterKind], out string why);
			if (float.IsFinite(h))
			{
				_height[fighterKind] = height = h;
				_heightState[fighterKind] = 1;
				return true;
			}
			_heightState[fighterKind] = 2;
			report = $"Pl{_codes[fighterKind]}.dat's name tag height is not readable ({why}): no tag for that fighter";
			return false;
		}

		/// <summary>Frame <paramref name="frame"/> of the model at <paramref name="ppu"/> pixels per unit. False when it shows
		/// nothing; <paramref name="report"/> says so the first time only (null otherwise).</summary>
		public bool TryPicture(float frame, float ppu, Func<PlayerTagModel.Picture, T> upload, Action<T> drop, out Picture picture, out string report, bool arrowOnly = false)
		{
			report = null;
			if (!(Math.Abs(ppu - _ppu) <= 1e-3f))
			{
				DropAll(drop);
				_ppu = ppu;
			}
			int key = (int)MathF.Round(frame * 4f) * 2 + (arrowOnly ? 1 : 0);
			if (_pictures.TryGetValue(key, out picture))
				return true;
			if (_empty.Contains(key))
				return false;
			PlayerTagModel.Picture p = Model.Bake(frame, ppu, arrowOnly);
			T image = p != null ? upload(p) : null;
			if (image == null)
			{
				_empty.Add(key);
				report = $"frame {frame} of the tag model shows nothing at {ppu:F2} px per unit: no tag";
				return false;
			}
			picture = new Picture { Image = image, OriginX = p.OriginX, OriginY = p.OriginY, W = p.W, H = p.H };
			_pictures[key] = picture;
			return true;
		}

		/// <summary>Every picture to <paramref name="drop"/>; they are made again on their next use.</summary>
		public void DropAll(Action<T> drop)
		{
			foreach (Picture p in _pictures.Values)
				if (p.Image != null)
					drop?.Invoke(p.Image);
			_pictures.Clear();
			_empty.Clear();
		}
	}
}
