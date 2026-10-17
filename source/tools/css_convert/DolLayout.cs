// SPDX-License-Identifier: GPL-3.0-or-later
// DolLayout: reads layout tables out of the player's main.dol by walking public HSD struct sizes
// from a string or from joint-index bytes the converter already uses. No address and no measured
// float is written here. A walk that fails its range checks returns false and the caller omits the JSON.
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Linq;

namespace CssConvert
{
	static class DolLayout
	{
		public const int CamPerspectiveBytes = 0x38;
		public const int WObjBytes = 0x14;
		public const int FrustumBytes = 0x40;

		public static byte[] TryLoad(string discDir, string explicitPath, Action<string> log)
		{
			string path = explicitPath;
			if (string.IsNullOrWhiteSpace(path))
				path = Environment.GetEnvironmentVariable("TERRASMASH_DOL");
			if (string.IsNullOrWhiteSpace(path) && !string.IsNullOrWhiteSpace(discDir))
			{
				string[] guess =
				{
					Path.Combine(discDir, "main.dol"),
					Path.Combine(discDir, "sys", "main.dol"),
					Path.Combine(discDir, "..", "sys", "main.dol"),
				};
				foreach (string g in guess)
				{
					if (File.Exists(g)) { path = g; break; }
				}
			}
			if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
			{
				log?.Invoke("no main.dol (pass --dol, or set TERRASMASH_DOL, or place it next to the files): tables that live only in the DOL are omitted");
				return null;
			}
			byte[] dol = File.ReadAllBytes(path);
			log?.Invoke("dol " + path + " (" + dol.Length + " bytes)");
			return dol;
		}

		public sealed class Results
		{
			public float Fov, Aspect, Near, Far, EyeZ;
			public int[][] Score;
			public float[] Scale;
			public float[][] Cam;
			public float[][] SlotX, SlotY;
		}

		public sealed class NameTag
		{
			public float[] Frames;
			public float ScreenW, ScreenH;
		}

		public struct Door
		{
			public float ToggleL, ToggleR, TeamL, TeamR;
			public int TeamJoint, CpuJoint, NameJoint;
		}

		public struct Icon
		{
			public float L, R, U, D;
			public int Sfx, Joint, State;
		}

		/// <summary>
		/// gmresultplayer.c sits just after its error string. The perspective camera (cobj.h, 0x38 bytes)
		/// is immediately before that string, and two WObjDesc (wobj.h, 0x14) sit immediately before the camera.
		/// ResultsCharacterData ends at the eye WObj. The score table and the scale entries sit immediately before it.
		/// </summary>
		public static bool TryResults(byte[] dol, out Results r)
		{
			r = null;
			if (dol == null)
				return false;
			byte[] err = Encoding.ASCII.GetBytes("Error : model gobj dont't find at gmResultSetViewPos\n");
			byte[] name = Encoding.ASCII.GetBytes("gmresultplayer.c");
			int at = IndexOf(dol, err, 0);
			if (at < 0)
				return false;
			int nameAt = IndexOf(dol, name, at);
			if (nameAt < 0 || nameAt - at > 128)
				return false;
			int cam = at - CamPerspectiveBytes;
			if (cam < WObjBytes * 2)
				return false;
			float fov = F32(dol, cam + 0x30);
			float aspect = F32(dol, cam + 0x34);
			float near = F32(dol, cam + 0x28);
			float far = F32(dol, cam + 0x2C);
			int eye = cam - WObjBytes * 2;
			float eyeZ = F32(dol, eye + 12);
			if (!(fov > 5f && fov < 60f) || !(aspect > 1f && aspect < 2f) || !(near > 0f) || !(far > near) || !(eyeZ > 10f && eyeZ < 200f))
				return false;
			int charBytes = 32 * 4 + 32 * 3 * 4 * 4 + 27 * 0x10 + 0x60;
			int charAt = eye - charBytes;
			int scoreAt = charAt - 0x20;
			int x22 = scoreAt - 0x20;
			int entry = 12 * 4;
			int scaleAt = x22 - 32 * entry;
			if (scaleAt < 0)
				return false;
			var scale = new float[26];
			int finiteScales = 0;
			for (int k = 0; k < 26; k++)
			{
				scale[k] = F32(dol, charAt + k * 4);
				if (scale[k] > 0.2f && scale[k] < 2f)
					finiteScales++;
			}
			if (finiteScales < 20)
				return false;
			var camRows = new float[26][];
			var slotX = new float[26][];
			var slotY = new float[26][];
			for (int k = 0; k < 26; k++)
			{
				camRows[k] = new float[12];
				for (int i = 0; i < 12; i++)
					camRows[k][i] = F32(dol, scaleAt + k * entry + i * 4);
				slotX[k] = new float[4];
				slotY[k] = new float[4];
				for (int c = 0; c < 4; c++)
				{
					slotX[k][c] = F32(dol, charAt + 32 * 4 + ((k * 3 + 0) * 4 + c) * 4);
					slotY[k][c] = F32(dol, charAt + 32 * 4 + ((k * 3 + 1) * 4 + c) * 4);
					if (!float.IsFinite(slotX[k][c]) || !float.IsFinite(slotY[k][c]) || !float.IsFinite(camRows[k][c]))
						return false;
				}
			}
			var score = new int[4][];
			for (int row = 0; row < 4; row++)
			{
				score[row] = new int[4];
				for (int c = 0; c < 4; c++)
				{
					int s = I16(dol, scoreAt + (row * 4 + c) * 2);
					if (s < -200 || s > 200)
						return false;
					score[row][c] = s;
				}
			}
			r = new Results
			{
				Fov = fov, Aspect = aspect, Near = near, Far = far, EyeZ = eyeZ,
				Score = score, Scale = scale, Cam = camRows, SlotX = slotX, SlotY = slotY,
			};
			return true;
		}

		/// <summary>
		/// The nametag ortho camera has projection type 3, a viewport, and frustum edges equal to that viewport
		/// (right = width, bottom = -height). The magnifier's ortho camera has zero edges, so it does not match.
		/// Twenty-five frame floats sit before four heart floats and the two WObjDesc.
		/// </summary>
		public static bool TryNameTag(byte[] dol, out NameTag tag)
		{
			tag = null;
			if (dol == null)
				return false;
			for (int i = 0; i + FrustumBytes <= dol.Length; i += 4)
			{
				if (U16(dol, i + 6) != 3)
					continue;
				int vx0 = I16(dol, i + 8), vx1 = I16(dol, i + 10), vy0 = I16(dol, i + 12), vy1 = I16(dol, i + 14);
				if (vx0 != 0 || vy0 != 0 || vx1 < 100 || vy1 < 100)
					continue;
				float near = F32(dol, i + 0x28), far = F32(dol, i + 0x2C);
				float top = F32(dol, i + 0x30), bottom = F32(dol, i + 0x34), left = F32(dol, i + 0x38), right = F32(dol, i + 0x3C);
				if (!(near > 0f && near < 10f) || !(far > 1000f) || top != 0f || left != 0f)
					continue;
				if (right != vx1 || bottom != -vy1)
					continue;
				int framesAt = i - WObjBytes * 2 - 16 - 25 * 4;
				if (framesAt < 0)
					continue;
				var frames = new float[25];
				int whole = 0;
				bool ok = true;
				for (int k = 0; k < 25; k++)
				{
					float f = F32(dol, framesAt + k * 4);
					if (!float.IsFinite(f) || f < 0f || f > 40f)
					{
						ok = false;
						break;
					}
					if (Math.Abs(f - (float)Math.Round(f)) < 1e-3f)
						whole++;
					frames[k] = f;
				}
				if (!ok || whole < 20)
					continue;
				tag = new NameTag { Frames = frames, ScreenW = vx1, ScreenH = vy1 };
				return true;
			}
			return false;
		}

		/// <summary>Four CSSDoor records (0x24). emblem[i] is byte 0 and bg[i] is byte 4. The four floats start at 0x14.</summary>
		public static bool TryDoors(byte[] dol, int[] emblem, int[] bg, out Door[] doors)
		{
			doors = null;
			if (dol == null || emblem == null || bg == null || emblem.Length < 4 || bg.Length < 4)
				return false;
			int stride = 0x24;
			for (int i = 0; i + stride * 4 <= dol.Length; i++)
			{
				bool match = true;
				for (int d = 0; d < 4; d++)
				{
					int at = i + d * stride;
					if (dol[at] != (byte)emblem[d] || dol[at + 4] != (byte)bg[d])
					{
						match = false;
						break;
					}
				}
				if (!match)
					continue;
				var rows = new Door[4];
				bool finite = true;
				for (int d = 0; d < 4; d++)
				{
					int at = i + d * stride + 0x14;
					float a = F32(dol, at), b = F32(dol, at + 4), c = F32(dol, at + 8), e = F32(dol, at + 12);
					if (!InBox(a) || !InBox(b) || !InBox(c) || !InBox(e))
					{
						finite = false;
						break;
					}
					int doorAt = i + d * stride;
					rows[d] = new Door
					{
						ToggleL = a, ToggleR = b, TeamL = c, TeamR = e,
						TeamJoint = dol[doorAt + 0x02],
						CpuJoint = dol[doorAt + 0x07],
                        NameJoint = dol[doorAt + 0x06],
					};
				}
				if (!finite)
					continue;
				doors = rows;
				return true;
			}
			return false;
		}

		/// <summary>Twenty-five CSSIcon records (0x1C). Byte 0 is the HUD index. Bounds start at 0x0C, sfx at 0x08, joint at 0x04.</summary>
		public static bool TryIcons(byte[] dol, int[] hud, out Icon[] icons)
		{
			icons = null;
			if (dol == null || hud == null || hud.Length < 25)
				return false;
			int stride = 0x1C;
			for (int i = 0; i + stride * 25 <= dol.Length; i++)
			{
				bool match = true;
				for (int k = 0; k < 25; k++)
				{
					if (dol[i + k * stride] != (byte)hud[k])
					{
						match = false;
						break;
					}
				}
				if (!match)
					continue;
				var rows = new Icon[25];
				bool ok = true;
				for (int k = 0; k < 25; k++)
				{
					int at = i + k * stride;
					float l = F32(dol, at + 0x0C), r = F32(dol, at + 0x10), u = F32(dol, at + 0x14), d = F32(dol, at + 0x18);
					if (!InBox(l) || !InBox(r) || !InBox(u) || !InBox(d))
					{
						ok = false;
						break;
					}
					rows[k] = new Icon
					{
						L = l, R = r, U = u, D = d,
						Sfx = I32(dol, at + 0x08),
						Joint = dol[at + 0x04],
						State = dol[at + 0x02],
					};
				}
				if (!ok)
					continue;
				icons = rows;
				return true;
			}
			return false;
		}

		public static string ResultsJson(Results r)
		{
			var sb = new StringBuilder();
			sb.Append("{\n  \"source\": \"main.dol\",\n");
			sb.Append("  \"fov\": ").Append(F(r.Fov)).Append(",\n");
			sb.Append("  \"aspect\": ").Append(F(r.Aspect)).Append(",\n");
			sb.Append("  \"near\": ").Append(F(r.Near)).Append(",\n");
			sb.Append("  \"far\": ").Append(F(r.Far)).Append(",\n");
			sb.Append("  \"eye_z\": ").Append(F(r.EyeZ)).Append(",\n");
			sb.Append("  \"score\": [\n");
			for (int row = 0; row < 4; row++)
			{
				sb.Append("    [");
				for (int c = 0; c < 4; c++)
				{
					if (c > 0) sb.Append(", ");
					sb.Append(r.Score[row][c].ToString(CultureInfo.InvariantCulture));
				}
				sb.Append(row < 3 ? "],\n" : "]\n");
			}
			sb.Append("  ]\n}\n");
			return sb.ToString();
		}

		public static string NameTagJson(NameTag tag)
		{
			var sb = new StringBuilder();
			sb.Append("{\n  \"source\": \"main.dol\",\n  \"frames\": [");
			for (int i = 0; i < tag.Frames.Length; i++)
			{
				if (i > 0) sb.Append(", ");
				sb.Append(F(tag.Frames[i]));
			}
			sb.Append("],\n  \"screen_w\": ").Append(F(tag.ScreenW));
			sb.Append(",\n  \"screen_h\": ").Append(F(tag.ScreenH)).Append("\n}\n");
			return sb.ToString();
		}

		public static string MagnifierJson(NameTag tag)
		{
			float cx = tag.ScreenW * 0.5f, cy = tag.ScreenH * 0.5f;
			return "{\n  \"source\": \"main.dol\",\n  \"screen_center_x\": " + F(cx) + ",\n  \"screen_center_y\": " + F(cy) + "\n}\n";
		}


        // NTSC 1.02 DOL layout: these are file-format locations, never backup values.
        // Resolve virtual addresses through the DOL section directory. Reject a different
        // code layout before using its small-data records; modified values at those records survive.
        public static int Offset(byte[] d, uint address, int bytes = 4)
        {
            if (d == null || d.Length < 0x100) throw new InvalidDataException("Missing main.dol");
            for (int i = 0; i < 18; i++)
            {
                uint start = unchecked((uint)I32(d, 0x48 + i * 4));
                uint size = unchecked((uint)I32(d, 0x90 + i * 4));
                long pos = unchecked((uint)I32(d, i * 4)) + (long)address - start;
                if (address >= start && (long)address + bytes <= (long)start + size && pos >= 0 && pos + bytes <= d.Length)
                    return (int)pos;
            }
            throw new InvalidDataException("DOL location is outside its sections");
        }

        public static bool Supported(byte[] d)
        {
            try
            {
                // lfs instructions in the edge and cursor routines, checked as instructions
                // rather than comparing disc measurements or a disc hash.
                return unchecked((uint)I32(d, Offset(d, 0x802FB758))) == 0xC002E148
                    && unchecked((uint)I32(d, Offset(d, 0x802FB8C0 + 0x1AC))) == 0xC022E168
                    && IndexOf(d, Encoding.ASCII.GetBytes("gmresultplayer.c"), 0) >= 0;
            }
            catch (Exception) { return false; }
        }

        public static float ReadFloat(byte[] d, uint address)
        {
            float f = F32(d, Offset(d, address));
            if (!float.IsFinite(f)) throw new InvalidDataException("Non-finite DOL measurement");
            return f;
        }

        public static float ReadDouble(byte[] d, uint address)
        {
            int o = Offset(d, address, 8);
            long bits = ((long)unchecked((uint)I32(d, o)) << 32) | unchecked((uint)I32(d, o + 4));
            float f = (float)BitConverter.Int64BitsToDouble(bits);
            if (!float.IsFinite(f)) throw new InvalidDataException("Non-finite DOL measurement");
            return f;
        }

        public static void CssControls(byte[] d, System.Collections.Generic.SortedDictionary<string, object> geo)
        {
            if (!Supported(d)) throw new InvalidDataException("UI DOL layout requires NTSC 1.02 main.dol");
            var fields = new (string Key, uint Address)[] {
                ("cursor.min_x", 0x804DC4A0), ("cursor.max_x", 0x804DC49C),
                ("cursor.min_y", 0x804DC498), ("cursor.max_y", 0x804DC494),
                ("cursor.speed", 0x804DC480), ("cursor.deadzone_sq", 0x804DC3E0),
                ("cursor.start_y", 0x804DC47C), ("cursor.start_step", 0x804DC478),
                ("cursor.stick_radius", 0x804DC438), ("token.held_dx", 0x804DC520),
                ("token.held_dy", 0x804DC524), ("token.placed_dx", 0x804DC464),
                ("token.placed_dy", 0x804DC468), ("token.return_y", 0x804DC4A4),
                ("top.back_x", 0x804DC4C8), ("top.back_y", 0x804DC4CC),
                ("top.mode_x", 0x804DC4D4), ("top.mode_y", 0x804DC4CC),
                ("cpu_grab_radius_sq", 0x804DC504),
                ("top.rules_x0", 0x804DC4D0), ("top.rules_x1", 0x804DC478), ("top.rules_y", 0x804DC4CC),
            };
            foreach (var f in fields) geo[f.Key] = ReadFloat(d, f.Address);
            geo["cursor.start_base"] = -ReadFloat(d, 0x804DC454);
            geo["back_hold_frames"] = (int)ReadFloat(d, 0x804DC440);
            // Hit regions use double literals (rounded single values widened by the game).
            geo["kind_top"] = ReadDouble(d, 0x804DC4D8);
            geo["kind_bottom"] = ReadDouble(d, 0x804DC4E0);
            geo["team_top"] = ReadDouble(d, 0x804DC4F0);
            geo["team_bottom"] = ReadDouble(d, 0x804DC4F8);
        }

        public static string HudMathJson(byte[] d, bool tag)
        {
            if (!Supported(d)) throw new InvalidDataException("HUD DOL layout requires NTSC 1.02 main.dol");
            var values = new System.Collections.Generic.SortedDictionary<string, object>();
            if (tag)
            {
                if (!TryNameTag(d, out NameTag t)) throw new InvalidDataException("Nametag camera/table not found");
                values["frames"] = t.Frames;
                values["screen_w"] = t.ScreenW; values["screen_h"] = t.ScreenH;
                values["cpu_frame"] = ReadFloat(d, 0x804DDB68);
                values["anchor_drop"] = ReadFloat(d, 0x804DDB74);
                values["model_scale"] = ReadFloat(d, 0x804DDB7C);
            }
            else
            {
                values["edge_x"] = ReadFloat(d, 0x804DDB3C); values["edge_y"] = ReadFloat(d, 0x804DDB28);
                values["edge_slope"] = ReadFloat(d, 0x804DDB30);
                values["screen_center_x"] = ReadFloat(d, 0x804DDB40); values["screen_center_y"] = ReadFloat(d, 0x804DDB44);
                values["hud_per_pixel_x"] = ReadFloat(d, 0x804DDB48); values["hud_per_pixel_y"] = ReadFloat(d, 0x804DDB4C);
                values["ortho_per_texel"] = ReadFloat(d, 0x804DDB4C);
                values["camera_box_divisor"] = 1f / ReadFloat(d, 0x804DDB58);
                // Default camera range and corner index table are read too.
                values["corner_ids"] = System.Linq.Enumerable.Range(0, 64).Select(i => (int)d[Offset(d, 0x803F984C, 64) + i]).ToArray();
            }
            return System.Text.Json.JsonSerializer.Serialize(values, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        }

        public static string CompleteResultsJson(byte[] d, Results r)
        {
            if (!Supported(d)) throw new InvalidDataException("Results DOL layout requires NTSC 1.02 main.dol");
            var values = System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, object>>(ResultsJson(r));
            var fields = new (string Key, uint Address)[] {
                ("winner_factor", 0x804DA404), ("height_factor", 0x804DA3DC), ("height_offset", 0x804DA3C4),
                ("winner_step", 0x804DA3E4), ("winner_distance", 0x804DA3E0), ("bump", 0x804DA3E8),
                ("marth_bump", 0x804DA3EC), ("panel_winner", 0x804DA3F8), ("panel_negative", 0x804DA3C0),
                ("panel_positive", 0x804DA3FC), ("target_z", 0x804DA3C0),
            };
            foreach (var f in fields) values[f.Key] = ReadFloat(d, f.Address);
            values["screen_center_x"] = ReadFloat(d, 0x804DDB40);
            values["screen_center_y"] = ReadFloat(d, 0x804DDB44);
            values["loser_size"] = System.Linq.Enumerable.Range(0, 4).Select(i => ReadFloat(d, 0x803B7BF4 + (uint)i * 4)).ToArray();
            // Static Scissor adjacent to the results scene's callback table.
            int sc = Offset(d, 0x804DA3F0, 8);
            values["scissor"] = System.Linq.Enumerable.Range(0, 4).Select(i => U16(d, sc + i * 2)).ToArray();
            values["scale"] = r.Scale; values["camera_rows"] = r.Cam; values["slot_x"] = r.SlotX; values["slot_y"] = r.SlotY;
            return System.Text.Json.JsonSerializer.Serialize(values, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        }

		static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);

		static bool InBox(float v) => float.IsFinite(v) && v > -100f && v < 100f;

		static int IndexOf(byte[] hay, byte[] needle, int from)
		{
			if (needle.Length == 0 || hay == null)
				return -1;
			for (int i = Math.Max(0, from); i + needle.Length <= hay.Length; i++)
			{
				bool ok = true;
				for (int k = 0; k < needle.Length; k++)
				{
					if (hay[i + k] != needle[k]) { ok = false; break; }
				}
				if (ok)
					return i;
			}
			return -1;
		}

		static int U16(byte[] d, int o) => (d[o] << 8) | d[o + 1];
		static int I16(byte[] d, int o) => (short)U16(d, o);
		static int I32(byte[] d, int o) => (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3];
		static float F32(byte[] d, int o) => BitConverter.Int32BitsToSingle(I32(d, o));
	}
}
