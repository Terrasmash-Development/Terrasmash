// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// u09b: Kirby's copy abilities drawn from the fighter snapshot (mtb_read_pose) and the files tools/model_convert
	/// --kirby-copies writes into &lt;models&gt;/Kb. Terraria-free (the offline host links it).
	///  * Parts copies (ftKb_LoadHatParts, ftkirby.c:3602: Donkey Kong, Jigglypuff, Mewtwo, Falco, Mr. Game &amp; Watch):
	///    ftKb_SpecialN_800EF0E4 (:2926) appends the DObjs of the costume file's joint k (PlKb&lt;costume&gt;Cp??.dat, hat.x14)
	///    to live joint k, then ftKb_SpecialN_800EF438 (:3034) the metal ones (hat_dynamics[2], hat.x1C). The DLL numbers every
	///    non-metal DObj of a model joint in tree order, so each appended DObj shifts the model_index of all the later ones
	///    (Kirby drew Stone's weight). Here the base model's DObjs are mapped by joint and chain position instead, and the
	///    appended ones go to the parts model: the copy is the one whose trees match the snapshot (joints, parents and the
	///    appended count per joint), nothing the DLL does not already publish.
	///  * Hats (ftKb_LoadHat, the other 20): a separate tree the snapshot does not contain. ftKb_UnkMtxFunc0 (:2824) gives its
	///    root fp->parts[6].joint's matrix; the hat file (source 2) holds each joint's matrix to that root at rest, so
	///    S = W(parts[6]) * IBM. Which hat, and whether Melee draws it (x2225_b2), only the engine knows: NativeKirbyCopy.
	/// </summary>
	public static class KirbyCopyModels
	{
		/// <summary>ftKb_UnkMtxFunc0: HSD_JObjCopyMtx(hat, HSD_JObjGetMtxPtr(fp->parts[6].joint)).</summary>
		public const int HatPart = 6;
		/// <summary>MTBM header source of the hats (tools/model_convert KirbyCopies).</summary>
		public const int SourceAttached = 2;
		/// <summary>MTB_PH_METAL of the fighter snapshot's draw_flags (mtb.h): drawn with the metal model.</summary>
		public const uint PoseMetal = 0x40;
		/// <summary>The copies ftKb_LoadHatParts loads (copy kinds 3, 15, 16, 22, 24).</summary>
		public static readonly string[] PartsCodes = { "Dk", "Pr", "Mt", "Fc", "Gw" };

		/// <summary>FighterKind -> the code of its PlKbCp??.dat (ftKb_Init_803CA9D0); Nana (11) has none, Popo's stands in.</summary>
		private static readonly string[] CodeByKind =
		{
			"Mr", "Fx", "Ca", "Dk", "Kb", "Kp", "Lk", "Sk", "Ns", "Pe", "Pp", "Pp", "Pk", "Ss",
			"Ys", "Pr", "Mt", "Lg", "Ms", "Zd", "Cl", "Dr", "Fc", "Pc", "Gw", "Gn", "Fe",
		};

		/// <summary>The hat's code for fp->u.kb.hat.kind; Giga Bowser (31) loads Bowser's (ftKb_Init_803C9CC8); null for Kirby
		/// (4, no copy) and kinds with no copy file.</summary>
		public static string HatCode(int copyKind)
			=> copyKind == 31 ? "Kp" : copyKind >= 0 && copyKind < CodeByKind.Length && copyKind != 4 ? CodeByKind[copyKind] : null;

		public static string HatFile(string code) => $"PlKbCp{code}_hat";
		public static string PartsFile(string costumeSuffix, string code) => $"PlKb{costumeSuffix}Cp{code}";
		public static string MetalFile(string code) => $"PlKbCp{code}_metal";

		private const int Pj = MeleeCore.PoseJointSize, Pd = MeleeCore.PoseDObjSize;
		private static readonly ConditionalWeakTable<MtbmModel, int[]> FirstMeshes = new();

		private static int H(byte[] p, int o) => BitConverter.ToInt32(p, o);
		private static uint U(byte[] p, int o) => BitConverter.ToUInt32(p, o);

		/// <summary>first[j]..first[j + 1] - 1 = the meshes of joint j (the converter writes them by joint, in tree order).</summary>
		private static int[] FirstMesh(MtbmModel m)
		{
			if (FirstMeshes.TryGetValue(m, out int[] f)) return f;
			int nj = m.JointCount;
			f = new int[nj + 1];
			foreach (MtbmMesh me in m.Meshes)
				if (me.Joint >= 0 && me.Joint < nj) f[me.Joint + 1]++;
			for (int j = 0; j < nj; j++) f[j + 1] += f[j];
			FirstMeshes.AddOrUpdate(m, f);
			return f;
		}

		private static int BaseCount(byte[] pose, int e, int[] first, int nmj)
		{
			int eo = H(pose, 8) + e * Pj, mi = H(pose, eo + 52);
			return (U(pose, eo + 60) & MeleeCore.PjInserted) == 0 && mi >= 0 && mi < nmj ? first[mi + 1] - first[mi] : 0;
		}

		/// <summary>True when the snapshot (a fighter's, in pose) has more non-metal DObjs than body has meshes, or INSERTED
		/// joints: a parts copy. Otherwise the DLL's model_index is the body's mesh and nothing here applies.</summary>
		public static bool HasAppended(byte[] pose, MtbmModel body)
		{
			if (H(pose, 48) != body.Meshes.Length) return true;
			int hs = H(pose, 8), nj = H(pose, 36);
			for (int e = 0; e < nj; e++)
				if ((U(pose, hs + e * Pj + 60) & MeleeCore.PjInserted) != 0) return true;
			return false;
		}

		/// <summary>The body's visible meshes by joint and chain position (what FighterRenderer.BuildSkin does by model_index,
		/// which appended DObjs shift): the r-th non-metal DObj of an entry is base mesh first[model joint] + r while r is below
		/// that joint's mesh count, else appended. Same rule as BuildSkin: VISIBLE only, never METAL, skin_mode 2 not drawn.
		/// Returns how many DObjs were appended.</summary>
		public static int BodyVisibility(byte[] pose, MtbmModel body, bool[] vis)
		{
			int hs = H(pose, 8), nj = H(pose, 36), nd = H(pose, 40), dob = hs + nj * Pj, nmj = body.JointCount;
			int[] first = FirstMesh(body);
			Array.Clear(vis, 0, Math.Min(vis.Length, body.Meshes.Length));
			int appended = 0, entry = -1, r = 0, nb = 0;
			for (int d = 0; d < nd; d++)
			{
				int o = dob + d * Pd, e = H(pose, o);
				uint fl = U(pose, o + 12);
				if (e < 0 || e >= nj) continue;
				if (e != entry) { entry = e; r = 0; nb = BaseCount(pose, e, first, nmj); }
				if ((fl & MeleeCore.PdMetal) != 0) continue;
				int pos = r++;
				if (pos >= nb) { appended++; continue; }
				int mesh = first[H(pose, hs + e * Pj + 52)] + pos;
				if ((fl & MeleeCore.PdVisible) == 0 || mesh >= vis.Length || body.Meshes[mesh].SkinMode == 2) continue;
				vis[mesh] = true;
			}
			return appended;
		}

		/// <summary>True when parts (and metal, null for a copy without metal DObjs) are the copy in the snapshot: one joint per
		/// live entry with the same parents, and on every entry the appended DObjs = parts' meshes + metal's meshes of that
		/// joint (x14 first, then x1C). Shapes only: nothing has to be loaded to test a candidate.</summary>
		public static bool Matches(byte[] pose, MtbmModel body, Shape parts, Shape metal)
		{
			int hs = H(pose, 8), nj = H(pose, 36), nd = H(pose, 40), dob = hs + nj * Pj, nmj = body.JointCount;
			if (parts == null || parts.Joints != nj || metal != null && metal.Joints != nj) return false;
			int[] first = FirstMesh(body), pf = parts.First, mf = metal?.First;
			for (int e = 0; e < nj; e++)
				if (parts.Parent[e] != H(pose, hs + e * Pj + 56) || metal != null && metal.Parent[e] != parts.Parent[e]) return false;
			if (_count.Length < nj) _count = new int[nj + 64];
			Array.Clear(_count, 0, nj);
			for (int d = 0; d < nd; d++)
			{
				int e = H(pose, dob + d * Pd);
				if (e < 0 || e >= nj) return false;
				if ((U(pose, dob + d * Pd + 12) & MeleeCore.PdMetal) == 0) _count[e]++;
			}
			for (int e = 0; e < nj; e++)
				if (_count[e] - BaseCount(pose, e, first, nmj) != pf[e + 1] - pf[e] + (mf != null ? mf[e + 1] - mf[e] : 0)) return false;
			return true;
		}

		private static int[] _count = new int[128];   // Matches: non-metal DObjs per entry (single-threaded, as the callers)

		/// <summary>The parts model posed by the snapshot: S[k] = W[entry k] * IBM[k] (S: 12 floats per joint), and its meshes
		/// visible as their appended DObjs (VISIBLE, skin_mode 0). showHidden draws those DObjs even when Melee hid them
		/// (a metal frame whose _metal file cannot be drawn: Mr. Game &amp; Watch has none); the caller tints. Call after Matches.</summary>
		public static void PartsSkin(byte[] pose, MtbmModel body, MtbmModel parts, float[] S, bool[] vis, bool showHidden = false)
		{
			int hs = H(pose, 8), nj = H(pose, 36), nd = H(pose, 40), dob = hs + nj * Pj, nmj = body.JointCount;
			for (int e = 0; e < nj; e++) Mul(pose, hs + e * Pj, parts.Ibm[e], S, e * 12);
			int[] first = FirstMesh(body), pf = FirstMesh(parts);
			Array.Clear(vis, 0, Math.Min(vis.Length, parts.Meshes.Length));
			int entry = -1, r = 0, nb = 0;
			for (int d = 0; d < nd; d++)
			{
				int o = dob + d * Pd, e = H(pose, o);
				uint fl = U(pose, o + 12);
				if (e < 0 || e >= nj) continue;
				if (e != entry) { entry = e; r = 0; nb = BaseCount(pose, e, first, nmj); }
				if ((fl & MeleeCore.PdMetal) != 0) continue;
				int c = r++ - nb;
				if (c < 0 || c >= pf[e + 1] - pf[e]) continue;   // a base DObj, or a metal one (x1C: hidden but metal)
				int mesh = pf[e] + c;
				if ((showHidden || (fl & MeleeCore.PdVisible) != 0) && mesh < vis.Length && parts.Meshes[mesh].SkinMode != 2) vis[mesh] = true;
			}
		}

		/// <summary>The copy's metal file (PlKbCp??_metal, hat.x1C) posed by the snapshot: S from the metal IBM, meshes from
		/// the appended DObjs past the parts model's count and inside the metal file's count. Those DObjs are often not in
		/// x203C, so the pose does not flag them METAL; VISIBLE ones are drawn. Returns how many meshes were shown.
		/// 0 when this file cannot be the metal body (the caller then draws the parts meshes and tints them).</summary>
		public static int MetalSkin(byte[] pose, MtbmModel body, MtbmModel parts, MtbmModel metal, float[] S, bool[] vis)
		{
			if (metal == null || parts == null || body == null || metal.JointCount < parts.JointCount) return 0;
			int hs = H(pose, 8), nj = H(pose, 36), nd = H(pose, 40), dob = hs + nj * Pj, nmj = body.JointCount;
			if (metal.JointCount < nj) return 0;
			for (int e = 0; e < nj; e++) Mul(pose, hs + e * Pj, metal.Ibm[e], S, e * 12);
			int[] bf = FirstMesh(body), pf = FirstMesh(parts), mf = FirstMesh(metal);
			Array.Clear(vis, 0, Math.Min(vis.Length, metal.Meshes.Length));
			int entry = -1, r = 0, nb = 0, shown = 0;
			for (int d = 0; d < nd; d++)
			{
				int o = dob + d * Pd, e = H(pose, o);
				uint fl = U(pose, o + 12);
				if (e < 0 || e >= nj) continue;
				if (e != entry) { entry = e; r = 0; nb = BaseCount(pose, e, bf, nmj); }
				if ((fl & MeleeCore.PdMetal) != 0) continue;
				int c = r++ - nb;
				if (c < 0 || e + 1 >= pf.Length || e + 1 >= mf.Length) continue;
				int pc = pf[e + 1] - pf[e], mc = mf[e + 1] - mf[e];
				if (c < pc || c >= pc + mc) continue;
				int mesh = mf[e] + (c - pc);
				if ((fl & MeleeCore.PdVisible) != 0 && mesh < vis.Length && mesh < metal.Meshes.Length && metal.Meshes[mesh].SkinMode != 2)
				{
					vis[mesh] = true;
					shown++;
				}
			}
			return shown;
		}

		/// <summary>The hat (source 2) on the live entry of fp->parts[part]: S[k] = W * IBM[k] for every joint, the meshes outside
		/// HiddenMask visible. False when the file is not a hat or the snapshot has no such part.</summary>
		public static bool HatSkin(byte[] pose, MtbmModel hat, int part, float[] S, bool[] vis)
		{
			if (hat == null || hat.Source != SourceAttached) return false;
			int hs = H(pose, 8), nj = H(pose, 36), at = -1;
			for (int e = 0; e < nj && at < 0; e++)
				if (H(pose, hs + e * Pj + 48) == part && (U(pose, hs + e * Pj + 60) & MeleeCore.PjInserted) == 0) at = e;
			if (at < 0) return false;
			for (int k = 0; k < hat.JointCount; k++) Mul(pose, hs + at * Pj, hat.Ibm[k], S, k * 12);
			for (int i = 0; i < hat.Meshes.Length && i < vis.Length; i++)
				vis[i] = (i > 31 || (hat.HiddenMask & (1u << i)) == 0) && hat.Meshes[i].SkinMode != 2;
			return true;
		}

		/// <summary>Whether Melee draws the hat now: the slot is Kirby with ftKb_LoadHat's tree and x2225_b2 (mtb_read_kirby_copy's
		/// HAT_SHOWN). Metal used to return false: the body was not drawn and the hat's group 2 is not a separate file, so the
		/// hat would have floated. The body is drawn now (MetalLook), and the caller tints this hat's group 0 when PoseMetal is set.</summary>
		public static bool HatDrawn(uint drawFlags, in MtbKirbyCopy kc)
		{
			// PoseMetal no longer hides the hat. A non-Kirby slot still draws nothing, metal or not.
			if ((drawFlags & PoseMetal) != 0 && kc.FighterKind != NativeKirbyCopy.FighterKindKirby) return false;
			return kc.FighterKind == NativeKirbyCopy.FighterKindKirby && (kc.Flags & NativeKirbyCopy.HatShown) != 0;
		}

		/// <summary>u09c: what draws Kirby's body in a frame (flags: the base and the copy's own meshes can both be drawn).</summary>
		[Flags]
		public enum BodyDraw
		{
			/// <summary>Nothing: the view has no mesh at all (the renderer shows the Terraria player after a few frames).</summary>
			None = 0,
			/// <summary>The base model's visible meshes (BuildSkin / BodyVisibility).</summary>
			Base = 1,
			/// <summary>The parts copy's own model (PlKb&lt;costume&gt;Cp??): while a parts copy lasts it is Kirby.</summary>
			Parts = 2,
			/// <summary>The base meshes Kirby showed on his last frame without a copy (PlainBody): the copy's model could not be drawn.</summary>
			Plain = 4,
			/// <summary>The parts copy's normal meshes, forced visible because its metal model could not be drawn. Group 2 is not
			/// in the body file (model_index -1). Mr. Game &amp; Watch's copy has no _metal file, so this is its metal. The caller tints.</summary>
			MetalLook = 8,
		}

		/// <summary>u09c: how many of the first n meshes are visible.</summary>
		public static int Visible(bool[] vis, int n)
		{
			int c = 0;
			for (int i = 0; i < n && i < vis.Length; i++)
				if (vis[i]) c++;
			return c;
		}

		/// <summary>
		/// u09c: Kirby's visible base meshes on his last frame without a copy, per slot, keyed by the body model they belong to.
		/// Melee hides EVERY base DObj of Kirby while a parts copy is on (ftKb_SpecialN_800EF0E4 appends the costume's own
		/// DObjs to the live joints and the base ones are not shown: the DLL's snapshot has flags 1 on all 42 of them), so when
		/// the copy's model cannot be drawn (file not converted, not matching, unreadable) this memory keeps Kirby on screen as
		/// his plain self instead of the Terraria player. Allocates only when a slot's body changes.
		/// </summary>
		public sealed class PlainBody
		{
			public const int Slots = 4;
			private readonly bool[][] _vis = new bool[Slots][];
			private readonly MtbmModel[] _body = new MtbmModel[Slots];

			public void Remember(int slot, MtbmModel body, bool[] vis)
			{
				if ((uint)slot >= Slots || body == null) return;
				int n = body.Meshes.Length;
				bool[] m = _vis[slot];
				if (m == null || m.Length != n) _vis[slot] = m = new bool[n];
				Array.Clear(m, 0, n);
				Array.Copy(vis, m, Math.Min(n, vis.Length));
				_body[slot] = body;
			}

			/// <summary>Writes the remembered meshes into vis (cleared first); false when the slot has none for this body.</summary>
			public bool Restore(int slot, MtbmModel body, bool[] vis)
			{
				if ((uint)slot >= Slots || body == null || !ReferenceEquals(_body[slot], body) || _vis[slot] == null) return false;
				int n = Math.Min(body.Meshes.Length, vis.Length);
				Array.Clear(vis, 0, n);
				Array.Copy(_vis[slot], vis, n);
				return Visible(vis, n) > 0;
			}

			public void Clear()
			{
				Array.Clear(_vis, 0, Slots);
				Array.Clear(_body, 0, Slots);
			}
		}

		/// <summary>
		/// u09c: what Kirby's body is made of in this snapshot. vis holds BodyVisibility's base meshes (BuildSkin's when no copy
		/// appended anything); partsCopy = the snapshot has appended DObjs (HasAppended and BodyVisibility's count above 0).
		///  * No parts copy (plain Kirby, or a hat copy: the hat is a separate tree): the base meshes are Kirby, and are remembered.
		///  * A parts copy (Donkey Kong, Jigglypuff, Mewtwo, Falco, G&amp;W): the base meshes are all hidden by Melee and the copy's
		///    own model IS Kirby's body. It is resolved and posed here (PartsSkin into S / partsVis, grown when too small), and
		///    counted only when it has a visible mesh. Before this the renderer asked the base meshes alone for a box and gave
		///    up with "no visible mesh" on all five copies (the swallow of Donkey Kong, 2026-10-15).
		///  * Nothing visible after that (the copy's model is missing, unreadable or does not match): vis gets the plain meshes.
		///  * Metal (MTB_PH_METAL) with a parts copy, and only when the parts meshes themselves are hidden: PlKbCp??_metal is
		///    the body when that file exists (MetalSkin, not tinted: it IS the metal mesh). Mr. Game &amp; Watch has no _metal
		///    file: the hidden parts meshes are drawn and flagged MetalLook. A metal frame is not remembered as the plain body.
		///    This branch does not run on a non-metal frame, and not when the parts model already has a visible mesh.
		/// </summary>
		public static BodyDraw ChooseBody(Resolver resolver, PlainBody plain, string dir, int slot, string costumeSuffix, byte[] pose, MtbmModel body,
			bool[] vis, bool partsCopy, ref float[] S, ref bool[] partsVis, out MtbmModel parts)
		{
			parts = null;
			int baseVisible = Visible(vis, body.Meshes.Length);
			BodyDraw draw = baseVisible > 0 ? BodyDraw.Base : BodyDraw.None;
			if (!partsCopy)
			{
				// Stone Kirby shows his metal meshes: not what a copy's fallback should look like.
				if (baseVisible > 0 && (U(pose, 52) & PoseMetal) == 0) plain.Remember(slot, body, vis);
				return draw;
			}
			MtbmModel p = resolver.Parts(dir, slot, costumeSuffix, pose, body);
			if (p != null && p.Meshes.Length > 0)
			{
				if (S.Length < p.JointCount * 12) S = new float[p.JointCount * 12];
				if (partsVis.Length < p.Meshes.Length) partsVis = new bool[p.Meshes.Length];
				PartsSkin(pose, body, p, S, partsVis);
				if (Visible(partsVis, p.Meshes.Length) > 0) { parts = p; draw |= BodyDraw.Parts; }
				else if ((U(pose, 52) & PoseMetal) != 0)
				{
					MtbmModel metal = resolver.MetalOf(dir, slot);
					if (metal != null && metal.Meshes.Length > 0 && metal.JointCount >= p.JointCount)
					{
						if (S.Length < metal.JointCount * 12) S = new float[metal.JointCount * 12];
						if (partsVis.Length < metal.Meshes.Length) partsVis = new bool[metal.Meshes.Length];
						if (MetalSkin(pose, body, p, metal, S, partsVis) > 0) { parts = metal; draw |= BodyDraw.Parts; }
					}
					// No metal file (Mr. Game & Watch), or its DObjs are not the ones Melee showed: the normal parts meshes, tinted.
					if (parts == null)
					{
						if (partsVis.Length < p.Meshes.Length) partsVis = new bool[p.Meshes.Length];
						PartsSkin(pose, body, p, S, partsVis, true);
						if (Visible(partsVis, p.Meshes.Length) > 0) { parts = p; draw |= BodyDraw.Parts | BodyDraw.MetalLook; }
					}
				}
			}
			if (draw == BodyDraw.None && plain.Restore(slot, body, vis)) draw = BodyDraw.Plain;
			return draw;
		}

		/// <summary>What a converted file holds that Matches needs, read once without vertices or textures: each joint's parent
		/// and first[j]..first[j + 1] - 1, the meshes of joint j.</summary>
		public sealed class Shape
		{
			public int[] Parent, First;
			public int Joints => Parent.Length;
		}

		/// <summary>The Shape of an MTBM v1 file from its joint and mesh tables (tools/model_convert Program.cs layout: 32 B header,
		/// 112 B joints, textures, then per mesh a 320 B record, n_vertices, n_indices, 84 B vertices, u32 indices); null when
		/// the file is missing or not MTBM v1.</summary>
		public static Shape ReadShape(string path)
		{
			try
			{
				if (!System.IO.File.Exists(path)) return null;
				using var f = System.IO.File.OpenRead(path);
				using var r = new System.IO.BinaryReader(f);
				if (r.ReadUInt32() != MtbmModel.Magic || r.ReadUInt32() != 1 || r.ReadUInt32() != 84) return null;
				int nj = r.ReadInt32(), nm = r.ReadInt32(), nt = r.ReadInt32();
				r.ReadInt32(); r.ReadInt32();
				var s = new Shape { Parent = new int[nj], First = new int[nj + 1] };
				for (int j = 0; j < nj; j++) { s.Parent[j] = r.ReadInt32(); f.Seek(108, System.IO.SeekOrigin.Current); }
				for (int t = 0; t < nt; t++) f.Seek(r.ReadUInt16() + 4, System.IO.SeekOrigin.Current);
				for (int m = 0; m < nm; m++)
				{
					int joint = r.ReadInt32();
					f.Seek(316, System.IO.SeekOrigin.Current);   // the rest of the 320 B record
					int nv = r.ReadInt32(), ni = r.ReadInt32();
					f.Seek((long)nv * 84 + (long)ni * 4, System.IO.SeekOrigin.Current);
					if (joint >= 0 && joint < nj) s.First[joint + 1]++;
				}
				if (f.Position != f.Length) return null;
				for (int j = 0; j < nj; j++) s.First[j + 1] += s.First[j];
				return s;
			}
			catch (Exception) { return null; }
		}

		/// <summary>
		/// u09b round 2: the files of Kirby's copies, resolved per slot without allocating once warm. File names, cache keys
		/// ("Kb/&lt;name&gt;") and paths are built once per models dir; candidates are tested on their Shape (Matches) and only
		/// the one that matches is loaded, through load(key, path) (the caller's model cache: FighterRenderer's link models).
		/// Single-threaded, as its callers.
		/// </summary>
		public sealed class Resolver
		{
			/// <summary>Kirby's costume files in costume order (CssCostume "Kb", ftkirbydata.c ftKb_Init_803CB3E8's tables).</summary>
			public static readonly string[] Costumes = { "Nr", "Ye", "Bu", "Re", "Gr", "Wh" };
			private const int MaxKind = 33;

			private sealed class Entry
			{
				public string Name, Key, Path;
				public bool Probed;
				public Shape Shape;
			}

			private readonly Func<string, string, MtbmModel> _load;
			private readonly Entry[] _parts = new Entry[Costumes.Length * PartsCodes.Length], _metal = new Entry[PartsCodes.Length], _hats = new Entry[MaxKind];
			private readonly int[] _pick = { -1, -1, -1, -1 }, _pickCostume = { -1, -1, -1, -1 };
			private string _dir;

			/// <summary>Files probed so far (diagnostics and the offline test).</summary>
			public int Probes { get; private set; }

			public Resolver(Func<string, string, MtbmModel> load)
			{
				_load = load;
				for (int k = 0; k < Costumes.Length; k++)
					for (int c = 0; c < PartsCodes.Length; c++) _parts[k * PartsCodes.Length + c] = new Entry { Name = PartsFile(Costumes[k], PartsCodes[c]) };
				for (int c = 0; c < PartsCodes.Length; c++) _metal[c] = new Entry { Name = MetalFile(PartsCodes[c]) };
				for (int k = 0; k < MaxKind; k++) if (HatCode(k) != null) _hats[k] = new Entry { Name = HatFile(HatCode(k)) };
			}

			/// <summary>Forgets the probes and the slots' picks (the models dir changed, or the renderer was released).</summary>
			public void Clear()
			{
				_dir = null;
				foreach (Entry e in _parts) Reset(e);
				foreach (Entry e in _metal) Reset(e);
				foreach (Entry e in _hats) Reset(e);
				for (int s = 0; s < _pick.Length; s++) _pick[s] = _pickCostume[s] = -1;
			}

			private static void Reset(Entry e)
			{
				if (e == null) return;
				e.Probed = false; e.Shape = null; e.Key = e.Path = null;
			}

			private Shape Probe(string dir, Entry e)
			{
				if (!string.Equals(dir, _dir, StringComparison.Ordinal)) { Clear(); _dir = dir; }
				if (!e.Probed)
				{
					e.Probed = true;
					e.Key = "Kb/" + e.Name;
					e.Path = System.IO.Path.Combine(dir, "Kb", e.Name + ".mtbm");
					e.Shape = ReadShape(e.Path);
					Probes++;
				}
				return e.Shape;
			}

			/// <summary>The parts model of the copy in pose (a fighter snapshot with appended DObjs): Kirby's costume file, else Nr's
			/// (G&amp;W has only Nr); the slot's last pick is tried first. Null when no converted file matches.</summary>
			public MtbmModel Parts(string dir, int slot, string costumeSuffix, byte[] pose, MtbmModel body)
			{
				int costume = Array.IndexOf(Costumes, costumeSuffix);
				if (costume < 0) costume = 0;
				int nj = H(pose, 36);
				bool slotOk = slot >= 0 && slot < _pick.Length;
				if (slotOk && _pickCostume[slot] == costume && _pick[slot] >= 0)
				{
					int i = _pick[slot];
					if (Probe(dir, _parts[i]) != null && Matches(pose, body, _parts[i].Shape, Probe(dir, _metal[i % PartsCodes.Length])))
					{
						MtbmModel kept = _load(_parts[i].Key, _parts[i].Path);
						if (kept != null) return kept;
					}
				}
				for (int c = 0; c < PartsCodes.Length; c++)
				{
					int i = costume * PartsCodes.Length + c;
					if (Probe(dir, _parts[i]) == null) i = c;   // no file for this costume: Nr's
					Shape s = Probe(dir, _parts[i]);
					if (s == null || s.Joints != nj || !Matches(pose, body, s, Probe(dir, _metal[c]))) continue;
					MtbmModel m = _load(_parts[i].Key, _parts[i].Path);
					if (m == null) continue;
					if (slotOk) { _pick[slot] = i; _pickCostume[slot] = costume; }
					return m;
				}
				if (slotOk) _pick[slot] = -1;
				return null;
			}

			/// <summary>The metal file of the slot's last parts pick (Parts sets _pick). Null when that copy has no _metal file
			/// (Mr. Game &amp; Watch) or the slot has no pick. The first load can allocate; a warm non-metal frame never calls this.</summary>
			public MtbmModel MetalOf(string dir, int slot)
			{
				if ((uint)slot >= (uint)_pick.Length || _pick[slot] < 0) return null;
				Entry e = _metal[_pick[slot] % PartsCodes.Length];
				if (Probe(dir, e) == null) return null;
				return _load(e.Key, e.Path);
			}

			/// <summary>The hat of fp->u.kb.hat.kind; converted = its file exists (false: a kind without a hat, or not converted).</summary>
			public MtbmModel Hat(string dir, int copyKind, out bool converted)
			{
				Entry e = copyKind >= 0 && copyKind < MaxKind ? _hats[copyKind] : null;
				converted = e != null && Probe(dir, e) != null;
				return converted ? _load(e.Key, e.Path) : null;
			}

			/// <summary>
			/// kirby-preload: probe every hat, parts and metal entry now, so the first copy draw does not open a file.
			/// <paramref name="cached"/> is the model cache (key "Kb/&lt;name&gt;"): a model already loaded supplies
			/// <see cref="FromModel"/> and the file is not read again. A miss goes through <see cref="ReadShape"/> once.
			/// Shared names (Popo/Nana, Bowser/Giga Bowser) share that one read. Returns how many entries gained a shape.
			/// </summary>
			public int Warm(string dir, Func<string, MtbmModel> cached)
			{
				if (string.IsNullOrEmpty(dir)) return 0;
				if (!string.Equals(dir, _dir, StringComparison.Ordinal)) { Clear(); _dir = dir; }
				var seen = new Dictionary<string, Shape>(StringComparer.Ordinal);
				int n = 0;
				void One(Entry e)
				{
					if (e == null || e.Probed) return;
					e.Key = "Kb/" + e.Name;
					e.Path = System.IO.Path.Combine(dir, "Kb", e.Name + ".mtbm");
					if (seen.TryGetValue(e.Key, out Shape known))
					{
						e.Probed = true;
						e.Shape = known;
						if (known != null) n++;
						return;
					}
					Shape derived = FromModel(cached?.Invoke(e.Key));
					if (derived != null)
					{
						e.Probed = true;
						e.Shape = derived;
					}
					else
						Probe(dir, e);
					seen[e.Key] = e.Shape;
					if (e.Shape != null) n++;
				}
				foreach (Entry e in _parts) One(e);
				foreach (Entry e in _metal) One(e);
				foreach (Entry e in _hats) One(e);
				return n;
			}
		}

		/// <summary>The <see cref="Shape"/> Matches reads, taken from a model already in memory (no second open of the file).</summary>
		public static Shape FromModel(MtbmModel m)
		{
			if (m?.Parent == null) return null;
			int nj = m.Parent.Length;
			var s = new Shape { Parent = (int[])m.Parent.Clone(), First = new int[nj + 1] };
			if (m.Meshes != null)
				foreach (MtbmMesh me in m.Meshes)
					if (me != null && (uint)me.Joint < (uint)nj) s.First[me.Joint + 1]++;
			for (int j = 0; j < nj; j++) s.First[j + 1] += s.First[j];
			return s;
		}

		/// <summary>S[so..] = W * I, W the 3x4 matrix of the pose entry at o (row-major, as FighterRenderer.BuildSkin).</summary>
		private static void Mul(byte[] pose, int o, float[] I, float[] S, int so)
		{
			for (int r = 0; r < 3; r++)
			{
				float w0 = BitConverter.ToSingle(pose, o + r * 16), w1 = BitConverter.ToSingle(pose, o + r * 16 + 4);
				float w2 = BitConverter.ToSingle(pose, o + r * 16 + 8), w3 = BitConverter.ToSingle(pose, o + r * 16 + 12);
				for (int c = 0; c < 4; c++)
					S[so + r * 4 + c] = w0 * I[c] + w1 * I[4 + c] + w2 * I[8 + c] + (c == 3 ? w3 : 0f);
			}
		}
	}
}
