// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text.Json;
using MeleeTerraria.Common.Configs;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>An axis-aligned box in CSS units (+Y up). Hit tests are strict (&gt; and &lt;), the way the screen tests them.</summary>
	public readonly struct CssBox
	{
		public readonly float Left, Right, Top, Bottom;

		public CssBox(float left, float right, float top, float bottom)
		{
			Left = left;
			Right = right;
			Top = top;
			Bottom = bottom;
		}

		public float Width => Right - Left;
		public float Height => Top - Bottom;
		public float CenterX => (Left + Right) * 0.5f;
		public float CenterY => (Top + Bottom) * 0.5f;

		public bool Contains(float x, float y) => x > Left && x < Right && y < Top && y > Bottom;

		public CssBox Offset(float dx, float dy) => new(Left + dx, Right + dx, Top + dy, Bottom + dy);

		public override string ToString() => $"x {Left}..{Right} y {Bottom}..{Top}";
	}

	/// <summary>
	/// Where things are on the character select screen, in the screen's own units (+X right, +Y up, z = 0).
	/// The camera, the panels, the hand and the icon boxes are read from css_geometry.json, which tools/css_convert
	/// writes beside the pictures from the player's own files. A missing file leaves every measurement at 0: hit
	/// tests miss, the stick does not move the cursor, and one first-run notice is shown. The CPU level formula
	/// (0.8 * travel + 0.5, notch 1.25, travel 10) is this mod's reading of that control and stays here.
	/// 16:9 is the public widescreen aspect. Terraria-free.
	/// </summary>
	public static class CssGeometry
	{
		public const float WideAspect = 16f / 9f;

		public static float CameraDistance => G.CameraDistance;
		public static float FovYDegrees => G.FovY;
		public static float NativeAspect => G.Aspect;

		/// <summary>Half the visible height at z = 0. Zero when the camera JSON is missing, so a view does not divide by it.</summary>
		public static float HalfHeight
		{
			get
			{
				float d = CameraDistance, fov = FovYDegrees;
				if (!(d > 0f) || !(fov > 0f))
					return 0f;
				return (float)(d * Math.Tan(fov * 0.5 * Math.PI / 180.0));
			}
		}

		public static float NativeHalfWidth => HalfHeight * NativeAspect;

		public static float WideHalfWidth => HalfHeight * WideAspect;

		public static float DepthScale(float z)
		{
			float d = CameraDistance;
			if (!(d > 1e-3f))
				return 1f;
			float den = d - z;
			return den > 1e-3f ? d / den : 1f;
		}

		public static float CursorMinX => G.CursorMinX;
		public static float CursorMaxX => G.CursorMaxX;
		public static float CursorMinY => G.CursorMinY;
		public static float CursorMaxY => G.CursorMaxY;
		public static float CursorSpeed => G.CursorSpeed;
		public static float CursorDeadZoneSq => G.CursorDeadzone;
		public static float CursorStartY => G.CursorStartY;
		public static float CursorStartX(int port) => G.CursorStep * port + G.CursorBase;

		public static float HeldTokenDx => G.HeldDx;
		public static float HeldTokenDy => G.HeldDy;
		public static float PlacedTokenDx => G.PlacedDx;
		public static float PlacedTokenDy => G.PlacedDy;
		public static float TokenReturnY => G.TokenReturnY;
		public static float FingertipDx => G.FingertipDx;
		public static float FingertipDy => G.FingertipDy;

		/// <summary>Missing JSON never treats a tap of B as "leave" (the hold length is not in the measured file).</summary>
		public static int BackHoldFrames => G.HasBackHold ? G.BackHold : int.MaxValue;

		public static bool OnBack(float x, float y) => G.HasBack && x > G.BackX && y > G.BackY;
		public static bool OnModeName(float x, float y) => G.HasMode && x < G.ModeX && y > G.ModeY;
		public static bool OnRules(float x, float y) => G.HasRules && x > G.RulesX0 && x < G.RulesX1 && y > G.RulesY;

		public static CssBox[] KindTabHit => G.KindTabs;
		public static CssBox[] TeamButtonHit => G.TeamButtons;

		public static float[] PanelLeft => G.PanelLeft;
		public static float PanelWidth => G.PanelWidth;
		public static float PanelTop => G.PanelTop;
		public static float PanelBottom => G.PanelBottom;
		public static float PanelImageMargin => G.PanelMargin;

		/// <summary>Melee's VS CPU level is 1..9 (mncharsel.c:5398-5402 promotes a stored 0 to 1).</summary>
		public const int CpuLevelMin = 1, CpuLevelMax = 9, CpuLevelCount = 9;

		/// <summary>Grabbed-slider travel (mncharsel.c:2391-2396): pos.x is clamped to 0..10.</summary>
		public const float CpuSliderTravel = 10f;

		/// <summary>The knob rests at 1.25 * (level - 1) (mncharsel.c:5404-5408).</summary>
		public const float CpuSliderNotch = 1.25f;

		/// <summary>A grabs the knob inside this radius squared (mncharsel.c:3174-3178, dx*dx+dy*dy &lt; 5).</summary>
		public static float CpuSliderGrabRadiusSq => G.CpuGrabRadiusSq;

		public static int ClampCpuLevel(int level) => level < CpuLevelMin ? CpuLevelMin : level > CpuLevelMax ? CpuLevelMax : level;

		public static int StepCpuLevel(int level, int direction)
		{
			int step = direction < 0 ? -1 : direction > 0 ? 1 : 0;
			int next = ClampCpuLevel(level) + step;
			if (next < CpuLevelMin)
				return CpuLevelMin;
			if (next > CpuLevelMax)
				return CpuLevelMax;
			return next;
		}

		/// <summary>
		/// mncharsel.c:2404-2406: cpu_level = (s32)(0.8f * pos.x + 0.5f) + 1, after pos.x is clamped to 0..10.
		/// The nine rest positions 1.25*(level-1) round-trip to that level.
		/// </summary>
		public static int CpuLevelFromTravel(float travel)
		{
			float x = travel;
			if (x < 0f)
				x = 0f;
			if (x > CpuSliderTravel)
				x = CpuSliderTravel;
			return (int)(0.8f * x + 0.5f) + 1;
		}

		public static float CpuSliderTravelOf(int level) => CpuSliderNotch * (ClampCpuLevel(level) - 1);

		public static CssBox CpuLevelBox(int port)
		{
			float left = PanelLeft[port] + G.CpuInsetL;
			return new CssBox(left, left + G.CpuWidth, G.CpuTop, G.CpuBottom);
		}

		public static int CpuLevelFromBarX(int port, float x)
		{
			CssBox bar = CpuLevelBox(port);
			float u = bar.Width > 0f ? (x - bar.Left) / bar.Width : 0f;
			return CpuLevelFromTravel(u * CpuSliderTravel);
		}

		public static CssBox CpuLevelNotch(int port, int level)
		{
			CssBox bar = CpuLevelBox(port);
			int i = ClampCpuLevel(level) - 1;
			float w = bar.Width / CpuLevelCount;
			float left = bar.Left + i * w;
			return new CssBox(left, left + w, bar.Top, bar.Bottom);
		}

		public static int CpuLevelNotchAt(int port, float x, float y)
		{
			CssBox bar = CpuLevelBox(port);
			if (!bar.Contains(x, y) || !(bar.Width > 0f))
				return 0;
			int i = (int)((x - bar.Left) / bar.Width * CpuLevelCount);
			if (i < 0)
				i = 0;
			if (i > CpuLevelCount - 1)
				i = CpuLevelCount - 1;
			return i + 1;
		}

		public static (float X, float Y) CpuLevelHandle(int port, int level)
		{
			CssBox bar = CpuLevelBox(port);
			float u = CpuSliderTravel <= 0f ? 0f : CpuSliderTravelOf(level) / CpuSliderTravel;
			return (bar.Left + u * bar.Width, bar.CenterY);
		}

		public static bool CpuLevelHandleHit(int port, int level, float x, float y)
		{
			CssBox bar = CpuLevelBox(port);
			var (hx, hy) = CpuLevelHandle(port, level);
			float scale = CpuSliderTravel > 0f ? bar.Width / CpuSliderTravel : 0f;
			if (scale <= 0f)
				return false;
			float dx = (x - hx) / scale;
			float dy = (y - hy) / scale;
			return dx * dx + dy * dy < CpuSliderGrabRadiusSq;
		}

		public static CssBox PanelBox(int port) => new(PanelLeft[port], PanelLeft[port] + PanelWidth, PanelTop, PanelBottom);

		public static CssBox PanelImageBox(int port)
		{
			CssBox b = PanelBox(port);
			float m = PanelImageMargin;
			return new CssBox(b.Left - m, b.Right + m, b.Top + m, b.Bottom - m);
		}

		public static CssBox ModeImageBox => G.ModeImage;
		public static float TokenImageHalf => G.TokenHalf;
		public static CssBox PortraitBox(int port) => new(PanelLeft[port], PanelLeft[port] + PanelWidth, G.PortraitTop, G.PortraitBottom);
		public static float[] KindTabLeft => G.KindTabLeft;
		public static CssBox KindTabBox(int port) => new(G.KindTabLeft[port], G.KindTabLeft[port] + G.KindTabW, G.KindTabTop, G.KindTabBottom);
		public static CssBox NamePlateBox(int port) => new(PanelLeft[port] + G.NameDx0, PanelLeft[port] + G.NameDx1, G.NameTop, G.NameBottom);
		public static CssBox ModeNameBox => G.ModeName;
		public static float RulesX => G.RulesAnchorX;
		public static float RulesY => G.RulesAnchorY;
		public static float RulesCenterX => G.RulesCenterX;
		public static float RulesCenterY => G.RulesCenterY;
		public static CssBox BackBox => G.BackBox;
		public static CssBox ReadyBannerBox => G.Ready;
		public static float HandWidth => G.HandW;
		public static float HandHeight => G.HandH;
		public static float HandZ => G.HandZ;
		public static float HandBadgeDx => G.BadgeDx;
		public static float HandBadgeDy => G.BadgeDy;
		public static float HandBadgeW => G.BadgeW;
		public static float HandBadgeH => G.BadgeH;
		public static float TokenRadius => G.TokenRadius;

		public static float ClampCursorX(float x) => Math.Clamp(x, CursorMinX, CursorMaxX);
		public static float ClampCursorY(float y) => Math.Clamp(y, CursorMinY, CursorMaxY);

		/// <summary>
		/// One frame of hand motion. Speed and dead-zone come from css_geometry.json. When the speed was not
		/// measured the hand stays put (the mouse still sets it). The radial limit is loaded the same way.
		/// </summary>
		public static (float Dx, float Dy) CursorDelta(int stickX, int stickY)
		{
			if (!(CursorSpeed > 0f))
				return (0f, 0f);
			float x = stickX, y = stickY;
			float r = MathF.Sqrt(x * x + y * y);
			float limit = G.StickRadius;
			if (limit > 0f && r > limit)
			{
				float k = limit / r;
				x = (int)(x * k);
				y = (int)(y * k);
			}
			float magSq = x * x + y * y;
			if (magSq < CursorDeadZoneSq)
				return (0f, 0f);
			float adj = magSq - CursorDeadZoneSq;
			float angle = MathF.Atan2(x, y);
			return (CursorSpeed * adj * MathF.Sin(angle), CursorSpeed * adj * MathF.Cos(angle));
		}

		static readonly Geo G = Geo.Load();

		sealed class Geo
		{
			public float CameraDistance, FovY, Aspect;
			public float CursorMinX, CursorMaxX, CursorMinY, CursorMaxY, CursorSpeed, CursorDeadzone, CursorStartY, CursorStep, CursorBase, StickRadius;
			public float HeldDx, HeldDy, PlacedDx, PlacedDy, TokenReturnY, FingertipDx, FingertipDy;
			public bool HasBackHold, HasBack, HasMode, HasRules;
			public int BackHold;
			public float BackX, BackY, ModeX, ModeY, RulesX0, RulesX1, RulesY;
			public CssBox[] KindTabs = Empty4(), TeamButtons = Empty4();
			public float[] PanelLeft = new float[4], KindTabLeft = new float[4];
			public float PanelWidth, PanelTop, PanelBottom, PanelMargin;
			public float CpuInsetL, CpuWidth, CpuTop, CpuBottom, CpuGrabRadiusSq;
			public CssBox ModeImage, ModeName, BackBox, Ready;
			public float TokenHalf, PortraitTop, PortraitBottom, KindTabW, KindTabTop, KindTabBottom;
			public float NameDx0, NameDx1, NameTop, NameBottom, RulesAnchorX, RulesAnchorY, RulesCenterX, RulesCenterY;
			public float HandW, HandH, HandZ, BadgeDx, BadgeDy, BadgeW, BadgeH, TokenRadius;

			public static Geo Load()
			{
				var g = new Geo();
				if (!DiscData.TryJson("css", "css_geometry.json", out JsonElement root))
					return g;
				g.CameraDistance = DiscData.Num(root, 0f, "camera", "distance");
				g.FovY = DiscData.Num(root, 0f, "camera", "fov_y");
				g.Aspect = DiscData.Num(root, 0f, "camera", "aspect");
				ReadBox4(root, "kind_tab", g.KindTabs);
				ReadBox4(root, "team_button", g.TeamButtons);
				Copy4(DiscData.Nums(root, "panel", "left"), g.PanelLeft);
				g.PanelWidth = DiscData.Num(root, 0f, "panel", "width");
				g.PanelTop = DiscData.Num(root, 0f, "panel", "top");
				g.PanelBottom = DiscData.Num(root, 0f, "panel", "bottom");
				g.PanelMargin = DiscData.Num(root, 0f, "panel", "margin");
				g.CpuGrabRadiusSq = DiscData.Num(root, 0f, "cpu_grab_radius_sq");
                g.CpuInsetL = DiscData.Num(root, 0f, "cpu_box", "inset_l");
				g.CpuWidth = DiscData.Num(root, 0f, "cpu_box", "width");
				g.CpuTop = DiscData.Num(root, 0f, "cpu_box", "top");
				g.CpuBottom = DiscData.Num(root, 0f, "cpu_box", "bottom");
				g.ModeImage = BoxOf(root, "mode_image");
				g.ModeName = BoxOf(root, "mode_name");
				g.BackBox = BoxOf(root, "back");
				g.Ready = BoxOf(root, "ready");
				Copy4(DiscData.Nums(root, "kind_tab_draw", "left"), g.KindTabLeft);
				g.KindTabW = DiscData.Num(root, 0f, "kind_tab_draw", "width");
				g.KindTabTop = DiscData.Num(root, 0f, "kind_tab_draw", "top");
				g.KindTabBottom = DiscData.Num(root, 0f, "kind_tab_draw", "bottom");
				g.PortraitTop = DiscData.Num(root, 0f, "portrait", "top");
				g.PortraitBottom = DiscData.Num(root, 0f, "portrait", "bottom");
				g.NameDx0 = DiscData.Num(root, 0f, "name_plate", "dx0");
				g.NameDx1 = DiscData.Num(root, 0f, "name_plate", "dx1");
				g.NameTop = DiscData.Num(root, 0f, "name_plate", "top");
				g.NameBottom = DiscData.Num(root, 0f, "name_plate", "bottom");
				g.HasBack = DiscData.Has(root, "top", "back_x");
				g.BackX = DiscData.Num(root, 0f, "top", "back_x");
				g.BackY = DiscData.Num(root, 0f, "top", "back_y");
				g.HasMode = DiscData.Has(root, "top", "mode_x");
				g.ModeX = DiscData.Num(root, 0f, "top", "mode_x");
				g.ModeY = DiscData.Num(root, 0f, "top", "mode_y");
				g.HasRules = DiscData.Has(root, "top", "rules_x0");
				g.RulesX0 = DiscData.Num(root, 0f, "top", "rules_x0");
				g.RulesX1 = DiscData.Num(root, 0f, "top", "rules_x1");
				g.RulesY = DiscData.Num(root, 0f, "top", "rules_y");
				g.RulesAnchorX = DiscData.Num(root, 0f, "rules", "x");
				g.RulesAnchorY = DiscData.Num(root, 0f, "rules", "y");
				g.RulesCenterX = DiscData.Num(root, 0f, "rules", "cx");
				g.RulesCenterY = DiscData.Num(root, 0f, "rules", "cy");
				g.HandW = DiscData.Num(root, 0f, "hand", "w");
				g.HandH = DiscData.Num(root, 0f, "hand", "h");
				g.HandZ = DiscData.Num(root, 0f, "hand", "z");
				g.BadgeDx = DiscData.Num(root, 0f, "hand", "badge_dx");
				g.BadgeDy = DiscData.Num(root, 0f, "hand", "badge_dy");
				g.BadgeW = DiscData.Num(root, 0f, "hand", "badge_w");
				g.BadgeH = DiscData.Num(root, 0f, "hand", "badge_h");
				g.TokenRadius = DiscData.Num(root, 0f, "token", "radius");
				g.TokenHalf = DiscData.Num(root, 0f, "token", "image_half");
				g.HeldDx = DiscData.Num(root, 0f, "token", "held_dx");
				g.HeldDy = DiscData.Num(root, 0f, "token", "held_dy");
				g.PlacedDx = DiscData.Num(root, 0f, "token", "placed_dx");
				g.PlacedDy = DiscData.Num(root, 0f, "token", "placed_dy");
				g.TokenReturnY = DiscData.Num(root, 0f, "token", "return_y");
				g.FingertipDx = DiscData.Num(root, 0f, "fingertip", "dx");
				g.FingertipDy = DiscData.Num(root, 0f, "fingertip", "dy");
				g.CursorMinX = DiscData.Num(root, 0f, "cursor", "min_x");
				g.CursorMaxX = DiscData.Num(root, 0f, "cursor", "max_x");
				g.CursorMinY = DiscData.Num(root, 0f, "cursor", "min_y");
				g.CursorMaxY = DiscData.Num(root, 0f, "cursor", "max_y");
				g.CursorSpeed = DiscData.Num(root, 0f, "cursor", "speed");
				g.CursorDeadzone = DiscData.Num(root, 0f, "cursor", "deadzone_sq");
				g.CursorStartY = DiscData.Num(root, 0f, "cursor", "start_y");
				g.CursorStep = DiscData.Num(root, 0f, "cursor", "start_step");
				g.CursorBase = DiscData.Num(root, 0f, "cursor", "start_base");
				g.StickRadius = DiscData.Num(root, 0f, "cursor", "stick_radius");
				g.HasBackHold = DiscData.Has(root, "back_hold_frames");
				g.BackHold = DiscData.Int(root, 0, "back_hold_frames");
				return g;
			}

			static CssBox[] Empty4()
			{
				var a = new CssBox[4];
				for (int i = 0; i < 4; i++)
					a[i] = new CssBox(0f, 0f, 0f, 0f);
				return a;
			}

			static void Copy4(float[] src, float[] dst)
			{
				if (src == null)
					return;
				for (int i = 0; i < 4 && i < src.Length; i++)
					dst[i] = src[i];
			}

			static void ReadBox4(JsonElement root, string key, CssBox[] dst)
			{
				float[] a = DiscData.Nums(root, key);
				if (a == null || a.Length < 16)
					return;
				for (int i = 0; i < 4; i++)
					dst[i] = new CssBox(a[i * 4], a[i * 4 + 1], a[i * 4 + 2], a[i * 4 + 3]);
			}

			static CssBox BoxOf(JsonElement root, string key)
			{
				float[] a = DiscData.Nums(root, key);
				if (a == null || a.Length < 4)
					return new CssBox(0f, 0f, 0f, 0f);
				return new CssBox(a[0], a[1], a[2], a[3]);
			}
		}
	}

	/// <summary>
	/// CSS units to backbuffer pixels. The view's height is the camera's visible height when that height was measured.
	/// A missing camera gives scale 0, and conversions then return the view centre instead of dividing by zero.
	/// </summary>
	public readonly struct CssView
	{
		public readonly float X, Y, Width, Height;
		public readonly float Scale;

		public CssView(float x, float y, float width, float height)
		{
			X = x;
			Y = y;
			Width = width;
			Height = height;
			float hh = CssGeometry.HalfHeight;
			Scale = hh > 1e-3f && height > 0f ? height / (2f * hh) : 0f;
		}

		public float CenterX => X + Width * 0.5f;
		public float CenterY => Y + Height * 0.5f;

		public float HalfWidthUnits => Scale > 0f ? Width * 0.5f / Scale : 0f;

		public (float X, float Y, float W, float H) WidePicture
		{
			get
			{
				float w = Height * CssGeometry.WideAspect;
				if (Width >= w - 1f)
					return (X, Y, Width, Height);
				return (CenterX - w * 0.5f, Y, w, Height);
			}
		}

		public (float Px, float Py) ToScreen(float x, float y, float z = 0f)
		{
			if (!(Scale > 0f))
				return (CenterX, CenterY);
			float k = Scale * CssGeometry.DepthScale(z);
			return (CenterX + x * k, CenterY - y * k);
		}

		public (float X, float Y) FromScreen(float px, float py)
		{
			if (!(Scale > 0f))
				return (0f, 0f);
			return ((px - CenterX) / Scale, (CenterY - py) / Scale);
		}

		public (float Px, float Py, float W, float H) ToScreen(in CssBox b, float z = 0f)
		{
			var (x0, y0) = ToScreen(b.Left, b.Top, z);
			var (x1, y1) = ToScreen(b.Right, b.Bottom, z);
			return (x0, y0, x1 - x0, y1 - y0);
		}

		public static CssView ForBackbuffer(int w, int h)
		{
			if (w <= 0 || h <= 0)
				return new CssView(0, 0, Math.Max(1, w), Math.Max(1, h));
			double aspect = (double)w / h, wide = 16.0 / 9.0;
			if (Math.Abs(aspect - wide) / wide <= 0.005)
				return new CssView(0, 0, w, h);
			if (aspect > wide)
			{
				int vw = (int)Math.Round(h * wide);
				return new CssView((w - vw) / 2, 0, vw, h);
			}
			int vh = (int)Math.Round(w / wide);
			return new CssView(0, (h - vh) / 2, w, vh);
		}
	}
}
