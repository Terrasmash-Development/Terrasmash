// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>mtb.h MtbLava (48 B): the acid's hit descriptor for mtb_set_lava.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbLava
	{
		public uint Size, Damage;
		public int KbAngle;
		public uint KbGrowth, SetKb, BaseKb, Element;
		public int SfxSeverity, SfxKind;
		public uint Reserved0, Reserved1, Reserved2;
	}

	/// <summary>mtb.h MtbLavaRect (16 B), Melee units.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbLavaRect
	{
		public float X0, X1, YBottom, YTop;
	}

	/// <summary>mtb.h MtbLavaState (32 B), a pure read.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbLavaState
	{
		public uint Size;
		public int On, Registered, Rects;
		public uint Hits, Reserved0, Reserved1, Reserved2;
	}

	/// <summary>
	/// Terraria's lava as Melee's Brinstar acid (docs/LAVA_BRINSTAR.md), through the engine's own stage-hazard path:
	/// melee_core.dll MTB v2.16 (mtb_set_lava / mtb_set_lava_rects, ~/melee-pc/core-resid3) registers the acid the way
	/// grZebes_801D9758 does and the game decides every frame, for the fighter's position, like Melee: 14 % fire, angle 90,
	/// growth 35, base 110, no shield, nothing while intangible or invincible, again only after its 30-frame timer.
	/// After every engine step (HitBridge.AfterEngineStep) this sends the lava rectangles around the fighter for the next
	/// step, and makes sure the descriptor is set (a re-creation of the fighter resets the DLL). A DLL without those exports
	/// falls back to the hit bridge's queue (HitBridge.OnHurtAttempt) with the same values, but that path lets a raised
	/// shield absorb the hit, which Melee's acid ignores.
	/// </summary>
	public static class HitBridgeLava
	{
		public const int MaxRects = 64;   // MTB_LAVA_MAX_RECTS
		// The tiles looked at around the fighter's feet: wide enough for a fighter that moves a few units per frame.
		private const int HalfWidthTiles = 8, TilesAbove = 6, TilesBelow = 12;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetLavaFn(ref MtbLava lava);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetLavaOffFn(IntPtr lava);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetRectsFn([In] MtbLavaRect[] rects, int n);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadLavaFn(ref MtbLavaState st);

		private static SetLavaFn _set;
		private static SetLavaOffFn _setOff;
		private static SetRectsFn _rects;
		private static ReadLavaFn _read;
		private static string _boundPath;
		private static bool _available, _sentRects, _logged;

		private static readonly MtbLavaRect[] _buf = new MtbLavaRect[MaxRects];
		private static readonly LavaRectUnits[] _units = new LavaRectUnits[MaxRects];
		// agent:bridge-dummies: one window per live fighter (slot 0 and every slot 1..3), the union sent as one list.
		private static readonly LavaGeometry.TileWindow[] _windows = new LavaGeometry.TileWindow[MeleeCore.MaxSlots];
		private static readonly float[] _feet = new float[2 * MeleeCore.MaxSlots];
		private static bool _trimLogged;

		// R19: a raised human shield excludes its column from the native acid strips.
		// Row 19: damage-immunity windows never exclude lava, and lava never opens them.
		private static readonly bool[] _suspended = new bool[MeleeCore.MaxSlots];
		private static readonly float[] _cutX = new float[MeleeCore.MaxSlots], _cutHalf = new float[MeleeCore.MaxSlots], _keepX = new float[MeleeCore.MaxSlots];
		/// <summary>Columns cut out of the strips in the last step, and strips that no longer fitted because of the cuts.</summary>
		public static int LastCuts, CutDropped;

		/// <summary>Steps whose lava had more strips than the engine holds (the farthest from every fighter were left out).</summary>
		public static int TrimmedSteps;
		/// <summary>The last step's numbers: windows (live fighters), strips found, strips sent.</summary>
		public static int LastWindows, LastFound, LastSent;
		private static readonly LavaGeometry.LavaAmountFn _lavaAt = LavaAt;

		/// <summary>True when the loaded melee_core.dll has the v2.16 lava exports (then the engine owns the lava hit).</summary>
		public static bool Native => Bind();

		private static bool Bind()
		{
			if (!MeleeCore.IsLoaded)
				return false;
			if (_boundPath != null && string.Equals(_boundPath, MeleeCore.LoadedPath, StringComparison.OrdinalIgnoreCase))
				return _available;
			_boundPath = MeleeCore.LoadedPath;
			_available = false;
			_set = null; _setOff = null; _rects = null; _read = null;
			if (Marshal.SizeOf<MtbLava>() != 48 || Marshal.SizeOf<MtbLavaRect>() != 16 || Marshal.SizeOf<MtbLavaState>() != 32)
				return false;
			IntPtr h;
			try { h = NativeLibrary.Load(_boundPath); }   // the module MeleeCore loaded: one more reference, never freed
			catch (Exception) { return false; }
			if (!NativeLibrary.TryGetExport(h, "mtb_set_lava", out IntPtr fSet) || !NativeLibrary.TryGetExport(h, "mtb_set_lava_rects", out IntPtr fRects)
			    || !NativeLibrary.TryGetExport(h, "mtb_read_lava", out IntPtr fRead))
			{
				Log("[lava] this melee_core.dll has no mtb_set_lava (MTB v2.16): Terraria's lava goes through the hit bridge's queue " +
				    "(Brinstar's acid values, but a raised shield absorbs it)");
				return false;
			}
			_set = Marshal.GetDelegateForFunctionPointer<SetLavaFn>(fSet);
			_setOff = Marshal.GetDelegateForFunctionPointer<SetLavaOffFn>(fSet);
			_rects = Marshal.GetDelegateForFunctionPointer<SetRectsFn>(fRects);
			_read = Marshal.GetDelegateForFunctionPointer<ReadLavaFn>(fRead);
			_available = true;
			Log($"[lava] {_boundPath} has the MTB v2.16 lava device: Terraria's lava is Brinstar's acid inside the engine");
			return true;
		}

		/// <summary>From HitBridge.AfterEngineStep while the bridge owns the player: the descriptor and the next step's lava.</summary>
		public static void AfterEngineStep(Player p, EngineSession s, HitBridgeConfig cfg)
		{
			if (!MeleeCore.EnterLive() || !Bind() || s?.Mesh == null)
				return;
			var st = new MtbLavaState { Size = 32 };
			if (_read(ref st) != 0)
				return;
			if (!cfg.LavaAsHit)
			{
				if (st.On != 0)
					_setOff(IntPtr.Zero);
				Disown();
				return;
			}
			if (st.On == 0)
			{
				var lava = new MtbLava
				{
					Size = 48, Damage = BrinstarAcid.Damage, KbAngle = BrinstarAcid.KbAngle, KbGrowth = BrinstarAcid.KbGrowth,
					SetKb = BrinstarAcid.SetKb, BaseKb = BrinstarAcid.BaseKb, Element = BrinstarAcid.Element,
					SfxSeverity = BrinstarAcid.SfxSeverity, SfxKind = BrinstarAcid.SfxKind,
				};
				int rc = _set(ref lava);
				if (rc != 0 && !_logged)
				{
					_logged = true;
					Log("[lava] mtb_set_lava: " + MeleeCore.Describe(rc));
				}
			}
			// Every live fighter's feet after this step (slot 0, and slots 1..3: CPU dummies, the lab rival; not one dead or asleep
			// past a blast zone), in tiles; the union of their windows, nearest strips first when they do not all fit. The
			// rectangles are for the next step. (Until agent:bridge-dummies: slot 0's window only, the deepest strips cut silently.)
			int nw = 0;
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
				_suspended[slot] = Suspended(slot, cfg);
			Vector2Px(s, in s.State, out float fx, out float fy);
			if (!s.LocalDetached && !_suspended[0]) AddWindow(fx, fy, ref nw);
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
			{
				if (!s.HasOther(slot) || DummyBody.Bodyless(in s.OtherStates[slot]) || _suspended[slot])
					continue;
				Vector2Px(s, in s.OtherStates[slot], out fx, out fy);
				AddWindow(fx, fy, ref nw);
			}
			LavaGeometry.WindowsResult wr = LavaGeometry.BuildWindows(_lavaAt, _windows, nw, _feet, nw, s.Mesh.OriginPxX, s.Mesh.OriginPxY,
			                                                          MeleeUnits.ToPixels, _units);
			int n = wr.Written;
			// M1: take the protected humans' columns out of the strips the other fighters' windows brought
			int nCut = 0, nKeep = 0;
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				if (!FighterPos(s, slot, out float cx, out _, out _))
					continue;
				if (_suspended[slot])
				{
					MtbFighterState cst = slot == 0 ? s.State : s.OtherStates[slot];
					_cutX[nCut] = cx;
					_cutHalf[nCut++] = CutHalfWidth(in cst);
				}
				else
					_keepX[nKeep++] = cx;
			}
			n = LavaGeometry.CutColumns(_units, n, _cutX, _cutHalf, nCut, _keepX, nKeep, out CutDropped);
			LastCuts = nCut;
			LastWindows = nw; LastFound = wr.Found; LastSent = n;
			if (wr.Dropped > 0)
			{
				TrimmedSteps++;
				if (!_trimLogged)
				{
					_trimLogged = true;
					Log($"[lava] {wr.Found} lava strips around {nw} fighter(s), the engine holds {MaxRects}: the {wr.Dropped} farthest from every " +
					    $"fighter (the nearest of them {wr.NearestDroppedPx:0} px away) were left out this step (logged once; HitBridgeLava.TrimmedSteps counts)");
				}
			}
			for (int i = 0; i < n; i++)
				_buf[i] = new MtbLavaRect { X0 = _units[i].X0, X1 = _units[i].X1, YBottom = _units[i].YBottom, YTop = _units[i].YTop };
			if (n > 0 || _sentRects)
			{
				_rects(_buf, n);
				_sentRects = n > 0;
			}
		}

		/// <summary>
		/// How far (Melee units) a protected fighter can be from where it stands now by the next step: its speeds plus a margin. The
		/// column [x - half, x + half] is what its cut takes out of the strips.
		/// </summary>
		private static float CutHalfWidth(in MtbFighterState st)
		{
			float half = Math.Abs(st.SelfVelX) + Math.Abs(st.KbVelX) + Math.Abs(st.GroundVel) + 2f;
			return float.IsFinite(half) ? Math.Clamp(half, 4f, 80f) : 80f;
		}

		/// <summary>The bridge does not own the player (or the lava is off): the engine must not keep old rectangles.</summary>
		public static void Disown()
		{
			if (_sentRects && _available && MeleeCore.IsLoaded && MeleeCore.EnterLive())
				_rects(_buf, 0);
			_sentRects = false;
		}

		/// <summary>
		/// R19 / R10: no lava rectangles near this victim for the next step: its shield is up. Row 19: shared damage immunity never
		/// removes lava. pause-menu: General - Cheats &gt; Immune To Everything removes it for the human victims (the cheat, not a window).
		/// </summary>
		private static bool Suspended(int slot, HitBridgeConfig cfg)
		{
			return HitBridge.CheatImmune(slot) || cfg.ShieldBlocksTerrariaDamage && HitBridge.ShieldRaised(slot); // No shared damage-immunity window for lava.
		}

		/// <summary>The fighter's position in Melee units and its percent, false when the slot has no body now.</summary>
		private static bool FighterPos(EngineSession s, int slot, out float x, out float y, out float percent)
		{
			x = y = percent = 0f;
			if (slot == 0)
			{
				if (s.LocalDetached || !s.HasFighter)
					return false;
				x = s.State.PosX;
				y = s.State.PosY;
				percent = s.State.Percent;
				return float.IsFinite(x) && float.IsFinite(y);
			}
			if (!s.HasOther(slot) || DummyBody.Bodyless(in s.OtherStates[slot]))
				return false;
			x = s.OtherStates[slot].PosX;
			y = s.OtherStates[slot].PosY;
			percent = s.OtherStates[slot].Percent;
			return float.IsFinite(x) && float.IsFinite(y);
		}

		private static void Vector2Px(EngineSession s, in MtbFighterState st, out float x, out float y)
		{
			x = TileCollision.UnitsToPxX(st.PosX, s.Mesh.OriginPxX);
			y = TileCollision.UnitsToPxY(st.PosY, s.Mesh.OriginPxY);
		}

		/// <summary>The window of tiles around one fighter's feet (pixels): HalfWidthTiles each side, TilesAbove / TilesBelow.</summary>
		private static void AddWindow(float fx, float fy, ref int nw)
		{
			if (!float.IsFinite(fx) || !float.IsFinite(fy) || nw >= _windows.Length)
				return;
			int ti = (int)Math.Floor(fx / LavaGeometry.TilePx), tj = (int)Math.Floor(fy / LavaGeometry.TilePx);
			_windows[nw] = new LavaGeometry.TileWindow { I0 = ti - HalfWidthTiles, I1 = ti + HalfWidthTiles, J0 = tj - TilesAbove, J1 = tj + TilesBelow };
			_feet[2 * nw] = fx;
			_feet[2 * nw + 1] = fy;
			nw++;
		}

		private static int LavaAt(int i, int j)
		{
			if (!WorldGen.InWorld(i, j))
				return 0;
			Tile t = Main.tile[i, j];
			return t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava ? t.LiquidAmount : 0;
		}

		private static void Log(string msg) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(msg);
	}
}
