// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// Draws Melee's match start over the world, inside the 16:9 view: "READY" with its gauge emptying, then a big
	/// "GO!" (Melee's is a blackish yellow). The converted IfAll graphics are used when tools/css_convert has produced
	/// them ("count/ready", "count/go"); otherwise this mod's own stand-ins. Terraria-free.
	/// </summary>
	public static class CssCountdownPainter
	{
		public static void Draw(ICssCanvas c, CssCountdown cd, CssView v)
		{
			if (!cd.Running)
				return;
			// The converted frames: one picture per frame of the element's own animation, over the whole 16:9 view of
			// the HUD camera (tools/css_convert renders them from IfAll's ScInfCnt models 3 and 4).
			string key = cd.Phase == CountdownPhase.Ready ? "count/ready/" : "count/go/";
			int last = cd.Phase == CountdownPhase.Ready ? cd.ReadyFrames : cd.GoFrames;
			// agent:ans-camera (row 24): in a 4:3 view the 16:9 frame keeps its proportions, centred (its sides are transparent)
			var pic = v.WidePicture;
			if (c.Image(key + Math.Clamp(cd.PhaseFrame, 0, Math.Max(0, last)), pic.X, pic.Y, pic.W, pic.H, CssColor.White))
				return;
			float cx = v.CenterX, cy = v.Y + v.Height * 0.42f;
			if (cd.Phase == CountdownPhase.Ready)
			{
				float appear = Math.Min(1f, (cd.PhaseFrame + 1) / 6f);
				float size = v.Height * 0.12f * (0.85f + 0.15f * appear);
				c.Text("READY", cx, cy - size * 0.6f, size, new CssColor(255, 255, 255, (int)(255 * appear)), 0.5f, true);
				DrawGauge(c, cd, cx, cy + size * 0.62f, v.Height * 0.36f, v.Height * 0.022f);
			}
			else
			{
				// GO!: pops in large, settles, fades over its last frames.
				int f = cd.PhaseFrame, n = Math.Max(1, cd.GoFrames);
				float pop = f < 6 ? 1.6f - 0.6f * f / 6f : 1f;
				float alpha = f > n - 10 ? Math.Max(0f, (n - f) / 10f) : 1f;
				float size = v.Height * 0.2f * pop;
				c.Text("GO!", cx + size * 0.04f, cy - size * 0.56f, size, new CssColor(30, 26, 8, (int)(220 * alpha)), 0.5f, false);
				c.Text("GO!", cx, cy - size * 0.6f, size, new CssColor(238, 206, 40, (int)(255 * alpha)), 0.5f, true);
			}
		}

		private static void DrawGauge(ICssCanvas c, CssCountdown cd, float cx, float top, float w, float h)
		{
			float x = cx - w * 0.5f;
			c.Rect(x - 2, top - 2, w + 4, h + 4, new CssColor(0, 0, 0, 200));
			c.Rect(x, top, w * cd.Gauge, h, new CssColor(250, 214, 60));
		}
	}
}
