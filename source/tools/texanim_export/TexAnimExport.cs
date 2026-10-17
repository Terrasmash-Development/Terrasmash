// SPDX-License-Identifier: GPL-3.0-or-later
// TexAnimExport -- agent:renderer-2 (docs/ARTICLES_MODELS.md "Ronda 2 del renderer"). Exports, from the user's own files,
// every image a fighter article's MATERIAL ANIMATION can put on a TObj (HSD_TexAnim image tables), named by the hash
// melee_core.dll publishes for a live TObj (MtbFxTex.image_hash, mtb_read_draw_state v2.21): FNV-1a 32 over the GX image
// bytes (block-layout size) then, for C4/C8/C14X2, the TLUT entries -- the converter's own FxConv.GxSize / FxConv.Fnv
// (tools/model_convert/Effects.cs, linked unchanged). The renderer loads <model dir>/tex/fnv/<hash>.png when the live hash is
// not the file's texture (Pikachu's / Pichu's Thunder Jolt, Samus's grapple-beam links and throw beam, Toad's face...).
//   usage: TexAnimExport <files_dir> <out_dir>
// Walks, per fighter Pl??.dat, each article x48_items[i] (and Kirby's PlKbCp??.dat copy articles, root + 0xC + 4n) as raw
// HSDStructs: every struct reachable from the article that has the shape of an HSD_TexAnim (0x18 B: id 0..7, an image
// table of n_imagetbl ImageDescs at +0xC) gives its images; indexed images are hashed with every TLUT of the same TexAnim
// (as the effects converter does). Writes <out>/<Xx>/tex/fnv/<hash>.png (Kirby copies: <out>/Kb/...) and <out>/texanim.json.
// Runs on the user's PC; the output is private (the data-root models folder, never the mod).
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text.Json;
using HSDRaw; using HSDRaw.Common; using HSDRaw.Common.Animation; using HSDRaw.GX; using HSDRaw.Tools;

static class TexAnimExport {
  static HSDStruct Ref(HSDStruct s, int off) => s != null && s.References.TryGetValue(off, out var r) ? r : null;
  static bool IsCi(int fmt) => fmt == 8 || fmt == 9 || fmt == 10;

  static byte[] Decode(int fmt, int w, int h, byte[] img, int palFmt, int colors, byte[] pal) {
    var px = IsCi(fmt) ? GXImageConverter.DecodeTPL((GXTexFmt)fmt, w, h, img, (GXTlutFmt)palFmt, colors, pal)
                       : GXImageConverter.DecodeTPL((GXTexFmt)fmt, w, h, img);
    if (px == null || px.Length < w * h * 4) return null;
    for (int i = 0; i < w * h; i++) { byte t = px[i * 4]; px[i * 4] = px[i * 4 + 2]; px[i * 4 + 2] = t; }   // B,G,R,A -> R,G,B,A (as FxConv)
    return px;
  }

  // An HSD_TexAnim: { next, id (GXTexMapID), aobjdesc, imagetbl, tluttbl, u16 n_imagetbl, u16 n_tluttbl } (tobj.h).
  static bool LooksLikeTexAnim(HSDStruct s) {
    if (s.Length != 0x18) return false;
    uint id = (uint)s.GetInt32(4);
    int ni = s.GetInt16(0x14), nt = s.GetInt16(0x16);
    if (id > 7 || ni <= 0 || ni > 256 || nt < 0 || nt > 256) return false;
    var it = Ref(s, 0xC); if (it == null || it.Length < ni * 4) return false;
    for (int k = 0; k < ni; k++) { var d = Ref(it, 4 * k); if (d == null || d.Length != 0x18 || Ref(d, 0) == null) return false; }
    return true;
  }

  sealed class Out { public string Dir; public Dictionary<uint, string> Done = new(); public int Files; }

  static void AddImage(Out o, HSDStruct desc, HSDStruct tlut, string where, List<string> problems) {
    var img = Ref(desc, 0).GetData();
    int w = desc.GetInt16(4) & 0xFFFF, h = desc.GetInt16(6) & 0xFFFF, fmt = desc.GetInt32(8);
    int sz = FxConv.GxSize(fmt, w, h);
    if (sz == 0 || img.Length < sz) { problems.Add($"{where}: fmt {fmt} {w}x{h} buffer {img.Length} B"); return; }
    uint hh = FxConv.Fnv(2166136261u, img, sz);
    byte[] pal = null; int pfmt = 0, colors = 0;
    if (IsCi(fmt)) {
      if (tlut == null) { problems.Add($"{where}: indexed image without a TLUT"); return; }
      pal = Ref(tlut, 0)?.GetData(); pfmt = tlut.GetInt32(4); colors = tlut.GetInt16(0xC) & 0xFFFF;
      if (pal == null || pal.Length < colors * 2) { problems.Add($"{where}: TLUT too short"); return; }
      hh = FxConv.Fnv(hh, pal, colors * 2);
    }
    if (o.Done.ContainsKey(hh)) return;
    var px = Decode(fmt, w, h, img.Take(sz).ToArray(), pfmt, colors, pal);
    if (px == null) { problems.Add($"{where}: decode failed (fmt {fmt} {w}x{h})"); return; }
    Directory.CreateDirectory(Path.Combine(o.Dir, "tex", "fnv"));
    Png.Write(Path.Combine(o.Dir, "tex", "fnv", $"{hh:x8}.png"), w, h, px);
    o.Done[hh] = where; o.Files++;
  }

  static int Walk(Out o, HSDStruct root, string where, List<string> problems) {
    var seen = new HashSet<HSDStruct>(); var stack = new Stack<HSDStruct>(); stack.Push(root); int found = 0;
    while (stack.Count > 0) {
      var s = stack.Pop();
      if (s == null || !seen.Add(s) || seen.Count > 200000) continue;
      if (LooksLikeTexAnim(s)) {
        found++;
        int ni = s.GetInt16(0x14), nt = s.GetInt16(0x16);
        var it = Ref(s, 0xC); var tt = Ref(s, 0x10);
        for (int k = 0; k < ni; k++) {
          var d = Ref(it, 4 * k); int fmt = d.GetInt32(8);
          if (IsCi(fmt)) { for (int q = 0; q < nt && tt != null; q++) { var tl = Ref(tt, 4 * q); if (tl != null) AddImage(o, d, tl, $"{where} texanim img{k} tlut{q}", problems); } }
          else AddImage(o, d, null, $"{where} texanim img{k}", problems);
        }
      }
      foreach (var r in s.References.Values) stack.Push(r);
    }
    return found;
  }

  static int Main(string[] a) {
    if (a.Length < 2) { Console.WriteLine("usage: TexAnimExport <files_dir> <out_dir>"); return 2; }
    string files = a[0], outRoot = a[1];
    if (Directory.Exists(outRoot) && Directory.EnumerateFileSystemEntries(outRoot).Any()) { Console.WriteLine("out_dir is not empty: refusing"); return 3; }
    var report = new List<Dictionary<string, object>>(); var problems = new List<string>(); var outs = new Dictionary<string, Out>();
    Out OutOf(string code) { if (!outs.TryGetValue(code, out var o)) outs[code] = o = new Out { Dir = Path.Combine(outRoot, code) }; return o; }
    foreach (var c in new[] { "Mr", "Fx", "Ca", "Dk", "Kb", "Kp", "Lk", "Sk", "Ns", "Pe", "Pp", "Nn", "Pk", "Ss", "Ys", "Pr", "Mt", "Lg", "Ms", "Zd", "Cl", "Dr", "Fc", "Pc", "Gw", "Gn", "Fe" }) {
      string p = Path.Combine(files, $"Pl{c}.dat"); if (!File.Exists(p)) continue;
      var root = new HSDRawFile(p).Roots[0].Data._s;
      var list = Ref(root, 0x48); if (list == null) continue;   // SBM_FighterData x48: the article list
      var arts = list;   // x48_items: one pointer per article
      for (int i = 0; i < 16; i++) {
        var art = Ref(arts, 4 * i); if (art == null || art.Length < 0x10) continue;
        var o = OutOf(c); int before = o.Files;
        int n = Walk(o, art, $"Pl{c} art{i}", problems);
        if (n > 0) report.Add(new() { ["file"] = $"Pl{c}.dat", ["article"] = i, ["texanims"] = n, ["images_new"] = o.Files - before });
      }
    }
    foreach (var p in Directory.GetFiles(files, "PlKbCp??.dat").OrderBy(x => x)) {
      string x2 = Path.GetFileNameWithoutExtension(p).Substring(6);
      var root = new HSDRawFile(p).Roots[0].Data._s;
      for (int n = 0; n < 7; n++) {
        var art = Ref(root, 0xC + 4 * n); if (art == null || art.Length != 0x18) continue;
        var o = OutOf("Kb"); int before = o.Files;
        int k = Walk(o, art, $"PlKbCp{x2} n{n}", problems);
        if (k > 0) report.Add(new() { ["file"] = $"PlKbCp{x2}.dat", ["article"] = n, ["texanims"] = k, ["images_new"] = o.Files - before });
      }
    }
    Directory.CreateDirectory(outRoot);
    File.WriteAllText(Path.Combine(outRoot, "texanim.json"), JsonSerializer.Serialize(new Dictionary<string, object> {
      ["articles"] = report, ["images"] = outs.ToDictionary(kv => kv.Key, kv => (object)kv.Value.Done.ToDictionary(x => x.Key.ToString("x8"), x => x.Value)), ["problems"] = problems },
      new JsonSerializerOptions { WriteIndented = true }));
    foreach (var r in report) Console.WriteLine($"{r["file"]} article {r["article"]}: {r["texanims"]} texanims, {r["images_new"]} new images");
    Console.WriteLine($"images {outs.Values.Sum(o => o.Files)}, problems {problems.Count}");
    foreach (var pr in problems.Take(20)) Console.WriteLine("  " + pr);
    return 0;
  }
}
