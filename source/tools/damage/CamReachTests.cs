// SPDX-License-Identifier: GPL-3.0-or-later
// Lot DD, H3 (inv-astra-3): at 720p both players could leave the screen and never be KO'd. The camera-limit KO asks for a fighter to be
// out of the shown picture AND out of the one the camera is heading to; the second was computed without Terraria's minimum zoom, so it
// was wider than the screen can ever show. This runs the mod's own CameraRig.Compute (what is drawn), the REAL text of
// CameraLimitSystem.TryViews (dd_hosts.py) and the real CameraLimitArbiter over a synthetic Melee camera. No game, no DLL.
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Multiplayer;

namespace Terraria
{
	public static class Main
	{
		public static float ForcedMinimumZoom = 1f, GameZoomTarget = 1f;
	}
}

namespace MeleeTerraria.Common.Camera
{
	/// <summary>The two members of the mod's CameraConfig (a ModConfig) that TryViews may read.</summary>
	public sealed class CameraConfig
	{
		public enum ExplorationCameraKind { Melee, Terraria }
		public ExplorationCameraKind ExplorationCamera = ExplorationCameraKind.Melee;
	}

	static partial class CamReachHost
	{
		public static CameraConfig Config = new();
		static void LogOnce(string key, string message) { }
		public static bool Views(in ViewportContract c, in CameraSnapshot snap, ref CameraLimitInput i) => TryViews(c, snap, ref i);
	}
}

static class CamReachTests
{
	static int _passed, _failed;

	static void Test(string what, bool ok, string detail = "")
	{
		if (ok) _passed++; else _failed++;
		if (!ok || detail != "") Console.WriteLine($"TEST {(ok ? "PASS" : "FAIL")} {what}{(detail == "" ? "" : " [" + detail + "]")}");
		else Console.WriteLine($"TEST PASS {what}");
	}

	const int Ox = 8000, Oy = 4000;

	/// <summary>A Melee camera that shows <paramref name="height"/> units on the fighters' plane, centred on (0, 0), heading to (targetX, 0).</summary>
	static CameraSnapshot Camera(double height, float targetX = 0f)
	{
		const float fov = 30f;
		float dist = (float)(height * 0.5 / Math.Tan(fov * Math.PI / 360.0));
		var s = new MeleeCameraNative.MtbCameraState
		{
			Flags = MeleeCameraNative.CamCobj | MeleeCameraNative.CamTransform,
			PositionZ = dist, TargetPositionZ = dist, TargetPositionX = targetX, TargetInterestX = targetX, Fov = fov, TargetFov = fov,
			CobjEyeZ = dist, CobjFov = fov, CobjAspect = 73f / 60f, ScissorRight = 640, ScissorBottom = 480,
		};
		return new CameraSnapshot { Valid = true, State = s, OriginPxX = Ox, OriginPxY = Oy, Spawn = 1 };
	}

	/// <summary>One drawn frame: the mod's camera for this backbuffer, its contract, and the two pictures TryViews gives the arbiter.</summary>
	static CameraLimitInput Pictures(int w, int h, double height, float targetX, bool bars, out CameraFrame frame)
	{
		CameraSnapshot snap = Camera(height, targetX);
		PixelRect content = ViewportMath.ContentRect(w, h, ViewportAspect.Widescreen16x9);
		frame = CameraRig.Compute(new CameraRig.Inputs
		{
			EngineShown = true, Snapshot = snap, ScreenWidth = w, ScreenHeight = h,
			View = new CameraRig.Viewport(content.X, content.Y, content.Width, content.Height),
			MeleeZoom = CamReachHost.Config.ExplorationCamera != CameraConfig.ExplorationCameraKind.Terraria,
			TerrariaZoom = Terraria.Main.ForcedMinimumZoom * Math.Clamp(Terraria.Main.GameZoomTarget, 1f, 2f),
			MinZoom = Terraria.Main.ForcedMinimumZoom, CanonicalZoom = true,
		});
		var view = new ViewportContract(1, 1, 0, Ox, Oy, w, h, w, h, content, ViewportAspect.Widescreen16x9, 1f, true, true,
			frame.Zoom, frame.ScreenX, frame.ScreenY, 0, 0, false, false, bars);
		var input = new CameraLimitInput { Enabled = true, Epoch = 1, Spawn = 1 };
		input.HaveViews = CamReachHost.Views(view, snap, ref input);
		return input;
	}

	static CameraLimitSlot Fighter(int port, float x) => new()
	{
		Present = true, Alive = true, HasBox = true, Port = port, LifeEpoch = 1, PosX = x,
		Box = new NativeHostView.Box { PosX = x, Left = x - 5f, Right = x + 5f, Bottom = 0f, Top = 13f },
	};

	/// <summary>Everybody starts in the picture, then stands at <paramref name="x"/>. The sample of the first KO and its mask (-1, 0: none).</summary>
	static (int Sample, int Mask) Run(CameraLimitInput pictures, params float[] x)
	{
		var arbiter = new CameraLimitArbiter();
		var slots = new CameraLimitSlot[4];
		pictures.Slots = slots;
		for (int sample = 0; sample < 400; sample++)
		{
			for (int k = 0; k < x.Length; k++)
				slots[k] = Fighter(k, sample == 0 ? 0f : x[k]);
			pictures.Frame = (uint)sample;
			if (arbiter.Step(pictures) >= 0)
				return (sample, arbiter.SelectedMask);
		}
		return (-1, 0);
	}

	static int Main()
	{
		var sizes = new (int W, int H, float Min, bool Bars)[]
		{
			(1280, 720, 1f, true), (1366, 768, 1f, true), (800, 600, 1f, true), (1920, 1080, 1f, true), (3840, 2160, 2f, true), (1280, 800, 1f, false),
		};
		foreach (var (w, h, min, bars) in sizes)
			foreach (double height in new[] { 100.0, 282.0, 400.0 })
			{
				Terraria.Main.ForcedMinimumZoom = min;
				CameraLimitInput p = Pictures(w, h, height, 0f, bars, out CameraFrame f);
				bool same = p.HaveViews && Math.Abs(p.TargetLeft - p.ViewLeft) < 0.5f && Math.Abs(p.TargetRight - p.ViewRight) < 0.5f
				            && Math.Abs(p.TargetBottom - p.ViewBottom) < 0.5f && Math.Abs(p.TargetTop - p.ViewTop) < 0.5f;
				Test($"1: {w}x{h}, Melee asks for {height:0} u: a camera at rest is heading to the picture it shows", same,
					$"zoom {f.MeleeZoom:F2} -> {f.Zoom:F2}, shown {p.ViewLeft:F1}..{p.ViewRight:F1}, target {p.TargetLeft:F1}..{p.TargetRight:F1}");
			}

		Terraria.Main.ForcedMinimumZoom = 1f;
		CameraLimitInput low = Pictures(1280, 720, 282.0, 0f, true, out CameraFrame clamped);
		Test("2: at 720p Melee's framing is under Terraria's minimum zoom (the report's case)", clamped.ZoomClamped && clamped.MeleeZoom < 0.8 && clamped.Zoom == 1.0);
		float edge = low.ViewRight;   // 182.9 u; Melee's framing would reach 250 u
		for (int n = 2; n <= 4; n++)
		{
			var x = new float[n];
			x[n - 1] = edge + 40f;
			var one = Run(low, x);
			Test($"3: 720p, {n} players, one off the screen: it is KO'd after the grace second", one.Sample is >= 60 and <= 62 && one.Mask == 1 << (n - 1), $"sample {one.Sample}, mask {one.Mask}");
			for (int k = 0; k < n; k++)
				x[k] = (k % 2 == 0 ? -1f : 1f) * (edge + 40f);
			var all = Run(low, x);
			Test($"4: 720p, {n} players, all off the screen at once: they fall together after the hold", all.Sample > 60 && all.Mask == (1 << n) - 1, $"sample {all.Sample}, mask {all.Mask}");
		}
		CameraLimitInput high = Pictures(1920, 1080, 282.0, 0f, true, out _);
		var there = Run(high, 0f, edge + 40f);
		Test("5: 1080p shows Melee's whole framing: a fighter at the same place is on screen and nobody falls", there.Sample < 0 && high.ViewRight > edge + 45f);

		// The camera still has somewhere to go: the same fighter is inside the picture it is heading to.
		CameraLimitInput moving = Pictures(1280, 720, 282.0, 100f, true, out _);
		var waited = Run(moving, 0f, edge + 40f);
		Test("6: 720p, the camera is heading towards the fighter: no KO while it can still bring it back", waited.Sample < 0,
			$"target {moving.TargetLeft:F1}..{moving.TargetRight:F1}");
		var lost = Run(moving, 0f, edge + 140f);
		Test("7: ... and past what it is heading to, the fighter is KO'd", lost.Sample >= 60 && lost.Mask == 2, $"sample {lost.Sample}");

		// "Terraria (zoomed out)" exploration camera: the picture is wider than Melee's, and so is the one it is heading to.
		CamReachHost.Config.ExplorationCamera = CameraConfig.ExplorationCameraKind.Terraria;
		CameraLimitInput wide = Pictures(1920, 1080, 140.0, 0f, true, out CameraFrame terraria);
		Test("8: with Terraria's zoom for exploring, a camera at rest is heading to the picture it shows",
			terraria.Zoom == 1.0 && Math.Abs(wide.TargetRight - wide.ViewRight) < 0.5f && Math.Abs(wide.TargetTop - wide.ViewTop) < 0.5f,
			$"shown {wide.ViewLeft:F1}..{wide.ViewRight:F1}, target {wide.TargetLeft:F1}..{wide.TargetRight:F1}");

		Console.WriteLine(_failed == 0 ? $"TEST PASS camera reach ({_passed} checks)" : $"TEST FAIL camera reach ({_failed} of {_passed + _failed})");
		return _failed == 0 ? 0 : 1;
	}
}
