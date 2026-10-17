// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Camera
{
    // Optional MTB v2.37 ABI 1. Layout is still header 40 / piece 24 / state 104. No Terraria types.
    // Cached queries never advance the native solver. Minor 37 is reported by the handshake, not by this layout.
    internal static class NativeBossCamera
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Header
        {
            public uint Size, Abi, Frame, OriginRevision, Flags, HostTick, Epoch, Reserved;
            public float MaxViewWidth, MaxViewHeight;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Piece { public uint Id, Generation; public float Left, Bottom, Right, Top; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct State
        {
            public uint Size, Abi, Frame, OriginRevision, HostTick, Epoch;
            public uint Validity, SubmittedFamilies, IncludedFamilies, ExcludedFamilies, OriginalSubjects, Diagnostic;
            public float Left, Bottom, Right, Top, ViewLeft, ViewBottom, ViewRight, ViewTop;
            public float StageLeft, StageBottom, StageRight, StageTop, ZoomRate, MaxDepth;
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AbiFn(out uint abi);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetFn(ref Header header, [In] Piece[] pieces, int count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ClearFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadFn(ref State state);
        private static SetFn _set;
        private static ClearFn _clear;
        private static ReadFn _read;
        private static string _path;
        private static T Bind<T>(IntPtr h, string name) where T : Delegate
            => NativeLibrary.TryGetExport(h, name, out IntPtr p) ? Marshal.GetDelegateForFunctionPointer<T>(p) : null;
        internal static bool Available
        {
            get
            {
                if (!MeleeCore.IsLoaded) { _path = null; _set = null; _clear = null; _read = null; return false; }
                if (!MeleeCore.EnterLive()) return false;
                if (_path != MeleeCore.LoadedPath)
                {
                    _path = MeleeCore.LoadedPath; _set = null; _clear = null; _read = null;
                    if (Marshal.SizeOf<Header>() != 40 || Marshal.SizeOf<Piece>() != 24 || Marshal.SizeOf<State>() != 104
                        || Marshal.OffsetOf<State>(nameof(State.Left)).ToInt32() != 48) return false;
                    if (NativeLibrary.TryLoad(_path, out IntPtr h))
                    {
                        try
                        {
                            AbiFn abi = Bind<AbiFn>(h, "mtb_camera_external_abi");
                            if (abi == null || abi(out uint version) < 0 || version != 1) return false;
                            _set = Bind<SetFn>(h, "mtb_set_camera_external_frame");
                            _clear = Bind<ClearFn>(h, "mtb_clear_camera_external");
                            _read = Bind<ReadFn>(h, "mtb_read_camera_reentry_reference");
                        }
                        finally { NativeLibrary.Free(h); }
                    }
                }
                return _set != null && _clear != null && _read != null;
            }
        }
        internal static int Set(ref Header h, Piece[] pieces, int count)
        {
            if (!MeleeCore.EnterLive() || !Available) return MeleeCore.E_UNSUPPORTED;
            h.Size = 40; h.Abi = 1;
            return _set(ref h, pieces, count);
        }
        internal static int Clear() => MeleeCore.EnterLive() && Available ? _clear() : MeleeCore.E_UNSUPPORTED;
        internal static int Read(out State state)
        {
            state = new State { Size = 104 };
            return MeleeCore.EnterLive() && Available ? _read(ref state) : MeleeCore.E_UNSUPPORTED;
        }
    }
}
