// SPDX-License-Identifier: GPL-3.0-or-later
// Stand-ins for Terraria and the engine so the real MeleeAudioSystem.cs runs headless (menuaudio.csproj).
// The native side follows mtb_audio.c / mtb_guard.c: a reset turns the channel off, and one menu tick
// (mtb_audio_menu_tick) or one engine step advances every voice in the mixer, the fight's included.
using System;
using System.Collections.Generic;
using Terraria;

namespace Microsoft.Xna.Framework { public class GameTime { } }
namespace Microsoft.Xna.Framework.Audio
{
	public enum AudioChannels { Stereo } public enum SoundState { Playing, Stopped }
	public class DynamicSoundEffectInstance : IDisposable
	{
		public DynamicSoundEffectInstance(int r, AudioChannels c) { }
		public SoundState State = SoundState.Playing; public int PendingBufferCount => 0;
		public void Play() { } public void Stop() { } public void SubmitBuffer(byte[] b, int o, int n) { } public void Dispose() { }
	}
}
namespace Terraria { public static class Main { public static bool dedServ; public static float soundVolume = 1f; } }
namespace Terraria.ModLoader
{
	public class Log { public void Info(string s) { } }
	public class Mod { public Log Logger = new(); }
	public class ModSystem
	{
		public Mod Mod = new();
		public virtual void Load() { } public virtual void Unload() { }
		public virtual void UpdateUI(Microsoft.Xna.Framework.GameTime t) { }
		public virtual void OnWorldLoad() { } public virtual void OnWorldUnload() { }
		public virtual void PostUpdateEverything() { }
	}
	public static class ModContent
	{
		static readonly Dictionary<Type, object> All = new();
		public static T GetInstance<T>() where T : new() { if (!All.TryGetValue(typeof(T), out var o)) All[typeof(T)] = o = new T(); return (T)o; }
	}
}
namespace MeleeTerraria.Common.Configs
{
	public class EngineConfig { public static bool Enabled => true; public string EngineDllPath = "dll"; public string MeleeFilesDir = "files"; }
	/// <summary>The public build resolves empty folders and shows the setup notice; here the configured text is the path.</summary>
	public static class TerrasmashLocations
	{
		public static string EngineDll(string configured) => configured;
		public static string Files(string configured) => configured;
		public static string Audio(string configured) => configured;
	}
	public static class FirstRunNotice
	{
		public const string SetupBat = "Setup-Terrasmash.bat";
		public static bool ShowDll(string path) => true;
		public static bool ShowSetup(string path) => true;
	}
}
namespace MeleeTerraria.Common.Audio
{
	public class MeleeAudioConfig { public bool PlayMeleeSounds = true; public float Volume = 1f; public string AudioRoot = "root"; }
	public static class MeleeAudioFiles
	{
		public static int PendingChecks; public static string Bad;
		public static bool TryVerdict(string r, out string bad) { bad = Bad; if (PendingChecks > 0) { PendingChecks--; return false; } return true; }
	}
	public static class MeleeLifeUpAudio { public const int HealSoundId = 125; public readonly record struct SoundEvent(int Kind, int Id, uint Serial); }
}
namespace MeleeTerraria.Common.Fighters { public static class MeleeRoster { public static (int Css, int _) ByName(string s) => (0, 0); } }
namespace MeleeTerraria.Common.Terrasmash
{
	public static class PauseMenuSystem { public static bool Busy; }
	public static class StageSelectSystem { public static bool IsOpen; }
}
namespace MeleeTerraria.Common.UI.Css
{
	public interface ICssSoundSink { void PlaySound(int id, int arg); void PlayMenuSound(int which); }
	public static class CssMatchStart { public static ICssSoundSink Sound; public static bool ScreenOpen; public static int MenuSoundId(int w) => 0xAC + w; }
	public static class CssGrid { public static (int NameSfx, string Roster)[] Cells = new (int, string)[0]; }
}
namespace MeleeTerraria.Common.UI.Results
{
	public static class ResultsSystem { public static bool Frozen, MixingResultAudio; }
	public static class MatchEndTiming { public static int NameVoice(int k) => k; }
	public static class ResultsAudioMix { public static float Effects(float g) => g; }
}
namespace MeleeTerraria.Common.Engine
{
	public static class Native
	{
		public static bool ChannelOn, Dirty; public static uint Generation = 1; public static List<int> Heard = new();
		public static int Inits, Starts, InitResult; public static bool StartFails;
		/// <summary>Steps left of a fight voice that is sounding.</summary>
		public static int FightVoice;
		public static void Reset() { if (!Dirty) return; Dirty = false; ChannelOn = false; Generation++; FightVoice = 0; }
		public static void Step() { if (FightVoice > 0) FightVoice--; }
		public static void Clear()
		{
			ChannelOn = Dirty = StartFails = false; Inits = Starts = InitResult = FightVoice = 0; Heard.Clear(); MeleeCore.CallsOpen = true;
		}
	}
	public struct MtbFighterState { public uint Generation; }
	public static class MeleeCore
	{
		public const int E_STATE = -5; public static bool IsLoaded = true, CallsOpen = true; public static string DefaultDllPath = "d", DefaultFilesDir = "f";
		public static int ReadStateSlot(int s, out MtbFighterState fs) { fs = new MtbFighterState { Generation = Native.Generation }; return 0; }
	}
	public class EngineSession
	{
		public bool Ready, HasFighter; public string FailReason;
		public bool Start(string a, string b)
		{
			Native.Starts++; MeleeCore.CallsOpen = false; Native.Reset(); Native.Dirty = true;
			if (Native.StartFails) { FailReason = "fail"; return false; }
			MeleeCore.CallsOpen = true; return Ready = true;
		}
		public void Shutdown() { MeleeCore.CallsOpen = false; Native.Reset(); Ready = HasFighter = false; }
	}
	public static class EngineDriver { public static EngineSession Session; }
	public struct MtbAudioStatus { public int State, Error; }
	public struct MtbAudioInfo { public uint StepSerial, Session, RingOldest; }
	public struct MtbAudioEvent { public int Kind, Id; public uint Serial; }
	public static class NativePath { public enum Via { Plain, Short } }
	public static class NativeAudio
	{
		public const int Ring = 16, MaxPairsPerStep = 640, MaxEvents = 64, SampleRate = 32000, StateOff = 0, StateOn = 1;
		public static bool HasMenu => true; public static bool Available => true; public static bool HasRange => false; public static string BindError => null;
		public static (bool Refused, string Problem, NativePath.Via Via, string Text) InitPath => (false, "", NativePath.Via.Plain, "");
		public static int Status(out MtbAudioStatus st) { st = default; if (!MeleeCore.CallsOpen) return MeleeCore.E_STATE; st.State = Native.ChannelOn ? 1 : 0; return 0; }
		public static int Init(string r)
		{
			if (!MeleeCore.CallsOpen) return MeleeCore.E_STATE;
			Native.Inits++; if (Native.InitResult != 0) return Native.InitResult;
			Native.ChannelOn = true; Native.Dirty = true; return 0;
		}
		public static int PlaySound(int id, int t) { if (!MeleeCore.CallsOpen || !Native.ChannelOn) return MeleeCore.E_STATE; Native.Heard.Add(id); return 0; }
		public static int MenuTick() { Native.Step(); return 0; }
		public static string Why() => ""; public static string Describe(int c) => c.ToString();
		public static int Info(out MtbAudioInfo i) { i = default; return 0; }
		public static int ReadPcmSince(uint s, float[] p, out uint n) { n = s; return 0; }
		public static int ReadPcmRange(uint a, uint u, float[] p, out uint n) { n = a; return 0; }
		public static int Events(MtbAudioEvent[] e) => 0; public static void Forget() { }
	}
}
