// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Multiplayer
{
	/// <summary>How the game window is shown, for the 16:9 decision.</summary>
	public enum DisplayKind
	{
		/// <summary>A normal window: its size is the backbuffer.</summary>
		Windowed,
		/// <summary>Fullscreen. FNA's fullscreen is SDL_WINDOW_FULLSCREEN_DESKTOP (4097, read in FNA's
		/// SDL2_FNAPlatform.ApplyWindowChanges): the monitor keeps its mode and the backbuffer is STRETCHED over it.</summary>
		Fullscreen,
		/// <summary>Terraria's borderless window or a maximized window: it covers the monitor.</summary>
		Borderless,
	}

	/// <summary>The display as it is when the world opens.</summary>
	public readonly struct DisplayState
	{
		public readonly int Width, Height;
		public readonly DisplayKind Kind;
		public readonly int DesktopWidth, DesktopHeight;

		public DisplayState(int width, int height, DisplayKind kind, int desktopWidth, int desktopHeight)
		{
			Width = width;
			Height = height;
			Kind = kind;
			DesktopWidth = desktopWidth;
			DesktopHeight = desktopHeight;
		}

		public override string ToString() => $"{Width}x{Height} {Kind} on a {DesktopWidth}x{DesktopHeight} monitor";
	}

	/// <summary>What to do with the resolution, and why (the why goes to client.log).</summary>
	public readonly struct WidescreenPlan
	{
		public readonly bool Change;
		public readonly int Width, Height;
		public readonly string Reason;

		public WidescreenPlan(bool change, int width, int height, string reason)
		{
			Change = change;
			Width = width;
			Height = height;
			Reason = reason;
		}

		public override string ToString() => Change ? $"switch to {Width}x{Height} ({Reason})" : $"keep ({Reason})";
	}

	/// <summary>A rectangle in backbuffer pixels.</summary>
	public readonly struct PixelRect
	{
		public readonly int X, Y, Width, Height;

		public PixelRect(int x, int y, int width, int height)
		{
			X = x;
			Y = y;
			Width = width;
			Height = height;
		}

		public override string ToString() => $"{Width}x{Height} at ({X},{Y})";
	}

	/// <summary>
	/// The arithmetic of docs/MULTIPLAYER_CAMERA_BLASTZONES.md section 4, Terraria-free (the synthetic tests compile it).
	///
	/// The port's native aspect is 73/60 (src/widescreen.c, ORIGINAL_ASPECT); 16:9 widens it by (16/9)/(73/60) = 320/219,
	/// and pc_widescreen_set_mode takes 0 (73/60), 1 (16:9) or 2 (the window's aspect, never below 73/60). A backbuffer
	/// counts as 16:9 when |w/h - 16/9| / (16/9) &lt;= 0.005, in floating point (1366x768 passes; 1920x1200 and 2560x1080
	/// do not).
	///
	/// The three decisions the design left open (docs/VERIFY_multiplayer_grok.md, attempt 2, N1 N2 N9), closed here:
	///  - N1, which mode wins: windowed, the 16:9 mode of the display list that fits the monitor and whose AREA is
	///    closest to the current window (ties: the smaller aspect error, then the wider). Fullscreen: the monitor's own
	///    size, only if the monitor itself is 16:9.
	///  - N2: <see cref="WidescreenModeFor"/> is 1 when the final backbuffer passes, 2 otherwise.
	///  - N9: the setup is published only once the backbuffer really has the new size (WidescreenSystem waits for it).
	/// Fullscreen care: FNA's fullscreen stretches the backbuffer over the monitor, so a 16:9 backbuffer on a 21:9 or
	/// 16:10 monitor would be distorted, not letterboxed. Fullscreen and borderless are therefore switched only to the
	/// monitor's own size, when that is 16:9; otherwise the resolution stays and <see cref="Viewport16x9"/> gives the
	/// centered 16:9 area to draw Melee in.
	/// </summary>
	public static class WidescreenMath
	{
		/// <summary>Auto Widescreen 16x9 acts only in single player (NetmodeID.SinglePlayer, 0): the mod's match does not play online, so joining a server leaves the resolution alone.</summary>
		public static bool AutoApplies(bool option, int netMode) => option && netMode == 0; // widescreen-online

		public const double NativeAspect = 73.0 / 60.0;
		public const double Aspect16x9 = 16.0 / 9.0;
		public const double WidenFactor16x9 = 320.0 / 219.0;
		public const double Tolerance = 0.005;

		/// <summary>The relative aspect error against 16:9 (double division: 1366/768 must not become 1).</summary>
		public static double AspectError(int w, int h)
			=> w > 0 && h > 0 ? Math.Abs((double)w / h - Aspect16x9) / Aspect16x9 : double.PositiveInfinity;

		public static bool Is16By9(int w, int h) => AspectError(w, h) <= Tolerance;

		/// <summary>The mtb_set_widescreen_mode argument for a view that fills this backbuffer: 1 if 16:9, else 2.</summary>
		public static int WidescreenModeFor(int w, int h) => Is16By9(w, h) ? 1 : 2;

		/// <summary>
		/// What the port's pc_widescreen_scale would return in each mode, for a w x h screen: 0 -> 1 (no widening),
		/// 1 -> 320/219, 2 -> max(1, (w/h) / (73/60)). Documentation and tests only; the DLL computes its own.
		/// </summary>
		public static double PortScale(int w, int h, int mode) => mode switch
		{
			1 => WidenFactor16x9,
			2 => w > 0 && h > 0 ? Math.Max(1.0, (double)w / h / NativeAspect) : 1.0,
			_ => 1.0,
		};

		/// <summary>The largest centered 16:9 rectangle in a w x h backbuffer; all of it when it is already 16:9.</summary>
		public static PixelRect Viewport16x9(int w, int h)
		{
			if (w <= 0 || h <= 0)
				return new PixelRect(0, 0, Math.Max(0, w), Math.Max(0, h));
			if (Is16By9(w, h))
				return new PixelRect(0, 0, w, h);
			if ((double)w / h > Aspect16x9)
			{
				int vw = (int)Math.Round(h * Aspect16x9);
				return new PixelRect((w - vw) / 2, 0, vw, h);
			}
			int vh = (int)Math.Round(w / Aspect16x9);
			return new PixelRect(0, (h - vh) / 2, w, vh);
		}

		/// <summary>The decision, from the display at world entry and the display list (Main.displayWidth/Height).</summary>
		public static WidescreenPlan Plan(in DisplayState s, IReadOnlyList<(int W, int H)> modes, bool enabled)
		{
			if (!enabled)
				return Keep("the option Auto Widescreen 16x9 is off");
			if (s.Width <= 0 || s.Height <= 0)
				return Keep("no backbuffer size yet");
			if (Is16By9(s.Width, s.Height))
				return Keep($"{s.Width}x{s.Height} is already 16:9 (error {AspectError(s.Width, s.Height):0.####})");

			if (s.Kind == DisplayKind.Borderless)
				return Keep("a borderless or maximized window covers the monitor; resizing it would undo that, so Melee is drawn in a centered 16:9 area");

			if (s.Kind == DisplayKind.Fullscreen)
			{
				if (Is16By9(s.DesktopWidth, s.DesktopHeight))
					return new WidescreenPlan(true, s.DesktopWidth, s.DesktopHeight, "fullscreen on a 16:9 monitor: the monitor's own size");
				return Keep($"fullscreen on a {s.DesktopWidth}x{s.DesktopHeight} monitor that is not 16:9: FNA stretches the backbuffer over the monitor, so a 16:9 one would be distorted; Melee is drawn in a centered 16:9 area instead");
			}

			(int W, int H) best = (0, 0);
			bool found = false;
			long area = (long)s.Width * s.Height;
			if (modes != null)
			{
				foreach (var m in modes)
				{
					if (!Is16By9(m.W, m.H))
						continue;
					// A window needs room for its title bar: strictly shorter than the monitor.
					if (s.DesktopWidth > 0 && (m.W > s.DesktopWidth || m.H >= s.DesktopHeight))
						continue;
					if (!found || Better(m, best, area))
					{
						best = m;
						found = true;
					}
				}
			}
			if (!found)
				return Keep("no 16:9 mode of the display list fits this monitor in a window");
			return new WidescreenPlan(true, best.W, best.H, "the windowed 16:9 mode closest in area to the current window");
		}

		private static bool Better((int W, int H) a, (int W, int H) b, long area)
		{
			long da = Math.Abs((long)a.W * a.H - area), db = Math.Abs((long)b.W * b.H - area);
			if (da != db)
				return da < db;
			double ea = AspectError(a.W, a.H), eb = AspectError(b.W, b.H);
			if (ea != eb)
				return ea < eb;
			return a.W > b.W;
		}

		private static WidescreenPlan Keep(string why) => new(false, 0, 0, why);
	}
}
