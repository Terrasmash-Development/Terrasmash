// SPDX-License-Identifier: GPL-3.0-or-later
// Task ans-bossrush v2.1: the few MeleeCore members Native.Modes.cs and MatchLife.cs touch, so the REAL files compile here
// without the engine (no DLL is ever loaded: IsLoaded is false, every native read says "not loaded"). The mod's own MeleeCore.cs
// needs the collision layer and is not linked.
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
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

	public static class MeleeCore
	{
		public const int OK = 0, E_STATE = -1, E_ARG = -2, E_NO_FIGHTER = -9;
		public const int MaxSlots = 4;
		public static int HiddenSlot = -1;
		public static bool IsLoaded => false;
		// g72: Native.Modes refuses live exports unless this is true. The real MeleeCore defaults open when no session exists.
		public static bool EnterLive() => true;
		public static string LoadedPath => null;
		public static bool Hidden(int slot) => slot > 0 && slot == HiddenSlot;
		public static int ReadStateSlot(int slot, out MtbFighterState s) { s = default; return E_STATE; }
		public static string Describe(int rc) => rc switch { OK => "ok", E_STATE => "bad state (not loaded)", E_ARG => "bad argument", E_NO_FIGHTER => "no fighter", _ => $"error {rc}" };
	}
}
