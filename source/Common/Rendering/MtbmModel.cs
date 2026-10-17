// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>Position, normal, colour, UV: 36 B. BasicEffect reads COLOR0 only with VertexColorEnabled.</summary>
	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	public struct VertexPNCT : IVertexType
	{
		public Vector3 Position;
		public Vector3 Normal;
		public Color Color;
		public Vector2 Tex;

		public static readonly VertexDeclaration Declaration = new(
			new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
			new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
			new VertexElement(24, VertexElementFormat.Color, VertexElementUsage.Color, 0),
			new VertexElement(28, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0));

		VertexDeclaration IVertexType.VertexDeclaration => Declaration;
	}

	/// <summary>
	/// One extra texture of a material, drawn as one more pass over the base (docs/FIGHTERS_3D.md, "Materials").
	/// HSD combines the textures of a material in TEV stages (sysdolphin tobj.c TObjMakeTExp: out = d + lerp(a, b, c));
	/// FNA's BasicEffect has one texture, so every extra texture is a second draw of the same triangles with a blend
	/// state that does the same arithmetic: BLEND = lerp(prev, tex, blending), ALPHA_MASK = lerp(prev, tex, tex.a),
	/// MODULATE = prev x tex, ADD = prev + tex, REPLACE = tex. APPROXIMATE: the lighting of each pass is BasicEffect's.
	/// HSD applies a material's textures in three stages (mobj.c MObjMakeTExp): LIGHTMAP_DIFFUSE / AMBIENT ones BEFORE the
	/// lighting (Lit pass), LIGHTMAP_SPECULAR ones into the specular term (not drawn: this renderer has no specular), and
	/// LIGHTMAP_EXT ones AFTER the lighting (unlit pass). A texture with none of those bits is never applied.
	/// </summary>
	public sealed class MtbmLayer
	{
		public int Texture;                    // index in MtbmModel.Textures
		public bool Lit;                       // LIGHTMAP_DIFFUSE/AMBIENT stage (before the light); false = EXT (after it)
		public int Coord;                      // TOBJ coord: 0 UV, 1 REFLECTION (sphere-mapped from the skinned normal)
		public int ColorMap;                   // TOBJ COLORMAP (flags >> 16 & 0xF)
		public float Blending;                 // TObj blending (BLEND)
		public int WrapS, WrapT;
		public Vector2[] Uv;                   // UV coord only: tobj.c MakeTextureMtx (HsdMaterial.TexCoord)
		public int AlphaMap;                   // TOBJ ALPHAMAP (flags >> 20 & 0xF)
		public MtbmTObj TObj;                  // the TObj it comes from (agent:renderer-2: its live state, DrawState)
	}

	/// <summary>
	/// One TObj of a material as the file has it (agent:renderer-2, docs/ARTICLES_MODELS.md "Ronda 2 del renderer"): its
	/// position in the material's TObj list (= MtbFxMaterial.tex[Index] of mtb_read_draw_state for Index &lt; 2) and what
	/// tobj.c MakeTextureMtx / TObjMakeTExp read, so a MatAnim'ed TObj (translate / scale / rotate / blending / image) can be
	/// recomputed from the live values.
	/// </summary>
	public sealed class MtbmTObj
	{
		public int Index;                      // in the material's TObj list (the converter writes them in that order)
		public int Src;                        // GX texgen source: 4 TEX0 (raw UV set 0), 5 TEX1 (set 1)
		public int RepeatS, RepeatT, WrapS, WrapT, ColorMap, AlphaMap;
		public float ScaleS, ScaleT, TransS, TransT, RotZ, Blending;   // the file's values (scale as stored, not repeat / scale)
		public bool Diffuse;                   // LIGHTMAP_DIFFUSE / AMBIENT stage (before the light); else EXT (after it)
	}

	/// <summary>One DObj of the model file (= DLL model_index), with its static data and a CPU skinning buffer.</summary>
	public sealed class MtbmMesh
	{
		// MOBJ render flags (HSDRaw RENDER_MODE, sysdolphin mobj.h).
		public const uint RenderVertex = 1u << 1, RenderDiffuse = 1u << 2, RenderNoZUpdate = 1u << 29, RenderXlu = 1u << 30;
		public const int ColorMapAlphaMask = 1, ColorMapBlend = 3, ColorMapModulate = 4, ColorMapReplace = 5, ColorMapAdd = 7;
		// TOBJ lightmap bits (HSDRaw TOBJ_FLAGS, sysdolphin tobj.h).
		public const uint LightmapDiffuse = 1u << 4, LightmapSpecular = 1u << 5, LightmapAmbient = 1u << 6, LightmapExt = 1u << 7;

		public int Joint, SkinMode;
		public uint PobjFlags, RenderFlags, TexFlags;
		public Color Diffuse;
		public float Alpha = 1f;
		public int Texture = -1;               // base texture: index in MtbmModel.Textures, or -1 (untextured: material colour)
		public int BaseCoord;                  // 0 UV, 1 REFLECTION (sphere-mapped every frame)
		public bool BaseUnlit;                 // the base is a LIGHTMAP_EXT REPLACE texture: its colour, after (without) the light
		public int WrapS, WrapT;               // GX: 0 clamp, 1 repeat, 2 mirror
		public bool UseVertexColor;            // RENDER_VERTEX and a CLR0 that is not all white
		public bool Lit;                       // RENDER_DIFFUSE: lit by the channel; else the flat colour (Mr. Game & Watch)
		public bool Xlu, NoZUpdate;            // RENDER_XLU: drawn after the opaque meshes; RENDER_NO_ZUPDATE: no depth write
		public int PeType = -1, PeSrc, PeDst;  // the MObj's PE blend (GX_BM_*, GX_BL_* src/dst) when it has a PE desc; -1 none
		internal int BakeLayer = -1;           // the layer HsdMaterial.BakeModulate folds into the base texture at upload
		internal bool BakeBaseAlpha, BakeLayerColor, BakeLayerAlpha;
		internal bool ChainBaked;              // the base texture is such a bake (base x layer), not the base TObj's own image
		public MtbmLayer[] Layers = Array.Empty<MtbmLayer>();
		public MtbmTObj BaseTObj;              // the base texture's TObj (null: untextured)
		/// <summary>agent:renderer-2: the chain base + one layer whose layer modulates the ALPHA too, at its own coordinates
		/// (Peach's Toad spores): the BasicEffect passes cannot modulate an alpha already blended, so it is drawn in ONE pass
		/// by ModelTev (HSD's TEV chain in a shader).</summary>
		public bool Tev;
		/// <summary>The MObj's PE multiplies what is behind by the source colour (GX_BL_SRCCLR / INVSRCCLR as the destination
		/// factor: Fox's Illusion and Falco's Phantasm afterimages). ModelPainter adds a coverage pass (ModelTev, AlphaOut) so
		/// the RT composite multiplies Terraria's scene too.</summary>
		public bool DstColor;
		internal Vector2[] Raw0, Raw1;         // the raw texcoords (GX TEX0 / TEX1): live UVs of MatAnim'ed TObjs (DrawState)
		// This frame's draw state (DrawState.Apply; reset for a model drawn without it): material colour / alpha, the UVs and
		// images of MatAnim'ed TObjs. Per drawable copy (CloneForInstance clears them).
		internal bool LiveOn, LiveUvOn, LivePeOn, LiveRenderOn;
		internal uint LiveRenderFlags, LivePe0, LivePe1, LivePe2;
		internal bool[] LiveLayerUvOn;
		internal Vector3 LiveDiffuse;
		internal float LiveAlpha;
		internal Vector2[] LiveUv;
		internal Vector2[][] LiveLayerUv;
		internal Texture2D LiveTex;
		internal Texture2D[] LiveLayerTex;
		internal VertexPNCTT[] TevVerts;       // ModelTev's vertex buffer (two coordinate sets), per drawable copy
		internal bool UvWasLive;               // Skinned's coordinates hold live UVs (ModelPainter puts the file's back)
		public float[] Pos, Nrm;               // bind model space (MTBM rule: one skinning formula for all meshes)
		public byte[] Joints;                  // 8 per vertex
		public float[] Weights;                // 8 per vertex, normalised
		public Vector2[] Uv;                   // base: tobj.c MakeTextureMtx (HsdMaterial.TexCoord)
		public Color[] Colors;
		public short[] Indices16;
		public int[] Indices32;
		public int VertexCount, TriangleCount;
		public VertexPNCT[] Skinned;           // reused every frame; FNA copies user primitives at the draw call

		/// <summary>The texture coordinates in Skinned change between passes or frames (sphere maps, extra layers).</summary>
		public bool DynamicUv => BaseCoord == 1 || Layers.Length > 0;

		/// <summary>A copy that shares every array but owns its skinning buffer (agent:grapple-links: the links of one chain
		/// use the same model several times in one view, and Skin writes into Skinned).</summary>
		internal MtbmMesh CloneForInstance()
		{
			var c = (MtbmMesh)MemberwiseClone();
			c.LivePeOn = c.LiveRenderOn = false; c.LiveLayerUvOn = null;
			c.LiveOn = c.LiveUvOn = c.UvWasLive = false; c.LiveUv = null; c.LiveLayerUv = null; c.LiveTex = null; c.LiveLayerTex = null; c.TevVerts = null;
			c.Skinned = new VertexPNCT[VertexCount];
			for (int v = 0; v < VertexCount; v++) { c.Skinned[v].Tex = Uv[v]; c.Skinned[v].Color = Colors[v]; }
			return c;
		}
	}

	/// <summary>
	/// Reader for MTBM v1 (tools/model_convert/Program.cs header is the reference): the user's own Melee models,
	/// converted on their PC into a private folder (the data-root models folder, &lt;Xx&gt;\), never inside the mod.
	/// Textures are PNG files next to the model and become Texture2D here (main thread only).
	/// </summary>
	public sealed class MtbmModel : IDisposable
	{
		public const uint Magic = 0x4D42544D;
		public string Path;
		public int Source;                     // 0 fighter body, 1 article, 2 attached (Kirby's copy hats: KirbyCopyModels)
		public uint HiddenMask;                // source 2: bit i = mesh i is hidden in Melee's normal draw (header reserved)
		public int[] Parent;
		public uint[] JointFlags;              // HSD JOBJ flags per joint (billboards: HsdMaterial.Billboard)
		public bool AnyBillboard;
		public float[][] Ibm;                  // 12 floats per joint, 3x4 row-major (p' = M * [x y z 1])
		public MtbmMesh[] Meshes;
		public Texture2D[] Textures;
		public string[] TextureNames;
		public float BindRadius;               // max |vertex| in bind space: item view sizing
		public double ParseMs, TextureMs;      // the load: file read + parse, then PNG decode + GPU upload
		public long CpuBytes, GpuBytes;        // what it keeps: managed arrays (approx.) and textures (w x h x 4, no mips)

		public int JointCount => Parent.Length;

		private struct TexRef
		{
			public int Q, RepS, RepT;
			public float Sx, Sy, Rz;
			public int Tex, Coord, ColorMap, Src, WrapS, WrapT;
			public bool Diffuse, Ext;          // the stage: LIGHTMAP_DIFFUSE/AMBIENT, or LIGHTMAP_EXT
			public uint Flags;
			public float Us, Vs, Tx, Ty, Blending;
			public int AlphaMap => (int)((Flags >> 20) & 0xF);
		}

		public static MtbmModel Load(string path, GraphicsDevice gd)
		{
			long tStart = System.Diagnostics.Stopwatch.GetTimestamp();
			byte[] b = File.ReadAllBytes(path);
			var r = new BinaryReader(new MemoryStream(b));
			if (r.ReadUInt32() != Magic) throw new InvalidDataException("not MTBM: " + path);
			uint ver = r.ReadUInt32(), vsize = r.ReadUInt32();
			if (ver != 1 || vsize != 84) throw new InvalidDataException($"MTBM v{ver} vertex {vsize}: expected v1 / 84");
			int nj = r.ReadInt32(), nm = r.ReadInt32(), nt = r.ReadInt32();
			var m = new MtbmModel { Path = path, Source = r.ReadInt32() };
			m.HiddenMask = r.ReadUInt32();
			m.Parent = new int[nj];
			m.JointFlags = new uint[nj];
			m.Ibm = new float[nj][];
			for (int j = 0; j < nj; j++)
			{
				m.Parent[j] = r.ReadInt32();
				m.JointFlags[j] = r.ReadUInt32();
				m.AnyBillboard |= (m.JointFlags[j] & HsdMaterial.JobjBillboardField) != 0;
				r.ReadUInt32(); r.ReadUInt32();                     // flags, reserved
				for (int k = 0; k < 12; k++) r.ReadSingle();       // bind (unused: the DLL gives the world matrices)
				var ibm = new float[12];
				for (int k = 0; k < 12; k++) ibm[k] = r.ReadSingle();
				m.Ibm[j] = ibm;
			}
			m.TextureNames = new string[nt];
			m.Textures = new Texture2D[nt];
			for (int t = 0; t < nt; t++)
			{
				int len = r.ReadUInt16();
				m.TextureNames[t] = Encoding.UTF8.GetString(r.ReadBytes(len));
				r.ReadUInt16(); r.ReadUInt16();
			}
			m.Meshes = new MtbmMesh[nm];
			float rad2 = 0f;
			var refs = new List<TexRef>(4);
			for (int i = 0; i < nm; i++)
			{
				var me = new MtbmMesh { Joint = r.ReadInt32(), PobjFlags = r.ReadUInt32(), SkinMode = r.ReadInt32() };
				r.ReadInt32(); r.ReadInt32();                       // right_x, right_j
				for (int k = 0; k < 12; k++) r.ReadSingle();       // right_bind
				me.RenderFlags = r.ReadUInt32();
				r.ReadBytes(4);                                     // ambient
				byte[] dif = r.ReadBytes(4);
				me.Diffuse = new Color(dif[0], dif[1], dif[2], dif[3]);
				r.ReadBytes(4);                                     // specular
				me.Alpha = r.ReadSingle();
				r.ReadSingle();                                     // shininess
				uint hasPe = r.ReadUInt32();
				byte[] pe = r.ReadBytes(12);                        // flags, ref0, ref1, dst_alpha, type, src, dst, op, ...
				if (hasPe != 0) { me.PeType = pe[4]; me.PeSrc = pe[5]; me.PeDst = pe[6]; }
				me.Lit = (me.RenderFlags & MtbmMesh.RenderDiffuse) != 0;
				me.Xlu = (me.RenderFlags & MtbmMesh.RenderXlu) != 0;
				me.NoZUpdate = (me.RenderFlags & MtbmMesh.RenderNoZUpdate) != 0;
				int ntex = r.ReadInt32();
				refs.Clear();
				for (int q = 0; q < 4; q++)
				{
					int ti = r.ReadInt32(); uint tfl = r.ReadUInt32(); int src = r.ReadInt32();
					int ws = r.ReadInt32(), wt = r.ReadInt32();
					byte reps = r.ReadByte(), rept = r.ReadByte(); r.ReadUInt16();
					float qsx = r.ReadSingle(), qsy = r.ReadSingle(), qtx = r.ReadSingle(), qty = r.ReadSingle();
					float qrz = r.ReadSingle(); float blend = r.ReadSingle(); r.ReadUInt32(); // rz, blending, mag_filter
					if (q >= ntex || ti < 0 || ti >= nt) continue;
					int coord = (int)(tfl & 0xF);
					if (coord > 1) continue;                        // highlight, shadow, toon, gradation: not drawn
					bool dstage = (tfl & (MtbmMesh.LightmapDiffuse | MtbmMesh.LightmapAmbient)) != 0, estage = (tfl & MtbmMesh.LightmapExt) != 0;
					if (!dstage && !estage) continue;               // specular maps (and textures of no stage): not colour
					refs.Add(new TexRef
					{
						Q = q, RepS = reps, RepT = rept, Sx = qsx, Sy = qsy, Rz = qrz,
						Diffuse = dstage, Ext = !dstage && estage,
						Tex = ti, Flags = tfl, Coord = coord, ColorMap = (int)((tfl >> 16) & 0xF), Src = src, WrapS = ws, WrapT = wt,
						Us = qsx != 0 ? reps / qsx : 1f, Vs = qsy != 0 ? rept / qsy : 1f, Tx = qtx, Ty = qty, Blending = blend,
					});
				}
				// Base texture: the first DIFFUSE/AMBIENT-stage texture (before the light). Without one, the first EXT-stage
				// texture when it fully decides the colour (MODULATE: lit material x texture; REPLACE: the texture, unlit);
				// an EXT BLEND/ADD/ALPHA_MASK first texture leaves the base as the lit material colour and becomes a pass.
				// Every other texture is an extra pass, in TObj order (diffuse stage first, then EXT), as HSD's TEV chain.
				var dref = Enumerable.Range(0, refs.Count).Where(q => refs[q].Diffuse).ToList();
				var eref = Enumerable.Range(0, refs.Count).Where(q => refs[q].Ext).ToList();
				int baseRef = -1;
				if (dref.Count > 0) baseRef = dref[0];
				else if (eref.Count > 0 && (refs[eref[0]].ColorMap == MtbmMesh.ColorMapModulate || refs[eref[0]].ColorMap == MtbmMesh.ColorMapReplace))
				{
					baseRef = eref[0];
					me.BaseUnlit = refs[eref[0]].ColorMap == MtbmMesh.ColorMapReplace;
				}
				var layerRefs = new List<TexRef>();
				foreach (int q in dref.Concat(eref))
				{
					if (q == baseRef) continue;
					TexRef t = refs[q];
					int cm = t.ColorMap;
					if (cm == MtbmMesh.ColorMapAlphaMask || cm == MtbmMesh.ColorMapBlend || cm == MtbmMesh.ColorMapModulate
					    || cm == MtbmMesh.ColorMapReplace || cm == MtbmMesh.ColorMapAdd)
						layerRefs.Add(t);
				}
				TexRef br = baseRef >= 0 ? refs[baseRef] : default;
				if (baseRef >= 0)
				{
					me.Texture = br.Tex; me.TexFlags = br.Flags; me.WrapS = br.WrapS; me.WrapT = br.WrapT; me.BaseCoord = br.Coord;
				}
				int nv = r.ReadInt32(), ni = r.ReadInt32();
				me.VertexCount = nv;
				me.TriangleCount = ni / 3;
				me.Pos = new float[nv * 3]; me.Nrm = new float[nv * 3];
				me.Joints = new byte[nv * 8]; me.Weights = new float[nv * 8];
				me.Uv = new Vector2[nv]; me.Colors = new Color[nv];
				var raw0 = new Vector2[nv];
				var raw1 = new Vector2[nv];
				bool allWhite = true;
				for (int v = 0; v < nv; v++)
				{
					for (int k = 0; k < 3; k++) me.Pos[v * 3 + k] = r.ReadSingle();
					for (int k = 0; k < 3; k++) me.Nrm[v * 3 + k] = r.ReadSingle();
					raw0[v] = new Vector2(r.ReadSingle(), r.ReadSingle());
					raw1[v] = new Vector2(r.ReadSingle(), r.ReadSingle());
					byte[] c = r.ReadBytes(4);
					me.Colors[v] = new Color(c[0], c[1], c[2], c[3]);
					allWhite &= c[0] == 255 && c[1] == 255 && c[2] == 255 && c[3] == 255;
					for (int k = 0; k < 8; k++) me.Joints[v * 8 + k] = r.ReadByte();
					for (int k = 0; k < 8; k++) me.Weights[v * 8 + k] = r.ReadSingle();
					float x = me.Pos[v * 3], y = me.Pos[v * 3 + 1], z = me.Pos[v * 3 + 2];
					rad2 = Math.Max(rad2, x * x + y * y + z * z);
				}
				// HSD uses the vertex colour only with RENDER_VERTEX (mobj.c MObjMakeTExp: otherwise the material diffuse
				// constant). Mr. Game & Watch's meshes carry a CLR0 but are RENDER_CONSTANT: flat material colour.
				me.UseVertexColor = !allWhite && (me.RenderFlags & MtbmMesh.RenderVertex) != 0;
				if (baseRef >= 0 && br.Coord == 0) UvOf(br, raw0, raw1, me.Uv);
				me.Raw0 = raw0; me.Raw1 = raw1;
				if (baseRef >= 0) me.BaseTObj = TObjOf(br);
				var layers = new MtbmLayer[layerRefs.Count];
				for (int q = 0; q < layers.Length; q++)
				{
					TexRef t = layerRefs[q];
					layers[q] = new MtbmLayer { Texture = t.Tex, Lit = t.Diffuse, Coord = t.Coord, ColorMap = t.ColorMap, Blending = t.Blending, WrapS = t.WrapS, WrapT = t.WrapT, AlphaMap = t.AlphaMap, TObj = TObjOf(t) };
					if (t.Coord == 0) { layers[q].Uv = new Vector2[nv]; UvOf(t, raw0, raw1, layers[q].Uv); }
				}
				me.Layers = layers;
				// A base whose colour is the texture (BLEND 1.0 / REPLACE) and one MODULATE layer that also modulates the alpha
				// (Samus's grapple head and beam, Peach's Toad spores): the passes cannot modulate an alpha already blended,
				// so with the same coordinates in both stages the chain is baked into one texture at upload (GX gives the same).
				if (baseRef >= 0 && br.Coord == 0 && layers.Length == 1 && layers[0].Coord == 0 && layers[0].ColorMap == MtbmMesh.ColorMapModulate
				    && layers[0].AlphaMap == AlphaMapModulate && layers[0].WrapS == br.WrapS && layers[0].WrapT == br.WrapT
				    && (br.ColorMap == MtbmMesh.ColorMapReplace || (br.ColorMap == MtbmMesh.ColorMapBlend && br.Blending >= 0.999f))
				    && (br.AlphaMap == AlphaMapNone || br.AlphaMap == AlphaMapReplace || (br.AlphaMap == AlphaMapBlend && br.Blending >= 0.999f))
				    && SameUv(me.Uv, layers[0].Uv))
				{
					me.BakeLayer = 0; me.BakeBaseAlpha = br.AlphaMap != AlphaMapNone; me.BakeLayerColor = true; me.BakeLayerAlpha = true;
				}
				me.Tev = TevChain(me);
				me.DstColor = me.PeType == 1 && (me.PeDst == 2 || me.PeDst == 3);
				if (nv <= ushort.MaxValue)
				{
					me.Indices16 = new short[ni];
					for (int k = 0; k < ni; k++) me.Indices16[k] = unchecked((short)(ushort)r.ReadUInt32());
				}
				else
				{
					me.Indices32 = new int[ni];
					for (int k = 0; k < ni; k++) me.Indices32[k] = (int)r.ReadUInt32();
				}
				me.Skinned = new VertexPNCT[nv];
				for (int v = 0; v < nv; v++) { me.Skinned[v].Tex = me.Uv[v]; me.Skinned[v].Color = me.Colors[v]; }
				m.Meshes[i] = me;
			}
			if (r.BaseStream.Position != b.Length)
				throw new InvalidDataException($"MTBM: {b.Length - r.BaseStream.Position} trailing bytes in {path}");
			m.BindRadius = MathF.Sqrt(rad2);
			long cpu = (long)nj * 48;
			foreach (var me in m.Meshes)
			{
				cpu += (long)me.VertexCount * (12 + 12 + 8 + 32 + 8 + 4 + 36 + 16);   // pos, nrm, joints, weights, uv, colour, skinned, raw uv x2
				foreach (var l in me.Layers) if (l.Uv != null) cpu += (long)me.VertexCount * 8;
				cpu += me.Indices16 != null ? me.Indices16.Length * 2L : (me.Indices32?.Length ?? 0) * 4L;
			}
			m.CpuBytes = cpu;
			long tParsed = System.Diagnostics.Stopwatch.GetTimestamp();
			m.ParseMs = (tParsed - tStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

			if (gd != null)
			{
				// Only the textures a mesh uses are uploaded.
				var used = new HashSet<int>();
				foreach (var me in m.Meshes)
				{
					if (me.Texture >= 0) used.Add(me.Texture);
					foreach (var l in me.Layers) used.Add(l.Texture);
				}
				foreach (int t in used)
				{
					string file = KirbyCopyArticles.TexturePath(path, m.TextureNames[t].Replace('/', System.IO.Path.DirectorySeparatorChar));
					if (!File.Exists(file)) continue;
					using var fs = File.OpenRead(file);
					m.Textures[t] = Texture2D.FromStream(gd, fs);
				}
				BakeChains(m, gd);
				foreach (var me in m.Meshes)
				{
					if (me.Texture >= 0 && m.Textures[me.Texture] == null) { me.Texture = -1; me.BaseCoord = 0; me.BaseTObj = null; }
					if (me.Layers.Length > 0) me.Layers = Array.FindAll(me.Layers, l => m.Textures[l.Texture] != null);
					me.Tev = TevChain(me);   // after the bake (a baked chain has no layer left) and without missing textures
				}
				foreach (var t in m.Textures) if (t != null) m.GpuBytes += (long)t.Width * t.Height * 4;
			}
			m.TextureMs = (System.Diagnostics.Stopwatch.GetTimestamp() - tParsed) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
			return m;
		}

		private const int AlphaMapNone = 0, AlphaMapBlend = 2, AlphaMapModulate = 3, AlphaMapReplace = 4;

		/// <summary>GX texgen source 4 = TEX0, 5 = TEX1 (the only two the file keeps); then tobj.c MakeTextureMtx:
		/// (uv - T) * (repeat / scale), and t also minus scale / repeat with mirror wrap in T (HsdMaterial.TexCoord). The
		/// old rule (uv * repeat / scale - T) split mirrored textures (Samus's charge shot) and clamped scaled ones (eyes).</summary>
		private static void UvOf(in TexRef t, Vector2[] raw0, Vector2[] raw1, Vector2[] dst)
		{
			Vector2[] src = t.Src == 5 ? raw1 : raw0;
			for (int v = 0; v < dst.Length; v++)
			{
				HsdMaterial.TexCoord(src[v].X, src[v].Y, t.Us, t.Vs, t.Tx, t.Ty, t.WrapT, out float s, out float tt);
				dst[v] = new Vector2(s, tt);
			}
		}

		private static MtbmTObj TObjOf(in TexRef t) => new()
		{
			Index = t.Q, Src = t.Src, RepeatS = t.RepS, RepeatT = t.RepT, WrapS = t.WrapS, WrapT = t.WrapT, ColorMap = t.ColorMap,
			AlphaMap = t.AlphaMap, ScaleS = t.Sx, ScaleT = t.Sy, TransS = t.Tx, TransT = t.Ty, RotZ = t.Rz, Blending = t.Blending, Diffuse = t.Diffuse,
		};

		/// <summary>The chains ModelTev draws (Tev): a UV-mapped base and ONE UV-mapped layer that changes the alpha (its
		/// ALPHAMAP is not NONE) and is not baked: the passes keep the base pass's coverage, so only one pass can be right.</summary>
		private static bool TevChain(MtbmMesh me)
			=> me.BakeLayer < 0 && me.Texture >= 0 && me.BaseCoord == 0 && me.BaseTObj != null && me.Layers.Length == 1
			   && me.Layers[0].Coord == 0 && me.Layers[0].Uv != null && me.Layers[0].TObj != null && me.Layers[0].AlphaMap != AlphaMapNone;

		/// <summary>Images a MatAnim puts on a TObj (agent:renderer-2): &lt;model dir&gt;/tex/fnv/&lt;hash&gt;.png, written by the
		/// texanim exporter with the hash melee_core.dll publishes for a live TObj (MtbFxTex.image_hash). Null when that file
		/// does not exist (the TObj keeps the model's own texture). Shared by the drawable copies (Instance), disposed with
		/// the model.</summary>
		public Texture2D FnvTexture(GraphicsDevice gd, uint hash)
		{
			FnvTextures ??= new Dictionary<uint, Texture2D>();
			if (FnvTextures.TryGetValue(hash, out Texture2D t)) return t;
			t = null;
			try
			{
				string file = KirbyCopyArticles.TexturePath(Path, System.IO.Path.Combine("tex", "fnv", hash.ToString("x8") + ".png"));
				if (gd != null && File.Exists(file))
				{
					using var fs = File.OpenRead(file);
					t = Texture2D.FromStream(gd, fs);
					GpuBytes += (long)t.Width * t.Height * 4;
				}
			}
			catch (Exception)
			{
				t = null;   // unreadable: the model's own texture stays
			}
			FnvTextures[hash] = t;
			return t;
		}

		internal Dictionary<uint, Texture2D> FnvTextures;

		/// <summary>agent:n11-attack-colors: src with a TObj's colour TEV baked in (HsdMaterial.BakeTObjTevColor; the TEV words
		/// as MtbFxTex packs them, from the draw state). One texture per (image, TEV), shared by the drawable copies (the
		/// dictionary is created with the model, so Instance() shares it) and disposed with the model. Null (the caller keeps
		/// src) without a device, for a compare op, or past TevTextureCap distinct bakes (every article TEV of the game is
		/// static: one bake each).</summary>
		public Texture2D TevTexture(GraphicsDevice gd, Texture2D src, uint cin, uint ops, uint scale, uint konst, uint tev0, uint tev1)
		{
			if (gd == null || src == null || src.IsDisposed || src.Format != SurfaceFormat.Color) return null;
			var key = (src, cin, ops & 0x00FF00FFu, scale & 0x00FF00FFu, konst, tev0, tev1);
			if (TevTextures.TryGetValue(key, out Texture2D t)) return t;
			if (TevTextures.Count >= TevTextureCap) return null;
			var px = new byte[src.Width * src.Height * 4];
			src.GetData(px);
			var outPx = new byte[px.Length];
			if (HsdMaterial.BakeTObjTevColor(px, cin, ops, scale, konst, tev0, tev1, outPx))
			{
				t = new Texture2D(gd, src.Width, src.Height, false, SurfaceFormat.Color);
				t.SetData(outPx);
				GpuBytes += (long)t.Width * t.Height * 4;
			}
			TevTextures[key] = t;
			return t;
		}

		private const int TevTextureCap = 64;
		internal readonly Dictionary<(Texture2D, uint, uint, uint, uint, uint, uint), Texture2D> TevTextures = new();

		private static bool SameUv(Vector2[] a, Vector2[] b)
		{
			if (a == null || b == null || a.Length != b.Length) return false;
			for (int v = 0; v < a.Length; v++)
				if (MathF.Abs(a[v].X - b[v].X) > 1e-6f || MathF.Abs(a[v].Y - b[v].Y) > 1e-6f) return false;
			return true;
		}

		/// <summary>The baked chains (see BakeLayer): one new texture per (base, layer, alpha rule), appended to Textures; the
		/// mesh then has that texture as its base and no layer. Skipped (the passes stay) when a texture is missing or the
		/// two sizes differ.</summary>
		private static void BakeChains(MtbmModel m, GraphicsDevice gd)
		{
			Dictionary<(int, int, bool), int> made = null;
			foreach (var me in m.Meshes)
			{
				if (me.BakeLayer < 0 || me.Texture < 0 || me.BakeLayer >= me.Layers.Length) continue;
				int tb = me.Texture, tl = me.Layers[me.BakeLayer].Texture;
				Texture2D a = m.Textures[tb], l = m.Textures[tl];
				if (a == null || l == null || a.Width != l.Width || a.Height != l.Height) continue;
				made ??= new Dictionary<(int, int, bool), int>();
				var key = (tb, tl, me.BakeBaseAlpha);
				if (!made.TryGetValue(key, out int idx))
				{
					var pa = new byte[a.Width * a.Height * 4];
					var pl = new byte[pa.Length];
					var pd = new byte[pa.Length];
					a.GetData(pa);
					l.GetData(pl);
					HsdMaterial.BakeModulate(pa, pl, me.BakeBaseAlpha, me.BakeLayerColor, me.BakeLayerAlpha, pd);
					var t = new Texture2D(gd, a.Width, a.Height, false, SurfaceFormat.Color);
					t.SetData(pd);
					idx = m.Textures.Length;
					Array.Resize(ref m.Textures, idx + 1);
					Array.Resize(ref m.TextureNames, idx + 1);
					m.Textures[idx] = t;
					m.TextureNames[idx] = m.TextureNames[tb] + " x " + m.TextureNames[tl];
					made[key] = idx;
				}
				me.Texture = idx;
				me.ChainBaked = true;
				var rest = new List<MtbmLayer>(me.Layers);
				rest.RemoveAt(me.BakeLayer);
				me.Layers = rest.ToArray();
				me.BakeLayer = -1;
			}
		}

		/// <summary>True for a copy made by Instance(): it shares its source's textures and never disposes them.</summary>
		public bool SharesTextures;

		/// <summary>Another drawable copy of this model (same data and textures, its own skinning buffers): agent:grapple-links,
		/// for the chain links that use one model many times in one view. Drop the copies when the source is disposed.</summary>
		public MtbmModel Instance()
		{
			var m = (MtbmModel)MemberwiseClone();
			m.SharesTextures = true;
			m.Meshes = Array.ConvertAll(Meshes, me => me.CloneForInstance());
			return m;
		}

		public void Dispose()
		{
			if (Textures == null || SharesTextures) return;
			foreach (var t in Textures) t?.Dispose();
			Textures = null;
			if (FnvTextures != null) foreach (var t in FnvTextures.Values) t?.Dispose();
			FnvTextures = null;
			foreach (var t in TevTextures.Values) t?.Dispose();
			TevTextures.Clear();
		}
	}
}
