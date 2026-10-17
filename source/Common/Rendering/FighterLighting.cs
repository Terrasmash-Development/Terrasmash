// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using MeleeTerraria.Common.Configs;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// The lights one view is drawn with. Melee's two-light rig (ambient + key) is always there; with world light it is
	/// tinted by Terraria's light, and part of the key turns into a FILL that comes from the side the world light comes
	/// from. Directions are where the light TRAVELS (BasicEffect), in Melee space: +X right, +Y up, camera looking down -Z.
	/// </summary>
	public struct LightRig
	{
		public Vector3 Ambient, Key, KeyDir, Fill, FillDir;
		/// <summary>Share of the key that became the world fill (0 = Melee's key only).</summary>
		public float T;
		public EngineConfig.LightingKind Mode;

		public void ApplyTo(BasicEffect fx)
		{
			fx.AmbientLightColor = Ambient;
			fx.DirectionalLight0.Enabled = true;
			fx.DirectionalLight0.Direction = KeyDir;
			fx.DirectionalLight0.DiffuseColor = Key;
			fx.DirectionalLight0.SpecularColor = Vector3.Zero;
			bool fill = Fill.X + Fill.Y + Fill.Z > 1e-4f;
			fx.DirectionalLight1.Enabled = fill;
			if (fill)
			{
				fx.DirectionalLight1.Direction = FillDir;
				fx.DirectionalLight1.DiffuseColor = Fill;
				fx.DirectionalLight1.SpecularColor = Vector3.Zero;
			}
			fx.DirectionalLight2.Enabled = false;
		}

		public string Describe() => string.Format(CultureInfo.InvariantCulture,
			"light {0}: ambient ({1:F3},{2:F3},{3:F3}) key ({4:F3},{5:F3},{6:F3}) fill ({7:F3},{8:F3},{9:F3}) dir ({10:F2},{11:F2},{12:F2}) t {13:F2}",
			Mode, Ambient.X, Ambient.Y, Ambient.Z, Key.X, Key.Y, Key.Z, Fill.X, Fill.Y, Fill.Z, FillDir.X, FillDir.Y, FillDir.Z, T);
	}

	/// <summary>
	/// World light for the fighters (docs/RENDERER_3D.md, lighting section).
	///
	/// Terraria's light map is read around the fighter (centre, left, right, above, below; bilinear between tiles so a
	/// walking fighter does not step from tile to tile) every drawn frame, whatever the mode, and smoothed in time.
	/// - Melee: Melee's fixed rig (ambient 0.45 + key 0.75 from the upper left), as before: the world never shows.
	/// - Terraria: the same rig multiplied by the mean world light; the share of the key given by the left/right and
	///   up/down contrast turns into a fill from the brighter side, with that side's colour (a torch on the left lights
	///   the left side, in the torch's colour). Uniform light (noon outdoors, ~1.0 everywhere) gives exactly the Melee rig.
	/// - Mixed: Terraria, with the mean lifted to a minimum luminance (EngineConfig.MinBrightness), keeping its hue, so
	///   the fighter never disappears in total darkness.
	/// Only Lighting.GetColor is read: the engine is never touched.
	/// </summary>
	public static class FighterLighting
	{
		/// <summary>Melee's fixed rig (RENDERER_3D.md A4): the Melee mode, and the shape every mode keeps.</summary>
		public const float MeleeAmbient = 0.45f, MeleeKey = 0.75f;
		public static readonly Vector3 MeleeKeyDir = Vector3.Normalize(new Vector3(0.5f, -0.6f, -0.6f));

		/// <summary>Time constant of the smoothing: a step in the light is 90 % there after ~0.23 s.</summary>
		public const float SmoothSeconds = 0.10f;
		/// <summary>A gap longer than this (first frame, a pause, a menu) snaps to the new light instead of fading.</summary>
		public const float SnapSeconds = 0.5f;
		/// <summary>The world fill comes from the SIDE of the gradient (unit vector in X/Y) and enters the screen this much,
		/// so faces looking at the camera still catch some of it. Lab pass 1 had it proportional to the gradient: a torch
		/// on the left gave a fill 96 % frontal, and the left side did not read.</summary>
		private const float FrontZ = 0.5f;
		/// <summary>Relative contrast -> share of the key that becomes the fill. Terraria's light is soft (0.91 per tile in
		/// air) and GetColor saturates at 1, so the contrast across a fighter is small.</summary>
		private const float GradientGain = 2.5f;
		/// <summary>Added to the denominators of the contrast: in near darkness, noise of 0.01 must not read as a side light.</summary>
		private const float ContrastEps = 0.15f;
		/// <summary>Side samples at least 3 tiles from the centre (the light map is per tile); vertical at least 1.</summary>
		private const float MinSpanXPx = 48f, MinSpanYPx = 16f;

		public sealed class State
		{
			public bool Init;
			public Vector3 Mean, Side;
			public Vector2 Grad;
			public long LastTs;
			/// <summary>Last raw samples (oracle).</summary>
			public Vector3 C, L, R, U, D;

			public string Samples() => string.Format(CultureInfo.InvariantCulture,
				"samples C({0:F2},{1:F2},{2:F2}) L({3:F2},{4:F2},{5:F2}) R({6:F2},{7:F2},{8:F2}) U({9:F2},{10:F2},{11:F2}) D({12:F2},{13:F2},{14:F2}) grad ({15:F2},{16:F2})",
				C.X, C.Y, C.Z, L.X, L.Y, L.Z, R.X, R.Y, R.Z, U.X, U.Y, U.Z, D.X, D.Y, D.Z, Grad.X, Grad.Y);
		}

		private static float Lum(Vector3 c) => 0.299f * c.X + 0.587f * c.Y + 0.114f * c.Z;

		private static float Max3(Vector3 c) => MathF.Max(c.X, MathF.Max(c.Y, c.Z));

		private static Vector3 Cell(int x, int y)
		{
			x = Math.Clamp(x, 0, Main.maxTilesX - 1);
			y = Math.Clamp(y, 0, Main.maxTilesY - 1);
			return Lighting.GetColor(x, y).ToVector3();
		}

		/// <summary>Terraria's light at a world pixel (Y down), bilinear over the per-tile light map.</summary>
		public static Vector3 LightAt(Vector2 world)
		{
			float fx = world.X / 16f - 0.5f, fy = world.Y / 16f - 0.5f;
			int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
			float tx = fx - x0, ty = fy - y0;
			Vector3 a = Cell(x0, y0), b = Cell(x0 + 1, y0), c = Cell(x0, y0 + 1), d = Cell(x0 + 1, y0 + 1);
			return Vector3.Lerp(Vector3.Lerp(a, b, tx), Vector3.Lerp(c, d, tx), ty);
		}

		/// <summary>
		/// Samples the world light around a fighter (centre in world pixels, half extents in pixels) and folds it into the
		/// state. smooth = false snaps (items that fly away have no history).
		/// </summary>
		public static void Update(State s, Vector2 center, float halfW, float halfH, long nowTs, bool smooth = true)
		{
			float hx = MathF.Max(halfW, MinSpanXPx), hy = MathF.Max(halfH * 0.8f, MinSpanYPx);
			Vector3 c = LightAt(center);
			Vector3 l = LightAt(center - new Vector2(hx, 0f)), r = LightAt(center + new Vector2(hx, 0f));
			Vector3 u = LightAt(center - new Vector2(0f, hy)), d = LightAt(center + new Vector2(0f, hy));
			s.C = c; s.L = l; s.R = r; s.U = u; s.D = d;
			Vector3 mean = (c + l + r + u + d) / 5f;
			// Contrast on the brightest channel, not on luminance: a blue torch is bright in B and nearly black in
			// luminance (lab pass 1: 0.08 of contrast with the torch three tiles away).
			float ll = Max3(l), lr = Max3(r), lu = Max3(u), ld = Max3(d);
			// Relative contrast in Melee space (+Y up): a torch on the left gives g.X < 0 in a dark room as in a lit one.
			var g = new Vector2((lr - ll) / (lr + ll + ContrastEps), (lu - ld) / (lu + ld + ContrastEps));
			float wx = MathF.Abs(g.X), wy = MathF.Abs(g.Y);
			Vector3 side = wx + wy > 1e-4f ? ((g.X > 0f ? r : l) * wx + (g.Y > 0f ? u : d) * wy) / (wx + wy) : mean;

			double dt = s.LastTs == 0 ? double.MaxValue : (nowTs - s.LastTs) / (double)Stopwatch.Frequency;
			s.LastTs = nowTs;
			if (!s.Init || !smooth || dt > SnapSeconds)
			{
				s.Init = true;
				s.Mean = mean; s.Side = side; s.Grad = g;
				return;
			}
			float a = 1f - MathF.Exp(-(float)Math.Max(dt, 0.0) / SmoothSeconds);
			s.Mean += (mean - s.Mean) * a;
			s.Side += (side - s.Side) * a;
			s.Grad += (g - s.Grad) * a;
		}

		/// <summary>Mixed: lifts a light to at least <paramref name="floor"/> of luminance, keeping its hue.</summary>
		public static Vector3 Floor(Vector3 c, float floor)
		{
			float lift = floor - Lum(c);
			return lift > 0f ? Vector3.Clamp(c + new Vector3(lift), Vector3.Zero, Vector3.One) : c;
		}

		public static LightRig Rig(State s, EngineConfig.LightingKind mode, float floor)
		{
			var rig = new LightRig { Mode = mode, KeyDir = MeleeKeyDir, FillDir = new Vector3(0f, 0f, -1f) };
			if (mode == EngineConfig.LightingKind.Melee || s == null || !s.Init)
			{
				rig.Ambient = new Vector3(MeleeAmbient);
				rig.Key = new Vector3(MeleeKey);
				return rig;
			}
			Vector3 a = mode == EngineConfig.LightingKind.Mixed ? Floor(s.Mean, floor) : s.Mean;
			float t = Math.Clamp(s.Grad.Length() * GradientGain, 0f, 1f);
			rig.T = t;
			rig.Ambient = MeleeAmbient * a;
			rig.Key = MeleeKey * (1f - t) * a;
			// The fill keeps the world's own colour (a dim blue torch stays blue): it is not floored.
			rig.Fill = MeleeKey * t * s.Side;
			float gl = s.Grad.Length();
			if (t > 0f && gl > 1e-5f)
				rig.FillDir = Vector3.Normalize(new Vector3(-s.Grad.X / gl, -s.Grad.Y / gl, -FrontZ));
			return rig;
		}

		/// <summary>
		/// Melee's fixed rig with no Terraria sample. Same numbers as the Melee branch of <see cref="Rig"/>.
		/// The classified projectile pass uses this so a dark cave does not dim a beam or energy ball.
		/// </summary>
		public static LightRig MeleeFixedRig()
		{
			return new LightRig
			{
				Mode = EngineConfig.LightingKind.Melee,
				KeyDir = MeleeKeyDir,
				FillDir = new Vector3(0f, 0f, -1f),
				Ambient = new Vector3(MeleeAmbient),
				Key = new Vector3(MeleeKey),
			};
		}

		/// <summary>A 2D image has no normals: it takes the (floored) mean world light as a tint (unused since the sprite-sheet fighter was retired).</summary>
		public static Color SheetTint(State s, EngineConfig.LightingKind mode, float floor)
		{
			if (mode == EngineConfig.LightingKind.Melee || s == null || !s.Init)
				return Color.White;
			Vector3 a = mode == EngineConfig.LightingKind.Mixed ? Floor(s.Mean, floor) : s.Mean;
			return new Color(a);
		}
	}
}
