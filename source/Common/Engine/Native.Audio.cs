// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>MTB v2.9 (mtb.h block "sounds (v2.9)"): the sound channel's status, 64 B. The caller sets Size.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbAudioStatus
	{
		public uint Magic, Size;
		public int State, Error;
		public uint StepSerial, SampleRate, Callbacks;
		public int ClockReady;
		public uint AramAlloc, AramWritten, VoicesUsed, VoicesRunning, Requests, Rejected, FilesRead, PcmPairs;
	}

	/// <summary>MTB v2.9 attempt 2 (mtb.h block "sounds, attempt 2 (v2.9)"): what MtbAudioStatus has no room for, 256 B.
	/// The caller sets Size. Why: the reason of Error in English ("" when none).</summary>
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
	public struct MtbAudioInfo
	{
		public uint Magic, Size, Version;
		public int State, Error;
		public uint Session, StepSerial, RingOldest, FilesChecked, Loads, LoadsRefused, LoadMsMax, LoadPollsMax, LoadReadsMax;
		public uint Reserved0, Reserved1;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 192)]
		public string Why;
	}

	/// <summary>MTB v2.9: one thing the last step asked of Melee's sound engine (debug), 48 B.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct MtbAudioEvent
	{
		public uint Serial;
		public int Kind, Id, Result, Callback, Track, Channel;
		public uint Vol, Vol2Pan;
		public float Pitch1, Pitch2;
		public uint Dropped;
	}

	/// <summary>
	/// MTB v2.9 (docs/SOUNDS.md, "Implementación"): Melee's own sound engine inside melee_core.dll, mixed headless in
	/// every mtb_step and read back as 32 kHz stereo float PCM.
	///   mtb_audio_init_headless(root): loads smash2.sem and the banks from root\audio\us\ (English; tools/sound_extract);
	///     the fighters' banks come with mtb_create_fighters, or right away if they already exist.
	///   mtb_audio_status / mtb_read_pcm / mtb_read_pcm_since / mtb_audio_events: pure reads.
	/// The exports are optional and found by name in the DLL MeleeCore already loaded (the same pattern as NativeNana):
	/// a DLL without them simply has no Melee sound and the mod goes on silent. MeleeCore is not edited. Terraria-free.
	/// Single-threaded by contract (the game thread), like every MTB call. Never throws.
	/// Attempt 2 (docs/SOUNDS.md "Intento 2"), optional too: mtb_audio_info (the reason of a failure, the session id)
	/// and mtb_read_pcm_range (a rollback-safe read that stops at the confirmed step; HasRange).
	/// </summary>
	public static class NativeAudio
	{
		public const int StateOff = 0, StateOn = 1, StateFailed = 2;
		public const int EventRequest = 1, EventVoice = 2;
		public const int SampleRate = 32000;
		public const int MaxPairsPerStep = 640, Ring = 16, MaxEvents = 64;
		public const int StatusSize = 64, EventSize = 48, InfoSize = 256;
		/// <summary>MtbAbiV2.reserved0 of the DLL that brought these exports (informative: the host finds them by name).</summary>
		public const uint MinorVersion = 9;
		public const int E_AUDIO = -13;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitFn(byte[] root);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StatusFn(ref MtbAudioStatus s);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PcmFn([In, Out] float[] buf, int capPairs);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PcmSinceFn(uint after, [In, Out] float[] buf, int capPairs, out uint newest);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int EventsFn([In, Out] MtbAudioEvent[] buf, int cap);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InfoFn(ref MtbAudioInfo s);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PcmRangeFn(uint after, uint upto, [In, Out] float[] buf, int capPairs, out uint newest);

		private static InitFn _init;
		private static StatusFn _status;
		private static PcmFn _pcm;
		private static PcmSinceFn _pcmSince;
		private static EventsFn _events;
		private static InfoFn _info;
		private static PcmRangeFn _pcmRange;
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PlaySoundFn(int id, int track);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int MenuTickFn();
		private static PlaySoundFn _playSound;
		private static MenuTickFn _menuTick;
		private static string _boundPath;
		private static bool _bound;

		/// <summary>Why the last binding failed, or null.</summary>
		public static string BindError { get; private set; }

		private static void Bind()
		{
			string path = MeleeCore.IsLoaded ? MeleeCore.LoadedPath : null;
			if (_bound && string.Equals(path, _boundPath, StringComparison.OrdinalIgnoreCase))
				return;
			Clear();
			_boundPath = path;
			_bound = path != null;
			if (path == null)
				return;
			try
			{
				if (Marshal.SizeOf<MtbAudioStatus>() != StatusSize || Marshal.SizeOf<MtbAudioEvent>() != EventSize)
				{
					BindError = $"layout: MtbAudioStatus {Marshal.SizeOf<MtbAudioStatus>()} B (want {StatusSize}), MtbAudioEvent {Marshal.SizeOf<MtbAudioEvent>()} B (want {EventSize})";
					return;
				}
				if (!NativeLibrary.TryLoad(path, out IntPtr h))
				{
					BindError = $"NativeLibrary.TryLoad('{path}') failed";
					return;
				}
				if (NativeLibrary.TryGetExport(h, "mtb_audio_init_headless", out IntPtr a)
				    && NativeLibrary.TryGetExport(h, "mtb_audio_status", out IntPtr b)
				    && NativeLibrary.TryGetExport(h, "mtb_read_pcm", out IntPtr c)
				    && NativeLibrary.TryGetExport(h, "mtb_read_pcm_since", out IntPtr d)
				    && NativeLibrary.TryGetExport(h, "mtb_audio_events", out IntPtr e))
				{
					_init = Marshal.GetDelegateForFunctionPointer<InitFn>(a);
					_status = Marshal.GetDelegateForFunctionPointer<StatusFn>(b);
					_pcm = Marshal.GetDelegateForFunctionPointer<PcmFn>(c);
					_pcmSince = Marshal.GetDelegateForFunctionPointer<PcmSinceFn>(d);
					_events = Marshal.GetDelegateForFunctionPointer<EventsFn>(e);
					if (NativeLibrary.TryGetExport(h, "mtb_audio_play_sound", out IntPtr ps)
					    && NativeLibrary.TryGetExport(h, "mtb_audio_menu_tick", out IntPtr mt))
					{
						_playSound = Marshal.GetDelegateForFunctionPointer<PlaySoundFn>(ps);
						_menuTick = Marshal.GetDelegateForFunctionPointer<MenuTickFn>(mt);
					}
					if (Marshal.SizeOf<MtbAudioInfo>() == InfoSize
					    && NativeLibrary.TryGetExport(h, "mtb_audio_info", out IntPtr f)
					    && NativeLibrary.TryGetExport(h, "mtb_read_pcm_range", out IntPtr g))
					{
						_info = Marshal.GetDelegateForFunctionPointer<InfoFn>(f);
						_pcmRange = Marshal.GetDelegateForFunctionPointer<PcmRangeFn>(g);
					}
				}
			}
			catch (Exception e)
			{
				Clear();
				BindError = $"binding the mtb_audio exports failed: {e.GetType().Name}: {e.Message}";
			}
		}

		private static void Clear()
		{
			_init = null;
			_status = null;
			_pcm = null;
			_pcmSince = null;
			_events = null;
			_info = null;
			_pcmRange = null;
			_playSound = null;
			_menuTick = null;
			BindError = null;
		}

		public static bool HasMenu { get { Bind(); return _playSound != null && _menuTick != null; } }
		public static int PlaySound(int id, int track)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			return _playSound?.Invoke(id, track) ?? MeleeCore.E_STATE;
		}
		public static int MenuTick()
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			return _menuTick?.Invoke() ?? MeleeCore.E_STATE;
		}

		/// <summary>True when the loaded melee_core.dll has the sound channel (all five exports).</summary>
		public static bool Available
		{
			get { Bind(); return _init != null; }
		}

		/// <summary>True when the DLL also has attempt 2's mtb_audio_info and mtb_read_pcm_range.</summary>
		public static bool HasRange
		{
			get { Bind(); return _pcmRange != null && _info != null; }
		}

		/// <summary>mtb_audio_info (attempt 2). E_STATE without the export.</summary>
		public static int Info(out MtbAudioInfo s)
		{
			s = new MtbAudioInfo { Size = InfoSize, Why = "" };
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			return _info != null ? _info(ref s) : MeleeCore.E_STATE;
		}

		/// <summary>mtb_read_pcm_range (attempt 2): every step s with after &lt; s &lt;= min(upto, step_serial) still in the
		/// ring, oldest first; never the steps up to <paramref name="after"/> again, even when a rollback restore rewound
		/// the serial below it. buf must hold at least MaxPairsPerStep pairs.</summary>
		public static int ReadPcmRange(uint after, uint upto, float[] buf, out uint newest)
		{
			newest = after;
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			if (_pcmRange == null) return MeleeCore.E_STATE;
			if (buf == null || buf.Length < MaxPairsPerStep * 2) return MeleeCore.E_ARG;
			return _pcmRange(after, upto, buf, buf.Length / 2, out newest);
		}

		/// <summary>How the last <see cref="Init"/> handed the audio root to the DLL: plain, 8.3 short name, ANSI bytes, or refused with the reason.</summary>
		public static NativePath.Prepared InitPath { get; private set; }

		/// <summary>The longest audio root, in bytes, that the DLL's init takes.</summary>
		public const int MaxRootBytes = 800;

		/// <summary>mtb_audio_init_headless. E_ARG for a path that is empty or too long, or that has no form the DLL can read: it takes ANSI,
		/// so an accented folder goes in as its 8.3 short name or its ANSI bytes (<see cref="NativePath"/>); <see cref="InitPath"/> says which.</summary>
		public static int Init(string audioRoot)
		{
			InitPath = default;   // first: a call that stops at E_STATE must not leave the previous attempt's refusal for the log to quote
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			if (_init == null) return MeleeCore.E_STATE;
			if (string.IsNullOrEmpty(audioRoot)) return MeleeCore.E_ARG;
			NativePath.Prepared path = NativePath.Prepare(audioRoot, MaxRootBytes);
			InitPath = path;
			if (path.Refused) return MeleeCore.E_ARG;
			return _init(path.Bytes);
		}

		public static int Status(out MtbAudioStatus s)
		{
			s = new MtbAudioStatus { Size = StatusSize };
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			return _status != null ? _status(ref s) : MeleeCore.E_STATE;
		}

		/// <summary>The last step's PCM (interleaved L R floats). Returns the pairs; buf null: only the count.</summary>
		public static int ReadPcm(float[] buf)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			if (_pcm == null) return MeleeCore.E_STATE;
			return _pcm(buf, buf == null ? 0 : buf.Length / 2);
		}

		/// <summary>Every step after <paramref name="after"/> still in the DLL's ring, oldest first. buf must hold
		/// at least MaxPairsPerStep pairs (Ring x MaxPairsPerStep to never truncate).</summary>
		public static int ReadPcmSince(uint after, float[] buf, out uint newest)
		{
			newest = after;
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			if (_pcmSince == null) return MeleeCore.E_STATE;
			if (buf == null || buf.Length < MaxPairsPerStep * 2) return MeleeCore.E_ARG;
			return _pcmSince(after, buf, buf.Length / 2, out newest);
		}

		public static int Events(MtbAudioEvent[] buf)
		{
			if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
			Bind();
			if (_events == null) return MeleeCore.E_STATE;
			return _events(buf, buf == null ? 0 : buf.Length);
		}

		public static string Describe(int rc) => rc == E_AUDIO
			? "MTB_E_AUDIO (-13, a sound load stalled or left a bank out: the sound channel is off until mtb_reset)"
			: rc == MeleeCore.E_FILES
				? "MTB_E_FILES (-5, a sound file under <root>\\audio\\us\\ is missing or damaged)"
				: MeleeCore.Describe(rc);

		/// <summary>The DLL's reason for the channel's last failure (attempt 2), or "".</summary>
		public static string Why()
		{
			return Info(out MtbAudioInfo i) >= 0 && !string.IsNullOrEmpty(i.Why) ? i.Why : "";
		}

		/// <summary>Forgets the binding (the mod unloads; the DLL itself stays loaded, as MeleeCore documents).</summary>
		public static void Forget()
		{
			Clear();
			_boundPath = null;
			_bound = false;
		}
	}
}
