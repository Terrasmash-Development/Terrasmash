// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// Draws the Boss Rush screen over the mode menu's background and title (ModeMenuPainter draws those and the description):
	/// the bars in the menu's own bar pictures with their words in Melee's letters (the composed "bossrush/word/*" pictures,
	/// the text when one is missing) and the numbers as text in the same gray ink; the section header with its arrows; the grid
	/// of cells (dark panels, a gold edge on the highlighted one, the sprite in colour when chosen, dimmed when not, "N/A" when
	/// unavailable); the warning at the top right. Terraria-free: the sprites come through <see cref="IBossSpriteCanvas"/>.
	/// hotfix-bossrush (item 4): the Boss Rush Rules page and the songs page are bars of the same look in the same column (the rules'
	/// values as text after their word; the songs as text, a small chevron where more of the list is hidden); the grid, the header
	/// and the warning belong to the main page only.
	/// </summary>
	public static class BossRushMenuPainter
	{
		public static readonly CssColor CellOff = new(14, 16, 30, 225), CellOn = new(26, 30, 60, 235);
		public static readonly CssColor EdgeIdle = new(70, 76, 110), EdgeSelected = new(255, 214, 0), EdgeOnIdle = new(150, 130, 60);
		public static readonly CssColor SpriteOn = new(255, 255, 255), SpriteOff = new(70, 70, 80, 200), SpriteNa = new(50, 40, 40, 160);
		public static readonly CssColor NameOn = new(235, 238, 255), NameOff = new(120, 124, 140), Warning = new(255, 190, 90);

		public static void Draw(ICssCanvas c, IBossSpriteCanvas sprites, BossRushMenu m, MenuView v)
		{
			bool main = m.CurrentPage == BossRushMenu.Page.Main;
			for (int i = 0; i < m.VisibleRowCount; i++)
			{
				int b = m.FirstRow + i;
				bool on = main ? m.OnBars && m.Cursor == b : m.Cursor == b;
				var (x, y, w, h) = v.ToScreen(BossRushMenu.BarBox(i));
				if (!c.Image(on ? "menu/bar/on" : "menu/bar/off", x, y, w, h, CssColor.White))
				{
					float inset = h * 0.26f;
					c.Rect(x + inset, y + inset * 0.5f, w - inset * 1.6f, h - inset, on ? new CssColor(255, 240, 150) : new CssColor(200, 150, 40));
					c.Rect(x + inset + 2, y + inset * 0.5f + 2, w - inset * 1.6f - 4, h - inset - 4, on ? new CssColor(255, 214, 0, 240) : new CssColor(60, 60, 70, 235));
				}
				var (key, word, value) = m.RowParts(b);
				// the word in Melee's letters, in the bar's label box (the mode menu's own placement), the value as text after it
				ModeMenuSession.LabelInset(out float ix, out float iw, out float iy, out float ih);
				float lx = x + w * ix, lw = w * iw, ly = y + h * iy, lh = h * ih;
				float size = h * 0.42f;
				if (value != null) { lw *= 0.7f; }
				bool drawn = key != null && c.Image(key, lx, ly, lw, lh, ModeMenuPainter.LabelIdle);
				if (!drawn)
				{
					string label = value == null ? word : word + ":";
					if (c.TextWidth(label, size) > w * 0.6f) size *= w * 0.6f / c.TextWidth(label, size);
					c.Text(label, lx + lw * 0.5f, y + h * 0.5f - size * 0.55f, size, ModeMenuPainter.LabelIdle, 0.5f, true);
				}
				if (value != null)
				{
					float vs = size;
					if (c.TextWidth(value, vs) > w * 0.3f) vs *= w * 0.3f / c.TextWidth(value, vs);   // a song's title fits the bar
					c.Text(value, lx + lw + w * 0.02f, y + h * 0.5f - vs * 0.55f, vs, ModeMenuPainter.LabelIdle, 0f, true);
				}
				if (on && m.CurrentPage == BossRushMenu.Page.Rules && b != (int)BossRushMenu.Rule.Songs)
				{
					float a = h * 0.3f;
					c.Text("<", x - a * 1.2f, y + h * 0.5f - a * 0.6f, a * 1.2f, new CssColor(255, 230, 120), 1f, true);
					c.Text(">", x + w + a * 0.4f, y + h * 0.5f - a * 0.6f, a * 1.2f, new CssColor(255, 230, 120), 0f, true);
				}
			}
			if (!main)
			{
				// the songs page scrolls: a chevron where more of the list is hidden (Custom Rules' lists show the same)
				if (m.FirstRow > 0)
					ModeMenuPainter.Chevron(c, v, BossRushMenu.BarBox(0).Top + 0.9f, true);
				if (m.FirstRow + m.VisibleRowCount < m.RowCount)
					ModeMenuPainter.Chevron(c, v, BossRushMenu.BarBox(m.VisibleRowCount - 1).Bottom - 0.7f, false);
				return;
			}

			// the section header
			{
				var (x, y, w, h) = v.ToScreen(BossRushMenu.HeaderBox);
				bool lit = m.OnHeader;
				c.Rect(x, y, w, h, lit ? EdgeSelected : EdgeIdle);
				c.Rect(x + 1, y + 1, w - 2, h - 2, CellOn);
				float size = h * 0.6f;
				string title = m.Current.Title;
				if (!(m.Current.IsVanilla && c.Image("bossrush/word/terraria", x + w * 0.3f, y + h * 0.1f, w * 0.4f, h * 0.8f, NameOn)))
					c.Text(title, x + w * 0.5f, y + (h - size) * 0.5f, size, NameOn, 0.5f, true);
				if (m.HasModSections)
				{
					// br-music-font (boss tabs): the tab hint names the keys (LB / RB for a controller, Q / E otherwise) and the tabs they
					// go to ("LB < Terraria" ... "Thorium > RB"); the count sits at the header's top
					CssColor hint = lit ? EdgeSelected : NameOn;
					float hs = size * 0.6f, room = w * 0.27f;
					string left = $"{m.TabKey(-1)} < {m.TabTitle(-1)}", right = $"{m.TabTitle(1)} > {m.TabKey(1)}";
					float lw = CssPrompt.Width(c, left, hs), rw = CssPrompt.Width(c, right, hs);   // button-icons: LB / RB (Q / E) show their pictures
					float ls = lw > room ? hs * room / lw : hs, rs = rw > room ? hs * room / rw : hs;
					CssPrompt.Text(c, left, x + w * 0.015f, y + (h - ls) * 0.5f, ls, hint, 0f, true);
					CssPrompt.Text(c, right, x + w * 0.985f, y + (h - rs) * 0.5f, rs, hint, 1f, true);
					c.Text($"{m.SectionIndex + 1} / {m.Sections.Count}", x + w * 0.5f, y + h * 0.04f, size * 0.42f, NameOff, 0.5f, true);
				}
			}

			// the warning of the mod sections
			if (m.HasModSections && !string.IsNullOrEmpty(m.Warning))
			{
				var (wx, wy) = v.ToScreen(BossRushMenu.GridRight, BossRushMenu.WarningY);
				float size = v.Scale * 1.05f;
				if (c.TextWidth(m.Warning, size) > v.Scale * (BossRushMenu.GridRight - BossRushMenu.GridLeft))
					size *= v.Scale * (BossRushMenu.GridRight - BossRushMenu.GridLeft) / c.TextWidth(m.Warning, size);
				c.Text(m.Warning, wx, wy, size, Warning, 1f, true);
				// v2.3: the plain-text tip under it (only when Boss Checklist is not loaded: BossRushMenu.ShowTip)
				if (m.ShowTip)
				{
					var (tx, ty) = v.ToScreen(BossRushMenu.GridRight, BossRushMenu.WarningY - BossRushMenu.TipDrop);
					float tipSize = v.Scale * 0.85f;
					if (c.TextWidth(m.Tip, tipSize) > v.Scale * (BossRushMenu.GridRight - BossRushMenu.GridLeft))
						tipSize *= v.Scale * (BossRushMenu.GridRight - BossRushMenu.GridLeft) / c.TextWidth(m.Tip, tipSize);
					c.Text(m.Tip, tx, ty, tipSize, NameOff, 1f, true);
				}
			}

			// the cells of the section
			var sec = m.Current;
			var (firstCell, endCell) = m.VisibleCells;   // br-music-font: a long section shows the rows from RowTop on (the scroll bar says where)
			for (int i = firstCell; i < endCell; i++)
			{
				BossStage s = sec.Stages[i];
				bool on = sec.Selected[i], lit = !m.OnBars && !m.OnHeader && m.Cursor == i, na = !s.Available;
				var (x, y, w, h) = v.ToScreen(m.CellBox(i));
				float edge = Math.Max(1f, h * 0.035f);
				c.Rect(x, y, w, h, lit ? EdgeSelected : on ? EdgeOnIdle : EdgeIdle);
				c.Rect(x + edge, y + edge, w - 2 * edge, h - 2 * edge, on ? CellOn : CellOff);
				float nameH = h * 0.2f;
				float ix = x + edge * 2, iy = y + edge * 2, iw = w - edge * 4, ih = h - nameH - edge * 4;
				int n = Math.Max(1, s.Icons.Length);
				float each = iw / n;
				CssColor tint = na ? SpriteNa : on ? SpriteOn : SpriteOff;
				for (int k = 0; k < s.Icons.Length; k++)
					if (!(sprites?.Sprite(s.Icons[k], ix + k * each, iy, each, ih, tint) ?? false))
						c.Text("?", ix + k * each + each * 0.5f, iy + ih * 0.3f, ih * 0.4f, on ? NameOn : NameOff, 0.5f, true);
				float size = nameH * 0.62f;
				if (c.TextWidth(s.Name, size) > w * 0.94f)
					size *= w * 0.94f / c.TextWidth(s.Name, size);
				c.Text(s.Name, x + w * 0.5f, y + h - nameH + (nameH - size) * 0.5f - edge, size, on ? NameOn : NameOff, 0.5f, true);
				if (na)
					c.Text("N/A", x + w - edge * 3, y + edge * 2, h * 0.13f, new CssColor(200, 90, 70), 1f, true);
				else if (!on)
					c.Text("OFF", x + w - edge * 3, y + edge * 2, h * 0.13f, new CssColor(200, 90, 70), 1f, true);
			}

			// br-music-font: the scroll bar of a section with more rows than the grid shows (the wheel, a click and a drag on it, the cursor)
			if (m.NeedsScroll)
			{
				var (tx, ty, tw, th) = v.ToScreen(BossRushMenu.ScrollTrack);
				c.Rect(tx, ty, tw, th, CellOff);
				var (bx, by, bw, bh) = v.ToScreen(m.ScrollThumb);
				c.Rect(bx, by, bw, bh, m.Dragging ? EdgeSelected : EdgeOnIdle);
			}
		}
	}
}
