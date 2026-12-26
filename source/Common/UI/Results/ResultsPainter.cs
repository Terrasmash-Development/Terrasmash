// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.UI.Results
{
	/// <summary>Draws a 3D pose picture (a render target) in a box; false when there is none for that player.</summary>
	public interface IPosePictures
	{
		/// <summary><paramref name="which"/>: 0..3 a panel's model, 4 + i the big shot of winner i.</summary>
		bool Draw(int which, float x, float y, float w, float h);
	}

	/// <summary>
	/// Draws Melee's match end (docs/TERRASMASH_MODES.md, "Final de partida como Melee") with the select screen's canvas:
	///  - the sign over the frozen match: IfAll's own "GAME!" / "TIME!" frames converted by tools/result_convert ("game/N",
	///    "time/N", over the whole 16:9 view of the HUD camera, like "Ready" / "GO!"), else this mod's stand-in;
	///  - the results scene: the winner's big shot (x8 &lt; 0xA0) over a dark backdrop in the winner's colour, then the four
	///    panels (one per port, Melee's order): the fighter's pose picture, the place, the name, and the page the player is on
	///    (0 the KO table, 1 the totals, 2 the match), READY once START was pressed. The panels' art of GmRst.dat (pnlsce) is
	///    read from the user's private conversion; missing art keeps the stand-in boxes. Every text is English. Terraria-free.
	/// </summary>
	public static class ResultsPainter
	{
		/// <summary>The ports' colours of the stand-ins (Melee's P1 red, P2 blue, P3 yellow, P4 green; CPU grey).</summary>
		public static CssColor PortColor(int port, bool cpu) => cpu ? new CssColor(128, 128, 128) : port switch
		{
			0 => new CssColor(232, 64, 64),
			1 => new CssColor(70, 110, 240),
			2 => new CssColor(240, 200, 40),
			_ => new CssColor(60, 190, 80),
		};

		/// <summary>A team's colour (0 red, 1 blue, 2 green, as the select screen's costumes; 3 yellow): the port colours of
		/// the same name.</summary>
		public static CssColor TeamColor(int team) => team switch
		{
			0 => PortColor(0, false),
			1 => PortColor(1, false),
			2 => PortColor(3, false),
			3 => PortColor(2, false),
			_ => new CssColor(90, 90, 90),
		};

		/// <summary>The tint of the results' background and winner picture: in teams the winning TEAM's colour, whatever the port
		/// or kind of the player it is taken from (grey for a tie); else the winner's port colour (grey for a CPU).</summary>
		private static CssColor WinnerColor(ResultsFlow f, ResultPlayer win)
		{
			if (win == null || (f.Teams && f.Draw))
				return new CssColor(90, 90, 90);
			return f.Teams ? TeamColor(win.Team) : PortColor(win.Port, !win.Human);
		}

		public static void DrawSign(ICssCanvas c, ResultsFlow f, CssView v)
		{
			if (f == null || f.Phase != ResultsPhase.Sign)
				return;
			string key = (f.Sign == MatchEndSign.Time ? "time/" : "game/") + Math.Max(0, f.Frame);
			// agent:ans-camera (row 24): in a 4:3 view the 16:9 sign keeps its proportions, centred (its sides are transparent)
			var pic = v.WidePicture;
			if (c.Image(key, pic.X, pic.Y, pic.W, pic.H, CssColor.White))
				return;
			// the converted sign stays on its last frame once its animation ended (if_802F74D0 never frees it)
			for (int back = Math.Max(0, f.Frame) - 1; back >= Math.Max(0, f.Frame) - 120 && back >= 0; back--)
				if (c.Image((f.Sign == MatchEndSign.Time ? "time/" : "game/") + back, pic.X, pic.Y, pic.W, pic.H, CssColor.White))
					return;
			string word = f.Sign == MatchEndSign.Time ? "TIME!" : "GAME!";
			int fr = Math.Max(0, f.Frame);
			float pop = fr < 8 ? 1.5f - 0.5f * fr / 8f : 1f;
			float size = v.Height * 0.22f * pop;
			float cx = v.CenterX, cy = v.Y + v.Height * 0.40f;
			c.Text(word, cx + size * 0.05f, cy - size * 0.55f, size, new CssColor(20, 16, 6, 220), 0.5f, false);
			c.Text(word, cx, cy - size * 0.6f, size, f.Sign == MatchEndSign.Time ? new CssColor(250, 230, 120) : new CssColor(250, 210, 40), 0.5f, true);
		}

		/// <summary>The four panels' boxes in the 16:9 view (x, y, w, h).</summary>
		public static (float X, float Y, float W, float H) PanelBox(CssView v, int port)
		{
			float w = v.Width * 0.215f, gap = v.Width * 0.02f;
			float left = v.X + (v.Width - 4 * w - 3 * gap) * 0.5f;
			return (left + port * (w + gap), v.Y + v.Height * 0.07f, w, v.Height * 0.86f);
		}

		/// <summary>The panel's pose picture box: the game's 100 x 152 scissor, scaled into the panel's top half.</summary>
		public static (float X, float Y, float W, float H) ModelBox(CssView v, int port)
		{
			var p = PanelBox(v, port);
			float h = p.H * 0.48f, w = h * 100f / 152f;
			if (w > p.W * 0.92f)
			{
				w = p.W * 0.92f;
				h = w * 152f / 100f;
			}
			return (p.X + (p.W - w) * 0.5f, p.Y + p.H * 0.03f, w, h);
		}

		public static void DrawResults(ICssCanvas c, ResultsFlow f, CssView v, int backW, int backH, IPosePictures pics, string pageHint = null)
		{
			if (f == null || f.Phase != ResultsPhase.Results)
				return;
			c.Rect(0, 0, backW, backH, new CssColor(0, 0, 0));
			ResultPlayer win = f.Winner >= 0 && f.Winner < f.Players.Length ? f.Players[f.Winner] : null;
			CssColor wc = WinnerColor(f, win);
			c.Gradient(v.X, v.Y, v.Width, v.Height, Dim(wc, 0.35f), new CssColor(6, 6, 10));
			if (win != null && win.CharKind >= 0 && !f.Draw)
			{
				// agent:ans-camera (row 24): the 16:9 picture keeps its proportions; in a 4:3 view the clip shows its middle
				var pic = v.WidePicture;
				c.Clip(v.X, v.Y, v.Width, v.Height);
				c.Image("art/winner/" + win.CharKind, pic.X, pic.Y, pic.W, pic.H, Dim(wc, 0.65f));
				c.Unclip();
			}
			if (f.State < 1)
			{
				DrawWinnerShot(c, f, v, pics);
				return;
			}
			DrawPanels(c, f, v, pics, pageHint);
		}

		private static CssColor Dim(CssColor k, float t) => new((byte)(k.R * t), (byte)(k.G * t), (byte)(k.B * t));

		private static void DrawWinnerShot(ICssCanvas c, ResultsFlow f, CssView v, IPosePictures pics)
		{
			if (f.Draw)
			{
				// br-rounds-results: a lost Boss Rush has no winner (the scene of a draw), and says so in its own words
				c.Text(f.BossRush != null ? "GAME OVER" : "DRAW", v.X + v.Width * 0.5f, v.Y + v.Height * 0.4f, v.Height / 24f, CssColor.White, 0.5f, true);
				return;
			}
			int winners = 0;
			for (int i = 0; i < f.Players.Length; i++)
				if (f.Players[i].Present && f.Players[i].Rank == 0)
				{
					if (f.Players[i].CharKind >= 0)
						pics?.Draw(4 + i, v.X, v.Y, v.Width, v.Height);
					winners++;
				}
			// The Terrarian has no converted pose: the name goes over the pictures of the team mates who won too.
			foreach (ResultPlayer p in f.Players)
				if (p.Present && p.Rank == 0 && p.CharKind < 0)
					c.Text("TERRARIAN", v.X + v.Width * 0.5f, v.Y + v.Height * 0.4f, v.Height / 16f, CssColor.White, 0.5f, true);
			if (winners == 0)
				return;
			// fades in over the first frames, as the scene's light comes up
			float a = Math.Clamp((f.Frame + 1) / 20f, 0f, 1f);
			if (a < 1f)
				c.Rect(v.X, v.Y, v.Width, v.Height, new CssColor(0, 0, 0, (int)(255 * (1f - a))));
		}

		private static readonly string[] Ordinal = { "1st", "2nd", "3rd", "4th" };

		private static void DrawPanels(ICssCanvas c, ResultsFlow f, CssView v, IPosePictures pics, string pageHint)
		{
			// the panels rise into place over the intro (x1 = 1, frames 0..40)
			float t = Math.Clamp(f.PanelFrame / (float)MatchEndTiming.PanelIntroFrames, 0f, 1f);
			float rise = (1f - t) * (1f - t) * v.Height * 0.9f;
			for (int port = 0; port < ResultPlayer.Slots; port++)
			{
				var b = PanelBox(v, port);
				float y = b.Y + rise;
				ResultPlayer p = port < f.Players.Length ? f.Players[port] : null;
				if (p == null || !p.Present)
				{
					c.Rect(b.X, y, b.W, b.H, new CssColor(20, 20, 24, 200));
					continue;
				}
				CssColor col = PortColor(port, !p.Human);
				c.Gradient(b.X, y, b.W, b.H, Dim(col, 0.55f), Dim(col, 0.18f));
				c.Rect(b.X, y, b.W, b.H * 0.012f, col);
				c.Image("art/panel/" + port, b.X, y, b.W, b.H, CssColor.White);
				var m = ModelBox(v, port);
				pics?.Draw(port, m.X, m.Y + rise, m.W, m.H);
				float s = b.H / 40f;
				// the place: shown from the panels' frame 10 (fn_80177748); a Boss Rush has none (its players are on one side)
				if (f.BossRush == null && (f.PanelFrame >= MatchEndTiming.PanelPlacingsFrame || f.State >= 2))
				{
					int shown = Standings.ShownPlace(p);
					string place = f.Draw && p.Rank == 0 ? "DRAW" : shown >= 1 && shown <= 4 ? Ordinal[shown - 1] : shown.ToString();
					c.Text(place, b.X + b.W * 0.5f, y + b.H * 0.52f, s * 3.2f, p.Place == 0 ? new CssColor(255, 230, 90) : CssColor.White, 0.5f, true);
				}
				string name = p.CharKind < 0 ? "TERRARIAN" : Name(p.CharKind);
				bool run = f.BossRush != null;   // br-rounds-results: the name sits higher and the pages start higher (nine rows of the run fit)
				c.Text($"P{port + 1}{(p.Human ? "" : " CPU")}", b.X + b.W * 0.06f, y + b.H * 0.012f + s * 0.3f, s * 0.9f, CssColor.White, 0f, true);
				c.Text(name, b.X + b.W * 0.5f, y + b.H * (run ? 0.525f : 0.64f), s * 1.05f, CssColor.White, 0.5f, true);
				if (f.State >= 3)
				{
					if (run)
						DrawBossRushPage(c, f, p, b.X, y + b.H * 0.585f, b.W, s);
					else
						DrawPage(c, f, p, b.X, y + b.H * 0.70f, b.W, s);
				}
				if (f.State >= 3 && f.PagesLive && f.Ready[port] && p.Human)
				{
					c.Rect(b.X, y + b.H * 0.44f, b.W, s * 1.6f, new CssColor(0, 0, 0, 170));
					c.Text("READY", b.X + b.W * 0.5f, y + b.H * 0.44f + s * 0.25f, s * 1.1f, new CssColor(255, 230, 90), 0.5f, true);
				}
			}
			if (f.State == 2)
				c.Text("PRESS ANY BUTTON", v.CenterX, v.Y + v.Height * 0.955f, v.Height * 0.03f, CssColor.White, 0.5f, true);
			else if (f.State >= 3 && f.PagesLive)
				CssPrompt.Text(c, pageHint ?? MenuButtonHints.Results(ButtonMap.Default), v.CenterX, v.Y + v.Height * 0.955f, v.Height * 0.026f, new CssColor(220, 220, 220), 0.5f, true, v.Width * 0.96f);
		}

		private static string Name(int charKind)
		{
			int i = MeleeRoster.IndexOfCss(charKind);
			return i >= 0 ? MeleeRoster.All[i].Display.ToUpperInvariant() : "?";
		}

		private static string N(int v) => v < 0 ? "-" : v.ToString();

		/// <summary>One page of a panel (gmresult.c's lists: 0 the KO table, 1 the totals and damage, 2 the match).</summary>
		private static void DrawPage(ICssCanvas c, ResultsFlow f, ResultPlayer p, float x, float y, float w, float s)
		{
			int page = Math.Clamp(f.Page[p.Port], 0, ResultsFlow.Pages - 1);
			float row = s * 1.25f, size = s * 0.82f;
			float lx = x + w * 0.08f, rx = x + w * 0.92f;
			void Row(int i, string label, string value)
			{
				c.Text(label, lx, y + i * row, size, new CssColor(230, 230, 230), 0f, true);
				c.Text(value, rx, y + i * row, size, CssColor.White, 1f, true);
			}
			string unknown = p.EngineStats ? "" : "*";
			switch (page)
			{
				case 0:
					c.Text("KOs", lx, y - row * 0.05f, size, new CssColor(255, 220, 120), 0f, true);
					int r = 1;
					for (int j = 0; j < ResultPlayer.Slots && j < f.Players.Length; j++)
					{
						if (!f.Players[j].Present || j == p.Port)
							continue;
						Row(r++, $"  on P{j + 1}", N(p.Kills[j]) + unknown);
					}
					Row(r++, "Falls", N(p.TotalFalls - p.SelfDestructs) + unknown);
					Row(r, "SDs", N(p.SelfDestructs) + unknown);
					break;
				case 1:
					Row(0, "Total KOs", N(p.TotalKOs) + unknown);
					Row(1, "Total falls", N(p.TotalFalls) + unknown);
					Row(2, "Damage given", N(p.DamageGiven) + (p.DamageGiven >= 0 ? "%" : ""));
					Row(3, "Damage taken", N(p.DamageTaken) + (p.DamageTaken >= 0 ? "%" : ""));
					Row(4, "Peak damage", N(p.PeakDamage) + (p.PeakDamage >= 0 ? "%" : ""));
					Row(5, "Damage healed", N(p.DamageRecovered) + (p.DamageRecovered >= 0 ? "%" : ""));
					break;
				default:
					Row(0, "Place", Standings.ShownPlace(p).ToString());
					Row(1, p.HpLeft > 0 || p.Stocks <= 0 ? "HP left" : "Stocks left", p.HpLeft > 0 ? p.HpLeft.ToString() : p.Stocks.ToString());
					Row(2, "Out at", p.ElimFrame >= 0 ? Clock(p.ElimFrame) : "-");
					Row(3, "Damage", p.Percent + "%");
					break;
			}
			if (!p.EngineStats)
				c.Text("* counted by this mod", lx, y + row * 6.3f, size * 0.7f, new CssColor(170, 170, 170), 0f, false);
		}

		/// <summary>
		/// br-rounds-results: one page of a panel in a Boss Rush (BossRushSummary.PageRows: page 0 the run, then the boss list). The
		/// left text is cut with "..." to the room the right text leaves; the page number sits under the rows.
		/// </summary>
		private static void DrawBossRushPage(ICssCanvas c, ResultsFlow f, ResultPlayer p, float x, float y, float w, float s)
		{
			int page = Math.Clamp(f.Page[p.Port], 0, f.PageCount - 1);
			float row = s * 1.25f, size = s * 0.82f;
			float lx = x + w * 0.08f, rx = x + w * 0.92f;
			var rows = f.BossRush.PageRows(page, p.DamageTaken, p.PeakDamage);
			for (int i = 0; i < rows.Count; i++)
			{
				var (label, value) = rows[i];
				float room = (rx - lx) - (value.Length > 0 ? c.TextWidth(value, size) + size : 0f);
				bool head = page == 0 && i == 0;
				c.Text(Fit(c, label, size, room), lx, y + i * row, size, head ? new CssColor(255, 220, 120) : new CssColor(230, 230, 230), 0f, true);
				if (value.Length > 0)
					c.Text(value, rx, y + i * row, size, CssColor.White, 1f, true);
			}
			c.Text($"{page + 1} / {f.PageCount}", x + w * 0.5f, y + row * (BossRushSummary.RowsPerPage + 2.2f), size * 0.8f, new CssColor(170, 170, 170), 0.5f, false);
		}

		/// <summary>The text cut with "..." until it fits <paramref name="room"/> pixels.</summary>
		private static string Fit(ICssCanvas c, string text, float size, float room)
		{
			if (string.IsNullOrEmpty(text) || c.TextWidth(text, size) <= room)
				return text;
			string cut = text;
			while (cut.Length > 1 && c.TextWidth(cut + "...", size) > room)
				cut = cut.Substring(0, cut.Length - 1);
			return cut + "...";
		}

		/// <summary>Frames as m:ss.cc.</summary>
		public static string Clock(int frames)
		{
			int cs = frames % 60 * 100 / 60, sec = frames / 60;
			return $"{sec / 60}:{sec % 60:00}.{cs:00}";
		}
	}
}
