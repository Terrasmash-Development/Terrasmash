// SPDX-License-Identifier: GPL-3.0-or-later
using System;

// Test stand-ins for the two Terraria-free types of the mod's CssPainter.cs (which also holds the select screen's painter and
// cannot be linked alone): the same shape as the originals, so the menu files compile unchanged.
namespace MeleeTerraria.Common.UI.Css
{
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
		public static readonly CssColor White = new(255, 255, 255), Black = new(0, 0, 0);
	}

	public interface ICssCanvas
	{
		void Rect(float x, float y, float w, float h, CssColor c);
		void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom);
		void Circle(float cx, float cy, float r, CssColor c);
		void Ring(float cx, float cy, float r, float thickness, CssColor c);
		void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c);
		void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline);
		float TextWidth(string s, float sizePx);
		bool Image(string key, float x, float y, float w, float h, CssColor tint);
		void Clip(float x, float y, float w, float h);
		void Unclip();
	}
}
