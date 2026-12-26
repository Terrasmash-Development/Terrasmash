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
		/// The 0.45, 0.25 and 0.6 cutoffs below are acceptance tests, not measurements from the disc.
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
					MeshPieces(frame, frameAt, thr, out Img lines, out var pieces);
					if (lines != null && TryDivider(lines, box, true, out int vx0, out int vx1) && TryDivider(lines, box, false, out int hy0, out int hy1))
					{
						int crossX = (vx0 + vx1) / 2, crossY = (hy0 + hy1) / 2;
						parts.Add("  \"divider_x\": " + F4((-HalfW + (vx0 + vx1) * 0.5f * (2f * HalfW / Width)) / HalfH));
						parts.Add("  \"divider_y\": " + F4((HalfH - (hy0 + hy1) * 0.5f * (2f * HalfH / Height)) / HalfH));

						// The map window: the largest rectangle of the upper right panel that touches no line, with a margin.
						int margin = Px1080(MapMarginPx);
						var panel = LargestEmpty(lines, crossX, box.Y, box.X + box.W, crossY);
						if (panel.W > 2 * margin && panel.H > 2 * margin)
							AddBox("map", panel.X + margin, panel.Y + margin, panel.W - 2 * margin, panel.H - 2 * margin);
						else
							Log("map omitted: the upper right panel has no free rectangle");

						// The dial sits on the crossing of the dividers, the title picture in the lower panel, right of the dial.
						var dial = pieces.FirstOrDefault(p => p.X <= crossX && p.X + p.W > crossX && p.Y <= crossY && p.Y + p.H > crossY);
						var title = pieces.FirstOrDefault(p => p.Y > hy1 && p.X >= (dial.W > 0 ? dial.X + dial.W : vx1 + 1) && p.W > 3 * p.H);
						if (title.W > 0)
							AddBox("title", title.X, title.Y, title.W, title.H);
						else
							Log("title omitted: no wide piece under the horizontal divider");

						// The stage's name (this mod's own text): right of the dial, under the divider, above the title.
						var lower = LargestEmpty(lines, crossX, crossY, box.X + box.W, box.Y + box.H);
						int nameX = dial.W > 0 ? dial.X + dial.W + Px1080(NameDialGapPx) : vx1 + 1 + Px1080(NameDialGapPx);
						int nameY = hy1 + 1 + Px1080(NameDividerGapPx);
						int nameRight = lower.X + lower.W - margin;
						int nameBottom = title.W > 0 ? title.Y - Px1080(NameTitleGapPx) : lower.Y + lower.H - margin;
						if (nameRight > nameX && nameBottom > nameY)
							AddBox("name", nameX, nameY, nameRight - nameX, nameBottom - nameY);
						else
							Log("name omitted: no room between the dial, the divider and the title");
					}
					else Log("map omitted: frame dividers could not be measured");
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

		// This mod's own layout, in pixels of a 1080 px high picture: the room left between the map window and the frame's lines,
		// and between the stage's name and the dial, the divider and the title.
		const int MapMarginPx = 3, NameDialGapPx = 15, NameDividerGapPx = 19, NameTitleGapPx = 11;

		static int Px1080(int px) => (int)Math.Round(px * Height / 1080.0);

		/// <summary>
		/// The frame model mesh by mesh. <paramref name="lines"/> is the joint that reaches furthest (the frame's double lines);
		/// <paramref name="pieces"/> are the bounds of every other display object (the dial, the title).
		/// </summary>
		static void MeshPieces(HsdModel frame, float frameAt, float thr, out Img lines, out List<(int X, int Y, int W, int H)> pieces)
		{
			lines = null;
			pieces = new();
			int linesJoint = -1;
			long best = 0;
			for (int j = 0; j < frame.Joints.Count; j++)
			{
				int joint = j;
				var one = new Img(Width, Height);
				if (frame.Render(one, FullView(), new RenderSpec { Frame = frameAt, Joint = i => i == joint }) == 0)
					continue;
				if (one.OpaqueBounds(thr) is { } b && (long)b.W * b.H > best)
				{
					best = (long)b.W * b.H;
					lines = one;
					linesJoint = joint;
				}
			}
			for (int j = 0; j < frame.Joints.Count; j++)
			{
				if (j == linesJoint)
					continue;
				int joint = j, k = 0;
				for (var d = frame.Joints[j].Dobj; d != null; d = d.Next, k++)
				{
					int dobj = k;
					var one = new Img(Width, Height);
					if (frame.Render(one, FullView(), new RenderSpec { Frame = frameAt, Joint = i => i == joint, Dobj = (_, n) => n == dobj }) == 0)
						continue;
					if (one.OpaqueBounds(thr) is { } b)
					{
						pieces.Add(b);
						Log($"frame piece: joint {joint} object {dobj} bounds {b}");
					}
				}
			}
		}

		/// <summary>Pixels of a line: at least half the strongest alpha of the picture.</summary>
		static bool[] Solid(Img img)
		{
			float max = 0f;
			for (int i = 3; i < img.Px.Length; i += 4)
				max = Math.Max(max, img.Px[i]);
			var solid = new bool[img.W * img.H];
			for (int i = 0; i < solid.Length; i++)
				solid[i] = max > 0f && img.Px[i * 4 + 3] >= max * 0.5f;
			return solid;
		}

		/// <summary>
		/// The divider as a band of pixels [first, last], both lines of the double line included. <paramref name="vertical"/>
		/// selects the vertical one (columns) or the horizontal one (rows). The outer eighths, where the frame's own sides
		/// are, are not searched.
		/// </summary>
		static bool TryDivider(Img img, (int X, int Y, int W, int H) box, bool vertical, out int first, out int last)
		{
			first = last = -1;
			var solid = Solid(img);
			int span = vertical ? box.W : box.H;
			int cross = vertical ? box.H : box.W;
			for (int i = span / 8; i < span - span / 8; i++)
			{
				int c = 0;
				for (int k = 0; k < cross; k++)
					if (solid[vertical ? (box.Y + k) * img.W + box.X + i : (box.Y + i) * img.W + box.X + k])
						c++;
				if (c < cross * 0.6f)
					continue;
				int at = (vertical ? box.X : box.Y) + i;
				if (first < 0)
					first = at;
				last = at;
			}
			return first >= 0 && last - first < span / 8;
		}

		/// <summary>The largest rectangle of [x0, x1) x [y0, y1) with no line pixel in it.</summary>
		static (int X, int Y, int W, int H) LargestEmpty(Img img, int x0, int y0, int x1, int y1)
		{
			var solid = Solid(img);
			x0 = Math.Max(0, x0);
			y0 = Math.Max(0, y0);
			x1 = Math.Min(img.W, x1);
			y1 = Math.Min(img.H, y1);
			(int X, int Y, int W, int H) best = default;
			if (x1 <= x0 || y1 <= y0)
				return best;
			var free = new int[x1 - x0];
			var stack = new Stack<(int Start, int Height)>();
			for (int y = y0; y < y1; y++)
			{
				for (int x = x0; x < x1; x++)
					free[x - x0] = solid[y * img.W + x] ? 0 : free[x - x0] + 1;
				stack.Clear();
				for (int i = 0; i <= free.Length; i++)
				{
					int h = i < free.Length ? free[i] : 0, start = i;
					while (stack.Count > 0 && stack.Peek().Height >= h)
					{
						var top = stack.Pop();
						if ((long)(i - top.Start) * top.Height > (long)best.W * best.H)
							best = (x0 + top.Start, y - top.Height + 1, i - top.Start, top.Height);
						start = top.Start;
					}
					stack.Push((start, h));
				}
			}
			return best;
		}

	}
}
