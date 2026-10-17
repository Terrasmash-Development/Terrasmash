// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MeleeTerraria.Common.Engine
{
	// The damage modes of melee_core.dll, MTB v2.11 (minor 11): ~/melee-pc/core-modes2/src/mtb.h, blocks "damage modes (v2.11)"
	// and "damage modes, attempt 2", and docs/DAMAGE_MODES.md ("Implementacion", "Intento 2"). Additive: MTB_VERSION stays 2,
	// the exports are found BY NAME (attempt 2 adds mtb_set_slot_carry and mtb_respawn_percent_ex, and grows MtbSlotMatch from
	// 40 to 64 bytes: a DLL of attempt 1 answers 40 and the second-fighter fields stay 0), and a DLL
	// without them (v2.5 and older) leaves the modes off (the engine plays the v2.5 time match) while everything else keeps
	// working. Every field is 4 bytes, little-endian x64, no pointers: LayoutKind.Sequential gives the C offsets, and
	// CheckLayout() proves it against the table below before the first call.
	//
	// THIS FILE MUST STAY TERRARIA-FREE (like MeleeCore.cs): a bench can compile it as-is.

	/// <summary>
	/// P/Invoke of the damage modes. Bound lazily from the module MeleeCore already loaded (NativeLibrary.Load of the same
	/// path returns the same module; it is never freed, like MeleeCore's). Never throws: missing exports come back as
	/// <see cref="Available"/> false plus <see cref="Why"/>. Single-threaded, the game thread, like every MTB call.
	/// </summary>
	public static class MeleeModesNative
	{
		// The structs are NESTED (MeleeModesNative.MtbMatch...) so that no other piece's top-level type of the same C name can
		// collide with them when the pieces are merged.

		/// <summary>The rules of the next fighter creation (mtb.h MtbMatch, 32 B; the first 16 B are the multiplayer prefix).</summary>
		[StructLayout(LayoutKind.Sequential)]
		public struct MtbMatch
		{
			public uint Size;
			public int MatchKind, Stocks, TimeLimitS, RulesMode, StartHp, EndPolicy;
			public uint Reserved2;
		}

		/// <summary>One slot's match numbers after the last step (mtb.h MtbSlotMatch, 64 B; the first 16 B are the prefix, the
		/// first 40 B are attempt 1's, the rest is the slot's second fighter: Ice Climbers' Nana).</summary>
		[StructLayout(LayoutKind.Sequential)]
		public struct MtbSlotMatch
		{
			public uint Size;
			public int StocksLeft, PlayerState, Reserved, HpLeft, HpMax, DamageInt, StaminaDead, FlagsB2, MatchOver;
			public int SubExists, SubAsleep, SubStaminaDead;
			public float SubPercent, SubHitlag;
			public int Reserved2;
		}

		/// <summary>What a re-creation that is not a new match gives back to a slot (mtb.h MtbSlotCarry, 32 B).</summary>
		[StructLayout(LayoutKind.Sequential)]
		public struct MtbSlotCarry
		{
			public uint Size;
			public int Stocks, State, StaminaDead;
			public float Percent, SubPercent;
			public int SubState, Reserved;
		}

		/// <summary>One general point of the stage (mtb.h MtbStagePoint, 16 B, v2.2): StageInfo.x280 slot and world position.</summary>
		[StructLayout(LayoutKind.Sequential)]
		public struct MtbStagePoint
		{
			public int Id;
			public float X, Y, Z;
		}

		/// <summary>MtbAbiV2.reserved0 of a DLL that has these exports (informative: the exports are found by name).</summary>
		public const uint MinorVersion = 11;
		public const int MatchSize = 32, MatchSizeV1 = 16, SlotMatchSize = 64, SlotCarrySize = 32, StagePointSize = 16, MaxStagePoints = 261;
		public const int RulesSmash = 0, RulesStamina = 1;
		public const int EndAuto = 0, EndHold = 1, EndRetail = 2;
		public const int StaminaHpDefault = 150;
		/// <summary>MtbSlotMatch.PlayerState.</summary>
		public const int StateAlive = 0, StateDead = 1, StateRebirth = 2, StateEliminated = 3;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetMatchFn(ref MtbMatch m);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadSlotMatchFn(int slot, ref MtbSlotMatch m);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetStagePointsFn([In] MtbStagePoint[] pts, int n);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int RespawnPercentFn(int slot, float x, float y, float facing);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetSlotCarryFn(int slot, ref MtbSlotCarry c);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int RespawnPercentExFn(int slot, int which, float x, float y, float facing);

		private static SetMatchFn _setMatch;
		private static ReadSlotMatchFn _readSlotMatch;
		private static SetStagePointsFn _setStagePoints;
		private static RespawnPercentFn _respawnPercent;
		private static SetSlotCarryFn _setSlotCarry;
		private static RespawnPercentExFn _respawnPercentEx;
		private static string _boundPath;

		/// <summary>True once mtb_set_match and mtb_read_slot_match are bound from the loaded melee_core.dll and the layouts check.</summary>
		public static bool Available { get; private set; }

		/// <summary>True when the DLL also exports mtb_set_stage_points (v2.2), which the arena anchor needs.</summary>
		public static bool HasStagePoints => Available && _setStagePoints != null;

		/// <summary>True when the DLL exports mtb_respawn_percent, which the PercentKO mode needs for its next life.</summary>
		public static bool HasRespawnPercent => Available && _respawnPercent != null;

		/// <summary>True when the DLL exports mtb_set_slot_carry (attempt 2): a re-creation that is not a new match can keep the
		/// stocks, the HP / percent and the KO of the life it replaces.</summary>
		public static bool HasSlotCarry => Available && _setSlotCarry != null;

		/// <summary>True when the DLL exports mtb_respawn_percent_ex (attempt 2): the PercentKO KO of the second fighter (Nana).</summary>
		public static bool HasRespawnPercentEx => Available && _respawnPercentEx != null;

		/// <summary>Why the modes are off (null while never tried, or when they are on).</summary>
		public static string Why { get; private set; }

		/// <summary>
		/// Binds the exports from the DLL MeleeCore loaded. False while MeleeCore has no DLL (try again later), or for good
		/// when the DLL lacks the exports (<see cref="Why"/> says so). Cheap after the first call.
		/// </summary>
		public static bool TryBind()
		{
			if (!MeleeCore.IsLoaded)
				return false;
			if (_boundPath != null && string.Equals(_boundPath, MeleeCore.LoadedPath, StringComparison.OrdinalIgnoreCase))
				return Available;
			_boundPath = MeleeCore.LoadedPath;
			Available = false;
			_setMatch = null; _readSlotMatch = null; _setStagePoints = null; _respawnPercent = null;
			_setSlotCarry = null; _respawnPercentEx = null;
			string layout = CheckLayout();
			if (layout != null)
			{
				Why = "C# layout differs from mtb.h: " + layout;
				return false;
			}
			IntPtr h;
			try
			{
				h = NativeLibrary.Load(_boundPath);   // the same module MeleeCore loaded: one more reference, never freed
			}
			catch (Exception e)
			{
				Why = $"NativeLibrary.Load failed: {e.GetType().Name}: {e.Message}";
				return false;
			}
			_setMatch = TryBindExport<SetMatchFn>(h, "mtb_set_match");
			_readSlotMatch = TryBindExport<ReadSlotMatchFn>(h, "mtb_read_slot_match");
			_setStagePoints = TryBindExport<SetStagePointsFn>(h, "mtb_set_stage_points");
			_respawnPercent = TryBindExport<RespawnPercentFn>(h, "mtb_respawn_percent");
			_setSlotCarry = TryBindExport<SetSlotCarryFn>(h, "mtb_set_slot_carry");
			_respawnPercentEx = TryBindExport<RespawnPercentExFn>(h, "mtb_respawn_percent_ex");
			if (_setMatch == null || _readSlotMatch == null)
			{
				Why = "melee_core.dll has no damage-mode exports (mtb_set_match / mtb_read_slot_match: an MTB v2.11 DLL is needed)";
				_setMatch = null; _readSlotMatch = null;
				return false;
			}
			Why = null;
			Available = true;
			return true;
		}

		private static T TryBindExport<T>(IntPtr h, string name) where T : Delegate
			=> NativeLibrary.TryGetExport(h, name, out IntPtr fn) ? Marshal.GetDelegateForFunctionPointer<T>(fn) : null;

		/// <summary>
		/// The rules of the next creation. Call after mtb_set_slot and before mtb_create_fighters (MTB_E_STATE outside that
		/// window). Fills Size (32) if it is 0. 0 or a negative MTB code.
		/// </summary>
		public static int SetMatch(ref MtbMatch m)
		{
			if (!MeleeCore.EnterLive() || !Available)
				return MeleeCore.E_STATE;
			if (m.Size == 0)
				m.Size = MatchSize;
			m.Reserved2 = 0;
			return _setMatch(ref m);
		}

		/// <summary>A pure read of one slot's match numbers after the last step (64 bytes; a DLL of attempt 1 fills 40). 0 or a negative MTB code.</summary>
		public static int ReadSlotMatch(int slot, out MtbSlotMatch m)
		{
			m = default;
			m.Size = SlotMatchSize;
			if (MeleeCore.Hidden(slot)) return MeleeCore.E_NO_FIGHTER;   // R16: the phantom victim has no panel, no life, no result
			return MeleeCore.EnterLive() && Available ? _readSlotMatch(slot, ref m) : MeleeCore.E_STATE;
		}

		/// <summary>mtb_set_stage_points (v2.2): between mtb_init and mtb_create_fighters; n = 0 clears.</summary>
		public static int SetStagePoints(MtbStagePoint[] pts, int n)
			=> MeleeCore.EnterLive() && HasStagePoints ? _setStagePoints(pts, n) : MeleeCore.E_STATE;

		/// <summary>
		/// The PercentKO next life (between steps): slot's fighter goes through the KO's cleanup and comes back on the respawn
		/// platform at (x, y) Melee units, facing +1/-1, with the damage at 0. No stock is spent. 0 or a negative MTB code.
		/// </summary>
		public static int RespawnPercent(int slot, float x, float y, float facing)
			=> MeleeCore.EnterLive() && HasRespawnPercent ? _respawnPercent(slot, x, y, facing) : MeleeCore.E_STATE;

		/// <summary>
		/// What the re-creation gives back to a slot: between mtb_set_slot and mtb_create_fighters, once per slot (MTB_E_STATE
		/// outside that window, MTB_E_ARG for a slot the creation does not have). Fills Size (32) if it is 0.
		/// </summary>
		public static int SetSlotCarry(int slot, ref MtbSlotCarry c)
		{
			if (!MeleeCore.EnterLive() || !HasSlotCarry)
				return MeleeCore.E_STATE;
			if (c.Size == 0)
				c.Size = SlotCarrySize;
			c.Reserved = 0;
			return _setSlotCarry(slot, ref c);
		}

		/// <summary>
		/// The PercentKO KO for ONE fighter of the slot: <paramref name="which"/> 0 is <see cref="RespawnPercent"/>, 1 is the
		/// slot's second fighter (Nana) only, back on the platform at (x, y) with her damage at 0. 0 or a negative MTB code.
		/// </summary>
		public static int RespawnPercentEx(int slot, int which, float x, float y, float facing)
			=> MeleeCore.EnterLive() && HasRespawnPercentEx ? _respawnPercentEx(slot, which, x, y, facing) : MeleeCore.E_STATE;

		/// <summary>A match of the given rules (StartHp 0 = Melee's 150). Pure.</summary>
		public static MtbMatch Stamina(int startHp, int endPolicy = EndAuto)
			=> new MtbMatch { Size = MatchSize, MatchKind = 1, Stocks = 0, TimeLimitS = 0, RulesMode = RulesStamina, StartHp = startHp, EndPolicy = endPolicy };

		public static MtbMatch Smash(int stocks, int timeLimitS)
			=> new MtbMatch { Size = MatchSize, MatchKind = 1, Stocks = stocks, TimeLimitS = timeLimitS, RulesMode = RulesSmash };

		public static string Describe(int rc) => MeleeCore.Describe(rc);

		public static string DescribeState(int state) => state switch
		{
			StateAlive => "alive",
			StateDead => "dead (coming back)",
			StateRebirth => "respawn platform",
			StateEliminated => "eliminated",
			_ => "state " + state,
		};

		// ---------------------------------------------------------------- layout check (mtb.h _Static_asserts)

		private static readonly (string Field, int Offset)[] MatchOffsets =
		{
			("Size", 0), ("MatchKind", 4), ("Stocks", 8), ("TimeLimitS", 12), ("RulesMode", 16), ("StartHp", 20), ("EndPolicy", 24),
			("Reserved2", 28),
		};

		private static readonly (string Field, int Offset)[] SlotMatchOffsets =
		{
			("Size", 0), ("StocksLeft", 4), ("PlayerState", 8), ("Reserved", 12), ("HpLeft", 16), ("HpMax", 20), ("DamageInt", 24),
			("StaminaDead", 28), ("FlagsB2", 32), ("MatchOver", 36), ("SubExists", 40), ("SubAsleep", 44), ("SubStaminaDead", 48),
			("SubPercent", 52), ("SubHitlag", 56), ("Reserved2", 60),
		};

		private static readonly (string Field, int Offset)[] SlotCarryOffsets =
		{
			("Size", 0), ("Stocks", 4), ("State", 8), ("StaminaDead", 12), ("Percent", 16), ("SubPercent", 20), ("SubState", 24),
			("Reserved", 28),
		};

		private static readonly (string Field, int Offset)[] StagePointOffsets =
		{
			("Id", 0), ("X", 4), ("Y", 8), ("Z", 12),
		};

		/// <summary>Null if the C# structs match mtb.h's offsets and sizes exactly; otherwise what differs.</summary>
		public static string CheckLayout()
		{
			var sb = new StringBuilder();
			Check<MtbMatch>(MatchSize, MatchOffsets, sb);
			Check<MtbSlotMatch>(SlotMatchSize, SlotMatchOffsets, sb);
			Check<MtbSlotCarry>(SlotCarrySize, SlotCarryOffsets, sb);
			Check<MtbStagePoint>(StagePointSize, StagePointOffsets, sb);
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
	}
}
