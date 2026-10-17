// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using MeleeTerraria.Common.Configs;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>A textured rectangle in a joint's own units (+Y up) and the texture coordinates of its top-left and bottom-right corners.</summary>
	public readonly struct HudQuad
	{
		public readonly float X0, Y0, X1, Y1, U0, V0, U1, V1;

		public HudQuad(float x0, float y0, float x1, float y1, float u0 = 0f, float v0 = 0f, float u1 = 1f, float v1 = 1f)
		{
			X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; U0 = u0; V0 = v0; U1 = u1; V1 = v1;
		}
	}

	/// <summary>
	/// Every number the HUD draws with, as tools/hud_convert measured it from the user's own IfAll file (hud_layout.json in
	/// the converted folder): the HUD camera, the ScInfDmg_scene_data joints (where each panel and the timer go), the quads,
	/// materials and joint animations of the damage number, the emblem, the stock row, the timer and the countdown, and the
	/// frame -> picture tables of their texture animations. <see cref="Default"/> is a structural stand-in (no disc
	/// coordinates) used when the file is missing or damaged. The first-run notice is raised only when the file is absent.
	/// Pure (Newtonsoft only, plus the path lookup).
	/// </summary>
	public sealed class HudLayout
	{
		public sealed class StockJoint
		{
			public float[] World = new float[3];
			public bool Hidden;
			public HudQuad[] Quads = Array.Empty<HudQuad>();
			public int[] Alpha = Array.Empty<int>();
			/// <summary>[frame 0..10][tx, ty, sx, sy] (joint-local; the icons' anim 0).</summary>
			public float[][] Anim;
		}

		public sealed class TimerPart
		{
			public float[] T = new float[3];
			public HudQuad Quad;
			public string[] Pictures = Array.Empty<string>();
		}

		public sealed class CountAnim
		{
			public int End;
			/// <summary>[frame][numeral 0..4 = joints 1..5][tx, ty, sx, sy, branch].</summary>
			public float[][][] Frames;
		}

		public bool FromFile;
		public string Source = "missing";

		// The HUD camera (ScInfDmg_scene_data's CObj): perspective, eye at z = EyeDistance, half height at z = 0.
		// 1 is a positive stand-in so a missing file does not divide by zero. The file overwrites both.
		public float EyeDistance = 1f, HalfHeight = 1f;

		/// <summary>The 14 ScInfDmg_scene_data joints' translations (ifAll_802F370C / ifAll_802F343C pick from them).</summary>
		public float[][] Positions;

		// The damage number (DmgNum): parts Hundreds, Tens, Ones, Percent.
		public float[][] NumT = new float[4][];
		public HudQuad[] NumQuad = new HudQuad[4];
		public int[] NumAlpha = { 255, 255, 255, 255 };
		public HudAnimTable[] NumAnims;
		public int[] DigitFramePicture = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
		public int[] SignFramePicture = { 0, 1 };

		// The emblem (DmgMrk). A unit quad until the file replaces it.
		public float[] MarkT = { 0f, 0f, 0f };
		public HudQuad MarkQuad = new(-0.5f, -0.5f, 0.5f, 0.5f);
		public int MarkAlpha = 255;
		public int[] MarkBasePicture;

		// The stock row (Stc_scemdls model 0).
		public StockJoint[] Stock;
		public string[] IconFramePicture;
		public int[] StockDigitFramePicture;

		// The timer (ScInfTim) and the countdown (tdsce).
		public TimerPart[] Timer;
		public float[][] CountBox;
		public CountAnim[] CountAnims;

		// ------------------------------------------------------------------------------------------- defaults

		/// <summary>
		/// The stand-in used when hud_layout.json is missing or damaged. Notices only when the file is not on disk
		/// (a present file is parsed next and replaces this). The numbers are not a copy of the disc.
		/// </summary>
		public static HudLayout Default()
		{
			string dir = DiscData.Folder("hud");
			string path = string.IsNullOrWhiteSpace(dir) ? null : Path.Combine(dir, "hud_layout.json");
			if (path == null || !File.Exists(path))
				DiscData.NoteMissing(path ?? "hud_layout.json");
			return Skeleton();
		}

		/// <summary>A layout the painter can walk: arrays present, quads non-empty, no disc coordinates. No notice.</summary>
		public static HudLayout Skeleton()
		{
			var l = new HudLayout();
			l.Source = "missing";
			l.FromFile = false;
			l.EyeDistance = 1f;
			l.HalfHeight = 1f;
			l.Positions = new float[14][];
			for (int i = 0; i < 14; i++)
				l.Positions[i] = new float[3];
			var rest = new float[4][];
			for (int i = 0; i < 4; i++)
			{
				l.NumT[i] = new float[3];
				l.NumQuad[i] = new HudQuad(-0.5f, -0.5f, 0.5f, 0.5f);
				rest[i] = new[] { 0f, 0f, 1f, 1f };
			}
			var t = new HudAnimTable { End = 0, Frames = new[] { rest } };
			l.NumAnims = new[] { t, t };
			l.MarkT = new[] { 0f, 0f, 0f };
			l.MarkQuad = new HudQuad(-0.5f, -0.5f, 0.5f, 0.5f);
			l.MarkAlpha = 255;
			l.MarkBasePicture = new int[64];
			l.Stock = new StockJoint[HudStockRow.JointCount];
			for (int i = 0; i < l.Stock.Length; i++)
				l.Stock[i] = new StockJoint { World = new float[3], Quads = Array.Empty<HudQuad>(), Alpha = Array.Empty<int>() };
			l.IconFramePicture = Array.Empty<string>();
			l.StockDigitFramePicture = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
			l.Timer = new TimerPart[10];
			for (int i = 0; i < 10; i++)
				l.Timer[i] = new TimerPart { T = new float[3], Quad = new HudQuad(-0.5f, -0.5f, 0.5f, 0.5f), Pictures = Array.Empty<string>() };
			l.CountBox = null;
			l.CountAnims = null;
			return l;
		}

		// ------------------------------------------------------------------------------------------- the file

		/// <summary>Reads hud_layout.json. Any problem (bad JSON, a missing or non-finite number, a wrong count) gives null and
		/// the reason: the caller then uses <see cref="Default"/>. Never throws.</summary>
		public static HudLayout Parse(string json, out string why)
		{
			why = null;
			try
			{
				JObject o = JObject.Parse(json);
				var l = Skeleton();
				l.FromFile = true;
				l.Source = Str(o["source"]) ?? "hud_layout.json";
				JToken cam = o["camera"];
				l.EyeDistance = Num(cam?["eye_distance"], 1f, 10000f);
				l.HalfHeight = Num(cam?["half_height"], 0.01f, 10000f);

				JArray pos = Arr(o["positions"], 14, 64);
				l.Positions = new float[pos.Count][];
				for (int i = 0; i < pos.Count; i++)
					l.Positions[i] = Floats(pos[i], 3);

				JToken num = o["num"];
				JArray parts = Arr(num?["parts"], 4, 4);
				for (int i = 0; i < 4; i++)
				{
					l.NumT[i] = Floats(parts[i]["t"], 3);
					l.NumQuad[i] = Quad(parts[i]["quad"]);
					l.NumAlpha[i] = Int(parts[i]["material"]?["alpha"], 0, 255);
				}
				l.DigitFramePicture = Ints(num["digit_frame_picture"], 10, 0, 63);
				l.SignFramePicture = Ints(num["sign_frame_picture"], 2, 0, 63);
				JArray anims = Arr(num["anims"], 2, 8);
				l.NumAnims = new HudAnimTable[anims.Count];
				for (int a = 0; a < anims.Count; a++)
				{
					int end = Int(anims[a]["end"], 0, 10000);
					JArray frames = Arr(anims[a]["frames"], end + 1, end + 1);
					var t = new HudAnimTable { End = end, Frames = new float[frames.Count][][] };
					for (int f = 0; f < frames.Count; f++)
					{
						JArray row = Arr(frames[f], 4, 4);
						t.Frames[f] = new float[4][];
						for (int p = 0; p < 4; p++)
							t.Frames[f][p] = Floats(row[p], 4);
					}
					l.NumAnims[a] = t;
				}

				JToken mark = o["mark"];
				l.MarkT = Floats(mark?["t"], 3);
				l.MarkQuad = Quad(mark["quad"]);
				l.MarkAlpha = Int(mark["material"]?["alpha"], 0, 255);
				l.MarkBasePicture = Ints(mark["base_picture"], 64, 0, 255);

				JToken stock = o["stock"];
				JArray joints = Arr(stock?["joints"], HudStockRow.JointCount, HudStockRow.JointCount);
				l.Stock = new StockJoint[joints.Count];
				for (int i = 0; i < joints.Count; i++)
				{
					var j = new StockJoint { World = Floats(joints[i]["world"], 3), Hidden = joints[i]["hidden"]?.Type == JTokenType.Boolean && (bool)joints[i]["hidden"] };
					if (joints[i]["dobjs"] is JArray dobjs)
					{
						j.Quads = new HudQuad[dobjs.Count];
						j.Alpha = new int[dobjs.Count];
						for (int d = 0; d < dobjs.Count; d++)
						{
							j.Quads[d] = Quad(dobjs[d]["quad"]);
							j.Alpha[d] = Int(dobjs[d]["material"]?["alpha"], 0, 255);
						}
					}
					JArray an = Arr(joints[i]["anim"], 11, 11);
					j.Anim = new float[11][];
					for (int f = 0; f < 11; f++)
						j.Anim[f] = Floats(an[f], 4);
					l.Stock[i] = j;
				}
				JArray icons = Arr(stock["icon_frame_picture"], 60, 1000);
				l.IconFramePicture = new string[icons.Count];
				for (int i = 0; i < icons.Count; i++)
					l.IconFramePicture[i] = Key(icons[i]);
				l.StockDigitFramePicture = Ints(stock["digit_frame_picture"], 11, 0, 63);

				JArray tparts = Arr(o["timer"]?["parts"], 10, 10);
				l.Timer = new TimerPart[10];
				for (int i = 0; i < 10; i++)
				{
					JArray pics = Arr(tparts[i]["pictures"], 1, 10);
					var tp = new TimerPart { T = Floats(tparts[i]["t"], 3), Quad = Quad(tparts[i]["quad"]), Pictures = new string[pics.Count] };
					for (int k = 0; k < pics.Count; k++)
						tp.Pictures[k] = Key(pics[k]);
					l.Timer[i] = tp;
				}

				JToken cd = o["countdown"];
				JArray boxes = Arr(cd?["picture_box"], 5, 5);
				l.CountBox = new float[5][];
				for (int i = 0; i < 5; i++)
					l.CountBox[i] = Floats(boxes[i], 4);
				JArray cas = Arr(cd["anims"], 5, 5);
				l.CountAnims = new CountAnim[5];
				for (int a = 0; a < 5; a++)
				{
					int end = Int(cas[a]["end"], 0, 10000);
					JArray frames = Arr(cas[a]["frames"], end + 1, end + 1);
					var ca = new CountAnim { End = end, Frames = new float[frames.Count][][] };
					for (int f = 0; f < frames.Count; f++)
					{
						JArray row = Arr(frames[f], 5, 5);
						ca.Frames[f] = new float[5][];
						for (int k = 0; k < 5; k++)
							ca.Frames[f][k] = Floats(row[k], 5);
					}
					l.CountAnims[a] = ca;
				}
				return l;
			}
			catch (Exception e)
			{
				why = e is BadLayout ? e.Message : $"{e.GetType().Name}: {e.Message}";
				return null;
			}
		}

		private sealed class BadLayout : Exception
		{
			public BadLayout(string m) : base(m) { }
		}

		private static string Str(JToken t) => t != null && t.Type == JTokenType.String ? (string)t : null;

		private static string Key(JToken t)
		{
			string s = Str(t);
			if (string.IsNullOrEmpty(s) || s.Length > 64)
				throw new BadLayout("a picture key is missing or too long");
			foreach (char c in s)
				if (!(char.IsLetterOrDigit(c) || c == '_' || c == '/'))
					throw new BadLayout($"bad picture key '{s}'");
			return s;
		}

		private static float Num(JToken t, float min, float max)
		{
			if (t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float))
				throw new BadLayout("a number is missing");
			float v = t.Value<float>();
			if (!float.IsFinite(v) || v < min || v > max)
				throw new BadLayout($"number {v} out of range");
			return v;
		}

		private static int Int(JToken t, int min, int max)
		{
			if (t == null || t.Type != JTokenType.Integer)
				throw new BadLayout("an integer is missing");
			long v = t.Value<long>();
			if (v < min || v > max)
				throw new BadLayout($"integer {v} out of range");
			return (int)v;
		}

		private static JArray Arr(JToken t, int min, int max)
		{
			if (t is not JArray a || a.Count < min || a.Count > max)
				throw new BadLayout($"an array has the wrong length (wanted {min}..{max})");
			return a;
		}

		private static float[] Floats(JToken t, int n)
		{
			JArray a = Arr(t, n, n);
			var v = new float[n];
			for (int i = 0; i < n; i++)
				v[i] = Num(a[i], -100000f, 100000f);
			return v;
		}

		private static int[] Ints(JToken t, int n, int min, int max)
		{
			JArray a = Arr(t, n, n);
			var v = new int[n];
			for (int i = 0; i < n; i++)
				v[i] = Int(a[i], min, max);
			return v;
		}

		private static HudQuad Quad(JToken t)
		{
			float[] q = Floats(t, 8);
			if (!(q[0] < q[2]) || !(q[1] < q[3]))
				throw new BadLayout("a quad is empty");
			return new HudQuad(q[0], q[1], q[2], q[3], q[4], q[5], q[6], q[7]);
		}
	}
}
