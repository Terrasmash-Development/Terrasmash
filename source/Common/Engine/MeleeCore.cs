// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MeleeTerraria.Common.Engine
{
	// The C ABI of melee_core.dll, MTB v2 (v1 layouts unchanged + MtbAbiV2, MtbItemState, slots, items).
	// Source of truth: docs/ENGINE_API.md ("Layouts" and "MTB v2") and
	// ~/melee-pc/core/src/mtb.h. Every field is 4 bytes, little-endian x64, no pointers, so
	// LayoutKind.Sequential gives the same offsets as the C side; CheckLayout() proves it at run
	// time against the offset table below, field by field, before the DLL is ever called.
	//
	// THIS FILE MUST STAY TERRARIA-FREE: tools/engine_bench compiles it as-is (linked, not copied).

	[StructLayout(LayoutKind.Sequential)]
	public struct MtbAbi
	{
		public uint Magic, Version, UnitsId, AbiSize, PadSize, StateSize, MaxVerts, MaxLines;
	}

	/// <summary>
	/// The pad AFTER the controller library (A8 in CONTRACT.md): what Fighter_procInput reads from
	/// HSD_PadGameStatus. Build it with <see cref="EnginePad.FromRaw"/>, never by hand.
	/// </summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbPad
	{
		public uint Buttons;
		public float StickX, StickY, CStickX, CStickY, TriggerL, TriggerR;
		public uint Reserved;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct MtbFighterState
	{
		public uint Magic, Version, Size, UnitsId, Generation, Frame;
		public int Exists, CharKind, FighterKind, ActionState;
		public float ActionFrame, Facing, PosX, PosY, SelfVelX, SelfVelY, KbVelX, KbVelY, GroundVel;
		public int Airborne, JumpsUsed, MaxJumps, FloorLine;
		public float Percent, HitlagFrames, ShieldHealth;
		public uint ArenaUsed, Flags;
	}

	/// <summary>MTB v2: the new sizes (mtb_abi keeps its v1 size because it is any host's first call).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbAbiV2
	{
		public uint Magic, Version, Size, ItemSize, MaxSlots, StateSize, Reserved0, Reserved1;
	}

	/// <summary>MTB v2: one item (article) of the game's item list, 64 B (mtb.h, ENGINE_API.md "MTB v2").</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbItemState
	{
		public uint Uid;
		public int Kind, Msid;
		public float AnimFrame, PosX, PosY, VelX, VelY, Facing, Scale, LifeTimer;
		public int OwnerSlot, OwnerSub, Held, Airborne;
		public uint Reserved;
	}

	/// <summary>
	/// P/Invoke binding for melee_core.dll. One native library per process: it is loaded with
	/// NativeLibrary.Load from a path OUTSIDE the mod (the DLL carries the decomp and is built from
	/// a disc that cannot be published, so it must never end up inside the .tmod), and it is never
	/// freed. A mod reload drops this class with the mod's assembly but the DLL, its arena and its
	/// state stay in the process; that is why every session starts with mtb_reset (idempotent).
	/// Single-threaded by contract: every call from the game thread, never concurrently.
	/// </summary>
	public static class MeleeCore
	{
		public const uint Magic = 0x5242544D;   // bytes "M T B R"
		/// <summary>The host speaks MTB v2 only: mtb_handshake(2) before mtb_init; any other version is refused
		/// and the mod goes on with the C# engine (CONTRACT.md, Protocol, "v2": reject, never overwrite).</summary>
		public const uint Version = 2;
		public const uint UnitsId = 1;          // Melee units, Y up, 60 Hz frames
		public const int AbiSize = 32, PadSize = 32, StateSize = 112;
		public const int AbiV2Size = 32, ItemSize = 64, MaxSlots = 4;
		/// <summary>ItemKind of Mario's fireball (MARIO_COMPLETE.md (c): kind 48 in the .slp and in the DLL).</summary>
		public const int ItemKindMarioFireball = 48;
		public const int MaxPathBytes = 1023;   // mtb_init: ANSI path, < 1024 B

		/// <summary>Empty: the game resolves the DLL and the files folder from the player data root. This file stays Terraria-free.</summary>
		public const string DefaultDllPath = "";
		public const string DefaultFilesDir = "";

		// Return codes (ENGINE_API.md). >= 0 is success.
		public const int OK = 0, E_STATE = -1, E_ARG = -2, E_ARENA = -3, E_HEAP_LOW = -4, E_FILES = -5,
			E_PANIC = -6, E_CRASH = -7, E_FAULTED = -8, E_NO_FIGHTER = -9, E_NONFINITE = -10, E_INTERNAL = -11,
			E_SLOT = -12, E_AUDIO = -13, E_VERSION = -14,
			// v2.1 pose channel, pure reads (docs/RENDERER_3D.md "Pose pura", PP.3): the read moved the engine's arena
			// (nothing was written to the buffer), or the tree uses something the pure replay does not repeat (IK,
			// limits, expressions, another make_mtx, more than 512 entries): refused, nothing written either.
			E_MUTATED = -15, E_UNSUPPORTED = -16;

		public const uint FlagNonFinite = 1, FlagFaulted = 2;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AbiFn(out MtbAbi abi);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int BytesFn(byte[] s);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int VoidFn();
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int IntFn(int v);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CollFn(float[] verts, int nverts, int[] lines, int nlines);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CreateExFn(int ckind, float x, float y, float facing);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StepFn(ref MtbPad pad);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadFn(out MtbFighterState state);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ErrFn(byte[] buf, int cap);
		// v2
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AbiV2Fn(out MtbAbiV2 abi);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int UIntFn(uint v);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetSlotFn(int slot, int ckind, float x, float y, float facing);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StepPadsFn([In] MtbPad[] pads, int npads);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadSlotFn(int slot, out MtbFighterState state);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadItemsFn([In, Out] MtbItemState[] items, int cap);
		// v2.1 (optional, docs/RENDERER_3D.md B2): the pose channel. Bound with TryGetExport: a v2 DLL without it still loads.
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadPoseFn(int slot, uint what, [In, Out] byte[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadItemPoseFn(uint uid, uint what, [In, Out] byte[] buf, int cap);

		private static IntPtr _handle;
		private static AbiFn _abi;
		private static BytesFn _init;
		private static VoidFn _reset;
		private static CollFn _loadCollision;
		private static CreateExFn _createEx;
		private static StepFn _step;
		private static ReadFn _read;
		private static ErrFn _lastError;
		private static IntFn _setVerbose;
		private static AbiV2Fn _abiV2;
		private static UIntFn _handshake;
		private static SetSlotFn _setSlot;
		private static VoidFn _createFighters;
		private static StepPadsFn _stepPads;
		private static ReadSlotFn _readSlot;
		private static ReadItemsFn _readItems;
		private static ReadPoseFn _readPose;
		private static ReadItemPoseFn _readItemPose;
		// v2.16 (optional, docs/ENGINE_READY_INPUT.md): mtb_set_start_lock, Melee VS's "Ready" (the input off until "GO").
		private static IntFn _setStartLock;

		public static bool IsLoaded => _handle != IntPtr.Zero;
		public static string LoadedPath { get; private set; }

		/// <summary>
		/// g72: live exports refuse while this is false (the session failed or was shut down). Reset, handshake,
		/// init, abi and the last-error read stay allowed so the next match can start the DLL again.
		/// g72c: SetVerbose is a live call, not one of those, and waits until calls are open.
		/// Default true: a bench that calls MeleeCore without an <see cref="EngineSession"/> is unchanged.
		/// </summary>
		public static bool CallsOpen { get; private set; } = true;

		/// <summary>Live calls refused because <see cref="CallsOpen"/> was false. Lifecycle calls do not count.</summary>
		public static int LiveEntriesRefused;

		public static void CloseCalls() => CallsOpen = false;

		public static void OpenCalls() => CallsOpen = true;

		/// <summary>False when the session is stopped: the caller must not enter the DLL.</summary>
		public static bool EnterLive()
		{
			if (!CallsOpen) // g72-gate
			{
				LiveEntriesRefused++;
				return false;
			}
			return true;
		}

		/// <summary>
		/// Loads the DLL and binds the exports. Never throws: a missing file, a wrong bitness or a
		/// missing export comes back as false plus the reason, and the caller falls back to C#.
		/// </summary>
		public static bool TryLoad(string path, out string why)
		{
			why = null;
			if (IsLoaded)
			{
				if (string.Equals(Path.GetFullPath(path ?? ""), LoadedPath, StringComparison.OrdinalIgnoreCase))
					return true;
				why = $"melee_core.dll is already loaded from {LoadedPath}; switching DLLs needs a process restart";
				return false;
			}
			if (!Environment.Is64BitProcess)
			{
				why = "the process is not 64-bit; melee_core.dll is x64";
				return false;
			}
			if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
			{
				why = $"the engine DLL does not exist at '{path}'";
				return false;
			}
			string full = Path.GetFullPath(path);
			IntPtr h;
			try
			{
				h = NativeLibrary.Load(full);
			}
			catch (Exception e)
			{
				why = $"NativeLibrary.Load('{full}') failed: {e.GetType().Name}: {e.Message}";
				return false;
			}
			try
			{
				_abi = Bind<AbiFn>(h, "mtb_abi");
				_init = Bind<BytesFn>(h, "mtb_init");
				_reset = Bind<VoidFn>(h, "mtb_reset");
				_loadCollision = Bind<CollFn>(h, "mtb_load_collision");
				_createEx = Bind<CreateExFn>(h, "mtb_create_fighter_ex");
				_step = Bind<StepFn>(h, "mtb_step");
				_read = Bind<ReadFn>(h, "mtb_read_state");
				_lastError = Bind<ErrFn>(h, "mtb_last_error");
				_setVerbose = Bind<IntFn>(h, "mtb_set_verbose");
				// v2: a v1 DLL (md5 43c0c61a...) lacks these, so it is refused here and the mod keeps the C# engine.
				_abiV2 = Bind<AbiV2Fn>(h, "mtb_abi_v2");
				_handshake = Bind<UIntFn>(h, "mtb_handshake");
				_setSlot = Bind<SetSlotFn>(h, "mtb_set_slot");
				_createFighters = Bind<VoidFn>(h, "mtb_create_fighters");
				_stepPads = Bind<StepPadsFn>(h, "mtb_step_pads");
				_readSlot = Bind<ReadSlotFn>(h, "mtb_read_state_slot");
				_readItems = Bind<ReadItemsFn>(h, "mtb_read_items");
				// v2.1, optional: only the 3D renderer uses it, and without it the mod draws sprites.
				_readPose = TryBind<ReadPoseFn>(h, "mtb_read_pose");
				_readItemPose = TryBind<ReadItemPoseFn>(h, "mtb_read_item_pose");
				// v2.16, optional: without it the select screen's countdown feeds neutral pads during "Ready" (the old path).
				_setStartLock = TryBind<IntFn>(h, "mtb_set_start_lock");
			}
			catch (Exception e)
			{
				// Nothing of the game ran yet, so this is the one place where freeing is safe.
				NativeLibrary.Free(h);
				Unbind();
				why = $"the DLL lacks an mtb_* export (is it v1? this host needs MTB v2): {e.Message}";
				return false;
			}
			_handle = h;
			LoadedPath = full;
			return true;
		}

		private static T Bind<T>(IntPtr h, string name) where T : Delegate
			=> Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(h, name));

		private static T TryBind<T>(IntPtr h, string name) where T : Delegate
			=> NativeLibrary.TryGetExport(h, name, out IntPtr fn) ? Marshal.GetDelegateForFunctionPointer<T>(fn) : null;

		/// <summary>Resolves an optional export without acquiring another library reference. Game thread only.</summary>
		internal static bool TryGetLoadedExport(string name, out IntPtr address)
		{
			address = IntPtr.Zero;
			return _handle != IntPtr.Zero && NativeLibrary.TryGetExport(_handle, name, out address);
		}

		private static void Unbind()
		{
			_abi = null; _init = null; _reset = null; _loadCollision = null; _createEx = null;
			_step = null; _read = null; _lastError = null; _setVerbose = null;
			_abiV2 = null; _handshake = null; _setSlot = null; _createFighters = null; _stepPads = null;
			_readSlot = null; _readItems = null; _readPose = null; _readItemPose = null;
			_setStartLock = null;
		}

		/// <summary>
		/// TEST ONLY (tools/engine_bench): forgets the handle WITHOUT freeing the DLL, which is what a
		/// tModLoader mod reload does to this class (new assembly, same process, DLL still loaded).
		/// </summary>
		public static void ForgetHandleLikeAModReload()
		{
			_handle = IntPtr.Zero;
			LoadedPath = null;
			Unbind();
		}

		// ---------------------------------------------------------------- layout and ABI checks

		private static readonly (string Field, int Offset)[] PadOffsets =
		{
			("Buttons", 0), ("StickX", 4), ("StickY", 8), ("CStickX", 12), ("CStickY", 16),
			("TriggerL", 20), ("TriggerR", 24), ("Reserved", 28),
		};

		private static readonly (string Field, int Offset)[] StateOffsets =
		{
			("Magic", 0), ("Version", 4), ("Size", 8), ("UnitsId", 12), ("Generation", 16), ("Frame", 20),
			("Exists", 24), ("CharKind", 28), ("FighterKind", 32), ("ActionState", 36), ("ActionFrame", 40),
			("Facing", 44), ("PosX", 48), ("PosY", 52), ("SelfVelX", 56), ("SelfVelY", 60), ("KbVelX", 64),
			("KbVelY", 68), ("GroundVel", 72), ("Airborne", 76), ("JumpsUsed", 80), ("MaxJumps", 84),
			("FloorLine", 88), ("Percent", 92), ("HitlagFrames", 96), ("ShieldHealth", 100),
			("ArenaUsed", 104), ("Flags", 108),
		};

		private static readonly (string Field, int Offset)[] AbiOffsets =
		{
			("Magic", 0), ("Version", 4), ("UnitsId", 8), ("AbiSize", 12), ("PadSize", 16),
			("StateSize", 20), ("MaxVerts", 24), ("MaxLines", 28),
		};

		private static readonly (string Field, int Offset)[] AbiV2Offsets =
		{
			("Magic", 0), ("Version", 4), ("Size", 8), ("ItemSize", 12), ("MaxSlots", 16), ("StateSize", 20),
			("Reserved0", 24), ("Reserved1", 28),
		};

		private static readonly (string Field, int Offset)[] ItemOffsets =
		{
			("Uid", 0), ("Kind", 4), ("Msid", 8), ("AnimFrame", 12), ("PosX", 16), ("PosY", 20), ("VelX", 24),
			("VelY", 28), ("Facing", 32), ("Scale", 36), ("LifeTimer", 40), ("OwnerSlot", 44), ("OwnerSub", 48),
			("Held", 52), ("Airborne", 56), ("Reserved", 60),
		};

		/// <summary>Null if the C# structs match ENGINE_API.md's table exactly; otherwise what differs.</summary>
		public static string CheckLayout()
		{
			var sb = new StringBuilder();
			Check<MtbAbi>(AbiSize, AbiOffsets, sb);
			Check<MtbPad>(PadSize, PadOffsets, sb);
			Check<MtbFighterState>(StateSize, StateOffsets, sb);
			Check<MtbAbiV2>(AbiV2Size, AbiV2Offsets, sb);
			Check<MtbItemState>(ItemSize, ItemOffsets, sb);
			return sb.Length == 0 ? null : sb.ToString();
		}

		private static void Check<T>(int size, (string Field, int Offset)[] table, StringBuilder sb) where T : struct
		{
			int got = Marshal.SizeOf<T>();
			if (got != size) sb.Append($"{typeof(T).Name}: SizeOf {got} != {size}; ");
			if (typeof(T).GetFields().Length != table.Length)
				sb.Append($"{typeof(T).Name}: {typeof(T).GetFields().Length} fields, the table has {table.Length}; ");
			foreach (var (field, off) in table)
			{
				int o = (int)Marshal.OffsetOf<T>(field);
				if (o != off) sb.Append($"{typeof(T).Name}.{field}: offset {o} != {off}; ");
			}
		}

		/// <summary>Null if the v2 sizes are ours (item 64 B, at least 2 slots, state 112 B).</summary>
		public static string CheckAbiV2(in MtbAbiV2 a)
		{
			if (a.Magic != Magic) return $"v2: magic 0x{a.Magic:X8} != 0x{Magic:X8}";
			if (a.Version != Version) return $"v2: version {a.Version} != {Version}";
			if (a.Size != AbiV2Size || a.ItemSize != ItemSize || a.StateSize != StateSize)
				return $"v2: sizes {a.Size}/{a.ItemSize}/{a.StateSize} != {AbiV2Size}/{ItemSize}/{StateSize}";
			if (a.MaxSlots < 2 || a.MaxSlots > 16) return $"v2: max_slots {a.MaxSlots} outside 2..16";
			return null;
		}

		/// <summary>Null if the DLL speaks MTB v2 with our sizes; never overwrite a mismatch (gotcha 4).</summary>
		public static string CheckAbi(in MtbAbi a)
		{
			if (a.Magic != Magic) return $"magic 0x{a.Magic:X8} != 0x{Magic:X8}";
			if (a.Version != Version) return $"version {a.Version} != {Version}";
			if (a.UnitsId != UnitsId) return $"units_id {a.UnitsId} != {UnitsId}";
			if (a.AbiSize != AbiSize || a.PadSize != PadSize || a.StateSize != StateSize)
				return $"sizes {a.AbiSize}/{a.PadSize}/{a.StateSize} != {AbiSize}/{PadSize}/{StateSize}";
			if (a.MaxVerts < 4 || a.MaxLines < 1) return $"odd limits {a.MaxVerts}/{a.MaxLines}";
			return null;
		}

		// ---------------------------------------------------------------- the calls

		public static int Abi(out MtbAbi abi)
		{
			abi = default;
			return IsLoaded ? _abi(out abi) : E_STATE;
		}

		/// <summary>
		/// How the last <see cref="Init"/> handed the files folder to the DLL: plain, its 8.3 short name, ANSI bytes, or refused with
		/// the reason (the DLL takes an ANSI path, see <see cref="NativePath"/>). Default before the first Init.
		/// </summary>
		public static NativePath.Prepared InitPath { get; private set; }

		public static int Init(string filesDir)
		{
			InitPath = default;
			if (!IsLoaded) return E_STATE;
			if (string.IsNullOrEmpty(filesDir)) return E_ARG;
			// The DLL takes an ANSI path: an accented folder goes in as its 8.3 name (or ANSI bytes), not as a silent E_ARG.
			NativePath.Prepared path = NativePath.Prepare(filesDir, MaxPathBytes);
			InitPath = path;
			if (path.Refused) return E_ARG;
			return _init(path.Bytes);
		}

		/// <summary>Undoes everything since the first init. The phantom victim (R16) never survives it: its slot is unhidden first (review R2).</summary>
		public static int Reset()
		{
			HiddenSlot = -1;
			return IsLoaded ? _reset() : E_STATE;
		}

		// ---- v2
		public static int AbiV2(out MtbAbiV2 abi)
		{
			abi = default;
			return IsLoaded ? _abiV2(out abi) : E_STATE;
		}

		/// <summary>0 only with 2; mtb_init answers -14 until this succeeds. Survives mtb_reset.</summary>
		public static int Handshake(uint hostVersion) => IsLoaded ? _handshake(hostVersion) : E_STATE;

		/// <summary>After init, before mtb_create_fighters. ckind -1 clears the slot. facing +1, -1, or 0 = game rule.</summary>
		public static int SetSlot(int slot, int charKind, float x, float y, float facing)
			=> EnterLive() && IsLoaded ? _setSlot(slot, charKind, x, y, facing) : E_STATE;

		/// <summary>
		/// Creates every configured slot. A creation makes new fighters, so the phantom victim (R16) of the previous ones is gone: its
		/// slot is unhidden BEFORE the creation, so that EngineSession.Spawn reads a planned fighter in that slot as alive (review R2:
		/// a stale HiddenSlot hid a real fighter for a whole match). Every creation path of the mod (a new match, a mode switch, the
		/// select screen, boss-rush rounds, a resync) goes through EngineSession.Spawn and this wrapper; mtb_reset above too.
		/// </summary>
		public static int CreateFighters()
		{
			HiddenSlot = -1;
			return EnterLive() && IsLoaded ? _createFighters() : E_STATE;
		}

		/// <summary>pads[i] -> slot i; slots >= npads get a neutral pad.</summary>
		public static int StepPads(MtbPad[] pads, int npads) => EnterLive() && IsLoaded ? _stepPads(pads, npads) : E_STATE;

		/// <summary>
		/// R16 (task d2b-grabs): the slot of the phantom victim (NpcGrab), -1 for none. It is an engine fighter the host never
		/// planned, so every read of a slot through the host's wrappers (state, match, stats, poses, capsules, healing) answers
		/// E_NO_FIGHTER for it: the HUD, the match life, the results, the camera and every other slot loop never see it. Only
		/// NpcGrab reads it, through GrabSeamNative.
		/// </summary>
		// native-v249 (row 63, MTB v2.49): several phantoms (PhantomPool), one per free slot 1..5: the hidden slots are a mask now;
		// this property is the lowest of them (-1: none), and setting it hides that one slot only (-1 unhides every slot).
		public static int HiddenSlot
		{
			get
			{
				for (int s = 1; s < 32; s++)
					if (((HiddenMask >> s) & 1) != 0)
						return s;
				return -1;
			}
			set => HiddenMask = value > 0 && value < 32 ? 1 << value : 0;
		}

		/// <summary>native-v249 (row 63): bit s = slot s holds a phantom victim (never bit 0). Slots 4..5 (engine-only) are never read by a
		/// host slot loop anyway; they are in the mask so that the phantom-only reads (ReadPhantomHitboxes) accept them.</summary>
		public static int HiddenMask;

		/// <summary>True for a phantom's slot (never slot 0).</summary>
		public static bool Hidden(int slot) => slot > 0 && slot < 32 && ((HiddenMask >> slot) & 1) != 0;

		public static int ReadStateSlot(int slot, out MtbFighterState s)
		{
			s = default;
			if (Hidden(slot)) return E_NO_FIGHTER;
			return EnterLive() && IsLoaded ? _readSlot(slot, out s) : E_STATE;
		}

		/// <summary>Returns how many items exist; null or cap 0 only counts (consumes nothing, gotcha 7).</summary>
		public static int ReadItems(MtbItemState[] items, int cap) => EnterLive() && IsLoaded ? _readItems(items, cap) : E_STATE;

		// ---- v2.1 pose channel (mtb.h "v2.1"; RENDERER_3D.md B2 and C-bis). Reading consumes nothing in the
		// simulation (A/B bit for bit in pose_bench, and the lab traces before/after the 3D renderer). Since pose v1.1
		// ("Pose pura") the read is pure: it writes nothing of the engine, and refuses with E_MUTATED / E_UNSUPPORTED.
		public const uint PoseMagic = 0x5042544D, PoseVersion = 1, PoseWorld = 0, PoseInvBind = 1;
		public const int PoseHeaderSize = 64, PoseJointSize = 64, PoseDObjSize = 16;
		public const uint PjInserted = 0x2, PdVisible = 0x4, PdInserted = 0x8, PdMetal = 0x10, PhDrawn = 0x10;

		/// <summary>True when the loaded DLL exports mtb_read_pose and mtb_read_item_pose.</summary>
		public static bool HasPose => IsLoaded && _readPose != null && _readItemPose != null;

		/// <summary>Bytes the snapshot needs; writes only when cap >= that (all or nothing).</summary>
		public static int ReadPose(int slot, uint what, byte[] buf, int cap) => Hidden(slot) ? E_NO_FIGHTER : EnterLive() && HasPose ? _readPose(slot, what, buf, cap) : E_STATE;

		public static int ReadItemPose(uint uid, uint what, byte[] buf, int cap) => EnterLive() && HasPose ? _readItemPose(uid, what, buf, cap) : E_STATE;

		/// <summary>mtb_set_verbose. A live call (g72c): refused while calls are closed, same as a step.</summary>
		public static int SetVerbose(int level) => EnterLive() && IsLoaded ? _setVerbose(level) : E_STATE;

		// ---- v2.16 start lock (mtb.h "mtb_set_start_lock"; docs/ENGINE_READY_INPUT.md). Melee VS creates the fighters with
		// their input disabled and turns it on at "GO"; meanwhile the game's Fighter_procInput keeps the last pad it saw
		// (input.lstick[2]...), so a stick held across "GO" is held, not a fresh smash.

		/// <summary>True when the loaded DLL exports mtb_set_start_lock (v2.16+).</summary>
		public static bool HasStartLock => IsLoaded && _setStartLock != null;

		/// <summary>mtb_set_start_lock(goStep): after mtb_init, before mtb_create_fighters; 1..600 = the input stays off for
		/// steps 0..goStep-1 and step goStep turns it on before its procs; 0 = on at the creation; -1 queries. mtb_reset puts
		/// it back to 0. E_STATE without the export.</summary>
		public static int SetStartLock(int goStep) => EnterLive() && HasStartLock ? _setStartLock(goStep) : E_STATE;

		public static int LoadCollision(float[] verts, int nverts, int[] lines, int nlines)
			=> EnterLive() && IsLoaded ? _loadCollision(verts, nverts, lines, nlines) : E_STATE;

		public static int LoadCollision(CollisionMesh m)
			=> m == null ? E_ARG : LoadCollision(m.Verts, m.VertCount, m.Lines, m.LineCount);

		/// <summary>facing: +1, -1, or 0 for the game's own rule. A creation too (mtb_create_fighter_ex re-creates slot 0 and clears the
		/// others), so the phantom victim's slot is unhidden first, like <see cref="CreateFighters"/> (review R3 INFO 1; nobody in the mod calls it today).</summary>
		public static int CreateFighter(int charKind, float x, float y, float facing)
		{
			HiddenSlot = -1;
			return EnterLive() && IsLoaded ? _createEx(charKind, x, y, facing) : E_STATE;
		}

		public static int Step(ref MtbPad pad) => EnterLive() && IsLoaded ? _step(ref pad) : E_STATE;

		public static int ReadState(out MtbFighterState s)
		{
			s = default;
			return EnterLive() && IsLoaded ? _read(out s) : E_STATE;
		}

		/// <summary>The last error message. Asking for the size first consumes nothing (gotcha 7).</summary>
		public static string LastError()
		{
			if (!IsLoaded) return "";
			int len = _lastError(null, 0);
			if (len <= 0) return "";
			var buf = new byte[len + 1];
			_lastError(buf, buf.Length);
			return Encoding.ASCII.GetString(buf, 0, len);
		}

		public static string Describe(int rc) => rc switch
		{
			OK => "OK",
			E_STATE => "MTB_E_STATE (-1, out of order)",
			E_ARG => "MTB_E_ARG (-2)",
			E_ARENA => "MTB_E_ARENA (-3, no free 96 MB in [0x80000000, 4 GB), or v2: arena exhausted; only mtb_reset is valid)",
			E_HEAP_LOW => "MTB_E_HEAP_LOW (-4, heap below 16 MB)",
			E_FILES => "MTB_E_FILES (-5, LbRb.dat or PlCo.dat missing)",
			E_PANIC => "MTB_E_PANIC (-6, OSPanic/abort; also an exhausted arena)",
			E_CRASH => "MTB_E_CRASH (-7, hardware exception)",
			E_FAULTED => "MTB_E_FAULTED (-8, only mtb_reset is valid)",
			E_NO_FIGHTER => "MTB_E_NO_FIGHTER (-9)",
			E_NONFINITE => "MTB_E_NONFINITE (-10)",
			E_INTERNAL => "MTB_E_INTERNAL (-11)",
			E_SLOT => "MTB_E_SLOT (-12, slot outside 0..3)",
			E_AUDIO => "MTB_E_AUDIO (-13, reserved)",
			E_VERSION => "MTB_E_VERSION (-14, no mtb_handshake(2) or another version)",
			E_MUTATED => "MTB_E_MUTATED (-15, a pose read moved the engine's arena; nothing written)",
			E_UNSUPPORTED => "MTB_E_UNSUPPORTED (-16, the pure pose replay does not cover this tree; nothing written)",
			_ => rc >= 0 ? $"OK ({rc})" : $"unknown code {rc}",
		};
	}

	/// <summary>
	/// The folder paths melee_core.dll takes (mtb_init's files folder, mtb_audio_init_headless's audio root) are ANSI C strings: the
	/// DLL runs GetFileAttributesA, getenv and fopen on them. A data folder with an accented letter in it (a Windows user name
	/// such as Jose or Martin spelled with its accent, a folder picked with an n-tilde) cannot cross as ASCII, and the old rule
	/// refused it with E_ARG: the engine never started and the chat only said "could not start" (bug review 2026-10-22, finding 3).
	///
	/// What the DLL gets, in this order:
	///  1. a plain ASCII path, as it is;
	///  2. else the 8.3 short name of the folder (GetShortPathNameW), when the volume makes short names and the answer is ASCII;
	///  3. else the path in the system ANSI code page, only when every character survives the round trip (the verifier's
	///     condition: short names can be switched off per volume);
	///  4. else a refusal whose <see cref="Prepared.Problem"/> says what to do (move the folder to a path without accents).
	/// Terraria-free: the Windows calls sit behind delegates, so tools/damage drives every branch.
	/// </summary>
	public static class NativePath
	{
		public enum Via { Plain, ShortName, Ansi, Refused }

		/// <summary>The decision for one path. <see cref="Bytes"/> is NUL terminated and null when refused.</summary>
		public readonly struct Prepared
		{
			public readonly Via Via;
			public readonly byte[] Bytes;
			/// <summary>The path as the DLL receives it (decoded), for the log. Null when refused.</summary>
			public readonly string Text;
			/// <summary>Why a path was refused, with the way out, for client.log. Null otherwise.</summary>
			public readonly string Problem;
			/// <summary>The same refusal as one short sentence for the chat ("the Melee engine gave up: ..."). Null otherwise.</summary>
			public readonly string Notice;

			public Prepared(Via via, byte[] bytes, string text, string problem, string notice)
			{
				Via = via;
				Bytes = bytes;
				Text = text;
				Problem = problem;
				Notice = notice;
			}

			public bool Refused => Via == Via.Refused;
		}

		/// <summary>The sentence the player reads in the chat ("Melee fighter unavailable (the Melee engine gave up: ...)").</summary>
		public const string GiveUpReason = "the data folder path has accents or special characters the engine cannot read: move it to a plain path such as C:\\Terrasmash";

		/// <summary>The way out, for the log lines. Setup's -ChangeRoot rewrites Terrasmash.root.txt.</summary>
		public const string MoveAdvice = "move the Terrasmash data folder to a path without accents or special characters (for example C:\\Terrasmash) " +
		                                 "and run Setup again with -ChangeRoot, or set the folder in the Engine Config to a plain path";

		public static bool IsAscii(string path)
		{
			if (path == null)
				return true;
			foreach (char c in path)
				if (c > 127)
					return false;
			return true;
		}

		public static Prepared Prepare(string path, int maxBytes)
			=> Prepare(path, maxBytes, Win.ShortName, Win.AnsiBytes, Directory.Exists);

		/// <summary>
		/// The decision itself. <paramref name="shortName"/> answers the 8.3 name of an existing folder (null: none),
		/// <paramref name="ansi"/> the exact system-code-page bytes of a path (null: some character does not fit), and
		/// <paramref name="folderExists"/> whether the folder is there (a short name only exists for a real folder, so a missing one
		/// is reported as missing, not as an accent problem). Whatever a delegate throws counts as "no answer".
		/// </summary>
		public static Prepared Prepare(string path, int maxBytes, Func<string, string> shortName, Func<string, byte[]> ansi, Func<string, bool> folderExists)
		{
			if (string.IsNullOrEmpty(path))
				return Refuse("the files folder path is empty", "the engine files folder is not set");
			if (IsAscii(path))
				return Fit(Via.Plain, Encoding.ASCII.GetBytes(path), path, maxBytes);

			if (!Try(folderExists, path))
				return Refuse("the folder does not exist: " + path, "the engine files folder does not exist (see client.log)");

			string shortPath = Try(shortName, path);
			if (!string.IsNullOrEmpty(shortPath) && IsAscii(shortPath))
				return Fit(Via.ShortName, Encoding.ASCII.GetBytes(shortPath), shortPath, maxBytes);

			byte[] raw = Try(ansi, path);
			if (raw != null && raw.Length > 0)
				return Fit(Via.Ansi, raw, path, maxBytes);

			return Refuse("the folder path has characters outside plain ASCII, Windows has no short (8.3) name for it " +
			              "and the system code page cannot hold them (" + path + "): " + MoveAdvice, GiveUpReason);
		}

		private static Prepared Fit(Via via, byte[] bytes, string text, int maxBytes)
		{
			if (bytes.Length > maxBytes)
				return Refuse("the path is longer than the " + maxBytes + " bytes the engine takes: " + text,
				              "the engine files folder path is too long: use a shorter one");
			byte[] z = new byte[bytes.Length + 1];
			Buffer.BlockCopy(bytes, 0, z, 0, bytes.Length);
			return new Prepared(via, z, text, null, null);
		}

		private static Prepared Refuse(string problem, string notice) => new Prepared(Via.Refused, null, null, problem, notice);

		private static T Try<T>(Func<string, T> f, string arg)
		{
			if (f == null)
				return default;
			try { return f(arg); }
			catch (Exception) { return default; }
		}

		/// <summary>The two Windows calls. Anything unexpected answers null, never throws.</summary>
		internal static class Win
		{
			[DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, SetLastError = true)]
			private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint cch);

			[DllImport("kernel32.dll")]
			private static extern uint GetACP();

			/// <summary>The 8.3 form of an existing folder, or null (missing folder, short names switched off on the volume).</summary>
			public static string ShortName(string path)
			{
				try
				{
					var sb = new StringBuilder(Math.Max(260, path.Length + 16));
					uint n = GetShortPathName(path, sb, (uint)sb.Capacity);
					if (n > sb.Capacity)   // the answer did not fit: n is the size it needs, NUL included
					{
						sb = new StringBuilder((int)n + 1);
						n = GetShortPathName(path, sb, (uint)sb.Capacity);
					}
					return n == 0 || n >= sb.Capacity ? null : sb.ToString(0, (int)n);
				}
				catch (Exception)
				{
					return null;
				}
			}

			/// <summary>The path's bytes in the process ANSI code page (what GetFileAttributesA and fopen read), null when a character does not fit.</summary>
			public static byte[] AnsiBytes(string path)
			{
				try
				{
					Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
					Encoding ansi = Encoding.GetEncoding((int)GetACP(), EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
					byte[] bytes = ansi.GetBytes(path);
					return ansi.GetString(bytes) == path ? bytes : null;   // the round trip: nothing changed on the way
				}
				catch (Exception)
				{
					return null;
				}
			}
		}
	}
}
