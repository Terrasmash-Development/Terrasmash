// SPDX-License-Identifier: GPL-3.0-or-later
using System;
namespace MeleeTerraria.Common.UI.Hud
{
    /// <summary>Place the unchanged Melee bubble model along the actual host screen edge.</summary>
    public static class HostMagnifierMath
    {
        /// <summary>The placement rectangle is the whole (width x height) surface from (0, 0); the HUD units are the view's.</summary>
        public static MagnifierMath.Bubble Place(float x, float y, float width, float height,
                                                 float viewX, float viewY, float viewW, float viewH, float halfHeight)
            => PlaceInRect(x, y, 0f, 0f, width, height, viewX, viewY, viewW, viewH, halfHeight);

        /// <summary>
        /// agent:g6-camera-viewport (R02 / R24): the placement rectangle IS the view (the viewport contract's game area, 16:9 or
        /// 4:3), so the bubble rides the game area's edge, never a black bar: the same rule with the rectangle's own origin.
        /// </summary>
        public static MagnifierMath.Bubble PlaceInView(float x, float y, float viewX, float viewY, float viewW, float viewH, float halfHeight)
            => PlaceInRect(x, y, viewX, viewY, viewW, viewH, viewX, viewY, viewW, viewH, halfHeight);

        /// <summary>The ray from the rectangle's centre towards (x, y) (pixels, y down) leaves an inset rectangle: there goes the
        /// bubble, in the view's HUD units (y up), its arrow towards the fighter.</summary>
        public static MagnifierMath.Bubble PlaceInRect(float x, float y, float rectX, float rectY, float rectW, float rectH,
                                                       float viewX, float viewY, float viewW, float viewH, float halfHeight)
        {
            float cx = rectX + rectW * 0.5f, cy = rectY + rectH * 0.5f;
            float dx = x - cx, dy = cy - y;
            float ppu = viewH / (2f * halfHeight);
            // Keep Melee's vertical inset and the HUD's model size; widen the placement rectangle with the real rectangle.
            float inset = Math.Max(0f, halfHeight - MagnifierMath.EdgeY * MagnifierMath.HudPerPixelY) * ppu;
            float ex = Math.Max(1f, rectW * 0.5f - inset), ey = Math.Max(1f, rectH * 0.5f - inset);
            float tx = dx == 0f ? float.PositiveInfinity : ex / Math.Abs(dx);
            float ty = dy == 0f ? float.PositiveInfinity : ey / Math.Abs(dy);
            float scale = Math.Min(tx, ty);
            if (!float.IsFinite(scale)) scale = 0f;
            float px = cx + dx * scale, py = cy - dy * scale;
            return new MagnifierMath.Bubble {
                HudX = (px - viewX - viewW * 0.5f) / ppu,
                HudY = (viewY + viewH * 0.5f - py) / ppu,
                ArrowRadians = MathF.Atan2(dy, dx),
                Side = tx < ty ? (dx < 0 ? MagnifierMath.Edge.Left : MagnifierMath.Edge.Right)
                               : (dy > 0 ? MagnifierMath.Edge.Top : MagnifierMath.Edge.Bottom)
            };
        }
    }
}
