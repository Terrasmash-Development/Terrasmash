// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Microsoft.Xna.Framework.Audio;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// The select screen's song: the user's own .hps (menu01.hps: the screen asks for song 0x34, and the game's file
	/// table, lbaudio_ax.c hps_files[0x34], is "menu01.hps"; 0x36, "menu3.hps", is the one-in-four alternative a save
	/// with everything unlocked may roll), decoded by <see cref="HpsStream"/> and streamed through an FNA
	/// DynamicSoundEffectInstance at the file's own rate (32000 Hz stereo: FNA resamples). It loops where the file says.
	/// Pumped from the game thread every frame (the screen pauses the world, not the UI update). Volume = Terraria's
	/// music volume x the option's volume x the fade.
	/// </summary>
	public sealed class CssMusic : IDisposable
	{
		private const int FramesPerBuffer = 2048;
		private const int QueuedBuffers = 3;

		private readonly HpsStream _hps;
		private readonly DynamicSoundEffectInstance _inst;
		private readonly short[] _pcm;
		private readonly byte[] _bytes;
		private float _fade = 1f, _fadeStep;
		private bool _stopping, _disposed;

		public string Path { get; }
		public bool Finished => _disposed || (_stopping && _fade <= 0f);

		/// <summary>
		/// br-music-font: stop at the loop point instead of looping. The stream is read to the end of its last block (the point where
		/// Melee jumps back to the loop block): one full play-through. <see cref="PassEnded"/> then says when it was all heard.
		/// </summary>
		public bool EndAtLoop { get; set; }

		/// <summary>The stream ended (the loop point, or the end of a file without a loop) and every queued buffer has been played: the song is over.</summary>
		public bool PassEnded => !_disposed && !_stopping && _hps.Ended && _inst.PendingBufferCount == 0;

		/// <summary>Why the song stopped by itself (a damaged file found while playing), or null.</summary>
		public string Failure { get; private set; }
		public HpsStream Stream => _hps;

		private CssMusic(string path, HpsStream hps)
		{
			Path = path;
			_hps = hps;
			_inst = new DynamicSoundEffectInstance(hps.SampleRate, hps.Channels == 2 ? AudioChannels.Stereo : AudioChannels.Mono);
			_pcm = new short[FramesPerBuffer * hps.Channels];
			_bytes = new byte[_pcm.Length * 2];
		}

		/// <summary>Opens and parses the file; null (and why) when it is missing, unreadable, or audio is unavailable.</summary>
		public static CssMusic TryOpen(string path, out string why)
		{
			why = null;
			try
			{
				if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
				{
					why = $"no song at {path}";
					return null;
				}
				var hps = new HpsStream(File.ReadAllBytes(path));
				return new CssMusic(path, hps);
			}
			catch (Exception e)
			{
				why = $"{path}: {e.GetType().Name}: {e.Message}";
				return null;
			}
		}

		public void Play(float volume = 1f)
		{
			if (_disposed)
				return;
			try
			{
				_inst.Volume = Math.Clamp(volume * global::MeleeTerraria.Common.Configs.GeneralVolumeConfig.SongGain * _fade, 0f, 1f);
				Pump();
				_inst.Play();
			}
			catch (Exception e)
			{
				Fail(e);
			}
		}

		/// <summary>Any error while playing (a damaged block found late, the audio device gone): the screen goes silent.</summary>
		private void Fail(Exception e)
		{
			Failure ??= $"{e.GetType().Name}: {e.Message}";
			Dispose();
		}

		/// <summary>Fades out over <paramref name="frames"/> frames, then stops (call <see cref="Update"/> every frame).</summary>
		public void FadeOut(int frames)
		{
			_stopping = true;
			_fadeStep = 1f / Math.Max(1, frames);
		}

		/// <summary>Once a frame: keeps the queue fed, applies the volume and the fade, pauses with the game window.</summary>
		public void Update(float volume, bool windowActive)
		{
			if (_disposed)
				return;
			try
			{
				Step(volume, windowActive);
			}
			catch (Exception e)
			{
				Fail(e);
			}
		}

		private void Step(float volume, bool windowActive)
		{
			if (_stopping)
			{
				_fade -= _fadeStep;
				if (_fade <= 0f)
				{
					Dispose();
					return;
				}
			}
			_inst.Volume = Math.Clamp(volume * global::MeleeTerraria.Common.Configs.GeneralVolumeConfig.SongGain * _fade, 0f, 1f);
			if (!windowActive)
			{
				if (_inst.State == SoundState.Playing)
					_inst.Pause();
				return;
			}
			if (_inst.State == SoundState.Paused)
				_inst.Resume();
			Pump();
		}

		private void Pump()
		{
			while (_inst.PendingBufferCount < QueuedBuffers)
			{
				int frames = _hps.Read(_pcm, 0, FramesPerBuffer, loop: !EndAtLoop);
				if (frames <= 0)
					return;
				int n = frames * _hps.Channels;
				Buffer.BlockCopy(_pcm, 0, _bytes, 0, n * 2);
				_inst.SubmitBuffer(_bytes, 0, n * 2);
			}
		}

		public void Dispose()
		{
			if (_disposed)
				return;
			_disposed = true;
			try
			{
				_inst.Stop();
				_inst.Dispose();
			}
			catch (Exception)
			{
				// Audio device gone: nothing to stop.
			}
		}
	}
}
