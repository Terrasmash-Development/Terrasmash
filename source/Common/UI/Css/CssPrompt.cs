// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// A hint line on a canvas, with the pictures of its controls (Kenney's Input Prompts Pixel, CC0) when the mod has loaded them and the family is
	/// not Off. Anything else, a canvas that cannot draw pictures included (the test hosts), gets exactly the one <see cref="ICssCanvas.Text"/> call it always got.
	/// Terraria-free. Main thread only (the screens draw there; the shared surface is not for threads).
	/// </summary>
	public static class CssPrompt
	{
		private sealed class Surface : IPromptSurface
		{
			public ICssCanvas Canvas;
			public IPromptIconCanvas Icons;

			public bool CanDrawIcons => Icons != null;

			public float TextWidth(string s, float size) => Canvas.TextWidth(s, size);

			public void Text(string s, float x, float y, float size, int r, int g, int b, int a, bool outline)
				=> Canvas.Text(s, x, y, size, new CssColor(r, g, b, a), 0f, outline);

			public bool Icon(PromptIcon icon, float x, float y, float height, int alpha) => Icons != null && Icons.DrawIcon(icon, x, y, height, alpha);
		}

		private static readonly Surface Shared = new();

		/// <summary>Like <see cref="ICssCanvas.Text"/>; a control a hint names is drawn as its picture when it has one.</summary>
		public static void Text(ICssCanvas c, string s, float x, float y, float sizePx, CssColor color, float align, bool outline, float maxWidth = 0f, PromptContext? ctx = null)
		{
			PromptStyle.Touch();
			if ((ctx?.Family ?? PromptStyle.Family) == PromptFamily.None || !(c is IPromptIconCanvas icons) || string.IsNullOrEmpty(s))
			{
				c.Text(s, x, y, sizePx, color, align, outline);
				return;
			}
			Shared.Canvas = c;
			Shared.Icons = icons;
			try
			{
				PromptText.Draw(Shared, s, x, y, sizePx, color.R, color.G, color.B, color.A, align, outline, maxWidth, ctx);
			}
			finally
			{
				Shared.Canvas = null;
				Shared.Icons = null;
			}
		}

		/// <summary>The size the line is drawn at: <paramref name="sizePx"/> times <see cref="PromptText.Boost"/> when it has pictures, else as asked.</summary>
		public static float LineSize(ICssCanvas c, string s, float sizePx, PromptContext? ctx = null)
		{
			PromptStyle.Touch();
			if ((ctx?.Family ?? PromptStyle.Family) == PromptFamily.None || !(c is IPromptIconCanvas icons) || string.IsNullOrEmpty(s))
				return sizePx;
			Shared.Canvas = c;
			Shared.Icons = icons;
			try
			{
				return PromptText.Measure(Shared, s, sizePx, 0f, ctx, out float lineSize, out _) ? lineSize : sizePx;
			}
			finally
			{
				Shared.Canvas = null;
				Shared.Icons = null;
			}
		}

		/// <summary>Like <see cref="ICssCanvas.TextWidth"/>, counting the pictures.</summary>
		public static float Width(ICssCanvas c, string s, float sizePx, PromptContext? ctx = null)
		{
			PromptStyle.Touch();
			if ((ctx?.Family ?? PromptStyle.Family) == PromptFamily.None || !(c is IPromptIconCanvas icons) || string.IsNullOrEmpty(s))
				return c.TextWidth(s, sizePx);
			Shared.Canvas = c;
			Shared.Icons = icons;
			try
			{
				return PromptText.Width(Shared, s, sizePx, ctx);
			}
			finally
			{
				Shared.Canvas = null;
				Shared.Icons = null;
			}
		}
	}
}
