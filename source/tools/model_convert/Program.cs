// SPDX-License-Identifier: GPL-3.0-or-later
// MeleeModelConvert -- agent:renderer-3d (attempt 2), 2026-10-09; G&W colour: agent:fighters-3d-batch.
// Converts the user's own Melee fighter models (Pl??Nr.dat) and fighter articles (Pl??.dat) to MTBM v1,
// a small little-endian binary format that the mod reads without NuGet. Only HSDRaw.dll (MIT) is used.
// It runs on the user's PC; its output is private and is never packaged in the mod.
//
// Vertex space (the whole point): every vertex is written in "bind model space", so the host skins ALL
// meshes with one formula:   v_world = sum_i w_i * (W[j_i] * IBM[j_i]) * v      (W = joint world matrix
// from mtb_read_pose, IBM = the matrix stored in this file for that joint). This reproduces HSD exactly
// (sysdolphin pobj.c SetupEnvelopeModelMtx / SetupRigidModelMtx, displayfunc.c _HSD_mkEnvelopeModelNodeMtx):
//  * rigid POBJ (not envelope, u.jobj NULL): GX matrix = W[J] (J = joint owning the DObj): v = B[J]*v_raw;
//  * envelope POBJ, owner J has SKELETON_ROOT ("right" = NULL):
//      - first weight >= 1-eps: GX matrix = W[k] (vertex is in joint k's LOCAL space): v = B[k]*v_raw;
//      - else sum w*W*IBM (vertex already in model space): v = v_raw;
//  * envelope POBJ, owner J not SKELETON_ROOT: matrix = (...)*right, right = inv(IBM[J]) when J is the
//    skeleton node itself (constant, baked: v = B[J]*v_raw), otherwise right = inv(W[x])*W[J] (dynamic):
//    the mesh gets skin_mode 2 and the host multiplies by R_now*inv(R_bind) (R_bind stored in the mesh).
//  * POBJ_SKIN with u.jobj ("shared vertex"): PNMTXIDX 0 -> W[J], 3 -> W[u.jobj].
// B[k] = inverse of the .dat inverse-bind matrix (envelopemtx) when the joint has one, else built from the
// joint's SRT chain; IBM[k] stored = the .dat matrix bit for bit, or inv(B[k]) when the .dat has none.
//
// Load-time material changes the game makes are applied here, so the file holds what Melee draws:
//  * Mr. Game & Watch (Gw body): ftGw_Init_OnLoad -> ftMaterial_800BFB4C(gobj, &da->x4_GAMEWATCH_COLOR[costume])
//    overwrites the diffuse colour of EVERY DObj of the body; da = the special attributes of PlGw.dat
//    (SBM_FighterData.Attributes2), GXColor[4] at +0x04, costume 0 = the default (black). His meshes are
//    RENDER_CONSTANT (unlit, material colour), so without this he would be white. Reported as diffuse_override.
//
// MTBM v1 layout (all little-endian, 4-byte fields unless noted):
//  Header 32 B : magic "MTBM" (0x4D42544D), version 1, vertex_size 84, n_joints, n_meshes, n_textures,
//                source (0 fighter body, 1 article, 2 attached: Kirby's copy hats, see KirbyCopies), reserved
//                (0; source 2: bit i = mesh i is hidden in Melee's normal draw)
//  Joint 112 B : parent (-1 root), jobj_flags (HSD JOBJ_FLAG), flags (1 = IBM from .dat, 2 = has DObj),
//                reserved, bind[12] (3x4 row-major, p' = M*[x y z 1]), ibm[12]
//  Texture     : u16 name length, UTF-8 name (relative path of a PNG next to the file), u16 width, u16 height
//  Mesh        : one per DObj, in model order (joints in pre-order, then the DObj chain) == DLL model_index
//                joint, pobj_flags (OR of the POBJs), skin_mode (0 plain, 2 dynamic right), right_x,
//                right_j, right_bind[12], render_flags (MOBJ), amb rgba8, dif rgba8, spc rgba8, alpha f32,
//                shininess f32, has_pe, pe[12] (flags, ref0, ref1, dst_alpha, blend, src, dst, op, depth,
//                acomp0, aop, acomp1 as bytes), n_tex (<=4), 4 x TexRef 52 B (texture index or -1,
//                tobj_flags, texgen_src, wrap_s, wrap_t, u8 repeat_s, u8 repeat_t, u16 0, sx, sy, tx, ty,
//                rz, blending, mag_filter), n_vertices, n_indices, vertices, u32 indices (triangle list, GX order)
//  Vertex 84 B : pos f32x3, nrm f32x3, uv0 f32x2, uv1 f32x2 (raw GX texcoords), color rgba8 (CLR0, white
//                when absent), joints u8x8, weights f32x8 (normalised, sum 1, unused = 0)
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text;
using System.Globalization; using System.IO.Compression; using System.Security.Cryptography;
using HSDRaw; using HSDRaw.Common; using HSDRaw.GX; using HSDRaw.Melee.Pl;

class M3 {
  public double[] a = new double[12];
  public static M3 I() { var m = new M3(); m.a[0] = m.a[5] = m.a[10] = 1; return m; }
  public static M3 operator *(M3 x, M3 y) {
    var r = new M3();
    for (int i = 0; i < 3; i++) for (int j = 0; j < 4; j++) {
      double s = x.a[i * 4] * y.a[j] + x.a[i * 4 + 1] * y.a[4 + j] + x.a[i * 4 + 2] * y.a[8 + j];
      if (j == 3) s += x.a[i * 4 + 3]; r.a[i * 4 + j] = s; }
    return r;
  }
  public M3 Inv() {
    double a00 = a[0], a01 = a[1], a02 = a[2], a10 = a[4], a11 = a[5], a12 = a[6], a20 = a[8], a21 = a[9], a22 = a[10];
    double c00 = a11 * a22 - a12 * a21, c01 = a02 * a21 - a01 * a22, c02 = a01 * a12 - a02 * a11;
    double c10 = a12 * a20 - a10 * a22, c11 = a00 * a22 - a02 * a20, c12 = a02 * a10 - a00 * a12;
    double c20 = a10 * a21 - a11 * a20, c21 = a01 * a20 - a00 * a21, c22 = a00 * a11 - a01 * a10;
    double d = 1.0 / (a00 * c00 + a01 * c10 + a02 * c20); var r = new M3();
    r.a[0] = c00 * d; r.a[1] = c01 * d; r.a[2] = c02 * d; r.a[4] = c10 * d; r.a[5] = c11 * d; r.a[6] = c12 * d;
    r.a[8] = c20 * d; r.a[9] = c21 * d; r.a[10] = c22 * d;
    for (int i = 0; i < 3; i++) r.a[i * 4 + 3] = -(r.a[i * 4] * a[3] + r.a[i * 4 + 1] * a[7] + r.a[i * 4 + 2] * a[11]);
    return r;
  }
  public double[] P(double x, double y, double z) => new[] { a[0] * x + a[1] * y + a[2] * z + a[3], a[4] * x + a[5] * y + a[6] * z + a[7], a[8] * x + a[9] * y + a[10] * z + a[11] };
  public double[] NrmMat() { var v = Inv(); return new[] { v.a[0], v.a[4], v.a[8], v.a[1], v.a[5], v.a[9], v.a[2], v.a[6], v.a[10] }; }
  public static M3 SRT(HSD_JOBJ j) {
    double sX = Math.Sin(j.RX), cX = Math.Cos(j.RX), sY = Math.Sin(j.RY), cY = Math.Cos(j.RY), sZ = Math.Sin(j.RZ), cZ = Math.Cos(j.RZ);
    var m = new M3();
    m.a[0] = j.SX * (cY * cZ); m.a[4] = j.SX * (cY * sZ); m.a[8] = j.SX * (-sY);
    m.a[1] = j.SY * (sX * sY * cZ - cX * sZ); m.a[5] = j.SY * (sX * sY * sZ + cX * cZ); m.a[9] = j.SY * (sX * cY);
    m.a[2] = j.SZ * (cX * sY * cZ + sX * sZ); m.a[6] = j.SZ * (cX * sY * sZ - sX * cZ); m.a[10] = j.SZ * (cX * cY);
    m.a[3] = j.TX; m.a[7] = j.TY; m.a[11] = j.TZ; return m;
  }
  public static M3 FromDat(HSD_Matrix4x3 x) { var m = new M3(); for (int i = 0; i < 12; i++) m.a[i] = x._s.GetFloat(4 * i); return m; }
}

class Jt { public HSD_JOBJ j; public int parent; public uint flags; public M3 bind, ibm, btrs; public bool datIbm; public float[] ibmRaw; public bool hasDobj; }

class Conv {
  const uint SKEL = 1, SKEL_ROOT = 2;
  public List<Jt> J = new(); public Dictionary<HSDStruct, int> Idx = new();
  public List<string> TexNames = new(); public List<(int w, int h)> TexSize = new(); Dictionary<string, int> TexIdx = new();
  public string OutDir; public Dictionary<string, object> Rep = new();
  public byte[] DiffuseOverride;   // RGBA8 written instead of every material's diffuse (G&W's costume colour), or null
  // u09b (KirbyCopies): source 2 writes joint k's IBM field as inv(SRT(root)) * B[k] * IBM[k] (bind space -> the root's
  // space at rest, the root's own SRT ignored as JOBJ_MTX_INDEP_SRT does) and HeaderReserved in the header's last field.
  public bool Attached; public uint HeaderReserved;
  int nRigid, nShared, nEnvRootSingle, nEnvRootMulti, nEnvRightConst, nEnvRightDyn, nShape, nLines, nPoints, nClamped, nMixedDyn, nTooManyTex, nNoPnmtx;
  double maxRawDev, maxNormDev; int maxInf;
  public Conv(string outDir) { OutDir = outDir; }

  void Walk(HSD_JOBJ j, int parent, M3 pb) {
    int k = J.Count; var t = new Jt { j = j, parent = parent, flags = (uint)j.Flags };
    Idx[j._s] = k; J.Add(t);
    t.btrs = pb * M3.SRT(j);
    var x = j.InverseWorldTransform;
    if (x != null) { t.datIbm = true; t.ibm = M3.FromDat(x); t.ibmRaw = Enumerable.Range(0, 12).Select(i => x._s.GetFloat(4 * i)).ToArray(); t.bind = t.ibm.Inv(); }
    else { t.bind = t.btrs; t.ibm = t.btrs.Inv(); t.ibmRaw = t.ibm.a.Select(v => (float)v).ToArray(); }
    t.hasDobj = j.Dobj != null;
    foreach (HSD_JOBJ c in j.Children) Walk(c, k, t.btrs);
  }

  int Tex(HSD_TOBJ t) {
    if (Environment.GetEnvironmentVariable("MTBM_DEBUG") == "1") {
      byte[] dp = null; string ex = ""; try { dp = t.GetDecodedImageData(); } catch (Exception e) { ex = e.GetType().Name + ": " + e.Message; }
      Console.WriteLine($"  tobj img={(t.ImageData != null)} fmt={t.ImageData?.Format} {t.ImageData?.Width}x{t.ImageData?.Height} tlut={(t.TlutData != null)} tfmt={t.TlutData?.Format} n={t.TlutData?.ColorCount} decoded={dp?.Length} flags=0x{(uint)t.Flags:X} {ex}");
    }
    if (t.ImageData == null) return -1;
    byte[] px; try { px = t.GetDecodedImageData(); } catch (Exception) { px = null; }
    int w = t.ImageData.Width, h = t.ImageData.Height;
    if (px == null || px.Length < w * h * 4) return -1;
    var rgba = new byte[w * h * 4];
    for (int i = 0; i < w * h; i++) { rgba[i * 4] = px[i * 4 + 2]; rgba[i * 4 + 1] = px[i * 4 + 1]; rgba[i * 4 + 2] = px[i * 4]; rgba[i * 4 + 3] = px[i * 4 + 3]; } // BGRA -> RGBA
    string hash = System.Convert.ToHexString(SHA1.HashData(rgba.Concat(BitConverter.GetBytes(w)).Concat(BitConverter.GetBytes(h)).ToArray())).Substring(0, 12).ToLowerInvariant();
    string name = "tex/" + hash + ".png";
    if (TexIdx.TryGetValue(name, out int ix)) return ix;
    Directory.CreateDirectory(Path.Combine(OutDir, "tex"));
    string p = Path.Combine(OutDir, "tex", hash + ".png"); if (!File.Exists(p)) Png.Write(p, w, h, rgba);
    TexIdx[name] = TexNames.Count; TexNames.Add(name); TexSize.Add((w, h)); return TexNames.Count - 1;
  }

  static void F(BinaryWriter b, double v) => b.Write((float)v);

  public void Convert(HSD_JOBJ root, string outFile, int source) {
    Walk(root, -1, M3.I());
    var meshes = new List<byte[]>(); int mi = 0; long nv = 0, nt = 0;
    var conn = new List<object>();
    for (int k = 0; k < J.Count; k++) {
      var jt = J[k]; if (jt.j.Dobj == null) continue;
      foreach (HSD_DOBJ d in jt.j.Dobj.List) { meshes.Add(Mesh(k, d, mi, conn, ref nv, ref nt)); mi++; }
    }
    M3 rootInv = Attached ? M3.SRT(J[0].j).Inv() : null; double attachedDev = 0;
    using (var b = new BinaryWriter(File.Create(outFile))) {
      b.Write(0x4D42544Du); b.Write(1u); b.Write(84u); b.Write((uint)J.Count); b.Write((uint)meshes.Count); b.Write((uint)TexNames.Count); b.Write((uint)source); b.Write(HeaderReserved);
      foreach (var t in J) {
        b.Write(t.parent); b.Write(t.flags); b.Write((t.datIbm ? 1u : 0u) | (t.hasDobj ? 2u : 0u)); b.Write(0u);
        for (int i = 0; i < 12; i++) F(b, t.bind.a[i]);
        if (Attached) {
          var x = rootInv * t.btrs * t.ibm; for (int i = 0; i < 12; i++) F(b, x.a[i]);
          if (t.datIbm) { var id = M3.I(); for (int i = 0; i < 12; i++) attachedDev = Math.Max(attachedDev, Math.Abs(x.a[i] - id.a[i])); }
        }
        else for (int i = 0; i < 12; i++) b.Write(t.ibmRaw[i]);
      }
      for (int i = 0; i < TexNames.Count; i++) { var nb = Encoding.UTF8.GetBytes(TexNames[i]); b.Write((ushort)nb.Length); b.Write(nb); b.Write((ushort)TexSize[i].w); b.Write((ushort)TexSize[i].h); }
      foreach (var m in meshes) b.Write(m);
    }
    double ibmErr = 0; int nDat = 0;
    foreach (var t in J) if (t.datIbm) { nDat++; var e = t.ibm * t.btrs; var id = M3.I(); for (int i = 0; i < 12; i++) ibmErr = Math.Max(ibmErr, Math.Abs(e.a[i] - id.a[i])); }
    Rep["joints"] = J.Count; Rep["joints_with_dat_ibm"] = nDat; Rep["ibm_vs_srt_chain_maxerr"] = ibmErr;
    Rep["root_flags"] = J[0].flags; Rep["meshes"] = meshes.Count; Rep["vertices"] = nv; Rep["triangles"] = nt; Rep["textures"] = TexNames.Count;
    Rep["pobj_rigid"] = nRigid; Rep["pobj_shared"] = nShared; Rep["pobj_env_root_single_verts"] = nEnvRootSingle; Rep["pobj_env_root_multi_verts"] = nEnvRootMulti;
    Rep["pobj_env_right_const"] = nEnvRightConst; Rep["pobj_env_right_dynamic"] = nEnvRightDyn; Rep["pobj_shapeanim"] = nShape; Rep["mixed_dynamic_meshes"] = nMixedDyn;
    Rep["prim_lines_skipped"] = nLines; Rep["prim_points_skipped"] = nPoints; Rep["env_no_pnmtxidx"] = nNoPnmtx;
    Rep["max_influences"] = maxInf; Rep["influences_clamped_to_8"] = nClamped; Rep["max_raw_weight_sum_dev"] = maxRawDev; Rep["max_written_weight_sum_dev"] = maxNormDev;
    Rep["materials_with_more_than_4_tex"] = nTooManyTex; Rep["mesh_connectivity"] = conn;
    if (Attached) {
      // the .dat IBMs of a hat are authored with its root at the attachment bone: inv(SRT(root)) * B * IBM = identity
      Rep["attached_dat_ibm_maxdev_from_identity"] = attachedDev; Rep["hidden_mask"] = HeaderReserved;
      Rep["max_abs_scale_minus_1"] = J.Max(t => Math.Max(Math.Abs(t.j.SX - 1), Math.Max(Math.Abs(t.j.SY - 1), Math.Abs(t.j.SZ - 1))));
    }
  }

  byte[] Mesh(int k, HSD_DOBJ d, int mi, List<object> conn, ref long nvTot, ref long ntTot) {
    var jt = J[k]; var verts = new List<byte[]>(); var vmap = new Dictionary<string, int>(); var idx = new List<uint>(); var vpos = new List<double[]>();
    uint pflags = 0; int skinMode = 0, rx = -1, rj = -1; M3 rightBind = M3.I(); bool anyStatic = false;
    if (d.Pobj != null) foreach (HSD_POBJ p in d.Pobj.List) {
      pflags |= (uint)p.Flags; var dl = p.ToDisplayList();
      bool env = p.Flags.HasFlag(POBJ_FLAG.ENVELOPE), shape = p.Flags.HasFlag(POBJ_FLAG.SHAPEANIM);
      bool hasPn = dl.Attributes.Any(a => a.AttributeName == GXAttribName.GX_VA_PNMTXIDX);
      bool hasClr = dl.Attributes.Any(a => a.AttributeName == GXAttribName.GX_VA_CLR0);
      M3 right = null;
      if (env && (jt.flags & SKEL_ROOT) == 0) {
        int x = k; while (x >= 0 && (J[x].flags & (SKEL | SKEL_ROOT)) == 0) x = J[x].parent;
        if (x == k) { right = jt.bind; nEnvRightConst++; }
        else { right = (x >= 0 ? J[x].bind.Inv() : M3.I()) * jt.bind; nEnvRightDyn++; skinMode = 2; rx = x; rj = k; rightBind = right; }
      }
      if (!env) anyStatic = true;
      int shared = -1; if (!env && !shape) { var sb = p.SingleBoundJOBJ; if (sb != null && Idx.TryGetValue(sb._s, out int si)) { shared = si; nShared++; } else nRigid++; }
      if (shape) nShape++;
      if (env && !hasPn) nNoPnmtx++;
      int off = 0;
      foreach (var g in dl.Primitives) {
        int n = g.Count; var local = new int[n];
        for (int i = 0; i < n; i++) {
          var v = dl.Vertices[off + i];
          M3 mv; var inf = new List<(int j, double w)>();
          if (env) {
            int e = hasPn ? v.PNMTXIDX / 3 : 0; var en = dl.Envelopes[e];
            int cnt = en.EnvelopeCount;
            if (cnt >= 1 && en.GetWeightAt(0) >= 1.0f - 1.1920929e-7f) {
              int kk = Idx[en.GetJOBJAt(0)._s]; inf.Add((kk, 1.0));
              if (right == null) { mv = J[kk].bind; nEnvRootSingle++; } else mv = right;
            } else {
              double s = 0; for (int q = 0; q < cnt; q++) { inf.Add((Idx[en.GetJOBJAt(q)._s], en.GetWeightAt(q))); s += en.GetWeightAt(q); }
              maxRawDev = Math.Max(maxRawDev, Math.Abs(s - 1)); mv = right ?? M3.I(); if (right == null) nEnvRootMulti++;
            }
          } else if (shared >= 0) { int kk = (hasPn && v.PNMTXIDX / 3 == 1) ? shared : k; inf.Add((kk, 1.0)); mv = J[kk].bind; }
          else { inf.Add((k, 1.0)); mv = jt.bind; }
          var merged = inf.GroupBy(t => t.j).Select(gq => (j: gq.Key, w: gq.Sum(t => t.w))).Where(t => t.w > 0).OrderByDescending(t => t.w).ToList();
          maxInf = Math.Max(maxInf, merged.Count); if (merged.Count > 8) { nClamped++; merged = merged.Take(8).ToList(); }
          double ws = merged.Sum(t => t.w); if (ws <= 0) { merged = new() { (k, 1.0) }; ws = 1; }
          var pos = mv.P(v.POS.X, v.POS.Y, v.POS.Z); var nm = mv.NrmMat();
          double nx = nm[0] * v.NRM.X + nm[1] * v.NRM.Y + nm[2] * v.NRM.Z, ny = nm[3] * v.NRM.X + nm[4] * v.NRM.Y + nm[5] * v.NRM.Z, nz = nm[6] * v.NRM.X + nm[7] * v.NRM.Y + nm[8] * v.NRM.Z;
          double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz); if (nl > 1e-12) { nx /= nl; ny /= nl; nz /= nl; }
          var ms = new MemoryStream(84); var bw = new BinaryWriter(ms);
          F(bw, pos[0]); F(bw, pos[1]); F(bw, pos[2]); F(bw, nx); F(bw, ny); F(bw, nz);
          bw.Write(v.TEX0.X); bw.Write(v.TEX0.Y); bw.Write(v.TEX1.X); bw.Write(v.TEX1.Y);
          if (hasClr) { bw.Write(B(v.CLR0.R)); bw.Write(B(v.CLR0.G)); bw.Write(B(v.CLR0.B)); bw.Write(B(v.CLR0.A)); } else bw.Write(0xFFFFFFFFu);
          float wsum = 0; var wf = new float[8];
          for (int q = 0; q < 8; q++) { wf[q] = q < merged.Count ? (float)(merged[q].w / ws) : 0f; wsum += wf[q]; }
          maxNormDev = Math.Max(maxNormDev, Math.Abs(wsum - 1));
          for (int q = 0; q < 8; q++) { int jj = q < merged.Count ? merged[q].j : 0; if (jj > 255) throw new Exception("joint index > 255"); bw.Write((byte)jj); }
          for (int q = 0; q < 8; q++) bw.Write(wf[q]);
          bw.Flush(); var bytes = ms.ToArray(); string key = System.Convert.ToBase64String(bytes);
          if (!vmap.TryGetValue(key, out int vi)) { vi = verts.Count; vmap[key] = vi; verts.Add(bytes); vpos.Add(pos); }
          local[i] = vi;
        }
        switch (g.PrimitiveType) {
          case GXPrimitiveType.Triangles: for (int i = 0; i + 2 < n; i += 3) Tri(idx, local[i], local[i + 1], local[i + 2]); break;
          case GXPrimitiveType.TriangleStrip: for (int i = 0; i + 2 < n; i++) { if ((i & 1) == 0) Tri(idx, local[i], local[i + 1], local[i + 2]); else Tri(idx, local[i + 1], local[i], local[i + 2]); } break;
          case GXPrimitiveType.TriangleFan: for (int i = 1; i + 1 < n; i++) Tri(idx, local[0], local[i], local[i + 1]); break;
          case GXPrimitiveType.Quads: for (int i = 0; i + 3 < n; i += 4) { Tri(idx, local[i], local[i + 1], local[i + 2]); Tri(idx, local[i], local[i + 2], local[i + 3]); } break;
          case GXPrimitiveType.Lines: case GXPrimitiveType.LineStrip: nLines++; break;
          default: nPoints++; break;
        }
        off += n;
      }
      if (off != dl.Vertices.Count) throw new Exception($"vertex count mismatch {off} != {dl.Vertices.Count}");
    }
    if (skinMode == 2 && anyStatic) nMixedDyn++;
    // connectivity oracle: weld by position (1e-4), count triangles that share an edge with another triangle
    var weld = new Dictionary<(long, long, long), int>(); var wid = new int[vpos.Count];
    for (int i = 0; i < vpos.Count; i++) { var q = ((long)Math.Round(vpos[i][0] * 1e4), (long)Math.Round(vpos[i][1] * 1e4), (long)Math.Round(vpos[i][2] * 1e4)); if (!weld.TryGetValue(q, out int w)) { w = weld.Count; weld[q] = w; } wid[i] = w; }
    var edges = new Dictionary<(int, int), int>(); int ntri = idx.Count / 3, degen = 0;
    for (int t = 0; t < ntri; t++) { int a0 = wid[idx[t * 3]], a1 = wid[idx[t * 3 + 1]], a2 = wid[idx[t * 3 + 2]]; if (a0 == a1 || a1 == a2 || a0 == a2) { degen++; continue; } foreach (var e in new[] { (a0, a1), (a1, a2), (a2, a0) }) { var ee = e.Item1 < e.Item2 ? e : (e.Item2, e.Item1); edges[ee] = edges.GetValueOrDefault(ee) + 1; } }
    int linked = 0;
    for (int t = 0; t < ntri; t++) { int a0 = wid[idx[t * 3]], a1 = wid[idx[t * 3 + 1]], a2 = wid[idx[t * 3 + 2]]; if (a0 == a1 || a1 == a2 || a0 == a2) continue; bool l = false; foreach (var e in new[] { (a0, a1), (a1, a2), (a2, a0) }) { var ee = e.Item1 < e.Item2 ? e : (e.Item2, e.Item1); if (edges[ee] > 1) l = true; } if (l) linked++; }
    conn.Add(new Dictionary<string, object> { ["mesh"] = mi, ["joint"] = k, ["verts"] = verts.Count, ["tris"] = ntri, ["welded_verts"] = weld.Count, ["tris_sharing_an_edge"] = linked, ["degenerate"] = degen });
    nvTot += verts.Count; ntTot += ntri;
    var ms2 = new MemoryStream(); var b = new BinaryWriter(ms2);
    b.Write(k); b.Write(pflags); b.Write(skinMode); b.Write(rx); b.Write(rj); for (int i = 0; i < 12; i++) F(b, rightBind.a[i]);
    var mo = d.Mobj; var mat = mo?.Material; b.Write(mo != null ? (uint)mo.RenderFlags : 0u);
    if (mat != null) {
      var dif = DiffuseOverride ?? new[] { mat.DIF_R, mat.DIF_G, mat.DIF_B, mat.DIF_A };
      b.Write(new[] { mat.AMB_R, mat.AMB_G, mat.AMB_B, mat.AMB_A, dif[0], dif[1], dif[2], dif[3], mat.SPC_R, mat.SPC_G, mat.SPC_B, mat.SPC_A }); b.Write(mat.Alpha); b.Write(mat.Shininess); }
    else { b.Write(new byte[] { 128, 128, 128, 255, 255, 255, 255, 255, 0, 0, 0, 255 }); b.Write(1f); b.Write(50f); }
    var pe = mo?.PEDesc; b.Write(pe != null ? 1u : 0u);
    if (pe != null) b.Write(new[] { (byte)pe.Flags, pe.AlphaRef0, pe.AlphaRef1, pe.DestinationAlpha, (byte)pe.BlendMode, (byte)pe.SrcFactor, (byte)pe.DstFactor, (byte)pe.BlendOp, (byte)pe.DepthFunction, (byte)pe.AlphaComp0, (byte)pe.AlphaOp, (byte)pe.AlphaComp1 });
    else b.Write(new byte[12]);
    var tobjs = mo?.Textures != null ? mo.Textures.List.ToList() : new List<HSD_TOBJ>(); if (tobjs.Count > 4) nTooManyTex++;
    b.Write((uint)Math.Min(4, tobjs.Count));
    for (int i = 0; i < 4; i++) {
      if (i < tobjs.Count) { var t = tobjs[i]; b.Write(Tex(t)); b.Write((uint)t.Flags); b.Write((uint)t.GXTexGenSrc); b.Write((uint)t.WrapS); b.Write((uint)t.WrapT); b.Write(t.RepeatS); b.Write(t.RepeatT); b.Write((ushort)0); b.Write(t.SX); b.Write(t.SY); b.Write(t.TX); b.Write(t.TY); b.Write(t.RZ); b.Write(t.Blending); b.Write((uint)t.MagFilter); }
      else { b.Write(-1); b.Write(new byte[48]); }
    }
    b.Write((uint)verts.Count); b.Write((uint)idx.Count); foreach (var v in verts) b.Write(v); foreach (var i in idx) b.Write(i);
    b.Flush(); return ms2.ToArray();
  }
  static void Tri(List<uint> idx, int a, int b, int c) { idx.Add((uint)a); idx.Add((uint)b); idx.Add((uint)c); }
  static byte B(float f) => (byte)Math.Clamp((int)Math.Round(f * 255f), 0, 255);
}

static class Png {
  static readonly uint[] T = Enumerable.Range(0, 256).Select(n => { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; return c; }).ToArray();
  static uint Crc(byte[] d) { uint c = 0xFFFFFFFFu; foreach (var x in d) c = T[(c ^ x) & 0xFF] ^ (c >> 8); return c ^ 0xFFFFFFFFu; }
  static byte[] Be(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
  static void Chunk(Stream s, string type, byte[] data) {
    s.Write(Be((uint)data.Length)); var td = Encoding.ASCII.GetBytes(type).Concat(data).ToArray(); s.Write(td); s.Write(Be(Crc(td)));
  }
  public static void Write(string path, int w, int h, byte[] rgba) {
    var raw = new MemoryStream(); for (int y = 0; y < h; y++) { raw.WriteByte(0); raw.Write(rgba, y * w * 4, w * 4); }
    var z = new MemoryStream(); using (var zs = new ZLibStream(z, CompressionLevel.Optimal, true)) zs.Write(raw.ToArray());
    using var f = File.Create(path); f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    var ih = Be((uint)w).Concat(Be((uint)h)).Concat(new byte[] { 8, 6, 0, 0, 0 }).ToArray();
    Chunk(f, "IHDR", ih); Chunk(f, "IDAT", z.ToArray()); Chunk(f, "IEND", Array.Empty<byte>());
  }
}

class P {
  static readonly string[] All = { "Ca", "Dk", "Fx", "Gw", "Kb", "Kp", "Lk", "Lg", "Mr", "Ms", "Mt", "Ns", "Pe", "Pk", "Pp", "Nn", "Pr", "Ss", "Ys", "Zd", "Sk", "Fc", "Cl", "Dr", "Fe", "Pc", "Gn" };
  /// <summary>Every colour suffix a Pl??Xx.dat costume file uses on the disc (the Nr body is converted above).</summary>
  static readonly string[] CostumeSuffixes = { "Re", "Bu", "Gr", "Ye", "Bk", "Wh", "Gy", "Or", "La", "Aq", "Pi" };
  internal static string J(object o) => o switch {
    null => "null", string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n") + "\"", bool b => b ? "true" : "false",
    double d => d.ToString("R", CultureInfo.InvariantCulture), float f => f.ToString("R", CultureInfo.InvariantCulture),
    int or long or uint => System.Convert.ToString(o, CultureInfo.InvariantCulture),
    Dictionary<string, object> m => "{" + string.Join(", ", m.Select(kv => J(kv.Key) + ": " + J(kv.Value))) + "}",
    System.Collections.IEnumerable e => "[" + string.Join(", ", e.Cast<object>().Select(J)) + "]", _ => J(o.ToString()) };
  static int Main(string[] a) {
    if (a.Length > 0 && a[0] == "--kirby-copies") return KirbyCopies(a.Skip(1).ToArray());
    // agent:w1-effects: the effect banks (Effects.cs); the fighter path below is unchanged.
    if (a.Length > 0 && a[0] == "--effects") return FxConv.Run(a.Skip(1).ToArray());
    // items, chain links, accessory and texture-animation images (Articles.cs, TexAnim.cs).
    if (a.Length > 0 && a[0] == "--articles") return Articles.Run(a.Skip(1).ToArray());
    // g8-lifecycle R03: the respawn platform of the common fighter file (PlCo.dat) -> <out_dir>/Co/PlCo_rebirth.mtbm.
    if (a.Length > 0 && a[0] == "--common") return CommonConv(a.Skip(1).ToArray());
    // agent:melee-ui: --costumes-only writes only the Pl??Xx.mtbm colour files (never the Nr body nor the articles).
    bool costumesOnly = a.Length > 0 && a[0] == "--costumes-only"; if (costumesOnly) a = a.Skip(1).ToArray();
    if (a.Length < 2) { Console.WriteLine("usage: MeleeModelConvert [--costumes-only] <files_dir> <out_dir> [Mr Lk ...]\n       MeleeModelConvert --effects <files_dir> <out_dir> [EfCoData EfMrData ...]\n       MeleeModelConvert --common <files_dir> <out_dir>\n       MeleeModelConvert --kirby-copies <files_dir> <out_dir>\n       MeleeModelConvert --articles <files_dir> <out_dir>"); return 2; }
    string files = a[0], outRoot = a[1]; var codes = a.Length > 2 ? a.Skip(2).ToArray() : All; int fails = 0;
    foreach (var c in codes) {
      string od = Path.Combine(outRoot, c); Directory.CreateDirectory(od); var rep = new Dictionary<string, object> { ["fighter"] = c };
      var t0 = DateTime.Now;
      try {
        var f = new HSDRawFile(Path.Combine(files, $"Pl{c}Nr.dat")); HSD_JOBJ root = null;
        foreach (var r in f.Roots) if (root == null && r.Data is HSD_JOBJ j) root = j;
        var cv = new Conv(od);
        if (c == "Gw") {
          // GAMEWATCH_COLOR[0] (see the header): the special attributes of PlGw.dat, GXColor at +0x04.
          var fd = new HSDRawFile(Path.Combine(files, "PlGw.dat")).Roots.Select(r => r.Data).OfType<SBM_FighterData>().FirstOrDefault();
          var at = fd?.Attributes2?._s.GetData();
          if (at == null || at.Length < 0x18) throw new Exception("PlGw.dat: no special attributes (GAMEWATCH_COLOR)");
          cv.DiffuseOverride = new[] { at[4], at[5], at[6], at[7] };
          cv.Rep["diffuse_override"] = $"GAMEWATCH_COLOR[0] = ({at[4]},{at[5]},{at[6]},{at[7]}) from PlGw.dat attributes +0x04 (ftGw_Init_OnLoad -> ftMaterial_800BFB4C)";
        }
        if (!costumesOnly) { cv.Convert(root, Path.Combine(od, $"Pl{c}Nr.mtbm"), 0); rep["body"] = cv.Rep; }
        // agent:melee-ui: the other costumes (Pl??Re.dat, Pl??Bu.dat...: the colour files of ft??_Init_CostumeStrings), each to
        // Pl??Xx.mtbm next to the Nr one; the textures share tex/ by content hash. G&W has one file (his colours are material
        // overrides by costume: not converted here). Kirby's copy-ability files (PlKbCp??) are not costumes.
        var costumes = new List<object>();
        foreach (string sfx in CostumeSuffixes) {
          string cd = Path.Combine(files, $"Pl{c}{sfx}.dat"); if (!File.Exists(cd)) continue;
          try {
            var cf = new HSDRawFile(cd); HSD_JOBJ croot = null;
            foreach (var r in cf.Roots) if (croot == null && r.Data is HSD_JOBJ j) croot = j;
            if (croot == null) throw new Exception("no joint root");
            var ccv = new Conv(od); ccv.Convert(croot, Path.Combine(od, $"Pl{c}{sfx}.mtbm"), 0);
            costumes.Add(new Dictionary<string, object> { ["file"] = $"Pl{c}{sfx}.dat", ["joints"] = ccv.Rep["joints"], ["meshes"] = ccv.Rep["meshes"], ["vertices"] = ccv.Rep["vertices"], ["textures"] = ccv.Rep["textures"] });
            Console.WriteLine($"{c} costume {sfx}: joints {ccv.Rep["joints"]} meshes {ccv.Rep["meshes"]} verts {ccv.Rep["vertices"]} tex {ccv.Rep["textures"]}");
          } catch (Exception e) { fails++; costumes.Add(new Dictionary<string, object> { ["file"] = $"Pl{c}{sfx}.dat", ["error"] = e.Message }); Console.WriteLine($"{c} costume {sfx} FAILED: {e.Message}"); }
        }
        rep["costumes"] = costumes;
        if (!costumesOnly) Console.WriteLine($"{c} body: joints {cv.Rep["joints"]} meshes {cv.Rep["meshes"]} verts {cv.Rep["vertices"]} tris {cv.Rep["triangles"]} tex {cv.Rep["textures"]} ibm_err {(double)cv.Rep["ibm_vs_srt_chain_maxerr"]:E1} rawdev {(double)cv.Rep["max_raw_weight_sum_dev"]:E1} maxinf {cv.Rep["max_influences"]} clamp {cv.Rep["influences_clamped_to_8"]} rigid {cv.Rep["pobj_rigid"]} shared {cv.Rep["pobj_shared"]} rconst {cv.Rep["pobj_env_right_const"]} rdyn {cv.Rep["pobj_env_right_dynamic"]} lines {cv.Rep["prim_lines_skipped"]}");
      } catch (Exception e) { fails++; rep["body_error"] = e.ToString(); Console.WriteLine($"{c} body FAILED: {e.Message}"); }
      var arts = new List<object>();
      try {
        string pd = Path.Combine(files, $"Pl{c}.dat");
        if (!costumesOnly && File.Exists(pd)) {
          var f = new HSDRawFile(pd);
          foreach (var r in f.Roots) {
            if (r.Data is not SBM_FighterData fd || fd.Articles == null) continue;
            var A = fd.Articles.Articles;
            for (int i = 0; i < A.Length; i++) {
              var root = A[i]?.Model?.RootModelJoint; var ar = new Dictionary<string, object> { ["article"] = i, ["has_model"] = root != null };
              // ft_data->x48_items[i] is not always an article: Link and Young Link keep a raw HSD_Joint there
              // (ftLk_Init_OnLoad -> ftParts_800753D4 clones one joint of it into the gap of fp->parts).
              // A JObj descriptor is 0x40 bytes; an article (SBM_Article) is not.
              if (root == null && A[i] != null && A[i]._s.Length == 0x40) { var jo = new HSD_JOBJ(); jo._s = A[i]._s; root = jo; ar["raw_joint"] = true; }
              if (root != null) {
                try { var cv = new Conv(od); cv.Convert(root, Path.Combine(od, $"Pl{c}_art{i}.mtbm"), 1); foreach (var kv in cv.Rep) ar[kv.Key] = kv.Value;
                      Console.WriteLine($"{c} art{i}: joints {cv.Rep["joints"]} meshes {cv.Rep["meshes"]} verts {cv.Rep["vertices"]} tris {cv.Rep["triangles"]} root_flags 0x{(uint)cv.Rep["root_flags"]:X} env_single {cv.Rep["pobj_env_root_single_verts"]} env_multi {cv.Rep["pobj_env_root_multi_verts"]} rconst {cv.Rep["pobj_env_right_const"]} rdyn {cv.Rep["pobj_env_right_dynamic"]} rigid {cv.Rep["pobj_rigid"]}"); }
                catch (Exception e) { fails++; ar["error"] = e.ToString(); Console.WriteLine($"{c} art{i} FAILED: {e.Message}"); }
              }
              arts.Add(ar);
            }
          }
        }
      } catch (Exception e) { fails++; rep["articles_error"] = e.ToString(); Console.WriteLine($"{c} articles FAILED: {e.Message}"); }
      rep["articles"] = arts; rep["seconds"] = (DateTime.Now - t0).TotalSeconds;
      File.WriteAllText(Path.Combine(od, costumesOnly ? "convert_report_costumes.json" : "convert_report.json"), J(rep));
    }
    Console.WriteLine($"DONE fighters {codes.Length} failures {fails}");
    return fails == 0 ? 0 : 1;
  }

  /// <summary>
  /// g8-lifecycle R03: Melee's respawn platform. ftCo_800D4FF4 (ft_0D4D.c) attaches it as the fighter's accessory from
  /// Fighter_804D6534 = pData[8] of PlCo.dat's ftLoadCommonData (fighter.c), HSDRaw's SBM_ftLoadCommonData.RespawnPlatform
  /// (+0x20: Model, Animation). Only the model is converted (the engine animates the live joints); source 1 = article.
  /// </summary>
  static int CommonConv(string[] a) {
    if (a.Length < 2) { Console.WriteLine("usage: MeleeModelConvert --common <files_dir> <out_dir>"); return 2; }
    string file = Path.Combine(a[0], "PlCo.dat"), od = Path.Combine(a[1], "Co");
    try {
      var f = new HSDRawFile(file);
      var root = f.Roots.FirstOrDefault(r => r.Name == "ftLoadCommonData");
      if (root == null) throw new Exception("PlCo.dat has no ftLoadCommonData root");
      var cd = new HSDRaw.Melee.SBM_ftLoadCommonData { _s = root.Data._s };
      HSD_JOBJ model = cd.RespawnPlatform?.Model;
      if (model == null) throw new Exception("ftLoadCommonData +0x20 (RespawnPlatform) has no model");
      Directory.CreateDirectory(od);
      var cv = new Conv(od); cv.Convert(model, Path.Combine(od, "PlCo_rebirth.mtbm"), 1);
      var rep = new Dictionary<string, object> { ["file"] = "PlCo.dat", ["root"] = "ftLoadCommonData", ["respawn_platform"] = cv.Rep };
      File.WriteAllText(Path.Combine(od, "convert_report_common.json"), J(rep));
      Console.WriteLine($"Co respawn platform: joints {cv.Rep["joints"]} meshes {cv.Rep["meshes"]} verts {cv.Rep["vertices"]} tris {cv.Rep["triangles"]} tex {cv.Rep["textures"]}");
      return 0;
    } catch (Exception e) { Console.WriteLine($"Co respawn platform FAILED: {e.Message}"); return 1; }
  }

  /// <summary>
  /// u09 (agent:kirby-copies, u09b): Kirby's copy abilities (ftkirby.c) from the user's PlKbCp??.dat (root ftDataKirbyCopy*,
  /// ft/types.h KirbyHatStruct) and PlKb??Cp??.dat into &lt;out_dir&gt;/Kb:
  ///  * PlKbCp??_hat.mtbm, source 2 (20 copies, hat_joint +0x00 a joint): the separate tree of ftKb_LoadHat, which
  ///    ftKb_UnkMtxFunc0 draws with its root at fp->parts[6].joint's matrix (HSD_JObjCopyMtx, then JOBJ_USER_DEF_MTX |
  ///    MTX_INDEP_PARENT | MTX_INDEP_SRT): every root sits at (0, 5.62, 0) in the file and that is ignored. Each joint's IBM
  ///    field is inv(SRT(root)) * B * IBM, so the host skins S = W(parts[6]) * IBM (the rest pose: dynamics and the Yoshi
  ///    hat's animation are not in it). reserved = the meshes outside visibility group 0 of the hat's FtPartsDesc (+0x04,
  ///    costume 0): ftParts_8007487C hides groups 0..3 and ftKb_UnkIntBoolFunc0 shows only group 0 in the normal draw
  ///    (group 1 is the low-poly copy, 2 the metal one). Mesh i = hat.x14 DObj i (ftParts_80075650's pre-order).
  ///  * PlKb&lt;costume&gt;Cp??.mtbm, source 0 (hat_joint = 1: Donkey Kong, Jigglypuff, Mewtwo, Falco, Game &amp; Watch): the
  ///    costume's joint tree (ftKb_Init_803CB3E8); ftKb_SpecialN_800EF0E4 appends the DObjs of its joint k to live joint k
  ///    (hat.x14) after ftKb_SpecialN_800EF040 filled the hat_dynamics[1] mask's parts.
  ///  * PlKbCp??_metal.mtbm, source 0: hat_dynamics[2] (+0x14), the metal DObjs ftKb_SpecialN_800EF438 appends after those
  ///    (hat.x1C; none for Game &amp; Watch). Only metal Kirby shows them; the host needs their count per joint.
  /// </summary>
  static int KirbyCopies(string[] a) {
    if (a.Length != 2) { Console.WriteLine("usage: MeleeModelConvert --kirby-copies <files_dir> <out_dir>"); return 2; }
    string od = Path.Combine(a[1], "Kb"); Directory.CreateDirectory(od);
    var report = new List<object>(); int failures = 0;
    void ConvertCopy(string file, HSD_JOBJ root, string suffix, int source, uint hidden) {
      if (root == null) return;
      string name = Path.GetFileNameWithoutExtension(file) + suffix + ".mtbm";
      var cv = new Conv(od) { Attached = source == 2, HeaderReserved = hidden }; cv.Convert(root, Path.Combine(od, name), source);
      if (source == 2 && cv.Rep["meshes"] is int nm && nm > 32) throw new Exception($"{name}: {nm} DObjs (the engine allows 0x20)");
      report.Add(new Dictionary<string, object> { ["input"] = Path.GetFileName(file), ["output"] = name, ["model"] = cv.Rep });
      Console.WriteLine($"{name}: source {source}, joints {cv.J.Count}, meshes {cv.Rep["meshes"]}, hidden 0x{hidden:X}");
    }
    foreach (string code in All.Where(c => c != "Kb" && c != "Nn")) {
      try {
        string file = Path.Combine(a[0], $"PlKbCp{code}.dat");
        var data = new HSDRawFile(file).Roots.First(r => r.Name.StartsWith("ftDataKirbyCopy")).Data._s;
        // hat_joint 1 is ftKb_LoadHatParts' sentinel (a body-parts copy), never a joint pointer.
        if (data.GetInt32(0) != 1) { ConvertCopy(file, data.GetReference<HSD_JOBJ>(0), "_hat", 2, HatHiddenMask(data)); continue; }
        ConvertCopy(file, data.GetReference<HSD_JOBJ>(0x14), "_metal", 0, 0);
        foreach (string costume in new[] { "Nr" }.Concat(CostumeSuffixes)) {
          string cf = Path.Combine(a[0], $"PlKb{costume}Cp{code}.dat");
          if (!File.Exists(cf)) continue;
          var root = new HSDRawFile(cf).Roots.First(r => r.Name.EndsWith("_joint") && !r.Name.Contains("matanim")).Data;
          ConvertCopy(cf, new HSD_JOBJ { _s = root._s }, "", 0, 0);
        }
      } catch (Exception e) { failures++; report.Add(new Dictionary<string, object> { ["code"] = code, ["error"] = e.ToString() }); Console.WriteLine($"{code} FAILED: {e.Message}"); }
    }
    File.WriteAllText(Path.Combine(od, "convert_report_kirby.json"), J(report));
    Console.WriteLine($"Kirby copies: {report.Count} records, {failures} failures"); return failures == 0 ? 0 : 1;
  }

  /// <summary>The hat's DObjs that the normal draw hides: (groups 1..3) minus group 0 of FtPartsDesc +0x04 {model_num,
  /// vis_table[costume][4]} (costume 0). A group is FtPartsVisLookup[model_num] {count, TempS*}, TempS {count, u8* index}.</summary>
  static uint HatHiddenMask(HSDStruct hat) {
    int modelNum = hat.GetInt32(4);
    var table = hat.GetReference<HSDAccessor>(8)?._s;
    if (table == null) return 0;
    var groups = new List<int>[4];
    for (int g = 0; g < 4; g++) {
      groups[g] = new List<int>();
      var lookup = table.GetReference<HSDAccessor>(4 * g)?._s; if (lookup == null) continue;
      for (int i = 0; i < modelNum; i++) {
        int n = lookup.GetInt32(8 * i); var entries = lookup.GetReference<HSDAccessor>(8 * i + 4)?._s;
        for (int k = 0; k < n && entries != null; k++) {
          int c = entries.GetInt32(8 * k); var idx = entries.GetReference<HSDAccessor>(8 * k + 4)?._s;
          for (int q = 0; q < c && idx != null; q++) groups[g].Add(idx.GetByte(q));
        }
      }
    }
    uint mask = 0;
    foreach (int i in groups[1].Concat(groups[2]).Concat(groups[3])) {
      if (i > 31) throw new Exception($"visibility index {i}: the engine allows 0x20 DObjs");
      if (!groups[0].Contains(i)) mask |= 1u << i;
    }
    return mask;
  }
}
