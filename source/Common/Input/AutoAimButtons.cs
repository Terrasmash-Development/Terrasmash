// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Input
{
    /// <summary>Three independent host actions, read before the native step. D-pad up still reaches Melee unchanged.</summary>
    public static class AutoAimButtons
    {
        public static int Read(in GamepadSample pad, GamepadButtons toggle, GamepadButtons left, GamepadButtons right)
            => !pad.Connected ? 0 : (toggle != GamepadButtons.None && pad.Held(toggle) ? 1 : 0)
                | (left != GamepadButtons.None && pad.Held(left) ? 2 : 0)
                | (right != GamepadButtons.None && pad.Held(right) ? 4 : 0);
    }
}
