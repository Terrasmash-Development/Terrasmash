// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// Melee's camera, as melee_core.dll leaves it after a step (mtb_read_camera: the CObj eye, interest, fov and aspect, and
	/// the scissor in CObj pixels), turned into the 2D view a Terraria screen can show. Terraria draws its world flat
	/// (orthographic, Y down); Melee looks at the plane z = 0 (where the fighters and the stage are) through a perspective
	/// camera tilted a few degrees. The view kept here is the plane z = 0 seen along the camera's centre column, with one
	/// uniform scale: its centre is the middle of what Melee shows on that column (top and bottom edges of the scissor cut
	/// with z = 0), its height is that cut. Melee's own projection of a point (lbVector_WorldToScreen: C_MTXLookAt with up
	/// (0, 1, 0), MTXPerspective(fov, aspect), GXProject into the scissor) is here too, to measure the difference.
	/// Units: Melee units, Y up. THIS FILE IS TERRARIA-FREE (the synthetic hosts compile it).
	/// </summary>
	public static class MeleeCameraMath
	{
		/// <summary>The 2D view: centre and visible height on z = 0, Melee units (Y up). Valid only if Ok.</summary>
		public struct View
		{
			public bool Ok;
			public double CenterX, CenterY, Height;
			/// <summary>The visible width of z = 0 on the centre row, at the CObj's own aspect (diagnostics).</summary>
			public double Width;
			public override string ToString() => Ok ? $"centre ({CenterX:F3}, {CenterY:F3}) u, height {Height:F3} u" : "invalid";
		}

		/// <summary>A camera basis: eye, and the unit right / up / forward vectors of C_MTXLookAt.</summary>
		private struct Basis
		{
			public double Ex, Ey, Ez, Rx, Ry, Rz, Ux, Uy, Uz, Fx, Fy, Fz, TanHalf, Aspect;
		}

		private static bool MakeBasis(in MeleeCameraNative.MtbCameraState s, out Basis b)
		{
			b = default;
			double ex = s.CobjEyeX, ey = s.CobjEyeY, ez = s.CobjEyeZ;
			double fx = s.CobjInterestX - ex, fy = s.CobjInterestY - ey, fz = s.CobjInterestZ - ez;
			double fl = Math.Sqrt(fx * fx + fy * fy + fz * fz);
			if (!(fl > 1e-6) || !double.IsFinite(fl)) return false;
			fx /= fl; fy /= fl; fz /= fl;
			// right = forward x up(0,1,0); up' = right x forward (C_MTXLookAt's frame)
			double rx = -fz, ry = 0, rz = fx;
			double rl = Math.Sqrt(rx * rx + rz * rz);
			if (!(rl > 1e-6)) return false;
			rx /= rl; rz /= rl;
			double ux = ry * fz - rz * fy, uy = rz * fx - rx * fz, uz = rx * fy - ry * fx;
			double fov = s.CobjFov, asp = s.CobjAspect;
			if (!(fov > 0.01 && fov < 179.9) || !(asp > 0.01) || !double.IsFinite(asp)) return false;
			b = new Basis
			{
				Ex = ex, Ey = ey, Ez = ez, Rx = rx, Ry = ry, Rz = rz, Ux = ux, Uy = uy, Uz = uz, Fx = fx, Fy = fy, Fz = fz,
				TanHalf = Math.Tan(fov * Math.PI / 360.0), Aspect = asp,
			};
			return true;
		}

		private static double ScissorW(in MeleeCameraNative.MtbCameraState s) => s.ScissorRight - s.ScissorLeft;
		private static double ScissorH(in MeleeCameraNative.MtbCameraState s) => s.ScissorBottom - s.ScissorTop;

		/// <summary>
		/// Melee's projection of a world point into CObj pixels (the scissor's frame), as lbVector_WorldToScreen with a
		/// viewport equal to the scissor. False if the camera is unusable or the point is behind the eye.
		/// </summary>
		public static bool Project(in MeleeCameraNative.MtbCameraState s, double x, double y, double z, out double sx, out double sy)
		{
			sx = sy = 0;
			if (!MakeBasis(s, out Basis b) || ScissorW(s) <= 0 || ScissorH(s) <= 0) return false;
			double dx = x - b.Ex, dy = y - b.Ey, dz = z - b.Ez;
			double cx = dx * b.Rx + dy * b.Ry + dz * b.Rz, cy = dx * b.Ux + dy * b.Uy + dz * b.Uz, cz = dx * b.Fx + dy * b.Fy + dz * b.Fz;
			if (!(cz > 0.01)) return false;
			double nx = cx / (cz * b.TanHalf * b.Aspect), ny = cy / (cz * b.TanHalf);
			sx = s.ScissorLeft + (nx * 0.5 + 0.5) * ScissorW(s);
			sy = s.ScissorTop + (0.5 - ny * 0.5) * ScissorH(s);
			return true;
		}

		/// <summary>Where the ray through CObj pixel (px, py) meets z = 0. False if it does not (parallel or behind).</summary>
		public static bool RayToPlane(in MeleeCameraNative.MtbCameraState s, double px, double py, out double x, out double y)
		{
			x = y = 0;
			if (!MakeBasis(s, out Basis b) || ScissorW(s) <= 0 || ScissorH(s) <= 0) return false;
			double nx = ((px - s.ScissorLeft) / ScissorW(s) - 0.5) * 2.0, ny = (0.5 - (py - s.ScissorTop) / ScissorH(s)) * 2.0;
			double vx = nx * b.TanHalf * b.Aspect, vy = ny * b.TanHalf;
			double dx = b.Rx * vx + b.Ux * vy + b.Fx, dy = b.Ry * vx + b.Uy * vy + b.Fy, dz = b.Rz * vx + b.Uz * vy + b.Fz;
			if (!(Math.Abs(dz) > 1e-9)) return false;
			double t = -b.Ez / dz;
			if (!(t > 0) || !double.IsFinite(t)) return false;
			x = b.Ex + t * dx;
			y = b.Ey + t * dy;
			return double.IsFinite(x) && double.IsFinite(y);
		}

		/// <summary>The 2D view of this camera (see the class notes). Needs MTB_CAM_COBJ.</summary>
		public static View ViewOf(in MeleeCameraNative.MtbCameraState s) => ViewOf(s, 0);

		/// <summary>
		/// mode 0: centre = the middle of the top/bottom cut of the centre column, height = that cut;
		/// mode 1: centre = the centre ray's hit on z = 0, height = the local scale there (480 rows / dy per row);
		/// mode 2: centre = the centre ray's hit, height = the top/bottom cut.
		/// </summary>
		public static View ViewOf(in MeleeCameraNative.MtbCameraState s, int mode)
		{
			var v = new View();
			if ((s.Flags & MeleeCameraNative.CamCobj) == 0) return v;
			double midX = (s.ScissorLeft + s.ScissorRight) * 0.5, midY = (s.ScissorTop + s.ScissorBottom) * 0.5;
			if (!RayToPlane(s, midX, s.ScissorTop, out double tx, out double ty)) return v;
			if (!RayToPlane(s, midX, s.ScissorBottom, out double bx, out double by)) return v;
			if (!RayToPlane(s, s.ScissorLeft, midY, out double lx, out double ly)) return v;
			if (!RayToPlane(s, s.ScissorRight, midY, out double rx, out double ry)) return v;
			if (!RayToPlane(s, midX, midY, out double cx, out double cy)) return v;
			if (!RayToPlane(s, midX, midY - 1.0, out double ux, out double uy)) return v;
			if (!RayToPlane(s, midX, midY + 1.0, out double dx, out double dy)) return v;
			double h = ty - by, hl = (uy - dy) * 0.5 * ScissorH(s);
			if (!(h > 1e-3) || !double.IsFinite(h) || !(hl > 1e-3) || !double.IsFinite(hl)) return v;
			v.Ok = true;
			v.CenterX = mode == 0 ? (tx + bx) * 0.5 : cx;
			v.CenterY = mode == 0 ? (ty + by) * 0.5 : cy;
			v.Height = mode == 1 ? hl : h;
			v.Width = rx - lx;
			return v;
		}

		/// <summary>
		/// A point of z = 0 placed in a viewport of <paramref name="vpH"/> pixels height (any width), centred on the view:
		/// pixels from the viewport's centre, Y down. The 2D counterpart of <see cref="Project"/>.
		/// </summary>
		public static void ToViewport(in View v, double vpH, double x, double y, out double dx, out double dy)
		{
			double k = vpH / v.Height;
			dx = (x - v.CenterX) * k;
			dy = -(y - v.CenterY) * k;
		}
	}
}
