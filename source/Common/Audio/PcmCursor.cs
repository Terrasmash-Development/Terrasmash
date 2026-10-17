// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Audio
{
	/// <summary>
	/// Which steps of the engine's PCM ring the host plays (docs/SOUNDS.md, "Intento 2"). Terraria-free, so a console test
	/// can drive it against the real DLL.
	///
	/// melee_core.dll keeps the mix of its last 16 steps, numbered by a serial that is part of the rollback image: when a
	/// rollback restores an earlier image, the serial goes back with it and the steps after it are simulated again, maybe
	/// with other inputs. The cursor therefore plays a step only once it is confirmed (no rollback can change it any more)
	/// and never plays a step twice: it reads (Played, StepSerial - unconfirmedSteps] with mtb_read_pcm_range, which never
	/// goes back below Played. With unconfirmedSteps = 0 (no rollback: every step is final) it plays every step at once.
	/// A new sound session (mtb_reset and a new init: MtbAudioInfo.Session changes) starts again from 0.
	/// </summary>
	public sealed class PcmCursor
	{
		/// <summary>mtb_read_pcm_range: (after, upto] into buf; returns the pairs (or a negative MTB_E_*), newest = the last
		/// serial read (= after when nothing).</summary>
		public delegate int RangeReader(uint after, uint upto, float[] buf, out uint newest);

		/// <summary>The sound session the cursor follows (0: none yet).</summary>
		public uint Session { get; private set; }

		/// <summary>The newest serial already handed to the output; never decreases within a session.</summary>
		public uint Played { get; private set; }

		/// <summary>Steps the ring no longer held when the cursor got to them (the host fell more than 16 steps behind).</summary>
		public long LostSteps { get; private set; }

		/// <summary>Times the engine's serial was found below Played (a rollback restore went back past played audio:
		/// those steps are re-simulated and not played again).</summary>
		public long Rewinds { get; private set; }

		public void Reset()
		{
			Session = 0;
			Played = 0;
		}

		/// <summary>Reads the confirmed steps not played yet into buf (interleaved L R floats); returns the pairs.</summary>
		/// <param name="session">MtbAudioInfo.Session</param>
		/// <param name="stepSerial">MtbAudioInfo.StepSerial: the newest step simulated</param>
		/// <param name="ringOldest">MtbAudioInfo.RingOldest: the oldest step the ring still holds</param>
		/// <param name="unconfirmedSteps">steps at the end of the timeline whose inputs are not all confirmed yet</param>
		public int Read(uint session, uint stepSerial, uint ringOldest, uint unconfirmedSteps, float[] buf, RangeReader read)
		{
			if (session != Session)
			{
				Session = session;
				Played = 0;
			}
			if (stepSerial < Played)
				Rewinds++;
			uint upto = stepSerial > unconfirmedSteps ? stepSerial - unconfirmedSteps : 0;
			if (ringOldest > Played + 1 && upto >= ringOldest)
				LostSteps += ringOldest - 1 - Played;
			int pairs = read(Played, upto, buf, out uint newest);
			if (pairs < 0)
				return pairs;
			if (newest > Played)
				Played = newest;
			return pairs;
		}
	}
}
