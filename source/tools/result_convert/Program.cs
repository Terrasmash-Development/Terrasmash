// SPDX-License-Identifier: GPL-3.0-or-later
// ResultConvert -- agent:match-end, 2026-10-10 (docs/TERRASMASH_MODES.md, "Final de partida como Melee").
// Makes the private folder of the mod's Melee match end from the user's OWN disc files:
//   IfAll.usd (or .dat)          "GAME!" (ScInfCnt_scene_models 5) and "TIME!" (model 0), one picture per frame of the
//                                sign's own animation, over the whole 16:9 view of the HUD camera (as tools/css_convert
//                                renders "Ready" / "GO!": the same renderer, linked);
//   Pl??.dat, Pl??Nr.dat, GmRstM??.dat   the results screen poses of the 26 fighters (the demo actions Win1 / Win1Wait /
//                                Win2 / Win2Wait / Win3 / Win3Wait / Lose of Pl??.dat's DemoActionTable, their figatrees in
//                                GmRstM??.dat) baked by PoseBake into MTRA files for the mod's 3D renderer;
//   Pl??AJ.dat (--check)         one in-match action (Wait1) baked the same way with the in-match facing, so a host can
//                                compare the bake with the engine's own joint matrices (the oracle of the baker).
// Output (--out, or TERRASMASH_OUT): screen\game\N.png, screen\time\N.png, css_layout.json (the crops and the
// frame counts), poses\<Code>.mtra, check\<Code>_Wait1.mtra, convert_log.txt. Nothing is made up; the output is
// private: never copy it into the mod, its repository or a release.
//
// Usage: ResultConvert --disc <files> --out <results-folder> [--height 720] [--only Fx,Mr]
//                      [--no-signs] [--no-poses] [--check] [--dol <dol>]
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CssConvert;
using HSDRaw;
using HSDRaw.Common;
using HSDRaw.Common.Animation;
using HSDRaw.Melee;
using HSDRaw.Melee.Pl;

namespace ResultConvert
{
	static class Program
	{
		static string Disc = "", Out = "";
		static string Scripts = "";
		static int Height = 720;
		static readonly StringBuilder Report = new();
		static readonly SortedDictionary<string, object> Crops = new();

		/// <summary>The 26 fighters by Melee's CharacterKind: model code (Pl??) and results motion file code (GmRstM??).</summary>
		static readonly (int Kind, string Code, string Rst)[] Fighters =
		{
			(0, "Ca", "Ca"), (1, "Dk", "Dk"), (2, "Fx", "Fx"), (3, "Gw", "Gw"), (4, "Kb", "Kb"), (5, "Kp", "Kp"), (6, "Lk", "Lk"),
			(7, "Lg", "Lg"), (8, "Mr", "Mr"), (9, "Ms", "Ms"), (10, "Mt", "Mt"), (11, "Ns", "Ns"), (12, "Pe", "Pe"), (13, "Pk", "Pk"),
			(14, "Pp", "Pn"), (15, "Pr", "Pr"), (16, "Ss", "Ss"), (17, "Ys", "Ys"), (18, "Zd", "Zd"), (19, "Sk", "Sk"), (20, "Fc", "Fc"),
			(21, "Cl", "Cl"), (22, "Dr", "Dr"), (23, "Fe", "Fe"), (24, "Pc", "Pc"), (25, "Gn", "Gn"),
		};

		static string DolPath = "";
		static DolLayout.Results _tables;
		static bool _tablesTried;

		/// <summary>The DOL's results tables, once. Null (and a log line) when the walk fails. Scale 1 and zero offsets stay the bake defaults.</summary>
		static DolLayout.Results Tables()
		{
			if (_tablesTried)
				return _tables;
			_tablesTried = true;
			byte[] dol = DolLayout.TryLoad(Disc, DolPath, Log);
			if (dol != null && DolLayout.TryResults(dol, out DolLayout.Results r))
			{
				_tables = r;
				try
				{
					File.WriteAllText(Path.Combine(Out, "results_camera.json"), DolLayout.CompleteResultsJson(dol, r));
					Log("results_camera.json written");
				}
				catch (Exception e) { Log("results_camera.json not written: " + e.Message); }
				return r;
			}
			Log("results tables were not read from main.dol; poses keep scale 1 and results_camera.json is omitted");
			return null;
		}


		static int Main(string[] args)
		{
			bool signs = true, poses = true, check = false;
			HashSet<string> only = null;
			for (int i = 0; i < args.Length; i++)
			{
				switch (args[i])
				{
					case "--disc": Disc = args[++i]; break;
					case "--out": Out = args[++i]; break;
					case "--height": Height = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
					case "--only": only = new HashSet<string>(args[++i].Split(','), StringComparer.OrdinalIgnoreCase); break;
					case "--no-signs": signs = false; break;
					case "--no-poses": poses = false; break;
					case "--check": check = true; break;
					case "--dol": DolPath = args[++i]; break;
					case "--scripts": Scripts = args[++i]; break;
					default: Console.Error.WriteLine("unknown option " + args[i]); return 2;
				}
			}
			if (string.IsNullOrWhiteSpace(Disc))
				Disc = Environment.GetEnvironmentVariable("TERRASMASH_FILES") ?? "";
			if (string.IsNullOrWhiteSpace(Out))
				Out = Environment.GetEnvironmentVariable("TERRASMASH_OUT") ?? "";
			if (string.IsNullOrWhiteSpace(Scripts))
				Scripts = Environment.GetEnvironmentVariable("TERRASMASH_HSD_SCRIPTS") ?? "";
			if (string.IsNullOrWhiteSpace(Disc) || string.IsNullOrWhiteSpace(Out))
			{
				Console.Error.WriteLine("ResultConvert needs --disc and --out, or TERRASMASH_FILES and TERRASMASH_OUT.");
				return 2;
			}
			string full = Path.GetFullPath(Out);
			if (full.Contains(Path.Combine("tModLoader", "ModSources"), StringComparison.OrdinalIgnoreCase))
			{
				Console.Error.WriteLine("refusing to write inside ModSources: the converted files must stay outside the mod");
				return 2;
			}
			Directory.CreateDirectory(Out);
			if (Tables() == null) return 1;
			var layout = new SortedDictionary<string, object>();
			int bad = 0;
			if (signs)
			{
				string ifall = Find("IfAll");
				if (ifall == null) { Log("no IfAll.usd / IfAll.dat: no signs"); bad++; }
				else ConvertSigns(ifall, layout);
				try { ConvertArt(); }
				catch (Exception e) { bad++; Log("GmRst art unavailable: " + e.Message); }
			}
			if (poses || check)
				FighterBake.LoadCommands(Scripts);
			if (poses || check)
				foreach (var f in Fighters)
				{
					if (only != null && !only.Contains(f.Code))
						continue;
					try
					{
						if (poses) BakeResults(f.Kind, f.Code, f.Rst);
						if (check) BakeCheck(f.Kind, f.Code);
					}
					catch (Exception e)
					{
						bad++;
						Log($"{f.Code}: FAILED {e.GetType().Name}: {e.Message}");
					}
				}
			if (signs)
			{
				layout["crops"] = Crops;
				layout["source"] = "IfAll";
				layout["height"] = Height;
				File.WriteAllText(Path.Combine(Out, "css_layout.json"), Json(layout));
			}
			File.WriteAllText(Path.Combine(Out, "convert_log.txt"), Report.ToString());
			Console.WriteLine($"done: {bad} problems; log {Path.Combine(Out, "convert_log.txt")}");
			return bad == 0 ? 0 : 1;
		}

		static void Log(string s)
		{
			Console.WriteLine(s);
			Report.AppendLine(s);
		}

		static string Find(string stem)
		{
			foreach (string ext in new[] { ".usd", ".dat" })
			{
				string p = Path.Combine(Disc, stem + ext);
				if (File.Exists(p))
					return p;
			}
			return null;
		}

		// ------------------------------------------------------------------------------------------- GAME! / TIME!

		static void ConvertSigns(string path, SortedDictionary<string, object> layout)
		{
			var file = new HSDRawFile(path);
			HSDAccessor arr = file.Roots.FirstOrDefault(r => r.Name == "ScInfCnt_scene_models")?.Data;
			if (arr == null)
			{
				Log("IfAll: no ScInfCnt_scene_models");
				return;
			}
			float hudD = 0f, hudFov = 0f;
			try
			{
				HSDAccessor so = file.Roots.First(r => r.Name == "ScInfDmg_scene_data").Data;
				HSDAccessor desc = so._s.GetReference<HSDAccessor>(4)._s.GetReference<HSDAccessor>(0);
				float eyeZ = desc._s.GetReference<HSDAccessor>(0x18)._s.GetFloat(12);
				float tgtZ = desc._s.GetReference<HSDAccessor>(0x1C)._s.GetFloat(12);
				hudD = eyeZ - tgtZ;
				hudFov = desc._s.GetFloat(0x30);
			}
			catch (Exception e)
			{
				Log("IfAll: HUD camera not read (" + e.Message + "); GAME and TIME pictures are omitted");
				return;
			}
			if (!(hudD > 1f) || !(hudFov > 1f && hudFov < 179f) || !float.IsFinite(hudD) || !float.IsFinite(hudFov))
			{
				Log("IfAll: HUD camera was not read; GAME and TIME pictures are omitted");
				return;
			}
			float hudHalfH = hudD * MathF.Tan(hudFov * 0.5f * MathF.PI / 180f);
			Log($"HUD camera: eye distance {hudD}, fov {hudFov} -> half height {hudHalfH:0.####}");
			layout["sign.camera_distance"] = hudD;
			layout["sign.half_height"] = hudHalfH;
			int h = Height, w = (int)Math.Round(h * 16.0 / 9.0);
			var cam = new Cam(-hudHalfH * 16f / 9f, hudHalfH * 16f / 9f, hudHalfH, -hudHalfH, w, h, hudD);
			foreach (var (model, key) in new[] { (5, "game"), (0, "time") })
			{
				HSDAccessor desc = arr._s.GetReference<HSDAccessor>(model * 4);
				if (desc == null)
				{
					Log($"IfAll: no scene model {model}");
					continue;
				}
				var j = desc._s.GetReference<HSD_JOBJ>(0);
				var aj = desc._s.GetReference<HSDAccessor>(4)?._s.GetReference<HSD_AnimJoint>(0);
				var mj = desc._s.GetReference<HSDAccessor>(8)?._s.GetReference<HSD_MatAnimJoint>(0);
				float end = 0f;
				if (aj != null)
					foreach (HSD_AnimJoint a in aj.TreeList)
						if (a.AOBJ != null)
							end = Math.Max(end, a.AOBJ.EndFrame);
				layout[$"sign.{key}_frames"] = (int)end;
				var m = new HsdModel(j, aj, mj);
				int n = 0;
				for (int f = 0; f <= (int)end; f++, n++)
				{
					var img = new Img(cam.W, cam.Hh);
					m.Render(img, cam, new RenderSpec { Frame = f });
					Save(img, $"{key}/{f}");
				}
				Log($"IfAll model {model} ({key}): animation ends at frame {end}: {n} pictures {w}x{h}");
			}
		}

		static void Save(Img img, string key)
		{
			string path = Path.Combine(Out, "screen", key.Replace('/', Path.DirectorySeparatorChar) + ".png");
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			byte[] rgba = img.ToRgba8();
			var b = img.OpaqueBounds(0.5f / 255f) ?? (0, 0, 1, 1);
			int x0 = Math.Max(0, b.X - 1), y0 = Math.Max(0, b.Y - 1);
			int w = Math.Min(img.W - x0, b.W + 2), h = Math.Min(img.H - y0, b.H + 2);
			var crop = new byte[w * h * 4];
			for (int y = 0; y < h; y++)
				Buffer.BlockCopy(rgba, ((y0 + y) * img.W + x0) * 4, crop, y * w * 4, w * 4);
			Png.Write(path, w, h, crop);
			Crops[key] = new[] { (float)x0, y0, w, h, img.W, img.H };
		}

		        // GmRst geometry is read from the user's disc; only converted PNGs outside the mod are written.
        static void ConvertArt()
        {
            string path = Find("GmRst");
            if (path == null) { Log("GmRst unavailable: results art omitted"); return; }
            var file = new HSDRawFile(path);
            foreach (string key in new[] { "pnlsce", "flmsce" })
            {
                var scene = file.Roots.First(r => r.Name == key).Data;
                var desc = scene._s.GetReference<HSDAccessor>(0)._s.GetReference<HSDAccessor>(0);
                var root = desc._s.GetReference<HSD_JOBJ>(0);
                var aj = desc._s.GetReference<HSDAccessor>(4)?._s.GetReference<HSD_AnimJoint>(0);
                var mj = desc._s.GetReference<HSDAccessor>(8)?._s.GetReference<HSD_MatAnimJoint>(0);
                var camera = scene._s.GetReference<HSDAccessor>(4)._s.GetReference<HSDAccessor>(0);
                float distance = camera._s.GetReference<HSDAccessor>(0x18)._s.GetFloat(12)
                    - camera._s.GetReference<HSDAccessor>(0x1C)._s.GetFloat(12);
                float half = distance * MathF.Tan(camera._s.GetFloat(0x30) * MathF.PI / 360f);
                var cam = new Cam(-half*16f/9f, half*16f/9f, half, -half, (int)Math.Round(Height*16.0/9.0), Height, distance);
                var model = new HsdModel(root, aj, mj);
                if (key == "pnlsce")
                {
                    for (int port = 0; port < 4; port++)
                    {
                        int start = 29 + port * 8;
                        var img = new Img(cam.W, cam.Hh);
                        // Panel frame and navigation arrows; player-dependent names/placings are drawn at runtime.
                        model.Render(img, cam, new RenderSpec { Frame = 60,
                            Joint = i => i == start+5 || i == start+6 || i == start+7 });
                        string name = $"art/panel/{port}";
                        Save(img, name);
                        Crops.Remove(name); // a standalone panel, fitted into its runtime panel box
                    }
                }
                else
                {
                    // gmresult fn_80176BF0: the winner's franchise silhouette is one child of joint 5.
                    int[] franchise = { 0,1,2,3,5,6,13,6,6,7,9,8,6,9,4,9,10,12,13,13,2,13,6,7,9,13 };
                    var children = new List<HSD_JOBJ>();
                    for (var child = root.TreeList[5].Child; child != null; child = child.Next) children.Add(child);
                    for (int kind = 0; kind < franchise.Length; kind++)
                    {
                        var selected = new HashSet<HSD_JOBJ>();
                        void SelectBranch(HSD_JOBJ joint)
                        {
                            selected.Add(joint);
                            for (var child = joint.Child; child != null; child = child.Next) SelectBranch(child);
                        }
                        SelectBranch(children[franchise[kind]]); // TreeList includes the root's following siblings
                        var img = new Img(cam.W, cam.Hh);
                        model.Render(img, cam, new RenderSpec { Frame = 40, Joint = i => selected.Contains(model.Joints[i]) });
                        // The original scene sets this material to the winning port/team colour.
                        for (int i = 0; i < img.Px.Length; i += 4) img.Px[i] = img.Px[i+1] = img.Px[i+2] = img.Px[i+3];
                        Save(img, $"art/winner/{kind}");
                    }
                }
            }
            Log("GmRst: 4 panel frames and 26 winner silhouettes converted from pnlsce/flmsce");
        }

		// ------------------------------------------------------------------------------------------- victory props (ft_0BEC.c)
		// The articles a demo fighter holds or spawns in its victory poses, from ft/ft_0BEC.c (Win1/Win2/Win3, as patched
		// by the required Slippi codes); no other fighter spawns anything (ft_0BF0.c's poses are the Classic ending's, not
		// the results screen's, and Falco's wins have no case in the switch even though his blaster article exists).
		//   Fox Win1/Win2: the blaster gun (article 1, it_802AE994) attached to FtPart_RThumbNb, scale
		//     1 x model_scaling x the article's common-attr x60 (it_8026BAE8).
		//   Ness Win3: the bat (article 9, it_802AD590) attached to FtPart_RThumbNb, 0.8 x.
		//   Dr. Mario Win2: two pills (article 1, itDrMarioPill_802C09C4) pinned to his root by the pill's on_accessory,
		//     0.71428 x, juggling with the item states' own anims: msid 1 (item_gobj) -> state 5 -> state desc [4],
		//     msid 0 (x1984_heldItemSpec) -> state 4 -> desc [3].
		sealed class VictoryPropSpec
		{
			public string Set;          // the winning variant's prop set ("Win1" / "Win2" / "Win3")
			public int Article;         // index into Pl<code>.dat's article table
			public bool HandAttach;     // attach to FtPart_RThumbNb (the game's part_to_joint table in PlCo.dat)
			public float Mul;           // the it_8026BAE8 multiplier from ft_0BEC.c
			public int[] PillStates;    // set for a pinned, self-animated prop: the item state desc indices, one prop each
		}

		static readonly (string Code, int FtKind, VictoryPropSpec[] Specs)[] VictoryProps =
		{
			("Fx", 1, new[] { new VictoryPropSpec { Set = "Win1", Article = 1, HandAttach = true, Mul = 1f },
			                  new VictoryPropSpec { Set = "Win2", Article = 1, HandAttach = true, Mul = 1f } }),
			("Ns", 8, new[] { new VictoryPropSpec { Set = "Win3", Article = 9, HandAttach = true, Mul = 0.8f } }),
			("Dr", 0x15, new[] { new VictoryPropSpec { Set = "Win2", Article = 1, Mul = 0.7142857f, PillStates = new[] { 4, 3 } } }),
		};

		static SBM_BoneLookupTable[] BoneTables;

		static SBM_BoneLookupTable BoneTable(int ftKind)
		{
			if (BoneTables == null)
			{
				SBM_ftLoadCommonData common = null;
				foreach (var r in new HSDRawFile(Path.Combine(Disc, "PlCo.dat")).Roots)
					if (r.Data is SBM_ftLoadCommonData c)
						common = c;
				if (common == null)
					throw new InvalidDataException("PlCo.dat has no ftLoadCommonData (the bone tables)");
				BoneTables = common.BoneTables.Array;
			}
			return BoneTables[ftKind];
		}

		static void BakeVictoryProps(FighterBake bake, string code)
		{
			foreach (var (vc, ftKind, specs) in VictoryProps)
			{
				if (vc != code)
					continue;
				foreach (VictoryPropSpec spec in specs)
				{
					var set = new BakedPropSet { Name = spec.Set };
					var art = bake.Data.Articles.Articles[spec.Article];
					float scl = bake.ModelScale * art.Parameters.ModelScale * spec.Mul;
					string model = $"{code}/Pl{code}_art{spec.Article}.mtbm";
					if (spec.PillStates != null)
					{
						foreach (int st in spec.PillStates)
							set.Props.Add(bake.BakeAnimatedProp(model, art, -1, scl, art.ItemState.Array[st], false));
						Log($"{code} {spec.Set}: pill state {string.Join(" and ", spec.PillStates.Select(s => s))} -> {set.Props.Count} props, " +
						    $"scl {scl}, {set.Props[0].Frames} frames each");
					}
					else
					{
						int joint = BoneTable(ftKind).RThumb2;   // FtPart_RThumbNb in the fighter's joint order
						set.Props.Add(bake.BakeRigidProp(model, art, joint, scl));
						Log($"{code} {spec.Set}: article {spec.Article} at joint {joint}, scl {scl}");
					}
					bake.PropSets.Add(set);
				}
			}
		}

// ------------------------------------------------------------------------------------------- poses

		static (FighterBake Bake, SBM_FighterData Data) Load(int kind, string code)
		{
			string pl = Path.Combine(Disc, $"Pl{code}.dat"), nr = Path.Combine(Disc, $"Pl{code}Nr.dat");
			if (!File.Exists(pl) || !File.Exists(nr))
				throw new FileNotFoundException($"Pl{code}.dat / Pl{code}Nr.dat not in {Disc}");
			SBM_FighterData fd = null;
			foreach (var r in new HSDRawFile(pl).Roots)
				if (r.Data is SBM_FighterData d)
					fd = d;
			if (fd == null)
				throw new InvalidDataException($"Pl{code}.dat has no fighter data");
			HSD_JOBJ root = null;
			foreach (var r in new HSDRawFile(nr).Roots)
				if (r.Name.EndsWith("_joint", StringComparison.Ordinal) && !r.Name.Contains("anim", StringComparison.OrdinalIgnoreCase))
				{
					root = r.Data as HSD_JOBJ ?? new HSD_JOBJ { _s = r.Data._s };
					break;
				}
			if (root == null)
				throw new InvalidDataException($"Pl{code}Nr.dat has no joint root");
			return (new FighterBake(code, kind, root, fd), fd);
		}

		/// <summary>A figatree out of a concatenation of small archives (GmRstM??.dat's data, Pl??AJ.dat): [off, off + size).</summary>
		static HSD_FigaTree Figatree(byte[] blob, int off, int size)
		{
			if (off < 0 || size <= 0 || off + size > blob.Length)
				return null;
			var tmp = Path.Combine(Path.GetTempPath(), $"result_convert_{Environment.ProcessId}.dat");
			File.WriteAllBytes(tmp, blob.AsSpan(off, size).ToArray());
			try
			{
				var f = new HSDRawFile(tmp);
				var r = f.Roots.FirstOrDefault();
				return r?.Data as HSD_FigaTree ?? (r != null ? new HSD_FigaTree { _s = r.Data._s } : null);
			}
			finally
			{
				try { File.Delete(tmp); } catch (Exception) { }
			}
		}

		static readonly string[] ResultActions = { "Win1", "Win1Wait", "Win2", "Win2Wait", "Win2Wait1", "Win3", "Win3Wait", "Lose" };

		static void BakeResults(int kind, string code, string rst)
		{
			var (bake, fd) = Load(kind, code);
			string gm = Path.Combine(Disc, $"GmRstM{rst}.dat");
			if (!File.Exists(gm))
				throw new FileNotFoundException(gm);
			byte[] file = File.ReadAllBytes(gm);
			// the data section of an HSD archive starts at 0x20; the demo action offsets count from there
			byte[] data = file.AsSpan(0x20).ToArray();
			DolLayout.Results tables = Tables();
			if (tables != null && tables.Scale != null && (uint)kind < (uint)tables.Scale.Length && float.IsFinite(tables.Scale[kind]) && tables.Scale[kind] > 0f)
				bake.ResultScale = tables.Scale[kind];
			if (tables != null && tables.Cam != null && (uint)kind < (uint)tables.Cam.Length && tables.Cam[kind] != null && tables.Cam[kind].Length >= 12)
			{
				Array.Copy(tables.Cam[kind], 0, bake.CamX0, 0, 8);
				Array.Copy(tables.Cam[kind], 8, bake.CamX20, 0, 4);
			}
			if (tables != null && tables.SlotX != null && (uint)kind < (uint)tables.SlotX.Length && tables.SlotX[kind] != null && tables.SlotX[kind].Length >= 4)
				Array.Copy(tables.SlotX[kind], 0, bake.SlotOffX, 0, 4);
			if (tables != null && tables.SlotY != null && (uint)kind < (uint)tables.SlotY.Length && tables.SlotY[kind] != null && tables.SlotY[kind].Length >= 4)
				Array.Copy(tables.SlotY[kind], 0, bake.SlotOffY, 0, 4);
			bake.Facing = kind == 3 ? -1f : 0f;   // fn_8017A67C: Mr. Game & Watch faces -1, the others 0 (the camera)
			var table = fd.DemoActionTable?.Commands ?? Array.Empty<SBM_FighterAction>();
			int done = 0;
			foreach (string want in ResultActions)
			{
				SBM_FighterAction act = table.FirstOrDefault(a => (a.Name ?? "").EndsWith("_ACTION_" + want + "_figatree", StringComparison.Ordinal));
				if (act == null || act.AnimationSize <= 0)
					continue;
				HSD_FigaTree tree = Figatree(data, act.AnimationOffset, act.AnimationSize);
				if (tree == null)
				{
					bake.Notes.Add($"{code} {want}: figatree not readable at 0x{act.AnimationOffset:X} (0x{act.AnimationSize:X})");
					continue;
				}
				var ev = FighterBake.ScriptEvents(act, bake.Notes);
				string name = want == "Win2Wait1" ? "Win2Wait" : want;
				bool loop = (act.Flags & 0x40000000u) != 0; // Fighter.x594_b1_loop, from the demo action table
				var a = bake.Bake(name, tree, loop, 0, ev, bake.Facing);
				done++;
				Log($"{code} {want}: {a.Frames} frames, {bake.Joints.Count} joints, {bake.DObjCount} DObjs, {ev.Count} script events " +
				    $"({string.Join(" ", ev.Select(e => $"f{e[0]}:{e[1]}/{e[2]}/{e[3]}"))})");
			}
			foreach (string n in bake.Notes.Distinct())
				Log("  note: " + n);
			BakeVictoryProps(bake, code);
			string outp = Path.Combine(Out, "poses", code + ".mtra");
			bake.Write(outp);
			Log($"{code}: {done} results animations -> {outp} ({new FileInfo(outp).Length / 1024} KB); model scale {bake.ModelScale}, " +
			    $"name tag height {bake.NameTagHeight}, result scale {bake.ResultScale}, facing {bake.Facing}");
		}

		static void BakeCheck(int kind, string code)
		{
			var (bake, fd) = Load(kind, code);
			string ajPath = Path.Combine(Disc, $"Pl{code}AJ.dat");
			byte[] aj = File.ReadAllBytes(ajPath);
			var acts = fd.FighterActionTable?.Commands ?? Array.Empty<SBM_FighterAction>();
			// the common action Wait (table entry 2: "..._ACTION_Wait1_figatree" for some fighters, "..._ACTION_Wait_figatree" for others)
			SBM_FighterAction wait = acts.Length > 2 && (acts[2].Name ?? "").Contains("_ACTION_Wait") ? acts[2]
				: acts.FirstOrDefault(a => (a.Name ?? "").EndsWith("_ACTION_Wait1_figatree", StringComparison.Ordinal) || (a.Name ?? "").EndsWith("_ACTION_Wait_figatree", StringComparison.Ordinal));
			if (wait == null)
				throw new InvalidDataException($"Pl{code}.dat has no Wait action");
			HSD_FigaTree tree = Figatree(aj, wait.AnimationOffset, wait.AnimationSize);
			if (tree == null)
				throw new InvalidDataException($"Pl{code}AJ.dat: Wait1 not readable");
			// the in-match facing of a fighter created facing right (+1)
			var a = bake.Bake("Wait1", tree, true, 0, FighterBake.ScriptEvents(wait, bake.Notes), 1f);
			string outp = Path.Combine(Out, "check", code + "_Wait1.mtra");
			bake.Write(outp);
			// the joints the fighter's dynamics move (capes, hair, ties, tails): the oracle reports them apart
			File.WriteAllText(Path.Combine(Out, "check", code + "_dynamics.txt"), string.Join(",", bake.DynamicJoints()));
			// the joints the Wait figatree animates (the others keep what the fighter's earlier animations left in the engine)
			var tracked = new List<int>();
			for (int j = 0; j < tree.Nodes.Count; j++)
				if (tree.Nodes[j].Tracks.Count > 0)
					tracked.Add(j);
			File.WriteAllText(Path.Combine(Out, "check", code + "_tracked.txt"), string.Join(",", tracked));
			Log($"{code} check: Wait1 {a.Frames} frames -> {outp}");
		}

		// ------------------------------------------------------------------------------------------- json

		static string Json(object o)
		{
			var sb = new StringBuilder();
			Write(sb, o, 0);
			return sb.ToString();
		}

		static void Write(StringBuilder sb, object o, int depth)
		{
			switch (o)
			{
				case null: sb.Append("null"); break;
				case string s: sb.Append('"').Append(s.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"'); break;
				case float f: sb.Append(f.ToString("R", CultureInfo.InvariantCulture)); break;
				case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
				case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
				case bool b: sb.Append(b ? "true" : "false"); break;
				case float[] fa: sb.Append('[').Append(string.Join(",", fa.Select(x => x.ToString("R", CultureInfo.InvariantCulture)))).Append(']'); break;
				case System.Collections.IDictionary dict:
					sb.Append("{\n");
					bool first = true;
					foreach (System.Collections.DictionaryEntry e in dict)
					{
						if (!first) sb.Append(",\n");
						first = false;
						sb.Append(new string(' ', depth * 2 + 2)).Append('"').Append(e.Key).Append("\": ");
						Write(sb, e.Value, depth + 1);
					}
					sb.Append('\n').Append(new string(' ', depth * 2)).Append('}');
					break;
				default: sb.Append('"').Append(o).Append('"'); break;
			}
		}
	}
}
