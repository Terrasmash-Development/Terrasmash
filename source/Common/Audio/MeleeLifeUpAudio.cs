// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Engine;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Audio
{
	/// <summary>
	/// One heal burst per accepted Melee heal receipt. The burst is 15 onsets of SFX 125 from the user's
	/// main.ssm, one per engine frame, through the engine's own play (volume 0x7F, pan 0x40, the player's
	/// heal voice group). The engine already skips its proportional heal tick while external heal audio is on.
	/// The mix is scaled by the same Smash SFX gain as every other Melee sound. A missing bank is silent.
	/// </summary>
	public static class MeleeLifeUpAudio
	{
		public const int HealSoundId = HealTickBurst.SoundId;
		public const int RequestKind = 1;
		public const int VoiceKind = 2;
		public const int PhraseSlots = 4;

		public readonly record struct SoundEvent(int Kind, int Id, uint Serial);
		public readonly record struct HealReceipt(int Slot, uint Generation, uint Life, ulong Receipt);

		private static readonly HealReceipt[] Last = new HealReceipt[PhraseSlots];
        private static readonly HashSet<HealReceipt> Played=new();
        private static readonly List<MeleeHealingNative.Request> Pending=new();
        private static uint _generation;
        public static void OnQueued(int slot,uint generation,uint life,ulong receipt,int sourceType)
        {
            if(!MeleeHealingNative.ExternalAudioAvailable) return;
            if(_generation!=generation) { ResetCues(); _generation=generation; }
            if(Pending.Count>=64)return;
            Pending.Add(new MeleeHealingNative.Request { Size=40,Version=1,Slot=slot,Generation=generation,Life=life,
                ItemIdLo=(uint)receipt,ItemIdHi=(uint)(receipt>>32),SourceType=sourceType });
        }
        public static void AfterStep()
        {
            for(int i=Pending.Count-1;i>=0;i--) {
                var q=Pending[i];int rc=MeleeHealingNative.Receipt(in q);
                if(rc==MeleeHealingNative.Queued)continue;
                Pending.RemoveAt(i);
                if(rc==4)OnAccepted(q.Slot,q.Generation,q.Life,((ulong)q.ItemIdHi<<32)|q.ItemIdLo);
            }
			try { HealTickBurst.AdvanceAll(PostTick); }
			catch (Exception) { PlayFailures++; }
        }

		public static int Accepts { get; private set; }
		public static int Plays { get; private set; }
		public static int TickPosts { get; private set; }
		public static int PlayFailures { get; private set; }

		/// <summary>Headless tests set this so the receipt is counted and not sent to a device.</summary>
		public static bool SuppressPlayback { get; set; }

		public static void ResetCues()
		{
			for (int i = 0; i < Last.Length; i++) Last[i] = default;
			Accepts = 0; Played.Clear(); Pending.Clear();
			HealTickBurst.Reset();
		}

		/// <summary>
		/// True when every request/voice on this step is heal sound 125 and the log belongs to that step.
		/// Any other id, an empty log, or a serial from another step returns false (keep the PCM).
		/// </summary>
		public static bool ExclusiveHealStep(ReadOnlySpan<SoundEvent> events, uint stepSerial)
		{
			if (events.Length == 0) return false;
			bool heal = false;
			for (int i = 0; i < events.Length; i++)
			{
				SoundEvent e = events[i];
				if (e.Serial != stepSerial) return false;
				if (e.Kind != RequestKind && e.Kind != VoiceKind) continue;
				if (e.Id == HealSoundId) heal = true;
				else if (e.Id != 0) return false;
			}
			return heal;
		}

		public static bool ExclusiveHealStep(SoundEvent[] events, uint stepSerial)
			=> events != null && ExclusiveHealStep(events.AsSpan(), stepSerial);

		/// <summary>Writes silence over one exclusive heal step. Returns how many samples were non-zero.</summary>
		public static int SilenceExclusive(float[] samples, int pairs, bool exclusive)
		{
			if (!exclusive || samples == null || pairs <= 0) return 0;
			int n = Math.Min(samples.Length, pairs * 2);
			int cleared = 0;
			for (int i = 0; i < n; i++)
			{
				if (samples[i] != 0f) cleared++;
				samples[i] = 0f;
			}
			return cleared;
		}

		/// <summary>One receipt. The same slot/generation/life/receipt does not play again. A new heart does.</summary>
		public static bool TryAccept(int slot, uint generation, uint life, ulong receipt)
		{
			if ((uint)slot >= (uint)PhraseSlots || receipt == 0) return false;
			var key = new HealReceipt(slot, generation, life, receipt);
			if (!Played.Add(key)) return false;
			Last[slot] = key;
			Accepts++;
			return true;
		}

		public static void OnAccepted(int slot, uint generation, uint life, ulong receipt)
		{
			if (!TryAccept(slot, generation, life, receipt)) return;
			if (SuppressPlayback) return;
			try { StartBurst(slot); }
			catch (Exception) { PlayFailures++; }
		}

		static void StartBurst(int slot)
		{
			bool ready = SampleReady();
			if (HealTickBurst.TryBegin(slot, ready))
			{
				Plays++;
				return;
			}
			if (!ready) LogMissing();
		}

		static bool SampleReady()
		{
			try
			{
				var cfg = ModContent.GetInstance<MeleeAudioConfig>();
				return HealTickBurst.BankReady(global::MeleeTerraria.Common.Configs.TerrasmashLocations.Audio(cfg == null ? null : cfg.AudioRoot));
			}
			catch (Exception)
			{
				return false;
			}
		}

		static void LogMissing()
		{
			if (!HealTickBurst.NoteMissingOnce()) return;
			try
			{
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[sound] " + HealTickBurst.MissingLine);
			}
			catch (Exception) { }
		}

		/// <summary>
		/// One onset. The DLL plays id 125 at volume 0x7F, pan 0x40, on this track, and the non-zero
		/// track cuts the previous onset of this player. MeleeAudioSystem scales the mix by
		/// Main.soundVolume * MeleeAudioConfig.Volume, the same gain as the other Melee sounds.
		/// </summary>
		static void PostTick(int player, int tick)
		{
			if (SuppressPlayback || tick < 0) return;
			try
			{
				if (Main.dedServ) return;
				var cfg = ModContent.GetInstance<MeleeAudioConfig>();
				if (cfg == null || !cfg.PlayMeleeSounds) return;
				int track = HealTickBurst.VoiceTrack(player, 0);
				int rc = NativeAudio.PlaySound(HealSoundId, track);
				if (rc < 0) PlayFailures++;
				else TickPosts++;
			}
			catch (Exception)
			{
				PlayFailures++;
			}
		}
	}
}
