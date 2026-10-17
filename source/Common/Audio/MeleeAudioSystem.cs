// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Results;

namespace MeleeTerraria.Common.Audio
{
	/// <summary>
	/// Plays Melee's own sound (docs/SOUNDS.md, "Implementación"; MTB v2.9, NativeAudio).
	///
	/// melee_core.dll runs Melee's sound engine inside every mtb_step and keeps the last 16 steps of its mix (32 kHz
	/// stereo float). Once per Terraria tick, after every update (so after the engine steps of that tick), this system
	/// copies the steps it has not played yet (mtb_read_pcm_since, by serial: 0 or 2 engine steps in a tick are neither
	/// lost nor repeated) into one FNA DynamicSoundEffectInstance at 32000 Hz, scaled by Terraria's sound volume and the
	/// option of MeleeAudioConfig. The pitch, the volume envelopes and the voices are already in the PCM.
	///
	/// Lifecycle: the sound channel is per engine session (mtb_reset turns it off). When the engine has a fighter and
	/// the channel is off, it is initialised once for that session (MtbFighterState.Generation) from
	/// MeleeAudioConfig.AudioRoot; the fighters' banks load right away. A DLL without the exports, a missing folder or a
	/// failed load leave the mod silent and say so once in the log; nothing else changes.
	///
	/// Attempt 2 (docs/SOUNDS.md "Intento 2"): with a DLL that has mtb_read_pcm_range, the steps to play are chosen by a
	/// PcmCursor: only confirmed steps (UnconfirmedSteps, set by a rollback netcode), each exactly once, even when a
	/// rollback restore rewinds the engine. A damaged sound file is refused by the DLL; the log line names the file and
	/// the fault (mtb_audio_info). With an attempt-1 DLL the old read by serial is kept.
	/// </summary>
	public class MeleeAudioSystem : ModSystem, ICssSoundSink
	{
		private readonly Queue<(int Id, int Track)> _menuSounds = new();
		private bool _menuUnavailableLogged;
		private EngineSession _menuSession;
		private bool _menuBootAttempted;
		private static bool MenuPaused => CssMatchStart.ScreenOpen || ResultsSystem.Frozen;

		public override void Load()
		{
			if (!Main.dedServ) CssMatchStart.Sound = this;
		}

		public void PlayMenuSound(int which) => PlaySound(CssMatchStart.MenuSoundId(which), 0);

		public void PlaySound(int id, int arg)
		{
			if (id < 0 || !ModContent.GetInstance<MeleeAudioConfig>().PlayMeleeSounds) return;
			if (MeleeCore.IsLoaded && !NativeAudio.HasMenu)
			{
				if (!_menuUnavailableLogged)
				{
					_menuUnavailableLogged = true;
					Mod.Logger.Info("[sound] Melee menu audio unavailable: this DLL needs mtb_audio_play_sound and mtb_audio_menu_tick (v2.27).");
				}
				return;
			}
			if (_menuSounds.Count < 62)
			{
				// CSS portraits request the narrator name on its real voice track.
				// mncharsel calls gm_80168C5C on the narrator track.
				int cell = arg - 0x8A;
				if (cell >= 0 && cell < CssGrid.Cells.Length && id == CssGrid.Cells[cell].NameSfx)
					_menuSounds.Enqueue((MatchEndTiming.NameVoice(MeleeRoster.ByName(CssGrid.Cells[cell].Roster).Css), 0));
				else _menuSounds.Enqueue((id, arg));
			}
		}

		public override void UpdateUI(GameTime gameTime)
		{
			if (!Main.dedServ && MenuPaused) SafePump(true);
		}

		public override void OnWorldUnload()
		{
			_menuSession = null;
			_menuBootAttempted = false;
			_menuSounds.Clear();
		}

		/// <summary>Buffers queued in FNA above which a step is dropped instead of queued (bounds the latency: one
		/// buffer is one engine step, 15-20 ms).</summary>
		public const int MaxPendingBuffers = 6;

		private DynamicSoundEffectInstance _out;
		private readonly float[] _pcm = new float[NativeAudio.Ring * NativeAudio.MaxPairsPerStep * 2];
		private byte[] _bytes = new byte[NativeAudio.Ring * NativeAudio.MaxPairsPerStep * 4];
		private uint _serial;
		private uint _initGeneration;
		private bool _initDone;
		private string _lastNote;
		private readonly PcmCursor _cursor = new PcmCursor();
		private readonly float[] _step = new float[NativeAudio.MaxPairsPerStep * 2];
		private readonly MtbAudioEvent[] _events = new MtbAudioEvent[NativeAudio.MaxEvents];
		private readonly MeleeLifeUpAudio.SoundEvent[] _eventView = new MeleeLifeUpAudio.SoundEvent[NativeAudio.MaxEvents];
		private static readonly PcmCursor.RangeReader RangeRead = NativeAudio.ReadPcmRange; // one delegate, not one per tick
		private static int _unconfirmed;

		/// <summary>Steps dropped because FNA's queue was full; steps the DLL's ring no longer had.</summary>
		public static long DroppedSteps, LostSteps;
		/// <summary>Confirmed steps whose event log was only heal sound 125, replaced with silence of the same length.</summary>
		public static long SilencedHealSteps;
		/// <summary>Steps that contained sound 125 plus another id. Their PCM is kept so other sounds are not muted.</summary>
		public static long MixedHealSteps;

		/// <summary>Engine steps at the end of the simulated timeline whose inputs are not all confirmed yet. A rollback
		/// netcode sets it every tick, before PostUpdateEverything (its newest simulated frame minus its newest confirmed
		/// frame); their audio is held back until they are confirmed, so a misprediction is never heard and a rollback
		/// never repeats a sound. 0 (the default, single player): every step is final and plays at once. Clamped to
		/// 0..Ring-1 (the DLL keeps Ring steps).</summary>
		public static int UnconfirmedSteps
		{
			get => _unconfirmed;
			set => _unconfirmed = value < 0 ? 0 : value > NativeAudio.Ring - 1 ? NativeAudio.Ring - 1 : value;
		}

		/// <summary>True while the engine's sound channel is on and this system is feeding FNA.</summary>
		public static bool Playing { get; private set; }

		public override void Unload()
		{
			if (ReferenceEquals(CssMatchStart.Sound, this)) CssMatchStart.Sound = null;
			_menuSounds.Clear();
			try
			{
				_out?.Stop();
				_out?.Dispose();
			}
			catch (Exception)
			{
				// the audio device may already be gone at unload
			}
			_out = null;
			Playing = false;
			NativeAudio.Forget();
		}

		public override void PostUpdateEverything()
		{
			if (Main.dedServ || MenuPaused)
				return;
			SafePump(false);
		}

		private void SafePump(bool menuTick)
		{
			try
			{
				Pump(menuTick);
			}
			catch (Exception e)
			{
				Note("Melee sound stopped: " + e.GetType().Name + ": " + e.Message);
				Playing = false;
			}
		}

		private void Note(string s)
		{
			if (s == _lastNote)
				return;
			_lastNote = s;
			Mod.Logger.Info("[sound] " + s);
		}

		private void Pump(bool menuTick)
		{
			var cfg = ModContent.GetInstance<MeleeAudioConfig>();
			EngineSession session = EngineDriver.Session;
			// The first CSS can open before the world has created a fighter. Boot audio only; EngineDriver's
			// normal Start resets this temporary session when it takes ownership of the native engine.
			if (session == null && menuTick && cfg?.PlayMeleeSounds == true && EngineConfig.Enabled)
			{
				if (!_menuBootAttempted)
				{
					_menuBootAttempted = true;
					var engine = ModContent.GetInstance<EngineConfig>();
					_menuSession = new EngineSession();
					string dll = global::MeleeTerraria.Common.Configs.TerrasmashLocations.EngineDll(engine?.EngineDllPath);
					string files = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(engine?.MeleeFilesDir);
					if (!System.IO.File.Exists(dll))
						global::MeleeTerraria.Common.Configs.FirstRunNotice.ShowDll(dll);
					if (!_menuSession.Start(dll, files))
						Note("Melee menu sound unavailable: " + _menuSession.FailReason);
				}
				session = _menuSession;
			}
			if (cfg == null || !cfg.PlayMeleeSounds || session == null || !session.Ready || (!session.HasFighter && !menuTick)
			    || !MeleeCore.IsLoaded)
			{
				Playing = false;
				return;
			}
			if (!NativeAudio.Available)
			{
				Note("melee_core.dll has no sound channel (mtb_audio_* exports): no Melee sound. " + (NativeAudio.BindError ?? ""));
				Playing = false;
				return;
			}
			if (NativeAudio.Status(out MtbAudioStatus st) < 0)
			{
				Playing = false;
				return;
			}
			if (st.State == NativeAudio.StateOff)
			{
				MtbFighterState fs = default;
				if (session.HasFighter && MeleeCore.ReadStateSlot(0, out fs) < 0)
					return;
				if (_initDone && fs.Generation == _initGeneration)
					return; // this session's init already failed; the next session (mtb_reset) tries again
				// Integration (wave 1, docs/VERIFY_sounds_impl.md R1/R2): the bank files are checked before the DLL reads them, on
				// a worker (headers only, cached): a .ssm that is not a bank froze the init 5-17 s, an empty or truncated
				// smash2.sem gave MTB_OK and silence. Until the check has finished the init waits (a few ticks, once).
				string audio = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Audio(cfg.AudioRoot);
				if (!MeleeAudioFiles.TryVerdict(audio, out string badFiles))
				{
					Playing = false;
					return;
				}
				_initDone = true;
				_initGeneration = fs.Generation;
				_serial = 0;
				_cursor.Reset();
				if (badFiles != null)
				{
					global::MeleeTerraria.Common.Configs.FirstRunNotice.ShowSetup(audio);
					Note("Melee sound off: " + badFiles + " (" + global::MeleeTerraria.Common.Configs.FirstRunNotice.SetupBat + ")");
					Playing = false;
					return;
				}
				int rc = NativeAudio.Init(audio);
				string why = rc == 0 ? "" : NativeAudio.Why();
				Note(rc == 0
					? $"Melee sound on: {audio}\\audio\\us (session {fs.Generation})"
					: $"Melee sound off: mtb_audio_init_headless('{audio}') = {NativeAudio.Describe(rc)}"
					  + (why.Length > 0 ? ": " + why : ""));
				if (rc != 0 || NativeAudio.Status(out st) < 0)
				{
					Playing = false;
					return;
				}
			}
			if (st.State != NativeAudio.StateOn)
			{
				string why = NativeAudio.Why();
				Note($"Melee sound off: the engine's sound channel failed ({NativeAudio.Describe(st.Error)})"
				     + (why.Length > 0 ? ": " + why : ""));
				Playing = false;
				return;
			}

			while (_menuSounds.Count > 0 && NativeAudio.HasMenu)
			{
				var sound = _menuSounds.Dequeue();
				int rc = NativeAudio.PlaySound(sound.Id, sound.Track);
				if (rc < 0)
				{
					if (!_menuUnavailableLogged) Note("Melee menu sound unavailable: " + NativeAudio.Describe(rc) + "; " + NativeAudio.Why());
					_menuUnavailableLogged = true;
					_menuSounds.Clear();
					break;
				}
			}
			if (menuTick && NativeAudio.HasMenu && NativeAudio.MenuTick() < 0) return;

			int pairs;
			if (NativeAudio.HasRange)
			{
				// One confirmed step at a time so an exclusive heal-125 step can be silenced without
				// shifting later audio or dropping a step that also contains another sound.
				if (NativeAudio.Info(out MtbAudioInfo info) < 0)
					return;
				pairs = ReadConfirmedSteps(info);
			}
			else
			{
				pairs = NativeAudio.ReadPcmSince(_serial, _pcm, out uint newest);
				if (pairs < 0)
					return;
				if (newest >= _serial && newest - _serial > NativeAudio.Ring)
					LostSteps += newest - _serial - NativeAudio.Ring;
				_serial = newest;
			}
			if (pairs <= 0)
				return;

			if (_out == null)
			{
				_out = new DynamicSoundEffectInstance(NativeAudio.SampleRate, AudioChannels.Stereo);
				_out.Play();
			}
			if (_out.PendingBufferCount > MaxPendingBuffers)
			{
				DroppedSteps++;
				return;
			}
			float gain = Main.soundVolume * cfg.Volume;
			if (ResultsSystem.MixingResultAudio)
				gain = ResultsAudioMix.Effects(gain);
			int n = pairs * 2;
			if (_bytes.Length < n * 2)
				_bytes = new byte[n * 2];
			for (int i = 0; i < n; i++)
			{
				float v = _pcm[i] * gain;
				int s = (int)(v * 32767f);
				if (s > 32767) s = 32767;
				else if (s < -32768) s = -32768;
				_bytes[2 * i] = (byte)s;
				_bytes[2 * i + 1] = (byte)(s >> 8);
			}
			_out.SubmitBuffer(_bytes, 0, n * 2);
			if (_out.State != SoundState.Playing)
				_out.Play();
			Playing = true;
		}

		/// <summary>
		/// Copies confirmed steps into <see cref="_pcm"/>. A step is silenced only when its own event log is
		/// exclusively sound 125. The sample count is kept, so later sounds stay on the same timeline.
		/// mtb_audio_events reports the newest step only; older steps in the same pump are not silenced.
		/// </summary>
		private int ReadConfirmedSteps(MtbAudioInfo info)
		{
			uint unconfirmed = (uint)UnconfirmedSteps;
			uint confirmed = info.StepSerial > unconfirmed ? info.StepSerial - unconfirmed : 0;
			int eventCount = NativeAudio.Events(_events);
			if (eventCount < 0) eventCount = 0;
			if (eventCount > _eventView.Length) eventCount = _eventView.Length;
			for (int i = 0; i < eventCount; i++)
				_eventView[i] = new MeleeLifeUpAudio.SoundEvent(_events[i].Kind, _events[i].Id, _events[i].Serial);
			int pairs = 0;
			for (int guard = 0; guard < NativeAudio.Ring && _cursor.Played < confirmed; guard++)
			{
				uint target = _cursor.Played + 1;
				long lostBefore = _cursor.LostSteps;
				int stepPairs = _cursor.Read(info.Session, target + unconfirmed, info.RingOldest, unconfirmed, _step, RangeRead);
				LostSteps += _cursor.LostSteps - lostBefore;
				if (stepPairs < 0) return stepPairs;
				if (stepPairs == 0 || _cursor.Played < target) break;
				// Native host-heart suppression happens before mixing; never erase a mixed PCM block.

				int n = stepPairs * 2;
				if ((pairs + stepPairs) * 2 > _pcm.Length) break;
				for (int i = 0; i < n; i++)
					_pcm[pairs * 2 + i] = _step[i];
				pairs += stepPairs;
			}
			return pairs;
		}

		private bool StepMentionsHeal(int eventCount)
		{
			for (int i = 0; i < eventCount; i++)
				if (_eventView[i].Id == MeleeLifeUpAudio.HealSoundId) return true;
			return false;
		}
	}
}
