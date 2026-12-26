// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// The magnifier bubble's shape, read at run time from the USER'S OWN IfAll.usd / IfAll.dat (public symbol "lupe", the
	/// DynamicModelDesc ifMagnify_802FC870 loads): nothing of it is in the mod. The joint tree is walked depth first as
	/// lb_80011E24 numbers it: joint 1 is the arrow (ifMagnify_802FC3C0 rotates it, and colours its material with the port's
	/// colour), joint 2 holds the ring (first DObj, port colour) and the picture disc (second DObj, whose texture is replaced by
	/// the magnified fighter: its image size is the picture's size). Triangles are kept in each joint's own frame with the
	/// joint's scale / rotation / translation, so the painter can apply the run-time rotation and translation the game sets.
	/// A small HSD archive reader (header, root symbols, Joint -> DObj -> MObj / PObj, GX vertex descriptors and display
	/// lists); every offset is bounds-checked, a broken file only turns the magnifier off. Pure: no Terraria, no FNA.
	/// </summary>
	public sealed class MagnifierModel
	{
		public const string SymbolName = "lupe";
		public const string FileName = "IfAll.usd", AltFileName = "IfAll.dat";

		/// <summary>One vertex of a part: position in its joint's frame (Melee HUD units, y up) and texture coordinates.</summary>
		public struct Vertex
		{
			public float X, Y, Z, U, V;
		}

		/// <summary>A joint's local transform (HSD_Joint rotation, scale, translation).</summary>
		public struct Srt
		{
			public float Rx, Ry, Rz, Sx = 1f, Sy = 1f, Sz = 1f, Tx, Ty, Tz;
			public Srt() { }
		}

		/// <summary>Triangle lists (three vertices per triangle).</summary>
		public Vertex[] Arrow, Ring, Disc;
		public Srt Root, ArrowJoint, PictureJoint;
		/// <summary>The picture's texture size in the file (the render target the fighter is drawn into).</summary>
		public int PictureWidth, PictureHeight;
		/// <summary>Material diffuse colours as in the file (the game overwrites the arrow's and the ring's with the port colour).</summary>
		public MagnifierColor ArrowDiffuse, RingDiffuse, DiscDiffuse;
		public string Source;

		public string Summary => $"{Source}: arrow {Arrow.Length / 3} tri, ring {Ring.Length / 3} tri, picture {Disc.Length / 3} tri, " +
		                         $"picture texture {PictureWidth}x{PictureHeight}, ring outer radius {OuterRadius():F3} units";

		/// <summary>The largest distance of a ring vertex from its joint's origin (diagnostics).</summary>
		public float OuterRadius()
		{
			float r = 0f;
			foreach (Vertex v in Ring)
				r = Math.Max(r, MathF.Sqrt(v.X * v.X + v.Y * v.Y));
			return r;
		}

		/// <summary>The ring's radius as MagnifierPainter draws it, HUD units: the picture joint, then the root.</summary>
		public float DrawnRadius()
		{
			float r = 0f;
			foreach (Vertex v in Ring)
			{
				Apply(PictureJoint, v.X, v.Y, v.Z, null, null, out float jx, out float jy, out float jz);
				Apply(Root, jx, jy, jz, null, (0f, 0f, 0f), out float x, out float y, out _);
				r = Math.Max(r, MathF.Sqrt(x * x + y * y));
			}
			return r;
		}

		/// <summary>IfAll.usd, else IfAll.dat, in <paramref name="filesDir"/>; null + why when missing or unreadable.</summary>
		public static MagnifierModel TryLoad(string filesDir, out string why)
		{
			why = null;
			try
			{
				// A file that is missing, unreadable or fails the checks falls back to the other one (agent:hud-fix).
				string refused = null;
				foreach (string n in new[] { FileName, AltFileName })
				{
					string p = Path.Combine(filesDir ?? "", n);
					if (!File.Exists(p))
						continue;
					MagnifierModel m = TryParse(File.ReadAllBytes(p), out why);
					if (m != null)
					{
						m.Source = p;
						if (refused != null)
							m.Source += $" ({refused})";
						why = null;
						return m;
					}
					refused = refused == null ? $"{n} refused: {why}" : $"{refused}; {n} refused: {why}";
				}
				why = refused ?? $"no {FileName} or {AltFileName} in {filesDir}";
				return null;
			}
			catch (Exception e)
			{
				why = e.GetType().Name + ": " + e.Message;
				return null;
			}
		}

		public static MagnifierModel TryParse(byte[] d, out string why)
		{
			why = null;
			try
			{
				return Parse(new Reader(d));
			}
			catch (BadFile e)
			{
				why = e.Message;
				return null;
			}
			catch (Exception e) when (e is IndexOutOfRangeException || e is ArgumentException || e is OverflowException)
			{
				why = "bad archive: " + e.Message;
				return null;
			}
		}

		internal sealed class BadFile : Exception
		{
			public BadFile(string m) : base(m) { }
		}

		/// <summary>Big-endian reads with the archive's pointers (offsets from the data block at 0x20). Also PlayerTagModel's (N10).</summary>
		internal sealed class Reader
		{
			private readonly byte[] _d;
			public readonly uint DataSize;

			public Reader(byte[] d)
			{
				if (d == null || d.Length < 0x20)
					throw new BadFile("file too short");
				_d = d;
				DataSize = U32Abs(4);
				if (0x20L + DataSize > d.Length)
					throw new BadFile("bad archive header");
			}

			public byte[] Bytes => _d;

			private uint U32Abs(long o)
			{
				if (o < 0 || o + 4 > _d.Length) throw new BadFile($"read past the end at 0x{o:X}");
				return (uint)(_d[o] << 24 | _d[o + 1] << 16 | _d[o + 2] << 8 | _d[o + 3]);
			}

			private void Check(uint ptr, int size)
			{
				if (ptr == 0 || (long)ptr + size > DataSize) throw new BadFile($"pointer 0x{ptr:X} (+{size}) outside the data block");
			}

			public uint U32(uint ptr, int off) { Check(ptr, off + 4); return U32Abs(0x20L + ptr + off); }
			public int I32(uint ptr, int off) => (int)U32(ptr, off);
			public ushort U16(uint ptr, int off)
			{
				Check(ptr, off + 2);
				long o = 0x20L + ptr + off;
				return (ushort)(_d[o] << 8 | _d[o + 1]);
			}
			public byte U8(uint ptr, int off) { Check(ptr, off + 1); return _d[0x20L + ptr + off]; }
			public float F32(uint ptr, int off) => BitConverter.Int32BitsToSingle(I32(ptr, off));

			/// <summary>The public symbol's offset in the data block, or throws. <paramref name="prefix"/>: the first symbol that
			/// starts with <paramref name="name"/> (a fighter file's "ftData*").</summary>
			public uint Symbol(string name, bool prefix = false)
			{
				uint nrel = U32Abs(8), npub = U32Abs(12), next = U32Abs(16);
				long pub = 0x20L + DataSize + 4L * nrel;
				long strs = pub + 8L * (npub + (long)next);
				if (strs > _d.Length) throw new BadFile("bad symbol table");
				for (long k = 0; k < npub; k++)
				{
					uint off = U32Abs(pub + 8 * k), so = U32Abs(pub + 8 * k + 4);
					long s = strs + so;
					if (s >= _d.Length) continue;
					long e = s;
					while (e < _d.Length && _d[e] != 0) e++;
					string sym = Encoding.ASCII.GetString(_d, (int)s, (int)(e - s));
					if (prefix ? sym.StartsWith(name, StringComparison.Ordinal) : sym == name)
						return off;
				}
				throw new BadFile($"no public symbol {name}");
			}
		}

		private static MagnifierModel Parse(Reader r)
		{
			// "lupe" -> DynamicModelDesc* -> { HSD_Joint* joint, animjoint, matanim, shapeanim }
			uint sym = r.Symbol(SymbolName);
			uint desc = r.U32(sym, 0);
			uint root = r.U32(desc, 0);
			var joints = new List<uint>();
			Walk(r, root, joints, 0);
			if (joints.Count < 3)
				throw new BadFile($"{SymbolName} has {joints.Count} joints, the magnifier needs 3");
			var m = new MagnifierModel
			{
				Root = ReadSrt(r, joints[0]),
				ArrowJoint = ReadSrt(r, joints[1]),
				PictureJoint = ReadSrt(r, joints[2]),
			};
			List<uint> arrowDobjs = DObjs(r, joints[1]), picDobjs = DObjs(r, joints[2]);
			if (arrowDobjs.Count < 1 || picDobjs.Count < 2)
				throw new BadFile($"{SymbolName}: joint 1 has {arrowDobjs.Count} DObj(s) and joint 2 {picDobjs.Count} (the magnifier needs 1 and 2)");
			m.Arrow = Triangles(r, arrowDobjs[0]);
			m.Ring = Triangles(r, picDobjs[0]);
			m.Disc = Triangles(r, picDobjs[1]);
			m.ArrowDiffuse = Diffuse(r, arrowDobjs[0]);
			m.RingDiffuse = Diffuse(r, picDobjs[0]);
			m.DiscDiffuse = Diffuse(r, picDobjs[1]);
			// the picture's texture: DObj -> MObjDesc +8 TObjDesc -> +0x4C ImageDesc -> width +4, height +6
			uint mobj = r.U32(picDobjs[1], 8);
			uint tobj = r.U32(mobj, 8);
			uint img = r.U32(tobj, 0x4C);
			m.PictureWidth = r.U16(img, 4);
			m.PictureHeight = r.U16(img, 6);
			if (m.PictureWidth < 8 || m.PictureHeight < 8 || m.PictureWidth > 1024 || m.PictureHeight > 1024)
				throw new BadFile($"picture texture {m.PictureWidth}x{m.PictureHeight}");
			if (m.Arrow.Length == 0 || m.Ring.Length == 0 || m.Disc.Length == 0)
				throw new BadFile($"{SymbolName}: a part has no triangles");
			Validate(m);
			return m;
		}

		/// <summary>The largest distance from the bubble's centre any vertex may have, in HUD units. A validation cap, not a measured size.</summary>
		public const float MaxExtent = 16f;

		/// <summary>The ring's outer radius must lie in this range, in HUD units. A validation cap, not a measured size.</summary>
		public const float MinRingRadius = 1f, MaxRingRadius = 10f;

		/// <summary>Texture coordinates beyond this are not a picture. A validation cap.</summary>
		public const float MaxUv = 4f;

		/// <summary>
		/// agent:hud-fix (docs/VERIFY_hud_magnifier.md 2.4: damaged files parsed into NaN / Inf values or coordinates past 100
		/// units): every number of the shape is finite, every vertex lies within <see cref="MaxExtent"/> of the bubble's centre
		/// after its joint's and the root's scale and rotation (what MagnifierPainter draws), no joint scales or moves by more than
		/// that, the texture coordinates are within
		/// <see cref="MaxUv"/> and the ring's outer radius within <see cref="MinRingRadius"/>..<see cref="MaxRingRadius"/>.
		/// Throws BadFile with the first problem (TryLoad then falls back to the other file, or turns the magnifier off).
		/// </summary>
		private static void Validate(MagnifierModel m)
		{
			CheckSrt("the root joint", m.Root);
			CheckSrt("the arrow joint", m.ArrowJoint);
			CheckSrt("the picture joint", m.PictureJoint);
			CheckPart("the arrow", m.Arrow, m.ArrowJoint, m.Root, out _);
			CheckPart("the ring", m.Ring, m.PictureJoint, m.Root, out float ring);
			CheckPart("the picture", m.Disc, m.PictureJoint, m.Root, out _);
			if (!(ring >= MinRingRadius && ring <= MaxRingRadius))
				throw new BadFile($"{SymbolName}: ring outer radius {ring} units (outside {MinRingRadius}..{MaxRingRadius})");
		}

		private static void CheckSrt(string what, in Srt s)
		{
			foreach (float f in new[] { s.Rx, s.Ry, s.Rz, s.Sx, s.Sy, s.Sz, s.Tx, s.Ty, s.Tz })
				if (!float.IsFinite(f))
					throw new BadFile($"{SymbolName}: {what} has a value that is not finite");
			// the arrow's z rotation is replaced at run time: a translation or scale this large could carry it past the extent
			foreach (float f in new[] { s.Sx, s.Sy, s.Sz, s.Tx, s.Ty, s.Tz })
				if (Math.Abs(f) > MaxExtent)
					throw new BadFile($"{SymbolName}: {what} has a scale or translation of {f} (more than {MaxExtent})");
		}

		private static void CheckPart(string what, Vertex[] tris, in Srt joint, in Srt root, out float radiusXy)
		{
			radiusXy = 0f;
			foreach (Vertex v in tris)
			{
				if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z) || !float.IsFinite(v.U) || !float.IsFinite(v.V))
					throw new BadFile($"{SymbolName}: {what} has a vertex that is not finite");
				if (Math.Abs(v.U) > MaxUv || Math.Abs(v.V) > MaxUv)
					throw new BadFile($"{SymbolName}: {what} has texture coordinates ({v.U}, {v.V}) past {MaxUv}");
				Apply(joint, v.X, v.Y, v.Z, null, null, out float jx, out float jy, out float jz);
				Apply(root, jx, jy, jz, null, (0f, 0f, 0f), out float hx, out float hy, out float hz);
				float r = MathF.Sqrt(hx * hx + hy * hy + hz * hz);
				if (!(r <= MaxExtent))
					throw new BadFile($"{SymbolName}: {what} reaches {r} units from the bubble's centre (more than {MaxExtent})");
				radiusXy = Math.Max(radiusXy, MathF.Sqrt(hx * hx + hy * hy));
			}
		}

		/// <summary>Depth first, child before next: lb_80011E24's numbering (0 = the root).</summary>
		private static void Walk(Reader r, uint j, List<uint> outList, int depth)
		{
			int guard = 0;
			while (j != 0 && guard++ < 256 && outList.Count < 256)
			{
				if (depth > 32) throw new BadFile("joint tree too deep");
				outList.Add(j);
				uint child = r.U32(j, 8);
				if (child != 0)
					Walk(r, child, outList, depth + 1);
				j = r.U32(j, 0xC);
			}
		}

		internal static Srt ReadSrt(Reader r, uint j) => new()
		{
			Rx = r.F32(j, 0x14), Ry = r.F32(j, 0x18), Rz = r.F32(j, 0x1C),
			Sx = r.F32(j, 0x20), Sy = r.F32(j, 0x24), Sz = r.F32(j, 0x28),
			Tx = r.F32(j, 0x2C), Ty = r.F32(j, 0x30), Tz = r.F32(j, 0x34),
		};

		private const uint JobjParticleOrSpline = 0x4000 | 0x20;   // JOBJ_SPLINE / JOBJ_PTCL: +0x10 is not a DObj

		private static List<uint> DObjs(Reader r, uint j)
		{
			var l = new List<uint>();
			if ((r.U32(j, 4) & JobjParticleOrSpline) != 0)
				return l;
			uint d = r.U32(j, 0x10);
			int guard = 0;
			while (d != 0 && guard++ < 64)
			{
				l.Add(d);
				d = r.U32(d, 4);
			}
			return l;
		}

		private static MagnifierColor Diffuse(Reader r, uint dobj)
		{
			uint mobj = r.U32(dobj, 8);
			uint mat = mobj == 0 ? 0 : r.U32(mobj, 0xC);
			if (mat == 0) return new MagnifierColor(255, 255, 255, 255);
			return new MagnifierColor(r.U8(mat, 4), r.U8(mat, 5), r.U8(mat, 6), r.U8(mat, 7));
		}

		// GX vertex attributes, types and primitives
		private const uint VaPnMtxIdx = 0, VaPos = 9, VaTex0 = 13, VaNull = 0xFF;
		private const uint AttrNone = 0, AttrDirect = 1, AttrIndex8 = 2, AttrIndex16 = 3;

		private struct Desc
		{
			public uint Attr, Type, Cnt, Comp, Frac, Stride, Data;
		}

		/// <summary>Every primitive of every PObj of the DObj, as a triangle list.</summary>
		internal static Vertex[] Triangles(Reader r, uint dobj)
		{
			var tris = new List<Vertex>();
			uint p = r.U32(dobj, 0xC);
			int guard = 0;
			while (p != 0 && guard++ < 64)
			{
				var descs = new List<Desc>();
				uint vd = r.U32(p, 8);
				for (int k = 0; k < 32 && vd != 0; k++, vd += 0x18)
				{
					var dsc = new Desc
					{
						Attr = r.U32(vd, 0), Type = r.U32(vd, 4), Cnt = r.U32(vd, 8), Comp = r.U32(vd, 0xC), Frac = r.U8(vd, 0x10),
						Stride = r.U16(vd, 0x12), Data = r.U32(vd, 0x14),
					};
					if (dsc.Attr == VaNull) break;
					descs.Add(dsc);
				}
				int blocks = r.U16(p, 0xE);
				uint dl = r.U32(p, 0x10);
				ReadDisplayList(r, dl, blocks * 32, descs, tris);
				p = r.U32(p, 4);
			}
			return tris.ToArray();
		}

		private static void ReadDisplayList(Reader r, uint dl, int length, List<Desc> descs, List<Vertex> tris)
		{
			int o = 0;
			var prim = new List<Vertex>();
			while (o + 3 <= length)
			{
				byte op = r.U8(dl, o);
				if (op == 0)
					break;
				int kind = op & 0xF8;
				int count = r.U16(dl, o + 1);
				o += 3;
				prim.Clear();
				for (int i = 0; i < count; i++)
				{
					var v = new Vertex();
					foreach (Desc a in descs)
					{
						uint index;
						if (a.Type == AttrDirect)
						{
							if (a.Attr != VaPnMtxIdx) throw new BadFile($"direct vertex attribute {a.Attr} is not supported");
							o += 1;
							continue;
						}
						if (a.Type == AttrIndex8) { index = r.U8(dl, o); o += 1; }
						else if (a.Type == AttrIndex16) { index = r.U16(dl, o); o += 2; }
						else if (a.Type == AttrNone) continue;
						else throw new BadFile($"vertex attribute type {a.Type}");
						if (a.Attr == VaPos)
						{
							int n = a.Cnt == 0 ? 2 : 3;
							v.X = Comp(r, a, index, 0);
							v.Y = Comp(r, a, index, 1);
							v.Z = n == 3 ? Comp(r, a, index, 2) : 0f;
						}
						else if (a.Attr == VaTex0)
						{
							v.U = Comp(r, a, index, 0);
							v.V = a.Cnt == 0 ? 0f : Comp(r, a, index, 1);
						}
					}
					prim.Add(v);
				}
				switch (kind)
				{
					case 0x90:   // GX_TRIANGLES
						for (int i = 0; i + 2 < prim.Count; i += 3) { tris.Add(prim[i]); tris.Add(prim[i + 1]); tris.Add(prim[i + 2]); }
						break;
					case 0x98:   // GX_TRIANGLESTRIP
						for (int i = 0; i + 2 < prim.Count; i++)
						{
							if ((i & 1) == 0) { tris.Add(prim[i]); tris.Add(prim[i + 1]); tris.Add(prim[i + 2]); }
							else { tris.Add(prim[i + 1]); tris.Add(prim[i]); tris.Add(prim[i + 2]); }
						}
						break;
					case 0xA0:   // GX_TRIANGLEFAN
						for (int i = 1; i + 1 < prim.Count; i++) { tris.Add(prim[0]); tris.Add(prim[i]); tris.Add(prim[i + 1]); }
						break;
					case 0x80:   // GX_QUADS
						for (int i = 0; i + 3 < prim.Count; i += 4)
						{
							tris.Add(prim[i]); tris.Add(prim[i + 1]); tris.Add(prim[i + 2]);
							tris.Add(prim[i]); tris.Add(prim[i + 2]); tris.Add(prim[i + 3]);
						}
						break;
					default:     // lines and points draw nothing in the bubble
						break;
				}
			}
		}

		/// <summary>Component k of vertex <paramref name="index"/> of an indexed array (GX comp types U8, S8, U16, S16, F32; frac).</summary>
		private static float Comp(Reader r, in Desc a, uint index, int k)
		{
			int size = a.Comp switch { 0 or 1 => 1, 2 or 3 => 2, 4 => 4, _ => throw new BadFile($"component type {a.Comp}") };
			if (a.Stride == 0 || a.Data == 0) throw new BadFile("vertex array without data");
			uint at = a.Data + index * a.Stride + (uint)(k * size);
			float scale = a.Comp == 4 ? 1f : 1f / (1 << (int)Math.Min(a.Frac, 30));
			return a.Comp switch
			{
				0 => r.U8(at, 0) * scale,
				1 => (sbyte)r.U8(at, 0) * scale,
				2 => r.U16(at, 0) * scale,
				3 => (short)r.U16(at, 0) * scale,
				_ => r.F32(at, 0),
			};
		}

		/// <summary>
		/// A joint's local matrix as HSD builds it (scale, then rotation X, Y, Z, then translation), applied to (x, y, z);
		/// <paramref name="rz"/> replaces the joint's own z rotation when given (HSD_JObjSetRotationZ), <paramref name="t"/> its
		/// translation (HSD_JObjSetTranslate).
		/// </summary>
		public static void Apply(in Srt s, float x, float y, float z, float? rz, (float X, float Y, float Z)? t, out float ox, out float oy, out float oz)
		{
			x *= s.Sx; y *= s.Sy; z *= s.Sz;
			float c = MathF.Cos(s.Rx), sn = MathF.Sin(s.Rx);
			float y1 = y * c - z * sn, z1 = y * sn + z * c;
			y = y1; z = z1;
			c = MathF.Cos(s.Ry); sn = MathF.Sin(s.Ry);
			float x1 = x * c + z * sn;
			z1 = -x * sn + z * c;
			x = x1; z = z1;
			float a = rz ?? s.Rz;
			c = MathF.Cos(a); sn = MathF.Sin(a);
			x1 = x * c - y * sn;
			y1 = x * sn + y * c;
			x = x1; y = y1;
			if (t.HasValue) { ox = x + t.Value.X; oy = y + t.Value.Y; oz = z + t.Value.Z; }
			else { ox = x + s.Tx; oy = y + s.Ty; oz = z + s.Tz; }
		}
	}
}
