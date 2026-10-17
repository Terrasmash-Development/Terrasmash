// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct NpcTargetWofCommand
    {
        public uint Size;
        public int Slot;
        public uint Frame, Flags;
        public float Dx, Dy;
        public uint DeathReason, Reserved;
    }
    public static class NpcTargetWofNative
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int QueueFn(in NpcTargetWofCommand command);
        private static IntPtr _address;
        private static QueueFn _queue;
        public static bool Available
        {
            get
            {
                if (!MeleeCore.TryGetLoadedExport("mtb_queue_wof", out var address))
                { _address = IntPtr.Zero; _queue = null; return false; }
                if (address != _address)
                {
                    if (Marshal.SizeOf<NpcTargetWofCommand>() != 32 ||
                        Marshal.OffsetOf<NpcTargetWofCommand>(nameof(NpcTargetWofCommand.Dx)).ToInt32() != 16 ||
                        Marshal.OffsetOf<NpcTargetWofCommand>(nameof(NpcTargetWofCommand.DeathReason)).ToInt32() != 24) return false;
                    _queue = Marshal.GetDelegateForFunctionPointer<QueueFn>(address); _address = address;
                }
                return _queue != null;
            }
        }
        public static int Queue(in NpcTargetWofCommand command) => MeleeCore.EnterLive() && Available ? _queue(in command) : MeleeCore.E_STATE;
    }
}
