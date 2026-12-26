// SPDX-License-Identifier: GPL-3.0-or-later
// CssConvert -- agent:w1-css, 2026-10-09.
// Makes the private picture folder of the mod's Melee character select screen from the user's OWN disc files:
//   MnSlChr.usd (or .dat)  the select screen's scene: camera, fog, background, menu, hand, token, "ready to fight"
//   IfAll.usd   (or .dat)  the match start's "Ready" and "GO!" (ScInfCnt_scene_models 3 and 4)
//   MnMaAll.usd (or .dat)  the main menu's option bar (MenMainCursor_Top), for the select screen's mode panel (agent:melee-ui)
//   menu01.hps, menu3.hps  the screen's songs (copied as they are; the mod has its own .hps decoder)
// Output (--out, or TERRASMASH_OUT): screen\*.png named by the keys the mod's CssPainter asks for, css_layout.json,
// preview.png. Everything is rendered from the disc's own meshes, textures and animations by HsdRender (no picture
// is made up). The output is private: never copy it into the mod, its repository or a release.
//
// Usage: CssConvert --disc <files> --out <css-folder> [--height 1080] [--dol <dol>]
//        (or TERRASMASH_FILES and TERRASMASH_OUT when the flags are omitted)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HSDRaw;
using HSDRaw.Common;
using HSDRaw.Common.Animation;
using HSDRaw.Melee.Mn;

namespace CssConvert
{
	static class Program
	{
		static string Disc = "", Out = "", DolPath = "";
		static int Height = 1080;
		static readonly StringBuilder Report = new();
		static readonly SortedDictionary<string, object> Geo = new();
		static byte[] Dol;
		static bool HaveCam;

		/// <summary>Every picture is saved cropped to its visible pixels; this records where the crop sits in the
		/// picture's nominal box: key -> [x, y, w, h, full w, full h] (pixels). The mod draws the crop at that place.</summary>
		static readonly SortedDictionary<string, object> Crops = new();
		static long _pixels;

		// The camera of MnSelectChrDataTable. Left at 0 until the file's own camera is read. No backup distance.
		static float D, HalfH;
		static float Ppu => Height / (2f * HalfH);
		static int Width => (int)Math.Round(Height * 16.0 / 9.0);
		static float HalfW => HalfH * 16f / 9f;

		static int Main(string[] args)
		{
			for (int i = 0; i + 1 < args.Length; i += 2)
			{
				switch (args[i])
				{
					case "--disc": Disc = args[i + 1]; break;
					case "--out": Out = args[i + 1]; break;
					case "--height": Height = int.Parse(args[i + 1], CultureInfo.InvariantCulture); break;
					case "--dol": DolPath = args[i + 1]; break;
					default: Console.Error.WriteLine("unknown option " + args[i]); return 2;
				}
			}
			if (string.IsNullOrWhiteSpace(Disc))
				Disc = Environment.GetEnvironmentVariable("TERRASMASH_FILES") ?? "";
			if (string.IsNullOrWhiteSpace(Out))
				Out = Environment.GetEnvironmentVariable("TERRASMASH_OUT") ?? "";
			if (string.IsNullOrWhiteSpace(Disc) || string.IsNullOrWhiteSpace(Out))
			{
				Console.Error.WriteLine("CssConvert needs --disc and --out, or TERRASMASH_FILES and TERRASMASH_OUT.");
				return 2;
			}
			string full = Path.GetFullPath(Out);
			if (full.Contains(Path.Combine("tModLoader", "ModSources"), StringComparison.OrdinalIgnoreCase))
			{
				Console.Error.WriteLine("refusing to write inside ModSources: the converted files must stay outside the mod");
				return 2;
			}
			Directory.CreateDirectory(Path.Combine(Out, "screen"));
			Dol = DolLayout.TryLoad(Disc, DolPath, Log);
            if (!DolLayout.Supported(Dol)) { Log("UI layout requires NTSC 1.02 main.dol (--dol)"); return 1; }
            DolLayout.CssControls(Dol, Geo);

			string css = FirstExisting("MnSlChr.usd", "MnSlChr.dat");
			string ifall = FirstExisting("IfAll.usd", "IfAll.dat");
			if (css == null)
			{
				Console.Error.WriteLine($"no MnSlChr.usd / .dat in {Disc}");
				return 1;
			}
			Log($"source {css}");
			var layout = new SortedDictionary<string, object>();
			ConvertCss(css, layout);
			if (ifall != null)
				ConvertCountdown(ifall, layout);
			else
				Log("no IfAll.usd / .dat: no Ready / GO pictures");
			string mnma = FirstExisting("MnMaAll.usd", "MnMaAll.dat");
			if (mnma != null)
				ConvertMenu(mnma, layout);
			else
				Log("no MnMaAll.usd / .dat: no menu art (the mode panel draws its stand-in)");
			foreach (string song in new[] { "menu01.hps", "menu3.hps" })
			{
				string src = Path.Combine(Disc, song);
				if (File.Exists(src))
				{
					File.Copy(src, Path.Combine(Out, song), overwrite: true);
					Log($"copied {song} ({new FileInfo(src).Length} bytes)");
				}
			}
			layout["crops"] = Crops;
			Log($"pictures: {Crops.Count}, {_pixels / 1e6:0.0} megapixels in all (about {_pixels * 4 / 1048576} MB of textures)");
			layout["source"] = Path.GetFileName(css);
			layout["height"] = Height;
			File.WriteAllText(Path.Combine(Out, "css_layout.json"), Json(layout));
			if (Geo.Count > 0)
				File.WriteAllText(Path.Combine(Out, "css_geometry.json"), Json(Geo));
			else
				Log("css_geometry.json omitted (nothing measured)");
			File.WriteAllText(Path.Combine(Out, "convert_log.txt"), Report.ToString());
			Console.WriteLine($"done: {Out}");
			return 0;
		}

		static string FirstExisting(params string[] names)
		{
			foreach (string n in names)
			{
				string p = Path.Combine(Disc, n);
				if (File.Exists(p))
					return p;
			}
			return null;
		}

		static void Log(string s)
		{
			Console.WriteLine(s);
			Report.AppendLine(s);
		}

		// ------------------------------------------------------------------------------------------- the select screen

		static Cam FullView() => new(-HalfW, HalfW, HalfH, -HalfH, Width, Height, D);

		/// <summary>A camera over a CSS box (units at z = 0), at the screen's pixel density.</summary>
		static Cam BoxView(float l, float r, float t, float b)
			=> new(l, r, t, b, Math.Max(1, (int)Math.Round((r - l) * Ppu)), Math.Max(1, (int)Math.Round((t - b) * Ppu)), D);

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
			_pixels += (long)w * h;
		}

		static Img Render(HsdModel m, Cam cam, RenderSpec spec, (float, float, float, float)? clear = null)
		{
			var img = new Img(cam.W, cam.Hh);
			if (clear is { } c)
				img.Clear(c.Item1, c.Item2, c.Item3, c.Item4);
			m.Render(img, cam, spec);
			return img;
		}

		/// <summary>The menu joints that never change (frame 20: the six unlockable portraits slid out).</summary>
		static bool StaticMenuJoint(int i) => i < 36 || (i >= 37 && i <= 39);

		static Cam[] PanelCam;

		static Cam PanelView(int port) => PanelCam != null && (uint)port < (uint)PanelCam.Length ? PanelCam[port] : null;

		/// <summary>Joint indices of each port's pieces in the menu model (the screen's door table).</summary>
		static readonly int[] PanelBg = { 41, 42, 43, 44 }, Emblem = { 46, 47, 48, 49 }, Costume = { 51, 52, 53, 54 };

		static readonly int[] TabRoot = { 165, 167, 169, 171 };

		static void ConvertCss(string path, SortedDictionary<string, object> layout)
		{
			var file = new HSDRawFile(path);
			var t = file.Roots.First(r => r.Name.EndsWith("MnSelectChrDataTable")).Data as SBM_SelectChrDataTable;
			HSD_Camera cam = t.Camera;
			HaveCam = false;
			if (cam != null && cam.ProjectionType == CameraProjection.PERSPECTIVE && cam.eye != null && cam.FieldOfView > 0f)
			{
				float dist = cam.eye.V3 - (cam.target?.V3 ?? 0f);
				float hh = dist * MathF.Tan(cam.FieldOfView * 0.5f * MathF.PI / 180f);
				if (dist > 1f && hh > 1e-3f && float.IsFinite(hh))
				{
					D = dist;
					HalfH = hh;
					HaveCam = true;
				}
			}
			if (!HaveCam)
			{
				Log("MnSlChr camera was not read; pictures and the camera block of css_geometry.json are omitted");
				return;
			}
			Log($"camera: eye distance {D}, fov {cam.FieldOfView}, aspect {cam.Aspect} -> half height {HalfH:0.####}, {Ppu:0.###} px per unit at {Width}x{Height}");
			layout["camera.distance"] = D;
			layout["camera.half_height"] = HalfH;
			Geo["camera.distance"] = D;
			Geo["camera.fov_y"] = cam.FieldOfView;
			if (cam.Aspect > 0f && float.IsFinite(cam.Aspect))
				Geo["camera.aspect"] = cam.Aspect;
			(float, float, float, float)? clear = (0f, 0f, 0f, 1f);
			(float, float, float, float, float)? fog = null;
			if (t.Fog != null)
			{
				var fc = t.Fog.Color;
				fog = (t.Fog.Start, t.Fog.End, fc.R / 255f, fc.G / 255f, fc.B / 255f);
				clear = (fc.R / 255f, fc.G / 255f, fc.B / 255f, 1f);
				Log($"fog: type {t.Fog.Type} start {t.Fog.Start} end {t.Fog.End} colour {fc}");
			}

			var bg = new HsdModel(t.BackgroundModel, t.BackgroundAnimation, t.BackgroundMaterialAnimation) { Fog = fog };
			var menu = new HsdModel(t.MenuModel, t.MenuAnimation, t.MenuMaterialAnimation) { Fog = fog };
            MeasureExtra(menu);
			var hand = new HsdModel(t.HandModel, t.HandAnimation, t.HandMaterialAnimation);
			var token = new HsdModel(t.TokenModel, t.TokenAnimation, t.TokenMaterialAnimation);
			var press = t.PressStartModel != null ? new HsdModel(t.PressStartModel, t.PressStartAnimation, t.PressStartMaterialAnimation) : null;

			// bg: the background and the menu's fixed parts (portraits, bands, BACK), the whole 16:9 view.
			Img full = Render(bg, FullView(), new RenderSpec { Frame = 0 }, clear);
			int tris = menu.Render(full, FullView(), new RenderSpec { Frame = 20, Joint = StaticMenuJoint });
			Save(full, "bg");
			Log($"bg: {full.W}x{full.H}, menu triangles {tris}");

			// The mode name (joint 36): frame 3 = the VS_STAMINA row's picture (HP), frame 0 = VS_MELEE's (200%, SMASH).
			// The box is the joint's opaque pixels in the file's camera, plus a small pad so the crop is not flush.
			Cam modeBox = null;
			if (TryOpaque(menu, new RenderSpec { Frame = 0f, Joint = i => i == 36 }, out float ml, out float mr, out float mt, out float mb))
			{
				float pad = Math.Max(mr - ml, mt - mb) * 0.08f;
				modeBox = BoxView(ml - pad, mr + pad, mt + pad, mb - pad);
				Geo["mode_image"] = new[] { modeBox.L, modeBox.R, modeBox.T, modeBox.B };
                Geo["mode_name"] = new[] { ml, mr, mt, mb };
				layout["box.mode"] = new[] { modeBox.L, modeBox.R, modeBox.T, modeBox.B };
				Log($"mode box measured {ml:0.###}..{mr:0.###}, {mb:0.###}..{mt:0.###}");
			}
			else
				Log("mode joint 36 had no opaque pixels; mode pictures omitted");
			if (modeBox != null)
			{
			foreach (var (key, frame) in new[] { ("mode/0", 3f), ("mode/1", 0f), ("mode/2", 0f), ("mode/teams", 1f) })
				Save(Render(menu, modeBox, new RenderSpec { Frame = frame, Joint = i => i == 36 }), key);
			// agent:melee-ui: the mode box's word for TERRASMASH, composed from the letters of Melee's own mode words (frames
			// 0 MELEE, 1 TEAM BATTLE, 5 SPECIAL, 2 SPECIAL CAMERA, 3 SPECIAL STAMINA...), in the same black italic.
			try
			{
				// One row (DObj) of the box at a time: 0 the big word, 1 the special mode's word, 2 the small third row.
				// The whole box per frame; the rows (big word / special mode word / third row) are split by the empty lines.
				var letters = new Dictionary<char, Img>();
				foreach (var (frame, text) in new[] { (0f, "MELEE"), (1f, "TEAM|BATTLE"), (5f, "SPECIAL"), (3f, "SPECIAL|STAMINA"), (2f, "SPECIAL|CAMERA"), (4f, "SPECIAL|SUPER|SUDDEN DEATH"), (7f, "SPECIAL|GIANT"), (8f, "SPECIAL|TINY"), (9f, "SPECIAL|INVISIBLE"), (10f, "SPECIAL|SINGLE-|BUTTON"), (6f, "SPECIAL|FIXED-|CAMERA") })
					GlyphCutter.Harvest(letters, Render(menu, modeBox, new RenderSpec { Frame = frame, Joint = i => i == 36 }), text, 16f, false, Log);
				// agent:css-fix-2: TERRA / SMASH on two rows laid out like TEAM / BATTLE (frame 1), the way Melee writes its
				// two-word modes in this box; one row only if that fails.
				Img word = GlyphCutter.ComposeRows(letters, "TERRA|SMASH", Render(menu, modeBox, new RenderSpec { Frame = 1f, Joint = i => i == 36 }), 16f, Log)
				           ?? GlyphCutter.Compose(letters, "TERRASMASH", modeBox.W, modeBox.Hh, 16f, Log);
				if (word != null)
					Save(word, "mode/terrasmash");
			}
			catch (Exception e) { Log("mode/terrasmash not composed: " + e.Message); }
			}

			// Per port: the panel in the port's colour (frames 2, 0, 8, 1), as a CPU (7) and closed (3, with the door).
			int[] colourFrame = { 2, 0, 8, 1 };
			PanelCam = new Cam[4];
			var panelLeft = new float[4];
			bool anyPanel = false;
			float panelW = 0f, panelTop = 0f, panelBottom = 0f, panelPad = 0f;
			for (int p = 0; p < 4; p++)
			{
				int pb = PanelBg[p];
				if (!TryOpaque(menu, new RenderSpec { Frame = colourFrame[p], Joint = i => i == pb }, out float l, out float r, out float panelT, out float b))
				{
					Log($"panel {p}: bounds not measured; its pictures are skipped");
					continue;
				}
				float pad = Math.Max(r - l, panelT - b) * 0.08f;
				PanelCam[p] = BoxView(l - pad, r + pad, panelT + pad, b - pad);
				panelLeft[p] = l;
				if (!anyPanel)
				{
					panelW = r - l;
					panelTop = panelT;
					panelBottom = b;
					panelPad = pad;
					anyPanel = true;
				}
			}
			if (anyPanel)
			{
				Geo["panel.left"] = panelLeft;
				Geo["panel.width"] = panelW;
				Geo["panel.top"] = panelTop;
				Geo["panel.bottom"] = panelBottom;
				Geo["panel.margin"] = panelPad;
				layout["panel.margin"] = panelPad;
			}
			for (int p = 0; p < 4; p++)
			{
				if (PanelCam[p] == null)
					continue;
				int pb = PanelBg[p];
				Save(Render(menu, PanelCam[p], new RenderSpec { Frame = colourFrame[p], Joint = i => i == pb }), $"panel/{p}/human");
				Save(Render(menu, PanelCam[p], new RenderSpec { Frame = 7, Joint = i => i == pb }), $"panel/{p}/cpu");
				Save(Render(menu, PanelCam[p], new RenderSpec { Frame = 3, Joint = i => i == pb }), $"panel/{p}/closed");
				// The HMN / CPU / NA tab: frame 1 = HMN, 0 = CPU, 2 = closed (the screen's {1, 0, 0, 2} by p_kind).
				int root = TabRoot[p];
				foreach (var (kind, frame) in new[] { ("human", 1f), ("cpu", 0f), ("closed", 2f) })
					Save(Render(menu, PanelCam[p], new RenderSpec { Frame = frame, Joint = i => i == root + 1, Dobj = (j, d) => d <= 1 }), $"tab/{p}/{kind}");
			}
			WriteDoors(menu);
			WriteIcons(menu);

			// The fighters' big pictures: emblem + costume of P1's door at frame = HUD index (costume 0); the mod moves
			// them to the other doors (same joints, same offsets as the panels).
			var cells = Cells();
			if (PanelCam[0] == null)
				Log("portraits skipped: panel 0 was not measured");
			else
			for (int c = 0; c < cells.Length; c++)
			{
				int hud = cells[c];
				Save(Render(menu, PanelCam[0], new RenderSpec { Frame = hud, Joint = i => i == Emblem[0] || i == Costume[0] }), $"portrait/{c}");
			}
			Log($"portraits: {cells.Length}");
			// agent:melee-ui: the other costumes of each fighter (frame = HUD index + 30 * costume, the screen's
			// mnCharSel_8025D5AC on both joints): portrait/{cell}/{costume} for costume 1.., costume 0 stays portrait/{cell}.
			int[] costumes = CostumeCounts();
			int extra = 0;
			for (int c = 0; c < cells.Length && PanelCam[0] != null; c++)
				for (int k = 1; k < costumes[c]; k++, extra++)
					Save(Render(menu, PanelCam[0], new RenderSpec { Frame = cells[c] + 30 * k, Joint = i => i == Emblem[0] || i == Costume[0] }), $"portrait/{c}/{k}");
			Log($"costume portraits: {extra} (costumes 1.. of every cell)");

			// The hand: its three pictures (0 pointing, 1 holding a token, 2 open), and the port badge (frame 4 * port).
			// The picture includes the joint origin, which the mod treats as the cursor.
			if (TryOpaque(hand, new RenderSpec { Frame = 0f, Joint = i => i == 2 }, out float hl, out float hr, out float ht, out float hb))
			{
				float l0 = Math.Min(0f, hl), r0 = Math.Max(0f, hr), t0 = Math.Max(0f, ht), b0 = Math.Min(0f, hb);
				var handBox = BoxView(l0, r0, t0, b0);
				Geo["hand.w"] = r0 - l0;
				Geo["hand.h"] = t0 - b0;
				M43[] hw = hand.World(new RenderSpec { Frame = 0f });
				if (hw.Length > 2 && float.IsFinite(hw[2].L))
					Geo["hand.z"] = hw[2].L;
                Geo["fingertip.dx"] = (r0-l0) * 0.75f;
                Geo["fingertip.dy"] = -(t0-b0) * 0.125f; // authored cursor target within the measured hand

				for (int st = 0; st < 3; st++)
					Save(Render(hand, handBox, new RenderSpec { Frame = st, Joint = i => i == 2 }), $"hand/{st}");
			}
			else
				Log("hand joint 2 had no opaque pixels; hand pictures omitted");
			// One box for the four ports' badges: P2 to P4 are wider than P1, and P1's box cut their right edge.
			float bl = float.MaxValue, br = float.MinValue, bt = float.MinValue, bb = float.MaxValue;
			for (int p = 0; p < 4; p++)
				if (TryOpaque(hand, new RenderSpec { Frame = 4 * p, Joint = i => i == 3 }, out float pl, out float pr, out float pt, out float pb))
				{
					bl = Math.Min(bl, pl); br = Math.Max(br, pr); bt = Math.Max(bt, pt); bb = Math.Min(bb, pb);
				}
			if (br > bl && bt > bb)
			{
				var badgeBox = BoxView(bl, br, bt, bb);
				Geo["hand.badge_dx"] = bl;
				Geo["hand.badge_dy"] = bt;
				Geo["hand.badge_w"] = br - bl;
				Geo["hand.badge_h"] = bt - bb;
				for (int p = 0; p < 4; p++)
					Save(Render(hand, badgeBox, new RenderSpec { Frame = 4 * p, Joint = i => i == 3 }), $"handbadge/{p}");
			}
			else
				Log("hand joint 3 had no opaque pixels; badge pictures omitted");

			// The token: coin colour by frame 40 * port (CPU 320), label by frame 4 * port (CPU 16); one picture each.
			if (TryOpaque(token, new RenderSpec { Frame = 0f, Joint = i => i == 3 || i == 4 }, out float tl, out float tr, out float tt, out float tb))
			{
				float cx = (tl + tr) * 0.5f, cy = (tt + tb) * 0.5f, half = Math.Max(tr - tl, tt - tb) * 0.5f;
				float side = half * 1.08f;
				var tokBox = BoxView(cx - side, cx + side, cy + side, cy - side);
				Geo["token.radius"] = half;
				Geo["token.image_half"] = side;
				for (int p = 0; p < 5; p++)
				{
					float coin = p < 4 ? 40f * p : 320f, label = p < 4 ? 4f * p : 16f;
					Save(Render(token, tokBox, new RenderSpec { FrameOf = i => i == 4 ? label : coin, Joint = i => i == 3 || i == 4 }), p < 4 ? $"token/{p}" : "token/cpu");
				}
			}
			else
				Log("token joints had no opaque pixels; token pictures omitted");

			// "Ready to fight": the press-start model over the whole view (frame 10, after its first appearance).
			if (press != null)
			{
				Img rdy = Render(press, FullView(), new RenderSpec { Frame = 10 });
				Save(rdy, "ready");
				if (TryOpaque(press, new RenderSpec { Frame = 10f }, out float rl, out float rr, out float rt, out float rb))
					Geo["ready"] = new[] { rl, rr, rt, rb };
				Log($"ready banner: bounds {rdy.OpaqueBounds()}");
			}

			// A composite with P1 on Fox, P2 on Marth, the hand over Peach: to look at.
			Img prev = Render(bg, FullView(), new RenderSpec { Frame = 0 }, clear);
			menu.Render(prev, FullView(), new RenderSpec { Frame = 20, Joint = StaticMenuJoint });
			menu.Render(prev, FullView(), new RenderSpec { Frame = 3, Joint = i => i == 36 });
			for (int p = 0; p < 4; p++)
			{
				int pb = PanelBg[p];
				menu.Render(prev, FullView(), new RenderSpec { Frame = p < 2 ? colourFrame[p] : 3, Joint = i => i == pb });
				int root = TabRoot[p];
				menu.Render(prev, FullView(), new RenderSpec { Frame = p < 2 ? 1 : 2, Joint = i => i == root + 1, Dobj = (j, d) => d <= 1 });
			}
			menu.Render(prev, FullView(), new RenderSpec { Frame = 2, Joint = i => i == Emblem[0] || i == Costume[0] });
			File.WriteAllText(Path.Combine(Out, "preview_note.txt"), "preview.png: rendered by tools/css_convert from your disc, to check the converter; the mod does not read it.");
			Png.Write(Path.Combine(Out, "preview.png"), prev.W, prev.H, prev.ToRgba8());
		}

		/// <summary>The HUD index of each of the 25 cells (the CSSIconHud of the screen's icon table; = CharacterKind with
		/// Sheik left out), cell order DOC, MARIO, LUIGI ... ROY.</summary>
		static int[] Cells() => new[]
		{
			0x15, 0x08, 0x07, 0x05, 0x0C, 0x11, 0x01, 0x00, 0x18,
			0x13, 0x02, 0x0B, 0x0E, 0x04, 0x10, 0x12, 0x06, 0x14,
			0x17, 0x0D, 0x0F, 0x0A, 0x03, 0x09, 0x16,
		};

		/// <summary>Costumes of each cell (gm_1601.c lbl_803D51A0 ncolors by CharacterKind), cell order DOC, MARIO ... ROY.</summary>
		static int[] CostumeCounts() => new[]
		{
			5, 5, 4, 4, 5, 6, 5, 6, 5,
			4, 4, 4, 4, 6, 5, 5, 5, 5,
			4, 4, 5, 4, 4, 5, 5,
		};

		// ------------------------------------------------------------------------------------------- the main menu's art (agent:melee-ui)

		// This mod's menu layout (units of the main menu scene).
		const float MenuBarLeft = -7.6f, MenuBarRight = 8.6f, MenuBarTop = 2.2f;

		/// <summary>
		/// Melee's menu item from the user's MnMaAll (the main menu scene, mnmain.c): MenMainCursor_Top is one option of any
		/// menu (the slanted bar, its round button, the glow when hovered; joint 3 is the label texture, left out here). The
		/// mod draws the mode stops of its select screen on these bars, with its own short labels: menu/bar/off (frame 30 of
		/// the option's animation: the resting bar), menu/bar/on (frame 50: the hovered, gold bar with its glow), and
		/// menu/label/melee (the "Melee" label of the VS menu, frame 40 of joint 3's texture animation) for the panel's title.
		/// Rendered with the scene's own camera. The bar and the label are cropped to the pixels those joints draw.
		/// The bar's place on the character screen is not in this file, so menu.left and menu.top are omitted.
		/// </summary>
		static void ConvertMenu(string path, SortedDictionary<string, object> layout)
		{
			var file = new HSDRawFile(path);
			HSDRootNode Root(string n) => file.Roots.FirstOrDefault(r => r.Name == n);
			T As<T>(HSDAccessor acc) where T : HSDAccessor, new() => acc == null ? null : acc is T t ? t : new T { _s = acc._s };
			HSDRootNode cursorRoot = Root("MenMainCursor_Top_joint");
			if (cursorRoot == null)
			{
				Log("MnMaAll: no MenMainCursor_Top_joint: no menu art");
				return;
			}
			float d = 0f, fov = 0f;
			var camRoot = Root("ScMenMain_cam_int1_camera");
			if (camRoot != null)
			{
				try
				{
					var cam = As<HSD_Camera>(camRoot.Data);
					if (cam?.eye != null)
						d = cam.eye.V3 - (cam.target?.V3 ?? 0f);
					fov = cam?.FieldOfView ?? 0f;
				}
				catch (Exception e) { Log("MnMaAll camera not read (" + e.Message + ")"); }
			}
			if (!(d > 1f) || !(fov > 0f) || !float.IsFinite(fov))
			{
				Log("MnMaAll camera incomplete; menu pictures omitted");
				return;
			}
			float halfH = d * MathF.Tan(fov * 0.5f * MathF.PI / 180f);
			if (!(halfH > 1e-3f))
			{
				Log("MnMaAll camera half height is not usable; menu pictures omitted");
				return;
			}
			// The bars and labels are drawn enlarged: their resolution is this mod's choice (56 px per menu unit at 1080
			// lines), not the menu camera's, which would give half of that and blurry text.
			float ppu = 56f * Height / 1080f;
			var item = new HsdModel(As<HSD_JOBJ>(cursorRoot.Data), As<HSD_AnimJoint>(Root("MenMainCursor_Top_animjoint")?.Data),
			                        As<HSD_MatAnimJoint>(Root("MenMainCursor_Top_matanim_joint")?.Data));
			Cam Box(float l, float r, float t, float b) => new(l, r, t, b, Math.Max(1, (int)MathF.Round((r - l) * ppu)), Math.Max(1, (int)MathF.Round((t - b) * ppu)), d);
			float halfW = halfH * 16f / 9f;
			var wide = new Cam(-halfW, halfW, halfH, -halfH, Width, Height, d);
			bool BarJoint(int i) => i == 2 || (i >= 4 && i <= 13);
			bool MenuOpaque(RenderSpec spec, out float l, out float r, out float t, out float b)
			{
				l = r = t = b = 0f;
				var probe = new Img(wide.W, wide.Hh);
				item.Render(probe, wide, spec);
				var bb = probe.OpaqueBounds(0.5f / 255f);
				if (bb == null || bb.Value.W < 2 || bb.Value.H < 2)
					return false;
				var box = bb.Value;
				l = -halfW + box.X * (2f * halfW / probe.W);
				r = -halfW + (box.X + box.W) * (2f * halfW / probe.W);
				t = halfH - box.Y * (2f * halfH / probe.H);
				b = halfH - (box.Y + box.H) * (2f * halfH / probe.H);
				return r > l && t > b;
			}
			if (!MenuOpaque(new RenderSpec { Frame = 30f, Joint = BarJoint }, out float bl, out float br, out float bt, out float bb))
			{
				Log("menu bar had no opaque pixels; menu pictures omitted");
				return;
			}
			// The bar's picture box is this mod's layout, around the joint's origin: the room in it is the gap between the menu's
			// rows, and it holds the hovered bar's glow. Cropped to the resting bar's pixels, the rows sat on each other.
			bl = MenuBarLeft; br = MenuBarRight; bt = MenuBarTop; bb = -MenuBarTop;
			Cam barBox = Box(bl, br, bt, bb);
			Save(Render(item, barBox, new RenderSpec { Frame = 30f, Joint = BarJoint }), "menu/bar/off");
			Save(Render(item, barBox, new RenderSpec { Frame = 50f, Joint = BarJoint }), "menu/bar/on");
			Geo["menu.half_height"] = halfH;
			Geo["menu.width"] = br - bl;
			Geo["menu.height"] = bt - bb;
			if (item.Bounds(new RenderSpec { Frame = 40f, Joint = i => i == 3 }, d, out float ll, out float lr, out float lt, out float lb))
			{
				Cam labelBox = Box(ll, lr, lt, lb);
                var labelTexture = item.Joints[3].Dobj?.Mobj?.Textures?.ImageData;
                if (labelTexture != null)
                    Geo["label_frame"] = new[] { (float)labelBox.W, labelBox.Hh, 0f, labelBox.W / (float)labelTexture.Width, 0f, labelBox.Hh / (float)labelTexture.Height };

				float bw = br - bl, bh = bt - bb;
				if (bw > 1e-3f && bh > 1e-3f)
					Geo["menu.inset"] = new[] { (ll - bl) / bw, (lr - ll) / bw, (bt - lt) / bh, (lt - lb) / bh };
				foreach (var (key, frame) in new[] { ("menu/label/melee", 40f), ("menu/label/special", 44f), ("menu/label/rules", 46f), ("menu/label/stamina", 202f) })
					Save(Render(item, labelBox, new RenderSpec { Frame = frame, Joint = i => i == 3 }), key);
			}
			else
				Log("menu label joint had no opaque pixels; label pictures omitted");
			// N05 R3: no menu/label/terrasmash here any more. GlyphCutter only lays out capitals at one cap height, and the menu
			// word is "Terrasmash" in Melee's label case: the mod composes it at load time from the same disc file, with Melee's
			// lowercase letters on their baseline (Common/UI/Css/CssMenuLabel.TryCompose), and falls back to text without it.
			// The main menu's background, the whole 16:9 view (frame 0 of its animation), with the scene's fog colour.
			HSDRootNode backRoot = Root("MenMainBack_Top_joint");
			if (backRoot != null)
			{
				(float, float, float, float, float)? fog = null;
				(float, float, float, float) clear = (0f, 0f, 0.1f, 1f);
				try
				{
					var fg = As<HSD_FogDesc>(Root("ScMenMain_fog")?.Data);
					if (fg != null)
					{
						fog = (fg.Start, fg.End, fg.Color.R / 255f, fg.Color.G / 255f, fg.Color.B / 255f);
						clear = (fg.Color.R / 255f, fg.Color.G / 255f, fg.Color.B / 255f, 1f);
					}
				}
				catch (Exception) { }
				var back = new HsdModel(As<HSD_JOBJ>(backRoot.Data), As<HSD_AnimJoint>(Root("MenMainBack_Top_animjoint")?.Data),
				                        As<HSD_MatAnimJoint>(Root("MenMainBack_Top_matanim_joint")?.Data)) { Fog = fog };
				var full = new Cam(-halfW, halfW, halfH, -halfH, Width, Height, d);
				Save(Render(back, full, new RenderSpec { Frame = 0f }, clear), "menu/bg");
			}
			Log($"menu art from {Path.GetFileName(path)}: bar off / on (eye distance {d}, fov {fov})");
		}

		// ------------------------------------------------------------------------------------------- Ready / GO

		static void ConvertCountdown(string path, SortedDictionary<string, object> layout)
		{
			var file = new HSDRawFile(path);
			HSDAccessor arr = file.Roots.FirstOrDefault(r => r.Name == "ScInfCnt_scene_models")?.Data;
			if (arr == null)
			{
				Log("IfAll: no ScInfCnt_scene_models");
				return;
			}
			// The HUD's camera: ScInfDmg_scene_data's first camera (ifall.c createCamera): perspective, eye on +Z.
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
				Log("IfAll: HUD camera not read (" + e.Message + "); Ready / GO pictures omitted");
				return;
			}
			if (!(hudD > 1f) || !(hudFov > 1f) || !(hudFov < 179f))
			{
				Log("IfAll: HUD camera is not usable; Ready / GO pictures omitted");
				return;
			}
			float hudHalfH = hudD * MathF.Tan(hudFov * 0.5f * MathF.PI / 180f);
			Log($"HUD camera: eye distance {hudD}, fov {hudFov} -> half height {hudHalfH:0.####}");
			layout["countdown.camera_distance"] = hudD;
			layout["countdown.half_height"] = hudHalfH;
			int h = Math.Min(Height, 720), w = (int)Math.Round(h * 16.0 / 9.0);
			var cam = new Cam(-hudHalfH * 16f / 9f, hudHalfH * 16f / 9f, hudHalfH, -hudHalfH, w, h, hudD);
			foreach (var (model, key, layoutKey) in new[] { (3, "count/ready", "countdown.ready_frames"), (4, "count/go", "countdown.go_frames") })
			{
				HSDAccessor desc = arr._s.GetReference<HSDAccessor>(model * 4);
				if (desc == null)
					continue;
				var j = desc._s.GetReference<HSD_JOBJ>(0);
				var aj = desc._s.GetReference<HSDAccessor>(4)?._s.GetReference<HSD_AnimJoint>(0);
				var mj = desc._s.GetReference<HSDAccessor>(8)?._s.GetReference<HSD_MatAnimJoint>(0);
				float end = 0f;
				if (aj != null)
					foreach (HSD_AnimJoint a in aj.TreeList)
						if (a.AOBJ != null)
							end = Math.Max(end, a.AOBJ.EndFrame);
				layout[layoutKey] = (int)end;
				var m = new HsdModel(j, aj, mj);
				// Every frame of the element's animation, over the whole 16:9 view of the HUD camera (transparent).
				int n = 0;
				for (int f = 0; f <= (int)end; f++, n++)
					Save(Render(m, cam, new RenderSpec { Frame = f }), $"{key}/{f}");
				Log($"IfAll model {model}: animation ends at frame {end}: {n} pictures {w}x{h}");
			}
		}

		// ------------------------------------------------------------------------------------------- letters from Melee's words (agent:melee-ui)

		/// <summary>
		/// Cuts the letters out of a rendered word (a Melee texture: black italic mode words, white outlined menu labels)
		/// and composes new words from them, so TERRASMASH is written with Melee's own letters. A picture is split into
		/// rows at the empty lines; a row is unslanted by its italic angle (searched around the guess) and split at the
		/// columns where the glyph CORE (black ink, or the white fill inside the labels' dark outline) is absent; the
		/// pieces are matched to the letters of the known text in order (a count mismatch discards that row). Composing
		/// lays the glyphs out at one cap height with the source's letter gap, centred in the box, slanted back.
		/// </summary>
		static class GlyphCutter
		{
			/// <summary>The glyph's core at a pixel: black ink (alpha) for the mode words, white fill for the labels.</summary>
			static float Core(Img img, int x, int y, bool whiteCore)
			{
				if (x < 0 || y < 0 || x >= img.W || y >= img.H) return 0f;
				int i = (y * img.W + x) * 4;
				float a = img.Px[i + 3];
				if (!whiteCore) return a;
				float lum = (img.Px[i] + img.Px[i + 1] + img.Px[i + 2]) / 3f;
				return a > 0.5f && lum > 0.72f ? a : 0f;
			}

			static float Alpha(Img img, int x, int y) => x < 0 || y < 0 || x >= img.W || y >= img.H ? 0f : img.Px[(y * img.W + x) * 4 + 3];

			/// <summary>Shear x by -tan(angle) * (y - centre): an italic word becomes upright (angle 0 = nothing).</summary>
			static Img Shear(Img src, float angleDeg, float sign)
			{
				if (angleDeg == 0f)
					return src;
				float t = sign * MathF.Tan(angleDeg * MathF.PI / 180f);
				var dst = new Img(src.W, src.H);
				for (int y = 0; y < src.H; y++)
				{
					float shift = t * (y - src.H * 0.5f);
					for (int x = 0; x < src.W; x++)
					{
						float sx = x + shift;
						int x0 = (int)MathF.Floor(sx);
						float f = sx - x0;
						for (int c = 0; c < 4; c++)
						{
							float a = x0 >= 0 && x0 < src.W ? src.Px[(y * src.W + x0) * 4 + c] : 0f;
							float b = x0 + 1 >= 0 && x0 + 1 < src.W ? src.Px[(y * src.W + x0 + 1) * 4 + c] : 0f;
							dst.Px[(y * dst.W + x) * 4 + c] = a + (b - a) * f;
						}
					}
				}
				return dst;
			}

			static Img Crop(Img src, int x0, int y0, int w, int h)
			{
				x0 = Math.Max(0, x0); y0 = Math.Max(0, y0);
				w = Math.Min(w, src.W - x0); h = Math.Min(h, src.H - y0);
				var dst = new Img(Math.Max(1, w), Math.Max(1, h));
				for (int y = 0; y < h; y++)
					for (int x = 0; x < w; x++)
						for (int c = 0; c < 4; c++)
							dst.Px[(y * dst.W + x) * 4 + c] = src.Px[((y0 + y) * src.W + x0 + x) * 4 + c];
				return dst;
			}

			/// <summary>The rows of a picture (runs of lines with any alpha), top to bottom.</summary>
			static List<(int Y0, int Y1)> Rows(Img img, float minAlpha = 0.08f)
			{
				var rows = new List<(int, int)>();
				for (int y = 0; y < img.H; y++)
				{
					bool ink = false;
					for (int x = 0; x < img.W && !ink; x++) ink = Alpha(img, x, y) > minAlpha;
					if (!ink) continue;
					int y0 = y;
					while (y < img.H)
					{
						bool any = false;
						for (int x = 0; x < img.W && !any; x++) any = Alpha(img, x, y) > minAlpha;
						if (!any) break;
						y++;
					}
					rows.Add((y0, y));
				}
				return rows;
			}

			static List<(int X0, int X1)> Pieces(Img up, bool whiteCore)
			{
				var ink = new bool[up.W];
				for (int x = 0; x < up.W; x++)
					for (int y = 0; y < up.H && !ink[x]; y++)
						if (Core(up, x, y, whiteCore) > 0.3f)
							ink[x] = true;
				var pieces = new List<(int, int)>();
				for (int x = 0; x < up.W; x++)
				{
					if (!ink[x]) continue;
					int x0 = x;
					while (x < up.W && ink[x]) x++;
					pieces.Add((x0, x));
				}
				return pieces;
			}

			/// <summary>
			/// Adds the capitals of <paramref name="text"/> (rows separated by '|', spaces skipped) cut from <paramref name="word"/>
			/// to <paramref name="letters"/>. <paramref name="italicDeg"/> is the slant to undo (0 upright); the angle is searched
			/// +-8 degrees around it until the pieces match the letters.
			/// </summary>
			public static void Harvest(Dictionary<char, Img> letters, Img word, string text, float italicDeg, bool whiteCore, Action<string> log)
			{
				string[] rowTexts = text.Split('|');
				List<(int Y0, int Y1)> rows = Rows(word);
				// The faint edges of two rows can touch (SUPER over SUDDEN DEATH, the only source of the H): count only
				// stronger ink until the rows come apart.
				for (float min = 0.2f; rows.Count < rowTexts.Length && min < 0.9f; min += 0.15f)
					rows = Rows(word, min);
				if (rows.Count != rowTexts.Length)
				{
					log($"letters of \"{text}\": {rows.Count} rows for {rowTexts.Length}, skipped");
					return;
				}
				int added = 0;
				for (int r = 0; r < rows.Count; r++)
				{
					string chars = rowTexts[r].Replace(" ", "");
					Img row = Crop(word, 0, rows[r].Y0, word.W, rows[r].Y1 - rows[r].Y0);
					List<(int X0, int X1)> pieces = null;
					float used = italicDeg;
					foreach (float d in italicDeg == 0f ? new[] { 0f } : new[] { 0f, 2f, -2f, 4f, -4f, 6f, -6f, 8f, -8f })
					{
						Img up = Shear(row, italicDeg + d, -1f);
						var ps = Pieces(up, whiteCore);
						if (ps.Count == chars.Length) { pieces = ps; used = italicDeg + d; row = up; break; }
					}
					if (pieces == null)
					{
						log($"letters of \"{rowTexts[r]}\": no angle near {italicDeg} gives {chars.Length} pieces, skipped");
						continue;
					}
					int pad = whiteCore ? Math.Max(2, row.H / 10) : 1;
					for (int i = 0; i < chars.Length; i++)
					{
						char ch = chars[i];
						if (!char.IsUpper(ch))
							continue;
						var (x0, x1) = pieces[i];
						// agent:css-fix-2: cropped to the glyph's own ink (not the row's height), so every letter is normalised by its
						// cap height; and the tallest source of each letter wins (fewer upscaled letters).
						Img g = TightY(Crop(row, x0 - pad, 0, x1 - x0 + 2 * pad, row.H), pad);
						if (letters.TryGetValue(ch, out Img old) && old.H >= g.H)
							continue;
						if (!letters.ContainsKey(ch))
							added++;
						letters[ch] = g;
					}
					log($"letters of \"{rowTexts[r]}\": {chars.Length} pieces at {used:0} deg, {added} new capital(s) so far");
				}
			}

			/// <summary>The glyph cropped to its inked lines (plus <paramref name="pad"/>), so its height is its cap height.</summary>
			static Img TightY(Img g, int pad)
			{
				int y0 = -1, y1 = -1;
				for (int y = 0; y < g.H; y++)
					for (int x = 0; x < g.W; x++)
						if (Alpha(g, x, y) > 0.08f) { if (y0 < 0) y0 = y; y1 = y; break; }
				if (y0 < 0)
					return g;
				y0 = Math.Max(0, y0 - pad);
				y1 = Math.Min(g.H - 1, y1 + pad);
				return Crop(g, 0, y0, g.W, y1 - y0 + 1);
			}

			/// <summary>
			/// agent:css-fix-2: a word of several rows ('|') laid out like one of Melee's own two-row mode words (TEAM / BATTLE):
			/// each row at the cap height and on the baseline of the template's matching row (unslanted), right-aligned to the
			/// template's right edge as TEAM is over BATTLE, one scale for all rows when a row is wider than the template's
			/// widest; slanted back. Verification B.10: TERRASMASH on one line came out 28 px tall against MELEE's 89, with
			/// letters of mixed heights. Null when a letter is missing or the template has another row count.
			/// </summary>
			public static Img ComposeRows(Dictionary<char, Img> letters, string text, Img template, float italicDeg, Action<string> log)
			{
				string[] rowTexts = text.Split('|');
				Img up = Shear(template, italicDeg, -1f);
				List<(int Y0, int Y1)> rows = Rows(up);
				if (rows.Count != rowTexts.Length)
				{
					log($"compose \"{text}\": the template has {rows.Count} rows for {rowTexts.Length}");
					return null;
				}
				int left = int.MaxValue, right = -1;
				foreach (var (ty0, ty1) in rows)
					for (int y = ty0; y < ty1; y++)
						for (int x = 0; x < up.W; x++)
							if (Alpha(up, x, y) > 0.08f) { left = Math.Min(left, x); right = Math.Max(right, x); }
				float maxW = right - left + 1;
				var rowGlyphs = new List<List<Img>>();
				var widths = new List<float>();
				for (int r = 0; r < rowTexts.Length; r++)
				{
					var gs = new List<Img>();
					foreach (char ch in rowTexts[r])
					{
						if (!letters.TryGetValue(ch, out Img g))
						{
							log($"compose \"{text}\": no letter '{ch}' among {string.Join("", letters.Keys)}");
							return null;
						}
						gs.Add(g);
					}
					float cap = rows[r].Y1 - rows[r].Y0, gap = Math.Max(1f, cap / 14f), wsum = -gap;
					foreach (Img g in gs) wsum += g.W * (cap / g.H) + gap;
					rowGlyphs.Add(gs);
					widths.Add(wsum);
				}
				float scale = Math.Min(1f, maxW / widths.Max());
				var img = new Img(template.W, template.H);
				for (int r = 0; r < rowTexts.Length; r++)
				{
					float cap = rows[r].Y1 - rows[r].Y0, gap = Math.Max(1f, cap / 14f);
					float x = right + 1 - widths[r] * scale;
					float yTop = rows[r].Y1 - cap * scale;
					foreach (Img g in rowGlyphs[r])
					{
						float k = cap / g.H * scale;
						Blit(img, g, x, yTop, k);
						x += (g.W * cap / g.H + gap) * scale;
					}
				}
				log($"composed \"{text}\": rows {string.Join(" / ", rows.Select(rw => $"{rw.Y1 - rw.Y0} px"))} like the template, widths {string.Join(" / ", widths.Select(v => v.ToString("0")))} px in {maxW:0} (scale {scale:0.##})");
				return Shear(img, italicDeg, 1f);
			}

			/// <summary>The composed word, in a box of w x h pixels, or null when a letter is missing.</summary>
			public static Img Compose(Dictionary<char, Img> letters, string text, int w, int h, float italicDeg, Action<string> log)
			{
				var glyphs = new List<Img>();
				foreach (char ch in text)
				{
					if (!letters.TryGetValue(ch, out Img g))
					{
						log($"compose \"{text}\": no letter '{ch}' among {string.Join("", letters.Keys)}");
						return null;
					}
					glyphs.Add(g);
				}
				// Every letter to one cap height (rows of the mode box differ in size), then the word fitted to the box.
				int gh = 0;
				foreach (Img g in glyphs) gh = Math.Max(gh, g.H);
				var norm = new List<float>();
				float total = 0f;
				float gap = Math.Max(1f, gh / 14f);
				foreach (Img g in glyphs) { float k = gh / (float)g.H; norm.Add(k); total += g.W * k + gap; }
				total -= gap;
				float scale = Math.Min(1f, (w * 0.9f) / total);
				if (gh * scale > h * 0.9f) scale = h * 0.9f / gh;
				var img = new Img(w, h);
				float x = (w - total * scale) * 0.5f;
				float y = (h - gh * scale) * 0.5f;
				for (int i = 0; i < glyphs.Count; i++)
				{
					Blit(img, glyphs[i], x, y, scale * norm[i]);
					x += (glyphs[i].W * norm[i] + gap) * scale;
				}
				Img result = Shear(img, italicDeg, 1f);
				log($"composed \"{text}\": {glyphs.Count} letters, {total:0} px wide before fitting (scale {scale:0.##})");
				return result;
			}

			static void Blit(Img dst, Img src, float x0, float y0, float scale)
			{
				int w = (int)MathF.Ceiling(src.W * scale), h = (int)MathF.Ceiling(src.H * scale);
				for (int y = 0; y < h; y++)
					for (int x = 0; x < w; x++)
					{
						int dx = (int)(x0 + x), dy = (int)(y0 + y);
						if (dx < 0 || dy < 0 || dx >= dst.W || dy >= dst.H) continue;
						float sx = x / scale, sy = y / scale;
						int ix = Math.Min(src.W - 1, (int)sx), iy = Math.Min(src.H - 1, (int)sy);
						int si = (iy * src.W + ix) * 4, di = (dy * dst.W + dx) * 4;
						float a = src.Px[si + 3];
						if (a <= 0f) continue;
						float ia = dst.Px[di + 3];
						float oa = a + ia * (1f - a);
						for (int c = 0; c < 3; c++)
							dst.Px[di + c] = oa > 0f ? (src.Px[si + c] * a + dst.Px[di + c] * ia * (1f - a)) / oa : 0f;
						dst.Px[di + 3] = oa;
					}
			}
		}

		/// <summary>Opaque bounds of one render, in the select screen's units. False when the mesh draws nothing.</summary>
		static bool TryOpaque(HsdModel m, RenderSpec spec, out float l, out float r, out float t, out float b)
		{
			l = r = t = b = 0f;
			if (m == null || !HaveCam)
				return false;
			Img img = Render(m, FullView(), spec);
			var bb = img.OpaqueBounds(0.5f / 255f);
			if (bb == null || bb.Value.W < 2 || bb.Value.H < 2)
				return false;
			var box = bb.Value;
			l = -HalfW + box.X * (2f * HalfW / img.W);
			r = -HalfW + (box.X + box.W) * (2f * HalfW / img.W);
			t = HalfH - box.Y * (2f * HalfH / img.H);
			b = HalfH - (box.Y + box.H) * (2f * HalfH / img.H);
			return r > l && t > b && float.IsFinite(l) && float.IsFinite(r) && float.IsFinite(t) && float.IsFinite(b);
		}

		static void WriteDoors(HsdModel menu)
		{
			if (!DolLayout.TryDoors(Dol, Emblem, PanelBg, out DolLayout.Door[] doors))
			{
				Log("door table not found in the DOL; kind-tab, team and CPU boxes omitted");
				return;
			}
			var kind = new float[16];
			var team = new float[16];
			var drawLeft = new float[4];
			bool draw = false;
			float drawW = 0f, drawT = 0f, drawB = 0f;
			bool loggedY = false;
			for (int p = 0; p < 4; p++)
			{
				float l = doors[p].ToggleL, r = doors[p].ToggleR, t = (float)Geo["kind_top"], b = (float)Geo["kind_bottom"];
				int tab = TabRoot[p] + 1;
				if (TryOpaque(menu, new RenderSpec { Frame = 1f, Joint = i => i == tab, Dobj = (j, d) => d <= 1 }, out float ml, out float mr, out float mt, out float mb))
				{
					// Hit bounds come from the DOL, independently of mesh bounds.
					if (!loggedY)
					{
						Log("kind-tab vertical span is the rendered mesh; the horizontal span is the DOL door record");
						loggedY = true;
					}
					if (!draw)
					{
						drawLeft[p] = ml;
						drawW = mr - ml;
						drawT = mt;
						drawB = mb;
						draw = true;
					}
					else
						drawLeft[p] = ml;
				}
				kind[p * 4] = l;
				kind[p * 4 + 1] = r;
				kind[p * 4 + 2] = t;
				kind[p * 4 + 3] = b;
				float tl = doors[p].TeamL, tr = doors[p].TeamR, tt = (float)Geo["team_top"], tb = (float)Geo["team_bottom"];
				int tj = doors[p].TeamJoint;
				if (TryOpaque(menu, new RenderSpec { Frame = 0f, Joint = i => i == tj }, out _, out _, out float yt, out float yb))
				{
					// Keep the DOL hit bounds.
				}
				team[p * 4] = tl;
				team[p * 4 + 1] = tr;
				team[p * 4 + 2] = tt;
				team[p * 4 + 3] = tb;
			}
			Geo["kind_tab"] = kind;
			Geo["team_button"] = team;
			if (draw)
			{
				Geo["kind_tab_draw.left"] = drawLeft;
				Geo["kind_tab_draw.width"] = drawW;
				Geo["kind_tab_draw.top"] = drawT;
				Geo["kind_tab_draw.bottom"] = drawB;
			}
			WritePortLayout();
		}

		// This mod's layout inside a panel, as fractions of the measured panel: the box of the name it writes and of the CPU
		// level slider it draws. (The joints under those ids reach far past what is seen: the name came out over the slider.)
		const float NameWidth = 0.944f, NameTop = 0.905f, NameBottom = 1.027f;
		const float CpuWidth = 0.821f, CpuTop = 0.707f, CpuBottom = 0.86f;

		static void WritePortLayout()
		{
			if (!(Geo.TryGetValue("panel.width", out object ow) && Geo.TryGetValue("panel.top", out object ot) && Geo.TryGetValue("panel.bottom", out object ob)))
			{
				Log("panel not measured; name_plate and cpu_box omitted");
				return;
			}
			float w = (float)ow, top = (float)ot, h = top - (float)ob;
			Geo["name_plate.dx0"] = w * (1f - NameWidth) * 0.5f;
			Geo["name_plate.dx1"] = w * (1f + NameWidth) * 0.5f;
			Geo["name_plate.top"] = top - h * NameTop;
			Geo["name_plate.bottom"] = top - h * NameBottom;
			Geo["cpu_box.inset_l"] = w * (1f - CpuWidth) * 0.5f;
			Geo["cpu_box.width"] = w * CpuWidth;
			Geo["cpu_box.top"] = top - h * CpuTop;
			Geo["cpu_box.bottom"] = top - h * CpuBottom;
		}

        const float RulesCenterDx = 14.4f, RulesCenterDy = -1.2f;

        static void MeasureExtra(HsdModel menu)
        {
            if (menu.Bounds(new RenderSpec { Frame = 20f, Joint = i => i == 39 }, D, out float l, out float r, out float t, out float b))
                Geo["back"] = new[] { l, r, t, b };
            var world = menu.World(new RenderSpec { Frame = 20f });
            if (world.Length > 38)
            {
                Geo["rules.x"] = world[37].D; Geo["rules.y"] = world[37].H;
                // The line is centred in the top bar's dark box, to the right of the anchor joint: this mod's placement.
                // (Centred on the anchor it ran over the mode name.)
                Geo["rules.cx"] = world[37].D + RulesCenterDx; Geo["rules.cy"] = world[37].H + RulesCenterDy;
            }
        }

		static void WriteIcons(HsdModel menu)
		{
			int[] hud = Cells();
			if (TryOpaque(menu, new RenderSpec { Frame = hud[0], Joint = i => i == Emblem[0] || i == Costume[0] }, out _, out _, out float pt, out float pb))
			{
				Geo["portrait.top"] = pt;
				Geo["portrait.bottom"] = pb;
			}
			if (!DolLayout.TryIcons(Dol, hud, out DolLayout.Icon[] icons))
			{
				Log("icon table not found in the DOL; icon boxes omitted");
				return;
			}
			var l = new float[25];
			var r = new float[25];
			var t = new float[25];
			var b = new float[25];
			var dx = new float[25];
			var dy = new float[25];
			var dz = new float[25];
			var sfx = new float[25];
			var unlock = new float[25];
			M43[] world = menu.World(new RenderSpec { Frame = 20f });
			bool sized = false;
			for (int i = 0; i < 25; i++)
			{
				l[i] = icons[i].L;
				r[i] = icons[i].R;
				t[i] = icons[i].U;
				b[i] = icons[i].D;
				sfx[i] = icons[i].Sfx;
				unlock[i] = icons[i].State == 2 ? 1f : 0f;
				int j = icons[i].Joint;
				if ((uint)j >= (uint)world.Length)
					continue;
				float x = world[j].D, y = world[j].H, z = world[j].L;
				if (float.IsFinite(x) && Math.Abs(x) < 100f)
					dx[i] = x;
				if (float.IsFinite(y) && Math.Abs(y) < 100f)
					dy[i] = y;
				if (float.IsFinite(z) && Math.Abs(z) < 100f)
					dz[i] = z;
				if (!sized && TryOpaque(menu, new RenderSpec { Frame = 20f, Joint = k => k == j }, out float il, out float ir, out float it, out float ib))
				{
					Geo["icon.draw_w"] = ir - il;
					Geo["icon.draw_h"] = it - ib;
					sized = true;
				}
			}
			Geo["icon.l"] = l;
			Geo["icon.r"] = r;
			Geo["icon.t"] = t;
			Geo["icon.b"] = b;
			Geo["icon.draw_x"] = dx;
			Geo["icon.draw_y"] = dy;
			Geo["icon.draw_z"] = dz;
			Geo["icon.sfx"] = sfx;
			Geo["icon.unlock"] = unlock;
            Geo["icon.random"] = new[] { l[0], r[0], t[18], b[18], l[8], r[8], t[24], b[24] };
			Log("icon boxes written from the DOL; draw positions are the icon joints' world translation");
		}

		// ------------------------------------------------------------------------------------------- tiny JSON

		static string Json(SortedDictionary<string, object> d)
		{
			// Flat keys "a.b" become nested objects.
			var root = new SortedDictionary<string, object>();
			foreach (var (k, v) in d)
			{
				string[] parts = k.Split('.');
				SortedDictionary<string, object> node = root;
				for (int i = 0; i < parts.Length - 1; i++)
				{
					if (!node.TryGetValue(parts[i], out object o) || o is not SortedDictionary<string, object> child)
						node[parts[i]] = child = new SortedDictionary<string, object>();
					node = child;
				}
				node[parts[^1]] = v;
			}
			var sb = new StringBuilder();
			Write(sb, root, 0);
			return sb.ToString();
		}

		static void Write(StringBuilder sb, object v, int indent)
		{
			string pad = new(' ', indent * 2);
			switch (v)
			{
				case SortedDictionary<string, object> o:
					sb.Append("{\n");
					int i = 0;
					foreach (var (k, x) in o)
					{
						sb.Append(pad).Append("  \"").Append(k).Append("\": ");
						Write(sb, x, indent + 1);
						sb.Append(++i < o.Count ? ",\n" : "\n");
					}
					sb.Append(pad).Append('}');
					break;
				case string s:
					sb.Append('"').Append(s.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
					break;
				case float f:
					sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
					break;
				case int n:
					sb.Append(n.ToString(CultureInfo.InvariantCulture));
					break;
				case float[] a:
					sb.Append('[').Append(string.Join(", ", a.Select(x => x.ToString("R", CultureInfo.InvariantCulture)))).Append(']');
					break;
				default:
					sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
					break;
			}
		}
	}
}
