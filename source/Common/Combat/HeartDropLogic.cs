// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Combat
{
    /// <summary>Vanilla chooses the closest live body before checking health, using Manhattan distance.</summary>
    public static class HeartDropLogic
    {
        public readonly record struct Candidate(int Key, float X, float Y, bool NeedsHp);
        public static int Closest(Candidate[] candidates, float x, float y)
            => candidates == null ? -1 : Closest(candidates.AsSpan(), x, y);
        public static int Closest(ReadOnlySpan<Candidate> candidates, float x, float y)
        {
            int best = -1;
            float distance = float.MaxValue;
            for (int i = 0; i < candidates.Length; i++)
            {
                float d = Math.Abs(candidates[i].X - x) + Math.Abs(candidates[i].Y - y);
                if (!float.IsFinite(d)) continue;
                if (d < distance || (d == distance && best >= 0 && candidates[i].Key < candidates[best].Key))
                { best = i; distance = d; }
            }
            return best;
        }
    }
}
