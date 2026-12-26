// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using System.Threading.Tasks;
using MeleeTerraria.Common.UI.Css;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>Position, colour, two raw texcoords: the vertex of an effect model (MeleeEffects.fx technique Model).</summary>
	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	public struct FxModelVertex : IVertexType
	{
		public Vector3 Position;
		public Color Color;
		public Vector2 Uv0, Uv1;

		public static readonly VertexDeclaration Declaration = new(
			new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
			new VertexElement(12, VertexElementFormat.Color, VertexElementUsage.Color, 0),
			new VertexElement(16, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
			new VertexElement(24, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1));

		VertexDeclaration IVertexType.VertexDeclaration => Declaration;
	}

	/// <summary>One corner of a particle quad (MeleeEffects.fx technique Particle): colour = lerp(B, A, tex) x M.</summary>
	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	public struct FxParticleVertex : IVertexType
	{
		public Vector3 Position;
		public Color A, B;
		public Vector2 Uv;
		public Vector4 M;
		public Vector4 Cmp;   // alpha compare: ref0, ref1, comp0 + 8 * comp1, op (0..255 units)

		public static readonly VertexDeclaration Declaration = new(
			new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
			new VertexElement(12, VertexElementFormat.Color, VertexElementUsage.Color, 0),
			new VertexElement(16, VertexElementFormat.Color, VertexElementUsage.Color, 1),
			new VertexElement(20, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
			new VertexElement(28, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 1),
			new VertexElement(44, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 2));

		VertexDeclaration IVertexType.VertexDeclaration => Declaration;
	}

	/// <summary>One DObj of an effect model (MTBM v1 mesh): bind-space geometry and a skinning buffer.</summary>
	public sealed class FxMesh
	{
		public int Joint, SkinMode, VertexCount, TriangleCount;
		public int PeType = -1, PeSrc, PeDst;   // the file's HSD_PEDesc blend (agent:renderer-2): used when the DLL gives none
		public float[] Pos;
		public byte[] Joints;
		public float[] Weights;
		public FxModelVertex[] Skinned;
		public short[] Indices16;
		public int[] Indices32;
	}

	/// <summary>
	/// An effect model converted by tools/model_convert --effects (MTBM v1, source 2: Ef??/m&lt;i&gt;.mtbm). The reader keeps
	/// what the effects renderer needs: the inverse bind matrices (the DLL gives the world matrices) and per mesh the
	/// geometry with its RAW texcoords (the TObj UV matrix of each frame is applied by the shader).
	/// Format: tools/model_convert/Program.cs header (the same as the fighter models, read by MtbmModel.cs).
	/// </summary>
	public sealed class FxModel
	{
		public string Path;
		public float[][] Ibm;
		public FxMesh[] Meshes;
		public int JointCount => Ibm.Length;
		/// <summary>HSD JOBJ flags per joint (agent:renderer-2): the billboards (HsdMaterial.Billboard) the display applies.</summary>
		public uint[] JointFlags;
		public bool AnyBillboard, AnyRBillboard;

		public static FxModel Load(string path)
		{
			byte[] b = File.ReadAllBytes(path);
			var r = new BinaryReader(new MemoryStream(b));
			if (r.ReadUInt32() != 0x4D42544D) throw new InvalidDataException("not MTBM: " + path);
			uint ver = r.ReadUInt32(), vsize = r.ReadUInt32();
			if (ver != 1 || vsize != 84) throw new InvalidDataException($"MTBM v{ver} vertex {vsize}: expected v1 / 84");
			int nj = r.ReadInt32(), nm = r.ReadInt32(), nt = r.ReadInt32();
			r.ReadInt32(); r.ReadInt32();                                   // source, reserved
			var m = new FxModel { Path = path, Ibm = new float[nj][], Meshes = new FxMesh[nm], JointFlags = new uint[nj] };
			for (int j = 0; j < nj; j++)
			{
				r.ReadInt32();                                                // parent (the pose gives it)
				uint jf = r.ReadUInt32();                                     // jobj_flags: the billboard field (displayfunc.c)
				m.JointFlags[j] = jf;
				m.AnyBillboard |= (jf & HsdMaterial.JobjBillboardField) != 0;
				m.AnyRBillboard |= (jf & HsdMaterial.JobjBillboardField) == HsdMaterial.JobjRBillboard;
				r.ReadUInt32(); r.ReadUInt32();                               // flags, reserved
				for (int k = 0; k < 12; k++) r.ReadSingle();                  // bind
				var ibm = new float[12];
				for (int k = 0; k < 12; k++) ibm[k] = r.ReadSingle();
				m.Ibm[j] = ibm;
			}
			for (int t = 0; t < nt; t++)
			{
				int len = r.ReadUInt16();
				r.ReadBytes(len); r.ReadUInt16(); r.ReadUInt16();             // name, width, height: the live image comes by hash
			}
			for (int i = 0; i < nm; i++)
			{
				var me = new FxMesh { Joint = r.ReadInt32() };
				r.ReadUInt32();                                               // pobj flags
				me.SkinMode = r.ReadInt32();
				r.ReadInt32(); r.ReadInt32();                                 // right_x, right_j
				for (int k = 0; k < 12; k++) r.ReadSingle();                  // right_bind
				r.ReadUInt32(); r.ReadBytes(12); r.ReadSingle(); r.ReadSingle(); // render flags, colours, alpha, shininess
				uint hasPe = r.ReadUInt32();
				byte[] pe = r.ReadBytes(12);                                  // flags, ref0, ref1, dst_alpha, type, src, dst, op, ...
				if (hasPe != 0) { me.PeType = pe[4]; me.PeSrc = pe[5]; me.PeDst = pe[6]; }
				r.ReadInt32();                                                // n_tex
				r.ReadBytes(4 * 52);                                          // 4 TexRefs: the live TObj state comes from the DLL
				int nv = r.ReadInt32(), ni = r.ReadInt32();
				me.VertexCount = nv;
				me.TriangleCount = ni / 3;
				me.Pos = new float[nv * 3];
				me.Joints = new byte[nv * 8];
				me.Weights = new float[nv * 8];
				me.Skinned = new FxModelVertex[nv];
				for (int v = 0; v < nv; v++)
				{
					for (int k = 0; k < 3; k++) me.Pos[v * 3 + k] = r.ReadSingle();
					for (int k = 0; k < 3; k++) r.ReadSingle();               // normal: effects are unlit here
					me.Skinned[v].Uv0 = new Vector2(r.ReadSingle(), r.ReadSingle());
					me.Skinned[v].Uv1 = new Vector2(r.ReadSingle(), r.ReadSingle());
					byte[] c = r.ReadBytes(4);
					me.Skinned[v].Color = new Color(c[0], c[1], c[2], c[3]);
					for (int k = 0; k < 8; k++) me.Joints[v * 8 + k] = r.ReadByte();
					for (int k = 0; k < 8; k++) me.Weights[v * 8 + k] = r.ReadSingle();
				}
				if (nv <= ushort.MaxValue)
				{
					me.Indices16 = new short[ni];
					for (int k = 0; k < ni; k++) me.Indices16[k] = unchecked((short)(ushort)r.ReadUInt32());
				}
				else
				{
					me.Indices32 = new int[ni];
					for (int k = 0; k < ni; k++) me.Indices32[k] = (int)r.ReadUInt32();
				}
				m.Meshes[i] = me;
			}
			if (r.BaseStream.Position != b.Length)
				throw new InvalidDataException($"MTBM: {b.Length - r.BaseStream.Position} trailing bytes in {path}");
			return m;
		}
	}

	/// <summary>The converted files of one effect bank: &lt;root&gt;/&lt;stem&gt;/ (tools/model_convert Effects.cs).</summary>
	public sealed class FxBankAssets
	{
		public string Stem, Dir;
		public bool Exists;
		private readonly EffectsAssets _owner;
		private readonly Dictionary<long, Texture2D> _ptcl = new();
		private readonly Dictionary<uint, Texture2D> _img = new();
		private readonly Dictionary<int, FxModel> _models = new();
		private bool _preloaded;

		public FxBankAssets(EffectsAssets owner, string stem)
		{
			_owner = owner;
			Stem = stem;
			Dir = System.IO.Path.Combine(owner.Root, stem);
			Exists = Directory.Exists(Dir);
		}

		/// <summary>The particle texture psDispParticles binds: group, image (pose) and, for C4/C8, the palette (0xFF none).</summary>
		public Texture2D Particle(int group, int pose, int pal)
		{
			long key = ((long)group << 24) | ((long)pose << 8) | (uint)pal;
			if (_ptcl.TryGetValue(key, out Texture2D t)) return t;
			string name = pal == 0xFF ? $"g{group}_i{pose}.png" : $"g{group}_i{pose}_p{pal}.png";
			t = _owner.LoadPng(System.IO.Path.Combine(Dir, "ptcl", name));
			_ptcl[key] = t;
			return t;
		}

		/// <summary>A model image by the hash the DLL publishes (MtbFxTex.ImageHash).</summary>
		public Texture2D Image(uint hash)
		{
			if (_img.TryGetValue(hash, out Texture2D t)) return t;
			t = _owner.LoadPng(System.IO.Path.Combine(Dir, "img", $"{hash:x8}.png"));
			_img[hash] = t;
			return t;
		}

		public FxModel Model(int index)
		{
			if (_models.TryGetValue(index, out FxModel m)) return m;
			string path = System.IO.Path.Combine(Dir, $"m{index}.mtbm");
			try { m = _owner.Take(path)?.Model ?? (File.Exists(path) ? FxModel.Load(path) : null); }
			catch (Exception e) { m = null; _owner.Warn("model" + path, $"could not read {path}: {e.Message}"); }
			if (m == null) _owner.Warn("nomodel" + path, $"no effect model {path}: that effect is not drawn");
			_models[index] = m;
			return m;
		}

		public void Preload()
		{
			if (_preloaded || !Exists) return;
			_preloaded = true;
			_owner.Schedule(this);
		}

		// Enumerated on the worker. Only the draw thread invokes the cache accessors.
		internal IEnumerable<(string Path, Action Apply)> Files()
		{
			string pd = System.IO.Path.Combine(Dir, "ptcl");
			if (Directory.Exists(pd))
				foreach (string f in Directory.EnumerateFiles(pd, "g*_i*.png"))
					if (ParticleName(System.IO.Path.GetFileNameWithoutExtension(f), out int g, out int i, out int pal))
						yield return (f, () => Particle(g, i, pal));
			string id = System.IO.Path.Combine(Dir, "img");
			if (Directory.Exists(id))
				foreach (string f in Directory.EnumerateFiles(id, "*.png"))
				{
					string s = System.IO.Path.GetFileNameWithoutExtension(f);
					if (s.Length == 8 && uint.TryParse(s, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out uint h)
					    && h.ToString("x8") == s) yield return (f, () => Image(h));
				}
			foreach (string f in Directory.EnumerateFiles(Dir, "m*.mtbm"))
			{
				string s = System.IO.Path.GetFileNameWithoutExtension(f).Substring(1);
				if (int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int m)
				    && m.ToString(System.Globalization.CultureInfo.InvariantCulture) == s) yield return (f, () => Model(m));
			}
		}

		/// <summary>Parses g{group}_i{pose}[_p{pal}] (the names Particle builds); pal 0xFF when there is none.</summary>
		public static bool ParticleName(string s, out int group, out int pose, out int pal)
		{
			group = pose = 0; pal = 0xFF;
			string[] p = s.Split('_');
			if (p.Length < 2 || p.Length > 3 || p[0].Length < 2 || p[0][0] != 'g' || p[1].Length < 2 || p[1][0] != 'i') return false;
			if (!Num(p[0].Substring(1), out group) || !Num(p[1].Substring(1), out pose)) return false;
			if (p.Length == 3 && (p[2].Length < 2 || p[2][0] != 'p' || !Num(p[2].Substring(1), out pal) || pal == 0xFF)) return false;
			return true;
		}

		private static bool Num(string s, out int v)
			=> int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out v)
			   && v.ToString(System.Globalization.CultureInfo.InvariantCulture) == s;

		public void Dispose()
		{
			foreach (var t in _ptcl.Values) t?.Dispose();
			foreach (var t in _img.Values) t?.Dispose();
			_ptcl.Clear(); _img.Clear(); _models.Clear();
		}
	}

	/// <summary>
	/// The user's converted effect banks (private, outside the mod: &lt;ModelsDir&gt;/effects, written on their PC by
	/// tools/model_convert --effects from their own disc). Decoded in the background or on first use. A missing file is a warning
	/// once and that particle or effect is not drawn (never a white quad).
	/// </summary>
	public sealed class EffectsAssets : IDisposable
	{
		public readonly string Root;
		public readonly GraphicsDevice Gd;
		public Action<string> Log;
		public int Loaded, Missing;
		private readonly Dictionary<string, FxBankAssets> _banks = new(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _warned = new();
		private Texture2D _white;

		internal sealed class Decoded
		{
			public int Width, Height;
			public byte[] Pixels;
			public FxModel Model;
		}

		private static readonly Decoded Taken = new();
		private readonly ConcurrentDictionary<string, Decoded> _prepared = new(StringComparer.OrdinalIgnoreCase);
		private readonly Channel<Action> _uploads = Channel.CreateBounded<Action>(32);
		private Task _worker = Task.CompletedTask;
		private volatile bool _disposed;

		// A request can consume prepared data ahead of the queue. If still pending, load
		// synchronously and let the worker skip the file or discard its in-flight result.
		internal Decoded Take(string path)
		{
			Decoded data = _prepared.GetOrAdd(path, Taken);
			if (data == Taken) return null;
			_prepared.TryRemove(path, out _);
			return data;
		}

		internal void Schedule(FxBankAssets bank)
		{
			if (_disposed) return;
			Task previous = _worker;
			_worker = Task.Run(async () =>
			{
				await previous;
				if (_disposed) return;
				try
				{
					foreach (var (path, apply) in bank.Files())
					{
						if (_disposed) return;
						if (_prepared.ContainsKey(path)) continue;
						var data = new Decoded();
						try
						{
							if (path.EndsWith(".mtbm", StringComparison.OrdinalIgnoreCase))
								data.Model = FxModel.Load(path);
							else if (!CssPng.TryDecodeFile(path, out data.Width, out data.Height, out data.Pixels, out _))
								continue;
						}
						catch (Exception) { continue; } // Leave failures to the normal first-use path.
						if (_disposed) return;
						if (_prepared.TryAdd(path, data))
							await _uploads.Writer.WriteAsync(apply);
					}
				}
				catch (ChannelClosedException) { } // Cache retired.
				catch (Exception e)
				{
					_uploads.Writer.TryWrite(() => Warn("preload" + bank.Dir, $"could not preload {bank.Dir}: {e.Message}"));
				}
			});
		}

		/// <summary>One shared draw budget across all banks. A single upload cannot be interrupted.</summary>
		public void UploadReady()
		{
			long start = Stopwatch.GetTimestamp();
			for (int i = 0; i < 8 && !_disposed && _uploads.Reader.TryRead(out var apply); i++)
			{
				apply();
				if (Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 1.5) break;
			}
		}

		public EffectsAssets(GraphicsDevice gd, string root)
		{
			Gd = gd;
			Root = root;
			RootExists = Directory.Exists(root);
		}

		public bool RootExists { get; }

		public FxBankAssets Bank(string stem)
		{
			if (string.IsNullOrEmpty(stem)) return null;
			if (_banks.TryGetValue(stem, out FxBankAssets b)) return b;
			b = new FxBankAssets(this, stem);
			if (!b.Exists) Warn("bank" + stem, $"no converted effect bank {b.Dir} (run tools/model_convert --effects): its effects are not drawn");
			_banks[stem] = b;
			return b;
		}

		/// <summary>1 x 1 white: the texture of untextured particles (lerp(B, A, 1) = A).</summary>
		public Texture2D White
		{
			get
			{
				if (_white == null || _white.IsDisposed)
				{
					_white = new Texture2D(Gd, 1, 1);
					_white.SetData(new[] { Color.White });
				}
				return _white;
			}
		}

		internal Texture2D LoadPng(string path)
		{
			if (Take(path) is Decoded data)
			{
				Texture2D texture = null;
				try
				{
					texture = new Texture2D(Gd, data.Width, data.Height);
					texture.SetData(data.Pixels, 0, data.Pixels.Length); // Straight RGBA.
					Loaded++;
					return texture;
				}
				catch (Exception) { texture?.Dispose(); } // Retry with the original loader.
			}
			if (!File.Exists(path))
			{
				Missing++;
				Warn("png" + path, $"missing effect texture {path}: what uses it is not drawn");
				return null;
			}
			try
			{
				using var fs = File.OpenRead(path);
				Loaded++;
				return Texture2D.FromStream(Gd, fs);   // straight (not premultiplied) RGBA: the shader does Melee's own blend maths
			}
			catch (Exception e)
			{
				Missing++;
				Warn("pngerr" + path, $"could not read {path}: {e.Message}");
				return null;
			}
		}

		internal void Warn(string key, string message)
		{
			if (_warned.Add(key)) Log?.Invoke(message);
		}

		public void Dispose()
		{
			_disposed = true;
			_uploads.Writer.TryComplete();
			while (_uploads.Reader.TryRead(out _)) { }
			_prepared.Clear();
			foreach (var b in _banks.Values) b.Dispose();
			_banks.Clear();
			_white?.Dispose();
			_white = null;
		}
	}
}
