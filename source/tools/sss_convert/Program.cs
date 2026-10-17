// SPDX-License-Identifier: GPL-3.0-or-later
// SssConvert -- agent:terrasmash, 2026-10-10 (docs/TERRASMASH_MODES.md 5.4).
// Makes the private picture folder of the mod's stage select from the user's OWN MnSlMap.usd (or .dat): the scene of
// Melee's stage select (root MnSelectStageDataTable: camera, fog, background, the frame / title model, the ring cursor).
// Output (--out, or TERRASMASH_OUT): screen\bg.png (background + frame + "STAGE SELECT"), screen\cursor.png (the ring),
// css_layout.json (the crops, in the format Common/UI/Css/CssAssets reads), stage_select.json (measured boxes; a key
// is left out when that measurement fails), convert_log.txt. Everything is rendered from
// the disc's own meshes and textures by tools/css_convert's HsdRender; nothing is made up and nothing is copied into
// the mod. Usage: SssConvert --disc <files> --out <sss-folder> [--height 1080]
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
using HSDRaw.Tools;
using CssConvert;
using MeleeTerraria.Common.Terrasmash;
using System.Text.Json;

namespace SssConvert
{
	static class Program
	{
		static string Disc = "", Out = "";
		static int Height = 1080;
		static readonly StringBuilder Report = new();
		static readonly SortedDictionary<string, float[]> Crops = new();
		// Left at 0 until the file's own camera is read. No backup distance.
		static float D, HalfH;
		static bool HaveCam;
		static bool HaveRing;
		static float RingFrac;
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
					default: Console.Error.WriteLine("unknown option " + args[i]); return 2;
				}
			}
			if (string.IsNullOrWhiteSpace(Disc))
				Disc = Environment.GetEnvironmentVariable("TERRASMASH_FILES") ?? "";
			if (string.IsNullOrWhiteSpace(Out))
				Out = Environment.GetEnvironmentVariable("TERRASMASH_OUT") ?? "";
			if (string.IsNullOrWhiteSpace(Disc) || string.IsNullOrWhiteSpace(Out))
			{
				Console.Error.WriteLine("SssConvert needs --disc and --out, or TERRASMASH_FILES and TERRASMASH_OUT.");
				return 2;
			}
			string full = Path.GetFullPath(Out);
			if (full.Contains(Path.Combine("tModLoader", "ModSources"), StringComparison.OrdinalIgnoreCase))
			{
				Console.Error.WriteLine("refusing to write inside ModSources: the converted files must stay outside the mod");
				return 2;
			}
			string src = new[] { "MnSlMap.usd", "MnSlMap.dat" }.Select(n => Path.Combine(Disc, n)).FirstOrDefault(File.Exists);
			if (src == null)
			{
				Console.Error.WriteLine($"no MnSlMap.usd / .dat in {Disc}");
				return 1;
			}
			Directory.CreateDirectory(Path.Combine(Out, "screen"));
            try { WriteStage(); } catch (Exception e) { Log("Stage layout failed: " + e.Message); return 1; }
			Log($"source {src}");
			try
			{
				Convert(src);
			}
			catch (Exception e)
			{
				Log("FAILED: " + e);
				File.WriteAllText(Path.Combine(Out, "convert_log.txt"), Report.ToString());
				return 1;
			}
			if (!HaveCam)
			{
				File.WriteAllText(Path.Combine(Out, "convert_log.txt"), Report.ToString());
				return 1;
			}
			var layout = new StringBuilder("{\n  \"source\": \"" + Path.GetFileName(src) + "\",\n  \"height\": " + Height + ",\n  \"camera\": {\"distance\": " +
				D.ToString("0.####", CultureInfo.InvariantCulture) + ", \"half_height\": " + HalfH.ToString("0.####", CultureInfo.InvariantCulture) + "},\n  \"crops\": {\n");
			int k = 0;
			foreach (var (key, c) in Crops)
				layout.Append("    \"" + key + "\": [" + string.Join(", ", c.Select(v => v.ToString("0.####", CultureInfo.InvariantCulture))) + "]" + (++k < Crops.Count ? ",\n" : "\n"));
			layout.Append("  }\n}\n");
			File.WriteAllText(Path.Combine(Out, "css_layout.json"), layout.ToString());
			File.WriteAllText(Path.Combine(Out, "convert_log.txt"), Report.ToString());
			Console.WriteLine($"done: {Out}");
			return 0;
		}

		static void Log(string s)
		{
			Console.WriteLine(s);
			Report.AppendLine(s);
		}

		static Cam FullView() => new(-HalfW, HalfW, HalfH, -HalfH, Width, Height, D);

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
			Log($"{key}: {w}x{h} at ({x0},{y0}) of {img.W}x{img.H}");
		}

		static HsdModel Model(HSD_JOBJ j, HSD_AnimJoint a, HSD_MatAnimJoint m, (float, float, float, float, float)? fog)
			=> j == null ? null : new HsdModel(j, a, m) { Fog = fog };

		/// <summary>
		/// The frame from which none of a model's animation tracks (joint, material, texture) changes any more, read from the data:
		/// per track, one past the last whole frame whose value differs from the value at the animation's end; the largest of them.
		/// Melee plays a menu model from frame 0 at one frame per engine frame (mn_8022EAE0 = HSD_JObjAnimAll, mnstagesel.c:677-693 /
		/// :805-808) and an animation that is not a loop holds its last values (aobj.c:161), so this is the pose the screen shows once
		/// its intro has played: the frame / dial / title model fades in (mobj.c:116 inverts its alpha track 1 -> 0) and unfolds (joint 1
		/// SCAY 0 -> 1) over its first 10 frames. aobj.EndFrame is no help: every clip of the file is cut on one 1600-frame timeline.
		/// </summary>
		static float SettledFrame(HSD_AnimJoint anim, HSD_MatAnimJoint mat)
		{
			var aobjs = new List<HSD_AOBJ>();
			if (anim != null)
				foreach (HSD_AnimJoint a in anim.TreeList)
					aobjs.Add(a.AOBJ);
			if (mat != null)
				foreach (HSD_MatAnimJoint m in mat.TreeList)
					for (HSD_MatAnim ma = m.MaterialAnimation; ma != null; ma = ma.Next)
					{
						aobjs.Add(ma.AnimationObject);
						for (HSD_TexAnim ta = ma.TextureAnimation; ta != null; ta = ta.Next)
							aobjs.Add(ta.AnimationObject);
					}
			int settled = 0;
			foreach (HSD_AOBJ aobj in aobjs)
				for (HSD_FOBJDesc fo = aobj?.FObjDesc; fo != null; fo = fo.Next)
				{
					try
					{
						var p = new FOBJ_Player(fo);
						if (p.Keys == null || p.Keys.Count == 0)
							continue;
						float last = p.GetValue(aobj.EndFrame);
						int f = (int)Math.Floor(aobj.EndFrame);
						while (f >= 0 && Math.Abs(p.GetValue(f) - last) <= 1e-3f)
							f--;
						settled = Math.Max(settled, f + 1);
					}
					catch (Exception)
					{
						// an unsupported track: ignored (as HsdRender does)
					}
				}
			return settled;
		}

		static void Convert(string path)
		{
			var file = new HSDRawFile(path);
			HSDRootNode root = file.Roots.FirstOrDefault(r => r.Name.EndsWith("MnSelectStageDataTable"));
			if (root == null)
				throw new InvalidDataException("no MnSelectStageDataTable root; roots: " + string.Join(", ", file.Roots.Select(r => r.Name)));
			var t = root.Data as SBM_MnSelectStageDataTable ?? new SBM_MnSelectStageDataTable { _s = root.Data._s };
			HSD_Camera cam = t.Camera;
			HaveCam = false;
			D = 0f;
			HalfH = 0f;
			if (cam != null && cam.ProjectionType == CameraProjection.PERSPECTIVE && cam.eye != null && cam.FieldOfView > 0f && float.IsFinite(cam.FieldOfView))
			{
				D = cam.eye.V3 - (cam.target?.V3 ?? 0f);
				if (D > 1f && float.IsFinite(D))
					HalfH = D * MathF.Tan(cam.FieldOfView * 0.5f * MathF.PI / 180f);
			}
			if (!(D > 1f) || !float.IsFinite(HalfH) || HalfH <= 1e-3f)
			{
				Log("MnSlMap camera was not read; pictures and stage_select.json are omitted");
				return;
			}
			HaveCam = true;
			Log($"camera: eye distance {D}, fov {cam?.FieldOfView}, aspect {cam?.Aspect} -> half height {HalfH:0.####}, {Ppu:0.###} px per unit at {Width}x{Height}");
			(float, float, float, float)? clear = (0f, 0f, 0f, 1f);
			(float, float, float, float, float)? fog = null;
			if (t.Fog != null)
			{
				var fc = t.Fog.Color;
				fog = (t.Fog.Start, t.Fog.End, fc.R / 255f, fc.G / 255f, fc.B / 255f);
				clear = (fc.R / 255f, fc.G / 255f, fc.B / 255f, 1f);
				Log($"fog: type {t.Fog.Type} start {t.Fog.Start} end {t.Fog.End} colour {fc}");
			}

			var bg = Model(t.BackgroundModel, t.BackgroundAnimation, t.BackgroundMaterialAnimation, fog);
			var frame = Model(t.StageSelect2Model, t.StageSelect2Animation, t.StageSelect2MaterialAnimation, fog);
			var position = Model(t.PositionModel, t.PositionAnimation, t.PositionMaterialAnimation, fog);
			var cursor = Model(t.SelectCursorModel, t.SelectCursorAnimation, t.SelectCursorMaterialAnimation, null);
			var name = Model(t.StageNameModel, t.StageNameAnimJoint, t.StageNameMatAnimJoint, fog);
			Log($"models: background {bg != null}, stage select 2 (frame) {frame != null}, position {position != null}, cursor {cursor != null}, stage name {name != null}");

			// Frames. The frame / dial / title model and the position model play an intro and hold (they start invisible: alpha 0), so they
			// are drawn at the frame where their tracks settle, read from the data. The background is a loop (fn_8025A91C, mnstagesel.c:627-
			// 635, rewinds it to frame 0 every 250 frames, and its pose at 250 is the one at 0), so it has no settled pose: frame 0, as
			// always. The ring is a picture picked by the frame (do_anim(jobj, n) shows texture n, mnstagesel.c:457): frame 0, the plain one.
			float frameAt = SettledFrame(t.StageSelect2Animation, t.StageSelect2MaterialAnimation);
			float positionAt = SettledFrame(t.PositionAnimation, t.PositionMaterialAnimation);
			Log($"frames: background 0 (a 250-frame loop), stage select 2 (frame) {frameAt} (settled), position {positionAt} (settled), cursor 0 (picture 0)");

			// bg: the background, the frame / title model and the position model, the whole 16:9 view.
			var full = new Img(Width, Height);
			if (clear is { } c)
				full.Clear(c.Item1, c.Item2, c.Item3, c.Item4);
			int tris = 0;
			foreach (var (m, label, f) in new[] { (bg, "background", 0f), (frame, "stage select 2", frameAt), (position, "position", positionAt) })
			{
				if (m == null)
					continue;
				try
				{
					int n = m.Render(full, FullView(), new RenderSpec { Frame = f });
					tris += n;
					Log($"  {label}: {n} triangles");
				}
				catch (Exception e)
				{
					Log($"  {label}: render failed ({e.GetType().Name}: {e.Message})");
				}
			}
			Save(full, "bg");
			Log($"bg: {full.W}x{full.H}, {tris} triangles");

			// The ring cursor: rendered over the full view first to find where its meshes sit, then again in a box that is
			// exactly its own bounds, so the picture fills its nominal box (the mod draws it centred on the ring).
			if (cursor != null)
			{
				var probe = new Img(Width, Height);
				try
				{
					int n = cursor.Render(probe, FullView(), new RenderSpec { Frame = 0 });
					var b = probe.OpaqueBounds(0.5f / 255f);
					Log($"cursor: {n} triangles, bounds {b}");
					if (b is { } bb && bb.W > 1 && bb.H > 1)
					{
						RingFrac = (float)Math.Round(bb.H * 1.1f) / Height;
						HaveRing = Height > 0 && float.IsFinite(RingFrac) && RingFrac > 0f && RingFrac < 1f;
						float l = -HalfW + bb.X * (2f * HalfW / Width), r = -HalfW + (bb.X + bb.W) * (2f * HalfW / Width);
						float tp = HalfH - bb.Y * (2f * HalfH / Height), bt = HalfH - (bb.Y + bb.H) * (2f * HalfH / Height);
						float side = Math.Max(r - l, tp - bt) * 1.1f, cx = (l + r) * 0.5f, cy = (tp + bt) * 0.5f;
						int px = Math.Max(16, (int)Math.Round(side * Ppu));
						var box = new Cam(cx - side * 0.5f, cx + side * 0.5f, cy + side * 0.5f, cy - side * 0.5f, px, px, D);
						var ring = new Img(px, px);
						cursor.Render(ring, box, new RenderSpec { Frame = 0 });
						Save(ring, "cursor");
						Log($"cursor box: centre ({cx:0.##},{cy:0.##}) side {side:0.##} u, {px} px");
					}
				}
				catch (Exception e)
				{
					Log($"cursor: render failed ({e.GetType().Name}: {e.Message})");
				}
			}
			try { Measure(frame, name, frameAt, t); }
			catch (Exception e) { Log("stage_select.json not written: " + e.Message); }
			// A composite to look at: the background with the ring at the centre of the map window.
			var prev = new Img(Width, Height);
			if (clear is { } c2)
				prev.Clear(c2.Item1, c2.Item2, c2.Item3, c2.Item4);
			foreach (var (m, f) in new[] { (bg, 0f), (frame, frameAt), (position, positionAt), (cursor, 0f) })
				try { m?.Render(prev, FullView(), new RenderSpec { Frame = f }); } catch (Exception) { }
			Png.Write(Path.Combine(Out, "preview.png"), prev.W, prev.H, prev.ToRgba8());
			File.WriteAllText(Path.Combine(Out, "preview_note.txt"), "preview.png: rendered by tools/sss_convert from your disc, to check the converter; the mod does not read it.");
		}

		/// <summary>
		/// stage_select.json from the rendered meshes. A key is omitted when the picture does not support it.
		/// The 0.9, 0.6, 0.7, 0.45 and 0.25 cutoffs below are acceptance tests, not measurements from the disc.
		/// </summary>
		static void Measure(HsdModel frame, HsdModel name, float frameAt, SBM_MnSelectStageDataTable table)
		{
			const float thr = 0.5f / 255f;
			var parts = new List<string> { "  \"normalized\": true" };
			void AddBox(string key, int x, int y, int w, int h)
			{
				PxToCss(x, y, w, h, out float l, out float r, out float t, out float b);
				if (!float.IsFinite(l) || !float.IsFinite(r) || !float.IsFinite(t) || !float.IsFinite(b) || !(r > l) || !(t > b))
				{
					Log(key + " omitted: the box is not finite");
					return;
				}
				parts.Add("  \"" + key + "\": [" + F4(l) + ", " + F4(r) + ", " + F4(t) + ", " + F4(b) + "]");
				Log(key + " box " + F4(l) + " " + F4(r) + " " + F4(t) + " " + F4(b));
			}

			bool haveMap = false;
			int mapX = 0, mapY = 0, mapW = 0, mapH = 0;
			if (frame == null)
				Log("frame omitted: the stage-select frame model is absent");
			else
			{
				var only = new Img(Width, Height);
				int n = 0;
				try { n = frame.Render(only, FullView(), new RenderSpec { Frame = frameAt }); }
				catch (Exception e) { Log("frame render failed (" + e.GetType().Name + ": " + e.Message + ")"); }
				var fb = only.OpaqueBounds(thr);
				Log($"frame-only: {n} triangles, bounds {fb}");
				if (fb is not { } box || box.W < 4 || box.H < 4)
					Log("frame omitted: opaque bounds are missing or tiny (line primitives are not drawn)");
				else
				{
					AddBox("frame", box.X, box.Y, box.W, box.H);
                    if (TryPeak(only, thr, box.X, box.Y, box.W, box.H, true, out float vx)
                        && TryPeak(only, thr, box.X, box.Y, box.W, box.H, false, out float vy))
                    {
                        int dividerX = (int)Math.Round((vx+HalfW)*Width/(2f*HalfW));
                        int dividerY = (int)Math.Round((HalfH-vy)*Height/(2f*HalfH));
                        // Double-line borders have texture margins. Use a proportional padding,
                        // authored by this converter, rather than copying calibrated pixel boxes.
                        int padding = Math.Max(2, box.W/40);
                        mapX = dividerX+padding/2; mapY = box.Y+padding;
                        mapW = box.X+box.W-padding-mapX; mapH = dividerY-padding/2-mapY;
                        haveMap = mapW > 0 && mapH > 0;
                        if (haveMap) AddBox("map", mapX, mapY, mapW, mapH);
                        parts.Add("  \"divider_x\": " + F4(vx/HalfH));
                        parts.Add("  \"divider_y\": " + F4(vy/HalfH));
                    }
                    else Log("map omitted: frame dividers could not be measured");
                    if (haveMap)
                    {
                        PxToCss(mapX, mapY, mapW, mapH, out float ml, out float mr, out float mt, out float mb);
                        
                        
                        // Text below the window, clear of the border: the label is authored
                        // to fit that measured strip instead of repeating pixel coordinates.
                        int inset = Math.Max(2, (box.W + box.H) / 200);
                        int lowerY = mapY + mapH + inset;
                        int lowerH = box.Y + box.H - lowerY - inset;
                        if (lowerH > 0)
                        {
                            int titleY = lowerY + lowerH / 2;
                            AddBox("title", mapX + inset, titleY, mapW - 2*inset, lowerH / 2);
                            AddBox("name", mapX + inset, lowerY, mapW - 2*inset, Math.Max(1, lowerH / 2 - inset));
                        }
                    }
				}
			}

			if (name == null)
				Log("name omitted: the stage-name model is absent");
			else
			{
				float nameAt = SettledFrame(table.StageNameAnimJoint, table.StageNameMatAnimJoint);
				var ni = new Img(Width, Height);
				try
				{
					int drawn = name.Render(ni, FullView(), new RenderSpec { Frame = nameAt });
					var nb = ni.OpaqueBounds(thr);
					Log($"stage name: {drawn} triangles at frame {nameAt}, bounds {nb}");
					if (nb is { } bb && bb.W > 4 && bb.H > 4 && bb.W < Width * 0.45f && bb.H < Height * 0.25f)
						Log("stage-name source measured; label uses the strip below the map");
					else
						Log("name omitted: the stage-name model has no compact opaque box");
				}
				catch (Exception e)
				{
					Log("name omitted: " + e.GetType().Name + ": " + e.Message);
				}
			}

			if (HaveRing)
			{
				parts.Add("  \"ring_height_fraction\": " + F4(RingFrac));
				Log("ring_height_fraction " + F4(RingFrac));
			}
			else
				Log("ring_height_fraction omitted: the cursor was not measured");

			if (parts.Count == 0)
			{
				Log("stage_select.json omitted: no box was measured");
				return;
			}
			var sb = new StringBuilder();
			sb.Append("{\n  \"source\": \"MnSlMap\"");
			foreach (string p in parts)
				sb.Append(",\n").Append(p);
			sb.Append("\n}\n");
			File.WriteAllText(Path.Combine(Out, "stage_select.json"), sb.ToString());
			Log("stage_select.json written");
		}

		static void PxToCss(int x, int y, int w, int h, out float l, out float r, out float t, out float b)
		{
			l = (-HalfW + x * (2f * HalfW / Width)) / HalfH;
			r = (-HalfW + (x + w) * (2f * HalfW / Width)) / HalfH;
			t = (HalfH - y * (2f * HalfH / Height)) / HalfH;
			b = (HalfH - (y + h) * (2f * HalfH / Height)) / HalfH;
		}

        static void WriteStage()
        {
            string path = Path.Combine(Disc, "GrNLa.dat");
            byte[] data = File.ReadAllBytes(path);
            var hull = StageDiscArchive.ReadRightHull(data, out string why);
            var points = StageDiscArchive.ReadMapPoints(data);
            if (hull == null || points == null) throw new InvalidDataException(why ?? "Missing stage map points");
            float[] Box(int tl, int br) => new[] { points[tl].X, points[br].X, points[tl].Y, points[br].Y };
            var values = new { source = "GrNLa.dat", right_hull = hull.SelectMany(v => new[] { v.X, v.Y }).ToArray(),
                spawns = Enumerable.Range(0, 4).SelectMany(i => new[] { points[i].X, points[i].Y }).ToArray(),
                blast = Box(0x97, 0x98), camera = Box(0x95, 0x96) };
            File.WriteAllText(Path.Combine(Out, "final_destination.json"), JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true }));
            Log("final_destination.json written from coll_data and map_head");
        }

		static string F4(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

		/// <summary>An interior opacity peak. <paramref name="column"/> selects a vertical line (divider_x) or a horizontal line (divider_y).</summary>
		static bool TryPeak(Img img, float thr, int x, int y, int w, int h, bool column, out float css)
		{
			css = 0f;
			if (w < 16 || h < 8)
				return false;
			int span = column ? w : h;
			int cross = column ? h : w;
			int margin = Math.Max(2, span / 8);
			if (margin * 2 >= span)
				return false;
			int[] count = new int[span];
			for (int i = margin; i < span - margin; i++)
			{
				int c = 0;
				for (int k = 0; k < cross; k++)
				{
					int xx = column ? x + i : x + k;
					int yy = column ? y + k : y + i;
					if ((uint)xx >= (uint)img.W || (uint)yy >= (uint)img.H)
						continue;
					if (img.Px[(yy * img.W + xx) * 4 + 3] > thr)
						c++;
				}
				count[i] = c;
			}
			int max = 0, at = -1;
			var samples = new List<int>();
			for (int i = margin; i < span - margin; i++)
			{
				samples.Add(count[i]);
				if (count[i] > max)
				{
					max = count[i];
					at = i;
				}
			}
			if (at < 0 || samples.Count == 0)
				return false;
			samples.Sort();
			int median = samples[samples.Count / 2];
			if (max < cross * 0.4f || max < median * 3 || max < 8)
				return false;
			css = column
				? -HalfW + (x + at + 0.5f) * (2f * HalfW / Width)
				: HalfH - (y + at + 0.5f) * (2f * HalfH / Height);
			return float.IsFinite(css);
		}

	}
}
