// SPDX-License-Identifier: GPL-3.0-or-later
// MeleeModelConvert --effects -- agent:w1-effects, 2026-10-09 (docs/MELEE_EFFECTS.md, "Implementación").
// Converts the user's own effect banks (Ef??Data.dat and Kirby's EfKb??.dat) to files the mod's effects renderer reads.
// Runs on the user's PC; the output is private and is never packaged in the mod (like the fighter models).
//
// Usage: MeleeModelConvert --effects <files_dir> <out_dir> [EfCoData EfMrData ...]   (default: every Ef*.dat)
// Output, per bank file, in <out_dir>/<stem>/ (stem = the file name without .dat, as melee_core.dll reports it in
// MtbFxBank.file):
//   m<i>.mtbm          effect model i of the bank's eff*DataTable (MTBM v1, source 2), written by the same Conv as the
//                      fighter models: the DLL identifies a live effect as (bank, model i) and poses it with
//                      mtb_read_effect_pose (same pre-order: joints, then each joint's DObj chain);
//   img/<hash>.png     every image a model can show: the TObjs' own and every image of their texture animations (MatAnim
//                      TexAnim), named by the hash the DLL publishes in MtbFxTex.image_hash = FNV-1a 32 over the GX image
//                      bytes (block-layout size, GxSize below) followed, for C4/C8/C14X2, by the TLUT entries (2 B each);
//   ptcl/g<k>_i<i>.png the particle textures of texture group k, image i (C4/C8: g<k>_i<i>_p<j>.png per palette j), as
//                      psDispParticles binds them (palette count: palflag & 1 -> 1, else palnum, else num);
//   effects.json       what was written (models, groups, images) and the problems met.
// Plus <out_dir>/effects_report.json (all banks).
// The particle texture bank is parsed here from its raw bytes (sysdolphin particle.c psInitDataBankLocate: u32 group count,
// u32 group offsets, each group {num, fmt, tlutfmt, width, height, u16 palnum, u16 palflag, offsets of the images then of
// the palettes}, offsets relative to the bank); the pixels are decoded by HSDRaw's GXImageConverter.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text;
using HSDRaw; using HSDRaw.Common; using HSDRaw.Common.Animation; using HSDRaw.GX; using HSDRaw.Melee.Ef; using HSDRaw.Tools;

static class FxConv {
  // ---- the hash and the size the DLL uses (core/src/mtb_fx.c mtbfx_gx_size / fx_fnv) ----
  public static int GxSize(int fmt, int w, int h) {
    int bw, bh, bb;
    switch (fmt) {
      case 0: case 8: case 14: bw = 8; bh = 8; bb = 32; break;           // I4, C4, CMPR
      case 1: case 2: case 9: bw = 8; bh = 4; bb = 32; break;            // I8, IA4, C8
      case 3: case 4: case 5: case 10: bw = 4; bh = 4; bb = 32; break;   // IA8, RGB565, RGB5A3, C14X2
      case 6: bw = 4; bh = 4; bb = 64; break;                            // RGBA8
      default: return 0;
    }
    return ((w + bw - 1) / bw) * ((h + bh - 1) / bh) * bb;
  }
  public static uint Fnv(uint h, byte[] d, int n) { for (int i = 0; i < n; i++) { h ^= d[i]; h *= 16777619u; } return h; }
  static bool IsCi(int fmt) => fmt == 8 || fmt == 9 || fmt == 10;

  // HSDRaw's DecodeTPL gives B, G, R, A per pixel (looked at: Mario's gold coins came out cyan): swapped to R, G, B, A,
  // as the fighter converter does after GetDecodedImageData.
  static byte[] Decode(int fmt, int w, int h, byte[] img, int palFmt, int colors, byte[] pal) {
    var px = IsCi(fmt) ? GXImageConverter.DecodeTPL((GXTexFmt)fmt, w, h, img, (GXTlutFmt)palFmt, colors, pal)
                       : GXImageConverter.DecodeTPL((GXTexFmt)fmt, w, h, img);
    if (px == null || px.Length < w * h * 4) return null;
    for (int i = 0; i < w * h; i++) { byte t = px[i * 4]; px[i * 4] = px[i * 4 + 2]; px[i * 4 + 2] = t; }
    return px;
  }

  static uint Be32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
  static ushort Be16(byte[] b, int o) => (ushort)(b[o] << 8 | b[o + 1]);
  static byte[] Slice(byte[] b, int o, int n) { if (o < 0 || n < 0 || o + n > b.Length) return null; var r = new byte[n]; Buffer.BlockCopy(b, o, r, 0, n); return r; }

  class Bank {
    public string Stem, Dir; public Dictionary<string, object> Rep = new(); public List<object> Problems = new();
    public Dictionary<uint, string> Images = new(); public int ImgFiles;
  }

  // ---- model images: TObj images, texture-animation images; hash -> img/<hash>.png ----
  static void AddImage(Bank bk, byte[] img, int fmt, int w, int h, byte[] tlut, int tlutFmt, int colors, string where) {
    int sz = GxSize(fmt, w, h);
    if (img == null || sz == 0) { bk.Problems.Add($"{where}: no image data or unknown format {fmt}"); return; }
    if (img.Length < sz) { bk.Problems.Add($"{where}: image buffer {img.Length} B < {sz} B (fmt {fmt} {w}x{h}): not hashed"); return; }
    uint hh = Fnv(2166136261u, img, sz);
    byte[] pal = null;
    if (IsCi(fmt)) {
      if (tlut == null || tlut.Length < colors * 2) { bk.Problems.Add($"{where}: indexed image without its palette"); return; }
      pal = tlut; hh = Fnv(hh, tlut, colors * 2);
    }
    if (bk.Images.ContainsKey(hh)) return;
    var px = Decode(fmt, w, h, Slice(img, 0, sz), tlutFmt, colors, pal);
    if (px == null) { bk.Problems.Add($"{where}: decode failed (fmt {fmt} {w}x{h})"); return; }
    string name = $"img/{hh:x8}.png";
    Directory.CreateDirectory(Path.Combine(bk.Dir, "img"));
    Png.Write(Path.Combine(bk.Dir, "img", $"{hh:x8}.png"), w, h, px);
    bk.Images[hh] = name; bk.ImgFiles++;
  }

  static void ModelImages(Bank bk, SBM_EffectModel m, int mi) {
    var root = m.RootJoint;
    if (root != null)
      foreach (var j in root.TreeList)
        if (j.Dobj != null)
          foreach (var d in j.Dobj.List) {
            var tob = d.Mobj?.Textures;
            if (tob == null) continue;
            foreach (var t in tob.List) {
              var im = t.ImageData; if (im == null) continue;
              var tl = t.TlutData;
              AddImage(bk, im.ImageData, (int)im.Format, im.Width, im.Height, tl?.TlutData, tl != null ? (int)tl.Format : 0, tl?.ColorCount ?? 0, $"m{mi} tobj");
            }
          }
    var ma = m.MaterialAnim;
    if (ma == null) return;
    foreach (var mj in ma.TreeList) {
      for (var man = mj.MaterialAnimation; man != null; man = man.Next)
        for (var ta = man.TextureAnimation; ta != null; ta = ta.Next) {
          var imgs = ta.ImageBuffers?.Array ?? Array.Empty<HSD_TexBuffer>();
          var tls = ta.TlutBuffers?.Array ?? Array.Empty<HSD_TlutBuffer>();
          foreach (var ib in imgs) {
            var im = ib?.Data; if (im == null) continue;
            if (IsCi((int)im.Format) && tls.Length > 0) {
              foreach (var tb in tls) { var tl = tb?.Data; if (tl != null) AddImage(bk, im.ImageData, (int)im.Format, im.Width, im.Height, tl.TlutData, (int)tl.Format, tl.ColorCount, $"m{mi} texanim"); }
            } else AddImage(bk, im.ImageData, (int)im.Format, im.Width, im.Height, null, 0, 0, $"m{mi} texanim");
          }
        }
    }
  }

  // ---- particle textures, from the raw bank (offsets relative to the bank, as psInitDataBankLocate relocates them) ----
  static List<object> ParticleTextures(Bank bk, byte[] b) {
    var groups = new List<object>();
    if (b == null || b.Length < 4) return groups;
    int ng = (int)Be32(b, 0);
    if (ng < 0 || 4 + ng * 4 > b.Length) { bk.Problems.Add($"particle bank: {ng} groups do not fit"); return groups; }
    Directory.CreateDirectory(Path.Combine(bk.Dir, "ptcl"));
    for (int k = 0; k < ng; k++) {
      int go = (int)Be32(b, 4 + 4 * k);
      var gr = new Dictionary<string, object> { ["group"] = k };
      groups.Add(gr);
      if (go <= 0 || go + 0x18 > b.Length) { gr["error"] = "offset outside the bank"; bk.Problems.Add($"group {k}: offset {go} outside the bank"); continue; }
      int num = (int)Be32(b, go), fmt = (int)Be32(b, go + 4), tfmt = (int)Be32(b, go + 8), w = (int)Be32(b, go + 12), h = (int)Be32(b, go + 16);
      int palnum = Be16(b, go + 20), palflag = Be16(b, go + 22);
      int pals = IsCi(fmt) ? ((palflag & 1) != 0 ? 1 : (palnum != 0 ? palnum : num)) : 0;
      int colors = fmt == 8 ? 16 : fmt == 9 ? 256 : fmt == 10 ? 16384 : 0;
      gr["num"] = num; gr["fmt"] = fmt; gr["tlut_fmt"] = tfmt; gr["width"] = w; gr["height"] = h; gr["palettes"] = pals;
      int sz = GxSize(fmt, w, h), written = 0;
      if (sz == 0 || num < 0 || num > 4096) { gr["error"] = "bad format or count"; bk.Problems.Add($"group {k}: fmt {fmt} num {num}"); continue; }
      for (int i = 0; i < num; i++) {
        int io = go + 0x18 + 4 * i;
        if (io + 4 > b.Length) break;
        var img = Slice(b, (int)Be32(b, io), sz);
        if (img == null) { bk.Problems.Add($"group {k} image {i}: outside the bank"); continue; }
        if (!IsCi(fmt)) {
          var px = Decode(fmt, w, h, img, 0, 0, null);
          if (px == null) { bk.Problems.Add($"group {k} image {i}: decode failed"); continue; }
          Png.Write(Path.Combine(bk.Dir, "ptcl", $"g{k}_i{i}.png"), w, h, px); written++;
        } else {
          for (int j = 0; j < pals; j++) {
            int po = go + 0x18 + 4 * (num + j);
            var pal = po + 4 <= b.Length ? Slice(b, (int)Be32(b, po), colors * 2) : null;
            if (pal == null) { bk.Problems.Add($"group {k} palette {j}: outside the bank"); continue; }
            var px = Decode(fmt, w, h, img, tfmt, colors, pal);
            if (px == null) { bk.Problems.Add($"group {k} image {i} palette {j}: decode failed"); continue; }
            Png.Write(Path.Combine(bk.Dir, "ptcl", $"g{k}_i{i}_p{j}.png"), w, h, px); written++;
          }
        }
      }
      gr["files"] = written;
    }
    return groups;
  }

  static string J(object o) => o switch {
    null => "null", string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n") + "\"", bool v => v ? "true" : "false",
    double d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture), float f => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
    int or long or uint => Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture),
    Dictionary<string, object> m => "{" + string.Join(", ", m.Select(kv => J(kv.Key) + ": " + J(kv.Value))) + "}",
    System.Collections.IEnumerable e => "[" + string.Join(", ", e.Cast<object>().Select(J)) + "]", _ => J(o.ToString()) };

  public static int Run(string[] a) {
    if (a.Length < 2) { Console.WriteLine("usage: MeleeModelConvert --effects <files_dir> <out_dir> [EfCoData EfMrData ...]"); return 2; }
    string files = a[0], outRoot = a[1];
    var stems = a.Length > 2 ? a.Skip(2).ToArray()
      : Directory.GetFiles(files, "Ef*.dat").Select(Path.GetFileNameWithoutExtension).OrderBy(s => s, StringComparer.Ordinal).ToArray();
    int fails = 0; var all = new List<object>();
    foreach (var stem in stems) {
      var bk = new Bank { Stem = stem, Dir = Path.Combine(outRoot, stem) };
      Directory.CreateDirectory(bk.Dir);
      var t0 = DateTime.Now; var models = new List<object>();
      try {
        var f = new HSDRawFile(Path.Combine(files, stem + ".dat"));
        var root = f.Roots.FirstOrDefault(r => r.Name.StartsWith("eff", StringComparison.Ordinal) && r.Name.EndsWith("DataTable", StringComparison.Ordinal));
        if (root == null) throw new Exception("no eff*DataTable root");
        var tab = new SBM_EffectTable(); tab._s = root.Data._s;
        bk.Rep["table"] = root.Name;
        var ms = tab.Models;
        for (int i = 0; i < ms.Length; i++) {
          var m = ms[i]; var j = m.RootJoint;
          var mr = new Dictionary<string, object> { ["model"] = i, ["frames"] = m.FrameCount };
          if (j == null) { mr["joint"] = false; models.Add(mr); continue; }
          int nj = j.TreeList.Count, inst = j.TreeList.Count(q => q.Flags.HasFlag(JOBJ_FLAG.INSTANCE) && q.Child != null);
          if (inst > 0) { mr["warning"] = "INSTANCE joints with children: the DLL does not descend into them"; bk.Problems.Add($"m{i}: {inst} INSTANCE joints with children"); }
          try {
            var cv = new Conv(bk.Dir); cv.Convert(j, Path.Combine(bk.Dir, $"m{i}.mtbm"), 2);
            mr["file"] = $"m{i}.mtbm"; mr["joints"] = cv.Rep["joints"]; mr["meshes"] = cv.Rep["meshes"]; mr["vertices"] = cv.Rep["vertices"];
            mr["triangles"] = cv.Rep["triangles"]; mr["anim"] = m.JointAnim != null; mr["matanim"] = m.MaterialAnim != null;
            mr["pobj_env_right_dynamic"] = cv.Rep["pobj_env_right_dynamic"];
          } catch (Exception e) { fails++; mr["error"] = e.Message; bk.Problems.Add($"m{i}: {e.Message}"); }
          try { ModelImages(bk, m, i); } catch (Exception e) { bk.Problems.Add($"m{i} images: {e.Message}"); }
          models.Add(mr);
        }
        var tb = tab.TextureGraphics;
        bk.Rep["particle_groups"] = tb != null ? ParticleTextures(bk, tb._s.GetData()) : new List<object>();
      } catch (Exception e) { fails++; bk.Problems.Add("bank: " + e.Message); Console.WriteLine($"{stem} FAILED: {e.Message}"); }
      bk.Rep["bank"] = stem; bk.Rep["models"] = models; bk.Rep["model_images"] = bk.ImgFiles; bk.Rep["problems"] = bk.Problems;
      bk.Rep["seconds"] = (DateTime.Now - t0).TotalSeconds;
      File.WriteAllText(Path.Combine(bk.Dir, "effects.json"), J(bk.Rep));
      int nm = models.Count(x => ((Dictionary<string, object>)x).ContainsKey("file"));
      var pg = bk.Rep.TryGetValue("particle_groups", out var g) ? (List<object>)g : new List<object>();
      Console.WriteLine($"{stem}: models {nm}/{models.Count}, model images {bk.ImgFiles}, particle groups {pg.Count} ({pg.Sum(x => ((Dictionary<string, object>)x).TryGetValue("files", out var n) ? (int)n : 0)} png), problems {bk.Problems.Count}");
      all.Add(new Dictionary<string, object> { ["bank"] = stem, ["models"] = nm, ["model_images"] = bk.ImgFiles, ["particle_groups"] = pg.Count, ["problems"] = bk.Problems.Count });
    }
    File.WriteAllText(Path.Combine(outRoot, "effects_report.json"), J(new Dictionary<string, object> { ["banks"] = all, ["failures"] = fails }));
    Console.WriteLine($"DONE effect banks {stems.Length} failures {fails}");
    return fails == 0 ? 0 : 1;
  }
}
