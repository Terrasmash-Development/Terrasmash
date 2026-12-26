// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.UI.Prompts;

// world-prompt-size: a Game-scale prompt stays the same on-screen size at every camera zoom, and it grows with the UI scale.
// Its icon is rounded in on-screen pixels (the line times the zoom) and divided back, so it matches a screen-space line.
// run_private.py runs it as "worldprompt-new". "wps-no-zoom" drops the division by zoom, "wps-no-ui" drops the UI scale,
// "wps-times-zoom" multiplies by the zoom, "wps-raw-zoom" feeds a bad zoom straight through, and "wps-batch-icon" keeps
// the old rounding in batch units. Each must fail. Exit code 0 = every TEST passed.

static class WorldPromptTests
{
	const float Tol = 1e-4f;
	// (height / zoom) * zoom can miss the tile by an ulp. A wrong tile is at least 8 px off (16 px at zoom 1.5).
	const float IconTol = 0.05f;

	static int _n, _fail;

	static void Test(string name, bool ok)
	{
		_n++;
		Console.WriteLine((ok ? "TEST PASS " : "TEST FAIL ") + name);
		if (!ok)
			_fail++;
	}

	static bool Same(float a, float b) => float.IsFinite(a) && float.IsFinite(b) && MathF.Abs(a - b) <= Tol;

	static bool NearIcon(float a, float b) => float.IsFinite(a) && float.IsFinite(b) && MathF.Abs(a - b) <= IconTol;

	/// <summary>What Draw records: the picture's height in batch units, and where the text after it starts.</summary>
	sealed class Rec : IPromptSurface
	{
		public int Icons;
		public float IconH = -1f, TextX = -1f, TextSize = -1f;
		public bool CanDrawIcons => true;
		public float TextWidth(string s, float size) => s.Length * size * 0.5f;
		public void Text(string s, float x, float y, float size, int r, int g, int b, int a, bool outline)
		{
			if (TextX >= 0f)
				return;
			TextX = x;
			TextSize = size;
		}
		public bool Icon(PromptIcon icon, float x, float y, float height, int alpha)
		{
			Icons++;
			IconH = height;
			return true;
		}
	}

	/// <summary>What the Game-scale batch shows: it multiplies the scale we pass by the zoom. A bad zoom draws at 1.</summary>
	static float OnScreen(float nominal, float zoom, float ui)
	{
		float matrix = zoom > 1e-4f && float.IsFinite(zoom) ? zoom : 1f;
		return WorldPromptScale.GameLayer(nominal, zoom, ui) * matrix;
	}

	/// <summary>True when <paramref name="px"/> is a whole number of 16 px tiles (the on-screen icon stays crisp).</summary>
	static bool WholeTiles(float px)
	{
		if (!float.IsFinite(px) || px < 16f - IconTol || px > 96f + IconTol)
			return false;
		float tiles = MathF.Round(px / 16f);
		return MathF.Abs(px - tiles * 16f) <= IconTol && tiles >= 1f && tiles <= 6f;
	}

	static void Icons(float[] zooms, float[] uis)
	{
		// Zoom 1 is the screen-space rule, bit for bit: menus, HUD, pause, CSS and Controllers pass no zoom.
		float[] samples = { 1f, 14f, 16f, 17f, 30f, 31f, 45f, 46f, 400f };
		foreach (float line in samples)
			Test($"zoom 1 keeps today's icon rounding at line {line}", PromptText.IconHeight(line, 1f) == PromptText.IconHeight(line));
		float bad = PromptText.IconHeight(30f);
		Test("a zoom of 0 rounds like zoom 1", PromptText.IconHeight(30f, 0f) == bad);
		Test("a negative zoom rounds like zoom 1", PromptText.IconHeight(30f, -2f) == bad);
		Test("NaN zoom rounds like zoom 1", PromptText.IconHeight(30f, float.NaN) == bad);
		Test("an infinite zoom rounds like zoom 1", PromptText.IconHeight(30f, float.PositiveInfinity) == bad);

		// Round 1: at zoom 3 the line is about 29 px and the icon, rounded in batch units, is 48 px. The screen-space rule for 29 px is 32.
		float reported = 29f;
		float batch3 = reported / 3f;
		Test("zoom 3, 29 px line: the old batch rounding is 48 px on screen", PromptText.IconHeight(batch3) * 3f == 48f && PromptText.IconHeight(reported) == 32f);
		Test("zoom 3, 29 px line: the on-screen icon is that 32 px tile, not 48",
			NearIcon(PromptText.IconHeight(batch3, 3f) * 3f, 32f) && WholeTiles(PromptText.IconHeight(batch3, 3f) * 3f));

		// Mouse Text's line spacing is not in this suite. These spacings put the boosted nominal line inside a tile bucket
		// at UI scale 1 and 1.5 (away from the 16 / 30.5 / 45 steps), 22 px of spacing being the ~28 px line next to the report.
		float[] spacings = { 18f, 22f, 26f, 40f };
		foreach (float spacing in spacings)
		{
			foreach (float ui in uis)
			{
				float onScreenLine = spacing * WorldPromptScale.Nominal * ui * PromptText.Boost;
				foreach (float zoom in zooms)
				{
					float batch = spacing * WorldPromptScale.GameLayer(WorldPromptScale.Nominal, zoom, ui) * PromptText.Boost;
					float seenLine = batch * zoom;
					float rule = PromptText.IconHeight(seenLine);
					float seenIcon = PromptText.IconHeight(batch, zoom) * zoom;
					Test($"spacing {spacing} zoom {zoom} ui {ui}: on-screen icon {seenIcon} equals the screen-space rule {rule} for a {seenLine} px line",
						NearIcon(seenLine, onScreenLine) && NearIcon(seenIcon, rule) && seenIcon <= rule + IconTol && WholeTiles(seenIcon));
				}
			}
		}

		// Draw itself, not only the helper: the picture height and the gap reserved for it are the zoom-aware height.
		PromptStyle.Family = PromptFamily.Xbox;
		try
		{
			var screen = new Rec();
			PromptText.Draw(screen, "X: Activate", 0f, 0f, 20f, 255, 255, 255, 255, 0f, false);
			Test("a screen-space draw (no zoom) still uses a 32 px icon on a 30 px line",
				screen.Icons == 1 && screen.IconH == 32f && screen.TextSize == 30f && NearIcon(screen.TextX, 32f + 30f * PromptText.GapScale));
			var screenZoom = new Rec();
			PromptText.Draw(screenZoom, "X: Activate", 0f, 0f, 20f, 255, 255, 255, 255, 0f, false, 0f, null, 1f);
			Test("zoom 1 passed explicitly matches the omitted zoom", screenZoom.Icons == 1 && screenZoom.IconH == screen.IconH && NearIcon(screenZoom.TextX, screen.TextX));
			var small = new Rec();
			PromptText.Draw(small, "X: Activate", 0f, 0f, 12f, 255, 255, 255, 255, 0f, false);
			Test("a screen-space draw of an 18 px line still uses a 32 px icon", small.Icons == 1 && small.IconH == PromptText.IconHeight(18f) && small.IconH == 32f);

			foreach (float ui in uis)
			{
				float onScreen = reported * ui;
				foreach (float zoom in zooms)
				{
					float batch = onScreen / zoom;
					var rec = new Rec();
					PromptText.Draw(rec, "X: Activate", 0f, 0f, batch / PromptText.Boost, 255, 255, 255, 255, 0f, false, 0f, null, zoom);
					float rule = PromptText.IconHeight(rec.TextSize * zoom);
					float seenIcon = rec.IconH * zoom;
					Test($"draw zoom {zoom} ui {ui}: on-screen icon {seenIcon} equals the screen-space rule {rule}, and the gap uses that height",
						rec.Icons == 1 && NearIcon(rec.TextSize * zoom, onScreen) && NearIcon(seenIcon, rule) && seenIcon <= rule + IconTol
						&& WholeTiles(seenIcon) && NearIcon(rec.TextX, rec.IconH + rec.TextSize * PromptText.GapScale));
				}
			}
		}
		finally
		{
			PromptStyle.Family = PromptFamily.None;
		}
	}

	static void Main()
	{
		Test("the mechanism line still asks for 0.85, a little under mouse text (scale 1)",
			Same(WorldPromptScale.Nominal, 0.85f));

		float[] zooms = { 1f, 1.5f, 2f, 3f, 4f };
		float[] uis = { 1f, 1.5f };
		float[] nominals = { WorldPromptScale.Nominal, 1f };
		foreach (float nominal in nominals)
		{
			foreach (float ui in uis)
			{
				float want = nominal * ui;
				float first = OnScreen(nominal, zooms[0], ui);
				Test($"nominal {nominal} ui {ui}: on-screen at zoom 1 is nominal * ui ({first} vs {want})", Same(first, want));
				for (int i = 1; i < zooms.Length; i++)
				{
					float seen = OnScreen(nominal, zooms[i], ui);
					Test($"nominal {nominal} zoom {zooms[i]} ui {ui}: on-screen {seen} equals zoom 1 ({first})", Same(seen, first));
				}
				// The batch's multiply is cancelled by the scale we pass: zoom 3 asks for a third of zoom 1.
				float at1 = WorldPromptScale.GameLayer(nominal, 1f, ui);
				float at3 = WorldPromptScale.GameLayer(nominal, 3f, ui);
				Test($"nominal {nominal} ui {ui}: the scale passed at zoom 3 is a third of zoom 1", Same(at3 * 3f, at1));
			}
		}

		float ok = WorldPromptScale.GameLayer(0.85f, 1f, 1.5f);
		Test("zoom 0 is treated as 1", Same(WorldPromptScale.GameLayer(0.85f, 0f, 1.5f), ok));
		Test("a negative zoom is treated as 1", Same(WorldPromptScale.GameLayer(0.85f, -2f, 1.5f), ok));
		Test("NaN zoom is treated as 1", Same(WorldPromptScale.GameLayer(0.85f, float.NaN, 1.5f), ok));
		Test("an infinite zoom is treated as 1", Same(WorldPromptScale.GameLayer(0.85f, float.PositiveInfinity, 1.5f), ok));
		float uiOk = WorldPromptScale.GameLayer(0.85f, 2f, 1f);
		Test("UI scale 0 is treated as 1", Same(WorldPromptScale.GameLayer(0.85f, 2f, 0f), uiOk));
		Test("NaN UI scale is treated as 1", Same(WorldPromptScale.GameLayer(0.85f, 2f, float.NaN), uiOk));

		Icons(zooms, uis);

		Console.WriteLine("WORLD PROMPT TESTS " + (_n - _fail) + "/" + _n);
		Environment.Exit(_fail == 0 ? 0 : 1);
	}
}
