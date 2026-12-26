// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>Where the view comes from this frame.</summary>
	public enum CameraSource
	{
		/// <summary>Terraria's own camera: the engine does not own the player, or the fighter is not shown.</summary>
		Terraria = 0,
		/// <summary>Melee's match camera from melee_core.dll (mtb_read_camera), followed anywhere (v2.13) or framed by the arena.</summary>
		Melee = 1,
		/// <summary>No usable Melee camera (a DLL without it, an unusable view): a rigid follow of the engine's feet.</summary>
		EngineFeet = 2,
	}

	/// <summary>The engine camera after one step, with the collision origin of that step (Melee units to world pixels).</summary>
	public struct CameraSnapshot
	{
		public bool Valid;
		public MeleeCameraNative.MtbCameraState State;
		public int OriginPxX, OriginPxY;
		public uint Frame;
		public int Spawn;
	}

	/// <summary>One drawn frame's camera: what Main.screenPosition and the world zoom must be.</summary>
	public struct CameraFrame
	{
		public bool Active;
		public CameraSource Source;
		/// <summary>The world pixel shown at the centre of the 16:9 view.</summary>
		public double CenterX, CenterY;
		/// <summary>Screen pixels per world pixel (Terraria's SpriteViewMatrix.Zoom).</summary>
		public double Zoom;
		/// <summary>The unrounded top-left of the unzoomed screen (Main.screenPosition before Terraria truncates it).</summary>
		public double ScreenX, ScreenY;
		/// <summary>The zoom Melee's camera asks for this frame (also when the Terraria zoom is used).</summary>
		public double MeleeZoom;
		public bool ZoomClamped;
		/// <summary>The zoom was lowered so the fighters Melee counts on screen stay in view (CameraRig.FitZoom).</summary>
		public bool ZoomFitted;
		/// <summary>A boss box was omitted because including it would drop below the caller's zoom floor.</summary>
		public bool BossLeftOut;
		/// <summary>Player boxes still do not fit at the zoom floor. The floor is not lowered to hide that.</summary>
		public bool PlayerOverflow;
		public override string ToString()
			=> $"{Source}: centre ({CenterX:F2}, {CenterY:F2}) px, zoom {Zoom:F3} (Melee {MeleeZoom:F3}{(ZoomFitted ? ", fitted" : "")}{(ZoomClamped ? ", clamped" : "")}), screen ({ScreenX:F2}, {ScreenY:F2})";
	}

	/// <summary>
	/// The camera of docs/RENDER_BUGS.md "Implementacion", Terraria-free so the synthetic hosts run the very code the mod runs.
	/// One source for the camera and the fighter: both come from the engine state after the same step. Melee's camera (its
	/// position, smoothing, quake and, by default, its zoom) is reduced to a flat view by <see cref="MeleeCameraMath.ViewOf"/>
	/// (mode 2: the centre ray's hit on z = 0, the height of the centre column's cut), and that view is placed in the 16:9
	/// viewport: its height fills the viewport's height (Slippi's widescreen keeps the vertical field and widens). Terraria then
	/// truncates screenPosition to whole pixels; the fraction goes back into the world matrix (sub-pixel scrolling), and every
	/// render target of a fighter is centred on the screen's pixel grid (<see cref="Align"/>), so a texel is a pixel.
	/// </summary>
	public static class CameraRig
	{
		/// <summary>Terraria pixels per Melee unit (MeleeUnits.ToPixels; repeated here to stay Terraria-free).</summary>
		public const double PxPerUnit = 3.5;

		/// <summary>Terraria draws its camera 21 px above the feet (DoDraw_UpdateCameraPosition: position.Y + height - 21).</summary>
		public const double TerrariaFeetToCenter = 21.0;

		/// <summary>The largest zoom the Melee camera may ask for (a fighter alone is about 5x on a 1440-pixel-high view).</summary>
		public const double MaxZoom = 12.0;

		/// <summary>The 16:9 viewport (IMeleeMatchSetup.MeleeViewport or WidescreenMath.Viewport16x9), backbuffer pixels.</summary>
		public struct Viewport
		{
			public int X, Y, Width, Height;
			public Viewport(int x, int y, int w, int h) { X = x; Y = y; Width = w; Height = h; }
			public double CenterX => X + Width * 0.5;
			public double CenterY => Y + Height * 0.5;
		}

		/// <summary>The inputs of one frame (all the host reads).</summary>
		public struct Inputs
		{
			/// <summary>The engine owns the local player and the 3D fighter is shown (else Terraria's camera).</summary>
			public bool EngineShown;
			public CameraSnapshot Snapshot;
			/// <summary>The engine's feet in world pixels (EngineDriver's target), for the EngineFeet fallback.</summary>
			public double FeetX, FeetY;
			public int ScreenWidth, ScreenHeight;
			public Viewport View;
			/// <summary>True: Melee's zoom; false: Terraria's own (the exploration option), position still Melee's.</summary>
			public bool MeleeZoom;
			/// <summary>Terraria's zoom for this frame (ForcedMinimumZoom * clamp(GameZoomTarget, 1, 2)) and its minimum.</summary>
			public double TerrariaZoom, MinZoom;
			/// <summary>
			/// The area the fighters Melee counts on screen must stay in (the arena: the 16:9 view; exploring: the whole screen).
			/// Empty (Width 0) = <see cref="View"/>. See <see cref="FitZoom"/>.
			/// </summary>
			public Viewport Visible;
			/// <summary>World-pixel body boxes. Null or empty keeps the subject-point fit.</summary>
			public WorldBox[] Bodies;
			/// <summary>
			/// agent:g6-camera-viewport (R24): true = Melee's own zoom, never lowered by <see cref="FitZoom"/> to keep the fighters
			/// Melee counts on screen inside the view (the native solver's framing is the limit; a fighter that leaves the view gets
			/// the magnifier through the host view, MTB 2.25). False = the old P3-3 fit (DLLs without the host view, where the engine's
			/// 4:3 bit decides and a fighter it counts on screen must not be painted outside).
			/// </summary>
			public bool CanonicalZoom;
		}

		/// <summary>
		/// An axis-aligned body in world pixels (Y down, the same space as <see cref="CameraFrame.CenterX"/>).
		/// A player box is always part of the fit. A boss box is added only when the result stays at or above the zoom floor.
		/// </summary>
		public struct WorldBox
		{
			public double MinX, MinY, MaxX, MaxY;
			public bool Player;
		}

		/// <summary>
		/// Steps the last valid Melee camera of a creation is kept when a step leaves the match camera unusable (MTB_E_CAMERA,
		/// docs/RENDER_BUGS.md "Arreglo (ronda tras la verificacion)", P2-1): half a second, then the EngineFeet fallback.
		/// </summary>
		public const int HoldSteps = 30;

		/// <summary>
		/// The snapshot to use after a step: the fresh one when it is valid; otherwise the last valid one of the SAME creation,
		/// for up to <see cref="HoldSteps"/> steps in a row (so a one-step MTB_E_CAMERA neither moves the view nor eases the zoom
		/// to Terraria's and back); after that the invalid one (the EngineFeet fallback). <paramref name="held"/> counts the
		/// steps held in a row (0 after a valid one).
		/// </summary>
		public static CameraSnapshot Hold(in CameraSnapshot fresh, in CameraSnapshot last, ref int held)
		{
			if (fresh.Valid)
			{
				held = 0;
				return fresh;
			}
			if (last.Valid && last.Spawn == fresh.Spawn && held < HoldSteps)
			{
				held++;
				return last;
			}
			held = HoldSteps;
			return fresh;
		}

		/// <summary>
		/// The largest zoom that keeps every fighter Melee counts on screen (OnscreenMask, its camera point Subject*) inside
		/// <paramref name="visible"/>, with the view centred on (centerX, centerY) world pixels at the 16:9 view's centre
		/// (backbuffer x = view.CenterX + (worldX - centerX) * zoom). +Infinity when nothing limits it. The flat view is not
		/// Melee's perspective (docs/RENDER_BUGS.md, "La vista plana"), so Melee's zoom can leave such a fighter a few dozen pixels
		/// outside; this caps it (P3-3 of docs/VERIFY_camera.md). ForcedMinimumZoom still wins (then the fighter can stay out).
		/// </summary>
		public static double FitZoom(in CameraSnapshot snap, double centerX, double centerY, Viewport view, Viewport visible)
		{
			double fit = double.PositiveInfinity;
			if (visible.Width <= 0 || visible.Height <= 0)
				visible = view;
			var c = snap.State;
			for (int k = 0; k < 4; k++)
			{
				if ((c.OnscreenMask & (1u << k)) == 0)
					continue;
				double sx = k == 0 ? c.Subject0X : k == 1 ? c.Subject1X : k == 2 ? c.Subject2X : c.Subject3X;
				double sy = k == 0 ? c.Subject0Y : k == 1 ? c.Subject1Y : k == 2 ? c.Subject2Y : c.Subject3Y;
				if (!double.IsFinite(sx) || !double.IsFinite(sy))
					continue;
				double dx = snap.OriginPxX + sx * PxPerUnit - centerX, dy = snap.OriginPxY - sy * PxPerUnit - centerY;
				// room on that side of the view's centre, in backbuffer pixels
				double roomX = dx > 0 ? visible.X + visible.Width - view.CenterX : view.CenterX - visible.X;
				double roomY = dy > 0 ? visible.Y + visible.Height - view.CenterY : view.CenterY - visible.Y;
				if (Math.Abs(dx) > 1e-6 && roomX > 0) fit = Math.Min(fit, roomX / Math.Abs(dx));
				if (Math.Abs(dy) > 1e-6 && roomY > 0) fit = Math.Min(fit, roomY / Math.Abs(dy));
			}
			return fit;
		}

		/// <summary>
		/// Subject points plus body corners. Player corners are always included. Boss corners are included only when the
		/// zoom that contains them is still at least <paramref name="minZoom"/>. Otherwise the boss is left out and the
		/// player fit is kept. The returned zoom is not raised to the floor; the caller clamps, and an infeasible player
		/// pair stays infeasible. Null <paramref name="bodies"/> matches the subject-point <see cref="FitZoom(in CameraSnapshot, double, double, Viewport, Viewport)"/>.
		/// </summary>
		public static double FitZoom(in CameraSnapshot snap, double centerX, double centerY, Viewport view, Viewport visible,
			WorldBox[] bodies, double minZoom, out bool bossLeftOut, out bool playerOverflow)
		{
			bossLeftOut = false;
			playerOverflow = false;
			if (visible.Width <= 0 || visible.Height <= 0)
				visible = view;
			double players = FitZoom(snap, centerX, centerY, view, visible);
			if (bodies != null)
			{
				for (int i = 0; i < bodies.Length; i++)
				{
					if (!bodies[i].Player) continue;
					ConsiderBox(bodies[i], centerX, centerY, view, visible, ref players);
				}
			}
			double chosen = players;
			if (bodies != null)
			{
				double withBoss = players;
				bool anyBoss = false;
				for (int i = 0; i < bodies.Length; i++)
				{
					if (bodies[i].Player) continue;
					anyBoss = true;
					ConsiderBox(bodies[i], centerX, centerY, view, visible, ref withBoss);
				}
				if (anyBoss)
				{
					if (withBoss >= minZoom)
						chosen = withBoss;
					else
					{
						bossLeftOut = true;
						chosen = players;
					}
				}
			}
			playerOverflow = double.IsFinite(players) && players < minZoom;
			return chosen;
		}

		private static void ConsiderBox(in WorldBox box, double centerX, double centerY, Viewport view, Viewport visible, ref double fit)
		{
			if (!double.IsFinite(box.MinX) || !double.IsFinite(box.MinY) || !double.IsFinite(box.MaxX) || !double.IsFinite(box.MaxY))
				return;
			ConsiderPoint(box.MinX, box.MinY, centerX, centerY, view, visible, ref fit);
			ConsiderPoint(box.MinX, box.MaxY, centerX, centerY, view, visible, ref fit);
			ConsiderPoint(box.MaxX, box.MinY, centerX, centerY, view, visible, ref fit);
			ConsiderPoint(box.MaxX, box.MaxY, centerX, centerY, view, visible, ref fit);
		}

		private static void ConsiderPoint(double worldX, double worldY, double centerX, double centerY, Viewport view, Viewport visible, ref double fit)
		{
			double dx = worldX - centerX, dy = worldY - centerY;
			double roomX = dx > 0 ? visible.X + visible.Width - view.CenterX : view.CenterX - visible.X;
			double roomY = dy > 0 ? visible.Y + visible.Height - view.CenterY : view.CenterY - visible.Y;
			if (Math.Abs(dx) > 1e-6 && roomX > 0) fit = Math.Min(fit, roomX / Math.Abs(dx));
			if (Math.Abs(dy) > 1e-6 && roomY > 0) fit = Math.Min(fit, roomY / Math.Abs(dy));
		}

		/// <summary>The zoom a Melee-camera frame asks for: Melee's own, or Terraria's but never closer than Melee's.</summary>
		public static double AskedZoom(bool meleeZoomOption, double meleeZoom, double terrariaZoom)
			=> meleeZoomOption ? meleeZoom : Math.Min(Finite(terrariaZoom, 1.0), meleeZoom);

		/// <summary>
		/// <paramref name="zoom"/> inside what the screen can show: Terraria's minimum and <see cref="MaxZoom"/>. The camera-limit KO
		/// needs the same limits for the picture the camera is heading to (CameraLimitSystem): under the minimum, a 720p window never
		/// widens as far as Melee's framing asks.
		/// </summary>
		public static double ClampZoom(double zoom, double minZoom)
		{
			minZoom = Math.Max(Finite(minZoom, 1.0), 0.05);
			if (!(zoom >= minZoom)) return minZoom;
			return zoom > MaxZoom ? MaxZoom : zoom;
		}

		/// <summary>The frame's camera, or an inactive frame (Terraria's camera). Pure: same inputs, same frame.</summary>
		public static CameraFrame Compute(in Inputs i)
		{
			var f = new CameraFrame();
			if (!i.EngineShown || i.ScreenWidth <= 0 || i.ScreenHeight <= 0 || i.View.Width <= 0 || i.View.Height <= 0)
				return f;
			double terrariaZoom = Finite(i.TerrariaZoom, 1.0), minZoom = Math.Max(Finite(i.MinZoom, 1.0), 0.05);
			MeleeCameraMath.View v = default;
			if (i.Snapshot.Valid)
				v = MeleeCameraMath.ViewOf(i.Snapshot.State, 2);
			if (v.Ok)
			{
				f.Source = CameraSource.Melee;
				f.CenterX = i.Snapshot.OriginPxX + v.CenterX * PxPerUnit;
				f.CenterY = i.Snapshot.OriginPxY - v.CenterY * PxPerUnit;
				f.MeleeZoom = i.View.Height / (v.Height * PxPerUnit);
			}
			else
			{
				if (!double.IsFinite(i.FeetX) || !double.IsFinite(i.FeetY))
					return f;
				f.Source = CameraSource.EngineFeet;
				f.CenterX = i.FeetX;
				f.CenterY = i.FeetY - TerrariaFeetToCenter;
				f.MeleeZoom = terrariaZoom;
			}
			// "Terraria (zoomed out)": never closer than Melee's own zoom (P3-2 of docs/VERIFY_camera.md: with Terraria's zoom slider
			// up, fighters far apart left the screen with the magnifier off)
			double z = f.Source != CameraSource.Melee ? terrariaZoom : AskedZoom(i.MeleeZoom, f.MeleeZoom, terrariaZoom);
			if (f.Source == CameraSource.Melee && !i.CanonicalZoom)
			{
				double fit = FitZoom(i.Snapshot, f.CenterX, f.CenterY, i.View, i.Visible, i.Bodies, minZoom, out bool bossLeft, out bool overflow);
				f.BossLeftOut = bossLeft;
				f.PlayerOverflow = overflow;
				if (fit < z) { z = fit; f.ZoomFitted = true; }
			}
			double shown = ClampZoom(z, minZoom);
			if (shown != z) { z = shown; f.ZoomClamped = true; }
			if (!double.IsFinite(f.CenterX) || !double.IsFinite(f.CenterY))
				return default;
			f.Zoom = z;
			// Terraria zooms about the screen's centre: the world point at backbuffer pixel q is screen + W/2 + (q - W/2) / zoom.
			f.ScreenX = f.CenterX - i.ScreenWidth * 0.5 - (i.View.CenterX - i.ScreenWidth * 0.5) / z;
			f.ScreenY = f.CenterY - i.ScreenHeight * 0.5 - (i.View.CenterY - i.ScreenHeight * 0.5) / z;
			f.Active = true;
			return f;
		}

		/// <summary>The same frame with another zoom (the eased one): the centre stays, the screen position follows.</summary>
		public static CameraFrame WithZoom(CameraFrame f, double zoom, int screenWidth, int screenHeight, Viewport view)
		{
			if (!f.Active || !(zoom > 0.0) || !double.IsFinite(zoom))
				return f;
			f.Zoom = zoom;
			f.ScreenX = f.CenterX - screenWidth * 0.5 - (view.CenterX - screenWidth * 0.5) / zoom;
			f.ScreenY = f.CenterY - screenHeight * 0.5 - (view.CenterY - screenHeight * 0.5) / zoom;
			return f;
		}

		/// <summary>Moves an unusable camera with the feet, then eases its centre into the feet fallback. Valid play is unchanged.</summary>
		public sealed class Recovery
		{
			private CameraFrame _last;
			private double _feetX, _feetY, _offsetX, _offsetY;
			private int _spawn = -1, _left;
			private uint _tick;

			public void Reset() { _last = default; _spawn = -1; _left = 0; }

			public CameraFrame Update(CameraFrame f, in Inputs i, int held, uint tick)
			{
				if (!f.Active || !double.IsFinite(i.FeetX) || !double.IsFinite(i.FeetY)) { Reset(); return f; }
				if (_spawn != i.Snapshot.Spawn) { Reset(); _spawn = i.Snapshot.Spawn; }
				if (held > 0 && _last.Active)
				{
					if (f.Source == CameraSource.Melee)
					{
						f.CenterX = _last.CenterX + i.FeetX - _feetX;
						f.CenterY = _last.CenterY + i.FeetY - _feetY;
						_left = 0;
					}
					else if (f.Source == CameraSource.EngineFeet)
					{
						if (_last.Source == CameraSource.Melee)
						{
							_offsetX = _last.CenterX + i.FeetX - _feetX - f.CenterX;
							_offsetY = _last.CenterY + i.FeetY - _feetY - f.CenterY;
							_left = ZoomEase.Ticks;
							_tick = tick;
						}
						while (_left > 0 && _tick != tick)
						{
							_tick++; _left--;
							_offsetX *= 1.0 - ZoomEase.Rate;
							_offsetY *= 1.0 - ZoomEase.Rate;
						}
						if (_left > 0) { f.CenterX += _offsetX; f.CenterY += _offsetY; }
					}
					// No player box: keep the feet inside. A player box keeps every corner of that body inside.
					// A boss box is not an argument of this clamp, so a distant boss stays outside.
					if (!TryPlayerBox(i.Bodies, out WorldBox body))
					{
						f.CenterX = Math.Clamp(f.CenterX, i.FeetX - (i.View.Width * 0.5 - 1) / f.Zoom, i.FeetX + (i.View.Width * 0.5 - 1) / f.Zoom);
						f.CenterY = Math.Clamp(f.CenterY, i.FeetY - (i.View.Height * 0.5 - 1) / f.Zoom, i.FeetY + (i.View.Height * 0.5 - 1) / f.Zoom);
					}
					else
					{
						ContainAxis(ref f.CenterX, body.MinX, body.MaxX, i.View.CenterX - i.View.X - 1, i.View.X + i.View.Width - i.View.CenterX - 1, f.Zoom, ref f.PlayerOverflow);
						ContainAxis(ref f.CenterY, body.MinY, body.MaxY, i.View.CenterY - i.View.Y - 1, i.View.Y + i.View.Height - i.View.CenterY - 1, f.Zoom, ref f.PlayerOverflow);
					}
					f = WithZoom(f, f.Zoom, i.ScreenWidth, i.ScreenHeight, i.View);
				}
				else _left = 0;
				_last = f; _feetX = i.FeetX; _feetY = i.FeetY;
				return f;
			}
		}

		/// <summary>
		/// The zoom shown on screen. It follows its target exactly, except for <see cref="Ticks"/> update ticks after the camera
		/// source changes (Melee's camera and Terraria's, e.g. a mount): then it moves a quarter of the way per tick, so the two
		/// zooms (about 5x and 1-2x) do not pop. Melee's own smoothing is never added to.
		/// </summary>
		public sealed class ZoomEase
		{
			public const int Ticks = 20;
			public const double Rate = 0.25;
			public double Shown = -1;
			public CameraSource Source;
			private int _left;
			private uint _tick;

			/// <summary>True while easing (the shown zoom is not the target yet).</summary>
			public bool Easing => _left > 0;

			public void Reset()
			{
				Shown = -1;
				Source = CameraSource.Terraria;
				_left = 0;
			}

			public double Update(CameraSource source, double target, uint tick)
			{
				if (!(Shown > 0) || !double.IsFinite(Shown))
					Shown = target;
				if (source != Source)
				{
					Source = source;
					_left = Ticks;
					_tick = tick;
				}
				if (_left <= 0)
					return Shown = target;
				while (_tick != tick && _left > 0)
				{
					_tick++;
					_left--;
					Shown += (target - Shown) * Rate;
				}
				if (_left == 0 || Math.Abs(target - Shown) <= target * 0.002)
				{
					_left = 0;
					Shown = target;
				}
				return Shown;
			}
		}

		/// <summary>What Terraria makes of a screen position: DoDraw_UpdateCameraPosition's (int) truncation (conv.i4).</summary>
		public static double Truncate(double s) => (int)s;

		/// <summary>
		/// Terraria moved the screen on this axis after the camera asked for it (ClampScreenPositionToWorld at a world edge, or another mod).
		/// The asked position reaches Terraria as a float: far from x = 0 a fraction near 1 rounds up to the next whole pixel (78408.9985 ->
		/// 78409), so the comparison is with what that float truncates to. Against the double it read as a clamp, and one draw of the arena
		/// was dragged after a fighter that was out of the picture.
		/// </summary>
		public static bool ScreenMoved(double asked, double final) => Math.Abs(final - Truncate((float)asked)) >= 1.0; // cam-float-ask

		/// <summary>
		/// The fraction of the camera that Terraria's truncation dropped, for the world matrix: in (-1, 1) (negative when the
		/// screen position is negative: (int) truncates towards zero), or 0 when the final position is a whole pixel or more
		/// away from the asked one (ClampScreenPositionToWorld moved it at a world edge, or another mod did).
		/// </summary>
		public static double SubPixel(double asked, double final)
		{
			double d = asked - final;
			return d > -1.0 && d < 1.0 ? d : 0.0;
		}

		/// <summary>The backbuffer pixel of a world pixel with this camera (zoom about the screen centre, the sub-pixel shift).</summary>
		public static double ToScreen(double world, double screenInt, double subPixel, double zoom, int screenSize)
			=> (world - screenInt - subPixel) * zoom - screenSize * 0.5 * (zoom - 1.0);

		/// <summary>
		/// Screen position that puts <paramref name="world"/> on backbuffer pixel <paramref name="pixel"/> at this zoom.
		/// Zoom is not an output: the caller keeps it.
		/// </summary>
		public static double ScreenForPixel(double world, double pixel, double zoom, int screenSize)
			=> world - screenSize * 0.5 - (pixel - screenSize * 0.5) / zoom;

		/// <summary>
		/// After the world clamp, move the screen (not the zoom) so the fighter body stays in the final viewport.
		/// A body wider than the view is centred and <paramref name="overflow"/> is set. An edge that would land on
		/// pixel 0 is pinned to pixel 1, and an edge past the far side is pinned to size-1. Bosses are not arguments.
		/// </summary>
		public static double KeepBodyOnScreen(double screen, double zoom, double bodyMin, double bodyMax, int screenSize, out bool relaxed, out bool overflow)
			=> KeepBodyOnScreen(screen, zoom, bodyMin, bodyMax, screenSize, 1, screenSize - 1, out relaxed, out overflow);

		/// <summary>
		/// The same, keeping the body between backbuffer pixels <paramref name="lo"/> and <paramref name="hi"/> (agent:g6-camera-viewport
		/// B6: the game area's edges when the picture has bars, so the body is never pinned under a bar).
		/// </summary>
		public static double KeepBodyOnScreen(double screen, double zoom, double bodyMin, double bodyMax, int screenSize, double lo, double hi, out bool relaxed, out bool overflow)
		{
			relaxed = false;
			overflow = false;
			if (!(zoom > 0) || !double.IsFinite(zoom) || !double.IsFinite(screen) || screenSize <= 1
				|| !double.IsFinite(bodyMin) || !double.IsFinite(bodyMax) || bodyMax < bodyMin
				|| !double.IsFinite(lo) || !double.IsFinite(hi) || hi <= lo)
				return screen;
			double visibleWorld = (hi - lo) / zoom;
			double next = screen;
			if (bodyMax - bodyMin > visibleWorld + 1e-4)
			{
				overflow = true;
				next = ScreenForPixel((bodyMin + bodyMax) * 0.5, (lo + hi) * 0.5, zoom, screenSize);
			}
			else
			{
				double minPx = ToScreen(bodyMin, screen, 0, zoom, screenSize);
				double maxPx = ToScreen(bodyMax, screen, 0, zoom, screenSize);
				if (minPx < lo)
					next = ScreenForPixel(bodyMin, lo, zoom, screenSize);
				else if (maxPx > hi)
					next = ScreenForPixel(bodyMax, hi, zoom, screenSize);
				// DoDraw truncates screenPosition toward zero. A negative value becomes less negative and the body
				// slides off the left edge again, so walk at most a pixel until the truncated position holds the body.
				for (int step = 0; step < 3; step++)
				{
					double shownMin = ToScreen(bodyMin, Truncate(next), 0, zoom, screenSize);
					double shownMax = ToScreen(bodyMax, Truncate(next), 0, zoom, screenSize);
					if (shownMin >= lo && shownMax <= hi) break;
					if (shownMin < lo) next -= 1;
					else if (shownMax > hi) next += 1;
				}
			}
			relaxed = Math.Abs(next - screen) > 1e-3;
			return next;
		}

		private static bool TryPlayerBox(WorldBox[] bodies, out WorldBox box)
		{
			box = default;
			if (bodies == null) return false;
			for (int i = 0; i < bodies.Length; i++)
			{
				if (!bodies[i].Player) continue;
				if (!double.IsFinite(bodies[i].MinX) || !double.IsFinite(bodies[i].MaxX) || bodies[i].MaxX < bodies[i].MinX)
					continue;
				box = bodies[i];
				return true;
			}
			return false;
		}

		/// <summary>
		/// The centre must sit in [bodyMax - farRoom/zoom, bodyMin + nearRoom/zoom] so both edges stay in the view.
		/// An inverted interval means the body is larger than the view: centre it and record the overflow.
		/// </summary>
		private static void ContainAxis(ref double center, double bodyMin, double bodyMax, double nearRoom, double farRoom, double zoom, ref bool overflow)
		{
			if (!(zoom > 0) || !double.IsFinite(zoom)) return;
			double lo = bodyMax - farRoom / zoom;
			double hi = bodyMin + nearRoom / zoom;
			if (lo <= hi)
				center = Math.Clamp(center, lo, hi);
			else
			{
				center = (bodyMin + bodyMax) * 0.5;
				overflow = true;
			}
		}

		/// <summary>
		/// The world centre (pixels) of a render target of <paramref name="rtSize"/> texels drawn at scale 1/zoom with its
		/// origin at its middle (FighterDrawLayer), moved by less than half a screen pixel so that its first texel lands
		/// exactly on a backbuffer pixel: then the texels map one to one onto pixels and nothing is resampled. The fighter
		/// inside is rendered around this centre, so its geometry stays where the engine put it.
		/// </summary>
		public static double Align(double worldCenter, double screenPos, double zoom, int screenSize, int rtSize)
		{
			if (!(zoom > 0.0) || !double.IsFinite(worldCenter) || !double.IsFinite(screenPos))
				return worldCenter;
			double k = screenSize * 0.5 * (zoom - 1.0) + rtSize * 0.5;
			double first = (worldCenter - screenPos) * zoom - k;
			return screenPos + (Math.Round(first) + k) / zoom;
		}

		private static double Finite(double v, double fallback) => double.IsFinite(v) && v > 0 ? v : fallback;
	}
}
