// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
    /// <summary>Optional, additive healing capability. No Terraria imports; all reads are pure.</summary>
    public static class MeleeHealingNative
    {
        public const int StateSize = 72, RequestSize = 40;
        public const uint Version = 1;
        public const int Queued = 1, Full = 2, Duplicate = 3;

        [StructLayout(LayoutKind.Sequential)]
        public struct State
        {
            public uint Size, Version, Generation, Frame;
            public int Slot, Sub;
            public uint Life;
            public int Alive, UsesHp, HpLeft, HpMax, Pending;
            public int ColAnimId, ColAnimPriority, ColAnimTimer;
            public uint ColorFlags, Rgba, LightRgba;
            public readonly bool NeedsHp => Alive != 0 && UsesHp != 0 && HpMax > 0 && HpLeft > 0 && HpLeft < HpMax;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Request
        {
            public uint Size, Version, Generation, Frame;
            public int Slot;
            public uint Life, ItemIdLo, ItemIdHi;
            public int SourceType;
            public uint Reserved;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadFn(int slot, int sub, ref State state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int QueueFn(ref Request request);
        private static ReadFn _read;
        private static QueueFn _queue;
        public static bool Available
        {
            get
            {
                if (!MeleeCore.IsLoaded || Marshal.SizeOf<State>() != StateSize || Marshal.SizeOf<Request>() != RequestSize) return false;
                if (!MeleeCore.TryGetLoadedExport("mtb_read_heal_state", out var read) ||
                    !MeleeCore.TryGetLoadedExport("mtb_queue_heart", out var queue)) return false;
                _read=Marshal.GetDelegateForFunctionPointer<ReadFn>(read);
                _queue=Marshal.GetDelegateForFunctionPointer<QueueFn>(queue);
                return true;
            }
        }

        public static int Read(int slot, int sub, out State state)
        {
            state = new State { Size = StateSize };
            if (MeleeCore.Hidden(slot)) return MeleeCore.E_NO_FIGHTER;   // R16: the phantom victim is nobody to heal
            if (!MeleeCore.EnterLive() || !Available) return MeleeCore.E_UNSUPPORTED;
            int rc = _read(slot, sub, ref state);
            return rc >= 0 && (state.Size != StateSize || state.Version != Version) ? MeleeCore.E_UNSUPPORTED : rc;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AudioFn(uint enabled);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReceiptFn(in Request request);
        public static bool ExternalAudioAvailable => MeleeCore.TryGetLoadedExport("mtb_set_heal_audio", out _) && MeleeCore.TryGetLoadedExport("mtb_read_heart_receipt", out _);
        public static int SetExternalAudio(bool enabled) => MeleeCore.EnterLive() && MeleeCore.TryGetLoadedExport("mtb_set_heal_audio", out var p)
            ? Marshal.GetDelegateForFunctionPointer<AudioFn>(p)(enabled?1u:0u) : MeleeCore.E_UNSUPPORTED;
        public static int Receipt(in Request request) => MeleeCore.EnterLive() && MeleeCore.TryGetLoadedExport("mtb_read_heart_receipt", out var p)
            ? Marshal.GetDelegateForFunctionPointer<ReceiptFn>(p)(in request) : MeleeCore.E_UNSUPPORTED;

        public static int QueueHeart(in State context, ulong itemId, int sourceType)
        {
            if (!MeleeCore.EnterLive() || !Available) return MeleeCore.E_UNSUPPORTED;
            var request = new Request
            {
                Size = RequestSize, Version = Version, Generation = context.Generation, Frame = context.Frame,
                Slot = context.Slot, Life = context.Life,
                ItemIdLo = (uint)itemId, ItemIdHi = (uint)(itemId >> 32), SourceType = sourceType
            };
            return _queue(ref request);
        }
    }
}
