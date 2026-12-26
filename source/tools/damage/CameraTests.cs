// SPDX-License-Identifier: GPL-3.0-or-later
// agent:ans-camera: synthetic tests of the camera / viewport rows of PREGUNTAS_CONTESTADAS_20261015.md (22 auto 4:3, 23 bars only with
// the anchor + the magnifier at any resolution, 24 the menus' aspect, 42 / 44 the blast-zone explosion at the visible edge and the
// camera cap, 43 the camera-limit KO's fairness) and of the URGENT phantom-camera fix's host side, on the mod's own Terraria-free code
// (no game, no DLL). It keeps g6-camera-viewport's tests (product-builds\g6-camera-viewport\tests\ViewportTests.cs, adapted: an exact
// tie no longer goes to P1). run_private.py runs it as "camera-new" (exit 0 = every TEST passed) and, with "control", as
// "camera-control": the same assertions against the behaviour before this task (no auto 4:3, bars and picture = the game area while
// exploring, 16:9 menus and stretched pictures, no cap, the explosion on the blast line, ties to P1, a respawn resets seniority, the
// phantom's on-screen bit kept), which must fail. Evidence level: synthetic test.
// Round 2 (TASK_ANS_CAMERA_R2.md): answer 117 (a camera-limit KO never takes everybody still standing: a tie of all of them, or the
// last one, is held until one has been out longer or somebody stands again) and answer 118 (Boss Rush plays and shows its screens in
// 16:9 on any screen, a 4:3 one included; every other mode unchanged). "control-r2" runs the same assertions against the round-1
// rules (ties always KO'd together, a 4:3 screen always 4:3), which must fail.
// Round 3 (FIX_ANS_CAMERA_R3.md, review R1): a hold lasts at most 2 s (then the held candidates fall together), a held sample builds
// no string, and no phantom is ever created on an engine before v2.48 (the anchor / arena included). "control-r3" runs the round-2
// rules (an endless hold, the log text built every held sample, the phantom refused only for the follow mean), which must fail.
// Round 4 (review R2): a KO refused after its hold expired, while others of its group were accepted, is asked again right after the
// cooldown, never after a new 2 s hold (the reviewer's repro, ported). "control-r4" runs the round-3 rules, which must fail.
// camera-dead-focus (the user: "cuando muere un jugador no pierde el foco del jugador muerto"): a fighter KO'd by the stamina rules is a
// camera subject for Melee's death time (60 steps), then out of the camera for good (until the host brings it back or a new round
// starts), and the living frame the shot alone. When nobody is left standing the host keeps the interest, eye/position and fov it was
// applying (within 0.05 for the whole interval, until the first respawn). "control-r5" runs the engine's behaviour before (nobody is ever taken out), which must fail.
// g52-terrasmash-bars: Terrasmash's shared Melee camera keeps a 16:9 picture on every window. The bars follow that picture, one human
// and the camera-limit option included. An inactive crop still draws; an inactive anchor does not. The checks call UpdateSharedHold
// (the human count is an argument), AspectFor and BarsWanted: the anchor asks for a margin only with no contract, an active contract,
// or a screen that differs from the contract back buffer. Older control modes still fail on their own assertions.
using System.Globalization;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Hud;

namespace MeleeTerraria.Common.UI.Css
{
	// Verbatim copies of CssColor and ICssCanvas (CssPainter.cs pulls the whole screen code in), as StageTests.cs does.
	public readonly struct CssColor
	{
		public readonly byte R, G, B, A;

		public CssColor(int r, int g, int b, int a = 255)
		{
			R = (byte)Math.Clamp(r, 0, 255);
			G = (byte)Math.Clamp(g, 0, 255);
			B = (byte)Math.Clamp(b, 0, 255);
			A = (byte)Math.Clamp(a, 0, 255);
		}

		public CssColor WithAlpha(int a) => new(R, G, B, a);

		public CssColor Scale(float k) => new((int)(R * k), (int)(G * k), (int)(B * k), A);

		public static CssColor Lerp(CssColor a, CssColor b, float t)
		{
			t = Math.Clamp(t, 0f, 1f);
			return new CssColor((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t), (int)(a.A + (b.A - a.A) * t));
		}

		public static readonly CssColor White = new(255, 255, 255), Black = new(0, 0, 0);
	}

	public interface ICssCanvas
	{
		void Rect(float x, float y, float w, float h, CssColor c);
		void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom);
		void Circle(float cx, float cy, float r, CssColor c);
		void Ring(float cx, float cy, float r, float thickness, CssColor c);
		void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c);
		void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline);
		float TextWidth(string s, float sizePx);
		bool Image(string key, float x, float y, float w, float h, CssColor tint);
		void Clip(float x, float y, float w, float h);
		void Unclip();
	}
}

/// <summary>The behaviour under test: this task's (Real) or the one before it (Naive, the control).</summary>
sealed class Impl
{
	public string Name;
	/// <summary>(w, h, the option, the mode forces 16:9 = Boss Rush) -> the aspect played.</summary>
	public Func<int, int, ViewportAspect, bool, ViewportAspect> Effective;
	public Func<ViewportContract, bool> Bars;
	public Func<ViewportContract, PixelRect> Visible;
	public Func<int, int, ViewportAspect, bool, PixelRect> MenuRect;
	public Func<CssView, (float X, float Y, float W, float H)> Picture;
	public bool Cap, Relocate, RespawnKeepsSeniority, MaskPhantom;
	public CameraLimitTie Tie;
	/// <summary>Round 2 (117): never KO everybody still standing at once.</summary>
	public bool KeepOneStanding;
	/// <summary>Round 2 (118): the modes that play 16:9 on any screen.</summary>
	public Func<TerrasmashMode, bool> ForcesWidescreen;
	/// <summary>Round 3 (review R1 finding 3): the hold's cap in frames (0 = none).</summary>
	public int MaxHoldFrames;
	/// <summary>Round 3 (review R1 finding 2): whether the system builds the hold's log text on this held sample.</summary>
	public Func<CameraLimitArbiter, bool> BuildsHoldText;
	/// <summary>Round 3 (review R1 finding 1): whether a phantom victim may be created in this situation.</summary>
	public Func<PhantomCameraPolicy.Situation, bool> MayCreatePhantom;
	/// <summary>Round 4 (review R2): the expiry of a hold stays with its candidates.</summary>
	public bool HoldExpiryPerCandidate;
	/// <summary>camera-dead-focus: who the camera frames after a KO (Default: Melee's death time, then out; Never: the engine's old behaviour).</summary>
	public CameraSubjectRules Subjects = CameraSubjectRules.Default;
}

static class T
{
	static int pass, fail, sectionPass, sectionFail;
	static string section;
	public static void Check(bool ok, string what) { if (ok) { pass++; sectionPass++; } else { fail++; sectionFail++; if (fail <= 60) Console.WriteLine("FAIL " + what); } }
	public static void Section(string s) { Close(); section = s; Console.WriteLine("== " + s); }
	static void Close() { if (section != null) Console.WriteLine($"   {section}: {sectionPass} passed, {sectionFail} failed"); sectionPass = sectionFail = 0; }
	public static int Done(string mode) { Close(); Console.WriteLine($"CAMERA TESTS {pass}/{pass + fail}, failures {fail}, mode={mode}"); return fail == 0 ? 0 : 1; }
}

static class Program
{
	/// <summary>camera-dead-focus' control: everything as now, but the KO'd fighter stays a camera subject for as long as it lies there.</summary>
	static readonly Impl Round4 = new()
	{
		Name = "control-r5", Effective = ViewportMath.EffectiveAspect, Bars = c => c.Bars, Visible = c => c.Visible, MenuRect = ViewportMath.MenuRect,
		Picture = v => v.WidePicture, Cap = true, Relocate = true, RespawnKeepsSeniority = true, MaskPhantom = true, Tie = CameraLimitTie.Together,
		KeepOneStanding = CameraLimitRules.Default.KeepOneStanding, ForcesWidescreen = ViewportMath.ForcesWidescreen,
		MaxHoldFrames = CameraLimitRules.Default.MaxHoldFrames, BuildsHoldText = ar => ar.HoldBegan,
		MayCreatePhantom = s => PhantomCameraPolicy.MayCreatePhantom(s), HoldExpiryPerCandidate = CameraLimitRules.Default.HoldExpiryPerCandidate,
		Subjects = CameraSubjectRules.Never,
	};

	static readonly Impl Real = new()
	{
		Name = "real", Effective = ViewportMath.EffectiveAspect, Bars = c => c.Bars, Visible = c => c.Visible, MenuRect = ViewportMath.MenuRect,
		Picture = v => v.WidePicture, Cap = true, Relocate = true, RespawnKeepsSeniority = true, MaskPhantom = true, Tie = CameraLimitTie.Together,
		KeepOneStanding = CameraLimitRules.Default.KeepOneStanding, ForcesWidescreen = ViewportMath.ForcesWidescreen,
		MaxHoldFrames = CameraLimitRules.Default.MaxHoldFrames, BuildsHoldText = ar => ar.HoldBegan,
		MayCreatePhantom = s => PhantomCameraPolicy.MayCreatePhantom(s), HoldExpiryPerCandidate = CameraLimitRules.Default.HoldExpiryPerCandidate,
	};

	/// <summary>Round 4's control: the round-3 rules (any accepted KO restarted the 2 s wait of the refused candidates).</summary>
	static readonly Impl Round3 = new()
	{
		Name = "control-r4", Effective = ViewportMath.EffectiveAspect, Bars = c => c.Bars, Visible = c => c.Visible, MenuRect = ViewportMath.MenuRect,
		Picture = v => v.WidePicture, Cap = true, Relocate = true, RespawnKeepsSeniority = true, MaskPhantom = true, Tie = CameraLimitTie.Together,
		KeepOneStanding = true, ForcesWidescreen = ViewportMath.ForcesWidescreen, MaxHoldFrames = CameraLimitRules.Default.MaxHoldFrames,
		BuildsHoldText = ar => ar.HoldBegan, MayCreatePhantom = s => PhantomCameraPolicy.MayCreatePhantom(s), HoldExpiryPerCandidate = false,
	};

	/// <summary>Round 2's control: the round-1 rules (a tie always KO'd together, even everybody; a 4:3 screen 4:3 in every mode).</summary>
	static readonly Impl Round1 = new()
	{
		Name = "control-r2", Effective = (w, h, a, force) => ViewportMath.EffectiveAspect(w, h, a), Bars = c => c.Bars, Visible = c => c.Visible,
		MenuRect = (w, h, a, force) => ViewportMath.MenuRect(w, h, a), Picture = v => v.WidePicture, Cap = true, Relocate = true,
		RespawnKeepsSeniority = true, MaskPhantom = true, Tie = CameraLimitTie.Together, KeepOneStanding = false, ForcesWidescreen = m => false,
		MaxHoldFrames = 0, BuildsHoldText = ar => ar.HeldMask != 0, MayCreatePhantom = PhantomRuleR2,
	};

	static readonly Impl Naive = new()
	{
		Name = "control", Effective = (w, h, a, force) => a, Bars = c => c.Active && c.HasBars, Visible = c => c.Content,
		MenuRect = (w, h, a, force) => WidescreenMath.Viewport16x9(w, h), Picture = v => (v.X, v.Y, v.Width, v.Height),
		Cap = false, Relocate = false, RespawnKeepsSeniority = false, MaskPhantom = false, Tie = CameraLimitTie.Port,
		KeepOneStanding = false, ForcesWidescreen = m => false, MaxHoldFrames = 0, BuildsHoldText = ar => ar.HeldMask != 0,
		MayCreatePhantom = s => true,
	};

	/// <summary>The phantom rule of rounds 1 and 2 (MeleeCameraSystem.PhantomWouldMoveCamera = follow mean and not v2.48).</summary>
	static bool PhantomRuleR2(PhantomCameraPolicy.Situation s) => !(s.FollowMean && !(s.AbiRead && s.EngineMinor >= 48));

	/// <summary>Round 3's control: the round-2 rules (an endless hold, its text built every held sample, the phantom refused only for
	/// the follow mean on an old engine).</summary>
	static readonly Impl Round2 = new()
	{
		Name = "control-r3", Effective = ViewportMath.EffectiveAspect, Bars = c => c.Bars, Visible = c => c.Visible, MenuRect = ViewportMath.MenuRect,
		Picture = v => v.WidePicture, Cap = true, Relocate = true, RespawnKeepsSeniority = true, MaskPhantom = true, Tie = CameraLimitTie.Together,
		KeepOneStanding = true, ForcesWidescreen = ViewportMath.ForcesWidescreen, MaxHoldFrames = 0, BuildsHoldText = ar => ar.HeldMask != 0,
		MayCreatePhantom = PhantomRuleR2,
	};

	static Impl I = Real;

	static readonly (int W, int H)[] Res = { (800, 600), (1024, 768), (1280, 720), (1366, 768), (1920, 1080), (1920, 1200), (2560, 1080) };
	static readonly (int W, int H)[] Matrix =
	{
		(640, 480), (800, 600), (1024, 768), (1152, 864), (1280, 960), (1400, 1050), (1600, 1200),   // 4:3
		(1280, 720), (1366, 768), (1600, 900), (1920, 1080), (2560, 1440), (3840, 2160),            // 16:9
		(1280, 800), (1440, 900), (1920, 1200), (1280, 1024), (2560, 1080), (3440, 1440), (1680, 1050), // 16:10, 5:4, 21:9
	};
	static readonly float[] UiScales = { 0.75f, 1f, 1.25f, 1.5f, 2f };
	static readonly ViewportAspect[] Aspects = { ViewportAspect.Widescreen16x9, ViewportAspect.Standard4x3 };
	const float HalfHeight = 24f;   // a made-up HUD camera half height, near the converted one

	static ViewportContract Make(int w, int h, ViewportAspect a, float ui, double zoom, double sx, double sy, double subX, double subY, int ox = 100000, int oy = 50000, bool active = true, bool anchored = true)
		=> new(7, 3, 120, ox, oy, w, h, w, h, ViewportMath.ContentRect(w, h, a), a, ui, active, true, zoom, sx, sy, subX, subY, false, anchored);

	static void TerrarianFrames()
	{
		foreach (int width in new[] { 960, 1280, 1920 })
		{
			var input = new CameraRig.Inputs { ScreenWidth = width, ScreenHeight = 720,
				View = new CameraRig.Viewport(0, 0, width, 720), MinZoom = 1 };
			var start = new CameraFrame { Active = true, Zoom = 3 };
			var group = new TerrarianFraming();
			group.Add(100, 200, 20, 42, true);
			group.Add(770, 180, 48, 64);
			group.Add(double.NaN, 300, 20, 40);
			var frame = group.Fit(start, input);
			T.Check(frame.CenterX == 459 && frame.Zoom >= 1 && frame.Zoom < 3, "Terrarian shared framing");
			T.Check((frame.CenterX - 100) * frame.Zoom < width / 2 && (818 - frame.CenterX) * frame.Zoom < width / 2, "both visible");
			group.Add(6000, 200, 24, 48);
			frame = group.Fit(start, input);
			T.Check(frame.Zoom == 1 && frame.CenterX - 110 < width / 2, "P1 reachable on overflow");
		}
	}

	// cam-float-ask: the lab's own numbers of 2026-12-26 (Boss Rush, a P1 out of the picture): one draw at 79020 instead of 78809.
	static void FloatAsk()
	{
		T.Section("cam-float-ask: the float Terraria truncates is no clamp");
		static double Shown(double asked) => (int)(float)asked;   // ModifyScreenPosition's float, then DoDraw_UpdateCameraPosition's (int)
		T.Check(Shown(78408.99850845337) == 78409, "the lab's position rounds up as a float");
		T.Check(!CameraRig.ScreenMoved(78408.99850845337, Shown(78408.99850845337)), "the lab's position is not a clamp");
		var rng = new Random(1226);
		int moved = 0, missed = 0;
		for (int n = 0; n < 200000; n++)
		{
			double asked = rng.NextDouble() * 134400 - 2000;
			if (n % 4 == 0) asked = Math.Floor(asked) + 1 - rng.NextDouble() * 0.01;   // near the next whole pixel, where the float rounds up
			double shown = Shown(asked);
			if (CameraRig.ScreenMoved(asked, shown)) moved++;
			if (!CameraRig.ScreenMoved(asked, shown + 1) || !CameraRig.ScreenMoved(asked, shown - 1)) missed++;
		}
		T.Check(moved == 0, $"an untouched position never reads as moved ({moved})");
		T.Check(missed == 0, $"a real clamp of one pixel always does ({missed})");
	}

	static int Main(string[] args)
	{
		CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
		string mode = args.Length > 0 ? args[0] : "";
		I = mode == "control" ? Naive : mode == "control-r2" ? Round1 : mode == "control-r3" ? Round2 : mode == "control-r4" ? Round3 : mode == "control-r5" ? Round4 : Real;
		Console.WriteLine(mode == "control" ? "CONTROL: the behaviour before ans-camera (must fail)"
			: mode == "control-r2" ? "CONTROL R2: the round-1 rules, before answers 117 and 118 (must fail)"
			: mode == "control-r3" ? "CONTROL R3: the round-2 rules, before review R1's fixes (must fail)"
			: mode == "control-r4" ? "CONTROL R4: the round-3 rules, before review R2's fix (must fail)"
			: mode == "control-r5" ? "CONTROL R5: a KO'd fighter stays a camera subject, before camera-dead-focus (must fail)" : "the real rules");
		FloatAsk();
		TerrarianFrames();
		ContentRects();
		AutoFourThree();
		BarsAndVisible();
		Transforms();
		SamePixel();
		Bubbles();
		ExploringBubbles();
		HostRectangle();
		CanonicalZoom();
		Menus();
		Cap();
		Explosions();
		Arbiter();
		Fairness();
		Membership();
		PhantomHost();
		KeepOneStanding();
		HoldAllocations();
		PartialRefusal();
		PhantomPolicy();
		BossRushWidescreen();
		CameraSubjects();
		RespawnCameraRegression();
		TerrasmashSharedBars();
		return T.Done(I.Name);
	}

	// ------------------------------------------------------------------ the game area (g6)
	static void ContentRects()
	{
		T.Section("content rects (g6)");
		var expect = new Dictionary<(int, int, ViewportAspect), (int X, int Y, int W, int H)>
		{
			[(800, 600, ViewportAspect.Widescreen16x9)] = (0, 75, 800, 450),
			[(800, 600, ViewportAspect.Standard4x3)] = (0, 0, 800, 600),
			[(1024, 768, ViewportAspect.Widescreen16x9)] = (0, 96, 1024, 576),
			[(1024, 768, ViewportAspect.Standard4x3)] = (0, 0, 1024, 768),
			[(1280, 720, ViewportAspect.Widescreen16x9)] = (0, 0, 1280, 720),
			[(1280, 720, ViewportAspect.Standard4x3)] = (160, 0, 960, 720),
			[(1366, 768, ViewportAspect.Widescreen16x9)] = (0, 0, 1366, 768),
			[(1366, 768, ViewportAspect.Standard4x3)] = (171, 0, 1024, 768),
			[(1920, 1080, ViewportAspect.Widescreen16x9)] = (0, 0, 1920, 1080),
			[(1920, 1080, ViewportAspect.Standard4x3)] = (240, 0, 1440, 1080),
			[(1920, 1200, ViewportAspect.Widescreen16x9)] = (0, 60, 1920, 1080),
			[(1920, 1200, ViewportAspect.Standard4x3)] = (160, 0, 1600, 1200),
			[(2560, 1080, ViewportAspect.Widescreen16x9)] = (320, 0, 1920, 1080),
			[(2560, 1080, ViewportAspect.Standard4x3)] = (560, 0, 1440, 1080),
		};
		foreach (var (w, h) in Res)
			foreach (var a in Aspects)
			{
				PixelRect r = ViewportMath.ContentRect(w, h, a);
				var e = expect[(w, h, a)];
				T.Check(r.X == e.X && r.Y == e.Y && r.Width == e.W && r.Height == e.H, $"{w}x{h} {a}: {r} expected {e}");
				T.Check(r.X >= 0 && r.Y >= 0 && r.X + r.Width <= w && r.Y + r.Height <= h, $"{w}x{h} {a}: inside the backbuffer");
				T.Check(Math.Abs(r.X - (w - r.X - r.Width)) <= 1 && Math.Abs(r.Y - (h - r.Y - r.Height)) <= 1, $"{w}x{h} {a}: centred");
				foreach (float ui in UiScales)
				{
					var c = Make(w, h, a, ui, 2.0, 1000, 2000, 0, 0);
					T.Check(c.Content.X == r.X && c.Content.Width == r.Width && c.Content.Height == r.Height, $"{w}x{h} {a} ui {ui}: same content");
					T.Check(c.Scissor.X == r.X && c.Scissor.Width == r.Width && c.Scissor.Height == r.Height, $"{w}x{h} {a} ui {ui}: scissor == content");
				}
			}
		foreach (var (w, h) in Matrix)
		{
			PixelRect a = WidescreenMath.Viewport16x9(w, h), b = ViewportMath.ContentRect(w, h, ViewportAspect.Widescreen16x9);
			T.Check(a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height, $"{w}x{h}: Viewport16x9 == ContentRect(16:9)");
		}
	}

	// ------------------------------------------------------------------ row 22: 4:3 automatic on a 4:3 resolution
	static void AutoFourThree()
	{
		T.Section("row 22: auto 4:3");
		foreach (var (w, h) in Matrix)
			foreach (var cfg in Aspects)
			{
				bool fourThree = Math.Abs((double)w / h - 4.0 / 3.0) / (4.0 / 3.0) <= 0.005;
				ViewportAspect got = I.Effective(w, h, cfg, false);
				T.Check(got == (fourThree ? ViewportAspect.Standard4x3 : cfg), $"{w}x{h} option {cfg}: plays {got}");
				PixelRect r = ViewportMath.ContentRect(w, h, got);
				if (fourThree)
					T.Check(r.X == 0 && r.Y == 0 && r.Width == w && r.Height == h, $"{w}x{h} option {cfg}: a 4:3 screen is filled (no bars), got {r}");
			}
		T.Check(ViewportMath.Is4By3(800, 600) && ViewportMath.Is4By3(1024, 768) && !ViewportMath.Is4By3(1280, 1024) && !ViewportMath.Is4By3(1920, 1080), "Is4By3");
		// row 38: AutoWidescreen16x9 keeps a 4:3 window (WidescreenSystem.Begin disables the plan when the played aspect is 4:3)
		foreach (var (w, h) in new[] { (800, 600), (1024, 768), (1600, 1200) })
			T.Check(I.Effective(w, h, ViewportAspect.Widescreen16x9, false) == ViewportAspect.Standard4x3, $"{w}x{h}: AutoWidescreen16x9 leaves the 4:3 resolution alone (4:3 played)");
	}

	// ------------------------------------------------------------------ row 23: bars only with the anchor; the picture is what is seen
	static void BarsAndVisible()
	{
		T.Section("row 23: bars and the visible picture");
		foreach (var (w, h) in Matrix)
			foreach (var a in Aspects)
				foreach (bool anchored in new[] { false, true })
					foreach (bool active in new[] { false, true })
						foreach (float ui in UiScales)
						{
							var c = Make(w, h, a, ui, 2.0, 1000, 2000, 0, 0, active: active, anchored: anchored);
							bool want = active && anchored && c.HasBars;
							T.Check(I.Bars(c) == want, $"{w}x{h} {a} anchored {anchored} active {active}: bars {I.Bars(c)} (want {want})");
							PixelRect v = I.Visible(c);
							PixelRect e = want ? c.Content : new PixelRect(0, 0, w, h);
							T.Check(v.X == e.X && v.Y == e.Y && v.Width == e.Width && v.Height == e.Height, $"{w}x{h} {a} anchored {anchored} active {active} ui {ui}: visible {v} (want {e})");
							if (!want) continue;
							c.VisibleUnits(out float l, out float r, out float b, out float t);
							c.ContentUnits(out float l2, out float r2, out float b2, out float t2);
							T.Check(l == l2 && r == r2 && b == b2 && t == t2, $"{w}x{h} {a}: with bars, the visible units are the game area's");
						}
	}

	// ------------------------------------------------------------------ transforms and their inverse (g6)
	static void Transforms()
	{
		T.Section("transforms (g6)");
		var rng = new Random(1234);
		double[] zooms = { 1.0, 1.76, 2.94, 3.92, 12.0 };
		foreach (var (w, h) in Res)
			foreach (var a in Aspects)
				foreach (double z in zooms)
					for (int n = 0; n < 12; n++)
					{
						double sx = rng.Next(-5000, 500000), sy = rng.Next(0, 200000);
						double subX = rng.NextDouble() - 0.5, subY = rng.NextDouble() - 0.5;
						var c = Make(w, h, a, 1f, z, sx, sy, subX, subY);
						double wx = sx + rng.NextDouble() * 4000 - 1000, wy = sy + rng.NextDouble() * 3000 - 1000;
						c.WorldToScreen(wx, wy, out double px, out double py);
						c.ScreenToWorld(px, py, out double bx, out double by);
						T.Check(Math.Abs(bx - wx) < 1e-6 && Math.Abs(by - wy) < 1e-6, $"{w}x{h} {a} z {z}: round trip");
						double sceneX = CameraRig.ToScreen(wx, sx, subX, z, w), sceneY = CameraRig.ToScreen(wy, sy, subY, z, h);
						T.Check(Math.Abs(sceneX - px) < 1e-9 && Math.Abs(sceneY - py) < 1e-9, $"{w}x{h} {a} z {z}: scene == contract");
					}
	}

	// ------------------------------------------------------------------ one world point, one pixel (g6)
	static void SamePixel()
	{
		T.Section("same pixel (g6)");
		var rng = new Random(99);
		foreach (var (w, h) in Res)
			foreach (var a in Aspects)
				foreach (double z in new[] { 1.0, 2.0, 2.94 })
					for (int n = 0; n < 6; n++)
					{
						int ox = 123456, oy = 65432;
						double sx = 120000 + rng.Next(0, 1000), sy = 60000 + rng.Next(0, 1000);
						var c = Make(w, h, a, 1f, z, sx, sy, 0.25, -0.4, ox, oy);
						float ux = (float)(rng.NextDouble() * 400 - 200), uy = (float)(rng.NextDouble() * 200 - 50);
						double wx = ox + ux * CameraRig.PxPerUnit, wy = oy - uy * CameraRig.PxPerUnit;
						c.WorldToScreen(wx, wy, out double px, out double py);
						double density = CameraRig.PxPerUnit * z;
						int rtW = 512, rtH = 512;
						double cxU = Math.Round((ux + 7.3) * density) / density, cyU = Math.Round((uy - 3.1) * density) / density;
						double wcx = ox + cxU * CameraRig.PxPerUnit, wcy = oy - cyU * CameraRig.PxPerUnit;
						double acx = CameraRig.Align(wcx, sx + 0.25, z, w, rtW), acy = CameraRig.Align(wcy, sy - 0.4, z, h, rtH);
						double texelX = (wx - acx) * z + rtW * 0.5, texelY = (wy - acy) * z + rtH * 0.5;
						double fxWx = acx + (texelX - rtW * 0.5) / z, fxWy = acy + (texelY - rtH * 0.5) / z;
						c.WorldToScreen(fxWx, fxWy, out double fpx, out double fpy);
						T.Check(Math.Abs(fpx - px) < 1e-6 && Math.Abs(fpy - py) < 1e-6, $"{w}x{h} z {z}: FX texel pixel == scene pixel");
					}
	}

	// ------------------------------------------------------------------ the bubble rides the game area's edge (g6)
	static void Bubbles()
	{
		T.Section("bubbles on the game area (g6)");
		var rng = new Random(7);
		foreach (var (w, h) in Res)
			foreach (var a in Aspects)
			{
				PixelRect v = ViewportMath.ContentRect(w, h, a);
				float inset = Math.Max(0f, HalfHeight - MagnifierMath.EdgeY * MagnifierMath.HudPerPixelY) * (v.Height / (2f * HalfHeight));
				for (int n = 0; n < 100; n++)
				{
					float x = (float)(rng.NextDouble() * 3 * w - w), y = (float)(rng.NextDouble() * 3 * h - h);
					MagnifierMath.Bubble b = HostMagnifierMath.PlaceInView(x, y, v.X, v.Y, v.Width, v.Height, HalfHeight);
					MagnifierMath.HudToPixels(v.X, v.Y, v.Width, v.Height, HalfHeight, b.HudX, b.HudY, out float px, out float py);
					bool inside = px >= v.X + inset - 1.5f && px <= v.X + v.Width - inset + 1.5f && py >= v.Y + inset - 1.5f && py <= v.Y + v.Height - inset + 1.5f;
					T.Check(inside, $"{w}x{h} {a}: bubble inside the inset game area");
				}
			}
	}

	/// <summary>
	/// Row 23 (the user: "que se revisen las lupas de Terrasmash para que queden en el lugar correcto a cualquier resolución"): the bubble
	/// is placed on the edge of what the player SEES (no bars exploring: the whole screen; with the anchor: the game area), with the HUD's
	/// size (the game area's height), at every resolution of the matrix, both aspects, every UI scale; the bubble's pixel never depends on
	/// the UI scale. MagnifierSystem.DrawLayer: HostMagnifierMath.PlaceInRect(visible, HUD view).
	/// </summary>
	static void ExploringBubbles()
	{
		T.Section("row 23: Terrasmash magnifiers at any resolution / aspect / UI scale");
		var rng = new Random(23);
		foreach (var (w, h) in Matrix)
			foreach (var cfg in Aspects)
				foreach (bool anchored in new[] { false, true })
				{
					ViewportAspect a = ViewportMath.EffectiveAspect(w, h, cfg);
					PixelRect content = ViewportMath.ContentRect(w, h, a);
					// fighters OUTSIDE the whole screen (exploring) or outside the game area (anchored): the bubble must be on the seen edge
					var targets = new List<(float X, float Y)>();
					while (targets.Count < 40)
					{
						float x = (float)(rng.NextDouble() * 3 * w - w), y = (float)(rng.NextDouble() * 3 * h - h);
						bool inScreen = x >= 0 && x < w && y >= 0 && y < h;
						bool inArea = x >= content.X && x < content.X + content.Width && y >= content.Y && y < content.Y + content.Height;
						if (anchored ? !inArea : !inScreen) targets.Add((x, y));
					}
					var first = new (float X, float Y)[targets.Count];
					bool firstScale = true;
					foreach (float ui in UiScales)
					{
						var c = Make(w, h, a, ui, 2.0, 1000, 2000, 0, 0, anchored: anchored);
						PixelRect vis = I.Visible(c);
						float inset = Math.Max(0f, HalfHeight - MagnifierMath.EdgeY * MagnifierMath.HudPerPixelY) * (content.Height / (2f * HalfHeight));
						for (int n = 0; n < targets.Count; n++)
						{
							var (x, y) = targets[n];
							var b = HostMagnifierMath.PlaceInRect(x, y, vis.X, vis.Y, vis.Width, vis.Height, content.X, content.Y, content.Width, content.Height, HalfHeight);
							MagnifierMath.HudToPixels(content.X, content.Y, content.Width, content.Height, HalfHeight, b.HudX, b.HudY, out float px, out float py);
							PixelRect seen = anchored ? (content.Width < w || content.Height < h ? content : new PixelRect(0, 0, w, h)) : new PixelRect(0, 0, w, h);
							bool onEdge = Math.Abs(px - (seen.X + inset)) < 1.5f || Math.Abs(px - (seen.X + seen.Width - inset)) < 1.5f
							              || Math.Abs(py - (seen.Y + inset)) < 1.5f || Math.Abs(py - (seen.Y + seen.Height - inset)) < 1.5f;
							bool inside = px >= seen.X + inset - 1.5f && px <= seen.X + seen.Width - inset + 1.5f && py >= seen.Y + inset - 1.5f && py <= seen.Y + seen.Height - inset + 1.5f;
							T.Check(onEdge && inside, $"{w}x{h} {cfg} anchored {anchored} ui {ui}: bubble ({px:F1},{py:F1}) on the seen edge {seen} (inset {inset:F1})");
							if (firstScale) first[n] = (px, py);
							else T.Check(Math.Abs(first[n].X - px) < 1e-3 && Math.Abs(first[n].Y - py) < 1e-3, $"{w}x{h} {cfg}: the UI scale does not move the bubble");
						}
						firstScale = false;
					}
				}
	}

	// ------------------------------------------------------------------ the host-view rectangle (g6)
	static void HostRectangle()
	{
		T.Section("host rectangle (g6)");
		foreach (var (w, h) in Res)
			foreach (var a in Aspects)
				foreach (double z in new[] { 1.0, 2.94 })
				{
					var c = Make(w, h, a, 1f, z, 100000, 50000, 0.1, 0.2);
					c.ContentUnits(out float l, out float r, out float b, out float t);
					T.Check(l < r && b < t, $"{w}x{h} {a}: ordered");
					var v = new NativeHostView.View();
					c.ContentWorldRect(out double wl, out double wt, out double wr, out double wb);
					bool ok = HostViewMath.Rectangle((float)wl, (float)wt, (float)wr, (float)wb, 0f, 0f, c.OriginPxX, c.OriginPxY, (float)CameraRig.PxPerUnit, ref v);
					T.Check(ok && Math.Abs(v.Left - l) < 1e-3 && Math.Abs(v.Right - r) < 1e-3 && Math.Abs(v.Bottom - b) < 1e-3 && Math.Abs(v.Top - t) < 1e-3, $"{w}x{h} {a}: HostViewMath == ContentUnits");
				}
	}

	// ------------------------------------------------------------------ canonical zoom (g6)
	static MeleeCameraNative.MtbCameraState Camera(float eyeZ, float cy)
		=> new()
		{
			Flags = MeleeCameraNative.CamCobj | MeleeCameraNative.CamTransform,
			CobjEyeX = 0, CobjEyeY = cy, CobjEyeZ = eyeZ, CobjInterestX = 0, CobjInterestY = cy, CobjInterestZ = 0,
			CobjFov = 30f, CobjAspect = 73f / 60f, ScissorLeft = 0, ScissorRight = 640, ScissorTop = 0, ScissorBottom = 480,
			TargetPositionX = 0, TargetPositionY = cy, TargetPositionZ = eyeZ, TargetInterestX = 0, TargetInterestY = cy, TargetInterestZ = 0, TargetFov = 30f,
			PositionX = 0, PositionY = cy, PositionZ = eyeZ, InterestX = 0, InterestY = cy, InterestZ = 0, Fov = 30f,
			OnscreenMask = 0x3, Subject0X = -150, Subject0Y = 10, Subject1X = 150, Subject1Y = 10,
		};

	static void CanonicalZoom()
	{
		T.Section("canonical zoom (g6)");
		foreach (var (w, h) in Res)
			foreach (var a in Aspects)
			{
				PixelRect content = ViewportMath.ContentRect(w, h, a);
				var snap = new CameraSnapshot { Valid = true, State = Camera(600f, 20f), OriginPxX = 100000, OriginPxY = 50000, Frame = 10, Spawn = 1 };
				var inputs = new CameraRig.Inputs
				{
					EngineShown = true, Snapshot = snap, FeetX = 100000, FeetY = 50000, ScreenWidth = w, ScreenHeight = h,
					View = new CameraRig.Viewport(content.X, content.Y, content.Width, content.Height), MeleeZoom = true, TerrariaZoom = 1.5, MinZoom = 1.0,
					Visible = new CameraRig.Viewport(content.X, content.Y, content.Width, content.Height), CanonicalZoom = true,
				};
				CameraFrame canon = CameraRig.Compute(inputs);
				T.Check(canon.Active && canon.Source == CameraSource.Melee && !canon.ZoomFitted, $"{w}x{h} {a}: canonical Melee frame");
			}
	}

	// ------------------------------------------------------------------ row 24: the menus' aspect
	static void Menus()
	{
		T.Section("row 24: CSS / stage select / results");
		if (!MeleeTerraria.Common.Configs.TestData.Real)
			Console.WriteLine("TEST SKIP needs converted data: row 24, the picture's units and Melee's layout fitting the 4:3 view");
		foreach (var (w, h) in Matrix)
			foreach (var cfg in Aspects)
			{
				PixelRect r = I.MenuRect(w, h, cfg, false);
				bool fourThreeMode = ViewportMath.Is4By3(w, h) || cfg == ViewportAspect.Standard4x3;
				PixelRect e = fourThreeMode ? ViewportMath.ContentRect(w, h, ViewportAspect.Standard4x3) : WidescreenMath.Viewport16x9(w, h);
				T.Check(r.X == e.X && r.Y == e.Y && r.Width == e.Width && r.Height == e.Height, $"{w}x{h} option {cfg}: menu rect {r} (want {e}: {(fourThreeMode ? "4:3" : "16:9, unchanged")})");
				var v = new CssView(r.X, r.Y, r.Width, r.Height);
				var pic = I.Picture(v);
				// the converted 16:9 pictures keep their proportions and units: 16:9 box of the view's height, centred
				T.Check(Math.Abs(pic.W / pic.H - 16f / 9f) < 0.01f && Math.Abs(pic.H - v.Height) < 0.01f && Math.Abs(pic.X + pic.W * 0.5f - v.CenterX) < 0.6f,
				        $"{w}x{h} option {cfg}: the 16:9 picture box {pic} keeps 16:9 on the view {v.Width}x{v.Height}");
				if (!fourThreeMode)
					T.Check(pic.X == v.X && pic.Y == v.Y && pic.W == v.Width && pic.H == v.Height, $"{w}x{h} 16:9: the picture is the view itself (unchanged)");
				// a CSS unit lands on the same pixel of the screen and of the picture (one scale: the height)
				// the two checks below read the screen layout from the converted files
				if (!MeleeTerraria.Common.Configs.TestData.Real) continue;
				float scalePic = pic.H / (2f * CssGeometry.HalfHeight);
				foreach (float ux in new[] { -35f, -12.5f, 0f, 20f, 35f })
				{
					var (sx, _) = v.ToScreen(ux, 0f);
					float inPic = pic.X + pic.W * 0.5f + ux * scalePic;
					T.Check(Math.Abs(sx - inPic) < 0.6f, $"{w}x{h} option {cfg}: unit {ux} at {sx:F1} on screen and {inPic:F1} in the picture");
				}
				if (!fourThreeMode) continue;
				// Melee's own layout fits the 4:3 view (half width 38.4 units; Melee's 73:60 screen shows 35.06)
				float half = v.HalfWidthUnits;
				bool Fits(CssBox b) => b.Left >= -half - 1e-3f && b.Right <= half + 1e-3f;
				for (int p = 0; p < 4; p++)
				{
					T.Check(Fits(CssGeometry.PanelImageBox(p)) && Fits(CssGeometry.KindTabBox(p)) && Fits(CssGeometry.NamePlateBox(p)) && Fits(CssGeometry.PortraitBox(p)),
					        $"{w}x{h}: P{p + 1}'s panel, tab, plate and portrait fit the 4:3 CSS view (+-{half:F2})");
				}
				T.Check(Fits(CssGeometry.ModeImageBox) && Fits(CssGeometry.ModeNameBox), $"{w}x{h}: the mode box fits the 4:3 CSS view");
				T.Check(Fits(StageSelectPainter.FrameBox) && Fits(StageSelectPainter.MapBox) && Fits(StageSelectPainter.TitleBox) && Fits(StageSelectPainter.NameBox),
				        $"{w}x{h}: the stage select's frame, map window, title and name fit the 4:3 view");
			}
	}

	// ------------------------------------------------------------------ row 44: the camera never shows past the blast zones
	const double BlastL = -246 * 3.5, BlastR = 246 * 3.5, BlastT = -188 * 3.5, BlastB = 140 * 3.5;   // FD around an anchor at (0, 0) px, Y down

	static void Cap()
	{
		T.Section("row 44: the cap at the blast zones");
		var rng = new Random(44);
		int changed = 0, total = 0;
		foreach (var (w, h) in Matrix)
			foreach (var cfg in Aspects)
			{
				ViewportAspect a = ViewportMath.EffectiveAspect(w, h, cfg);
				PixelRect content = ViewportMath.ContentRect(w, h, a);
				var view = new CameraRig.Viewport(content.X, content.Y, content.Width, content.Height);
				for (int n = 0; n < 60; n++)
				{
					// Melee's canonical zoom range on FD: the view height 120..330 units
					double viewU = 120 + rng.NextDouble() * 210, zoom = content.Height / (viewU * 3.5);
					double cx = rng.NextDouble() * 2400 - 1200, cy = rng.NextDouble() * 1600 - 900;
					var f = CameraRig.WithZoom(new CameraFrame { Active = true, Source = CameraSource.Melee, CenterX = cx, CenterY = cy, Zoom = zoom, MeleeZoom = zoom }, zoom, w, h, view);
					CameraFrame g = I.Cap ? BlastZoneView.Cap(f, view, w, h, BlastL, BlastT, BlastR, BlastB, out bool capped) : f;
					double hw = content.Width * 0.5 / g.Zoom, hh = content.Height * 0.5 / g.Zoom;
					bool inside = g.CenterX - hw >= BlastL - 1e-6 && g.CenterX + hw <= BlastR + 1e-6 && g.CenterY - hh >= BlastT - 1e-6 && g.CenterY + hh <= BlastB + 1e-6;
					T.Check(inside, $"{w}x{h} {cfg} view {viewU:F0} u at ({cx:F0},{cy:F0}): the picture stays inside the blast zones");
					T.Check(g.Zoom >= f.Zoom - 1e-12, $"{w}x{h}: the cap never zooms out");
					double fhw = content.Width * 0.5 / f.Zoom, fhh = content.Height * 0.5 / f.Zoom;
					bool wasInside = f.CenterX - fhw >= BlastL && f.CenterX + fhw <= BlastR && f.CenterY - fhh >= BlastT && f.CenterY + fhh <= BlastB;
					if (wasInside)
						T.Check(g.CenterX == f.CenterX && g.CenterY == f.CenterY && g.Zoom == f.Zoom && g.ScreenX == f.ScreenX, $"{w}x{h}: a picture inside the blast zones is untouched");
					// the screen position is the frame's (CameraRig.WithZoom's formula about the new centre)
					var back = CameraRig.WithZoom(g, g.Zoom, w, h, view);
					T.Check(Math.Abs(back.ScreenX - g.ScreenX) < 1e-6 && Math.Abs(back.ScreenY - g.ScreenY) < 1e-6, $"{w}x{h}: consistent screen position");
					total++;
					if (!wasInside) changed++;
				}
			}
		T.Check(changed > 0 && changed < total, $"the cap acts on some frames only ({changed} of {total})");
		// the 16:9 picture near FD's right blast zone, Melee's interest at the camera bound (170 u): moved left until its edge is the blast line
		{
			int w = 1920, h = 1080; var view = new CameraRig.Viewport(0, 0, w, h);
			double zoom = h / (200 * 3.5);
			var f = CameraRig.WithZoom(new CameraFrame { Active = true, Source = CameraSource.Melee, CenterX = 170 * 3.5, CenterY = -12 * 3.5, Zoom = zoom }, zoom, w, h, view);
			var g = I.Cap ? BlastZoneView.Cap(f, view, w, h, BlastL, BlastT, BlastR, BlastB, out _) : f;
			double right = g.CenterX + w * 0.5 / g.Zoom;
			T.Check(Math.Abs(right - BlastR) < 1e-6, $"FD 1920x1080, interest at x 170 u: the right edge is the blast line ({right / 3.5:F1} u, before {(f.CenterX + w * 0.5 / f.Zoom) / 3.5:F1} u)");
		}
		// a box smaller than the picture: zoom in until it fits
		{
			int w = 1920, h = 1080; var view = new CameraRig.Viewport(0, 0, w, h);
			var f = CameraRig.WithZoom(new CameraFrame { Active = true, Source = CameraSource.Melee, CenterX = 0, CenterY = 0, Zoom = 0.9 }, 0.9, w, h, view);
			var g = I.Cap ? BlastZoneView.Cap(f, view, w, h, BlastL, BlastT, BlastR, BlastB, out _) : f;
			T.Check(g.Zoom > f.Zoom && w / g.Zoom <= BlastR - BlastL + 1e-6 && h / g.Zoom <= BlastB - BlastT + 1e-6, $"a picture bigger than the blast box is zoomed in to fit (zoom {f.Zoom:F3} -> {g.Zoom:F3})");
		}
		// an inactive frame (Terraria's camera) is never touched
		{
			var f = new CameraFrame { Active = false, CenterX = 5000 };
			var g = BlastZoneView.Cap(f, new CameraRig.Viewport(0, 0, 800, 600), 800, 600, BlastL, BlastT, BlastR, BlastB, out bool capped);
			T.Check(!capped && g.CenterX == 5000, "an inactive frame is untouched");
		}
	}

	// ------------------------------------------------------------------ rows 42 / 44: the explosion at the visible edge
	static void Explosions()
	{
		T.Section("rows 42 / 44: the blast-zone explosion at the visible edge");
		// Melee's turns (ft_0D31.c: DeadLeft -pi/2, DeadRight pi/2, DeadDown 0, DeadUp pi)
		T.Check(BlastZoneView.AngleOf(KoSide.Left) == -MathF.PI / 2 && BlastZoneView.AngleOf(KoSide.Right) == MathF.PI / 2 && BlastZoneView.AngleOf(KoSide.Bottom) == 0f
		        && BlastZoneView.AngleOf(KoSide.Top) == MathF.PI, "the four turns are ft_0D31.c's");
		T.Check(BlastZoneView.SideOf(-250, 10, -246, 246, -140, 188) == KoSide.Left && BlastZoneView.SideOf(251, 50, -246, 246, -140, 188) == KoSide.Right
		        && BlastZoneView.SideOf(30, -145, -246, 246, -140, 188) == KoSide.Bottom && BlastZoneView.SideOf(-30, 190, -246, 246, -140, 188) == KoSide.Top, "the side crossed");
		T.Check(BlastZoneView.IsKoBlast("EfCoData", 25) && BlastZoneView.IsKoBlast("EfCoData", 26) && !BlastZoneView.IsKoBlast("EfCoData", 24) && !BlastZoneView.IsKoBlast("EfFxData", 25),
		        "EfCoData models 25 / 26 (efSync 0x42B / 0x42C) are the blast-zone explosion");
		var rng = new Random(42);
		float bl = -246, br = 246, bb = -140, bt = 188;
		foreach (var (w, h) in Matrix)
			foreach (var cfg in Aspects)
			{
				ViewportAspect a = ViewportMath.EffectiveAspect(w, h, cfg);
				PixelRect content = ViewportMath.ContentRect(w, h, a);
				var view = new CameraRig.Viewport(content.X, content.Y, content.Width, content.Height);
				for (int n = 0; n < 30; n++)
				{
					// a capped frame (the picture inside the blast zones), as MeleeCameraSystem draws with the anchor
					double viewU = 120 + rng.NextDouble() * 210, zoom = content.Height / (viewU * 3.5);
					double cx = rng.NextDouble() * 1400 - 700, cy = rng.NextDouble() * 900 - 500;
					var f = CameraRig.WithZoom(new CameraFrame { Active = true, Source = CameraSource.Melee, CenterX = cx, CenterY = cy, Zoom = zoom }, zoom, w, h, view);
					f = BlastZoneView.Cap(f, view, w, h, BlastL, BlastT, BlastR, BlastB, out _);
					float vl = (float)((f.CenterX - content.Width * 0.5 / f.Zoom) / 3.5), vr = (float)((f.CenterX + content.Width * 0.5 / f.Zoom) / 3.5);
					float vt = (float)(-(f.CenterY - content.Height * 0.5 / f.Zoom) / 3.5), vb = (float)(-(f.CenterY + content.Height * 0.5 / f.Zoom) / 3.5);
					// Melee's explosion: cur_pos just past a blast line, the other axis clamped to the blast range
					KoSide side = (KoSide)rng.Next(4);
					float x = side == KoSide.Left ? bl - (float)rng.NextDouble() * 6 : side == KoSide.Right ? br + (float)rng.NextDouble() * 6 : (float)(rng.NextDouble() * (br - bl) + bl);
					float y = side == KoSide.Bottom ? bb - (float)rng.NextDouble() * 6 : side == KoSide.Top ? bt + (float)rng.NextDouble() * 6 : (float)(rng.NextDouble() * (bt - bb) + bb);
					var reloc = new KoBlastRelocator();
					reloc.BeginFrame();
					reloc.Offset((uint)(n + 1), 50, x, y, I.Relocate, bl, br, bb, bt, vl, vr, vb, vt, out float dx, out float dy);
					reloc.EndFrame();
					float ex = x + dx, ey = y + dy;
					bool onEdge = side == KoSide.Left ? Math.Abs(ex - vl) < 1e-3 : side == KoSide.Right ? Math.Abs(ex - vr) < 1e-3 : side == KoSide.Bottom ? Math.Abs(ey - vb) < 1e-3 : Math.Abs(ey - vt) < 1e-3;
					bool within = ex >= vl - 1e-3 && ex <= vr + 1e-3 && ey >= vb - 1e-3 && ey <= vt + 1e-3;
					T.Check(onEdge && within, $"{w}x{h} {cfg}: {side} explosion at ({ex:F1},{ey:F1}) on the visible edge [{vl:F1},{vr:F1}]x[{vb:F1},{vt:F1}]");
					// the cap keeps the blast line at or beyond the visible edge: the explosion only ever moves inwards
					bool inwards = side == KoSide.Left ? dx >= -1e-3 : side == KoSide.Right ? dx <= 1e-3 : side == KoSide.Bottom ? dy >= -1e-3 : dy <= 1e-3;
					T.Check(inwards, $"{w}x{h}: the explosion moves inwards (dx {dx:F2}, dy {dy:F2})");
				}
			}
		// decided once, then held: the camera moving afterwards does not drag it; forgotten when gone; a reused address decides again
		{
			var r = new KoBlastRelocator();
			r.BeginFrame(); r.Offset(77, 50, -250, 20, true, bl, br, bb, bt, -150, 150, -60, 120, out float d1x, out float d1y); r.EndFrame();
			r.BeginFrame(); r.Offset(77, 49, -250, 20, true, bl, br, bb, bt, -100, 200, -60, 120, out float d2x, out float d2y); r.EndFrame();
			T.Check(d1x == 100f && d1y == 0f && d2x == d1x && d2y == d1y, $"held for the explosion's life ({d1x},{d1y}) then ({d2x},{d2y})");
			r.BeginFrame(); r.EndFrame();
			r.BeginFrame(); r.Offset(77, 50, -250, 20, true, bl, br, bb, bt, -100, 200, -60, 120, out float d3x, out _); r.EndFrame();
			T.Check(d3x == 150f, $"a uid gone for a frame is a new explosion ({d3x})");
			r.BeginFrame(); r.Offset(77, 60, -250, 20, true, bl, br, bb, bt, -200, 200, -60, 120, out float d4x, out _); r.EndFrame();
			T.Check(d4x == 50f, $"a uid whose lifetime grows is a new explosion ({d4x})");
			var q = new KoBlastRelocator();
			q.BeginFrame(); q.Offset(5, 50, -250, 20, false, bl, br, bb, bt, -150, 150, -60, 120, out float e1, out _); q.EndFrame();
			q.BeginFrame(); q.Offset(5, 49, -250, 20, true, bl, br, bb, bt, -150, 150, -60, 120, out float e2, out _); q.EndFrame();
			T.Check(e1 == 0f && e2 == 0f, "seen once without a place (no anchor / picture): stays put for its life");
		}
		// row 42: the camera-limit KO's explosion at the visible edge it left by (the magnifier's edge), the other axis clamped
		foreach (var (x, y, side) in new[] { (130f, 20f, KoSide.Right), (-140f, 30f, KoSide.Left), (-140f, 200f, KoSide.Top), (10f, -90f, KoSide.Bottom), (50f, 160f, KoSide.Top) })
		{
			float vl = -100, vr = 100, vb = -50, vt = 70;
			KoSide s = BlastZoneView.SideOf(x, y, vl, vr, vb, vt);
			var spot = BlastZoneView.AtVisibleEdge(x, y, s, vl, vr, vb, vt);
			T.Check(s == side && spot.X >= vl && spot.X <= vr && spot.Y >= vb && spot.Y <= vt && spot.Angle == BlastZoneView.AngleOf(side), $"camera-limit KO at ({x},{y}): {spot}");
		}
		T.Check(KoEffectNative.Spawn(0, new KoBlastSpot(0, 0, 0, KoSide.Bottom), KoEffectNative.FlagSound) < 0 && !KoEffectNative.Available, "without the export nothing is spawned (an error code, no throw)");
	}

	// ------------------------------------------------------------------ N13 arbiter (g6, adapted to row 43)
	static NativeHostView.Box Box(float x, float y) => new() { Left = x - 5, Right = x + 5, Bottom = y, Top = y + 15, PosX = x, PosY = y };

	static void RespawnCameraRegression()
	{
		T.Section("respawn-camera: pending lives and first visibility");
		var ar = NewArbiter();
		for (uint f = 1; f <= 400; f++)
		{
			var i = In(f); Put(ref i, 0, 0, 0); Put(ref i, 1, 150, 0);
			T.Check(ar.Step(i) < 0 && ar.OffscreenBits == 2, "unseen life magnified but never KO'd");
		}
		var enter = In(401); Put(ref enter, 0, 0, 0); Put(ref enter, 1, 0, 0); ar.Step(enter);
		for (uint f = 402; f <= 460; f++) { var i = In(f); Put(ref i, 0, 0, 0); Put(ref i, 1, 150, 0); T.Check(ar.Step(i) < 0, "full grace after entering"); }
		var due = In(461); Put(ref due, 0, 0, 0); Put(ref due, 1, 150, 0); T.Check(ar.Step(due) == 1, "normal KO armed after entry");
		T.Check(TerrasmashModes.HostPictureMode(false, true) == 1, "camera limit publishes host picture mode 1");
		T.Check(TerrasmashModes.HostPictureMode(true, false) == 1, "anchor publishes host picture mode 1");
		T.Check(TerrasmashModes.HostPictureMode(false, false) == 2, "without anchor or camera limit the host view stays mode 2");
		T.Check(TerrasmashModes.PendingHoldFrames(120) == 300, "pending hold is 180 respawn steps plus the 120 margin");
		T.Check(TerrasmashModes.PendingHoldFrames(0) == 0, "no hold cap means no pending cap");
		T.Check(TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Terrasmash, false, true, false), "Terrasmash stamina owes the local respawn");
		T.Check(TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Terrasmash, false, false, true), "Terrasmash Percent KO owes the local respawn");
		T.Check(!TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Terrasmash, true, true, false), "the anchor does not use the world respawn");
		T.Check(!TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Stock, false, true, false)
		        && !TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Time, false, false, false)
		        && !TerrasmashModes.OwesLocalRespawn(TerrasmashMode.Stamina, false, true, false)
		        && !TerrasmashModes.OwesLocalRespawn(TerrasmashMode.BossRush, false, true, false),
			"stock, time, menu stamina and boss rush keep their own rules");
		ar = NewArbiter();
		const uint pendingFrom = 2;
		const int bound = 300;
		uint boundEnd = 0;
		for (uint f = 1; f <= pendingFrom + (uint)bound; f++)
		{
			var i = In(f);
			i.RespawnPending = f >= pendingFrom;
			Put(ref i, 0, 0, 0, alive: f < pendingFrom); Put(ref i, 1, f < pendingFrom ? 0 : 150, 0);
			int r = ar.Step(i);
			if (f < pendingFrom + (uint)bound)
				T.Check(r < 0, "survivor held while respawn pending inside 180+120");
			else
			{
				boundEnd = f;
				T.Check(r == 1 && ar.HoldExpired && i.RespawnPending, "pending hold expires at 180+120 while respawn is still pending");
			}
		}
		T.Check(boundEnd == pendingFrom + bound, "expiry frame is the respawn delay plus the margin");
		ar = NewArbiter();
		for (uint f = 1; f <= 199; f++)
		{
			var i = In(f);
			i.RespawnPending = f > 1 && f < 80;
			Put(ref i, 0, 0, 0, alive: f == 1); Put(ref i, 1, f == 1 ? 0 : 150, 0);
			T.Check(ar.Step(i) < 0, "pending release starts a fresh bounded hold");
		}
		var expired = In(200); Put(ref expired, 1, 150, 0); T.Check(ar.Step(expired) == 1 && ar.HoldExpired, "no pending: bounded hold still expires");
		var content = ViewportMath.ContentRect(3440, 1440, ViewportAspect.Widescreen16x9);
		var c = new ViewportContract(1, 1, 1, 0, 0, 3440, 1440, 3440, 1440, content, ViewportAspect.Widescreen16x9, 1, true, true, 1, 0, 0, 0, 0, cropToContent: true);
		T.Check(c.Bars && c.Visible.X == 440 && c.Visible.Width == 2560, "Terrasmash crop uses 16:9 picture");
		T.Check(c.WithFinalTransform(1, 0, 0, 0, 0, false).Bars, "crop survives final transform");
	}

	// ------------------------------------------------------------------ g52: the shared Terrasmash frame, not the player count
	static void TerrasmashSharedBars()
	{
		T.Section("g52: Terrasmash shared camera keeps a 16:9 frame");
		T.Check(TerrasmashModes.SharedWidescreen(TerrasmashMode.Terrasmash, false, true), "Terrasmash with the shared camera crops to 16:9");
		T.Check(!TerrasmashModes.SharedWidescreen(TerrasmashMode.Terrasmash, true, true), "the anchor does not use the shared crop");
		T.Check(!TerrasmashModes.SharedWidescreen(TerrasmashMode.Terrasmash, false, false), "the shared camera off does not crop");
		foreach (TerrasmashMode m in new[] { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush })
			T.Check(!TerrasmashModes.SharedWidescreen(m, false, true), $"{m} does not use the shared crop");
		T.Check(!ViewportMath.ForcesWidescreen(TerrasmashMode.Terrasmash) && ViewportMath.ForcesWidescreen(TerrasmashMode.BossRush),
			"row 118 stays Boss Rush only; the shared frame is a separate force");

		foreach (int humans in new[] { 0, 1, 2, 4 })
		{
			bool sharedHeld = TerrasmashModes.UpdateSharedHold(false, true, TerrasmashMode.Terrasmash, false, true, false, humans);
			bool kept = TerrasmashModes.UpdateSharedHold(true, true, TerrasmashMode.Terrasmash, false, false, false, humans);
			bool anchored = TerrasmashModes.UpdateSharedHold(true, true, TerrasmashMode.Terrasmash, true, true, true, humans);
			bool meleeOff = TerrasmashModes.UpdateSharedHold(true, false, TerrasmashMode.Terrasmash, false, true, true, humans);
			bool stock = TerrasmashModes.UpdateSharedHold(true, true, TerrasmashMode.Stock, false, true, true, humans);
			T.Check(sharedHeld && kept && !anchored && !meleeOff && !stock, $"humans {humans}: the shared hold ignores the count");
			bool crop = TerrasmashModes.SharedWidescreen(TerrasmashMode.Terrasmash, false, sharedHeld);
			ViewportAspect played = ViewportMath.AspectFor(3440, 1440, ViewportAspect.Widescreen16x9, ViewportMath.ForcesWidescreen(TerrasmashMode.Terrasmash), crop);
			PixelRect content = ViewportMath.ContentRect(3440, 1440, played);
			bool active = humans != 0;
			var c = new ViewportContract(1, 1, 1, 0, 0, 3440, 1440, 3440, 1440, content, played, 1f, active, true, 1, 0, 0, 0, 0, cropToContent: crop);
			bool paint = ViewportMath.BarsWanted(true, c.Bars, c.Active, c.BackBufferWidth, c.BackBufferHeight, false, false, crop, c.CropToContent, 3440, 1440, content);
			T.Check(sharedHeld && crop && played == ViewportAspect.Widescreen16x9 && paint && c.Bars && c.Visible.X == 440 && c.Visible.Width == 2560,
				$"humans {humans} active {active}: the crop ignores the count and an inactive frame still has bars");
		}

		foreach (bool limit in new[] { false, true })
		{
			T.Check(TerrasmashModes.SharedWidescreen(TerrasmashMode.Terrasmash, false, true), $"camera limit {limit}: the crop does not read it");
			T.Check(TerrasmashModes.SharedPictureMode(false, limit, true) == 1u, $"camera limit {limit}: the shared frame publishes mode 1");
		}
		T.Check(TerrasmashModes.SharedPictureMode(false, false, false) == 2u, "no anchor, no limit, no shared frame: mode 2");
		T.Check(TerrasmashModes.SharedPictureMode(false, true, false) == 1u, "the camera limit alone still publishes mode 1");
		T.Check(TerrasmashModes.SharedPictureMode(true, false, false) == 1u, "the anchor alone still publishes mode 1");
		T.Check(TerrasmashModes.HostPictureMode(false, false) == 2u, "HostPictureMode(false, false) stays mode 2");
		T.Check(TerrasmashModes.HostPictureMode(false, true) == 1u, "HostPictureMode(false, true) stays mode 1");

		foreach (var (w, h) in new[] { (800, 600), (1024, 768), (1366, 768), (1920, 1080), (1920, 1200), (2560, 1080), (3440, 1440) })
			foreach (ViewportAspect cfg in Aspects)
				foreach (bool shared in new[] { false, true })
					foreach (bool anchor in new[] { false, true })
					{
						bool crop = TerrasmashModes.SharedWidescreen(TerrasmashMode.Terrasmash, anchor, shared);
						ViewportAspect played = ViewportMath.AspectFor(w, h, cfg, ViewportMath.ForcesWidescreen(TerrasmashMode.Terrasmash), crop);
						PixelRect content = ViewportMath.ContentRect(w, h, played);
						PixelRect band = WidescreenMath.Viewport16x9(w, h);
						if (crop)
						{
							T.Check(played == ViewportAspect.Widescreen16x9 && Same(content, band),
								$"{w}x{h} option {cfg}: the shared frame plays the 16:9 area");
							bool margin = content.X > 0 || content.Y > 0 || content.Width < w || content.Height < h;
							foreach (float ui in new[] { 0.75f, 1f, 2f })
							{
								var c = new ViewportContract(1, 1, 1, 0, 0, w, h, w, h, content, played, ui, true, true, 1, 0, 0, 0, 0, cropToContent: true);
								PixelRect want = margin ? content : new PixelRect(0, 0, w, h);
								T.Check(c.Bars == margin && Same(c.Visible, want), $"{w}x{h} option {cfg} ui {ui}: bars {c.Bars} visible {c.Visible}");
							}
						}
						else if (ViewportMath.Is4By3(w, h))
							T.Check(played == ViewportAspect.Standard4x3 && content.X == 0 && content.Y == 0 && content.Width == w && content.Height == h,
								$"{w}x{h} anchor {anchor} shared {shared}: a 4:3 screen stays full without the shared frame");
						else if (cfg == ViewportAspect.Standard4x3 && w == 1920 && h == 1080)
							T.Check(content.X == 240 && content.Y == 0 && content.Width == 1440 && content.Height == 1080,
								"1920x1080 option 4:3 without the shared frame stays the 4:3 picture");
					}

		PixelRect wide = ViewportMath.ContentRect(3440, 1440, ViewportAspect.Widescreen16x9);
		var held = new ViewportContract(1, 1, 1, 0, 0, 3440, 1440, 3440, 1440, wide, ViewportAspect.Widescreen16x9, 1f, false, true, 1, 0, 0, 0, 0, cropToContent: true);
		T.Check(held.Bars && held.Visible.X == 440 && held.Visible.Width == 2560, "an inactive shared frame still draws the 16:9 bars");
		var final = held.WithFinalTransform(2, 10, 20, 0.1, 0.2, true);
		T.Check(!final.Active && final.CropToContent && final.Bars && final.Visible.Width == 2560, "the inactive crop survives the final transform");
		var anchorOff = new ViewportContract(1, 1, 1, 0, 0, 3440, 1440, 3440, 1440, wide, ViewportAspect.Widescreen16x9, 1f, false, true, 1, 0, 0, 0, 0, anchored: true);
		T.Check(!anchorOff.Bars && anchorOff.Visible.Width == 3440, "an inactive anchor does not draw bars");
		T.Check(!ViewportMath.BarsWanted(true, anchorOff.Bars, anchorOff.Active, anchorOff.BackBufferWidth, anchorOff.BackBufferHeight,
			true, false, false, anchorOff.CropToContent, 3440, 1440, wide),
			"inactive anchor, screen equals the back buffer: BarsWanted does not paint the margin");
		T.Check(!ViewportMath.BarsWanted(true, anchorOff.Bars, anchorOff.Active, anchorOff.BackBufferWidth, anchorOff.BackBufferHeight,
			false, true, false, false, 3440, 1440, wide),
			"inactive camera limit, screen equals the back buffer: BarsWanted does not paint the margin");
		T.Check(ViewportMath.BarsWanted(true, held.Bars, held.Active, held.BackBufferWidth, held.BackBufferHeight,
			false, false, true, held.CropToContent, 3440, 1440, wide),
			"inactive shared frame, same sizes: BarsWanted still paints");
		T.Check(ViewportMath.BarsWanted(true, false, false, 3440, 1440,
			false, false, true, false, 3440, 1440, wide),
			"same sizes, contract bars off, shared frame only: BarsWanted paints");
		T.Check(ViewportMath.BarsWanted(true, false, false, 3440, 1440,
			false, false, false, true, 3440, 1440, wide),
			"same sizes, contract bars off, published crop only: BarsWanted paints");
		var explore = new ViewportContract(1, 1, 1, 0, 0, 3440, 1440, 3440, 1440, wide, ViewportAspect.Widescreen16x9, 1f, true, true, 1, 0, 0, 0, 0);
		T.Check(!explore.Bars && explore.Visible.Width == 3440, "exploring without the shared frame does not draw bars");
		T.Check(!explore.Bars && ViewportMath.BarsWanted(true, explore.Bars, explore.Active, explore.BackBufferWidth, explore.BackBufferHeight,
			false, true, false, explore.CropToContent, 3440, 1440, wide),
			"camera limit with the contract active and the same sizes: BarsWanted asks for the margin");
		T.Check(ViewportMath.BarsWanted(false, false, false, 3440, 1440, true, false, false, false, 3440, 1440, wide),
			"no published contract, anchor placed, sizes equal: BarsWanted asks for the margin");

		PixelRect full = new PixelRect(0, 0, 1920, 1080);
		T.Check(ViewportMath.BarsOnScreen(false, 3440, 1440, wide, true), "a screen that is still ultrawide paints bars while the frame is requested");
		T.Check(!ViewportMath.BarsOnScreen(false, 1920, 1080, full, true), "a 16:9 screen leaves no bars");
		T.Check(ViewportMath.BarsOnScreen(true, 0, 0, full, false), "a published contract with bars wins");
		T.Check(!ViewportMath.BarsOnScreen(false, 3440, 1440, wide, false), "no frame requested: the margin is not painted");
		T.Check(!ViewportMath.BarsOnScreen(false, 0, 0, wide, true), "a zero screen does not paint");
		ViewportAspect widePlayed = ViewportMath.AspectFor(2560, 1080, ViewportAspect.Widescreen16x9, false, false);
		PixelRect wideScreen = ViewportMath.ContentRect(2560, 1080, widePlayed);
		var waitWide = new ViewportContract(1, 1, 1, 0, 0, 1920, 1080, 2560, 1080, full, ViewportAspect.Widescreen16x9, 1f, false, true, 1, 0, 0, 0, 0, anchored: true);
		T.Check(!waitWide.Bars && ViewportMath.BarsWanted(true, waitWide.Bars, waitWide.Active, waitWide.BackBufferWidth, waitWide.BackBufferHeight,
			true, false, false, waitWide.CropToContent, 2560, 1080, wideScreen),
			"inactive anchor, screen width differs from the back buffer: BarsWanted paints while the screen catches up");
		T.Check(!ViewportMath.BarsWanted(true, waitWide.Bars, waitWide.Active, waitWide.BackBufferWidth, waitWide.BackBufferHeight,
			false, false, false, false, 2560, 1080, wideScreen),
			"screen width differs from the back buffer and no frame was asked: the margin is not painted");
		ViewportAspect tallPlayed = ViewportMath.AspectFor(1920, 1200, ViewportAspect.Widescreen16x9, false, false);
		PixelRect tallScreen = ViewportMath.ContentRect(1920, 1200, tallPlayed);
		var waitTall = new ViewportContract(1, 1, 1, 0, 0, 1920, 1080, 1920, 1200, full, ViewportAspect.Widescreen16x9, 1f, false, true, 1, 0, 0, 0, 0, anchored: true);
		T.Check(!waitTall.Bars && ViewportMath.BarsWanted(true, waitTall.Bars, waitTall.Active, waitTall.BackBufferWidth, waitTall.BackBufferHeight,
			true, false, false, waitTall.CropToContent, 1920, 1200, tallScreen),
			"inactive anchor, screen height differs from the back buffer: BarsWanted paints while the screen catches up");
		T.Check(!ViewportMath.BarsWanted(true, waitTall.Bars, waitTall.Active, waitTall.BackBufferWidth, waitTall.BackBufferHeight,
			false, false, false, false, 1920, 1200, tallScreen),
			"screen height differs from the back buffer and no frame was asked: the margin is not painted");
		T.Check(WidescreenMath.Viewport16x9(800, 600).Y == 75 && WidescreenMath.Viewport16x9(800, 600).Height == 450, "800x600 16:9 is the 800x450 band");
		T.Check(WidescreenMath.Viewport16x9(3440, 1440).X == 440 && WidescreenMath.Viewport16x9(3440, 1440).Width == 2560, "3440x1440 16:9 is 2560 wide at x 440");
	}

	static CameraLimitInput In(uint frame, uint epoch = 1, int spawn = 1, bool enabled = true)
		=> new()
		{
			Enabled = enabled, Epoch = epoch, Spawn = spawn, Frame = frame, HaveViews = true,
			ViewLeft = -100, ViewRight = 100, ViewBottom = -50, ViewTop = 70,
			TargetLeft = -100, TargetRight = 100, TargetBottom = -50, TargetTop = 70,
			Slots = new CameraLimitSlot[4],
		};

	static void Put(ref CameraLimitInput i, int slot, float x, float y, int port = -1, int life = 1, bool alive = true, bool box = true)
		=> i.Slots[slot] = new CameraLimitSlot { Present = true, Alive = alive, HasBox = box, Port = port < 0 ? slot : port, LifeEpoch = life, PosX = x, PosY = y, Box = Box(x, y) };

	static CameraLimitArbiter NewArbiter()
	{
		var ar = new CameraLimitArbiter();
		var r = CameraLimitRules.Default;
		r.Tie = I.Tie;
		r.KeepOneStanding = I.KeepOneStanding;
		r.MaxHoldFrames = I.MaxHoldFrames;
		r.HoldExpiryPerCandidate = I.HoldExpiryPerCandidate;
		ar.Rules = r;
		return ar;
	}

	/// <summary>Accepts every slot the arbiter selected this sample (the system asks the seam for each); returns them.</summary>
	static List<int> Accept(CameraLimitArbiter ar, uint f, bool[] dead = null)
	{
		var got = new List<int>();
		int mask = ar.SelectedMask;
		for (int k = 0; k < 4; k++)
			if ((mask & (1 << k)) != 0) { got.Add(k); ar.NoteKoAccepted(k, f); if (dead != null) dead[k] = true; }
		return got;
	}

	static void Arbiter()
	{
		T.Section("camera-limit arbiter (g6 N13)");
		var rules = CameraLimitRules.Default;
		int grace = rules.GraceFrames;
		T.Check(!CameraLimitArbiter.Outside(Box(0, 0), 0, 0, -100, 100, -50, 70, 0), "inside");
		T.Check(CameraLimitArbiter.Outside(Box(0, 0), 106, 0, -100, 100, -50, 70, 0), "moved past the right edge");
		T.Check(!CameraLimitArbiter.Outside(Box(0, 0), 110, 0, -100, 100, -50, 70, 8), "within the margin is not beyond");
		{
			var ar = NewArbiter(); int ko = -1;
			for (uint f = 1; f <= 400; f++) { var i = In(f); i.TargetLeft = -400; i.TargetRight = 400; Put(ref i, 0, 0, 0); Put(ref i, 1, 150, 0); int r = ar.Step(i); if (r >= 0) ko = r; }
			T.Check(ko < 0, "A: no KO while the camera can still adapt");
		}
		{
			var ar = NewArbiter(); int koFrame = -1, koSlot = -1;
			for (uint f = 1; f <= 200 && koSlot < 0; f++) { var i = In(f); Put(ref i, 0, 0, 0); Put(ref i, 1, f >= 10 ? 150 : 0, 0); int r = ar.Step(i); if (r >= 0) { koSlot = r; koFrame = (int)f; } }
			T.Check(koSlot == 1 && koFrame == 10 + grace - 1, $"B: slot 1 KO'd at frame {koFrame}");
		}
		{
			var ar = NewArbiter(); int koSlot = -1;
			for (uint f = 1; f <= 400 && koSlot < 0; f++) { var i = In(f); Put(ref i, 0, f >= 20 ? -500 : 0, 0); Put(ref i, 1, f >= 10 ? 150 : 0, 0); int r = ar.Step(i); if (r >= 0) koSlot = r; }
			T.Check(koSlot == 1, $"C: P2 first out wins over the farther P1: got {koSlot}");
		}
		{
			var ar = NewArbiter(); int koSlot = -1;
			for (uint f = 1; f <= 400 && koSlot < 0; f++) { var i = In(f); Put(ref i, 0, f >= 5 && f < 30 ? -150 : f >= 40 ? -150 : 0, 0); Put(ref i, 1, f >= 20 ? 150 : 0, 0); int r = ar.Step(i); if (r >= 0) koSlot = r; }
			T.Check(koSlot == 1, $"E: re-entry cleared slot 0's priority: got {koSlot}");
		}
		{
			var ar = NewArbiter(); int koFrame = -1;
			for (uint f = 1; f <= 400 && koFrame < 0; f++) { var i = In(f, epoch: f >= 50 ? 2u : 1u); Put(ref i, 0, 0, 0); Put(ref i, 1, f >= 10 ? 150 : 0, 0); int r = ar.Step(i); if (r >= 0) koFrame = (int)f; }
			T.Check(koFrame == 50 + grace - 1, $"F: a picture epoch change (resize / teleport / key G) restarts the count: KO at {koFrame}");
		}
		{
			var ar = NewArbiter(); int koSlot = -1;
			for (uint f = 1; f <= 400 && koSlot < 0; f++) { var i = In(f); Put(ref i, 0, f >= 5 ? -150 : 0, 0, life: f >= 30 ? 2 : 1); Put(ref i, 1, f >= 20 ? 150 : 0, 0); int r = ar.Step(i); if (r >= 0) koSlot = r; }
			T.Check(koSlot == 1, $"G: a new life does not inherit the old priority: got {koSlot}");
		}
		{
			var ar = NewArbiter(); var kos = new List<(uint F, int S)>();
			for (uint f = 1; f <= 400; f++) { var i = In(f); Put(ref i, 0, f >= 20 ? -150 : 0, 0); Put(ref i, 1, f >= 10 ? 150 : 0, 0); if (ar.Step(i) >= 0) foreach (int k in Accept(ar, f)) kos.Add((f, k)); }
			T.Check(kos.Count >= 2 && kos.TrueForAll(k => k.S == 1), $"J2: a lost KO re-arms P2 (out first), never P1 ({kos.Count} KOs)");
		}
		{
			var ar = NewArbiter(); int asks = 0;
			for (uint f = 1; f <= 400; f++) { var i = In(f); Put(ref i, 0, 0, 0); Put(ref i, 1, f == 1 ? 0 : 150, 0); int r = ar.Step(i); if (r >= 0) { asks++; ar.NoteKoRefused(r); } }
			T.Check(asks == 400 - grace && ar.StateOf(1).FirstExitFrame == 2, $"K: refused -> asked every sample, seniority kept ({asks})");
		}
	}

	// ------------------------------------------------------------------ row 43: fairness (3-4 players, ties, respawns)
	/// <summary>One N13 match: per frame the positions of four slots; respawns bump the epoch only in the control (the rule before row 43).</summary>
	/// <summary>Round 2: the arbiter of the last <see cref="Match"/> (its seniority after the run).</summary>
	static CameraLimitArbiter LastAr;

	// Historical bounded-hold fixtures leave RespawnPending false; RespawnCameraRegression covers pending lives explicitly.
	static List<(uint F, int S)> Match(Func<uint, int, (float X, float Y, bool Present)> where, uint[] respawnFrames = null, int frames = 600,
	                                   int others = 0, List<(uint F, int Mask)> holds = null)
	{
		var ar = LastAr = NewArbiter();
		var kos = new List<(uint F, int S)>();
		var dead = new bool[4];
		var deadAt = new uint[4];
		uint epoch = 1;
		var lives = new int[] { 1, 1, 1, 1 };
		for (uint f = 1; f <= frames; f++)
		{
			if (respawnFrames != null && Array.IndexOf(respawnFrames, f) >= 0 && !I.RespawnKeepsSeniority) epoch++;   // CutForDiscontinuity bumped it
			var i = In(f, epoch);
			i.OthersStanding = others;
			for (int k = 0; k < 4; k++)
			{
				var (x, y, present) = where(f, k);
				if (!present) continue;
				// a KO'd fighter is back 180 frames later (the lifecycle's 3 s) at the centre, a new life
				if (dead[k] && f - deadAt[k] >= 180) { dead[k] = false; lives[k]++; if (!I.RespawnKeepsSeniority) epoch++; }
				Put(ref i, k, dead[k] || (lives[k] > 1 && f - deadAt[k] == 180) ? 0 : x, dead[k] || (lives[k] > 1 && f - deadAt[k] == 180) ? 0 : y, life: lives[k], alive: !dead[k]);
			}
			if (ar.Step(i) >= 0)
				foreach (int k in Accept(ar, f, dead)) { kos.Add((f, k)); deadAt[k] = f; }
			if (ar.HeldMask != 0)
				holds?.Add((f, ar.HeldMask));
		}
		return kos;
	}

	static string Show(List<(uint F, int S)> kos) => string.Join(" ", kos.Select(k => $"P{k.S + 1}@{k.F}"));

	static void Fairness()
	{
		T.Section("row 43: fairness");
		int grace = CameraLimitRules.Default.GraceFrames, cool = CameraLimitRules.Default.KoCooldownFrames;
		// 1. an exact tie never goes to P1 alone: both leave on frame 10 (P3 still standing) -> both KO'd in the same sample
		//    (round 2: with nobody else standing the tie is held instead, KeepOneStanding below)
		{
			var kos = Match((f, k) => (k == 0 ? (f >= 10 ? -150f : 0f) : k == 1 ? (f >= 10 ? 150f : 0f) : 0f, 0f, k < 3), frames: 120);
			T.Check(kos.Count == 2 && kos[0].F == kos[1].F && kos[0].F == 10 + (uint)grace - 1, $"tie P1/P2 (P3 standing): both KO'd together at {10 + grace - 1}: {Show(kos)}");
		}
		// 2. four players: P1, P2 and P4 leave on frame 50, P3 stays: the three together, P3 never
		{
			var kos = Match((f, k) => (k == 2 ? 0f : f >= 50 ? (k % 2 == 0 ? -150f : 150f) : 0f, k == 3 && f >= 50 ? 100f : 0f, true), frames: 200);
			T.Check(kos.Count == 3 && kos.TrueForAll(x => x.F == 50 + (uint)grace - 1) && !kos.Exists(x => x.S == 2), $"4 players, a 3-way tie: all three at once, P3 never: {Show(kos)}");
		}
		// 3. three players: P3 (port 3) leaves at 100, P2 at 120; P1 dies and respawns in between (frame 150): P3 first, then P2
		{
			var kos = Match((f, k) => (k == 2 ? (f >= 100 ? 150f : 0f) : k == 1 ? (f >= 120 ? -150f : 0f) : 0f, 0f, k < 3), respawnFrames: new uint[] { 150 }, frames: 300);
			T.Check(kos.Count >= 2 && kos[0].S == 2 && kos[0].F == 100 + (uint)grace - 1 && kos[1].S == 1 && kos[1].F == kos[0].F + (uint)cool,
			        $"3 players: seniority kept across P1's respawn (P3@{100 + grace - 1}, P2 right after the cooldown): {Show(kos)}");
		}
		// 4. four players: P4 leaves at 30, P1 at 60; P2 respawns at 70 (before either is due): P4 first, never P1 by a reset tie
		{
			var kos = Match((f, k) => (k == 3 ? (f >= 30 ? 150f : 0f) : k == 0 ? (f >= 60 ? -150f : 0f) : 0f, 0f, true), respawnFrames: new uint[] { 70 }, frames: 300);
			T.Check(kos.Count >= 2 && kos[0].S == 3 && kos[0].F == 30 + (uint)grace - 1 && kos[1].S == 0, $"4 players: P4 (out first) before P1 across P2's respawn: {Show(kos)}");
		}
		// 5. three players: P2 out at 5 alone, P1 and P4 tied at 10: P2 first, then P1 and P4 together. Round 2 (117): after the
		//    cooldown P1 and P4 are everybody still standing (P2 is down), so they are held; round 3: for 120 frames (P2 is back only
		//    after its 180), then together
		{
			int hold = CameraLimitRules.Default.MaxHoldFrames;
			var kos = Match((f, k) => (k == 1 ? (f >= 5 ? 150f : 0f) : k == 0 ? (f >= 10 ? -150f : 0f) : k == 3 ? (f >= 10 ? -150f : 0f) : 0f, 0f, k != 2), frames: 300);
			T.Check(kos.Count >= 3 && kos[0].S == 1 && kos[1].F == kos[2].F && kos[1].F == kos[0].F + (uint)cool + (uint)hold && new[] { kos[1].S, kos[2].S }.OrderBy(s => s).SequenceEqual(new[] { 0, 3 }),
			        $"P2 first, then the P1/P4 tie together after {hold} frames held ({kos.FirstOrDefault().F + cool + hold}): {Show(kos)}");
		}
		// 6. the PictureEpoch: a respawn cut does not bump it (MeleeCameraSystem.CutForRespawn); this test models it in Match.
		T.Check(I.RespawnKeepsSeniority, "a respawn keeps the picture epoch (CutForRespawn, LocalRespawn.cs)");
	}

	// ------------------------------------------------------------------ U10 (g6)
	static void Membership()
	{
		T.Section("boss camera membership (g6 U10)");
		BossCameraMembership.Query Q(bool arena, bool second, bool following, bool boss, bool enabled = true)
			=> BossCameraMembership.FromProduction(new BossCameraMembership.Production
			{
				NativeBossEnabled = enabled, UseMeleeCamera = true, FighterReady = true, ExplicitArena = arena, SecondLocalHuman = second,
				Following = following, TerrariaBossAlive = boss, Source = CameraSource.Melee,
			});
		T.Check(BossCameraMembership.Admit(Q(arena: true, second: false, following: false, boss: true)), "anchor + 1 human + boss alive -> followed");
		T.Check(!BossCameraMembership.Admit(Q(arena: false, second: false, following: true, boss: true, enabled: false)), "explorer camera, native boss camera off -> not followed");
	}

	// ------------------------------------------------------------------ URGENT: the phantom victim never moves the host camera
	/// <summary>
	/// The host side of the URGENT fix (MeleeCameraSystem.OnAfterStep masks MeleeCore.HiddenSlot out of OnscreenMask): the awake phantom's
	/// on-screen bit (the live trace: OnscreenMask 1 -> 9, slot 3) made CameraRig.FitZoom (exploring, not canonical) zoom out to keep it on
	/// screen while it flew with the thrown enemy. With the bit masked the fit is the lone fighter's.
	/// </summary>
	static void PhantomHost()
	{
		T.Section("URGENT: the phantom's on-screen bit");
		// v2.49 integration: both engine-only phantom bits must disappear together, preserving all player slots.
		// (MeleeCore is not compiled into this Terraria-free suite: the mask rule MeleeCameraSystem applies is checked on its value.)
		int hiddenMask = (1 << 4) | (1 << 5);
		uint poolVisible = 0x3Fu;
		if (I.MaskPhantom) poolVisible &= ~(uint)hiddenMask;
		T.Check(poolVisible == 0xFu, "both pooled phantoms excluded while all four player slots stay visible");

		int w = 1920, h = 1080;
		PixelRect content = ViewportMath.ContentRect(w, h, ViewportAspect.Widescreen16x9);
		var view = new CameraRig.Viewport(content.X, content.Y, content.Width, content.Height);
		var state = Camera(300f, 20f);
		state.OnscreenMask = 1u | (1u << 3);                      // P1 and the phantom (slot 3), as v2.47 reports while it is held / thrown
		state.Subject0X = 0; state.Subject0Y = 10; state.Subject3X = 160; state.Subject3Y = 60;   // the thrown enemy's phantom flying away
		uint phantomBit = 1u << 3;
		var masked = state;
		if (I.MaskPhantom) masked.OnscreenMask &= ~phantomBit;
		var snapRaw = new CameraSnapshot { Valid = true, State = state, OriginPxX = 100000, OriginPxY = 50000, Spawn = 1 };
		var snap = new CameraSnapshot { Valid = true, State = masked, OriginPxX = 100000, OriginPxY = 50000, Spawn = 1 };
		double fitRaw = CameraRig.FitZoom(snapRaw, 100000, 50000 - 20 * 3.5, view, new CameraRig.Viewport(0, 0, w, h));
		double fit = CameraRig.FitZoom(snap, 100000, 50000 - 20 * 3.5, view, new CameraRig.Viewport(0, 0, w, h));
		T.Check(double.IsFinite(fitRaw) && fitRaw < 2.0, $"with the phantom's bit the fit zooms out for it (fit {fitRaw:F3})");
		T.Check(fit > fitRaw * 1.5, $"masked (MeleeCore.HiddenSlot), the fit is the lone fighter's ({fit:F3} vs {fitRaw:F3})");
	}

	// ------------------------------------------------------------------ round 2, answer 117: never everybody at once (round 3: for at most 2 s)
	static (float X, float Y, bool Present) Out(bool outside, int k, bool present) => (outside ? (k % 2 == 0 ? -150f : 150f) : 0f, 0f, present);

	static string ShowHolds(List<(uint F, int Mask)> h) => h.Count == 0 ? "none" : $"{h.Count} samples from {h[0].F} to {h[^1].F}, masks {string.Join(",", h.Select(x => $"0x{x.Mask:X}").Distinct())}";

	static bool Together(List<(uint F, int S)> kos, int from, uint frame, params int[] slots)
		=> kos.Count >= from + slots.Length && kos.Skip(from).Take(slots.Length).All(x => x.F == frame)
		   && kos.Skip(from).Take(slots.Length).Select(x => x.S).OrderBy(x => x).SequenceEqual(slots.OrderBy(x => x));

	/// <summary>The first <paramref name="n"/> holds are one continuous run from <paramref name="from"/>, all with <paramref name="mask"/>.</summary>
	static bool HeldRun(List<(uint F, int Mask)> h, uint from, int n, int mask)
		=> h.Count >= n && Enumerable.Range(0, n).All(j => h[j].F == from + (uint)j && h[j].Mask == mask);

	static void KeepOneStanding()
	{
		T.Section("round 2 (117) + round 3 (review R1 finding 3): a tie never KOs everybody still standing, for at most 2 s");
		int grace = CameraLimitRules.Default.GraceFrames, cool = CameraLimitRules.Default.KoCooldownFrames;
		int cap = CameraLimitRules.Default.MaxHoldFrames;
		uint due = 10 + (uint)grace - 1;   // a fighter out from frame 10 is due at 69
		T.Check(CameraLimitRules.Default.KeepOneStanding && cap == 120, $"the default rules keep one standing, for at most 120 frames (2 s): {cap}");

		// ---- 2 players
		{
			// 2a. both leave on frame 10 and stay out: held from 69 for 120 frames (69..188) with their seniority, then BOTH fall together
			//     at 189; back at 369 (out again), a fresh hold of its own 120 frames (428..547), both at 548
			var mid = Match((f, k) => Out(f >= 10, k, k < 2), frames: 150);
			T.Check(mid.Count == 0 && LastAr.HeldMask == 0x3 && LastAr.SelectedMask == 0 && LastAr.StateOf(0).FirstExitFrame == 10 && LastAr.StateOf(1).FirstExitFrame == 10,
			        $"2 players, all tied, frame 150: still held, seniority kept, nothing selected: {Show(mid)}");
			var holds = new List<(uint F, int Mask)>();
			var kos = Match((f, k) => Out(f >= 10, k, k < 2), frames: 600, holds: holds);
			uint fall = due + (uint)cap;   // 189
			T.Check(HeldRun(holds, due, cap, 0x3) && holds.Count == 2 * cap, $"2 players, all tied: held exactly {cap} frames from {due} (and {cap} again after their respawn): {ShowHolds(holds)}");
			T.Check(kos.Count == 4 && Together(kos, 0, fall, 0, 1) && Together(kos, 2, fall + 180 + (uint)grace + (uint)cap, 0, 1),
			        $"2 players, all tied: both together at {fall} (never for ever), and again at {fall + 180 + grace + cap}: {Show(kos)}");
		}
		{
			// 2b. both tied at 10; P1 comes back into the picture at 150 (before the cap): P2 has now been out longer and falls at 150
			var kos = Match((f, k) => Out(f >= 10 && (k != 0 || f < 150), k, k < 2), frames: 300);
			T.Check(kos.Count == 1 && kos[0].S == 1 && kos[0].F == 150, $"2 players: the tie breaks when P1 comes back: P2 alone at 150: {Show(kos)}");
		}
		{
			// 2c. not a tie: P1 out at 10, P2 at 11 -> P1 at 69 (P2 standing); P2 is then the last one standing: held from the end of the
			//     cooldown (99) for 120 frames, then it falls at 219 (P1 is back only at 249)
			var kos = Match((f, k) => Out(k == 0 ? f >= 10 : f >= 11, k, k < 2), frames: 300);
			uint p2 = due + (uint)cool + (uint)cap;
			T.Check(kos.Count == 2 && kos[0] == (due, 0) && kos[1] == (p2, 1), $"2 players: P1 at {due}, the last one standing (P2) held {cap} frames, then at {p2}: {Show(kos)}");
		}
		{
			// 2d. the last one standing is held until somebody stands again, before the cap: P1 at 69 (back at 249, out of the picture
			//     but standing); P2 out from 140, due at 199, held 199..248; P1 standing again at 249 -> P2 falls at 249
			var kos = Match((f, k) => Out(k == 0 ? f >= 10 : f >= 140, k, k < 2), frames: 300);
			T.Check(kos.Count == 2 && kos[0] == (due, 0) && kos[1] == (249u, 1), $"2 players: P2 held while P1 is down, falls when P1 stands again (249): {Show(kos)}");
		}

		// ---- 3 players
		{
			// 3a. all three leave on frame 10: held 120 frames, then the three together at 189
			var holds = new List<(uint F, int Mask)>();
			var kos = Match((f, k) => Out(f >= 10, k, k < 3), frames: 300, holds: holds);
			T.Check(HeldRun(holds, due, cap, 0x7) && kos.Count == 3 && Together(kos, 0, due + (uint)cap, 0, 1, 2),
			        $"3 players, all tied: held {cap} frames ({ShowHolds(holds)}), then the three at {due + cap}: {Show(kos)}");
		}
		{
			// 3b. P1 and P2 tied at 10, P3 stays in the picture: both fall together at 69
			var kos = Match((f, k) => Out(k < 2 && f >= 10, k, k < 3), frames: 200);
			T.Check(kos.Count == 2 && Together(kos, 0, due, 0, 1), $"3 players, P1/P2 tied and P3 standing: both together at {due}: {Show(kos)}");
		}
		{
			// 3c. all three tied at 10; P3 comes back in at 150: P1 and P2 fall together at 150
			var kos = Match((f, k) => Out(f >= 10 && (k != 2 || f < 150), k, k < 3), frames: 300);
			T.Check(kos.Count == 2 && Together(kos, 0, 150, 0, 1), $"3 players, all tied, P3 back at 150: P1/P2 together at 150: {Show(kos)}");
		}
		{
			// 3d. P3 enters at frame 1, leaves at 2 (KO at 61, back at 241); P1/P2 tied at 70 (due 129): held while P3 is down (129..240),
			//     both fall when P3 stands again (241), before the cap
			var kos = Match((f, k) => Out(k == 2 ? f >= 2 && f < 200 : f >= 70, k, k < 3), frames: 300);
			T.Check(kos.Count == 3 && kos[0] == (61u, 2) && Together(kos, 1, 241, 0, 1), $"3 players: P3 at 61, the P1/P2 tie held while P3 is down, both at 241: {Show(kos)}");
		}
		{
			// 3e. the same with P1/P2 tied at 10: held from cooldown end (91) for 120 frames; P3 is not back yet: both at 211
			var kos = Match((f, k) => Out(k == 2 ? f >= 2 && f < 200 : f >= 10, k, k < 3), frames: 300);
			uint at = 61u + (uint)cool + (uint)cap;
			T.Check(kos.Count == 3 && kos[0] == (61u, 2) && Together(kos, 1, at, 0, 1), $"3 players: P3 at 61, the P1/P2 tie held {cap} frames, both at {at} (P3 back only at 241): {Show(kos)}");
		}

		// ---- 4 players
		{
			// 4a. all four leave on frame 10: held 120 frames, then the four together at 189
			var holds = new List<(uint F, int Mask)>();
			var kos = Match((f, k) => Out(f >= 10, k, true), frames: 300, holds: holds);
			T.Check(HeldRun(holds, due, cap, 0xF) && kos.Count == 4 && Together(kos, 0, due + (uint)cap, 0, 1, 2, 3),
			        $"4 players, all tied: held {cap} frames ({ShowHolds(holds)}), then the four at {due + cap}: {Show(kos)}");
		}
		{
			// 4b. P1, P2 and P4 tied at 10, P3 inside: the three together at 69
			var kos = Match((f, k) => Out(k != 2 && f >= 10, k, true), frames: 200);
			T.Check(kos.Count == 3 && Together(kos, 0, due, 0, 1, 3), $"4 players, a 3-way tie with P3 standing: the three at {due}: {Show(kos)}");
		}
		{
			// 4c. all four tied at 10; P4 comes back in at 150: P1, P2 and P3 together at 150
			var kos = Match((f, k) => Out(f >= 10 && (k != 3 || f < 150), k, true), frames: 300);
			T.Check(kos.Count == 3 && Together(kos, 0, 150, 0, 1, 2), $"4 players, all tied, P4 back at 150: the other three at 150: {Show(kos)}");
		}
		{
			// 4d. P4 out alone from 5 (KO'd at 64, back inside at 244); P1-P3 tied at 70 (due 129): held while P4 is down, the three at 244
			uint p4 = 5u + (uint)grace - 1;
			var kos = Match((f, k) => Out(k == 3 ? f >= 5 && f < 200 : f >= 70, k, true), frames: 300);
			T.Check(kos.Count == 4 && kos[0] == (p4, 3) && Together(kos, 1, p4 + 180, 0, 1, 2),
			        $"4 players: P4 first ({p4}), the P1-P3 tie held while P4 is down, the three when P4 stands again ({p4 + 180}): {Show(kos)}");
		}
		{
			// 4e. two ties: P1/P2 at 10, P3/P4 at 20: P1/P2 at 69 (P3/P4 standing); after the cooldown P3/P4 are everybody standing: held
			//     120 frames (99..218), then together at 219 (P1/P2 are back only at 249)
			var kos = Match((f, k) => Out(k < 2 ? f >= 10 : f >= 20, k, true), frames: 300);
			uint at = due + (uint)cool + (uint)cap;
			T.Check(kos.Count == 4 && Together(kos, 0, due, 0, 1) && Together(kos, 2, at, 2, 3), $"4 players, two ties: P1/P2 at {due}, P3/P4 after {cap} frames held ({at}): {Show(kos)}");
		}

		// ---- who counts as standing
		{
			// a CPU still standing (CameraLimitInput.OthersStanding): the two tied humans are not everybody, they fall together
			var kos = Match((f, k) => Out(f >= 10, k, k < 2), frames: 200, others: 1);
			T.Check(kos.Count == 2 && Together(kos, 0, due, 0, 1), $"2 humans tied with a CPU standing: both at {due}: {Show(kos)}");
		}
		{
			// a fighter whose accepted KO has not shown yet is already falling: P1 accepted at 69 (still alive for a few samples), P2 out
			// since 11 is then everybody standing and is held (no cooldown here, so only this rule holds it)
			var ar = NewArbiter();
			var r = ar.Rules; r.KoCooldownFrames = 0; ar.Rules = r;
			int heldP2 = 0, selectedP2 = 0;
			for (uint f = 1; f <= due + 5; f++)
			{
				var i = In(f);
				Put(ref i, 0, f >= 10 ? -150 : 0, 0);
				Put(ref i, 1, f >= 11 ? 150 : 0, 0);
				if (ar.Step(i) >= 0)
				{
					if ((ar.SelectedMask & 2) != 0) selectedP2++;
					if ((ar.SelectedMask & 1) != 0) ar.NoteKoAccepted(0, f);
				}
				if (f > due && ar.HeldMask == 0x2) heldP2++;
			}
			T.Check(selectedP2 == 0 && heldP2 == 5, $"P1's KO accepted but not shown: P2, the last one standing, held ({heldP2} of 5 samples, selected {selectedP2})");
		}
		{
			// a present fighter without a body box this creation is still standing
			var ar = NewArbiter(); int ko = -1;
			for (uint f = 1; f <= 200 && ko < 0; f++)
			{
				var i = In(f);
				Put(ref i, 0, f >= 10 ? -150 : 0, 0);
				Put(ref i, 1, 0, 0, box: false);
				if (ar.Step(i) >= 0) ko = ar.SelectedMask;
			}
			T.Check(ko == 0x1, $"P2 standing without a body box still counts: P1 falls (mask 0x{ko:X})");
		}
		{
			// after the cap, a seam that refuses is asked again EVERY sample (never a new 2 s hold): 2 players tied at 10, refused always
			var ar = NewArbiter(); int asks = 0, expired = 0, otherMask = 0;
			for (uint f = 1; f <= 300; f++)
			{
				var i = In(f);
				Put(ref i, 0, f >= 10 ? -150 : 0, 0);
				Put(ref i, 1, f >= 10 ? 150 : 0, 0);
				if (ar.Step(i) >= 0)
				{
					asks++;
					if (ar.HoldExpired) expired++;
					if (ar.SelectedMask != 0x3) otherMask++;
					for (int k = 0; k < 2; k++) ar.NoteKoRefused(k);
				}
			}
			int want = 300 - (int)(due + (uint)cap) + 1;
			T.Check(asks == want && expired == want && otherMask == 0, $"after {cap} frames held, a refused tie is asked again each sample ({asks} asks, want {want}; expired {expired}; other masks {otherMask})");
		}
	}

	// ------------------------------------------------------------------ round 3 (review R1 finding 2): no string per held sample
	static void HoldAllocations()
	{
		T.Section("round 3 (review R1 finding 2): a held sample allocates nothing");
		var ar = NewArbiter();
		var i = In(1);
		int began = 0, texts = 0, held = 0;
		long measured = -1;
		uint due = 10 + (uint)CameraLimitRules.Default.GraceFrames - 1;
		long before = 0;
		for (uint f = 1; f <= due + 100; f++)
		{
			if (f == due + 5) before = GC.GetAllocatedBytesForCurrentThread();   // warm (JIT, the first log line) before measuring
			i.Frame = f;
			Put(ref i, 0, f >= 10 ? -150 : 0, 0);
			Put(ref i, 1, f >= 10 ? 150 : 0, 0);
			ar.Step(i);
			if (ar.HeldMask != 0)
			{
				held++;
				// what CameraLimitSystem.Sample does on a held sample: the client.log text only when I.BuildsHoldText says so
				if (ar.HoldBegan) began++;
				if (I.BuildsHoldText(ar)) { texts++; _ = ar.HoldText(i.Epoch, f); }
			}
		}
		measured = GC.GetAllocatedBytesForCurrentThread() - before;
		T.Check(began == 1, $"HoldBegan once for one continuous hold ({began})");
		T.Check(texts == 1, $"the hold's text is built once, not per held sample ({texts} texts over {held} held samples)");
		T.Check(measured == 0, $"held samples {due + 5}..{due + 100} allocate nothing ({measured} bytes)");
	}

	// ------------------------------------------------------------------ round 4 (review R2): a refused KO of an expired hold never waits 2 s again
	/// <summary>Sol's repro of review R2 (product-builds\ans-camera\review2-extra\CameraTests.cs, PartialRefusalReview2), ported: the
	/// expired group falls at 189, the seam accepts some slots and refuses others; the refused ones must be asked again right after
	/// the usual cooldown (189 + 30 = 219), not after a new 120-frame hold (339).</summary>
	static void PartialRefusal()
	{
		T.Section("round 4 (review R2): a KO refused after the hold expired is asked again after the cooldown, never after a new 2 s");
		int cool = CameraLimitRules.Default.KoCooldownFrames, cap = CameraLimitRules.Default.MaxHoldFrames;
		uint due = 10 + (uint)CameraLimitRules.Default.GraceFrames - 1, fall = due + (uint)cap, again = fall + (uint)cool;   // 69, 189, 219
		{
			// 2 players: P1 accepted, P2 refused (the reviewer's case)
			var ar = NewArbiter();
			for (uint f = 1; f <= fall; f++) { var i = In(f); Put(ref i, 0, f >= 10 ? -150 : 0, 0); Put(ref i, 1, f >= 10 ? 150 : 0, 0); ar.Step(i); }
			T.Check(ar.SelectedMask == 0x3 && ar.HoldExpired, $"2 players: at {fall} the expired tie is selected together (mask 0x{ar.SelectedMask:X}, expired {ar.HoldExpired})");
			ar.NoteKoAccepted(0, fall); ar.NoteKoRefused(1);
			uint next = 0; int heldAgain = 0;
			for (uint f = fall + 1; f <= fall + 160; f++)
			{
				var i = In(f); Put(ref i, 0, -150, 0, alive: false); Put(ref i, 1, 150, 0);
				int r = ar.Step(i);
				if (ar.HeldMask != 0) heldAgain++;
				if (r >= 0) { next = f; break; }
			}
			T.Check(next == again && heldAgain == 0 && ar.SelectedMask == 0x2 && ar.HoldExpired,
			        $"2 players, P1 accepted and P2 refused: P2 asked again at {next} (want {again}, after the cooldown; held again {heldAgain} samples)");
		}
		{
			// 3 players: P1 accepted, P2 and P3 refused: both asked again together at 219
			var ar = NewArbiter();
			for (uint f = 1; f <= fall; f++)
			{
				var i = In(f);
				for (int k = 0; k < 3; k++) Put(ref i, k, f >= 10 ? (k % 2 == 0 ? -150 : 150) : 0, 0);
				ar.Step(i);
			}
			T.Check(ar.SelectedMask == 0x7 && ar.HoldExpired, $"3 players: at {fall} the expired tie is selected together (mask 0x{ar.SelectedMask:X})");
			ar.NoteKoAccepted(0, fall); ar.NoteKoRefused(1); ar.NoteKoRefused(2);
			uint next = 0; int mask = 0;
			for (uint f = fall + 1; f <= fall + 160; f++)
			{
				var i = In(f); Put(ref i, 0, -150, 0, alive: false); Put(ref i, 1, 150, 0); Put(ref i, 2, -150, 0);
				if (ar.Step(i) >= 0) { next = f; mask = ar.SelectedMask; break; }
			}
			T.Check(next == again && mask == 0x6, $"3 players, P1 accepted, P2 and P3 refused: both asked again together at {next} (want {again}, mask 0x{mask:X})");
		}
		{
			// a NEW run out of the picture keeps its own hold: P2 (refused at 189) comes back in at 200 and leaves again at 205: due at
			// 264, it is everybody standing (P1 is down), held a full 120 frames, asked at 384
			var ar = NewArbiter();
			for (uint f = 1; f <= fall; f++) { var i = In(f); Put(ref i, 0, f >= 10 ? -150 : 0, 0); Put(ref i, 1, f >= 10 ? 150 : 0, 0); ar.Step(i); }
			ar.NoteKoAccepted(0, fall); ar.NoteKoRefused(1);
			uint next = 0, firstHeld = 0;
			for (uint f = fall + 1; f <= 420; f++)
			{
				var i = In(f); Put(ref i, 0, -150, 0, alive: false); Put(ref i, 1, f >= 200 && f < 205 ? 0 : 150, 0);
				int r = ar.Step(i);
				if (ar.HeldMask == 0x2 && firstHeld == 0) firstHeld = f;
				if (r >= 0) { next = f; break; }
			}
			uint due2 = 205 + (uint)CameraLimitRules.Default.GraceFrames - 1;
			T.Check(next == due2 + (uint)cap && firstHeld == due2, $"a new run out of the picture is held again in full: held from {firstHeld} (want {due2}), asked at {next} (want {due2 + cap})");
		}
	}

	// ------------------------------------------------------------------ round 3 (review R1 finding 1): no phantom before v2.48, anywhere
	static void PhantomPolicy()
	{
		T.Section("round 3 (review R1 finding 1): never a phantom on an engine before v2.48 (anchor / arena included)");
		foreach (bool abi in new[] { false, true })
			foreach (uint minor in new uint[] { 0, 46, 47, 48, 49 })
				foreach (bool anchored in new[] { false, true })
					foreach (bool mean in new[] { false, true })
						for (int fighters = 1; fighters <= 4; fighters++)
						{
							if (anchored && mean) continue;            // the anchor's creation never sets the follow camera
							if (mean && fighters == 1) continue;       // one fighter follows slot 0
							var s = new PhantomCameraPolicy.Situation { AbiRead = abi, EngineMinor = minor, Anchored = anchored, FollowMean = mean, Fighters = fighters };
							bool want = abi && minor >= 48;
							bool got = I.MayCreatePhantom(s);
							T.Check(got == want, $"engine {(abi ? $"v2.{minor}" : $"unread (minor field {minor})")}, {(anchored ? "anchor / arena" : mean ? "follow mean" : "follow slot 0")}, {fighters} fighter(s): phantom {(got ? "allowed" : "refused")} (want {(want ? "allowed" : "refused")})");
						}
		var arena47 = new PhantomCameraPolicy.Situation { AbiRead = true, EngineMinor = 47, Anchored = true, FollowMean = false, Fighters = 2 };
		var arena48 = arena47; arena48.EngineMinor = 48;
		T.Check(!I.MayCreatePhantom(arena47), "the anchor / arena path with v2.47: refused (the review's open path)");
		T.Check(I.MayCreatePhantom(arena48), "the anchor / arena path with v2.48: allowed (subjects excluded and force_inactive natively)");
	}


	// ------------------------------------------------------------------ camera-dead-focus: who the camera frames
	/// <summary>Drives the policy like CameraSubjects.Refresh does: once per engine step. state(step) gives the 8 fighters (index = slot, 4 + slot = second).</summary>
	static List<uint> Masks(CameraSubjectPolicy policy, int spawn, int from, int to, Func<int, CameraSubjectFighter[]> state)
	{
		var list = new List<uint>();
		for (int step = from; step < to; step++) list.Add(policy.Update(spawn, state(step)));
		return list;
	}

	static CameraSubjectFighter[] Up(int n)
	{
		var f = new CameraSubjectFighter[CameraSubjectPolicy.Fighters];
		for (int i = 0; i < n; i++) f[i] = new CameraSubjectFighter { Present = true };
		return f;
	}

	static CameraSubjectFighter[] With(CameraSubjectFighter[] f, int index, bool down, bool present = true)
	{
		f[index] = new CameraSubjectFighter { Present = present, Down = down };
		return f;
	}

	static CameraSubjectPolicy NewPolicy() => new() { Rules = I.Subjects };

	/// <summary>Sol's check (REVIEW_SOL_R2): interest, eye/position and fov within this of the held shot. 0.05, not a rounding band.</summary>
	const float FramingTolerance = 0.05f;

	/// <summary>A camera read that moves every framing field by more than <see cref="FramingTolerance"/> each step. Sol measured the real
	/// engine (eye Z about +35% from step 390 to 450); this suite has no DLL, so the read is synthetic and the tolerance is the same.</summary>
	static MeleeCameraNative.MtbCameraState EngineFraming(int step)
	{
		float t = step;
		var c = new MeleeCameraNative.MtbCameraState
		{
			Flags = MeleeCameraNative.CamCobj | MeleeCameraNative.CamTransform,
			Frame = (uint)step,
			InterestX = 79.150f + t * 0.1f, InterestY = 10.979f + t * 0.1f, InterestZ = 0.2f + t * 0.1f,
			PositionX = 70f + t * 0.1f, PositionY = 15f + t * 0.1f, PositionZ = 138.277f + t * 0.2f,
			Fov = 30f + t * 0.1f,
			CobjAspect = 16f / 9f,
		};
		c.TargetInterestX = c.InterestX + 1f; c.TargetInterestY = c.InterestY + 1f; c.TargetInterestZ = c.InterestZ + 1f;
		c.TargetPositionX = c.PositionX + 1f; c.TargetPositionY = c.PositionY + 1f; c.TargetPositionZ = c.PositionZ + 1f;
		c.TargetFov = c.Fov + 1f;
		c.CobjEyeX = c.PositionX; c.CobjEyeY = c.PositionY; c.CobjEyeZ = c.PositionZ;
		c.CobjInterestX = c.InterestX; c.CobjInterestY = c.InterestY; c.CobjInterestZ = c.InterestZ;
		c.CobjFov = c.Fov;
		return c;
	}

	/// <summary>Null when interest, eye/position and fov (game camera, its targets, and the CObj) are within <see cref="FramingTolerance"/>.</summary>
	static string FramingGap(in MeleeCameraNative.MtbCameraState a, in MeleeCameraNative.MtbCameraState b)
	{
		var fields = new (string Name, float A, float B)[]
		{
			("interest x", a.InterestX, b.InterestX), ("interest y", a.InterestY, b.InterestY), ("interest z", a.InterestZ, b.InterestZ),
			("position x", a.PositionX, b.PositionX), ("position y", a.PositionY, b.PositionY), ("position z", a.PositionZ, b.PositionZ),
			("fov", a.Fov, b.Fov),
			("target interest x", a.TargetInterestX, b.TargetInterestX), ("target interest y", a.TargetInterestY, b.TargetInterestY), ("target interest z", a.TargetInterestZ, b.TargetInterestZ),
			("target position x", a.TargetPositionX, b.TargetPositionX), ("target position y", a.TargetPositionY, b.TargetPositionY), ("target position z", a.TargetPositionZ, b.TargetPositionZ),
			("target fov", a.TargetFov, b.TargetFov),
			("eye x", a.CobjEyeX, b.CobjEyeX), ("eye y", a.CobjEyeY, b.CobjEyeY), ("eye z", a.CobjEyeZ, b.CobjEyeZ),
			("cobj interest x", a.CobjInterestX, b.CobjInterestX), ("cobj interest y", a.CobjInterestY, b.CobjInterestY), ("cobj interest z", a.CobjInterestZ, b.CobjInterestZ),
			("cobj fov", a.CobjFov, b.CobjFov),
		};
		foreach (var (name, x, y) in fields)
			if (Math.Abs(x - y) > FramingTolerance) return name;
		return null;
	}

	/// <summary>One step the way the host does it: <see cref="CameraSubjectPolicy.Update"/>, then <see cref="CameraSubjectPolicy.HoldFraming"/> on the read.</summary>
	static MeleeCameraNative.MtbCameraState ApplyShot(CameraSubjectPolicy p, int spawn, int step, CameraSubjectFighter[] fighters)
	{
		p.Update(spawn, fighters);
		MeleeCameraNative.MtbCameraState c = EngineFraming(step);
		p.HoldFraming(ref c);
		return c;
	}

	/// <summary>Sol's cast. P3 down from 90, P1 and P2 from 390. P1 stands again at <paramref name="respawn"/> (never, when it is past the last step).</summary>
	static CameraSubjectFighter[] SolCast(int step, int respawn)
		=> With(With(With(Up(3), 2, step >= 90), 0, step >= 390 && step < respawn), 1, step >= 390);

	static void CameraSubjects()
	{
		T.Section("camera-dead-focus: a KO'd fighter stops being a camera subject after Melee's death time; the living frame the shot alone");
		int hold = CameraSubjectRules.Default.HoldSteps;
		T.Check(hold == 60, $"Melee's death time is 60 steps (a side KO's Dead* animation, measured on the real engine): {hold}");
		// alive: nobody is ever taken out
		{
			var p = NewPolicy();
			var masks = Masks(p, 1, 0, 300, s => Up(4));
			T.Check(masks.All(m => m == 0), "four fighters standing: nobody is taken out of the camera");
		}
		// KO: P3 (index 2) falls at step 100; the others stand. A subject for the hold, then out
		{
			var p = NewPolicy();
			var masks = Masks(p, 1, 0, 400, s => With(Up(4), 2, s >= 100));
			T.Check(masks.Take(100).All(m => m == 0), "before the KO: nobody out");
			T.Check(masks.Skip(100).Take(hold).All(m => m == 0), $"KO'd at step 100: still a subject for Melee's death time (steps 100..{100 + hold - 1})");
			T.Check(masks.Skip(100 + hold).All(m => m == 0x4), $"... and out of the camera from step {100 + hold} on (mask 0x4: P3 only)");
			T.Check(masks[100 + hold - 1] == 0 && masks[100 + hold] == 0x4, "the boundary is exact: a subject at 159, out at 160");
		}
		// the host's respawn (Terrasmash: 180 steps after the KO): a subject again on the first step it is up
		{
			var p = NewPolicy();
			var masks = Masks(p, 1, 0, 500, s => With(Up(4), 2, s >= 100 && s < 280));
			T.Check(masks.Skip(160).Take(120).All(m => m == 0x4), "KO'd 100..279: out from 160 to 279");
			T.Check(masks.Skip(280).All(m => m == 0), "respawned at 280: a subject again on that very step");
			// a second KO of the same fighter in the same creation holds again (a new death, a new Melee death time)
			var p2 = NewPolicy();
			var m2 = Masks(p2, 1, 0, 600, s => With(Up(4), 2, (s >= 100 && s < 280) || s >= 400));
			T.Check(m2[399] == 0 && m2[400 + hold - 1] == 0 && m2[400 + hold] == 0x4, "a second KO holds the death time again, then drops him again");
		}
		// OUT for the rest of the round: out for good
		{
			var p = NewPolicy();
			var masks = Masks(p, 1, 0, 20000, s => With(Up(4), 2, s >= 100));
			T.Check(masks.Skip(100 + hold).All(m => m == 0x4), "a fighter that stays down (out): never framed again, 20000 steps");
		}
		// two down, one or two standing; the last one standing frames the shot alone
		{
			var p = NewPolicy();
			var masks = Masks(p, 1, 0, 300, s => With(With(Up(3), 1, s >= 100), 2, s >= 100));
			T.Check(masks.Skip(100 + hold).All(m => m == 0x6), "P1 stands, P2 and P3 are down: both out, the standing one is the only subject (mask 0x6)");
			var q = NewPolicy();
			var m4 = Masks(q, 1, 0, 300, s => With(With(With(Up(4), 1, s >= 100), 2, s >= 100), 3, s >= 100));
			T.Check(m4.Skip(100 + hold).All(m => m == 0xE) && m4.All(m => (m & 1) == 0), "single player left: the three others out (0xE), he is never in the mask");
		}
		// nobody standing: the shot stays (no empty camera); the first one back takes the rest out at once.
		// They fell together, so the previous set still included every body and the mask stays 0.
		{
			var p = NewPolicy();
			var masks = Masks(p, 1, 0, 600, s => With(With(With(Up(3), 0, s >= 100 && s < 400), 1, s >= 100), 2, s >= 100));
			T.Check(masks.Skip(100).Take(300).All(m => m == 0), "everybody KO'd: nobody is taken out (the shot stays on the bodies)");
			T.Check(masks.Skip(400).All(m => m == 0x6), "P1 is back: the two bodies are out on that same step (their death time is long over)");
		}
		// Sol's scene (REVIEW_SOL, REVIEW_SOL_R2): three fighters, P3 KO at 90, P1 and P2 at 390, no respawn. The engine scene
		// placed them at x = 60, 100, -100. Mask 0x4 = P3 out: P3 must not come back when the last two fall. The framing (interest,
		// eye/position and fov) is checked on the same cast below, over every step of the hold, tolerance 0.05.
		{
			var p = NewPolicy();
			var masks = Masks(p, 1, 0, 601, s => With(With(With(Up(3), 2, s >= 90), 0, s >= 390), 1, s >= 390));
			T.Check(masks.Take(90).All(m => m == 0), "Sol: before P3's KO nobody is out");
			T.Check(masks.Skip(90).Take(hold).All(m => m == 0), "Sol: P3 KO at 90 stays a subject for the 60-step death time while P1 and P2 stand");
			T.Check(masks[149] == 0 && masks[150] == 0x4, "Sol: P3 is out at step 150 (mask 0x4) and the others still frame the shot");
			T.Check(masks.Skip(150).Take(240).All(m => m == 0x4), "Sol: steps 150..389, only P3 is out");
			T.Check(masks[389] == 0x4 && masks[390] == 0x4 && masks[391] == 0x4, "Sol: P1 and P2 fall at 390 and P3 does not come back (mask stays 0x4, not 0)");
			T.Check(masks.Skip(390).All(m => m == 0x4), "Sol: through step 600 the eliminated fighter stays out and the last shot (P1 and P2) is held");
		}
		{
			var p = NewPolicy();
			var masks = Masks(p, 1, 0, 520, s => With(With(With(Up(3), 2, s >= 90), 0, s >= 390 && s < 500), 1, s >= 390));
			T.Check(masks[499] == 0x4, "Sol: the shot is still held the step before the first respawn");
			T.Check(masks[500] == 0x6, "Sol: P1 stands at 500; P2 and P3, past the death time, leave on that step");
		}
		// The same cast, with a camera read that keeps moving after the last KO. The host must apply the shot from the last step
		// somebody stood (389) through 600, and keep following the read while P1 or P2 stands (the 60-step wait included).
		{
			var p = NewPolicy();
			MeleeCameraNative.MtbCameraState anchor = default, at100 = default, at150 = default;
			bool held = true;
			string why = null;
			int bad = -1;
			for (int step = 0; step <= 600; step++)
			{
				MeleeCameraNative.MtbCameraState applied = ApplyShot(p, 1, step, SolCast(step, int.MaxValue));
				if (step == 100) at100 = applied;
				if (step == 150) at150 = applied;
				if (step == 149)
				{
					T.Check(FramingGap(applied, EngineFraming(149)) == null, "Sol: during P3's 60-step death time, with P1 and P2 standing, the host applies the engine's interest, eye and fov");
					T.Check(FramingGap(applied, at100) != null, "Sol: those 60 steps do not hold the shot (interest, eye and fov move by more than 0.05 while somebody stands)");
				}
				if (step == 300)
				{
					T.Check(FramingGap(applied, EngineFraming(300)) == null, "Sol: P3 is already out and P1 and P2 stand, so the camera still follows them");
					T.Check(FramingGap(applied, at150) != null, "Sol: after the death time, while somebody stands, interest, eye and fov are not frozen");
				}
				if (step == 389)
				{
					anchor = applied;
					T.Check(!p.HoldingShot, "Sol: at 389 somebody is standing, so the shot is not held");
					T.Check(FramingGap(applied, EngineFraming(389)) == null, "Sol: the shot taken at 389 is the engine's interest, eye and fov");
				}
				if (step >= 390)
				{
					string gap = FramingGap(applied, anchor);
					if ((gap != null || applied.Frame != (uint)step) && held) { held = false; bad = step; why = gap ?? "frame"; }
				}
			}
			T.Check(p.HoldingShot, "Sol: at 600 nobody has respawned, so the framing stays held");
			T.Check(held, $"Sol: steps 390..600 interest, eye/position and fov stay within {FramingTolerance} of the shot at 389" + (held ? "" : $" ({why} at step {bad})"));
			T.Check(FramingGap(EngineFraming(450), anchor) != null, "Sol: the engine read at 450 is more than 0.05 off the shot at 389, so the interval check above is not vacuous");
		}
		{
			var p = NewPolicy();
			MeleeCameraNative.MtbCameraState anchor = default, at499 = default;
			for (int step = 0; step <= 500; step++)
			{
				MeleeCameraNative.MtbCameraState applied = ApplyShot(p, 1, step, SolCast(step, 500));
				if (step == 389) anchor = applied;
				if (step == 499) at499 = applied;
				if (step == 500)
				{
					T.Check(FramingGap(at499, anchor) == null, "Sol: step 499, the step before the respawn, still has the held interest, eye and fov");
					T.Check(!p.HoldingShot, "Sol: P1 stands at 500, so the held framing is released");
					T.Check(FramingGap(applied, EngineFraming(500)) == null, "Sol: the respawn step applies the engine's interest, eye and fov again");
					T.Check(FramingGap(applied, anchor) != null, "Sol: that engine camera is not the held shot");
				}
			}
		}
		{
			var p = NewPolicy();
			MeleeCameraNative.MtbCameraState anchor = default;
			for (int step = 0; step <= 390; step++)
			{
				MeleeCameraNative.MtbCameraState applied = ApplyShot(p, 1, step, SolCast(step, int.MaxValue));
				if (step == 389) anchor = applied;
			}
			T.Check(p.HoldingShot, "Sol: the hold is on before a new creation");
			CameraSubjectFighter[] allDown = With(With(With(Up(3), 0, true), 1, true), 2, true);
			MeleeCameraNative.MtbCameraState first = ApplyShot(p, 2, 0, allDown);
			T.Check(FramingGap(first, EngineFraming(0)) == null, "Sol: a new creation has no shot yet, so its first read is what the host applies");
			T.Check(FramingGap(first, anchor) != null, "Sol: that read is not the previous round's held shot");
			MeleeCameraNative.MtbCameraState second = ApplyShot(p, 2, 1, allDown);
			T.Check(p.HoldingShot && FramingGap(second, first) == null, "Sol: with nobody standing, the next step holds the creation's first shot");
			T.Check(FramingGap(second, EngineFraming(1)) != null, "Sol: that held step does not follow the engine's next read");
		}
		// a round: the re-creation (a new spawn) starts clean; a KO carried into it is out at once with no second hold
		{
			var p = NewPolicy();
			Masks(p, 1, 0, 200, s => With(Up(3), 2, s >= 100));
			T.Check(p.OffMask == 0x4, "round 1: P3 is out");
			var carried = With(Up(3), 2, true);
			T.Check(p.Update(2, carried) == 0x4, "round 2's first read has P3 KO'd as it was carried: out from the very first step, no second hold");
			var next = Masks(p, 2, 1, 50, s => carried);
			T.Check(next.All(m => m == 0x4), "... and it stays out");
			var back = Masks(p, 2, 50, 70, s => Up(3));
			T.Check(back.All(m => m == 0), "the host brings him back (mtb_respawn_percent): a subject again at once");
			T.Check(p.Update(3, Up(3)) == 0, "round 3: everybody up, a clean start");
			var fresh = Masks(p, 3, 1, 3 * hold, s => With(Up(3), 2, s >= 20));
			T.Check(fresh[19 - 1] == 0 && fresh[20 + hold - 2] == 0 && fresh[20 + hold - 1] == 0x4, "a KO that happens inside a creation holds the death time even if the previous round left him out");
		}
		// a creation's first read: a fighter first seen KO'd (while the others stand) is out at once, the local fighter too
		{
			var p = NewPolicy();
			T.Check(p.Update(1, With(Up(3), 0, true)) == 0x1, "P1 carried KO'd, P2 and P3 standing: P1 out at once (the local fighter too)");
			T.Check(p.Update(1, With(Up(3), 0, true)) == 0x1, "... and still out");
		}
		// the second fighter (Nana) has her own bit
		{
			var p = NewPolicy();
			var masks = Masks(p, 1, 0, 300, s => With(Up(2), 4, s >= 100));
			T.Check(masks.Skip(100 + hold).All(m => m == CameraSubjectPolicy.SecondBit(0)), "Nana KO'd, Popo standing: only her box goes (bit 4)");
			var q = NewPolicy();
			var m2 = Masks(q, 1, 0, 300, s => With(With(Up(2), 4, false), 0, s >= 100));
			T.Check(m2.Skip(100 + hold).All(m => m == CameraSubjectPolicy.MainBit(0)), "Popo KO'd, Nana standing: Nana frames the shot, only his box goes (bit 0)");
			var r = NewPolicy();
			var m3 = Masks(r, 1, 0, 300, s => With(With(With(Up(2), 4, false), 0, s >= 100), 1, false));
			T.Check(m3.All(m => m == 0 || m == 1), "Popo down, Nana up and a second player up: never anybody else");
			var r2 = NewPolicy();
			var m4 = Masks(r2, 1, 0, 300, s => With(With(Up(1), 0, s >= 100), 4, s >= 100));
			T.Check(m4.All(m => m == 0), "the pair is the only fighter and both are KO'd: nobody to take out (the shot stays)");
		}
		// absent fighters are never in the mask, and a fighter that leaves forgets its death clock
		{
			var p = NewPolicy();
			var masks = Masks(p, 1, 0, 300, s => With(Up(2), 2, true, present: false));
			T.Check(masks.All(m => m == 0), "a slot with no fighter is never taken out");
			var q = NewPolicy();
			var m2 = Masks(q, 1, 0, 400, s => With(Up(3), 2, s >= 100 && s < 140, present: !(s >= 140 && s < 200)));
			T.Check(m2.Take(300).All(m => m == 0), "a fighter that is removed before the death time is over is never taken out");
		}
		// the switch of the tests: Rules.Never is the old behaviour
		{
			var p = new CameraSubjectPolicy { Rules = CameraSubjectRules.Never };
			var masks = Masks(p, 1, 0, 400, s => With(Up(4), 2, s >= 100));
			T.Check(masks.All(m => m == 0), "Rules.Never (the behaviour before this task): nobody is ever taken out");
		}
		// The host follows the mask the engine accepted, not the decision. CameraSubjects.Refresh calls this same function.
		{
			T.Check(CameraSubjectPolicy.Applied(0x4, 0, false, false) == 0, "export missing: the host mask is 0, not the decision 0x4");
			T.Check((CameraSubjectPolicy.Applied(0x1, 0, false, false) & CameraSubjectPolicy.MainBit(0)) == 0, "export missing: the local fighter is not taken out of the host picture");
			uint sent = CameraSubjectPolicy.Applied(0x4, 0, true, true);
			T.Check(sent == 0x4, "a successful call: the host takes the mask the engine accepted (0x4)");
			T.Check(CameraSubjectPolicy.Applied(0x5, sent, true, false) == 0x4, "a rejected new mask: the host keeps 0x4, so the local fighter is not dropped");
			T.Check(CameraSubjectPolicy.Applied(0, sent, true, false) == 0x4, "a rejected return to 0: the host keeps the last accepted mask");
			var p = NewPolicy();
			uint decided = p.Update(1, With(Up(3), 2, true));
			uint host = CameraSubjectPolicy.Applied(decided, 0, false, false);
			T.Check(p.OffMask == decided && host == 0, "the decision stays on the policy; a missing export does not apply it");
		}
	}

	// ------------------------------------------------------------------ round 2, answer 118: Boss Rush is 16:9 on any screen
	static readonly TerrasmashMode[] Modes = { TerrasmashMode.Terrasmash, TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush };

	static bool Same(PixelRect a, PixelRect b) => a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height;

	static void BossRushWidescreen()
	{
		T.Section("round 2 (118): Boss Rush plays and shows its screens in 16:9, every other mode unchanged");
		foreach (TerrasmashMode m in Modes)
			T.Check(I.ForcesWidescreen(m) == (m == TerrasmashMode.BossRush), $"{m}: forces 16:9 = {I.ForcesWidescreen(m)} (only Boss Rush)");
		foreach (var (w, h) in Matrix)
			foreach (var cfg in Aspects)
				foreach (TerrasmashMode m in Modes)
				{
					bool boss = m == TerrasmashMode.BossRush, force = I.ForcesWidescreen(m);
					bool fourThree = Math.Abs((double)w / h - 4.0 / 3.0) / (4.0 / 3.0) <= 0.005;
					ViewportAspect want = boss ? ViewportAspect.Widescreen16x9 : fourThree ? ViewportAspect.Standard4x3 : cfg;
					ViewportAspect got = I.Effective(w, h, cfg, force);
					T.Check(got == want, $"{w}x{h} option {cfg} {m}: plays {got} (want {want})");
					PixelRect content = ViewportMath.ContentRect(w, h, got);
					if (boss)
					{
						PixelRect band = WidescreenMath.Viewport16x9(w, h);
						T.Check(Same(content, band), $"{w}x{h} {cfg} Boss Rush: the game area {content} is the 16:9 one {band}");
						var c = Make(w, h, got, 1f, 2.0, 1000, 2000, 0, 0, anchored: true);
						if (fourThree)
						{
							T.Check(content.X == 0 && content.Width == w && content.Height < h && content.Y == (h - content.Height) / 2
							        && Math.Abs((double)content.Width / content.Height - 16.0 / 9.0) < 0.01,
							        $"{w}x{h} Boss Rush: a 4:3 screen shows a 16:9 band {content}, bars above and below");
							T.Check(I.Bars(c) && Same(I.Visible(c), content), $"{w}x{h} Boss Rush (anchored): bars drawn, the visible picture is the band");
						}
					}
					else if (fourThree)
						T.Check(content.X == 0 && content.Y == 0 && content.Width == w && content.Height == h, $"{w}x{h} {m}: a 4:3 screen still plays 4:3 full screen (row 22)");
					// its character select / stage select (MenuViewport with the screen's own mode)
					PixelRect menu = I.MenuRect(w, h, cfg, force);
					PixelRect wantMenu = boss ? WidescreenMath.Viewport16x9(w, h)
						: fourThree || cfg == ViewportAspect.Standard4x3 ? ViewportMath.ContentRect(w, h, ViewportAspect.Standard4x3) : WidescreenMath.Viewport16x9(w, h);
					T.Check(Same(menu, wantMenu), $"{w}x{h} option {cfg} {m}: menu {menu} (want {wantMenu})");
					if (boss)
					{
						var v = new CssView(menu.X, menu.Y, menu.Width, menu.Height);
						var pic = I.Picture(v);
						T.Check(pic.X == v.X && pic.Y == v.Y && pic.W == v.Width && pic.H == v.Height, $"{w}x{h} Boss Rush: the 16:9 pictures fill its 16:9 view");
					}
				}
		// the resolution itself is never switched (WidescreenSystem asks for the aspect at world entry, without the mode): a 4:3 screen
		// stays 4:3 for AutoWidescreen16x9, Boss Rush included
		foreach (var (w, h) in Matrix)
			if (ViewportMath.Is4By3(w, h))
				T.Check(ViewportMath.EffectiveAspect(w, h, ViewportAspect.Widescreen16x9) == ViewportAspect.Standard4x3, $"{w}x{h}: AutoWidescreen16x9 still leaves the resolution alone");
		// the off-screen magnifier in Boss Rush on a 4:3 screen rides the band's edge, at any UI scale
		var rng = new Random(118);
		foreach (var (w, h) in Matrix)
		{
			if (!ViewportMath.Is4By3(w, h))
				continue;
			ViewportAspect a = I.Effective(w, h, ViewportAspect.Widescreen16x9, I.ForcesWidescreen(TerrasmashMode.BossRush));
			PixelRect content = ViewportMath.ContentRect(w, h, a);
			PixelRect band = WidescreenMath.Viewport16x9(w, h);
			var targets = new List<(float X, float Y)>();
			while (targets.Count < 30)
			{
				float x = (float)(rng.NextDouble() * 3 * w - w), y = (float)(rng.NextDouble() * 3 * h - h);
				if (!(x >= band.X && x < band.X + band.Width && y >= band.Y && y < band.Y + band.Height)) targets.Add((x, y));
			}
			foreach (float ui in UiScales)
			{
				var c = Make(w, h, a, ui, 2.0, 1000, 2000, 0, 0, anchored: true);
				PixelRect vis = I.Visible(c);
				float inset = Math.Max(0f, HalfHeight - MagnifierMath.EdgeY * MagnifierMath.HudPerPixelY) * (band.Height / (2f * HalfHeight));
				foreach (var (x, y) in targets)
				{
					var b = HostMagnifierMath.PlaceInRect(x, y, vis.X, vis.Y, vis.Width, vis.Height, content.X, content.Y, content.Width, content.Height, HalfHeight);
					MagnifierMath.HudToPixels(content.X, content.Y, content.Width, content.Height, HalfHeight, b.HudX, b.HudY, out float px, out float py);
					bool onEdge = Math.Abs(px - (band.X + inset)) < 1.5f || Math.Abs(px - (band.X + band.Width - inset)) < 1.5f
					              || Math.Abs(py - (band.Y + inset)) < 1.5f || Math.Abs(py - (band.Y + band.Height - inset)) < 1.5f;
					bool inside = px >= band.X + inset - 1.5f && px <= band.X + band.Width - inset + 1.5f && py >= band.Y + inset - 1.5f && py <= band.Y + band.Height - inset + 1.5f;
					T.Check(onEdge && inside, $"{w}x{h} Boss Rush ui {ui}: bubble ({px:F1},{py:F1}) on the band's edge {band}");
				}
			}
		}
	}
}
