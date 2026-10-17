// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// What HSD's display reads besides the pose matrices (agent:renderer-2, docs/ARTICLES_MODELS.md "Ronda 2 del renderer"),
	/// from a snapshot of melee_core.dll's mtb_read_draw_state (MTB v2.21, NativeDrawState): per joint the joint's own rotate
	/// (displayfunc.c mkRBillBoardMtx turns a JOBJ_RBILLBOARD joint by jobj->rotate.z), per DObj the material the MatAnim left
	/// this frame (HSD_JObjAnimAll -> HSD_MObjAnim -> HSD_TObjAnim: diffuse, alpha, each TObj's translate / scale / rotate and
	/// image). The DLL runs the game's own animation code, so nothing here animates anything: it only copies what the engine
	/// has. Layout (mtb.h "draw state (v2.21)"): MtbDrawHeader (48 B), n_joints MtbDrawJoint (48 B), n_dobjs MtbFxMaterial
	/// (256 B), in the joint / DObj order of the same source's pose snapshot. Terraria-free (FNA types only), so an offline
	/// harness can link this file.
	/// </summary>
	public static class DrawState
	{
		public const uint Magic = 0x4442544D;               // 'M' 'T' 'B' 'D'
		public const int HeaderSize = 48, JointSize = 48, MaterialSize = 256, MaxTex = 2;
		private const uint FxmMaterial = 0x1, FxmPe = 0x2, FxtImage = 0x1, FxtTevColor = 1u << 30;   // TOBJ_TEVREG_ACTIVE_COLOR_TEV

		/// <summary>The snapshot in b (n bytes) is a draw state of the given tree size (the pose snapshot's joints / DObjs).</summary>
		public static bool Valid(byte[] b, int n, int joints, int dobjs)
		{
			if (b == null || n < HeaderSize || BitConverter.ToUInt32(b, 0) != Magic || BitConverter.ToUInt32(b, 4) != 1) return false;
			int hs = BitConverter.ToInt32(b, 8), js = BitConverter.ToInt32(b, 12), ds = BitConverter.ToInt32(b, 16);
			int nj = BitConverter.ToInt32(b, 36), nd = BitConverter.ToInt32(b, 40);
			return hs == HeaderSize && js == JointSize && ds == MaterialSize && nj == joints && nd == dobjs && n >= hs + nj * js + nd * ds;
		}

		public static int Joints(byte[] b) => BitConverter.ToInt32(b, 36);

		/// <summary>jobj->rotate.z of joint entry e (radians): what mkRBillBoardMtx turns an RBILLBOARD joint by.</summary>
		public static float RotZ(byte[] b, int e) => BitConverter.ToSingle(b, HeaderSize + e * JointSize + 8);

		private static int Mat(byte[] b, int d) => HeaderSize + Joints(b) * JointSize + d * MaterialSize;

		/// <summary>Resets the live state of every mesh (a model drawn without a draw state this frame shows the file's).</summary>
		public static void Clear(MtbmModel model)
		{
			foreach (MtbmMesh me in model.Meshes)
			{
				me.LiveOn = false; me.LiveUvOn = false; me.LivePeOn = false; me.LiveRenderOn = false; me.LiveTex = null;
				if (me.LiveLayerTex != null) Array.Clear(me.LiveLayerTex);
				if (me.LiveLayerUvOn != null) Array.Clear(me.LiveLayerUvOn);
			}
		}

		/// <summary>
		/// Applies this frame's materials to the meshes of a model whose DObjs map like an item's (pose DObj model_index, or the
		/// DObj index when it is -1: FighterRenderer.BuildSkin's item rule). meshOfDobj (optional) overrides that mapping: the
		/// accessory's InstanceMap. Returns how many meshes took a live material. itemKind (an item snapshot's kind, else -1):
		/// the few items whose diffuse the engine publishes wrongly get Melee's (KirbyCopyArticles.MeleeDiffuse).
		/// </summary>
		public static int Apply(GraphicsDevice gd, MtbmModel model, byte[] pose, byte[] ds, Func<int, int> meshOfDobj = null, int itemKind = -1)
		{
			Clear(model);
			int hs = BitConverter.ToInt32(pose, 8), nj = BitConverter.ToInt32(pose, 36), nd = BitConverter.ToInt32(pose, 40);
			int dob = hs + nj * 64, applied = 0;
			bool melee = KirbyCopyArticles.MeleeDiffuse(itemKind, out Vector3 meleeDiffuse);
			for (int d = 0; d < nd; d++)
			{
				int mi = meshOfDobj != null ? meshOfDobj(d) : BitConverter.ToInt32(pose, dob + d * 16 + 4);
				if (meshOfDobj == null && mi < 0) mi = d;
				if (mi < 0 || mi >= model.Meshes.Length) continue;
				ApplyMesh(gd, model, model.Meshes[mi], ds, Mat(ds, d));
				if (melee) model.Meshes[mi].LiveDiffuse = meleeDiffuse;
				applied++;
			}
			return applied;
		}

		/// <summary>One DObj's live material onto one mesh (MtbFxMaterial at offset o of ds).</summary>
		public static void ApplyMesh(GraphicsDevice gd, MtbmModel model, MtbmMesh me, byte[] ds, int o)
		{
			uint flags = BitConverter.ToUInt32(ds, o + 20);
			me.LiveOn = true;
			// v2.21 has no separate MObj flag: material/PE flags establish a readable live MObj.
			me.LiveRenderOn = (flags & (FxmMaterial | FxmPe)) != 0;
			me.LiveRenderFlags = BitConverter.ToUInt32(ds, o + 16);
			me.LivePeOn = (flags & FxmPe) != 0;
			me.LivePe0 = BitConverter.ToUInt32(ds, o + 40);
			me.LivePe1 = BitConverter.ToUInt32(ds, o + 44);
			me.LivePe2 = BitConverter.ToUInt32(ds, o + 48);
			if ((flags & FxmMaterial) != 0)
			{
				uint dif = BitConverter.ToUInt32(ds, o + 24);
				me.LiveDiffuse = new Vector3((dif & 0xFF) / 255f, ((dif >> 8) & 0xFF) / 255f, ((dif >> 16) & 0xFF) / 255f);
				me.LiveAlpha = BitConverter.ToSingle(ds, o + 36);
			}
			else
			{
				me.LiveDiffuse = me.Diffuse.ToVector3();
				me.LiveAlpha = me.Alpha;
			}
			int ntex = (int)Math.Min(BitConverter.ToUInt32(ds, o + 52), (uint)MaxTex);
			// the base: LiveUvOn says whether LiveUv is this frame's
			me.LiveUvOn = false;
			me.LiveTex = null;
			if (me.BaseTObj != null && me.BaseTObj.Index < ntex)
			{
				int t = o + 56 + me.BaseTObj.Index * 100;
				me.LiveUvOn = me.BaseCoord == 0 && LiveUv(me, me.BaseTObj, ds, t, ref me.LiveUv);
				me.LiveTex = LiveImage(gd, model, ds, t);
				// the TObj's own colour TEV on its image (a chain baked at upload is not the TObj's image: left as it was)
				if (me.LiveTex != null || !me.ChainBaked)
					me.LiveTex = TevImage(gd, model, me.LiveTex ?? (me.Texture >= 0 ? model.Textures[me.Texture] : null), ds, t) ?? me.LiveTex;
			}
			// the layers
			int nl = me.Layers.Length;
			if (nl > 0)
			{
				if (me.LiveLayerUv == null || me.LiveLayerUv.Length != nl) me.LiveLayerUv = new Vector2[nl][];
				if (me.LiveLayerUvOn == null || me.LiveLayerUvOn.Length != nl) me.LiveLayerUvOn = new bool[nl];
				if (me.LiveLayerTex == null || me.LiveLayerTex.Length != nl) me.LiveLayerTex = new Texture2D[nl];
				for (int l = 0; l < nl; l++)
				{
					MtbmLayer L = me.Layers[l];
					me.LiveLayerTex[l] = null;
					Vector2[] luv = me.LiveLayerUv[l];
					// Keep the buffer; image animation is independent of transform animation (TObjUpdateFunc).
					me.LiveLayerUvOn[l] = false;
					if (L.TObj == null || L.TObj.Index >= ntex) continue;
					me.LiveLayerUvOn[l] = L.Coord == 0 && LiveUv(me, L.TObj, ds, o + 56 + L.TObj.Index * 100, ref luv);
					me.LiveLayerUv[l] = luv;
					me.LiveLayerTex[l] = LiveImage(gd, model, ds, o + 56 + L.TObj.Index * 100);
					me.LiveLayerTex[l] = TevImage(gd, model, me.LiveLayerTex[l] ?? model.Textures[L.Texture], ds, o + 56 + L.TObj.Index * 100) ?? me.LiveLayerTex[l];
				}
			}
		}

		/// <summary>dst shows src's live material (an instance copy of the same DObj: the accessory's InstanceMap). The arrays
		/// are shared: the two meshes are copies of one DObj, with the same vertices.</summary>
		public static void CopyLive(MtbmMesh src, MtbmMesh dst)
		{
			dst.LiveOn = src.LiveOn; dst.LiveDiffuse = src.LiveDiffuse; dst.LiveAlpha = src.LiveAlpha; dst.LiveTex = src.LiveTex;
			dst.LivePeOn = src.LivePeOn; dst.LiveRenderOn = src.LiveRenderOn; dst.LiveRenderFlags = src.LiveRenderFlags;
			dst.LivePe0 = src.LivePe0; dst.LivePe1 = src.LivePe1; dst.LivePe2 = src.LivePe2;
			bool sameV = src.VertexCount == dst.VertexCount;
			dst.LiveLayerUvOn = sameV && src.Layers.Length == dst.Layers.Length ? src.LiveLayerUvOn : null;
			dst.LiveUvOn = src.LiveUvOn && sameV; dst.LiveUv = sameV ? src.LiveUv : null;
			dst.LiveLayerUv = sameV && src.Layers.Length == dst.Layers.Length ? src.LiveLayerUv : null;
			dst.LiveLayerTex = src.Layers.Length == dst.Layers.Length ? src.LiveLayerTex : null;
		}

		/// <summary>The live TObj's coordinates into dst when its transform differs from the file's (MatAnim'ed translate,
		/// scale or rotate); false (dst untouched) when it is the file's. tobj.c MakeTextureMtx (HsdMaterial.TexCoord).</summary>
		private static bool LiveUv(MtbmMesh me, MtbmTObj f, byte[] ds, int t, ref Vector2[] dst)
		{
			uint rs = BitConverter.ToUInt32(ds, t + 24), smp = BitConverter.ToUInt32(ds, t + 20);
			int repS = (int)(rs & 0xFF), repT = (int)((rs >> 8) & 0xFF), wrapT = (int)((smp >> 8) & 0xFF);
			float tx = BitConverter.ToSingle(ds, t + 32), ty = BitConverter.ToSingle(ds, t + 36);
			float sx = BitConverter.ToSingle(ds, t + 44), sy = BitConverter.ToSingle(ds, t + 48), rz = BitConverter.ToSingle(ds, t + 64);
			if (tx == f.TransS && ty == f.TransT && sx == f.ScaleS && sy == f.ScaleT && rz == f.RotZ && repS == f.RepeatS && repT == f.RepeatT && wrapT == f.WrapT)
				return false;
			Vector2[] raw = f.Src == 5 ? me.Raw1 : me.Raw0;
			if (raw == null) return false;
			if (dst == null || dst.Length != raw.Length) dst = new Vector2[raw.Length];
			float us = HsdMaterial.RepeatOverScale(repS, sx), vs = HsdMaterial.RepeatOverScale(repT, sy);
			for (int v = 0; v < raw.Length; v++)
			{
				HsdMaterial.TexCoord(raw[v].X, raw[v].Y, us, vs, tx, ty, rz, wrapT, out float s, out float tt);
				dst[v] = new Vector2(s, tt);
			}
			return true;
		}

		/// <summary>The live TObj's image when a MatAnim swapped it and the texanim exporter wrote it (tex/fnv/&lt;hash&gt;.png
		/// next to the model); null = the model's own texture.</summary>
		private static Texture2D LiveImage(GraphicsDevice gd, MtbmModel model, byte[] ds, int t)
		{
			if ((BitConverter.ToUInt32(ds, t + 8) & FxtImage) == 0) return null;
			return model.FnvTexture(gd, BitConverter.ToUInt32(ds, t));
		}

		/// <summary>agent:n11-attack-colors: src through the live TObj's own colour TEV (tobj.c MakeColorGenTExp: MtbFxTex
		/// tev_active bit 30, inputs / ops / scale / konst / tev0 / tev1 at +68..+96), which is what colours Melee's grey (I4 /
		/// IA4 / I8 / IA8) article textures; the effects renderer does the same in its shader (EffectsPainter.SetTObjTev). Null
		/// when the TObj has no colour TEV or nothing can be baked: the caller keeps src.</summary>
		private static Texture2D TevImage(GraphicsDevice gd, MtbmModel model, Texture2D src, byte[] ds, int t)
		{
			if (src == null || (BitConverter.ToUInt32(ds, t + 68) & FxtTevColor) == 0) return null;
			return model.TevTexture(gd, src, BitConverter.ToUInt32(ds, t + 80), BitConverter.ToUInt32(ds, t + 72), BitConverter.ToUInt32(ds, t + 76),
				BitConverter.ToUInt32(ds, t + 88), BitConverter.ToUInt32(ds, t + 92), BitConverter.ToUInt32(ds, t + 96));
		}
	}
}
