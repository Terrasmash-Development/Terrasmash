// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// Skinning of a pose snapshot whose tree has JOBJ_INSTANCE joints (agent:grapple-links, docs/ARTICLES_MODELS.md
	/// "Rayo de agarre completo"). Samus's throw grapple beam (PlSs_art4) is 34 live joints: a root, 25 instance joints and
	/// three short link chains. HSD (jobj.c HSD_JObjDispAll) draws each instance joint by drawing the subtree of the joint it
	/// references (jobj->child, resolved by HSD_JObjResolveRefs) once more, with W_instance * inverse(W_referenced) in front.
	/// The model converter, which walks the .dat with HSDRaw, expanded every instance joint's child pointer into a copy of
	/// the referenced joint AND its next siblings (186 joints, 106 meshes). The DLL (MTB v2.19) publishes the live tree and,
	/// for an instance entry, part = the entry it references. This class maps one onto the other:
	///  - the live entries are the file joints that are not inside an instance joint's copies, in pre-order;
	///  - an instance joint's FIRST copied child is the referenced joint's copy: its subtree gets W = T * W_source with
	///    T = W_instance * inverse(W_referenced); the copies of the referenced joint's siblings are never drawn (HSD draws
	///    jobj->child's subtree, not its siblings);
	///  - a copied mesh is visible when the mesh it copies is and the instance entry is not hidden.
	/// Billboards (HsdMaterial.Billboard) apply to the final matrices; RBILLBOARD reads its rotate.z from the copied joint's
	/// own parent transformed by the same T, which is the source joint's own local rotation, as HSD draws the same JObj.
	/// Pure math over the snapshot bytes and the model's arrays: no XNA call, no Terraria.
	/// </summary>
	public sealed class InstanceMap
	{
		public const uint JobjInstance = 0x1000;
		public int[] FileOfEntry;        // live entry -> file joint
		public int[] EntryOfFile;        // file joint -> live entry, -1 for a copy
		public int[] InstanceOfCopy;     // file joint -> the instance file joint it is a copy under, -1 if not a copy
		public int[] FirstChild, NextSibling, Parent;
		public int[] RealMeshOrder;      // live DObj model index k -> file mesh
		public List<int>[] JointMeshes;
		public bool HasInstances;
		/// <summary>agent:renderer-2, filled by BuildSkin: per file mesh, the file mesh it copies (itself when it is not a copy):
		/// HSD draws the same DObj again, so a copy shows the same live material (DrawState).</summary>
		public int[] MeshSource;
		/// <summary>agent:renderer-2, filled by BuildSkin: per file joint, the live entry whose JObj HSD draws there (-1 none):
		/// the joint's own rotate.z for RBILLBOARD comes from that entry's draw state.</summary>
		public int[] RzEntry;

		public static InstanceMap Build(int[] parent, uint[] jflags, int[] meshJoint)
		{
			int nj = parent.Length;
			var m = new InstanceMap
			{
				Parent = parent, FirstChild = new int[nj], NextSibling = new int[nj], EntryOfFile = new int[nj], InstanceOfCopy = new int[nj],
				JointMeshes = new List<int>[nj],
			};
			Array.Fill(m.FirstChild, -1); Array.Fill(m.NextSibling, -1); Array.Fill(m.EntryOfFile, -1); Array.Fill(m.InstanceOfCopy, -1);
			var last = new int[nj];
			Array.Fill(last, -1);
			for (int j = 0; j < nj; j++)
			{
				m.JointMeshes[j] = new List<int>(1);
				int p = parent[j];
				if (p < 0 || p >= j) continue;   // the file is in pre-order: a parent comes first
				if (last[p] < 0) m.FirstChild[p] = j; else m.NextSibling[last[p]] = j;
				last[p] = j;
			}
			for (int k = 0; k < meshJoint.Length; k++)
				if (meshJoint[k] >= 0 && meshJoint[k] < nj) m.JointMeshes[meshJoint[k]].Add(k);
			// copies: every descendant of an instance joint (outermost instance)
			var live = new List<int>(nj);
			for (int j = 0; j < nj; j++)
			{
				int p = parent[j], inst = -1;
				if (p >= 0 && p < j)
					inst = m.InstanceOfCopy[p] >= 0 ? m.InstanceOfCopy[p] : (jflags[p] & JobjInstance) != 0 ? p : -1;
				m.InstanceOfCopy[j] = inst;
				if (inst < 0) { m.EntryOfFile[j] = live.Count; live.Add(j); }
				if ((jflags[j] & JobjInstance) != 0) m.HasInstances = true;
			}
			m.FileOfEntry = live.ToArray();
			var real = new List<int>();
			foreach (int j in m.FileOfEntry) real.AddRange(m.JointMeshes[j]);
			m.RealMeshOrder = real.ToArray();
			return m;
		}

		private void PreOrder(int root, List<int> into)
		{
			into.Add(root);
			for (int c = FirstChild[root]; c >= 0; c = NextSibling[c]) PreOrder(c, into);
		}

		private readonly List<int> _a = new(), _b = new();
		private readonly float[] _t = new float[12], _bb = new float[12], _d = new float[12];

		/// <summary>From the snapshot (pose v1.1 layout, header_size at 8) fills S (12 floats per file joint: W' * IBM, with
		/// HSD's billboards) and vis (per file mesh). False when the snapshot does not match the map (another tree).
		/// drawState (optional, MTB v2.21 DrawState of the same tree): RBILLBOARD turns by the drawn JObj's own rotate.z.</summary>
		public bool BuildSkin(byte[] pose, float[][] ibm, uint[] jointFlags, int meshCount, float[] S, bool[] vis, float[] W, float[] P, bool[] hasW, bool[] hasP, byte[] drawState = null)
		{
			int hs = BitConverter.ToInt32(pose, 8), nj = BitConverter.ToInt32(pose, 36), nd = BitConverter.ToInt32(pose, 40);
			int fj = Parent.Length;
			if (nj != FileOfEntry.Length) return false;
			Array.Clear(vis, 0, Math.Min(vis.Length, meshCount));
			Array.Clear(hasW, 0, fj); Array.Clear(hasP, 0, fj);
			if (MeshSource == null || MeshSource.Length != meshCount) MeshSource = new int[meshCount];
			for (int k = 0; k < meshCount; k++) MeshSource[k] = k;
			if (RzEntry == null || RzEntry.Length != fj) RzEntry = new int[fj];
			for (int f = 0; f < fj; f++) RzEntry[f] = EntryOfFile[f];
			// live joints
			for (int e = 0; e < nj; e++)
			{
				int o = hs + e * 64, f = FileOfEntry[e];
				for (int k = 0; k < 12; k++) W[f * 12 + k] = BitConverter.ToSingle(pose, o + k * 4);
				hasW[f] = true;
				int pe = BitConverter.ToInt32(pose, o + 56);
				if (pe >= 0 && pe < nj)
				{
					int po = hs + pe * 64;
					for (int k = 0; k < 12; k++) P[f * 12 + k] = BitConverter.ToSingle(pose, po + k * 4);
					hasP[f] = true;
				}
			}
			// live DObjs
			int dob = hs + nj * 64;
			for (int d = 0; d < nd; d++)
			{
				int o = dob + d * 16;
				int mi = BitConverter.ToInt32(pose, o + 4);
				uint fl = BitConverter.ToUInt32(pose, o + 12);
				if (mi < 0 || mi >= RealMeshOrder.Length) continue;
				if ((fl & 0x4) != 0 && (fl & 0x18) == 0) vis[RealMeshOrder[mi]] = true;
			}
			// instances
			float[] T = _t;
			for (int e = 0; e < nj; e++)
			{
				int o = hs + e * 64;
				uint fl = BitConverter.ToUInt32(pose, o + 60);
				if ((fl & 0x10) == 0) continue;               // MTB_PJ_INSTANCE
				int r = BitConverter.ToInt32(pose, o + 48);   // part = the referenced entry
				int I = FileOfEntry[e];
				int c0 = FirstChild[I];
				if (r < 0 || r >= nj || c0 < 0 || (fl & 0x1) != 0) continue;   // outside the tree, no copy, or hidden
				int R = FileOfEntry[r];
				_a.Clear(); _b.Clear();
				PreOrder(c0, _a); PreOrder(R, _b);
				if (_a.Count != _b.Count) continue;
				// T = W_instance * inverse(W_referenced)
				if (!Inverse(W, R * 12, T)) continue;
				Mul(W, I * 12, T, 0, T, 0);
				for (int k = 0; k < _a.Count; k++)
				{
					int q = _b[k], qc = _a[k];
					if (!hasW[q] || EntryOfFile[q] < 0) continue;    // a nested instance's copy: not reproduced
					Mul(T, 0, W, q * 12, W, qc * 12); hasW[qc] = true;
					if (hasP[q]) { Mul(T, 0, P, q * 12, P, qc * 12); hasP[qc] = true; }
					RzEntry[qc] = RzEntry[q];
					List<int> src = JointMeshes[q], dst = JointMeshes[qc];
					for (int t = 0; t < dst.Count && t < src.Count; t++)
						if (src[t] < meshCount && dst[t] < meshCount) { vis[dst[t]] = vis[src[t]]; MeshSource[dst[t]] = MeshSource[src[t]]; }
				}
			}
			// S = billboard(W) * IBM for every file joint that has a matrix
			float[] bb = _bb;
			for (int f = 0; f < fj; f++)
			{
				int so = f * 12;
				if (!hasW[f]) { Array.Clear(S, so, 12); continue; }
				Array.Copy(W, so, bb, 0, 12);
				if ((jointFlags[f] & HsdMaterial.JobjBillboardField) != 0)
				{
					float rz = drawState != null && RzEntry[f] >= 0 ? DrawState.RotZ(drawState, RzEntry[f]) : float.NaN;
					if (HsdMaterial.Billboard(W, so, hasP[f] ? P : null, so, jointFlags[f], rz, _d)) Array.Copy(_d, bb, 12);
				}
				float[] I = ibm[f];
				for (int r = 0; r < 3; r++)
					for (int c = 0; c < 4; c++)
						S[so + r * 4 + c] = bb[r * 4] * I[c] + bb[r * 4 + 1] * I[4 + c] + bb[r * 4 + 2] * I[8 + c] + (c == 3 ? bb[r * 4 + 3] : 0f);
			}
			return true;
		}

		/// <summary>dst (at d) = a (at ao) * b (at bo), 3x4 row-major affine; dst may alias a or b.</summary>
		public static void Mul(float[] a, int ao, float[] b, int bo, float[] dst, int d)
		{
			Span<float> r = stackalloc float[12];
			for (int i = 0; i < 3; i++)
				for (int j = 0; j < 4; j++)
					r[i * 4 + j] = a[ao + i * 4] * b[bo + j] + a[ao + i * 4 + 1] * b[bo + 4 + j] + a[ao + i * 4 + 2] * b[bo + 8 + j] + (j == 3 ? a[ao + i * 4 + 3] : 0f);
			for (int k = 0; k < 12; k++) dst[d + k] = r[k];
		}

		/// <summary>dst = inverse of the 3x4 affine at m[o]; false when singular.</summary>
		public static bool Inverse(float[] m, int o, float[] dst)
		{
			float a = m[o], b = m[o + 1], c = m[o + 2], d = m[o + 4], e = m[o + 5], f = m[o + 6], g = m[o + 8], h = m[o + 9], i = m[o + 10];
			float A = e * i - f * h, B = -(d * i - f * g), C = d * h - e * g;
			float det = a * A + b * B + c * C;
			if (MathF.Abs(det) < 1e-20f) return false;
			float k = 1f / det;
			float r00 = A * k, r01 = -(b * i - c * h) * k, r02 = (b * f - c * e) * k;
			float r10 = B * k, r11 = (a * i - c * g) * k, r12 = -(a * f - c * d) * k;
			float r20 = C * k, r21 = -(a * h - b * g) * k, r22 = (a * e - b * d) * k;
			float tx = m[o + 3], ty = m[o + 7], tz = m[o + 11];
			dst[0] = r00; dst[1] = r01; dst[2] = r02; dst[3] = -(r00 * tx + r01 * ty + r02 * tz);
			dst[4] = r10; dst[5] = r11; dst[6] = r12; dst[7] = -(r10 * tx + r11 * ty + r12 * tz);
			dst[8] = r20; dst[9] = r21; dst[10] = r22; dst[11] = -(r20 * tx + r21 * ty + r22 * tz);
			return true;
		}
	}
}
