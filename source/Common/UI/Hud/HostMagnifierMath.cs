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
            Inset(rectW, rectH, ppu, halfHeight, out float ex, out float ey);
            float tx = dx == 0f ? float.PositiveInfinity : ex / Math.Abs(dx);
            float ty = dy == 0f ? float.PositiveInfinity : ey / Math.Abs(dy);
            float scale = Math.Min(tx, ty);
            if (!float.IsFinite(scale)) scale = 0f;
            float px = cx + dx * scale, py = cy - dy * scale;
            return new MagnifierMath.Bubble {
                HudX = (px - viewX - viewW * 0.5f) / ppu,
                HudY = (viewY + viewH * 0.5f - py) / ppu,
                ArrowRadians = MathF.Atan2(dy, dx),
                TargetHudX = (x - viewX - viewW * 0.5f) / ppu,
                TargetHudY = (viewY + viewH * 0.5f - y) / ppu,
                Side = tx < ty ? (dx < 0 ? MagnifierMath.Edge.Left : MagnifierMath.Edge.Right)
                               : (dy > 0 ? MagnifierMath.Edge.Top : MagnifierMath.Edge.Bottom)
            };
        }

        /// <summary>Half sizes, pixels, of the rectangle the bubbles' centres ride: Melee's vertical inset and the HUD's model size,
        /// the placement rectangle widened with the real one.</summary>
        private static void Inset(float rectW, float rectH, float ppu, float halfHeight, out float ex, out float ey)
        {
            float inset = Math.Max(0f, halfHeight - MagnifierMath.EdgeY * MagnifierMath.HudPerPixelY) * ppu;
            ex = Math.Max(1f, rectW * 0.5f - inset);
            ey = Math.Max(1f, rectH * 0.5f - inset);
        }

        /// <summary>
        /// The bubbles are opaque: two fighters off the same part of the screen put one bubble over the other. Those closer than
        /// <paramref name="diameter"/> (HUD units) slide apart along the edge they ride, round a corner included, keeping the order of
        /// their fighters; a slid bubble's arrow is turned to its fighter again. A bubble that covers nothing is not touched. The
        /// rectangle and the view are the ones given to <see cref="PlaceInRect"/> for these bubbles.
        /// </summary>
        public static void Separate(Span<MagnifierMath.Bubble> bubbles, float diameter, float rectX, float rectY, float rectW, float rectH,
                                    float viewX, float viewY, float viewW, float viewH, float halfHeight)
        {
            int n = bubbles.Length;
            float ppu = viewH / (2f * halfHeight);
            if (n < 2 || !(diameter > 0f) || !(ppu > 0f)) return;
            Inset(rectW, rectH, ppu, halfHeight, out float ex, out float ey);
            float hx = ex / ppu, hy = ey / ppu;
            float midX = (rectX + rectW * 0.5f - viewX - viewW * 0.5f) / ppu;
            float midY = (viewY + viewH * 0.5f - (rectY + rectH * 0.5f)) / ppu;
            float w = 2f * hx, h = 2f * hy, round = 2f * (w + h);
            // one coordinate along the edge, anticlockwise from the bottom left corner: bottom, right, top, left
            Span<float> at = stackalloc float[n], start = stackalloc float[n];
            for (int i = 0; i < n; i++)
            {
                float x = Math.Clamp(bubbles[i].HudX - midX, -hx, hx), y = Math.Clamp(bubbles[i].HudY - midY, -hy, hy);
                at[i] = start[i] = bubbles[i].Side switch
                {
                    MagnifierMath.Edge.Bottom => x + hx,
                    MagnifierMath.Edge.Right => w + (y + hy),
                    MagnifierMath.Edge.Top => w + h + (hx - x),
                    _ => w + h + w + (hy - y),
                };
            }
            for (int pass = 0; pass < 64; pass++)
            {
                bool covered = false;
                for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    Point(at[i], hx, hy, out float ax, out float ay, out _);
                    Point(at[j], hx, hy, out float bx, out float by, out _);
                    float apart = MathF.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
                    if (apart >= diameter) continue;
                    // which way round is from the fighters' places, not from where the pushing has taken the bubbles so far
                    float order = start[j] - start[i];
                    if (order > round * 0.5f) order -= round;
                    else if (order < -round * 0.5f) order += round;
                    float push = (diameter - apart) * 0.5f + diameter * 0.001f;
                    if (order < 0f) push = -push;
                    at[i] -= push;
                    at[j] += push;
                    covered = true;
                }
                if (!covered) break;
            }
            for (int i = 0; i < n; i++)
            {
                if (at[i] == start[i]) continue;
                Point(at[i], hx, hy, out float x, out float y, out MagnifierMath.Edge side);
                ref MagnifierMath.Bubble b = ref bubbles[i];
                b.HudX = midX + x;
                b.HudY = midY + y;
                b.Side = side;
                b.ArrowRadians = MathF.Atan2(b.TargetHudY - b.HudY, b.TargetHudX - b.HudX);
            }
        }

        /// <summary>The point of the edge at that coordinate, from the rectangle's centre.</summary>
        private static void Point(float at, float hx, float hy, out float x, out float y, out MagnifierMath.Edge side)
        {
            float w = 2f * hx, h = 2f * hy, round = 2f * (w + h);
            at %= round;
            if (at < 0f) at += round;
            if (at <= w) { x = at - hx; y = -hy; side = MagnifierMath.Edge.Bottom; }
            else if (at <= w + h) { x = hx; y = at - w - hy; side = MagnifierMath.Edge.Right; }
            else if (at <= w + h + w) { x = hx - (at - w - h); y = hy; side = MagnifierMath.Edge.Top; }
            else { x = -hx; y = hy - (at - w - h - w); side = MagnifierMath.Edge.Left; }
        }
    }
}
