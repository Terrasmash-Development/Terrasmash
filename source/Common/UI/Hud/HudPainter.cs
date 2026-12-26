// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>What the HUD draws on. Coordinates in pixels of the surface the caller hands over (top-left origin).</summary>
	public interface IHudCanvas
	{
		/// <summary>Draws the part (u0, v0)-(u1, v1) of a converted picture into a rectangle, multiplied by the colour and
		/// the 8-bit alpha (GX's MODULATE with the material). False when the picture is not there (a stand-in is drawn).</summary>
		bool Picture(string key, float x, float y, float w, float h, float u0, float v0, float u1, float v1, HudColor tint, int alpha);

		void Rect(float x, float y, float w, float h, HudColor c, int alpha);

		/// <summary>Stand-in text (only when a picture is missing): top-left at (x, y), cap height about <paramref name="height"/>.</summary>
		void Text(string s, float x, float y, float height, HudColor c, int alpha);

		float TextWidth(string s, float height);
	}

	/// <summary>The 16:9 area the HUD camera fills, in the canvas' pixels.</summary>
	public readonly struct HudView
	{
		public readonly float X, Y, W, H;

		public HudView(float x, float y, float w, float h)
		{
			X = x; Y = y; W = w; H = h;
		}
	}

	/// <summary>One player's HUD panel: who it is and its two state machines.</summary>
	public sealed class HudPlayer
	{
		/// <summary>The Melee PORT (0..3): its position in the HUD and, outside teams, its colour. With CPU dummies it is not
		/// always the engine slot (HudPorts: a CPU on P1 takes the local human's slot number).</summary>
		public int Slot;
		/// <summary>gm_80160854's colour index (HudMath.PortColorIndex).</summary>
		public int ColorIndex;
		public int CharKind = 8;
		/// <summary>Player_80036394: the active fighter's kind (7 = Sheik), -1 unknown.</summary>
		public int ActiveFighterKind = -1;
		public int Costume;
		public bool Stamina;
		public readonly HudDamagePanel Panel = new();
		public readonly HudStockRow Stocks = new();
	}

	/// <summary>
	/// Draws Melee's HUD (ifall.c's camera and joints, ifstatus.c's number and emblem, ifstock.c's row, iftime.c's timer)
	/// from the state machines (HudPanel.cs) and the measured layout (HudLayout), through the HUD camera: perspective, eye
	/// at z = EyeDistance, the view's height covering 2 * HalfHeight units at z = 0, square pixels (the PC port's 16:9 keeps
	/// the vertical scale and widens the horizontal one, src/pc/widescreen.c), and the HUD mode 0 positions (not spread
	/// sideways). Draw order: the timer, then per player in slot order the emblem, the four number joints, the stock row
	/// (the order the game creates their GObjs in; all are XLU without z writes). Pure: no Terraria, no FNA.
	/// </summary>
	public static class HudPainter
	{
		/// <summary>Panel placement: Versus = Melee's VS (rules x0_3 = 4: four fixed places, each slot in its own);
		/// ByPlayerCount = ifAll_802F343C's tables for 1..6 players (the 1P modes), the players in slot order.</summary>
		public enum Placement
		{
			Versus,
			ByPlayerCount,
		}

		private readonly struct Proj
		{
			public readonly float Cx, Cy, Ppu, D;
			public readonly HudView V;

			public Proj(HudView v, HudLayout l, float lift = 0f)
			{
				V = v;
				Cx = v.X + v.W * 0.5f;
				Cy = v.Y + v.H * 0.5f - lift;
				Ppu = v.H / (2f * l.HalfHeight);
				D = l.EyeDistance;
			}

			public float K(float z) => D - z > 1e-3f ? D / (D - z) : 1f;
		}

		public static int VisibleCount { get; private set; }

		/// <summary>
		/// The scale of the batch an interface layer began, from what the layer did to the screen size: a UI layer runs with
		/// Main.screenWidth = backbuffer / UI scale and Main.UIScaleMatrix (scale <paramref name="uiMatrixScale"/>), a None
		/// layer with the backbuffer size and the identity. A ratio within 2 % of the UI scale is the UI scale, within 2 % of 1
		/// is 1 (the screen width is an integer, the ratio is not exact); anything else, the ratio itself.
		/// </summary>
		public static float LayerScale(int backBufferWidth, int screenWidth, float uiMatrixScale)
		{
			if (backBufferWidth <= 0 || screenWidth <= 0)
				return 1f;
			float ratio = (float)backBufferWidth / screenWidth;
			if (uiMatrixScale > 0f && Math.Abs(ratio - uiMatrixScale) <= 0.02f * uiMatrixScale)
				return uiMatrixScale;
			if (Math.Abs(ratio - 1f) <= 0.02f)
				return 1f;
			return ratio;
		}

		/// <summary>The world joint where slot <paramref name="slot"/>'s panel goes (count = players with a panel), or null.</summary>
		public static float[] PanelPosition(HudLayout l, Placement placement, int slot, int rank, int count)
		{
			int joint;
			bool narrow = false;
			if (placement == Placement.Versus)
				joint = HudMath.PanelJoint(4, slot, out narrow);
			else
			{
				joint = HudMath.PanelJoint(count, rank, out narrow);
				if (joint < 0)
					joint = HudMath.DefaultPanelJoint(rank);
			}
			if (joint < 0 || l.Positions == null || joint >= l.Positions.Length)
				return null;
			float[] p = l.Positions[joint];
			return new[] { narrow ? p[0] * 0.65f : p[0], p[1], p[2] };
		}

		/// <summary>
		/// How many pixels the panels go up so that none of them ends below row <paramref name="clearTopPx"/> (a boss life bar,
		/// BossBarClearance; 0 when there is none). Measured on the emblem, the lowest thing a panel draws, at its resting place:
		/// it does not move when digits shake or fly off.
		/// </summary>
		public static float PanelLift(HudLayout l, HudView v, IReadOnlyList<HudPlayer> players, Placement placement, float clearTopPx)
		{
			var pr = new Proj(v, l);
			float lift = 0f;
			int count = players?.Count ?? 0;
			for (int i = 0; i < count; i++)
			{
				float[] at = PanelPosition(l, placement, players[i].Slot, i, count);
				if (at == null || players[i].Panel.Freed || at[1] >= 0f)   // the upper half is nowhere near the bar
					continue;
				float bottom = pr.Cy - (at[1] + l.MarkT[1] + l.MarkQuad.Y0) * pr.K(at[2] + l.MarkT[2]) * pr.Ppu;
				lift = Math.Max(lift, bottom - clearTopPx);
			}
			return lift;
		}

		/// <summary>How far a panel reaches right of its joint (world units): its rightmost number digit, the percent sign.</summary>
		public const float PanelHalfRight = 7f;

		/// <summary>
		/// <see cref="PanelLift"/> for something in the bottom right corner (the invasion bar): the panels go up only when one of them
		/// reaches right of <paramref name="leftPx"/>, and then all together.
		/// </summary>
		public static float CornerLift(HudLayout l, HudView v, IReadOnlyList<HudPlayer> players, Placement placement, float leftPx, float clearTopPx)
		{
			var pr = new Proj(v, l);
			int count = players?.Count ?? 0;
			for (int i = 0; i < count; i++)
			{
				float[] at = PanelPosition(l, placement, players[i].Slot, i, count);
				if (at == null || players[i].Panel.Freed || at[1] >= 0f)
					continue;
				if (pr.Cx + (at[0] + PanelHalfRight) * pr.K(at[2]) * pr.Ppu > leftPx)
					return PanelLift(l, v, players, placement, clearTopPx);
			}
			return 0f;
		}

		/// <param name="panelLift">Pixels the player panels are drawn higher than Melee's place (<see cref="PanelLift"/>); the timer
		/// does not move.</param>
		public static void Draw(IHudCanvas c, HudLayout l, HudView v, IReadOnlyList<HudPlayer> players, HudClock clock, Placement placement,
		                        float panelLift = 0f)
		{
			var pr = new Proj(v, l);
			var panels = new Proj(v, l, panelLift);
			VisibleCount = 0;
			if (clock != null && clock.Enabled && l.Positions != null && l.Positions.Length > 13)
				DrawTimer(c, l, pr, clock);
			int count = players?.Count ?? 0;
			for (int i = 0; i < count; i++)
			{
				HudPlayer p = players[i];
				float[] at = PanelPosition(l, placement, p.Slot, i, count);
				if (at == null || p.Panel.Freed)
					continue;
				// The game scales the number's root x by 0.65 with 5 or 6 players (ifStatus_804D6D60 >= 5).
				float rootSx = count >= 5 && placement == Placement.ByPlayerCount ? 0.65f : 1f;
				DrawMark(c, l, panels, p, at);
				DrawNumber(c, l, panels, p, at, rootSx);
				DrawStocks(c, l, panels, p, at);
			}
		}

		// ------------------------------------------------------------------------------------------- one quad

		/// <summary>A quad of a joint at world (wx, wy, wz) scaled (sx, sy) about the joint, through the camera, clipped to the view.</summary>
		private static void Quad(IHudCanvas c, Proj pr, HudQuad q, float wx, float wy, float wz, float sx, float sy,
		                         string key, HudColor tint, int alpha, Action<float, float, float, float> standIn)
		{
			float k = pr.K(wz) * pr.Ppu;
			float x0 = pr.Cx + (wx + q.X0 * sx) * k, x1 = pr.Cx + (wx + q.X1 * sx) * k;
			float yT = pr.Cy - (wy + q.Y1 * sy) * k, yB = pr.Cy - (wy + q.Y0 * sy) * k;
			if (x1 < x0) (x0, x1) = (x1, x0);
			if (yB < yT) (yT, yB) = (yB, yT);
			float w = x1 - x0, h = yB - yT;
			if (w <= 0.01f || h <= 0.01f)
				return;
			// Clip to the view, the texture coordinates with it.
			float cx0 = Math.Max(x0, pr.V.X), cx1 = Math.Min(x1, pr.V.X + pr.V.W);
			float cy0 = Math.Max(yT, pr.V.Y), cy1 = Math.Min(yB, pr.V.Y + pr.V.H);
			if (cx1 <= cx0 || cy1 <= cy0)
				return;
			float u0 = q.U0 + (q.U1 - q.U0) * (cx0 - x0) / w, u1 = q.U0 + (q.U1 - q.U0) * (cx1 - x0) / w;
			float v0 = q.V0 + (q.V1 - q.V0) * (cy0 - yT) / h, v1 = q.V0 + (q.V1 - q.V0) * (cy1 - yT) / h;
			VisibleCount++;
			if (key != null && c.Picture(key, cx0, cy0, cx1 - cx0, cy1 - cy0, u0, v0, u1, v1, tint, alpha))
				return;
			standIn?.Invoke(x0, yT, w, h);
		}

		private static void TextIn(IHudCanvas c, string s, float x, float y, float w, float h, HudColor col, int alpha)
		{
			float th = h * 0.8f;
			float tw = c.TextWidth(s, th);
			c.Text(s, x + (w - tw) * 0.5f, y + (h - th) * 0.5f, th, col, alpha);
		}

		// ------------------------------------------------------------------------------------------- the emblem

		private static void DrawMark(IHudCanvas c, HudLayout l, Proj pr, HudPlayer p, float[] at)
		{
			if (p.Panel.HideAllDigits)
				return;
			// ifStatus_802F61FC: the root at the panel position, then + 0.25 in X; the emblem joint at its own T.
			int b = (int)(HudMath.MarkFrame(p.CharKind) - 0.5f);
			string key = l.MarkBasePicture != null && b >= 0 && b < l.MarkBasePicture.Length ? $"mark/{l.MarkBasePicture[b]}" : null;
			HudColor col = HudMath.PortColor(p.ColorIndex);
			Quad(c, pr, l.MarkQuad, at[0] + 0.25f + l.MarkT[0], at[1] + l.MarkT[1], at[2] + l.MarkT[2], 1f, 1f, key, col, l.MarkAlpha,
				(x, y, w, h) => c.Rect(x + w * 0.15f, y + h * 0.1f, w * 0.7f, h * 0.8f, col, l.MarkAlpha / 2));
		}

		// ------------------------------------------------------------------------------------------- the number

		private static void DrawNumber(IHudCanvas c, HudLayout l, Proj pr, HudPlayer p, float[] at, float rootSx)
		{
			HudDamagePanel n = p.Panel;
			if (n.HideAllDigits || n.DamagePercent < 0)
				return;
			for (int i = 0; i < HudDamagePanel.Parts; i++)
			{
				// JOBJ_HIDDEN stays as the last think left it (also while the digits fly away).
				if (i == HudDamagePanel.Hundreds && n.HundredsHidden || i == HudDamagePanel.Tens && n.TensHidden)
					continue;
				string key, text;
				if (i == HudDamagePanel.Percent)
				{
					int f = n.SignFrame;
					key = l.SignFramePicture != null && f < l.SignFramePicture.Length ? $"num/s{l.SignFramePicture[f]}" : null;
					text = f == 1 ? "HP" : "%";
				}
				else
				{
					int d = n.DigitFrame[i];
					key = l.DigitFramePicture != null && d >= 0 && d < l.DigitFramePicture.Length ? $"num/d{l.DigitFramePicture[d]}" : null;
					text = d.ToString();
				}
				float z = l.NumT[i] != null ? l.NumT[i][2] : 0f;
				HudColor col = n.Color;
				int alpha = l.NumAlpha[i];
				Quad(c, pr, l.NumQuad[i], at[0] + n.X[i] * rootSx, at[1] + n.Y[i], at[2] + z, n.SX[i] * rootSx, n.SY[i], key, col, alpha,
					(x, y, w, h) => TextIn(c, text, x, y, w, h, col, alpha));
			}
		}

		// ------------------------------------------------------------------------------------------- the stock row

		private static void DrawStocks(IHudCanvas c, HudLayout l, Proj pr, HudPlayer p, float[] at)
		{
			if (p.Panel.HideAllDigits || l.Stock == null)
				return;
			HudStockRow s = p.Stocks;
			int iconFrame = (int)HudMath.IconFrame(p.CharKind, p.ActiveFighterKind, p.Costume);
			string iconKey = l.IconFramePicture != null && iconFrame >= 0 && iconFrame < l.IconFramePicture.Length ? $"stock/icon/{l.IconFramePicture[iconFrame]}" : null;
			HudColor port = HudMath.PortColor(p.ColorIndex);
			for (int j = 1; j < HudStockRow.JointCount && j < l.Stock.Length; j++)
			{
				if (s.Hidden[j])
					continue;
				HudLayout.StockJoint sj = l.Stock[j];
				if (sj.Quads == null || sj.Quads.Length == 0)
					continue;
				bool icon = j >= 1 && j <= 7;
				if (!icon && j != HudStockRow.X3C && j != HudStockRow.X40 && j != HudStockRow.X44)
					continue;   // the coin parts (x24..x38) are never shown here
				float wx = sj.World[0], wy = sj.World[1], wz = sj.World[2], sx = 1f, sy = 1f;
				if (icon && sj.Anim != null)
				{
					float[] a = sj.Anim[Math.Clamp((int)s.JointFrame[j], 0, sj.Anim.Length - 1)];
					wx = a[0]; wy = a[1]; sx = a[2]; sy = a[3];
				}
				string key;
				Action<float, float, float, float> standIn;
				if (icon)
				{
					key = iconKey;
					standIn = (x, y, w, h) => c.Rect(x + w * 0.1f, y + h * 0.1f, w * 0.8f, h * 0.8f, port, 230);
				}
				else if (j == HudStockRow.X3C)
				{
					key = "stock/x";
					standIn = (x, y, w, h) => TextIn(c, "x", x, y, w, h, HudColor.White, 254);
				}
				else
				{
					int f = j == HudStockRow.X44 ? s.TensFrame : s.UnitsFrame;
					key = l.StockDigitFramePicture != null && f >= 0 && f < l.StockDigitFramePicture.Length ? $"stock/n{l.StockDigitFramePicture[f]}" : null;
					string t = f.ToString();
					standIn = (x, y, w, h) => TextIn(c, t, x, y, w, h, HudColor.White, 254);
				}
				Quad(c, pr, sj.Quads[0], at[0] + wx, at[1] + wy, at[2] + wz, sx, sy, key, HudColor.White, sj.Alpha.Length > 0 ? sj.Alpha[0] : 254, standIn);
			}
		}

		// ------------------------------------------------------------------------------------------- the timer

		private static readonly int[] TimerFrame = new int[10];
		private static readonly bool[] TimerHidden = new bool[10];

		private static void DrawTimer(IHudCanvas c, HudLayout l, Proj pr, HudClock clock)
		{
			float[] at = l.Positions[13];
			if (clock.CountdownActive)
			{
				DrawCountdown(c, l, pr, clock, at);
				return;
			}
			if (l.Timer == null)
				return;
			HudMath.TimerDigits((int)Math.Min(clock.Seconds, int.MaxValue), clock.Centiseconds, clock.ShowsHours, TimerFrame, TimerHidden);
			for (int i = 0; i < 10; i++)
			{
				if (TimerHidden[i])
					continue;
				HudLayout.TimerPart part = l.Timer[i];
				bool sep = i == HudMath.TimeHourSep || i == HudMath.TimeMinuteSep;
				int f = sep ? 0 : Math.Max(0, TimerFrame[i]);
				string key = part.Pictures.Length > 0 ? part.Pictures[Math.Min(f, part.Pictures.Length - 1)] : null;
				string text = sep ? ":" : f.ToString();
				Quad(c, pr, part.Quad, at[0] + part.T[0], at[1] + part.T[1], at[2] + part.T[2], 1f, 1f, key, HudColor.White, 255,
					(x, y, w, h) => TextIn(c, text, x, y, w, h, HudColor.White, 255));
			}
		}

		private static void DrawCountdown(IHudCanvas c, HudLayout l, Proj pr, HudClock clock, float[] at)
		{
			int idx = clock.CountdownIndex;
			if (l.CountAnims == null || l.CountBox == null || idx < 0 || idx >= l.CountAnims.Length)
			{
				if (idx >= 0 && idx < 5)
				{
					var q = new HudQuad(-2.5f, -3.5f, 2.5f, 3.5f);
					string t = (5 - idx).ToString();
					Quad(c, pr, q, at[0], at[1] - 2.65f, at[2], 1f, 1f, null, new HudColor(230, 40, 40), 255,
						(x, y, w, h) => TextIn(c, t, x, y, w, h, new HudColor(230, 40, 40), 255));
				}
				return;
			}
			HudLayout.CountAnim a = l.CountAnims[idx];
			float[][] row = a.Frames[Math.Clamp(clock.CountdownFrame, 0, a.Frames.Length - 1)];
			for (int k = 0; k < 5; k++)
			{
				float[] v = row[k];
				if (v[4] == 0f)
					continue;
				float[] box = l.CountBox[k];   // l, r, t, b in units, pivot at the joint origin
				var q = new HudQuad(box[0], box[3], box[1], box[2]);
				string t = (k + 1).ToString();
				Quad(c, pr, q, at[0] + v[0], at[1] + v[1], at[2], v[2], v[3], $"count/{k + 1}", HudColor.White, 255,
					(x, y, w, h) => TextIn(c, t, x, y, w, h, new HudColor(230, 40, 40), 255));
			}
		}
	}
}
