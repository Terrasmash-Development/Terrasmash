// SPDX-License-Identifier: GPL-3.0-or-later
// Articles -- the item and accessory models the fighter pass (Program.cs) does not reach. It uses its Conv class unchanged,
// and only reads the player's own disc files. docs/ITEMS_TERRARIA.md "Ronda 3" and docs/ARTICLES_MODELS.md say what each
// one is in the game; Common/Rendering (ItemsArticles.cs, KirbyCopyArticles.cs, FighterRenderer.cs) loads them by name.
//   usage: MeleeModelConvert --articles <files_dir> <models_dir>
//   ItCo\ItCo_art{6,7,12}.mtbm           Bob-omb, Mr. Saturn and Beam Sword of Peach's pulls (ItCo.dat)
//   Pe\PlPe_art1_face{0..7}.mtbm         the eight turnip faces (PlPe.dat, article 1 under frame f of its texture animation)
//   Kb\PlKbCp??_art{n}.mtbm              the items of Kirby's copy abilities (PlKbCp??.dat)
//   <Xx>\Pl<Xx>_art{i}_spec{off}.mtbm    chain links kept in an article's special attributes (hookshot, yo-yo, belay, grapple)
//   Ss\PlSs_art4.mtbm                    the accessory of Samus's throws (the grapple beam)
//   <Xx>\tex\fnv\<hash>.png              the images a texture animation swaps in (TexAnim.cs)
using System; using System.Collections.Generic; using System.IO; using System.Linq;
using HSDRaw; using HSDRaw.Common; using HSDRaw.Common.Animation; using HSDRaw.Melee.Pl; using HSDRaw.Tools;

static class Articles {
  const int TurnipArticle = 1, TurnipFaces = 8, SamusGrapple = 4;
  static readonly int[] PulledItems = { 6, 7, 12 };
  // The fighters whose Pl??.dat has an article list (Captain Falcon, Donkey Kong, Marth, Ganondorf and Roy have none).
  static readonly string[] WithArticles = { "Mr", "Fx", "Kb", "Kp", "Lk", "Sk", "Ns", "Pe", "Pp", "Nn", "Pk", "Ss", "Ys", "Pr", "Mt", "Lg", "Zd", "Cl", "Dr", "Fc", "Pc", "Gw" };

  static HSDStruct Ref(HSDStruct s, int off) => s != null && s.References.TryGetValue(off, out var r) ? r : null;
  static HSD_JOBJ Jobj(HSDStruct s) => new HSD_JOBJ { _s = s };

  static List<object> report; static int failures;

  static void Model(string dir, string name, HSD_JOBJ root) {
    Directory.CreateDirectory(dir);
    var cv = new Conv(dir); cv.Convert(root, Path.Combine(dir, name), 1);
    report.Add(new Dictionary<string, object> { ["output"] = name, ["model"] = cv.Rep });
    Console.WriteLine($"{name}: joints {cv.Rep["joints"]} meshes {cv.Rep["meshes"]} verts {cv.Rep["vertices"]} tex {cv.Rep["textures"]}");
  }

  static void Step(string what, Action body) {
    try { body(); }
    catch (Exception e) { failures++; report.Add(new Dictionary<string, object> { ["step"] = what, ["error"] = e.ToString() }); Console.WriteLine($"{what} FAILED: {e.Message}"); }
  }

  static SBM_Article[] FighterArticles(HSDRawFile file) => file.Roots.Select(r => r.Data).OfType<SBM_FighterData>().FirstOrDefault()?.Articles?.Articles;

  /// <summary>ItCo.dat, root itPublicData +0x4: one article per ItemKind; its model joint is article +0x10, +0x0.</summary>
  static void CommonItems(string files, string outRoot) {
    var file = new HSDRawFile(Path.Combine(files, "ItCo.dat"));
    var table = Ref(file.Roots.First(r => r.Name == "itPublicData").Data._s, 0x4);
    foreach (int kind in PulledItems) Step($"ItCo art{kind}", () => {
      var joint = Ref(Ref(Ref(table, 4 * kind), 0x10), 0);
      if (joint == null) throw new Exception($"common item {kind} has no model joint");
      Model(Path.Combine(outRoot, "ItCo"), $"ItCo_art{kind}.mtbm", Jobj(joint));
    });
  }

  /// <summary>Melee picks the turnip's face by asking frame f of state 0's material animation (it_80273670). The TIMG
  /// track of that animation names the image of the TObj; the face model is the article with that image on it.</summary>
  static void TurnipFace(HSDRawFile file, string outRoot, int face) {
    var article = FighterArticles(file)[TurnipArticle];
    var matRoot = Ref(Ref(article._s, 0xC), 0x4);   // article +0xC: the state array; state 0 +0x4: matanim joint
    if (matRoot == null) throw new Exception("the turnip has no material animation");
    var model = article.Model.RootModelJoint;
    int swapped = 0;
    SetFrame(model, new HSD_MatAnimJoint { _s = matRoot }, face, ref swapped);
    if (swapped == 0) throw new Exception("no texture animation on the turnip");
    Model(Path.Combine(outRoot, "Pe"), $"PlPe_art1_face{face}.mtbm", model);
  }

  // Joint and matanim trees are walked together, as HSD_JObjAddAnimAll pairs them; DObjs pair with MatAnims in order.
  static void SetFrame(HSD_JOBJ joint, HSD_MatAnimJoint anim, int frame, ref int swapped) {
    var dobj = joint.Dobj; var mat = anim.MaterialAnimation;
    for (; dobj != null && mat != null; dobj = dobj.Next, mat = mat.Next) {
      for (var ta = mat.TextureAnimation; ta != null; ta = ta.Next) {
        if (ta.AnimationObject == null || dobj.Mobj?.Textures == null) continue;
        var images = ta.ToTOBJs();
        foreach (var tobj in dobj.Mobj.Textures.List.Where(t => t.TexMapID == ta.GXTexMapID)) {
          for (var track = ta.AnimationObject.FObjDesc; track != null; track = track.Next) {
            int index = (int)new FOBJ_Player(track).GetValue(frame);
            if (track.TexTrackType == TexTrackType.HSD_A_T_TIMG) { tobj.ImageData = images[index].ImageData; swapped++; }
            else if (track.TexTrackType == TexTrackType.HSD_A_T_TCLT) tobj.TlutData = images[index].TlutData;
          }
        }
      }
    }
    var child = joint.Child; var childAnim = anim.Child;
    for (; child != null && childAnim != null; child = child.Next, childAnim = childAnim.Next) SetFrame(child, childAnim, frame, ref swapped);
  }

  /// <summary>Kirby's copy items live in PlKbCp??.dat, root +0xC+4n (hat_dynamics[n], an Article), not in an article list.
  /// Some have no model joint on the disc (effect only) and have no file.</summary>
  static void KirbyItems(string files, string outRoot) {
    foreach (string path in Directory.GetFiles(files, "PlKbCp??.dat").OrderBy(p => p, StringComparer.OrdinalIgnoreCase)) {
      string name = Path.GetFileNameWithoutExtension(path);
      Step(name, () => {
        var root = new HSDRawFile(path).Roots.First(r => r.Name.StartsWith("ftDataKirbyCopy")).Data._s;
        for (int n = 0; n < 7; n++) {
          var article = Ref(root, 0xC + 4 * n);
          if (article == null || article.Length != 0x18) continue;
          var joint = Ref(Ref(article, 0x10), 0);
          if (joint != null) Model(Path.Combine(outRoot, "Kb"), $"{name}_art{n}.mtbm", Jobj(joint));
        }
      });
    }
  }

  /// <summary>Joint trees an article keeps in its special attributes (+0x4): the engine names them by that offset
  /// (art_source 4). Samus's article 4 is not an article at all but the holder of her throw beam's joint.</summary>
  static void Parts(string files, string outRoot, string code) {
    var articles = FighterArticles(new HSDRawFile(Path.Combine(files, $"Pl{code}.dat")));
    if (articles == null) return;
    string dir = Path.Combine(outRoot, code);
    for (int i = 0; i < articles.Length; i++) {
      var article = articles[i]?._s;
      if (article == null) continue;
      if (code == "Ss" && i == SamusGrapple) {
        var accessory = Ref(article, 0);
        if (accessory == null) throw new Exception("PlSs.dat article 4 has no joint");
        Model(dir, $"Pl{code}_art{i}.mtbm", Jobj(accessory));
        continue;
      }
      var special = Ref(article, 0x4);
      if (special == null) continue;
      var seen = new HashSet<HSDStruct>();
      // Not converted again: the article's own model, and the trail models of a long ItemModelDesc (+0x10 on), which
      // some special attributes point to as well (boomerang, arrow) and which are not chain links.
      var model = Ref(article, 0x10);
      var main = Ref(model, 0); if (main != null) seen.Add(main);
      if (model != null) foreach (var extra in model.References.Where(r => r.Key >= 0x10)) seen.Add(extra.Value);
      foreach (int off in special.References.Keys.OrderBy(k => k)) {
        var joint = special.References[off];
        // A joint descriptor is at least 0x40 bytes; the 0x14-byte records of these tables are not joints.
        if (joint.Length < 0x40 || !seen.Add(joint)) continue;
        Model(dir, $"Pl{code}_art{i}_spec{off:X2}.mtbm", Jobj(joint));
      }
    }
  }

  public static int Run(string[] a) {
    if (a.Length != 2) { Console.WriteLine("usage: MeleeModelConvert --articles <files_dir> <models_dir>"); return 2; }
    string files = a[0], outRoot = a[1];
    report = new List<object>(); failures = 0;
    Directory.CreateDirectory(outRoot);
    Step("common items", () => CommonItems(files, outRoot));
    // One read for the eight faces (each one sets every texture it animates). Lazy: a failed read is reported by each step.
    var peach = new Lazy<HSDRawFile>(() => new HSDRawFile(Path.Combine(files, "PlPe.dat")));
    for (int face = 0; face < TurnipFaces; face++) { int f = face; Step($"turnip face {f}", () => TurnipFace(peach.Value, outRoot, f)); }
    KirbyItems(files, outRoot);
    foreach (string code in WithArticles) Step($"Pl{code} article parts", () => Parts(files, outRoot, code));
    Step("texture animations", () => TexAnim.Run(files, outRoot));
    File.WriteAllText(Path.Combine(outRoot, "convert_report_articles.json"), P.J(report));
    Console.WriteLine($"Articles: {report.Count} records, {failures} failures");
    return failures == 0 ? 0 : 1;
  }
}
