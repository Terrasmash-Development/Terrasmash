// SPDX-License-Identifier: GPL-3.0-or-later
using System;
namespace MeleeTerraria.Common.Camera
{
    /// <summary>Inverse of Terraria's final world matrix, then pixels to engine units (Y up).</summary>
    public static class HostViewMath
    {
        public static bool Rectangle(float x0, float y0, float x1, float y1, float screenX, float screenY,
                                     float originX, float originY, float pixelsPerUnit, ref NativeHostView.View v)
        {
            v.Left = (Math.Min(x0, x1) + screenX - originX) / pixelsPerUnit;
            v.Right = (Math.Max(x0, x1) + screenX - originX) / pixelsPerUnit;
            v.Bottom = (originY - (Math.Max(y0, y1) + screenY)) / pixelsPerUnit;
            v.Top = (originY - (Math.Min(y0, y1) + screenY)) / pixelsPerUnit;
            return float.IsFinite(v.Left) && float.IsFinite(v.Right) && float.IsFinite(v.Bottom) && float.IsFinite(v.Top)
                && v.Left < v.Right && v.Bottom < v.Top;
        }
    }
}
