// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.Combat
{
    /// <summary>Host NPC facts only. Coordinates are Terraria pixels, Y down.</summary>
    public readonly struct AimCandidate
    {
        public readonly int Id, Priority, Obstacles;
        public readonly float X, Y;
        /// <summary>Eligibility independent of side: chaseable flag, alive, finite; range is applied by the targeting policy. No FOV/LOS filter.</summary>
        public readonly bool Valid;
        public readonly bool Alive;
        public readonly ulong Generation;
        /// <summary>Inside the marker ring's screen test (last drawn camera). U11: only these can be marked or aimed at.</summary>
        public readonly bool OnScreen;
        /// <summary>G18: hidden inside Kirby or Yoshi, or drawn as Yoshi's egg. Dropped if locked; skipped by acquisition, cycling and succession.</summary>
        public readonly bool Suppressed;
        public AimCandidate(int id, float x, float y, int priority, bool valid, ulong generation = 0, bool? alive = null, int obstacles = 0, bool onScreen = true, bool suppressed = false)
        { Id = id; X = x; Y = y; Priority = priority; Valid = valid; Generation = generation; Alive = alive ?? valid; Obstacles = Math.Max(0, obstacles); OnScreen = onScreen; Suppressed = suppressed; }
    }

    /// <summary>Per-port identity lock; marker eligibility gates acquisition/cycling/succession; a suppressed enemy is not a lock; emission has separate FOV/LOS gates.</summary>
    public sealed class AutoAimTargeting
    {
        public const float Range = 1600f;
        public bool Enabled { get; private set; }
        public int Target { get; private set; } = -1;
        public ulong TargetGeneration { get; private set; }
        /// <summary>Acquisition provenance only; never grants assisted emission permission.</summary>
        public bool TargetFrontal { get; private set; }
        /// <summary>R21 Auto Aim Assist Mode, this port's saved preference (set by the host). The marker stays armed: with no lock,
        /// or with a lock that left the screen, it takes the best on-screen enemy as soon as there is one; an on-screen lock is
        /// kept until it dies, leaves, becomes unchaseable or is suppressed (swallowed). Down still switches the marker off (no searching until the next Down) and on.</summary>
        public bool Assist { get; private set; }
        /// <summary>R21: the toggle binding's tap/hold classifier. Update's bit 1 is its tap; it is suspended with the other inputs.</summary>
        public readonly AutoAimHold Down = new();
        private int _held;
        private int _blocked;
        private bool _paused;

        public void Reset(bool preserveInput = false)
        {
            Enabled = false; Target = -1; TargetGeneration = 0; TargetFrontal = false; _paused = false;
            if (!preserveInput) { _held = 0; _blocked = 0; Down.Reset(); }
        }

        // Gated/neutralized samples cannot prove a physical release.
        public void SuspendInput() { _blocked = 7; Down.Suspend(); }

        /// <summary>R21: entering the mode arms the marker (Update searches); leaving it keeps a real lock as a normal one and
        /// switches an empty, searching marker off.</summary>
        public void SetAssist(bool on)
        {
            if (Assist == on) return;
            Assist = on; _paused = false;
            if (!on && Enabled && Target < 0) SetOff();
        }

        /// <summary>Side-independent viability: not suppressed, alive, chaseable-flagged, finite and inside the range circle.</summary>
        public static bool Eligible(in AimCandidate n, float x, float y)
        {
            float dx = n.X - x, dy = n.Y - y;
            return !n.Suppressed && n.Alive && n.Valid && n.Id >= 0 && float.IsFinite(dx) && float.IsFinite(dy)
                && dx * dx + dy * dy <= Range * Range;
        }

        /// <summary>U11 marker pool for acquisition, cycling and succession: eligible AND on screen.</summary>
        public static bool Markable(in AimCandidate n, float x, float y) => n.OnScreen && Eligible(n, x, y);

        /// <summary>
        /// G18. True when this enemy is not a lock-on target: hidden inside Kirby or Yoshi, or drawn as Yoshi's egg.
        /// The host maps <c>NpcGrabLease.Look</c>. A free enemy, a grabbed enemy, the visible inhale pull, a buried enemy
        /// and Kirby's spit star are drawn as themselves, so the host passes false and they stay lockable.
        /// </summary>
        public static bool ExcludedFromLockOn(bool hiddenInside, bool inEgg) => hiddenInside || inEgg;

        public static bool InView(in AimCandidate n, float x, float y, float facing)
        {
            // A forward half-plane (+/-90 degrees) includes Terraria's very vertical enemies.
            float dx = n.X - x;
            return Eligible(n, x, y) && float.IsFinite(facing) && dx * facing >= 0f;
        }

        /// <param name="markVisible">The lock's ring is on screen (alive, same generation, chaseable). With none, Down selects anew.</param>
        public void Update(AimCandidate[] npcs, int count, float x, float y, float facing, int buttons, bool acceptInput = true, float footY = float.NaN, bool markVisible = true)
        {
            int pressed = acceptInput ? buttons & ~_held & ~_blocked : 0;
            if (acceptInput) { _held = buttons; _blocked &= buttons; }
            else SuspendInput();
            count = Math.Clamp(count, 0, npcs?.Length ?? 0);
            // R21: in the mode the marker is armed (searching while it has no lock) unless Down switched it off.
            if (Assist && !_paused && !Enabled) Seek();
            // A fresh Down owns the whole frame: VISIBLE LOCK -> release, OFF or unseen lock -> acquire by policy.
            if ((pressed & 1) != 0)
            {
                if (Enabled && markVisible) { Release(); return; }
                int acquired = Select(npcs, count, x, y, float.IsFinite(footY) ? footY : y);
                // U11: nothing on screen to mark. A live unseen lock stays remembered (its ring returns with it); else OFF.
                // R21: in the mode it is armed instead: the next enemy that comes on screen is marked.
                if (acquired < 0) { if (Find(npcs, count) < 0) { if (Assist) { _paused = false; Seek(); } else SetOff(); } return; }
                // Re-selecting the same unseen lock releases it, so Down can always switch aim off.
                if (Enabled && npcs[acquired].Id == Target && npcs[acquired].Generation == TargetGeneration) { Release(); return; }
                Enabled = true; _paused = false;
                Lock(npcs[acquired], x, facing);
                return;
            }
            if (!Enabled) { Target = -1; TargetGeneration = 0; TargetFrontal = false; return; }
            int current = Find(npcs, count);
            // R21: in the mode a lock off screen or no longer chaseable is unavailable: the best on-screen enemy takes the marker without
            // a press (U11 remembers it until a press). With nobody on screen it stays remembered and comes back with its ring.
            if (Assist && current >= 0 && (!npcs[current].OnScreen || !npcs[current].Valid))
            {
                int fresh = Select(npcs, count, x, y, float.IsFinite(footY) ? footY : y);
                if (fresh >= 0) { current = fresh; Lock(npcs[current], x, facing); }
            }
            if (current < 0)
            {
                // Death, despawn or slot recycling succeeds immediately with the same policy (U11: on screen only).
                int successor = Select(npcs, count, x, y, float.IsFinite(footY) ? footY : y);
                // R21: in the mode the marker keeps searching instead of switching off (the U11 exception).
                if (successor < 0) { if (Assist) Seek(); else SetOff(); return; }
                current = successor;
                Lock(npcs[current], x, facing);
            }
            int direction = (pressed & 4) != 0 ? 1 : (pressed & 2) != 0 ? -1 : 0;
            if (direction != 0)
            {
                // Same on-screen marker pool as acquisition; preserve the spatial X/Y/Id cycle order.
                // From a remembered off-screen lock this marks a visible enemy; with none visible nothing changes.
                int next = -1, wrap = -1;
                for (int i = 0; i < count; i++)
                {
                    if (!Markable(npcs[i], x, y)) continue;
                    int relative = Compare(npcs[i], npcs[current]);
                    if (relative * direction > 0 && (next < 0 || Compare(npcs[i], npcs[next]) * direction < 0)) next = i;
                    if (wrap < 0 || Compare(npcs[i], npcs[wrap]) * direction < 0) wrap = i;
                }
                if (next >= 0 || wrap >= 0) { current = next >= 0 ? next : wrap; Lock(npcs[current], x, facing); }
            }
            // Retention: without an eligible successor, keep the live identity and retry in assist mode.
            // U11: off screen the lock is only remembered (no ring, no emission) until it returns or is replaced.
            // G18: suppressed is not live, so Find misses it and the lock drops the same way as a death.
            Target = npcs[current].Id;
            TargetGeneration = npcs[current].Generation;
        }

        /// <summary>Index of the live lock (same Id and Generation), or -1 when OFF, dead, despawned, recycled or suppressed.</summary>
        private int Find(AimCandidate[] npcs, int count)
        {
            if (Enabled)
                for (int i = 0; i < count; i++)
                    if (npcs[i].Id == Target && npcs[i].Generation == TargetGeneration && npcs[i].Alive && !npcs[i].Suppressed) return i;
            return -1;
        }

        private void SetOff()
        {
            Enabled = false; Target = -1; TargetGeneration = 0; TargetFrontal = false;
        }

        // Down switching the marker off: in the mode it then stays off, without searching, until the next Down, a mode toggle
        // or a lock reset (a new fighter, session or match re-arms it).
        private void Release() { SetOff(); _paused = Assist; }

        // R21: armed with no lock; Update takes the next on-screen enemy.
        private void Seek() { Enabled = true; Target = -1; TargetGeneration = 0; TargetFrontal = false; }

        private void Lock(in AimCandidate n, float x, float facing)
        {
            Target = n.Id;
            TargetGeneration = n.Generation;
            TargetFrontal = float.IsFinite(facing) && (n.X - x) * facing >= 0f;
        }

        /// <summary>Only acquisition/succession needs obstacle facts; live locks and manual cycling do not.</summary>
        public bool NeedsSelection(AimCandidate[] npcs, int count, int buttons, bool acceptInput, bool markVisible = true)
        {
            if (acceptInput && (buttons & ~_held & ~_blocked & 1) != 0) return !Enabled || !markVisible;
            // R21: an armed marker with no lock (or about to be armed), or with a lock off screen/unchaseable, selects in Update.
            if (!Enabled && !(Assist && !_paused)) return false;
            int found = Find(npcs, count);
            return found < 0 || Assist && (!npcs[found].OnScreen || !npcs[found].Valid);
        }

        /// <summary>Pool: Markable (on screen). Category first; above feet first within category, then obstacle count, foot distance and Id.
        /// With no above-feet candidate in that category, fallback ignores obstacles and ranks foot distance/Id.</summary>
        private static int Select(AimCandidate[] npcs, int count, float x, float y, float footY)
        {
            int best = -1;
            float distance = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var n = npcs[i];
                if (!Markable(n, x, y)) continue;
                float dx = n.X - x, dy = n.Y - footY, d = dx * dx + dy * dy;
                bool above = n.Y <= footY;
                if (best >= 0)
                {
                    var old = npcs[best];
                    if (n.Priority != old.Priority) { if (n.Priority < old.Priority) continue; }
                    else if (above != (old.Y <= footY)) { if (!above) continue; }
                    else if (above && n.Obstacles != old.Obstacles) { if (n.Obstacles > old.Obstacles) continue; }
                    else if (d > distance || d == distance && n.Id >= old.Id) continue;
                }
                best = i; distance = d;
            }
            return best;
        }

        private static int Compare(in AimCandidate a, in AimCandidate b)
        {
            int c = a.X.CompareTo(b.X);
            if (c == 0) c = a.Y.CompareTo(b.Y);
            return c == 0 ? a.Id.CompareTo(b.Id) : c;
        }
    }
}
