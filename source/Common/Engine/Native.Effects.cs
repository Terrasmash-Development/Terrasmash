// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MeleeTerraria.Common.Engine
{
	// MTB v2.10, the effects channel of melee_core.dll (agent:w1-effects; ~/melee-pc/core/src/mtb.h block "effects (v2.10)";
	// docs/MELEE_EFFECTS.md "Implementación"). Every call is a PURE read: the DLL already simulates Melee's particles and
	// effect models inside mtb_step and they consume the game's RNG, so the host draws what these return and never
	// re-simulates anything. Records are fixed size, pointer free, 4-byte fields (little-endian x64): LayoutKind.Sequential
	// gives the C offsets, and CheckLayout() proves it against the table below before the first call.
	// Bound BY NAME from the DLL MeleeCore already loaded (NativeLibrary.TryGetExport): a DLL without the channel still
	// loads, and the effects are simply not drawn. Terraria-free, like MeleeCore.

	[StructLayout(LayoutKind.Sequential)]
	public struct MtbFxInfo
	{
		public uint Magic, Version, Size, ParticleSize, EffectSize, MaterialSize, BankSize, MaxOrdered;
	}

	/// <summary>One particle as psDispParticles would draw it this frame (mtb.h MtbParticle, 104 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbParticle
	{
		public float PosX, PosY, PosZ;     // world centre, Melee units (AppSRT applied)
		public float PrevX, PrevY, PrevZ;  // one step back (Trail tail, Trail/DirVec angle)
		public float Size;                 // half extent
		public float ScaleX, ScaleY;       // AppSRT column lengths (1 without)
		public float Rotate, Trail;
		public uint Kind;                  // pp->kind as the display sees it
		public uint Prim, Env, Mat, Amb;   // RGBA8, byte 0 = R
		public uint Tex;                   // bank | group << 8 | pose << 16 | palette << 24
		public uint Acmp;                  // mode | ref0 << 8 | ref1 << 16 | link << 24
		public uint Flags, Life, Order, IdNum, TexFmt, TexWh, Uid, Reserved;
	}

	/// <summary>One effect model (mtb.h MtbEffect, 40 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbEffect
	{
		public uint Uid;
		public int Bank, Model, OwnerSlot;
		public uint Lifetime, State, Links, Order, Flags, Reserved;
	}

	/// <summary>One TObj of an effect material this frame (mtb.h MtbFxTex, 100 B), with its own TEV stage (HSD_TObjTev).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbFxTex
	{
		public uint ImageHash, TobjFlags, Flags, Format, Size, Sampling, RepeatSrc;
		public float Blending, TX, TY, TZ, SX, SY, SZ, RX, RY, RZ;
		public uint TevActive, TevOps, TevScale, TevCin, TevAin, Konst, Tev0, Tev1;
	}

	/// <summary>The material of one DObj of an effect model this frame (mtb.h MtbFxMaterial, 256 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbFxMaterial
	{
		public int Dobj, Joint;
		public uint JobjFlags, DobjFlags, RenderMode, Flags, Diffuse, Ambient, Specular;
		public float Alpha;
		public uint Pe0, Pe1, Pe2, NTex;
		public MtbFxTex Tex0, Tex1;
	}

	/// <summary>One effect bank of the game (mtb.h MtbFxBank, 32 B).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbFxBank
	{
		public int Index;
		public uint Flags;
		public int NTexGroups;
		public uint Reserved, File0, File1, File2, File3;

		/// <summary>The bank's file name without ".dat" (16 ASCII bytes, NUL-padded, in File0..File3).</summary>
		public string Stem
		{
			get
			{
				var b = new byte[16];
				BitConverter.GetBytes(File0).CopyTo(b, 0); BitConverter.GetBytes(File1).CopyTo(b, 4);
				BitConverter.GetBytes(File2).CopyTo(b, 8); BitConverter.GetBytes(File3).CopyTo(b, 12);
				int n = Array.IndexOf(b, (byte)0); if (n < 0) n = 16;
				string s = Encoding.ASCII.GetString(b, 0, n);
				return s.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 4) : s;
			}
		}
	}

	public static class NativeEffects
	{
		public const uint FxMagic = 0x5846544D, FxVersion = 1;
		public const int InfoSize = 32, ParticleSize = 104, EffectSize = 40, TexSize = 100, MaterialSize = 256, BankSize = 32;
		public const uint PoseSrcEffect = 3;   // integration (wave 1): MTB_POSE_SRC_EFFECT is 3 in the integrated core (2 is Nana's)
		public const int ArtEffect = 4;
		// MtbParticle.Flags
		public const uint PDrawn = 0x01, PEdgePass = 0x02, PAppSrt = 0x04, PAppSrtTranslate = 0x08, PNoImage = 0x10, PPoint = 0x20, PTornadoNoGen = 0x40;
		// MtbEffect.Flags
		public const uint ERootHidden = 0x1, EAttached = 0x2, EAsync = 0x4;
		// MtbFxTex.Flags, MtbFxMaterial.Flags, MtbFxBank.Flags
		public const uint TImage = 0x1, MMaterial = 0x1, MPe = 0x2, MMoreTex = 0x4, BLoaded = 0x1, BPtcl = 0x2;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InfoFn(out MtbFxInfo info);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ParticlesFn([In, Out] MtbParticle[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int EffectsFn([In, Out] MtbEffect[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PoseFn(uint uid, uint what, [In, Out] byte[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int MaterialFn(uint uid, [In, Out] MtbFxMaterial[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int BanksFn([In, Out] MtbFxBank[] buf, int cap);

		private static InfoFn _info;
		private static ParticlesFn _particles;
		private static EffectsFn _effects;
		private static PoseFn _pose;
		private static MaterialFn _material;
		private static BanksFn _banks;
		private static bool _bound;
		private static string _why;

		/// <summary>Why the channel is unavailable (null when it is bound).</summary>
		public static string Why => _why;

		/// <summary>
		/// Binds the effects exports from the DLL MeleeCore loaded (once per DLL path). False (with Why) when the DLL is not
		/// loaded, lacks the exports (a DLL before v2.10), or its record sizes or layout differ from this host's.
		/// </summary>
		public static bool TryBind()
		{
			if (_bound)
				return _particles != null;
			if (!MeleeCore.IsLoaded || string.IsNullOrEmpty(MeleeCore.LoadedPath))
			{
				_why = "melee_core.dll is not loaded";
				return false;
			}
			if (!MeleeCore.EnterLive())
			{
				_why = "live calls are closed";
				return false;
			}
			_bound = true;
			try
			{
				string layout = CheckLayout();
				if (layout != null) { _why = "host layout check failed: " + layout; return false; }
				if (!NativeLibrary.TryLoad(MeleeCore.LoadedPath, out IntPtr h)) { _why = "NativeLibrary.TryLoad failed"; return false; }
				_info = TryBind<InfoFn>(h, "mtb_fx_info");
				if (_info == null) { _why = "this melee_core.dll has no effects channel (mtb_fx_info: MTB v2.10)"; return false; }
				if (_info(out MtbFxInfo fi) != 0 || fi.Magic != FxMagic || fi.Version != FxVersion || fi.Size != InfoSize
				    || fi.ParticleSize != ParticleSize || fi.EffectSize != EffectSize || fi.MaterialSize != MaterialSize || fi.BankSize != BankSize)
				{
					_why = $"mtb_fx_info: magic 0x{fi.Magic:X8} v{fi.Version} sizes {fi.Size}/{fi.ParticleSize}/{fi.EffectSize}/{fi.MaterialSize}/{fi.BankSize} (this host: v{FxVersion} {InfoSize}/{ParticleSize}/{EffectSize}/{MaterialSize}/{BankSize})";
					_info = null;
					return false;
				}
				MaxOrdered = (int)fi.MaxOrdered;
				_particles = TryBind<ParticlesFn>(h, "mtb_read_particles");
				_effects = TryBind<EffectsFn>(h, "mtb_read_effects");
				_pose = TryBind<PoseFn>(h, "mtb_read_effect_pose");
				_material = TryBind<MaterialFn>(h, "mtb_read_effect_material");
				_banks = TryBind<BanksFn>(h, "mtb_read_fx_banks");
				if (_particles == null || _effects == null || _pose == null || _material == null || _banks == null)
				{
					_why = "the DLL exports mtb_fx_info but not every effects call";
					_particles = null;
					return false;
				}
				_why = null;
				return true;
			}
			catch (Exception e)
			{
				_why = "binding the effects channel failed: " + e.Message;
				_particles = null;
				return false;
			}
		}

		/// <summary>Forget the binding (a DLL reload in tools; a mod reload drops this class anyway).</summary>
		public static void Unbind()
		{
			_info = null; _particles = null; _effects = null; _pose = null; _material = null; _banks = null;
			_bound = false; _why = null;
		}

		public static bool Available => _particles != null;
		public static int MaxOrdered { get; private set; } = 4096;

		private static T TryBind<T>(IntPtr h, string name) where T : Delegate
			=> NativeLibrary.TryGetExport(h, name, out IntPtr fn) ? Marshal.GetDelegateForFunctionPointer<T>(fn) : null;

		/// <summary>Every live particle (the count); fills min(count, buf.Length) records in draw order.</summary>
		public static int ReadParticles(MtbParticle[] buf) => MeleeCore.EnterLive() && Available ? _particles(buf, buf?.Length ?? 0) : MeleeCore.E_STATE;
		/// <summary>Every effect model (the count); fills min(count, buf.Length).</summary>
		public static int ReadEffects(MtbEffect[] buf) => MeleeCore.EnterLive() && Available ? _effects(buf, buf?.Length ?? 0) : MeleeCore.E_STATE;
		/// <summary>The pose v1.1 snapshot of an effect (bytes needed; written only when cap is enough).</summary>
		public static int ReadEffectPose(uint uid, byte[] buf) => MeleeCore.EnterLive() && Available ? _pose(uid, MeleeCore.PoseWorld, buf, buf?.Length ?? 0) : MeleeCore.E_STATE;
		/// <summary>The material of every DObj of an effect (the DObj count); fills min(count, buf.Length).</summary>
		public static int ReadEffectMaterial(uint uid, MtbFxMaterial[] buf) => MeleeCore.EnterLive() && Available ? _material(uid, buf, buf?.Length ?? 0) : MeleeCore.E_STATE;
		/// <summary>The game's effect banks (the count); fills min(count, buf.Length).</summary>
		public static int ReadBanks(MtbFxBank[] buf) => MeleeCore.EnterLive() && Available ? _banks(buf, buf?.Length ?? 0) : MeleeCore.E_STATE;

		// ---------------------------------------------------------------- layout check (the C offsets of mtb.h)

		private static readonly (string Field, int Offset)[] ParticleOffsets =
		{
			("PosX", 0), ("PrevX", 12), ("Size", 24), ("ScaleX", 28), ("Rotate", 36), ("Trail", 40), ("Kind", 44), ("Prim", 48),
			("Env", 52), ("Mat", 56), ("Amb", 60), ("Tex", 64), ("Acmp", 68), ("Flags", 72), ("Life", 76), ("Order", 80),
			("IdNum", 84), ("TexFmt", 88), ("TexWh", 92), ("Uid", 96), ("Reserved", 100),
		};
		private static readonly (string Field, int Offset)[] EffectOffsets =
		{
			("Uid", 0), ("Bank", 4), ("Model", 8), ("OwnerSlot", 12), ("Lifetime", 16), ("State", 20), ("Links", 24), ("Order", 28),
			("Flags", 32), ("Reserved", 36),
		};
		private static readonly (string Field, int Offset)[] TexOffsets =
		{
			("ImageHash", 0), ("TobjFlags", 4), ("Flags", 8), ("Format", 12), ("Size", 16), ("Sampling", 20), ("RepeatSrc", 24),
			("Blending", 28), ("TX", 32), ("SX", 44), ("RX", 56), ("RZ", 64), ("TevActive", 68), ("TevOps", 72), ("TevCin", 80),
			("Konst", 88), ("Tev1", 96),
		};
		private static readonly (string Field, int Offset)[] MaterialOffsets =
		{
			("Dobj", 0), ("Joint", 4), ("JobjFlags", 8), ("DobjFlags", 12), ("RenderMode", 16), ("Flags", 20), ("Diffuse", 24),
			("Ambient", 28), ("Specular", 32), ("Alpha", 36), ("Pe0", 40), ("NTex", 52), ("Tex0", 56), ("Tex1", 156),
		};
		private static readonly (string Field, int Offset)[] BankOffsets =
		{
			("Index", 0), ("Flags", 4), ("NTexGroups", 8), ("Reserved", 12), ("File0", 16), ("File3", 28),
		};

		/// <summary>Null when the C# records match mtb.h exactly; otherwise what differs.</summary>
		public static string CheckLayout()
		{
			var sb = new StringBuilder();
			Check<MtbFxInfo>(InfoSize, null, sb);
			Check<MtbParticle>(ParticleSize, ParticleOffsets, sb);
			Check<MtbEffect>(EffectSize, EffectOffsets, sb);
			Check<MtbFxTex>(TexSize, TexOffsets, sb);
			Check<MtbFxMaterial>(MaterialSize, MaterialOffsets, sb);
			Check<MtbFxBank>(BankSize, BankOffsets, sb);
			return sb.Length == 0 ? null : sb.ToString();
		}

		private static void Check<T>(int size, (string Field, int Offset)[] table, StringBuilder sb) where T : struct
		{
			int got = Marshal.SizeOf<T>();
			if (got != size) sb.Append($"{typeof(T).Name}: SizeOf {got} != {size}; ");
			if (table == null) return;
			foreach (var (field, off) in table)
			{
				int o = (int)Marshal.OffsetOf<T>(field);
				if (o != off) sb.Append($"{typeof(T).Name}.{field}: offset {o} != {off}; ");
			}
		}
	}
}
