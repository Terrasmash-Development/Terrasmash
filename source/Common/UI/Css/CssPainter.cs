// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>An 8-bit RGBA colour (straight alpha).</summary>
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

	/// <summary>
	/// What the screen needs to draw, in backbuffer pixels. The mod implements it with Terraria's SpriteBatch and fonts
	/// (CssSpriteBatchCanvas); the synthetic test host implements it with a bitmap, to look at the layout without the game.
	/// </summary>
	public interface ICssCanvas
	{
		void Rect(float x, float y, float w, float h, CssColor c);

		/// <summary>A vertical gradient from <paramref name="top"/> to <paramref name="bottom"/>.</summary>
		void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom);

		void Circle(float cx, float cy, float r, CssColor c);

		void Ring(float cx, float cy, float r, float thickness, CssColor c);

		/// <summary>A thick straight segment (a rotated rectangle).</summary>
		void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c);

		/// <summary>Text with its top at <paramref name="y"/>; <paramref name="align"/> 0 = left edge at x, 0.5 = centred, 1 = right edge.</summary>
		void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline);

		float TextWidth(string s, float sizePx);

		/// <summary>An image converted from the user's disc (tools/css_convert), if it was loaded; false = draw the stand-in.</summary>
		bool Image(string key, float x, float y, float w, float h, CssColor tint);

		void Clip(float x, float y, float w, float h);

		void Unclip();
	}

	/// <summary>
	/// Draws the select screen from a <see cref="CssSession"/>, as clean as Melee's: the 16:9 view with its letterbox,
	/// the 25 portraits with their names, the mode box (MELEE, TEAM BATTLE, SPECIAL STAMINA or TERRASMASH: Melee's own
	/// pictures, the last one composed from Melee's letters), the marquee with Melee's one-line rule phrase, BACK, the
	/// four panels (port colour, HMN / CPU / NA tab, the chosen fighter in its costume, the name plate), the tokens, the
	/// hands and "ready to fight". Every element sits where the user's MnSlChr places it (CssGeometry / CssGrid); each
	/// one draws the converted texture when tools/css_convert has produced it and a plain stand-in of this mod's own
	/// otherwise. Melee writes almost nothing on this screen and neither does this painter: the marquee carries the rule
	/// phrase (or a short notice for a few seconds), the panels only the fighter's name, and the controls hint is one
	/// short line that fades out; anything else is a tooltip next to the hand, shown only while the hand is on something
	/// that takes a button. The mode itself is picked before this screen (CssMenu). Terraria-free.
	/// </summary>
	public static class CssPainter
	{
		// Port colours of the panels (red, blue, yellow, green: the four human frames of the panel texture), CPU grey.
		public static readonly CssColor[] PortColor =
		{
			new(214, 46, 46), new(46, 86, 214), new(222, 182, 26), new(38, 160, 62),
		};

		public static readonly CssColor CpuColor = new(128, 128, 136), ClosedColor = new(46, 48, 60);

		public static CssColor DoorColor(CssPort p) => p.Kind switch
		{
			PortKind.Human => PortColor[p.Index],
			PortKind.Cpu => CpuColor,
			_ => ClosedColor,
		};

		public static string KindLabel(PortKind k) => k switch
		{
			PortKind.Human => "HMN",
			PortKind.Cpu => "CPU",
			_ => "NA",
		};

		public static string RulesName(TerrasmashMode r) => TerrasmashModes.Name(r);

		/// <summary>The marquee's line: Melee's own rule phrase for the mode (TerrasmashModes.RulesLine).</summary>
		public static string RulesLine(CssSession s) => TerrasmashModes.RulesLine(s.Rules, s.StocksOption, s.TimeLimitOption, s.StaminaHpOption);

		/// <summary>
		/// The converted mode-box picture: "mode/1" MELEE (Melee's VS mode, stock or time), "mode/teams" TEAM BATTLE
		/// (A on the box), "mode/0" SPECIAL STAMINA, "mode/terrasmash" TERRASMASH (composed by css_convert from the
		/// letters of Melee's own mode words).
		/// </summary>
		public static string ModeImageKey(TerrasmashMode r, bool teams = false)
			=> r == TerrasmashMode.Terrasmash ? "mode/terrasmash" : teams ? "mode/teams" : r == TerrasmashMode.Stamina ? "mode/0"
			 : r == TerrasmashMode.BossRush ? "mode/bossrush" : "mode/1";   // g16: no converted picture; the text stand-in is drawn

		/// <summary>What the mode box says when its picture is missing (the stand-in).</summary>
		public static string ModeBoxText(TerrasmashMode r, bool teams)
			=> r == TerrasmashMode.Terrasmash ? "TERRASMASH" : teams ? "TEAM BATTLE" : r == TerrasmashMode.Stamina ? "STAMINA"
			 : r == TerrasmashMode.BossRush ? "BOSS RUSH" : "MELEE";

		/// <summary>The portrait picture of a cell in a costume: portrait/{cell}/{costume}; costume 0 is portrait/{cell}.</summary>
		public static string PortraitKey(int cell, int costume) => costume > 0 ? $"portrait/{cell}/{costume}" : "portrait/" + cell;

		/// <summary>Frames the controls hint stays fully visible, then it fades over 2 s.</summary>
		public const int HintFrames = 300;

		/// <summary>True while drawing a frame whose background came from the converted pictures (portraits, bands and
		/// BACK are in it: their stand-ins are skipped).</summary>
		private static bool _full;

		/// <summary>
		/// The loaded player's head, in screen pixels of the Terrarian cell (x, y, width, height). The host sets it for
		/// one frame; tests leave it null. The converted background does not include this cell, so it is drawn either way.
		/// </summary>
		public static Action<float, float, float, float> PaintTerrarianHead;

		/// <summary>
		/// controllers-screen (round 2): a hand that is not drawn this frame (it still acts): P1's hand without a controller is the mouse's, shown
		/// only while the menus' mouse hand is (CssSystem sets it). Null (the tests): every hand is drawn, as before.
		/// </summary>
		public static Func<CssPort, bool> HandHidden;

		/// <summary>One frame. <paramref name="backbufferW"/> x <paramref name="backbufferH"/> is filled black around the view.</summary>
		public static void Draw(ICssCanvas c, CssSession s, CssView v, int backbufferW, int backbufferH, string hint = null, ButtonMap? buttons = null)
		{
			ButtonMap map = buttons ?? ButtonMap.Default;
			// Letterbox / pillarbox: black outside the view (16:9, or 4:3 in the 4:3 modes: agent:ans-camera, row 24).
			c.Rect(0, 0, backbufferW, backbufferH, CssColor.Black);
			c.Clip(v.X, v.Y, v.Width, v.Height);

			var bg = v.WidePicture;   // the 16:9 picture, its middle shown by the clip in a 4:3 view
			_full = c.Image("bg", bg.X, bg.Y, bg.W, bg.H, CssColor.White);
			if (!_full)
				DrawBackground(c, s, v);
			DrawTopBar(c, s, v);
			if (!_full)
			{
				for (int i = 0; i < s.Cells.Length; i++)
					DrawCell(c, s, v, i);
				DrawRandomCorners(c, s, v);
			}
			// The side cell is not in the converted background, and it is not one of the 25 portraits.
			DrawTerrarianCell(c, s, v);
			for (int p = 0; p < CssSession.PortCount; p++)
				DrawPanel(c, s, v, s.Ports[p]);
			// Placed tokens under the hands, carried ones on top.
			foreach (CssPort p in s.Ports)
				if (p.Kind != PortKind.Closed && p.TokenPlaced)
					DrawToken(c, s, v, p);
			if (s.ReadyFrames > 0)
				DrawReadyBanner(c, s, v, map);
			foreach (CssPort p in s.Ports)
				if (p.Kind != PortKind.Closed && p.CarriedBy >= 0 && s.Ports[p.CarriedBy].Present)
					DrawToken(c, s, v, p);
			foreach (CssPort p in s.Ports)
				if (p.HasHand && p.Present && !(HandHidden?.Invoke(p) ?? false))
					DrawHand(c, s, v, p);
			foreach (CssPort p in s.Ports)
				if (p.HasHand && p.Present && !(HandHidden?.Invoke(p) ?? false))
					DrawTooltip(c, s, v, p, map);

			// The controls line: one short line at the bottom, gone after HintFrames (the hands start over it).
			int hintAlpha = s.Frame < HintFrames ? 210 : Math.Max(0, 210 - (s.Frame - HintFrames) * 2);
			if (!string.IsNullOrEmpty(hint) && hintAlpha > 0)
			{
				var (hx, hy) = v.ToScreen(0f, -26.9f);
				CssPrompt.Text(c, hint, hx, hy, Math.Max(10f, v.Scale * 0.95f), new CssColor(190, 196, 220, hintAlpha), 0.5f, true, v.Width * 0.96f);
			}
			c.Unclip();
		}

		private static void DrawBackground(ICssCanvas c, CssSession s, CssView v)
		{
			c.Gradient(v.X, v.Y, v.Width, v.Height, new CssColor(10, 12, 34), new CssColor(26, 32, 74));
			// Slow rings, after the screen's turning background (its animation restarts every 200 frames).
			float t = s.Frame % 200 / 200f;
			var (cx, cy) = v.ToScreen(0f, 4f);
			for (int k = 0; k < 4; k++)
			{
				float r = v.Scale * (14f + 9f * k + 3f * MathF.Sin((t + k * 0.25f) * MathF.Tau));
				c.Ring(cx, cy, r, v.Scale * 0.6f, new CssColor(80, 110, 200, 26));
			}
		}

		private static void DrawTopBar(ICssCanvas c, CssSession s, CssView v)
		{
			// The band behind the top bar (the menu model's first mesh spans y 17.9 upward, edge to edge).
			var (bx, by, bw, bh) = v.ToScreen(new CssBox(-60f, 60f, 32f, 18.4f));
			if (!_full)
			{
				c.Rect(bx, by, bw, bh, new CssColor(0, 0, 0, 120));
				c.Rect(bx, by + bh - v.Scale * 0.18f, bw, v.Scale * 0.18f, new CssColor(150, 160, 210, 160));
			}

			// The mode box (top left): Melee's own picture of the mode (A on it toggles TEAM BATTLE, as in Melee). The
			// stand-in writes the mode's word in black on the band, where the picture would be.
			var (ix, iy, iw, ih) = v.ToScreen(CssGeometry.ModeImageBox);
			var (mx, my, mw, mh) = v.ToScreen(CssGeometry.ModeNameBox);
			if (!c.Image(ModeImageKey(s.Rules, s.Teams), ix, iy, iw, ih, CssColor.White))
			{
				string word = ModeBoxText(s.Rules, s.Teams);
				float size = mh * 0.5f;
				if (c.TextWidth(word, size) > mw * 0.98f)
					size *= mw * 0.98f / c.TextWidth(word, size);
				c.Text(word, mx + mw * 0.5f, my + mh * 0.5f - size * 0.55f, size, _full ? new CssColor(20, 20, 24) : CssColor.White, 0.5f, !_full);
			}

			// The marquee (the dark box of the top bar, x -12.8..20.3, y 20.9..23.5): Melee writes its one-line rule
			// phrase there ("An endless KO fest!"); a notice takes its place for a few seconds.
			var (rx, ry) = v.ToScreen(CssGeometry.RulesCenterX, CssGeometry.RulesCenterY + 0.68f);
			string notice = s.Marquee;
			string rules = notice ?? RulesLine(s);
			float rsize = v.Scale * 1.35f;
			float maxW = v.Scale * 31f;
			if (c.TextWidth(rules, rsize) > maxW)
				rsize *= maxW / c.TextWidth(rules, rsize);
			c.Text(rules, rx, ry, rsize, notice != null ? new CssColor(255, 170, 120) : new CssColor(235, 238, 255), 0.5f, true);

			// BACK (top right): part of the converted background when there is one.
			var (kx, ky) = v.ToScreen(21.85f, 25.6f);
			float kw = v.Scale * 9f, kh = v.Scale * 3.4f;
			if (!_full)
			{
				c.Rect(kx, ky, kw, kh, new CssColor(60, 64, 90, 220));
				c.Text("BACK", kx + kw * 0.5f, ky + kh * 0.14f, kh * 0.7f, CssColor.White, 0.5f, true);
			}
		}

		private static bool HoveredBy(CssSession s, int cell, out int port)
		{
			foreach (CssPort p in s.Ports)
				if (p.Kind != PortKind.Closed && p.Cell == cell)
				{
					port = p.Index;
					return true;
				}
			port = -1;
			return false;
		}

		private static void DrawCell(ICssCanvas c, CssSession s, CssView v, int i)
		{
			CssCell cell = s.Cells[i];
			var (x, y, w, h) = v.ToScreen(cell.DrawBox, cell.DrawZ);
			bool taken = HoveredBy(s, i, out int port);
			if (!c.Image("cell/" + i, x, y, w, h, CssColor.White))
			{
				c.Rect(x, y, w, h, new CssColor(18, 20, 30, 235));
				c.Gradient(x + 2, y + 2, w - 4, h - 4, new CssColor(64, 70, 104), new CssColor(30, 33, 52));
				DrawFittedName(c, cell.Label, x + w * 0.5f, y + h * 0.5f, w * 0.9f, Math.Max(9f, h * 0.2f));
			}
			if (taken)
			{
				CssColor pc = s.Ports[port].Kind == PortKind.Cpu ? CpuColor : PortColor[port];
				float t = Math.Max(2f, v.Scale * 0.16f);
				c.Rect(x, y, w, t, pc);
				c.Rect(x, y + h - t, w, t, pc);
				c.Rect(x, y, t, h, pc);
				c.Rect(x + w - t, y, t, h, pc);
			}
		}

		/// <summary>A name centred on (cx, cy), split on its last space and shrunk until it fits <paramref name="maxW"/>.</summary>
		private static void DrawFittedName(ICssCanvas c, string label, float cx, float cy, float maxW, float size)
		{
			string[] lines = { label };
			if (c.TextWidth(label, size) > maxW)
			{
				int sp = label.LastIndexOf(' ');
				if (sp > 0)
					lines = new[] { label[..sp], label[(sp + 1)..] };
			}
			float widest = 0f;
			foreach (string l in lines)
				widest = Math.Max(widest, c.TextWidth(l, size));
			if (widest > maxW)
				size *= maxW / widest;
			float lineH = size * 1.1f;
			float top = cy - lineH * lines.Length * 0.5f;
			for (int k = 0; k < lines.Length; k++)
				c.Text(lines[k], cx, top + k * lineH, size, new CssColor(240, 242, 255), 0.5f, true);
		}

		private static void DrawRandomCorners(ICssCanvas c, CssSession s, CssView v)
		{
			if (!s.AllUnlocked)
				return;
			foreach (CssBox b in CssGrid.RandomCorners)
			{
				var (x, y, w, h) = v.ToScreen(b);
				if (c.Image("random", x, y, w, h, CssColor.White))
					continue;
				c.Rect(x + w * 0.1f, y + h * 0.1f, w * 0.8f, h * 0.8f, new CssColor(40, 44, 66, 160));
				c.Text("?", x + w * 0.5f, y + h * 0.18f, h * 0.6f, new CssColor(200, 205, 230, 220), 0.5f, true);
			}
		}

		/// <summary>The name a port's panel shows: SHEIK while a human on Zelda's cell holds A, else the cell's label.</summary>
		private static string PanelName(CssSession s, CssPort p)
		{
			if (p.Cell < 0)
				return "";
			// Cell 25 is not a slot of Cells (length 25).
			if (TerrarianPick.IsCell(p.Cell))
				return TerrarianPick.Label;
			return p.Cell == CssGrid.ZeldaIndex && SheikPending(s, p) ? CssGrid.SheikLabel : s.Cells[p.Cell].Label;
		}

		/// <summary>
		/// The Terrarian cell: Melee's own look when it could be composed (<see cref="CssTerrarianCell"/>), and the same grey veil over it. Else the
		/// stand-in, the player's head, a grey veil only while an incompatible token is on it and no
		/// eligible token is, then the badge and the name on top of that veil. Tokens are drawn later, so the head does
		/// not cover a token.
		/// </summary>
		private static void DrawTerrarianCell(ICssCanvas c, CssSession s, CssView v)
		{
			CssCell cell = CssGrid.Terrarian;
			var (x, y, w, h) = v.ToScreen(cell.DrawBox, cell.DrawZ);
			bool picture = c.Image(CssTerrarianCell.Key, x, y, w, h, CssColor.White);   // head and name are in it
			if (!picture)
			{
				c.Rect(x, y, w, h, new CssColor(28, 36, 28, 235));
				if (w > 4f && h > 4f)
					c.Gradient(x + 2, y + 2, w - 4, h - 4, new CssColor(70, 110, 74), new CssColor(24, 40, 30));
				PaintTerrarianHead?.Invoke(x, y, w, h);
			}
			HandsOverTerrarian(s, out bool incompatible, out bool eligible);
			if (TerrarianPick.ShowRefusal(incompatible, eligible))
				c.Rect(x, y, w, h, new CssColor(12, 12, 16, 137));
			if (picture)
				return;
			float badge = Math.Max(8f, h * 0.16f);
			c.Text(TerrarianPick.Badge, x + w * 0.5f, y + h * 0.06f, badge, new CssColor(255, 214, 96), 0.5f, true);
			DrawFittedName(c, TerrarianPick.Label, x + w * 0.5f, y + h * 0.72f, w * 0.9f, Math.Max(9f, h * 0.16f));
		}

		/// <summary>
		/// A token is over the cell when its point (the carrier's, or an empty present hand's) is strictly inside the hit
		/// box. A token resting on a portrait does not grey the cell. Eligibility is the token's owner, not the hand.
		/// </summary>
		private static void HandsOverTerrarian(CssSession s, out bool incompatible, out bool eligible)
		{
			incompatible = false;
			eligible = false;
			CssBox hit = CssGrid.Terrarian.Hit;
			foreach (CssPort p in s.Ports)
			{
				if (p.Kind == PortKind.Closed)
					continue;
				float x, y;
				if (p.CarriedBy >= 0)
				{
					CssPort carrier = s.Ports[p.CarriedBy];
					x = carrier.CursorX + CssGeometry.HeldTokenDx;
					y = carrier.CursorY + CssGeometry.HeldTokenDy;
				}
				else if (p.HasHand && p.Present && p.Carrying < 0)
				{
					x = p.CursorX + CssGeometry.HeldTokenDx;
					y = p.CursorY + CssGeometry.HeldTokenDy;
				}
				else
					continue;
				if (!hit.Contains(x, y))
					continue;
				if (TerrarianPick.MayLand(p.Index, p.Kind, TerrarianPick.CellIndex, s.Rules, s.TerrarianPvp))
					eligible = true;
				else
					incompatible = true;
			}
		}

		private static void DrawPanel(ICssCanvas c, CssSession s, CssView v, CssPort p)
		{
			var (x, y, w, h) = v.ToScreen(CssGeometry.PanelBox(p.Index));
			var (ax, ay, aw, ah) = v.ToScreen(CssGeometry.PanelImageBox(p.Index));
			CssColor col = DoorColor(p);
			string state = p.Kind == PortKind.Closed ? "closed" : p.Kind == PortKind.Cpu ? "cpu" : "human";
			bool real = c.Image($"panel/{p.Index}/{state}", ax, ay, aw, ah, CssColor.White);
			if (!real)
			{
				c.Rect(x - 2, y - 2, w + 4, h + 4, new CssColor(12, 12, 18, 220));
				c.Gradient(x, y, w, h, col.Scale(p.Kind == PortKind.Closed ? 1f : 0.95f), col.Scale(0.45f));
			}

			if (p.Kind != PortKind.Closed)
			{
				// The fighter's picture in its costume (or its name, large) over the panel.
				int cell = p.Cell;
				var (fx, fy, fw, fh) = v.ToScreen(CssGeometry.PortraitBox(p.Index));
				if (cell >= 0 && !c.Image(PortraitKey(cell, p.Costume), ax, ay, aw, ah, CssColor.White)
				    && !c.Image(PortraitKey(cell, 0), ax, ay, aw, ah, CssColor.White))
					DrawFittedName(c, PanelName(s, p), fx + fw * 0.5f, fy + fh * 0.42f, fw * 0.92f, v.Scale * 1.9f);
				// The port number, big and faint, like the panel's emblem area (the stand-in only).
				var (ex, ey) = v.ToScreen(PanelCenter(p.Index), -9.5f);
				if (cell < 0 && !real)
					c.Text(p.Kind == PortKind.Cpu ? "CP" : "P" + (p.Index + 1), ex, ey, v.Scale * 4.2f, new CssColor(255, 255, 255, 70), 0.5f, false);

				// Name plate along the bottom: the fighter's name, nothing else.
				var (nx, ny, nw, nh) = v.ToScreen(CssGeometry.NamePlateBox(p.Index));
				if (!real)
					c.Rect(nx, ny, nw, nh, new CssColor(0, 0, 0, 120));
				string name = PanelName(s, p);
				if (name.Length > 0)
				{
					float size = nh * 0.62f;
					if (c.TextWidth(name, size) > nw * 0.94f)
						size *= nw * 0.94f / c.TextWidth(name, size);
					c.Text(name, nx + nw * 0.5f, ny + nh * 0.16f, size, CssColor.White, 0.5f, true);
				}
			}
			else
			{
				// A closed door shows nothing, as in Melee. The one exception: the shared-P1 controller holding Z on this
				// door's tab to take it (a half-second gesture) gets a filling bar, so the hold is seen to count.
				CssPort p0 = s.Ports[0];
				if (s.MultiplayerAllowed && s.SharedJoinable && p0.SplitDoor == p.Index && p0.SplitHoldFrames > 0)
				{
					var (gx, gy) = v.ToScreen(CssGeometry.PanelLeft[p.Index] + 1.2f, -12f);
					float gw = v.Scale * (CssGeometry.PanelWidth - 2.4f), gh = v.Scale * 0.9f;
					c.Rect(gx, gy, gw, gh, new CssColor(0, 0, 0, 150));
					c.Rect(gx, gy, gw * Math.Min(1f, p0.SplitHoldFrames / (float)CssSession.SplitHoldFrames), gh, new CssColor(255, 230, 120, 230));
				}
			}

			if (p.Kind == PortKind.Cpu && s.CpuHasBrain)
				DrawCpuLevel(c, s, v, p);
			// HMN / CPU / NA tab, top left of the panel.
			var (tx, ty, tw, th) = v.ToScreen(CssGeometry.KindTabBox(p.Index), 0.8f);
			if (!c.Image($"tab/{p.Index}/{state}", ax, ay, aw, ah, CssColor.White))
			{
				c.Rect(tx, ty, tw, th, new CssColor(0, 0, 0, 170));
				c.Text(KindLabel(p.Kind), tx + tw * 0.5f, ty + th * 0.1f, th * 0.78f,
				       p.Kind == PortKind.Human ? col.Scale(1.15f) : new CssColor(220, 220, 228), 0.5f, true);
			}
			if (s.Teams && p.Kind != PortKind.Closed)
			{
				// Align the visible button with the fingertip at the native cursor hit box.
				CssBox button = CssGeometry.TeamButtonHit[p.Index].Offset(CssSession.FingertipDx, CssSession.FingertipDy);
				var (bx, by, bw, bh) = v.ToScreen(button);
				CssColor team = p.Team == 0 ? PortColor[0] : p.Team == 1 ? PortColor[1] : PortColor[3];
				c.Rect(bx, by, bw, bh, CssColor.Black);
				c.Rect(bx + 1, by + 1, bw - 2, bh - 2, team);
				string label = p.Team == 0 ? "RED" : p.Team == 1 ? "BLUE" : "GREEN";
				float size = bh * 0.38f;
				float labelWidth = c.TextWidth(label, size);
				if (labelWidth > bw * 0.9f) size *= bw * 0.9f / labelWidth;
				c.Text(label, bx + bw * 0.5f, by + bh * 0.3f, size, CssColor.White, 0.5f, true);
			}
			// The port label at the panel's top right (the stand-in only: the real panel shows it on the coin and hand).
			if (!real)
			{
				var (lx, ly) = v.ToScreen(CssGeometry.PanelLeft[p.Index] + CssGeometry.PanelWidth - 0.5f, -2.9f);
				c.Text("P" + (p.Index + 1), lx, ly, v.Scale * 1.3f, p.Kind == PortKind.Closed ? new CssColor(150, 150, 160) : CssColor.White, 1f, true);
			}
		}

		/// <summary>
		/// Melee's CPU level slider under the port: the number, nine notches, and the knob at 1.25*(level-1) across the plate.
		/// Only a Versus CPU with the export reaches here (the caller). Terrasmash and Boss Rush keep the dummy notice instead.
		/// </summary>
		private static void DrawCpuLevel(ICssCanvas c, CssSession s, CssView v, CssPort p)
		{
			var (bx, by, bw, bh) = v.ToScreen(CssGeometry.CpuLevelBox(p.Index));
			c.Rect(bx, by, bw, bh, new CssColor(0, 0, 0, 220));
			float label = bh * 0.36f;
			c.Text("LEVEL " + p.CpuLevel, bx + bw * 0.5f, by + bh * 0.04f, label, CssColor.White, 0.5f, true);
			float trackY = by + bh * 0.58f;
			float trackH = Math.Max(2f, bh * 0.10f);
			c.Rect(bx + bw * 0.04f, trackY, bw * 0.92f, trackH, new CssColor(60, 66, 96));
			for (int n = CssGeometry.CpuLevelMin; n <= CssGeometry.CpuLevelMax; n++)
			{
				var (nx, ny, nw, nh) = v.ToScreen(CssGeometry.CpuLevelNotch(p.Index, n));
				bool on = n <= p.CpuLevel;
				float tw = Math.Max(1f, nw * 0.22f);
				c.Rect(nx + (nw - tw) * 0.5f, ny + nh * 0.60f, tw, nh * 0.28f,
					n == p.CpuLevel ? CssColor.White : on ? new CssColor(186, 198, 235) : new CssColor(90, 96, 120));
			}
			var (hx, hy) = CssGeometry.CpuLevelHandle(p.Index, p.CpuLevel);
			var (px, py) = v.ToScreen(hx, hy);
			float hr = Math.Max(3f, v.Scale * 0.55f);
			bool held = false;
			for (int i = 0; i < CssSession.PortCount; i++)
				if (s.Ports[i].CpuSlider == p.Index)
					held = true;
			c.Circle(px, py, hr + v.Scale * 0.12f, CssColor.Black);
			c.Circle(px, py, hr, held ? new CssColor(255, 214, 64) : CssColor.White);
		}

		private static float PanelCenter(int port) => CssGeometry.PanelLeft[port] + CssGeometry.PanelWidth * 0.5f;

		/// <summary>The panel says SHEIK while a human on Zelda's cell holds A (she becomes Sheik if Start comes then).</summary>
		private static bool SheikPending(CssSession s, CssPort p)
			=> p.Kind == PortKind.Human && p.Present && (p.PrevHeld & Input.PadButton.A) != 0 && p.Carrying < 0;

		private static void DrawToken(ICssCanvas c, CssSession s, CssView v, CssPort p)
		{
			float bounce = p.LandTimer > 0 ? MathF.Sin(p.LandTimer / (float)CssSession.LandFrames * MathF.PI) * 0.5f : 0f;
			var (cx, cy) = v.ToScreen(p.TokenX, p.TokenY + bounce);
			float r = CssGeometry.TokenRadius * v.Scale;
			CssColor col = p.Kind == PortKind.Cpu ? CpuColor : PortColor[p.Index];
			float half = CssGeometry.TokenImageHalf * v.Scale;
			if (c.Image("token/" + (p.Kind == PortKind.Cpu ? "cpu" : p.Index.ToString()), cx - half, cy - half, 2 * half, 2 * half, CssColor.White))
				return;
			c.Circle(cx + r * 0.18f, cy + r * 0.22f, r * 1.05f, new CssColor(0, 0, 0, 100));
			c.Circle(cx, cy, r, new CssColor(250, 250, 250));
			c.Circle(cx, cy, r * 0.84f, col);
			c.Ring(cx, cy, r * 0.62f, r * 0.08f, new CssColor(255, 255, 255, 90));
			c.Text(p.Kind == PortKind.Cpu ? "CP" : (p.Index + 1).ToString(), cx, cy - r * 0.55f, r * 1.05f, CssColor.White, 0.5f, true);
		}

		private static void DrawHand(ICssCanvas c, CssSession s, CssView v, CssPort p)
		{
			var (x, y) = v.ToScreen(p.CursorX, p.CursorY, CssGeometry.HandZ);
			float k = v.Scale * CssGeometry.DepthScale(CssGeometry.HandZ);
			float w = CssGeometry.HandWidth * k, h = CssGeometry.HandHeight * k;
			// The screen's three hand pictures: 1 holding a token, 0 pointing (over the panels or the top bar), 2 open.
			int pose = p.Carrying >= 0 ? 1 : p.CursorY < CssGeometry.TokenReturnY || p.CursorY > 22f ? 0 : 2;
			if (!c.Image("hand/" + pose, x, y, w, h, CssColor.White))
			{
				// A stand-in glove: a palm and an index finger whose tip is the hand's fingertip point (+5.2, -1.1).
				float tipX = x + CssSession.FingertipDx * k, tipY = y - CssSession.FingertipDy * k;
				float palmX = x + 3.3f * k, palmY = y + 5.4f * k;
				CssColor glove = new(246, 246, 250), edge = new(40, 40, 52);
				c.Line(palmX, palmY, tipX, tipY, 1.5f * k + 3f, edge);
				c.Circle(palmX, palmY, 2.5f * k + 1.5f, edge);
				c.Circle(tipX, tipY, 0.75f * k + 1.5f, edge);
				c.Line(palmX, palmY, tipX, tipY, 1.5f * k, glove);
				c.Circle(palmX, palmY, 2.5f * k, glove);
				c.Circle(tipX, tipY, 0.75f * k, glove);
			}
			// The port badge on the back of the hand.
			float bx = x + CssGeometry.HandBadgeDx * k, by = y - CssGeometry.HandBadgeDy * k;
			float bw = CssGeometry.HandBadgeW * k, bh = CssGeometry.HandBadgeH * k;
			if (!c.Image("handbadge/" + p.Index, bx, by, bw, bh, CssColor.White))
			{
				c.Rect(bx, by, bw, bh, PortColor[p.Index]);
				c.Text("P" + (p.Index + 1), bx + bw * 0.5f, by + bh * 0.06f, bh * 0.82f, CssColor.White, 0.5f, true);
			}
		}

		/// <summary>
		/// What a hand's buttons do where it is, as a few words next to the hand, only while it is on something that takes
		/// a button that is not obvious: the mode box (select toggles team battle, in the modes that have it), a closed tab the shared
		/// controller may take (hold the grab button), the hand's own panel while its fighter has colours (the two jump buttons),
		/// and a CPU's token carried over a portrait. The letters are the physical ones of <paramref name="buttons"/> (null = Nintendo).
		/// The layout note stays on the screen's bottom line, not on every tooltip. Nothing elsewhere.
		/// </summary>
		public static string Tooltip(CssSession s, CssPort p, ButtonMap? buttons = null) => Tooltip(s, p, buttons, PromptDevice.Both);

		/// <summary>
		/// menu-ab: the tooltip for one device. A Pad hand names the controller's buttons by the menu map (accept = printed A); the keyboard's (the mouse) names
		/// CLICK, R-CLICK and Q / E. Both is the old combined wording.
		/// </summary>
		public static string Tooltip(CssSession s, CssPort p, ButtonMap? buttons, PromptDevice device)
		{
			ButtonMap map = buttons ?? ButtonMap.Default;
			bool kb = device == PromptDevice.Keyboard;
			string select = kb ? "CLICK" : MenuButtonHints.Select(map), back = kb ? "R-CLICK" : MenuButtonHints.Back(map);
			string color = (kb ? "Q / E" : MenuButtonHints.JumpX(map) + " / " + MenuButtonHints.JumpY(map)) + ": COLOR";
			if (p.Carrying >= 0)
			{
				// Melee's carry path: the jump buttons over a portrait recolour the carried token's fighter. Said for a CPU's token only (how
				// a CPU's colour changes is not obvious; a player's own token is recoloured the same way).
				CssPort t = s.Ports[p.Carrying];
				return t.Index != p.Index && t.Cell >= 0 && t.CostumeCell >= 0 && CssCostume.Count(s.CellCharKind(t.Cell)) > 1 ? color : null;
			}
			float x = p.CursorX, y = p.CursorY;
			if (CssGeometry.OnModeName(x, y))
				return !s.TeamsAllowed ? null : s.Teams ? select + ": TEAMS OFF" : select + ": TEAM BATTLE";
			if (s.Teams)
				for (int d = 0; d < CssSession.PortCount; d++)
					if (s.Ports[d].Kind != PortKind.Closed && CssGeometry.TeamButtonHit[d].Contains(x, y))
						return select + ": CHANGE TEAM";
			if (p.Index == 0 && s.SharedJoinable && s.MultiplayerAllowed && !kb)
				for (int d = 1; d < CssSession.PortCount; d++)
					if (s.Ports[d].Kind == PortKind.Closed && CssGeometry.KindTabHit[d].Contains(x, y))
						return "HOLD " + MenuButtonHints.Grab(map) + ": JOIN AS P" + (d + 1);
			if (p.HasFighter && !s.Teams && CssGeometry.PanelBox(p.Index).Contains(x, y) && CssCostume.Count(s.CellCharKind(p.Cell)) > 1)
				return color;
			if (p.CpuSlider >= 0)
				return p.CpuSliderMouse || kb ? "DRAG  " + back + ": LOWER" : "STICK: SLIDE  " + select + ": LET GO  " + back + ": LOWER";
			var (fx, fy) = p.Fingertip;
			for (int d = 0; d < CssSession.PortCount; d++)
				if (s.Ports[d].Kind == PortKind.Cpu && s.CpuHasBrain
				    && (CssGeometry.CpuLevelNotchAt(d, fx, fy) != 0 || CssGeometry.CpuLevelHandleHit(d, s.Ports[d].CpuLevel, fx, fy)))
					return select + ": NOTCH OR GRAB  " + back + ": LOWER";
			return null;
		}

		/// <summary>The map and the device and picture family one hand's prompts use (menu-ab: P1's mouse and P2's DualSense each get their own). Null: the screen's.</summary>
		public readonly struct PortPromptInfo
		{
			public readonly ButtonMap Map;
			public readonly PromptContext Context;

			public PortPromptInfo(ButtonMap map, PromptContext context)
			{
				Map = map;
				Context = context;
			}
		}

		/// <summary>Set by the mod (CssSystem): the prompts of the hand of a port. Null in tests and headless hosts: every hand speaks the screen's.</summary>
		public static Func<CssPort, PortPromptInfo> PortPrompt;

		private static void DrawTooltip(ICssCanvas c, CssSession s, CssView v, CssPort p, ButtonMap map)
		{
			PortPromptInfo? own = PortPrompt?.Invoke(p);
			PromptContext? ctx = own?.Context;
			string tip = Tooltip(s, p, own?.Map ?? map, ctx?.Device ?? PromptStyle.Device);
			if (tip == null)
				return;
			var (fx, fy) = p.Fingertip;
			var (x, y) = v.ToScreen(fx + 1.2f, fy - 0.6f);
			float size = Math.Max(10f, v.Scale * 1.05f);
			// menu-ab: a line with pictures is drawn bigger (PromptText.Boost): the box grows with it and the line sits in its middle
			float line = CssPrompt.LineSize(c, tip, size, ctx);
			float w = CssPrompt.Width(c, tip, size, ctx) + line * 0.8f, h = line * 1.3f;
			c.Rect(x, y, w, h, new CssColor(0, 0, 0, 170));
			CssPrompt.Text(c, tip, x + line * 0.4f, y + (h - size) * 0.5f, size, new CssColor(255, 240, 170), 0f, false, 0f, ctx);
		}

		private static void DrawReadyBanner(ICssCanvas c, CssSession s, CssView v, ButtonMap map)
		{
			// Slides in over 8 frames, then pulses (the screen restarts its banner animation every 100 frames).
			float t = Math.Min(1f, s.ReadyFrames / 8f);
			float pulse = 0.5f + 0.5f * MathF.Sin(s.ReadyFrames % 100 / 100f * MathF.Tau);
			var (x, y, w, h) = v.ToScreen(new CssBox(-60f, 60f, CssGeometry.ReadyBannerBox.Top - 1.6f, CssGeometry.ReadyBannerBox.Bottom + 1.6f), 0f);
			float slide = (1f - t) * v.Width;
			var pic = v.WidePicture;   // agent:ans-camera (row 24): the 16:9 picture keeps its proportions in a 4:3 view
			if (c.Image("ready", pic.X - slide, pic.Y, pic.W, pic.H, CssColor.White))
				return;
			c.Rect(x - slide, y, w, h, new CssColor(150, 14, 14, 235));
			c.Gradient(x - slide, y + h * 0.1f, w, h * 0.8f, new CssColor(236, 64, 30, 240), new CssColor(170, 20, 20, 240));
			var (cx, _) = v.ToScreen(0f, 0f);
			c.Text("READY TO FIGHT", cx - slide, y + h * 0.04f, h * 0.62f, new CssColor(255, 246, 190), 0.5f, true);
			CssPrompt.Text(c, MenuButtonHints.PressStart(map), cx + v.Scale * 21f - slide, y + h * 0.3f, h * 0.36f, new CssColor(255, 255, 255, (int)(150 + 105 * pulse)), 0.5f, true);
		}
	}
}
