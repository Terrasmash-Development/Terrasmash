// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>The side of a rectangle (the picture, or the blast-zone box) a KO went through.</summary>
	public enum KoSide
	{
		Left = 0,
		Right = 1,
		Bottom = 2,
		Top = 3,
	}

	/// <summary>Where a blast-zone explosion goes: Melee units (Y up) and the turn efSync 0x42B gives it.</summary>
	public readonly struct KoBlastSpot
	{
		public readonly float X, Y, Angle;
		public readonly KoSide Side;

		public KoBlastSpot(float x, float y, float angle, KoSide side)
		{
			X = x; Y = y; Angle = angle; Side = side;
		}

		public override string ToString() => $"{Side} ({X:F1}, {Y:F1}) turn {Angle:F2}";
	}

	/// <summary>
	/// agent:ans-camera (rows 42 and 44 of PREGUNTAS_CONTESTADAS_20261015.md; the user: "al borde visible tal como las lupas, pero que
	/// exista ese tope que no te permita ver hacia donde mata el blast zone, tal cual como se maneje Melee en 16:9 con mods bien hechos").
	///  * The cap (<see cref="Cap"/>): with the arena anchor the picture never reaches past the blast zones (FD's 0x97 / 0x98 around the
	///    anchor, the box the engine KOs with). Melee's own camera keeps its 73:60 picture inside them; the host's 16:9 picture is 1.46x
	///    wider (320/219, the same widening as Slippi's widescreen code), so near a blast zone it could show the place where fighters
	///    die. The frame is moved back inside the box; only when the picture is bigger than the box on an axis is it zoomed in (never
	///    out) until it fits. Nothing alive is hidden by the move: a living fighter is inside the box.
	///  * The explosion (<see cref="AtVisibleEdge"/>): Melee spawns it where the fighter crossed the blast line (ft_0D31.c
	///    ftCo_800D3680 / 3950 / 3BC8 / 3E40: cur_pos with the other axis clamped to the blast range, turned -pi/2 left, pi/2 right,
	///    0 bottom, pi top). Here it goes to the edge of the VISIBLE picture on that side, the other axis clamped into the picture, as
	///    the magnifier rides the picture's edge. With the cap the blast line is at or beyond that edge, so the explosion only ever
	///    moves inwards, by what the camera is zoomed in from the blast zone.
	/// Research (cited in TASK_REPORT.md): Slippi's "Widescreen 16:9" Gecko code (Dan Salvato, mirrorbender, Achilles1515, UnclePunch;
	/// project-slippi/slippi-ssbm-asm External/Widescreen) widens the CObj's aspect by 320/219 and moves the off-screen test's bounds
	/// (100..540 of 640) and the bubbles; it neither moves the KO explosion nor caps the camera at the blast zones. Its companion
	/// "Widescreen Shutters" (External/WidescreenShutters) covers the extra width with black bars instead. The cap is this mod's way
	/// to get the shutters' guarantee (never seeing past where 4:3 Melee would show) without giving up the 16:9 picture.
	/// THIS FILE IS TERRARIA-FREE (the synthetic tests compile it).
	/// </summary>
	public static class BlastZoneView
	{
		/// <summary>EfCoData's effect models of efSync 0x42B (model 0x19) and 0x42C (0x1A): Melee's blast-zone explosion (efasync.c).</summary>
		public const int KoBlastModel = 25, KoBlastModelAlt = 26;

		/// <summary>True for the effect model of a blast-zone explosion (bank stem and model index as the effects channel reports them).</summary>
		public static bool IsKoBlast(string bankStem, int model) => bankStem == "EfCoData" && (model == KoBlastModel || model == KoBlastModelAlt);

		/// <summary>
		/// The frame kept inside the blast-zone box (world pixels, Y down: left &lt; right, top &lt; bottom). <paramref name="view"/> is the
		/// game area the frame fills (backbuffer pixels; with the anchor it is what the player sees). Pure; <paramref name="capped"/> says
		/// whether anything moved.
		/// </summary>
		public static CameraFrame Cap(CameraFrame f, CameraRig.Viewport view, int screenWidth, int screenHeight,
			double boxLeft, double boxTop, double boxRight, double boxBottom, out bool capped)
		{
			capped = false;
			if (!f.Active || !(f.Zoom > 0.0) || !double.IsFinite(f.Zoom) || view.Width <= 0 || view.Height <= 0)
				return f;
			double bw = boxRight - boxLeft, bh = boxBottom - boxTop;
			if (!(bw > 0.0) || !(bh > 0.0) || !double.IsFinite(bw) || !double.IsFinite(bh) || !double.IsFinite(f.CenterX) || !double.IsFinite(f.CenterY))
				return f;
			double z = f.Zoom;
			// Bigger than the box on an axis: zoom in until it fits (never out; Melee's zoom limit stays CameraRig.MaxZoom).
			double need = Math.Max(view.Width / bw, view.Height / bh);
			if (need > z)
			{
				z = Math.Min(need, CameraRig.MaxZoom);
				capped = true;
			}
			double hw = view.Width * 0.5 / z, hh = view.Height * 0.5 / z;
			double cx = Inside(f.CenterX, boxLeft + hw, boxRight - hw), cy = Inside(f.CenterY, boxTop + hh, boxBottom - hh);
			if (cx != f.CenterX || cy != f.CenterY)
				capped = true;
			if (!capped)
				return f;
			f.CenterX = cx;
			f.CenterY = cy;
			// The same frame with that zoom about that centre (CameraRig.WithZoom recomputes the screen position).
			return CameraRig.WithZoom(f, z, screenWidth, screenHeight, view);
		}

		private static double Inside(double c, double lo, double hi) => lo > hi ? (lo + hi) * 0.5 : Math.Clamp(c, lo, hi);

		/// <summary>The turn efSync 0x42B gets on each side (ft_0D31.c: DeadLeft -pi/2, DeadRight pi/2, DeadDown 0, DeadUp pi).</summary>
		public static float AngleOf(KoSide s) => s switch
		{
			KoSide.Left => -MathF.PI * 0.5f,
			KoSide.Right => MathF.PI * 0.5f,
			KoSide.Top => MathF.PI,
			_ => 0f,
		};

		/// <summary>The side of the rectangle (Melee units, Y up) the point is farthest beyond (nearest to, when inside). Equal: right,
		/// left, top, bottom (the order of Melee's own blast-zone test, ft_0D31.c ftCo_800D3158).</summary>
		public static KoSide SideOf(float x, float y, float left, float right, float bottom, float top)
		{
			float dr = right - x, dl = x - left, dt = top - y, db = y - bottom;
			KoSide s = KoSide.Right;
			float m = dr;
			if (dl < m) { m = dl; s = KoSide.Left; }
			if (dt < m) { m = dt; s = KoSide.Top; }
			if (db < m) { s = KoSide.Bottom; }
			return s;
		}

		/// <summary>
		/// The explosion on <paramref name="side"/>'s edge of the visible picture (Melee units, Y up: left &lt; right, bottom &lt; top), the
		/// other axis clamped into the picture: where the magnifier would ride for a fighter at (x, y).
		/// </summary>
		public static KoBlastSpot AtVisibleEdge(float x, float y, KoSide side, float left, float right, float bottom, float top)
		{
			float cx = Clamp(x, left, right), cy = Clamp(y, bottom, top);
			switch (side)
			{
				case KoSide.Left: cx = left; break;
				case KoSide.Right: cx = right; break;
				case KoSide.Bottom: cy = bottom; break;
				default: cy = top; break;
			}
			return new KoBlastSpot(cx, cy, AngleOf(side), side);
		}

		private static float Clamp(float v, float lo, float hi)
		{
			if (!float.IsFinite(v)) return (lo + hi) * 0.5f;
			return lo > hi ? (lo + hi) * 0.5f : Math.Clamp(v, lo, hi);
		}
	}

	/// <summary>
	/// agent:ans-camera (row 44): per blast-zone explosion (effect uid) the offset, in Melee units, that moves it from the blast line to
	/// the visible edge. Decided ONCE, the first frame the explosion shows, and held for its life: like Melee's, the explosion is
	/// world-fixed afterwards (the camera turning to the survivors does not drag it along). An explosion seen while it cannot be placed
	/// (no anchor box, no picture) keeps offset 0 for its life. A uid not seen in a frame is forgotten; a uid whose lifetime grows
	/// again is a new explosion (the engine reuses the address). Terraria-free.
	/// </summary>
	public sealed class KoBlastRelocator
	{
		private struct Entry
		{
			public float Dx, Dy;
			public uint Lifetime;
			public bool Seen;
		}

		private readonly Dictionary<uint, Entry> _entries = new();
		private readonly List<uint> _drop = new();

		/// <summary>Explosions moved since the last Reset (diagnostics).</summary>
		public int Moved { get; private set; }

		public void Reset()
		{
			_entries.Clear();
			Moved = 0;
		}

		/// <summary>Before a frame's effects are read.</summary>
		public void BeginFrame()
		{
			_drop.Clear();
			foreach (var kv in _entries)
				_drop.Add(kv.Key);
			foreach (uint uid in _drop)
			{
				Entry e = _entries[uid];
				e.Seen = false;
				_entries[uid] = e;
			}
		}

		/// <summary>After a frame's effects are read: what was not seen this frame is gone.</summary>
		public void EndFrame()
		{
			_drop.Clear();
			foreach (var kv in _entries)
				if (!kv.Value.Seen)
					_drop.Add(kv.Key);
			foreach (uint uid in _drop)
				_entries.Remove(uid);
		}

		/// <summary>
		/// The offset of explosion <paramref name="uid"/> whose root is at (x, y) this frame. On first sight (or a reused uid), with
		/// <paramref name="canPlace"/>: the side from the blast box (the line it crossed), the spot on that side's edge of the visible
		/// picture; else 0. Rectangles in Melee units (Y up: left &lt; right, bottom &lt; top).
		/// </summary>
		public bool Offset(uint uid, uint lifetime, float x, float y, bool canPlace,
			float blastLeft, float blastRight, float blastBottom, float blastTop,
			float visLeft, float visRight, float visBottom, float visTop, out float dx, out float dy)
		{
			dx = dy = 0f;
			if (_entries.TryGetValue(uid, out Entry e) && !(lifetime > e.Lifetime && e.Lifetime != 0))
			{
				e.Seen = true;
				e.Lifetime = lifetime;
				_entries[uid] = e;
				dx = e.Dx;
				dy = e.Dy;
				return dx != 0f || dy != 0f;
			}
			e = new Entry { Seen = true, Lifetime = lifetime };
			if (canPlace && float.IsFinite(x) && float.IsFinite(y) && blastLeft < blastRight && blastBottom < blastTop && visLeft < visRight && visBottom < visTop)
			{
				KoSide side = BlastZoneView.SideOf(x, y, blastLeft, blastRight, blastBottom, blastTop);
				KoBlastSpot spot = BlastZoneView.AtVisibleEdge(x, y, side, visLeft, visRight, visBottom, visTop);
				e.Dx = spot.X - x;
				e.Dy = spot.Y - y;
				if (e.Dx != 0f || e.Dy != 0f)
					Moved++;
			}
			_entries[uid] = e;
			dx = e.Dx;
			dy = e.Dy;
			return dx != 0f || dy != 0f;
		}
	}
}
