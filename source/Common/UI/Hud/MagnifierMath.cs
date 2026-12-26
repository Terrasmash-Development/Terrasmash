// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text.Json;
using MeleeTerraria.Common.Configs;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>An RGBA colour of the magnifier (GXColor).</summary>
	public readonly struct MagnifierColor
	{
		public readonly byte R, G, B, A;

		public MagnifierColor(byte r, byte g, byte b, byte a)
		{
			R = r; G = g; B = b; A = a;
		}

		public override string ToString() => $"({R}, {G}, {B}, {A})";
	}

	/// <summary>
	/// Melee's off-screen magnifier (the "lupe" of ifmagnify.c, docs/RENDER_BUGS.md "Encuadre y lupa") as arithmetic: where
	/// the bubble goes, where its arrow points, which part of the world its picture shows and the colour behind the fighter.
	/// The screen-edge mapping is read from magnifier_math.json when a converter could measure it. The bubble's shape is
	/// read from the user's own IfAll file at run time (<see cref="MagnifierModel"/>). A missing edge puts the bubble at
	/// the origin. Float32 arithmetic in the decomp's order. Pure: no Terraria, no FNA.
	/// Units: "screen pixels" are Melee's 640 x 480 CObj screen (fp->x2188, mtb_read_camera screen_pos), y down; "HUD units"
	/// are the z = 0 plane of the HUD camera (ScInfDmg_scene_data's camera, whose 2 * HalfHeight units fill the picture's
	/// height, square), y up.
	/// </summary>
	public static class MagnifierMath
	{
		/// <summary>The bubble rides the rectangle +-EdgeX x +-EdgeY (screen pixels about the centre). Zero when magnifier_math.json has no edges.</summary>
		public static float EdgeX => Mag.EdgeX;
		public static float EdgeY => Mag.EdgeY;
		public static float EdgeSlope => Mag.EdgeSlope;

		/// <summary>The bubble joint's translation, in HUD units per screen pixel. Zero when it was not measured.</summary>
		public static float HudPerPixelX => Mag.HudPerPixelX;
		public static float HudPerPixelY => Mag.HudPerPixelY;

		/// <summary>The screen centre the direction is measured from (half of a viewport the converter read, or 0).</summary>
		public static float ScreenCenterX => Mag.ScreenCenterX;
		public static float ScreenCenterY => Mag.ScreenCenterY;

		/// <summary>The picture camera's half extents, per texel. Zero when it was not measured.</summary>
		public static float OrthoPerTexel => Mag.OrthoPerTexel;

		/// <summary>Divisor of the camera box's target extent. Zero when it was not measured, so the picture extent is 0.</summary>
		public static float CameraBoxDivisor => Mag.CameraBoxDivisor;

		/// <summary>The side of the screen the bubble sits on (ifMagnifyPlayer.state.edge).</summary>
		public enum Edge
		{
			Top = 1,
			Left = 2,
			Bottom = 3,
			Right = 4,
		}

		/// <summary>One bubble: the root joint's translation and the arrow joint's rotation.</summary>
		public struct Bubble
		{
			/// <summary>The bubble's centre, HUD units (y up).</summary>
			public float HudX, HudY;
			/// <summary>The arrow joint's rotation about z: atan2 of the direction to the fighter (screen pixels, y up).</summary>
			public float ArrowRadians;
			public Edge Side;
			/// <summary>Where the fighter is, HUD units (the host placement only): the arrow keeps pointing at it if the bubble slides.</summary>
			public float TargetHudX, TargetHudY;
			public override string ToString() => $"({HudX:F3}, {HudY:F3}) HUD units, arrow {ArrowRadians * 180f / MathF.PI:F1} deg, {Side}";
		}

		/// <summary>
		/// ifMagnify_802FB73C: the point where the ray from the screen centre along (x, y) (screen pixels, y up) leaves the
		/// rectangle +-EdgeX x +-EdgeY, and the side it leaves by.
		/// </summary>
		public static Edge EdgePoint(float x, float y, out float ox, out float oy)
		{
			if (0.0f == x)
			{
				oy = y > 0.0f ? EdgeY : -EdgeY;
				ox = 0.0f;
			}
			else
			{
				float ratio = y / x;
				if (ratio > EdgeSlope || ratio < -EdgeSlope)
				{
					oy = y > 0.0f ? EdgeY : -EdgeY;
					float xc = oy;
					xc = xc * x;
					xc /= y;
					ox = xc < -EdgeX ? -EdgeX : xc > EdgeX ? EdgeX : xc;
				}
				else
				{
					ox = x > 0.0f ? EdgeX : -EdgeX;
					float yc = ox;
					yc = yc * y;
					yc /= x;
					oy = yc < -EdgeY ? -EdgeY : yc > EdgeY ? EdgeY : yc;
				}
			}
			if (ox == -EdgeX)
				return Edge.Left;
			if (ox == EdgeX)
				return Edge.Right;
			if (oy == EdgeY)
				return Edge.Top;
			return Edge.Bottom;
		}

		/// <summary>ifMagnify_802FB8C0: the bubble of a fighter whose camera point is at (screenX, screenY) screen pixels.</summary>
		public static Bubble Place(int screenX, int screenY)
		{
			float dx = screenX - ScreenCenterX;
			float dy = -((float)screenY - ScreenCenterY);
			var b = new Bubble { ArrowRadians = MathF.Atan2(dy, dx) };
			b.Side = EdgePoint(dx, dy, out float ex, out float ey);
			b.HudX = HudPerPixelX * ex;
			b.HudY = HudPerPixelY * ey;
			return b;
		}

		/// <summary>
		/// The picture camera's half extents in Melee units: 0.1 x the picture's texels x target_ext.v.z / 8. The camera looks
		/// at the fighter's camera point (CmSubject.bone_pos) from z = 300, orthographic, with these extents.
		/// </summary>
		public static float OrthoHalf(int texels, float cameraBoxZ)
		{
			if (!(CameraBoxDivisor > 0f))
				return 0f;
			return OrthoPerTexel * texels * (cameraBoxZ / CameraBoxDivisor);
		}

		/// <summary>The stage's camera bounds, offsets included (Stage_GetCamBounds*Offset), Melee units.</summary>
		public struct CamBounds
		{
			public float Left, Right, Top, Bottom;

			public CamBounds(float left, float right, float top, float bottom)
			{
				Left = left; Right = right; Top = top; Bottom = bottom;
			}

			/// <summary>Empty bounds when no stage camera was loaded.</summary>
			public static CamBounds Dummy => default;
		}

		/// <summary>ifMagnify_803F984C: for each (y class * 4 + x class), the four corner colours (indices of the nine).</summary>
        private static readonly byte[][] CornerIds = LoadCorners();
        static byte[][] LoadCorners()
        {
            var ids = new byte[16][];
            for (int i = 0; i < ids.Length; i++) ids[i] = new byte[4];
            if (DiscData.TryJson("hud", "magnifier_math.json", out JsonElement root))
            {
                float[] values = DiscData.Nums(root, "corner_ids");
                if (values != null && values.Length == 64)
                    for (int i = 0; i < values.Length; i++)
                        if (values[i] >= 0 && values[i] <= 8) ids[i / 4][i % 4] = (byte)values[i];
            }
            return ids;
        }

		private static int XClass(float x, in CamBounds b)
			=> x < b.Left ? 0 : x > b.Right ? 3 : x < 0.5f * (b.Left + b.Right) ? 1 : 2;

		private static int YClass(float y, in CamBounds b)
			=> y > b.Top ? 0 : y < b.Bottom ? 3 : y > 0.5f * (b.Top + b.Bottom) ? 1 : 2;

		/// <summary>
		/// ifMagnify_802FBBDC: the colour the picture is erased with, from the fighter's camera point (x, y) against the camera
		/// bounds, blending the stage's nine magnifier colours (grGroundParam 0xB8..0xD8, in that order: the order of the
		/// Ground_801C0604... getters in ifMagnify_803F9828). Null when <paramref name="nine"/> is not nine colours.
		/// </summary>
		public static MagnifierColor? EraseColor(float x, float y, in CamBounds b, MagnifierColor[] nine)
		{
			if (nine == null || nine.Length != 9 || !(b.Right > b.Left) || !(b.Top > b.Bottom))
				return null;
			float left = b.Left, right = b.Right, top = b.Top, bottom = b.Bottom;
			float xBlend, yBlend;
			bool outside = true;
			if (!(x < left) && !(x > right))
				outside = false;
			if (outside)
				xBlend = 0.0f;
			else if (XClass(x, b) - 1 == 0)
				xBlend = 1.0f - ((x - left) / ((0.5f * (left + right)) - left));
			else
				xBlend = 1.0f - ((x - (0.5f * (left + right))) / (right - (0.5f * (left + right))));
			float xInv = 1.0f - xBlend;
			outside = true;
			if (!(y > top) && !(y < bottom))
				outside = false;
			if (outside)
				yBlend = 0.0f;
			else if (YClass(y, b) - 1 == 0)
				yBlend = 1.0f - ((top - y) / -((0.5f * (top + bottom)) - top));
			else
				yBlend = 1.0f - (((0.5f * (top + bottom)) - y) / ((0.5f * (top + bottom)) - bottom));
			float yInv = 1.0f - yBlend;

			byte[] ids = CornerIds[YClass(y, b) * 4 + XClass(x, b)];
			MagnifierColor c0 = nine[ids[0]], c1 = nine[ids[1]], c2 = nine[ids[2]], c3 = nine[ids[3]];
			yBlend = 1.0f - yInv;
			xBlend = 1.0f - xInv;
			float mix0 = xInv * yBlend, mix1 = xBlend * yBlend, mix2 = xBlend * yInv, mix3 = xInv * yInv;
			byte Mix(byte a0, byte a1, byte a2, byte a3) => (byte)((a0 * mix1) + (a1 * mix0) + (a2 * mix2) + (a3 * mix3));
			return new MagnifierColor(Mix(c0.R, c1.R, c2.R, c3.R), Mix(c0.G, c1.G, c2.G, c3.G), Mix(c0.B, c1.B, c2.B, c3.B),
			                          Mix(c0.A, c1.A, c2.A, c3.A));
		}

		/// <summary>
		/// Where a HUD-unit point lands on the surface (pixels, y down): the HUD camera fills the 16:9 view's height with
		/// 2 * <paramref name="halfHeight"/> units, centred on it, square pixels (HudPainter's projection at z = 0).
		/// </summary>
		public static void HudToPixels(float viewX, float viewY, float viewW, float viewH, float halfHeight, float hx, float hy, out float px, out float py)
		{
			if (!(halfHeight > 1e-3f) || !(viewH > 0f))
			{
				px = viewX + viewW * 0.5f;
				py = viewY + viewH * 0.5f;
				return;
			}
			float ppu = viewH / (2f * halfHeight);
			px = viewX + viewW * 0.5f + hx * ppu;
			py = viewY + viewH * 0.5f - hy * ppu;
		}

		// ------------------------------------------------------------------------------------------- when (the render order)

		/// <summary>
		/// The slots whose bubble frame N draws (agent:hud-fix, docs/VERIFY_hud_magnifier.md 2.3). Melee renders its cameras in
		/// priority order (HSD_GObj_80390FC0 walks the GXLinkMax list from its head; GObj_SetupGXLinkMax inserts by ascending
		/// priority): the magnifier camera (ifMagnify_802FC618, priority 0), then the match camera (Camera_Create's fn_800301D0,
		/// priority 2), then the HUD camera (ifAll's fn_802F36B8, priority 8, gxlink_prios 0xD00), which draws the bubbles (GX
		/// link 11, ifMagnify_802FB8C0). The magnifier camera (ifMagnify_802FBBDC) sets is_offscreen from ftLib_IsOffscreen =
		/// fp->x221F_b0, and x221F_b0 is written only in the match camera's pass, AFTER it (ftDrawCommon_80080E18 ->
		/// ftLib_UpdateScreenVisibility, with the match CObj current). So frame N's bubbles are the fighters that were off screen
		/// in frame N-1's picture, drawn at frame N's place (x2188 is rewritten by the match camera before the HUD camera runs)
		/// with frame N's picture. The engine's bits (mtb_read_camera_offscreen: mtbi_render_visibility) apply the magnifier's
		/// test to the x221F_b0 of the SAME step, so frame N shows bits(N-1); and the magnifier camera tests
		/// ftLib_CanBeMagnified at frame N, so a fighter that died in frame N (the Dead states set x221E_b2: ft_0D31.c
		/// setDeadFlags) gets no bubble. Result: the bubble starts and ends one frame after the engine's bit, except at a KO.
		/// </summary>
		public static int ShownBits(int bitsPreviousStep, int canBeMagnifiedNow) => bitsPreviousStep & canBeMagnifiedNow & 0x3F;

		/// <summary>
		/// ftLib_CanBeMagnified for what the host can read: false in the Dead states (ftCo_MS_DeadDown 0 .. DeadUpFallHitCameraIce
		/// 10: setDeadFlags) and in Sleep (11, the flags stay until Rebirth's re-init clears them, fighter.c 759). The other
		/// conditions (invisible, Player_GetMoreFlagsBit4, sandbag, x2229_b3 / x2220_b7) are not readable here and already gate
		/// the engine's bit.
		/// </summary>
		public static bool CanBeMagnified(int actionState) => actionState > 11 || actionState < 0;

		static readonly MagDisc Mag = MagDisc.Load();

		sealed class MagDisc
		{
			public float EdgeSlope;
            public float EdgeX, EdgeY, HudPerPixelX, HudPerPixelY, ScreenCenterX, ScreenCenterY, OrthoPerTexel, CameraBoxDivisor;

			public static MagDisc Load()
			{
				var m = new MagDisc();
				if (!DiscData.TryJson("hud", "magnifier_math.json", out JsonElement root))
					return m;
				m.EdgeSlope = DiscData.Num(root, 0f, "edge_slope");
                m.EdgeX = DiscData.Num(root, 0f, "edge_x");
				m.EdgeY = DiscData.Num(root, 0f, "edge_y");
				m.HudPerPixelX = DiscData.Num(root, 0f, "hud_per_pixel_x");
				m.HudPerPixelY = DiscData.Num(root, 0f, "hud_per_pixel_y");
				m.ScreenCenterX = DiscData.Num(root, 0f, "screen_center_x");
				m.ScreenCenterY = DiscData.Num(root, 0f, "screen_center_y");
				m.OrthoPerTexel = DiscData.Num(root, 0f, "ortho_per_texel");
				m.CameraBoxDivisor = DiscData.Num(root, 0f, "camera_box_divisor");
				return m;
			}
		}
	}
}
