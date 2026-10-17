// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;
using MeleeTerraria.Common.UI.Css;
using Microsoft.Xna.Framework.Audio;
class SongVolumeTests
{
 static int Main(string[] args)
 {
  bool control = args.Length > 0;
  int failed = 0, checks = 0;
  void Check(float expected, string label) { checks++; float actual = DynamicSoundEffectInstance.Last.Volume; if (Math.Abs(actual-expected)>0.00001f) { failed++; Console.WriteLine($"FAIL {label}: {actual} != {expected}"); } }
  CssMusic Open() => (CssMusic)Activator.CreateInstance(typeof(CssMusic), BindingFlags.NonPublic|BindingFlags.Instance, null, new object[]{"synthetic", new HpsStream()}, null);
  MeleeTerraria.Common.Configs.GeneralVolumeConfig.SongGain = 1f;
  using var first = Open(); first.Play(.8f); Check(.8f,"initial");
  MeleeTerraria.Common.Configs.GeneralVolumeConfig.SongGain = control ? 1f : .25f;
  first.Update(.8f,true); Check(.2f,"live");
  using var next = Open(); next.Play(.8f); Check(.2f,"next song starts at new gain");
  next.FadeOut(4); next.Update(.8f,true); Check(.15f,"fade");
  MeleeTerraria.Common.Configs.GeneralVolumeConfig.SongGain = 0f;
  using var silent = Open(); silent.Play(); Check(0f,"next song muted at start");
  Console.WriteLine($"SONG VOLUME TESTS: {checks-failed}/{checks}"); return failed==0?0:1;
 }
}
namespace MeleeTerraria.Common.Configs { public static class GeneralVolumeConfig { public static float SongGain = 1f; } }
namespace MeleeTerraria.Common.UI.Css { public class HpsStream { public HpsStream() {} public HpsStream(byte[] bytes) {} public int SampleRate=>32000; public int Channels=>2; public bool Ended=>false; public int Read(short[] pcm,int offset,int frames,bool loop)=>0; } }
namespace Microsoft.Xna.Framework.Audio {
 public enum AudioChannels { Stereo, Mono } public enum SoundState { Playing, Paused, Stopped }
 public class DynamicSoundEffectInstance : IDisposable {
  public static DynamicSoundEffectInstance Last; public float Volume; public int PendingBufferCount=>3; public SoundState State;
  public DynamicSoundEffectInstance(int rate,AudioChannels channels) { Last=this; }
  public void Play()=>State=SoundState.Playing; public void Pause()=>State=SoundState.Paused; public void Resume()=>State=SoundState.Playing;
  public void Stop()=>State=SoundState.Stopped; public void Dispose(){} public void SubmitBuffer(byte[] b,int offset,int n){}
 }
}
