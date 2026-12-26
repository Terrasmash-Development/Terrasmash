// SPDX-License-Identifier: GPL-3.0-or-later
// S18-H3 (2026-12-25): the colour of the results' background. The real ResultsFlow takes the standings, the real ResultsPainter draws;
// the first gradient of the picture and the winner art's tint are read from a recording canvas.
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Results;

namespace MeleeTerraria.Common.Input
{
	public sealed class ButtonMap { public static readonly ButtonMap Default = new(); }
	public static class MenuButtonHints { public static string Results(ButtonMap map) => ""; }
}
namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>Only what the results painter reads of the 16:9 view.</summary>
	public readonly struct CssView
	{
		public readonly float X, Y, Width, Height;
		public CssView(float x, float y, float w, float h) { X = x; Y = y; Width = w; Height = h; }
		public float CenterX => X + Width * 0.5f;
		public (float X, float Y, float W, float H) WidePicture => (X, Y, Width, Height);
	}

	public static class CssPrompt
	{
		public static void Text(ICssCanvas c, string s, float x, float y, float size, CssColor col, float align, bool outline, float room) { }
	}
}

internal static class ResultsTeamColorTests
{
	private static int _checks, _failed;

	private sealed class Recorder : ICssCanvas
	{
		public CssColor? Background, Art;
		public void Rect(float x, float y, float w, float h, CssColor c) { }
		public void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom) => Background ??= top;
		public void Circle(float cx, float cy, float r, CssColor c) { }
		public void Ring(float cx, float cy, float r, float thickness, CssColor c) { }
		public void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c) { }
		public void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline) { }
		public float TextWidth(string s, float sizePx) => 0;
		public bool Image(string key, float x, float y, float w, float h, CssColor tint)
		{
			if (key.StartsWith("art/winner/", StringComparison.Ordinal))
				Art = tint;
			return true;
		}
		public void Clip(float x, float y, float w, float h) { }
		public void Unclip() { }
	}

	// The select screen's team colours (0 red, 1 blue, 2 green) and the port colours P1..P4: red, blue, yellow, green.
	private static readonly (int R, int G, int B) Red = (232, 64, 64), Blue = (70, 110, 240), Yellow = (240, 200, 40), Green = (60, 190, 80),
		Grey128 = (128, 128, 128), Grey90 = (90, 90, 90);

	/// <summary>A stock match whose ports keep <paramref name="stocks"/> stocks (0 = out at frame 600 + port).</summary>
	private static void Match(ResultsFlow f, string what, int[] teams, int[] stocks, bool[] human, bool teamMatch, (int R, int G, int B) expected,
	                          bool art = true, BossRushSummary bossRush = null)
	{
		var players = new ResultPlayer[ResultPlayer.Slots];
		for (int i = 0; i < players.Length; i++)
			players[i] = new ResultPlayer
			{
				Port = i, Present = true, Human = human[i], Team = teams[i], CharKind = 8, Stocks = stocks[i], ElimFrame = stocks[i] > 0 ? -1 : 600 + i,
			};
		f.Reset();
		f.BeginSign(MatchEndSign.Game, players, Standings.Rules.Stock, 1200, "test", () => 0, teamMatch, bossRush: bossRush);
		for (int i = 0; i < 2000 && f.Phase != ResultsPhase.Results; i++)
			f.Step(null);
		var c = new Recorder();
		var v = new CssView(0, 0, 1920, 1080);
		ResultsPainter.DrawResults(c, f, v, 1920, 1080, null);
		(int, int, int) Dim((int R, int G, int B) k, float t) => ((byte)(k.R * t), (byte)(k.G * t), (byte)(k.B * t));
		(int, int, int)? Rgb(CssColor? k) => k is { } x ? (x.R, x.G, x.B) : null;
		_checks++;
		bool ok = f.Phase == ResultsPhase.Results && Rgb(c.Background) == Dim(expected, 0.35f) && (!art || Rgb(c.Art) == Dim(expected, 0.65f));
		if (ok)
			return;
		_failed++;
		Console.WriteLine($"FAIL {what}: background {Rgb(c.Background)}, winner art {Rgb(c.Art)}; expected {Dim(expected, 0.35f)} and {Dim(expected, 0.65f)}");
	}

	private static int Main()
	{
		var f = new ResultsFlow();
		bool[] humans = { true, true, true, true }, cpuPartner = { true, true, true, false };
		int[] redOuter = { 0, 1, 1, 0 };
		Match(f, "red team (P1 + P4) wins: red, not P4's green", redOuter, new[] { 2, 0, 0, 1 }, humans, true, Red);
		Match(f, "red team wins with a CPU on P4: red, not grey", redOuter, new[] { 2, 0, 0, 1 }, cpuPartner, true, Red);
		Match(f, "blue team (P1 + P3) wins: blue", new[] { 1, 0, 1, 0 }, new[] { 1, 0, 1, 0 }, humans, true, Blue);
		Match(f, "green team (P1 + P2) wins: green, not P2's blue", new[] { 2, 2, 0, 0 }, new[] { 1, 1, 0, 0 }, humans, true, Green);
		Match(f, "blue team (P3) wins: blue, not P3's yellow", new[] { 0, 0, 1, 0 }, new[] { 0, 0, 3, 0 }, humans, true, Blue);
		Match(f, "a tie between teams: grey", redOuter, new[] { 1, 1, 1, 1 }, humans, true, Grey90, art: false);
		int[] free = { 0, 0, 0, 0 };
		Match(f, "free for all: P4's port colour", free, new[] { 0, 0, 0, 2 }, humans, false, Green);
		Match(f, "free for all: P3's port colour", free, new[] { 0, 0, 2, 0 }, humans, false, Yellow);
		Match(f, "free for all: a CPU winner is grey", free, new[] { 0, 0, 0, 2 }, cpuPartner, false, Grey128);
		Match(f, "a Boss Rush beaten: the winner's port colour, as before", free, new[] { 1, 1, 1, 1 }, humans, true, Green, art: true,
		      bossRush: new BossRushSummary { Won = true });
		Console.WriteLine(_failed == 0 ? $"TEST PASS results team colour ({_checks} checks)" : $"TEST FAIL results team colour ({_failed} of {_checks})");
		return _failed == 0 ? 0 : 1;
	}
}
