// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Text;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Camera
{
	// Melee's match camera in melee_core.dll: mtb_set_stage_camera / mtb_read_camera / mtb_read_camera_offscreen (MTB v2.3,
	// v2.4 rules; ~/melee-pc/core/src/mtb.h "the match camera") and, optionally, mtb_set_camera_follow (v2.13, this piece:
	// ~/melee-pc/core-cam/src/mtb.h block "camera follow (v2.13)"). Additive: MTB_VERSION stays 2 and every export is found
	// BY NAME, so a DLL without one of them only turns its feature off (docs/RENDER_BUGS.md, "Implementacion").
	// Every field is 4 bytes, little-endian x64, no pointers: LayoutKind.Sequential gives the C offsets, and CheckLayout()
	// proves it against the tables below before the first call.
	//
	// THIS FILE MUST STAY TERRARIA-FREE: the synthetic hosts compile it as-is.

	/// <summary>P/Invoke of Melee's camera. Bound lazily from the module MeleeCore loaded; never throws; game thread only.</summary>
	public static class MeleeCameraNative
	{
		/// <summary>mtb.h MtbStageCamera (112 B): the camera block of a stage's grGroundParam, field by field.</summary>
		[StructLayout(LayoutKind.Sequential)]
		public struct MtbStageCamera
		{
			public uint Size;
			public int FixedCam, VerticalTilt, PanDegrees;
			public float X20, X24;
			public int MaxDepth, ZoomRate;
			public float TrackSmooth;
			public int X3C, PausecamZposMin, PausecamZposInit, PausecamZposMax;
			public float AngleUp, AngleDown, AngleLeft, AngleRight;
			public float FixedPosX, FixedPosY, FixedPosZ, FixedFov, FixedVertAngle, FixedHorzAngle, TrackRatio, FixedZoom;
			public int Reserved0, Reserved1, Reserved2;
		}

		/// <summary>mtb.h MtbCameraState (256 B): the camera after the last step, Melee units (Y up).</summary>
		[StructLayout(LayoutKind.Sequential)]
		public struct MtbCameraState
		{
			public uint Size, Frame, Flags;
			public int Active, Mode;
			public float InterestX, InterestY, InterestZ;
			public float PositionX, PositionY, PositionZ;
			public float Fov;
			public float TargetInterestX, TargetInterestY, TargetInterestZ;
			public float TargetPositionX, TargetPositionY, TargetPositionZ;
			public float TargetFov;
			public float TranslationX, TranslationY;
			public float QuakeOffsetX, QuakeOffsetY, QuakeScale;
			public int QuakeFramesLeft;
			public float ZoomDistance, DamageGate, NearZ, FarZ;
			public float CobjEyeX, CobjEyeY, CobjEyeZ;
			public float CobjInterestX, CobjInterestY, CobjInterestZ;
			public uint OnscreenMask;
			public float Subject0X, Subject0Y, Subject0Z, Subject1X, Subject1Y, Subject1Z;
			public float Subject2X, Subject2Y, Subject2Z, Subject3X, Subject3Y, Subject3Z;
			public int Screen0X, Screen0Y, Screen1X, Screen1Y, Screen2X, Screen2Y, Screen3X, Screen3Y;
			public int ScissorLeft, ScissorRight, ScissorTop, ScissorBottom;
			public float CobjFov, CobjAspect;
			public int Reserved2a, Reserved2b;
		}

		/// <summary>mtb.h MtbCameraFollow (v2.13, 16 B): the stage's camera centre travels with the fighters.</summary>
		[StructLayout(LayoutKind.Sequential)]
		public struct MtbCameraFollow
		{
			public uint Size;
			public int Mode, Slot;
			public uint Flags;
		}

		public const int StageCameraSize = 112, CameraStateSize = 256, CameraFollowSize = 16;
		public const uint CamTransform = 0x1, CamCobj = 0x2;
		/// <summary>MtbCameraFollow.Mode, .Slot (-1 = the mean of every main fighter) and .Flags.</summary>
		public const int FollowOff = 0, FollowOn = 1, FollowAllFighters = -1;
		public const uint FollowNoOffscreen = 0x1;
		/// <summary>MTB_E_CAMERA: the match camera is unusable after this step (non-finite view); the struct is still filled.</summary>
		public const int E_CAMERA = -17;
		/// <summary>MtbAbiV2.reserved0 of a DLL with mtb_set_camera_follow (informative: the export is found by name).</summary>
		public const uint FollowMinor = 13;

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetStageCameraFn(ref MtbStageCamera cam);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ClearStageCameraFn(IntPtr nul);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadCameraFn(ref MtbCameraState s);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadOffscreenFn();
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetFollowFn(ref MtbCameraFollow f);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetSubjectsFn(uint offMask);

		private static SetStageCameraFn _setStageCamera;
		private static ReadCameraFn _readCamera;
		private static ReadOffscreenFn _readOffscreen;
		private static SetFollowFn _setFollow;
		private static SetSubjectsFn _setSubjects;
		private static string _boundPath;

		/// <summary>True once mtb_set_stage_camera and mtb_read_camera are bound and the layouts check.</summary>
		public static bool Available { get; private set; }

		/// <summary>True when the DLL also exports mtb_set_camera_follow (v2.13): Melee's camera can follow the fighters anywhere.</summary>
		public static bool HasFollow => Available && _setFollow != null;

		/// <summary>True when the DLL also exports mtb_set_camera_subjects (MTB v2.50, agent:camera-dead-focus): the host can take a KO'd
		/// fighter out of the match camera. Without it a KO'd fighter stays a camera subject until it respawns (the engine's own rule).</summary>
		public static bool HasSubjects => Available && _setSubjects != null;

		/// <summary>Why the camera exports are off (null when on or never tried).</summary>
		public static string Why { get; private set; }

		/// <summary>Binds from the module MeleeCore loaded (once per path). False plus Why when something is missing.</summary>
		public static bool TryBind()
		{
			if (!MeleeCore.IsLoaded)
			{
				Available = false;
				_boundPath = null;
				Why = "melee_core.dll not loaded";
				return false;
			}
			if (_boundPath == MeleeCore.LoadedPath)
				return Available;
			_boundPath = MeleeCore.LoadedPath;
			Available = false;
			_setStageCamera = null; _readCamera = null; _readOffscreen = null; _setFollow = null; _setSubjects = null;
			string layout = CheckLayout();
			if (layout != null)
			{
				Why = "camera layout mismatch: " + layout;
				return false;
			}
			try
			{
				if (!NativeLibrary.TryLoad(_boundPath, out IntPtr h))
				{
					Why = "the loaded melee_core.dll could not be opened again";
					return false;
				}
				_setStageCamera = Get<SetStageCameraFn>(h, "mtb_set_stage_camera");
				_readCamera = Get<ReadCameraFn>(h, "mtb_read_camera");
				_readOffscreen = Get<ReadOffscreenFn>(h, "mtb_read_camera_offscreen");
				_setFollow = Get<SetFollowFn>(h, "mtb_set_camera_follow");
				_setSubjects = Get<SetSubjectsFn>(h, "mtb_set_camera_subjects");
			}
			catch (Exception e)
			{
				Why = "binding the camera exports failed: " + e.Message;
				return false;
			}
			if (_setStageCamera == null || _readCamera == null)
			{
				Why = "this melee_core.dll has no mtb_set_stage_camera / mtb_read_camera (MTB v2.3)";
				return false;
			}
			Available = true;
			Why = null;
			return true;
		}

		private static T Get<T>(IntPtr h, string name) where T : Delegate
			=> NativeLibrary.TryGetExport(h, name, out IntPtr fn) ? Marshal.GetDelegateForFunctionPointer<T>(fn) : null;

		/// <summary>mtb_set_stage_camera (after mtb_init, before mtb_create_fighters).</summary>
		public static int SetStageCamera(ref MtbStageCamera cam)
		{
			if (!MeleeCore.EnterLive() || !TryBind()) return MeleeCore.E_UNSUPPORTED;
			cam.Size = StageCameraSize;
			return _setStageCamera(ref cam);
		}

		/// <summary>mtb_read_camera with size = 256. E_CAMERA still fills the struct.</summary>
		public static int ReadCamera(out MtbCameraState s)
		{
			s = default;
			if (!MeleeCore.EnterLive() || !TryBind()) return MeleeCore.E_UNSUPPORTED;
			s.Size = CameraStateSize;
			return _readCamera(ref s);
		}

		/// <summary>mtb_read_camera_offscreen: bit slot = Melee's magnifier is_offscreen after the last step.</summary>
		public static int ReadOffscreen() => MeleeCore.EnterLive() && TryBind() && _readOffscreen != null ? _readOffscreen() : MeleeCore.E_UNSUPPORTED;

		/// <summary>mtb_set_camera_follow (v2.13, after mtb_create_fighters). E_UNSUPPORTED without the export.</summary>
		public static int SetCameraFollow(int mode, int slot, uint flags)
		{
			if (!MeleeCore.EnterLive() || !TryBind() || _setFollow == null) return MeleeCore.E_UNSUPPORTED;
			var f = new MtbCameraFollow { Size = CameraFollowSize, Mode = mode, Slot = slot, Flags = flags };
			return _setFollow(ref f);
		}

		/// <summary>mtb_set_camera_subjects (v2.50, between steps): bit s (0..3) = slot s's main fighter is NOT a subject of the match camera, bit
		/// 4 + s = its second fighter (Nana). The DLL keeps the mask until the next creation. E_UNSUPPORTED without the export.</summary>
		public static int SetCameraSubjects(uint offMask)
		{
			if (!MeleeCore.EnterLive() || !TryBind() || _setSubjects == null) return MeleeCore.E_UNSUPPORTED;
			return _setSubjects(offMask);
		}

		public static string Describe(int rc) => rc == E_CAMERA ? "MTB_E_CAMERA (-17)" : MeleeCore.Describe(rc);

		// ---------------------------------------------------------------- layout

		private static readonly (string Field, int Offset)[] StageOffsets =
		{
			("Size", 0), ("FixedCam", 4), ("VerticalTilt", 8), ("PanDegrees", 12), ("X20", 16), ("X24", 20), ("MaxDepth", 24),
			("ZoomRate", 28), ("TrackSmooth", 32), ("X3C", 36), ("PausecamZposMin", 40), ("PausecamZposInit", 44),
			("PausecamZposMax", 48), ("AngleUp", 52), ("AngleDown", 56), ("AngleLeft", 60), ("AngleRight", 64), ("FixedPosX", 68),
			("FixedPosY", 72), ("FixedPosZ", 76), ("FixedFov", 80), ("FixedVertAngle", 84), ("FixedHorzAngle", 88),
			("TrackRatio", 92), ("FixedZoom", 96), ("Reserved0", 100), ("Reserved1", 104), ("Reserved2", 108),
		};

		private static readonly (string Field, int Offset)[] StateOffsets =
		{
			("Size", 0), ("Frame", 4), ("Flags", 8), ("Active", 12), ("Mode", 16), ("InterestX", 20), ("InterestY", 24),
			("InterestZ", 28), ("PositionX", 32), ("PositionY", 36), ("PositionZ", 40), ("Fov", 44), ("TargetInterestX", 48),
			("TargetInterestY", 52), ("TargetInterestZ", 56), ("TargetPositionX", 60), ("TargetPositionY", 64),
			("TargetPositionZ", 68), ("TargetFov", 72), ("TranslationX", 76), ("TranslationY", 80), ("QuakeOffsetX", 84),
			("QuakeOffsetY", 88), ("QuakeScale", 92), ("QuakeFramesLeft", 96), ("ZoomDistance", 100), ("DamageGate", 104),
			("NearZ", 108), ("FarZ", 112), ("CobjEyeX", 116), ("CobjEyeY", 120), ("CobjEyeZ", 124), ("CobjInterestX", 128),
			("CobjInterestY", 132), ("CobjInterestZ", 136), ("OnscreenMask", 140), ("Subject0X", 144), ("Subject0Y", 148),
			("Subject0Z", 152), ("Subject1X", 156), ("Subject1Y", 160), ("Subject1Z", 164), ("Subject2X", 168),
			("Subject2Y", 172), ("Subject2Z", 176), ("Subject3X", 180), ("Subject3Y", 184), ("Subject3Z", 188),
			("Screen0X", 192), ("Screen0Y", 196), ("Screen1X", 200), ("Screen1Y", 204), ("Screen2X", 208), ("Screen2Y", 212),
			("Screen3X", 216), ("Screen3Y", 220), ("ScissorLeft", 224), ("ScissorRight", 228), ("ScissorTop", 232),
			("ScissorBottom", 236), ("CobjFov", 240), ("CobjAspect", 244), ("Reserved2a", 248), ("Reserved2b", 252),
		};

		private static readonly (string Field, int Offset)[] FollowOffsets =
		{
			("Size", 0), ("Mode", 4), ("Slot", 8), ("Flags", 12),
		};

		/// <summary>Null when the three C# structs match mtb.h, field by field; else what differs.</summary>
		public static string CheckLayout()
		{
			var sb = new StringBuilder();
			Check<MtbStageCamera>(StageCameraSize, StageOffsets, sb);
			Check<MtbCameraState>(CameraStateSize, StateOffsets, sb);
			Check<MtbCameraFollow>(CameraFollowSize, FollowOffsets, sb);
			return sb.Length == 0 ? null : sb.ToString();
		}

		private static void Check<T>(int size, (string Field, int Offset)[] table, StringBuilder sb) where T : struct
		{
			if (Marshal.SizeOf<T>() != size) sb.Append($"{typeof(T).Name}: SizeOf {Marshal.SizeOf<T>()} != {size}; ");
			if (typeof(T).GetFields().Length != table.Length) sb.Append($"{typeof(T).Name}: {typeof(T).GetFields().Length} fields != {table.Length}; ");
			foreach (var (f, off) in table)
			{
				int got;
				try { got = (int)Marshal.OffsetOf<T>(f); }
				catch { sb.Append($"{typeof(T).Name}.{f} missing; "); continue; }
				if (got != off) sb.Append($"{typeof(T).Name}.{f} at {got} != {off}; ");
			}
		}
	}
}
