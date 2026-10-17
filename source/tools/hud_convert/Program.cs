// SPDX-License-Identifier: GPL-3.0-or-later
// HudConvert -- agent:melee-hud, 2026-10-10.
// Makes the private picture folder of the mod's Melee HUD (Common/UI/Hud) from the user's OWN IfAll.usd (or .dat):
//   ScInfDmg_scene_data   the HUD camera and the joints where each player's panel and the timer go (ifall.c)
//   DmgNum_scene_models   the damage digits and the % / stamina sign, with their joint animations (ifstatus.c)
//   DmgMrk_scene_models   the series emblem behind the digits (ifstatus.c ifStatus_802F61FC)
//   Stc_scemdls           the stock icons, the stock "x" and its two digits (ifstock.c)
//   ScInfTim_scene_models the match timer (iftime.c); tdsce the last-five-seconds countdown
// Output (--out, or TERRASMASH_OUT): pics\**\*.png named by the keys Common/UI/Hud/HudAssets asks for, hud_layout.json
// (every number the mod draws with: camera, joint translations, quad rectangles and UVs, animation tables, frame -> image
// tables), convert_log.txt and reference.png (the converter's own render of a 4-player HUD through tools/css_convert's
// HsdRender, the oracle the mod's drawing is compared with). The textures are decoded texel for texel (Gx.cs); a
// picture the mod tints at run time (digits, emblem, icons) is saved untinted, a picture whose colour never changes
// (the timer) is saved with its material already applied. The output is private: never copy it into the mod.
//
// Usage: HudConvert --disc <files> --out <hud-folder> [--dol <dol>]
//        (or TERRASMASH_FILES and TERRASMASH_OUT when the flags are omitted)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CssConvert;
using HSDRaw;
using HSDRaw.Common;
using HSDRaw.Common.Animation;
using HSDRaw.GX;

namespace HudConvert
{
	static class Program
	{
		static string Disc = "", Out = "", DolPath = "";
		static readonly StringBuilder Report = new();
		static readonly Dictionary<string, object> Layout = new();
		static int _pics;

		static int Main(string[] args)
		{
			for (int i = 0; i + 1 < args.Length; i += 2)
			{
				switch (args[i])
				{
					case "--disc": Disc = args[i + 1]; break;
					case "--out": Out = args[i + 1]; break;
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
				Console.Error.WriteLine("HudConvert needs --disc and --out, or TERRASMASH_FILES and TERRASMASH_OUT.");
				return 2;
			}
			string full = Path.GetFullPath(Out);
			if (full.Contains(Path.Combine("tModLoader", "ModSources"), StringComparison.OrdinalIgnoreCase))
			{
				Console.Error.WriteLine("refusing to write inside ModSources: the converted files must stay outside the mod");
				return 2;
			}
			string ifall = new[] { "IfAll.usd", "IfAll.dat" }.Select(n => Path.Combine(Disc, n)).FirstOrDefault(File.Exists);
			if (ifall == null)
			{
				Console.Error.WriteLine($"no IfAll.usd / .dat in {Disc}");
				return 1;
			}
			Directory.CreateDirectory(Path.Combine(Out, "pics"));
			Log($"source {ifall} ({new FileInfo(ifall).Length} bytes, md5 {Md5(File.ReadAllBytes(ifall))})");
			var file = new HSDRawFile(ifall);
			Layout["version"] = 1;
			Layout["source"] = Path.GetFileName(ifall);

			Camera(file);
			Positions(file);
			var num = DamageNumber(file);
			var mark = Mark(file);
			var stock = Stock(file);
			Timer(file);
			Countdown(file);
			Reference(file, num, mark, stock);

			Layout["pictures"] = _pics;
			File.WriteAllText(Path.Combine(Out, "hud_layout.json"), JsonSerializer.Serialize(Layout, new JsonSerializerOptions { WriteIndented = true }));
			if (!WriteDolTables()) return 1;
			Log($"pictures: {_pics}");
			File.WriteAllText(Path.Combine(Out, "convert_log.txt"), Report.ToString());
			File.WriteAllText(Path.Combine(Out, "README.txt"),
				"Made by MeleeTerraria's tools/hud_convert from YOUR OWN IfAll file, for the mod's Melee HUD. Private: never share or publish this folder.\n");
			Console.WriteLine($"done: {Out}");
			return 0;
		}

		// ------------------------------------------------------------------------------------------------- helpers

		static bool WriteDolTables()
		{
			byte[] dol = DolLayout.TryLoad(Disc, DolPath, Log);
			if (dol != null && DolLayout.TryNameTag(dol, out DolLayout.NameTag tag))
			{
				try
				{
					File.WriteAllText(Path.Combine(Out, "player_tag.json"), DolLayout.HudMathJson(dol, true));
					File.WriteAllText(Path.Combine(Out, "magnifier_math.json"), DolLayout.HudMathJson(dol, false));
					Log("player_tag.json and magnifier_math.json written");
                    return true;
				}
				catch (Exception e)
				{
					Log("player_tag.json not written: " + e.Message);
				}
				return false;
			}
			Log("player_tag.json and magnifier_math.json omitted");
            return false;
		}

		static void Log(string s)
		{
			Console.WriteLine(s);
			Report.AppendLine(s);
		}

		static string Md5(byte[] b) => Convert.ToHexString(MD5.HashData(b)).ToLowerInvariant();

		static float R(float v) => (float)Math.Round(v, 5);

		static HSDNullPointerArrayAccessor<HSD_JOBJDesc> Models(HSDRawFile f, string name)
		{
			var root = f.Roots.FirstOrDefault(r => r.Name == name) ?? throw new InvalidDataException($"IfAll has no {name}");
			return new HSDNullPointerArrayAccessor<HSD_JOBJDesc> { _s = root.Data._s };
		}

		/// <summary>Saves a straight RGBA picture as pics/key.png.</summary>
		static void Save(string key, int w, int h, byte[] rgba)
		{
			string path = Path.Combine(Out, "pics", key.Replace('/', Path.DirectorySeparatorChar) + ".png");
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			Png.Write(path, w, h, rgba);
			_pics++;
		}

		static byte[] DecodeImage(HSD_Image img, HSD_Tlut tlut)
		{
			byte[] px = Gx.Decode(img.Format, img.Width, img.Height, img.ImageData, tlut?.Format ?? GXTlutFmt.RGB5A3, tlut?.TlutData);
			return px ?? throw new InvalidDataException($"texture format {img.Format} not supported");
		}

		/// <summary>A joint's quad: its display object is a single axis-aligned rectangle with an affine UV map.</summary>
		sealed class Quad
		{
			public float X0, Y0, X1, Y1;     // local units, X0 < X1, Y0 < Y1 (+Y up)
			public float U0, V0, U1, V1;     // UV at (X0, Y1) [top left] and at (X1, Y0) [bottom right]
		}

		static Quad QuadOf(HSD_DOBJ d, string what)
		{
			var pts = new List<(float X, float Y, float Z, float U, float V)>();
			for (HSD_POBJ p = d.Pobj; p != null; p = p.Next)
				foreach (var v in p.ToDisplayList().Vertices)
					pts.Add((v.POS.X, v.POS.Y, v.POS.Z, v.TEX0.X, v.TEX0.Y));
			if (pts.Count < 3)
				throw new InvalidDataException($"{what}: no vertices");
			var q = new Quad { X0 = pts.Min(p => p.X), X1 = pts.Max(p => p.X), Y0 = pts.Min(p => p.Y), Y1 = pts.Max(p => p.Y) };
			// Every vertex must be a corner, and u must depend on x only, v on y only (an axis-aligned textured quad).
			float? uL = null, uR = null, vT = null, vB = null;
			foreach (var p in pts)
			{
				bool l = Math.Abs(p.X - q.X0) < 1e-4f, r = Math.Abs(p.X - q.X1) < 1e-4f, t = Math.Abs(p.Y - q.Y1) < 1e-4f, b = Math.Abs(p.Y - q.Y0) < 1e-4f;
				if (!(l || r) || !(t || b) || Math.Abs(p.Z) > 1e-4f)
					throw new InvalidDataException($"{what}: not an axis-aligned flat quad ({p.X}, {p.Y}, {p.Z})");
				if (l) Check(ref uL, p.U, what); else Check(ref uR, p.U, what);
				if (t) Check(ref vT, p.V, what); else Check(ref vB, p.V, what);
			}
			q.U0 = uL ?? 0; q.U1 = uR ?? 1; q.V0 = vT ?? 0; q.V1 = vB ?? 1;
			return q;
		}

		static void Check(ref float? slot, float v, string what)
		{
			if (slot == null)
				slot = v;
			else if (Math.Abs(slot.Value - v) > 1e-4f)
				throw new InvalidDataException($"{what}: UV not affine");
		}

		static object QuadJson(Quad q) => new[] { R(q.X0), R(q.Y0), R(q.X1), R(q.Y1), R(q.U0), R(q.V0), R(q.U1), R(q.V1) };

		/// <summary>The material of a display object, as the mod needs it.</summary>
		static Dictionary<string, object> Material(HSD_DOBJ d)
		{
			HSD_MOBJ m = d.Mobj;
			HSD_TOBJ t = m.Textures;
			var mat = m.Material;
			return new Dictionary<string, object>
			{
				["diffuse"] = new[] { (int)(mat?.DIF_R ?? 255), mat?.DIF_G ?? 255, mat?.DIF_B ?? 255 },
				// GX's material alpha register is 8 bits: (u8)(alpha * 255), truncated.
				["alpha"] = (int)((mat?.Alpha ?? 1f) * 255f),
				["color_op"] = t?.ColorOperation.ToString() ?? "NONE",
				["alpha_op"] = t?.AlphaOperation.ToString() ?? "NONE",
				["blend"] = R(t?.Blending ?? 0f),
				["xlu"] = (m.RenderFlags & RENDER_MODE.XLU) != 0,
			};
		}

		/// <summary>Joint animation tracks of one joint at a frame (default = the joint's own value).</summary>
		static float[] Trs(HSD_JOBJ j, HSD_AnimJoint aj, float frame)
		{
			var t = aj?.AOBJ != null ? Tracks.Eval(aj.AOBJ, frame) : new Dictionary<int, float>();
			float V(JointTrackType k, float def) => t.TryGetValue((int)k, out float v) ? v : def;
			return new[] { R(V(JointTrackType.HSD_A_J_TRAX, j.TX)), R(V(JointTrackType.HSD_A_J_TRAY, j.TY)), R(V(JointTrackType.HSD_A_J_SCAX, j.SX)), R(V(JointTrackType.HSD_A_J_SCAY, j.SY)) };
		}

		static int EndFrame(HSD_AnimJoint root)
		{
			float end = 0f;
			if (root != null)
				foreach (var a in root.TreeList)
					if (a.AOBJ != null)
						end = Math.Max(end, a.AOBJ.EndFrame);
			return (int)end;
		}

		static HSD_TexAnim TexAnimOf(HSD_MatAnimJoint mj)
		{
			for (HSD_MatAnim ma = mj?.MaterialAnimation; ma != null; ma = ma.Next)
				for (HSD_TexAnim ta = ma.TextureAnimation; ta != null; ta = ta.Next)
					if ((int)ta.GXTexMapID == 0)
						return ta;
			return null;
		}

		/// <summary>HSD's TObj animation: image = imagetbl[(int) TIMG(frame)], palette = tluttbl[(int) TCLT(frame)].</summary>
		static (int Img, int Tlut) TexFrame(HSD_TexAnim ta, float frame)
		{
			var t = Tracks.Eval(ta.AnimationObject, frame);
			int img = t.TryGetValue((int)TexTrackType.HSD_A_T_TIMG, out float a) ? (int)a : 0;
			int tl = t.TryGetValue((int)TexTrackType.HSD_A_T_TCLT, out float b) ? (int)b : 0;
			return (Math.Clamp(img, 0, Math.Max(0, ta.ImageCount - 1)), Math.Clamp(tl, 0, Math.Max(0, ta.TlutCount - 1)));
		}

		static void SaveTexImage(HSD_TexAnim ta, int img, int tlut, string key)
		{
			HSD_Image im = ta.ImageBuffers[img].Data;
			HSD_Tlut tl = ta.TlutCount > 0 ? ta.TlutBuffers[tlut].Data : null;
			Save(key, im.Width, im.Height, DecodeImage(im, tl));
		}

		// ------------------------------------------------------------------------------------------------- camera, positions

		static void Camera(HSDRawFile f)
		{
			HSDAccessor sd = f.Roots.First(r => r.Name == "ScInfDmg_scene_data").Data;
			// SOBJ +4: the SceneCameraDesc array (inline structs); its first word is the CObjDesc.
			HSDAccessor cobj = sd._s.GetReference<HSDAccessor>(4)._s.GetReference<HSDAccessor>(0);
			var cam = new HSD_Camera { _s = cobj._s };
			float d = cam.eye.V3 - cam.target.V3;
			float halfH = d * MathF.Tan(cam.FieldOfView * 0.5f * MathF.PI / 180f);
			Layout["camera"] = new Dictionary<string, object>
			{
				["projection"] = cam.ProjectionType.ToString(),
				["eye_distance"] = R(d),
				["fov_deg"] = R(cam.FieldOfView),
				["aspect"] = R(cam.Aspect),
				["half_height"] = R(halfH),
			};
			Log($"HUD camera: {cam.ProjectionType}, eye ({cam.eye.V1}, {cam.eye.V2}, {cam.eye.V3}) target ({cam.target.V1}, {cam.target.V2}, {cam.target.V3}), fov {cam.FieldOfView}, aspect {cam.Aspect} -> half height {halfH:0.#####} units at z = 0");
		}

		static void Positions(HSDRawFile f)
		{
			HSDAccessor sd = f.Roots.First(r => r.Name == "ScInfDmg_scene_data").Data;
			var desc = new HSD_SOBJ { _s = sd._s }.JOBJDescs.Array[0];
			var m = new HsdModel(desc.RootJoint, null, null);
			var w = m.World(new RenderSpec());
			// lb_8000B1CC(child, NULL, out) = the translation of the joint's matrix (the root has no parent: its own T).
			var list = new List<float[]>();
			for (int i = 0; i < m.Joints.Count; i++)
				list.Add(new[] { R(w[i].D), R(w[i].H), R(w[i].L) });
			Layout["positions"] = list;
			Log($"ScInfDmg_scene_data: {list.Count} joints; timer joint 13 at ({list[13][0]}, {list[13][1]}); 4-player joints 2..5 at x " +
			    string.Join(", ", Enumerable.Range(2, 4).Select(i => list[i][0].ToString(CultureInfo.InvariantCulture))) + $", y {list[2][1]}");
		}

		// ------------------------------------------------------------------------------------------------- damage digits

		sealed class NumInfo
		{
			public HSD_JOBJDesc Desc;
		}

		static NumInfo DamageNumber(HSDRawFile f)
		{
			var d = Models(f, "DmgNum_scene_models").Array[0];
			var joints = d.RootJoint.TreeList;
			var anims = d.JointAnimations.Array;
			var mats = d.MaterialAnimations.Array;
			var parts = new List<object>();
			// Root children 0..3 = joints 1..4 = Hundreds, Tens, Ones, Percent (if/forward.h IfDamagePlace).
			for (int k = 0; k < 4; k++)
			{
				HSD_JOBJ j = joints[k + 1];
				parts.Add(new Dictionary<string, object>
				{
					["t"] = new[] { R(j.TX), R(j.TY), R(j.TZ) },
					["quad"] = QuadJson(QuadOf(j.Dobj, $"DmgNum joint {k + 1}")),
					["material"] = Material(j.Dobj),
				});
			}
			// The digit pictures (matanim 0, joint 1; the code adds this texanim to all three digits) and the sign's.
			var mj = mats[0].TreeList;
			HSD_TexAnim digit = TexAnimOf(mj[1]), sign = TexAnimOf(mj[4]);
			for (int i = 0; i < digit.ImageCount; i++)
				SaveTexImage(digit, i, 0, $"num/d{i}");
			for (int i = 0; i < sign.ImageCount; i++)
				SaveTexImage(sign, i, 0, $"num/s{i}");
			// The frame the code asks for -> the picture: digit frame 2.0 * d, sign frame 0 or 1 (ifstatus.c).
			var digitFrame = Enumerable.Range(0, 10).Select(dd => TexFrame(digit, 2f * dd).Img).ToArray();
			var signFrame = new[] { TexFrame(sign, 0f).Img, TexFrame(sign, 1f).Img };
			Log($"DmgNum: digit pictures {digit.ImageCount} ({digit.ImageBuffers[0].Data.Width}x{digit.ImageBuffers[0].Data.Height} {digit.ImageBuffers[0].Data.Format}); frame 2*d -> picture [{string.Join(",", digitFrame)}]; sign pictures {sign.ImageCount}, frames 0/1 -> [{string.Join(",", signFrame)}]");
			// The joint animations: per anim, per frame 0..end, per part: [tx, ty, sx, sy].
			var animTables = new List<object>();
			for (int a = 0; a < anims.Length; a++)
			{
				var at = anims[a].TreeList;
				int end = EndFrame(anims[a]);
				var frames = new List<object>();
				for (int fr = 0; fr <= end; fr++)
					frames.Add(Enumerable.Range(1, 4).Select(ji => Trs(joints[ji], at[ji], fr)).ToArray());
				animTables.Add(new Dictionary<string, object> { ["end"] = end, ["frames"] = frames });
				Log($"DmgNum anim {a}: end {end}; rest (frame {end}) " + string.Join(" ", Enumerable.Range(1, 4).Select(ji => $"[{string.Join(",", Trs(joints[ji], at[ji], end))}]")));
			}
			Layout["num"] = new Dictionary<string, object>
			{
				["parts"] = parts,
				["digit_frame_picture"] = digitFrame,
				["sign_frame_picture"] = signFrame,
				["digit_pictures"] = (int)digit.ImageCount,
				["sign_pictures"] = (int)sign.ImageCount,
				["anims"] = animTables,
			};
			return new NumInfo { Desc = d };
		}

		// ------------------------------------------------------------------------------------------------- emblem

		static HSD_JOBJDesc Mark(HSDRawFile f)
		{
			var d = Models(f, "DmgMrk_scene_models").Array[0];
			HSD_JOBJ j = d.RootJoint.TreeList[1];
			HSD_TexAnim ta = TexAnimOf(d.MaterialAnimations.Array[0].TreeList[1]);
			for (int i = 0; i < ta.ImageCount; i++)
				SaveTexImage(ta, i, 0, $"mark/{i}");
			// ifStatus_802F61FC: HSD_TObjReqAnimAll(tobj, 0.5f + gm_80168B34(chara, 0, 0)) -> the picture, for every base 0..63.
			var table = Enumerable.Range(0, 64).Select(b => TexFrame(ta, 0.5f + b).Img).ToArray();
			Layout["mark"] = new Dictionary<string, object>
			{
				["t"] = new[] { R(j.TX), R(j.TY), R(j.TZ) },
				["quad"] = QuadJson(QuadOf(j.Dobj, "DmgMrk joint 1")),
				["material"] = Material(j.Dobj),
				["pictures"] = (int)ta.ImageCount,
				["base_picture"] = table,
			};
			Log($"DmgMrk: {ta.ImageCount} emblem pictures; joint at ({j.TX}, {j.TY}, {j.TZ}); frame 0.5 + base -> picture: [{string.Join(",", table.Take(30))}]");
			return d;
		}

		// ------------------------------------------------------------------------------------------------- stocks

		static HSD_JOBJDesc Stock(HSDRawFile f)
		{
			var d = Models(f, "Stc_scemdls").Array[0];
			var joints = d.RootJoint.TreeList;
			HSD_AnimJoint anim = d.JointAnimations.Array[0];
			var at = anim.TreeList;
			var mats = d.MaterialAnimations.Array[0].TreeList;
			var m = new HsdModel(d.RootJoint, null, null);
			var w = m.World(new RenderSpec());
			// x4[0..16] = joints 0..16 by tree index (lb_80011E24 with 0, 1, ..., 16).
			var parts = new List<object>();
			for (int i = 0; i < joints.Count; i++)
			{
				HSD_JOBJ j = joints[i];
				var e = new Dictionary<string, object>
				{
					["index"] = i,
					["world"] = new[] { R(w[i].D), R(w[i].H), R(w[i].L) },
					["hidden"] = (j.Flags & JOBJ_FLAG.HIDDEN) != 0,
				};
				if (j.Dobj != null)
				{
					var quads = new List<object>();
					int di = 0;
					for (HSD_DOBJ dd = j.Dobj; dd != null; dd = dd.Next, di++)
						quads.Add(new Dictionary<string, object> { ["quad"] = QuadJson(QuadOf(dd, $"Stc joint {i} dobj {di}")), ["material"] = Material(dd) });
					e["dobjs"] = quads;
				}
				// Joint animation frames 0..10 (the icons walk their anim frame 0 -> 10 when a stock is lost).
				e["anim"] = Enumerable.Range(0, 11).Select(fr => Trs(j, at.Count > i ? at[i] : null, fr)).ToArray();
				parts.Add(e);
			}
			// The icon pictures: TIMG / TCLT of joint 1's texanim at every frame 0..249 (frame = gm_80168BF8 = base + 30 * costume).
			HSD_TexAnim icon = TexAnimOf(mats[1]);
			var frameKey = new List<string>();
			var saved = new HashSet<string>();
			for (int fr = 0; fr < 250; fr++)
			{
				var (img, tl) = TexFrame(icon, fr);
				string key = $"{img}_{tl}";
				frameKey.Add(key);
				if (saved.Add(key))
					SaveTexImage(icon, img, tl, $"stock/icon/{key}");
			}
			// The "x" of more than five stocks (joint 14's own texture) and the stock digits (joints 15 / 16's texanim).
			HSD_TOBJ times = joints[14].Dobj.Mobj.Textures;
			Save("stock/x", times.ImageData.Width, times.ImageData.Height, DecodeImage(times.ImageData, times.TlutData));
			HSD_TexAnim dig = TexAnimOf(mats[15]);
			for (int i = 0; i < dig.ImageCount; i++)
				SaveTexImage(dig, i, 0, $"stock/n{i}");
			var digFrame = Enumerable.Range(0, 11).Select(v => TexFrame(dig, v).Img).ToArray();
			Layout["stock"] = new Dictionary<string, object>
			{
				["joints"] = parts,
				["icon_frame_picture"] = frameKey,
				["digit_frame_picture"] = digFrame,
				["digit_pictures"] = (int)dig.ImageCount,
			};
			Log($"Stc_scemdls: {joints.Count} joints, {saved.Count} distinct icon pictures over frames 0..249 ({icon.ImageCount} images, {icon.TlutCount} palettes); stock digits {dig.ImageCount} pictures, frame -> [{string.Join(",", digFrame)}]");
			for (int i = 0; i < joints.Count; i++)
				Log($"  stock joint {i}: world ({w[i].D:0.###}, {w[i].H:0.###}) hidden {(joints[i].Flags & JOBJ_FLAG.HIDDEN) != 0} anim f0 [{string.Join(",", Trs(joints[i], at.Count > i ? at[i] : null, 0))}] f10 [{string.Join(",", Trs(joints[i], at.Count > i ? at[i] : null, 10))}]");
			return d;
		}

		// ------------------------------------------------------------------------------------------------- timer

		/// <summary>sysdolphin tobj.c's colour and alpha map of one texel over the material (prev), as HsdRender.Shade does.</summary>
		static byte[] Bake(byte[] tex, HSD_DOBJ d)
		{
			HSD_MOBJ m = d.Mobj;
			HSD_TOBJ t = m.Textures;
			var mat = m.Material;
			float dr = (mat?.DIF_R ?? 255) / 255f, dg = (mat?.DIF_G ?? 255) / 255f, db = (mat?.DIF_B ?? 255) / 255f;
			float da = (int)((mat?.Alpha ?? 1f) * 255f) / 255f;
			float bl = t.Blending;
			var o = new byte[tex.Length];
			for (int i = 0; i < tex.Length; i += 4)
			{
				float[] s = { tex[i] / 255f, tex[i + 1] / 255f, tex[i + 2] / 255f, tex[i + 3] / 255f };
				float[] p = { dr, dg, db, da };
				switch (t.ColorOperation)
				{
					case COLORMAP.ALPHA_MASK: for (int c = 0; c < 3; c++) p[c] += (s[c] - p[c]) * s[3]; break;
					case COLORMAP.RGB_MASK: for (int c = 0; c < 3; c++) p[c] += (s[c] - p[c]) * s[c]; break;
					case COLORMAP.BLEND: for (int c = 0; c < 3; c++) p[c] += (s[c] - p[c]) * bl; break;
					case COLORMAP.MODULATE: for (int c = 0; c < 3; c++) p[c] *= s[c]; break;
					case COLORMAP.REPLACE: for (int c = 0; c < 3; c++) p[c] = s[c]; break;
					case COLORMAP.ADD: for (int c = 0; c < 3; c++) p[c] = Math.Clamp(p[c] + s[c], 0f, 1f); break;
					case COLORMAP.SUB: for (int c = 0; c < 3; c++) p[c] = Math.Clamp(p[c] - s[c], 0f, 1f); break;
				}
				switch (t.AlphaOperation)
				{
					case ALPHAMAP.ALPHA_MASK: p[3] += (s[3] - p[3]) * s[3]; break;
					case ALPHAMAP.BLEND: p[3] += (s[3] - p[3]) * bl; break;
					case ALPHAMAP.MODULATE: p[3] *= s[3]; break;
					case ALPHAMAP.REPLACE: p[3] = s[3]; break;
					case ALPHAMAP.ADD: p[3] = Math.Clamp(p[3] + s[3], 0f, 1f); break;
					case ALPHAMAP.SUB: p[3] = Math.Clamp(p[3] - s[3], 0f, 1f); break;
				}
				for (int c = 0; c < 4; c++)
					o[i + c] = (byte)Math.Clamp((int)MathF.Round(p[c] * 255f), 0, 255);
			}
			return o;
		}

		static void Timer(HSDRawFile f)
		{
			var d = Models(f, "ScInfTim_scene_models").Array[0];
			var joints = d.RootJoint.TreeList;
			var mats = d.MaterialAnimations.Array[0].TreeList;
			var parts = new List<object>();
			var seen = new Dictionary<string, string>();
			string SaveBaked(byte[] px, int w, int h)
			{
				string md5 = Md5(px).Substring(0, 12);
				if (!seen.TryGetValue(md5, out string key))
				{
					key = $"time/{seen.Count}";
					seen[md5] = key;
					Save(key, w, h, px);
				}
				return key;
			}
			// digits[0..9] = the root's children in sibling order = joints 1..10 (iftime.c ifTime_CreateTimers).
			for (int k = 0; k < 10; k++)
			{
				HSD_JOBJ j = joints[k + 1];
				HSD_DOBJ dd = j.Dobj;
				HSD_TexAnim ta = mats.Count > k + 1 ? TexAnimOf(mats[k + 1]) : null;
				var pics = new List<string>();
				if (ta == null)
				{
					HSD_TOBJ t = dd.Mobj.Textures;
					pics.Add(SaveBaked(Bake(DecodeImage(t.ImageData, t.TlutData), dd), t.ImageData.Width, t.ImageData.Height));
				}
				else
				{
					// ifTime_SetDigit: HSD_AObjReqAnim(tobj aobj, digit) -> picture TIMG(digit).
					for (int v = 0; v < 10; v++)
					{
						var (img, tl) = TexFrame(ta, v);
						HSD_Image im = ta.ImageBuffers[img].Data;
						pics.Add(SaveBaked(Bake(DecodeImage(im, ta.TlutCount > 0 ? ta.TlutBuffers[tl].Data : null), dd), im.Width, im.Height));
					}
				}
				parts.Add(new Dictionary<string, object>
				{
					["t"] = new[] { R(j.TX), R(j.TY), R(j.TZ) },
					["quad"] = QuadJson(QuadOf(dd, $"ScInfTim joint {k + 1}")),
					["material"] = Material(dd),
					["pictures"] = pics,
				});
			}
			Layout["timer"] = new Dictionary<string, object> { ["parts"] = parts };
			Log($"ScInfTim: 10 parts, {seen.Count} distinct baked pictures; part x: {string.Join(", ", Enumerable.Range(1, 10).Select(i => joints[i].TX.ToString(CultureInfo.InvariantCulture)))}");
		}

		// ------------------------------------------------------------------------------------------------- countdown

		/// <summary>HsdRender caches decoded textures by a key; filling that cache from Gx.Decode makes it use the exact decode
		/// (HSDRaw's own returns an empty picture for an I4 texture smaller than one block).</summary>
		static void Prefill(HSD_JOBJ root)
		{
			var cacheField = typeof(Tex).GetField("Cache", BindingFlags.NonPublic | BindingFlags.Static);
			var cache = (System.Collections.IDictionary)cacheField.GetValue(null);
			void Add(HSD_Image img, HSD_Tlut tlut, GXWrapMode ws, GXWrapMode wt)
			{
				if (img == null)
					return;
				string key = $"{img._s.GetHashCode()}:{tlut?._s.GetHashCode()}:{ws}:{wt}";
				byte[] px = DecodeImage(img, tlut);
				var t = new Tex { W = img.Width, H = img.Height, WrapS = ws, WrapT = wt, Px = new float[img.Width * img.Height * 4] };
				for (int i = 0; i < px.Length; i++)
					t.Px[i] = px[i] / 255f;
				cache[key] = t;
			}
			foreach (HSD_JOBJ j in root.TreeList)
				for (HSD_DOBJ d = j.Dobj; d != null; d = d.Next)
					for (HSD_TOBJ t = d.Mobj?.Textures; t != null; t = t.Next)
						Add(t.ImageData, t.TlutData, t.WrapS, t.WrapT);
		}

		static void PrefillTexAnims(HSD_MatAnimJoint mat, HSD_JOBJ root)
		{
			if (mat == null)
				return;
			var cacheField = typeof(Tex).GetField("Cache", BindingFlags.NonPublic | BindingFlags.Static);
			var cache = (System.Collections.IDictionary)cacheField.GetValue(null);
			var mats = mat.TreeList;
			var joints = root.TreeList;
			for (int i = 0; i < mats.Count && i < joints.Count; i++)
			{
				int di = 0;
				for (HSD_MatAnim ma = mats[i].MaterialAnimation; ma != null; ma = ma.Next, di++)
				{
					HSD_DOBJ d = joints[i].Dobj;
					for (int k = 0; k < di && d != null; k++) d = d.Next;
					HSD_TOBJ t0 = d?.Mobj?.Textures;
					for (HSD_TexAnim ta = ma.TextureAnimation; ta != null; ta = ta.Next)
					{
						if (t0 == null) continue;
						for (int a = 0; a < ta.ImageCount; a++)
							for (int b = 0; b < Math.Max(1, (int)ta.TlutCount); b++)
							{
								HSD_Image img = ta.ImageBuffers[a].Data;
								HSD_Tlut tl = ta.TlutCount > 0 ? ta.TlutBuffers[b].Data : t0.TlutData;
								string key = $"{img._s.GetHashCode()}:{tl?._s.GetHashCode()}:{t0.WrapS}:{t0.WrapT}";
								byte[] px = DecodeImage(img, tl);
								var tex = new Tex { W = img.Width, H = img.Height, WrapS = t0.WrapS, WrapT = t0.WrapT, Px = new float[img.Width * img.Height * 4] };
								for (int q = 0; q < px.Length; q++) tex.Px[q] = px[q] / 255f;
								cache[key] = tex;
							}
					}
				}
			}
		}

		static void Countdown(HSDRawFile f)
		{
			var d = Models(f, "tdsce").Array[0];
			var joints = d.RootJoint.TreeList;
			var anims = d.JointAnimations.Array;
			Prefill(d.RootJoint);
			// Each numeral (joints 1..5) rendered on its own, its joint at identity, at 64 px per unit: the mod scales and
			// moves it with the animation table. The picture's box in units is recorded (pivot = the joint origin).
			const float ppu = 64f;
			var pics = new List<object>();
			for (int k = 1; k <= 5; k++)
			{
				HSD_JOBJ j = joints[k];
				float tx = j.TX, ty = j.TY, sx = j.SX, sy = j.SY, sz = j.SZ;
				var flags = j.Flags;
				j.TX = 0; j.TY = 0; j.SX = 1; j.SY = 1; j.SZ = 1;
				j.Flags &= ~JOBJ_FLAG.HIDDEN;
				float half = 3f;
				var cam = new Cam(-half, half, half, -half, (int)(2 * half * ppu), (int)(2 * half * ppu), 1e6f);
				var img = new Img(cam.W, cam.Hh);
				new HsdModel(d.RootJoint, null, null).Render(img, cam, new RenderSpec { Joint = i => i == k });
				j.TX = tx; j.TY = ty; j.SX = sx; j.SY = sy; j.SZ = sz; j.Flags = flags;
				Save($"count/{k}", img.W, img.H, img.ToRgba8());
				pics.Add(new[] { -half, half, half, -half });   // l, r, t, b in units
			}
			var tables = new List<object>();
			for (int a = 0; a < anims.Length; a++)
			{
				var at = anims[a].TreeList;
				int end = EndFrame(anims[a]);
				var frames = new List<object>();
				for (int fr = 0; fr <= end; fr++)
				{
					var row = new List<float[]>();
					for (int k = 1; k <= 5; k++)
					{
						var trs = Trs(joints[k], at[k], fr);
						var tr = at[k].AOBJ != null ? Tracks.Eval(at[k].AOBJ, fr) : new Dictionary<int, float>();
						float branch = tr.TryGetValue((int)JointTrackType.HSD_A_J_BRANCH, out float bv) ? bv : ((joints[k].Flags & JOBJ_FLAG.HIDDEN) != 0 ? 0f : 1f);
						row.Add(new[] { trs[0], trs[1], trs[2], trs[3], branch });
					}
					frames.Add(row);
				}
				tables.Add(new Dictionary<string, object> { ["end"] = end, ["frames"] = frames });
			}
			Layout["countdown"] = new Dictionary<string, object> { ["picture_box"] = pics, ["anims"] = tables };
			Log($"tdsce: 5 numerals rendered at {ppu} px/unit; {anims.Length} anims (anim k shows joint 5 - k: " +
			    string.Join(" ", Enumerable.Range(0, anims.Length).Select(a => $"{a}->j{1 + Enumerable.Range(0, 5).First(k => ((List<float[]>)((List<object>)((Dictionary<string, object>)tables[a])["frames"])[0])[k][4] != 0f)}")) + ")");
		}

		// ------------------------------------------------------------------------------------------------- reference render

		/// <summary>
		/// The oracle: four panels drawn by HsdRender from the scene graph itself (joints at their rest pose, digits by their
		/// texture-animation frame, emblem and digit colours written into the materials as the game's code does), at a 16:9
		/// 1920x1080 view of the HUD camera with square pixels. P1 Mario 0 %, P2 Fox 111 % red, P3 Marth 150 %, P4 Sheik 999 %,
		/// stocks 4, 3, 2, 1 (costume 0). The mod's own drawing of the same state is compared with it (tests).
		/// </summary>
		static void Reference(HSDRawFile f, NumInfo num, HSD_JOBJDesc mark, HSD_JOBJDesc stock)
		{
			const int W = 1920, H = 1080;
			HSDAccessor sd = f.Roots.First(r => r.Name == "ScInfDmg_scene_data").Data;
			HSDAccessor cobj = sd._s.GetReference<HSDAccessor>(4)._s.GetReference<HSDAccessor>(0);
			var hc = new HSD_Camera { _s = cobj._s };
			float D = hc.eye.V3 - hc.target.V3, halfH = D * MathF.Tan(hc.FieldOfView * 0.5f * MathF.PI / 180f), halfW = halfH * 16f / 9f;
			var cam = new Cam(-halfW, halfW, halfH, -halfH, W, H, D);
			var img = new Img(W, H);
			img.Clear(0.18f, 0.22f, 0.30f, 1f);
			var pos = (List<float[]>)Layout["positions"];
			var players = new[] { (dmg: 0, ck: 8, stocks: 4), (dmg: 111, ck: 2, stocks: 3), (dmg: 150, ck: 9, stocks: 2), (dmg: 999, ck: 0x13, stocks: 1) };
			byte[][] port = { new byte[] { 0x99, 0x1A, 0x1A }, new byte[] { 0x33, 0x33, 0x80 }, new byte[] { 0x80, 0x66, 0x00 }, new byte[] { 0x1A, 0x66, 0x1A } };
			Prefill(num.Desc.RootJoint);
			PrefillTexAnims(num.Desc.MaterialAnimations.Array[0], num.Desc.RootJoint);
			Prefill(mark.RootJoint);
			PrefillTexAnims(mark.MaterialAnimations.Array[0], mark.RootJoint);
			Prefill(stock.RootJoint);
			PrefillTexAnims(stock.MaterialAnimations.Array[0], stock.RootJoint);
			var numJ = num.Desc.RootJoint.TreeList;
			var anim0 = num.Desc.JointAnimations.Array[0].TreeList;
			int end0 = EndFrame(num.Desc.JointAnimations.Array[0]);
			float oneGap = DolLayout.ReadFloat(DolLayout.TryLoad(Disc, DolPath, Log), 0x804DDA70);
			for (int p = 0; p < 4; p++)
			{
				var (dmg, ck, stocks) = players[p];
				float px = pos[2 + p][0], py = pos[2 + p][1], pz = pos[2 + p][2];
				// gm_80168B34(chara, 0, 0): Zelda / Sheik share base 0x12; kinds above Sheik are shifted down by one.
				int baseIdx = ck == 0x12 || ck == 0x13 ? 0x12 : ck > 0x13 ? ck - 1 : ck;
				// The emblem: the material diffuse is the port colour (gm_80160968), frame 0.5 + base; joint + 0.25 in X.
				var mj = mark.RootJoint.TreeList[1];
				mj.Dobj.Mobj.Material.DIF_R = port[p][0]; mj.Dobj.Mobj.Material.DIF_G = port[p][1]; mj.Dobj.Mobj.Material.DIF_B = port[p][2];
				new HsdModel(mark.RootJoint, null, mark.MaterialAnimations.Array[0]).Render(img, cam,
					new RenderSpec { Frame = 0.5f + baseIdx, OffsetX = px + 0.25f, OffsetY = py, OffsetZ = pz });
				// The digits at the rest pose of anim 0 (its end frame), coloured as ifstatus.c.
				// The narrower digit uses the gap read from the player's DOL.
				int c = Math.Clamp(dmg, 0, 300);
				float fac = c / 300f;
				byte cr = (byte)(fac * (0x50 - 0xFF) + 0xFF), cg = (byte)(fac * (0 - 0xFF) + 0xFF), cb = (byte)(fac * (0 - 0xFF) + 0xFF);
				float ones = dmg % 10 == 1 ? oneGap : 0f, tens = (dmg % 100) / 10 == 1 ? oneGap : 0f, hund = (dmg % 1000) / 100 == 1 ? oneGap : 0f;
                float[] dx = { ones + tens + tens + hund, ones + tens, 0f, -ones };
				int[] dig = { (dmg % 1000) / 100, (dmg % 100) / 10, dmg % 10 };
				for (int k = 0; k < 4; k++)
				{
					if (k == 0 && dig[0] == 0) continue;
					if (k == 1 && dig[0] == 0 && dig[1] == 0) continue;
					HSD_JOBJ j = numJ[k + 1];
					var rest = Trs(j, anim0[k + 1], end0);
					float otx = j.TX, oty = j.TY;
					j.TX = rest[0] + dx[k];
					j.TY = rest[1];
					var mat = j.Dobj.Mobj.Material;
					mat.DIF_R = cr; mat.DIF_G = cg; mat.DIF_B = cb;
					int kk = k;
					new HsdModel(num.Desc.RootJoint, null, num.Desc.MaterialAnimations.Array[0]).Render(img, cam,
						new RenderSpec { Joint = i => i == kk + 1, FrameOf = i => kk < 3 ? 2f * dig[kk] : 0f, OffsetX = px, OffsetY = py, OffsetZ = pz });
					j.TX = otx; j.TY = oty;
				}
				// Stock icons 1..stocks at anim frame 0, picture frame = base + 30 * costume (costume 0).
				int iconBase = ck == 0x13 ? 0x19 : baseIdx;   // Sheik's own icon when Sheik is the active fighter (arg1 == 7)
				new HsdModel(stock.RootJoint, null, stock.MaterialAnimations.Array[0]).Render(img, cam,
					new RenderSpec { FrameOf = i => i >= 1 && i <= 7 ? (float)iconBase : 0f, Joint = i => i >= 1 && i <= stocks, OffsetX = px, OffsetY = py, OffsetZ = pz });
			}
			Png.Write(Path.Combine(Out, "reference.png"), W, H, img.ToRgba8());
			Log("reference.png: 4 panels by HsdRender from the scene graph (P1 Mario 0, P2 Fox 111, P3 Marth 150, P4 Sheik 999; stocks 4..1)");
		}
	}
}
