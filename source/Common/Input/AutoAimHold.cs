// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Input
{
    /// <summary>
    /// R21: the aim toggle binding's tap/hold classifier, one per port, fed once per host update (AutoAimSystem.Prepare runs
    /// once per tick, before the engine step). A release before <see cref="HoldUpdates"/> held samples is ONE tap, given on the
    /// release; reaching <see cref="HoldUpdates"/> while held is ONE hold, given on that update, and its release is nothing.
    /// Holding longer never repeats. A sample the host did not accept (focus, chat, a disconnected or reassigned controller...)
    /// cancels the press in progress, and nothing counts until the button is seen released in an accepted sample: a gated
    /// neutral sample never fakes a release, a gated held one never fakes a press.
    /// </summary>
    public sealed class AutoAimHold
    {
        /// <summary>One second of held samples (Terraria's 60 updates per second).</summary>
        public const int HoldUpdates = 60;

        public enum Event : byte { None, Tap, Hold }

        private int _updates;   // held samples of the press in progress (0: none)
        private bool _fired;    // the press in progress already gave its hold
        private bool _blocked;  // a gated sample was seen: wait for an accepted release

        /// <summary>Held samples of the press in progress (0: none).</summary>
        public int HeldUpdates => _updates;

        public void Reset() { _updates = 0; _fired = false; _blocked = false; }

        public void Suspend() { _updates = 0; _fired = false; _blocked = true; }

        public Event Step(bool held, bool accepted)
        {
            if (!accepted) { Suspend(); return Event.None; }
            if (_blocked) { _blocked = held; return Event.None; }
            if (held)
            {
                if (_updates < HoldUpdates) _updates++;
                if (_updates < HoldUpdates || _fired) return Event.None;
                _fired = true;
                return Event.Hold;
            }
            bool tap = _updates > 0 && !_fired;
            _updates = 0; _fired = false;
            return tap ? Event.Tap : Event.None;
        }
    }
}
