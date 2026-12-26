// SPDX-License-Identifier: GPL-3.0-or-later
// The size of the effects render targets (Common/Rendering/EffectsTargetSize): no screen may cut them.
// "control" runs the same checks with the old 2048 limit and must fail.
using MeleeTerraria.Common.Rendering;

internal static class EffectsTargetTests
{
	private static int _failed, _checks;

	private static void Check(bool ok, string what)
	{
		_checks++;
		if (!ok) { _failed++; if (_failed <= 12) Console.WriteLine("FAIL " + what); }
	}

	private static int Main(string[] args)
	{
		int max = args.Length > 0 && args[0] == "control" ? 2048 : EffectsTargetSize.Max(true);
		Check(EffectsTargetSize.Max(true) == 4096 && EffectsTargetSize.Max(false) == 2048, "profile maxima");

		// The widest box RenderLayer asks for: 1.5 screens plus 2 units each side, at every zoom (3.5 px per unit).
		(int W, int H)[] screens = { (1280, 720), (1920, 1080), (2560, 1440), (3440, 1440), (3840, 2160), (7680, 2160) };
		foreach (var (sw, sh) in screens)
			foreach (float zoom in new[] { 1f, 2f, 3.3f, 6f, 12f })
			{
				float density = 3.5f * zoom, hw = sw * 0.75f / density + 2f, hh = sh * 0.75f / density + 2f;
				var (w, h, s) = EffectsTargetSize.Fit(hw, hh, density, max);
				int rw = EffectsTargetSize.Allocate(w, max), rh = EffectsTargetSize.Allocate(h, max);
				string at = $"{sw}x{sh} zoom {zoom}: target {rw}x{rh}, scale {s}";
				Check(rw >= w && rh >= h && rw <= max && rh <= max, "allocation " + at);
				Check(w >= hw * 2f * density * s && h >= hh * 2f * density * s, "cut " + at);
				// Up to 2560x1440 the whole box keeps one texel per screen pixel.
				if (sw <= 2560) Check(s == 1f, "lower resolution " + at);
				else if (sw <= 3840) Check(s >= 0.6875f && s <= 1f, "too coarse " + at);
			}

		// A small box costs what it needs and no more, whatever the limit.
		var small = EffectsTargetSize.Fit(20f, 10f, 7f, max);
		Check(small == (282, 142, 1f) && EffectsTargetSize.Allocate(small.W, max) == 352, "small box " + small);
		// The scale moves in steps: a box growing by a unit does not change it every time.
		var steps = new HashSet<float>();
		for (float hw = 330f; hw < 340f; hw += 0.25f) steps.Add(EffectsTargetSize.Fit(hw, 100f, 7f, max).Scale);
		Check(steps.Count <= 2, $"{steps.Count} different scales over 10 units");

		Life(max);
		Wiring();
		Console.WriteLine($"TEST {(_failed == 0 ? "PASS" : "FAIL")} effectstarget (max {max}): {_checks} checks, {_failed} failed");
		return _failed == 0 ? 0 : 1;
	}

	/// <summary>A graphics card with so much memory: what the targets alive take, and a refusal past it (FNA throws).</summary>
	private sealed class Card
	{
		public long Budget = long.MaxValue, Used;
		public int Made, Refused;
		public Tex Make(int w, int h)
		{
			long size = (long)w * h * 8;   // colour and depth, 4 bytes each
			if (Used + size > Budget) { Refused++; throw new InvalidOperationException("out of video memory"); }
			Used += size; Made++;
			return new Tex(this, w, h, size);
		}
	}

	private sealed class Tex(Card card, int w, int h, long size) : IDisposable
	{
		public readonly int W = w, H = h;
		public bool Gone;
		public void Dispose() { if (!Gone) { Gone = true; card.Used -= size; } }
	}

	private static void Life(int max)
	{
		var card = new Card();
		var t = new EffectsTarget<Tex>(x => x.Gone);
		bool Ask(float w, float h, long now, out float scale) => t.Prepare(card, w / 2f, h / 2f, 1f, max, now, static (c, rw, rh) => c.Make(rw, rh), out scale);

		// 2560x1440, zoom 3, the whole area: the reviewer's 4096x2784 layer.
		Check(Ask(3840f, 2160f, 0, out float s) && s == 1f && t.Rt.W >= 3842 && t.Rt.H >= 2162, "the whole area at 2560x1440");
		long full = card.Used;
		Check(Ask(3840f, 2160f, 1000, out _) && card.Made == 1, "the same box keeps the same target");
		t.ReleaseIdle(1000 + EffectsTarget<Tex>.IdleMs - 1);
		Check(card.Used == full, "released too early");
		t.ReleaseIdle(1000 + EffectsTarget<Tex>.IdleMs);
		Check(card.Used == 0 && t.Rt == null, $"nothing drawn (menu, minimized, no effects): {card.Used / 1048576} MiB kept");

		// Drawing goes on, but smaller than before and not under half: 1920x1080 after 2560x1440.
		Ask(3840f, 2160f, 10000, out _);
		long now = 10000;
		for (; now < 10000 + EffectsTarget<Tex>.ShrinkMs * 2 + 100; now += 16) Ask(2880f, 1620f, now, out _);
		Check(card.Used < full * 3 / 4 && t.Rt.W >= 2882 && t.Rt.H >= 1622, $"smaller boxes for a while: {card.Used / 1048576} of {full / 1048576} MiB kept");
		// A box that comes and goes within the window does not make it again and again.
		int made = card.Made;
		for (int i = 0; i < 1000; i++, now += 16) Ask(i % 60 < 5 ? 2880f : 1700f, i % 60 < 5 ? 1620f : 1000f, now, out _);
		Check(card.Made == made, $"{card.Made - made} targets made for a box that comes and goes");

		for (long end = now + EffectsTarget<Tex>.ShrinkMs * 2 + 100; now < end; now += 16) Ask(100f, 80f, now, out _);
		Check(card.Used < 1 << 20, $"small effects only: {card.Used >> 10} KiB kept");

		// The card refuses the big one: coarser, the whole box, and no throw; the full size again later.
		t.Release();
		card.Budget = full / 2;
		bool drawn = false, threw = false;
		try { drawn = Ask(3840f, 2160f, now, out s); } catch (InvalidOperationException) { threw = true; }
		Check(!threw && drawn && s < 1f && s > 0.2f && t.Rt.W >= 3840f * s && t.Rt.H >= 2160f * s, $"refused: threw {threw}, drawn {drawn}, scale {s}");
		Check(threw || t.TakeRefusal() != null && t.TakeRefusal() == null, "the refusal is told once");
		int refused = card.Refused;
		if (!threw) for (int i = 0; i < 100; i++) Ask(3840f, 2160f, now + i * 16, out _);
		Check(card.Refused == refused, "refused again every frame");
		card.Budget = long.MaxValue;
		if (!threw) Ask(3840f, 2160f, now += EffectsTarget<Tex>.RetryMs, out s);
		Check(s == 1f, $"memory is back: scale {s}");
		// Not even a small one: no drawing, no throw, and it comes back.
		t.Release();
		card.Budget = 0;
		try { drawn = Ask(3840f, 2160f, now, out _); } catch (InvalidOperationException) { threw = true; }
		Check(!threw && !drawn && t.Rt == null, "no memory at all");
		refused = card.Refused;
		if (!threw) Ask(3840f, 2160f, now + 16, out _);
		Check(card.Refused == refused, "no memory at all: asked again every frame");
		card.Budget = long.MaxValue;
		if (!threw) drawn = Ask(3840f, 2160f, now + EffectsTarget<Tex>.RetryMs, out s);
		Check(drawn && s == 1f, "no memory at all: back later without reloading the mod");
		// Disposed by somebody else (the device).
		t.Rt?.Dispose();
		Check(threw || Ask(3840f, 2160f, now + EffectsTarget<Tex>.RetryMs + 16, out _) && !t.Rt.Gone, "a lost target is made again");
	}

	private static void Wiring()
	{
		using var st = typeof(EffectsTargetTests).Assembly.GetManifestResourceStream("EffectsRenderer.cs");
		string src = new StreamReader(st).ReadToEnd();
		foreach (string hook in new[] { "Main.OnTickForThirdPartySoftwareOnly {0} ReleaseIdleTargets;", "Main.OnResolutionChanged {0} ReleaseTargets;" })
			Check(src.Contains(string.Format(hook, "+=")) && src.Contains(string.Format(hook, "-=")), "wiring: " + hook);
		Check(src.Contains("v.Target.ReleaseIdle(now);") && src.Contains("v.Target.Prepare(gd, hw, hh, density, max, Environment.TickCount64, NewTarget, out float scale)")
			&& src.Split("new RenderTarget2D(").Length == 1, "wiring: every target goes through EffectsTarget");
	}
}
