// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Results
{
	/// <summary>One engine slot after a step, as the tracker reads it (mtb_read_slot_match + the fighter state). Terraria-free.</summary>
	public struct SlotObservation
	{
		public bool Present;
		/// <summary>MTB_PS_*: 0 alive, 1 dead (coming back), 2 respawn platform, 3 eliminated.</summary>
		public int State;
		public int Stocks;
		/// <summary>The integer percent (Player_GetDamage) and, in stamina, the HP left.</summary>
		public int Percent, HpLeft;
		public bool Stamina, StaminaDead;
		public bool MatchOver;
	}

	/// <summary>The engine's own counters of a slot (mtb_read_slot_stats, MTB v2.24): exactly what Melee's results read.</summary>
	public struct EngineSlotStats
	{
		public bool Valid;
		public int Falls, SelfDestructs, MatchFrames, FrameCount;
		public int[] Kills;   // 6
		public int DamageGiven, DamageTaken, PeakDamage, DamageRecovered;
	}

	/// <summary>
	/// What happened to every slot during an original mode's match, for Melee's results (docs/TERRASMASH_MODES.md, "Final de
	/// partida como Melee"). The game frame count is Melee's (gmvs.c fn_8016CD98: frame_count++ once the HUD is enabled, the
	/// same frames the timer counts). When the DLL gives its own counters (mtb_read_slot_stats) they are used as they are: the
	/// falls and self-destructs of ft_0D31.c ftCo_800D34E0, the KO table kos_by_player (the last attacker,
	/// dmg.x18c4_source_ply) and the pl_ stale-move table damage numbers. Without them the host counts what it sees: a fall is
	/// a death through a blast zone (the state turns DEAD, or ELIMINATED without the stamina KO), the KO goes to the only fighter
	/// that can hit (the local human; CPU dummies never attack) when the fallen slot took damage in that life, else it is a
	/// self-destruct; damage taken is the sum of the percent's rises, the peak its highest value. Terraria-free.
	/// </summary>
	public sealed class MatchStatsTracker
	{
		public const int Slots = ResultPlayer.Slots;

		private readonly int[] _lastState = new int[Slots];
		private readonly int[] _lastPercent = new int[Slots];
		private readonly bool[] _tookDamage = new bool[Slots];
		private readonly bool[] _seen = new bool[Slots];

		/// <summary>Melee's frame_count: game frames since the HUD came on (the GO sign's end).</summary>
		public int FrameCount { get; private set; }

		public readonly int[] Falls = new int[Slots], SelfDestructs = new int[Slots], ElimFrame = new int[Slots];
		public readonly int[,] Kills = new int[Slots, Slots];
		public readonly int[] DamageTaken = new int[Slots], PeakDamage = new int[Slots];
		public readonly SlotObservation[] Last = new SlotObservation[Slots];
		public readonly EngineSlotStats[] Engine = new EngineSlotStats[Slots];

		/// <summary>The slot that hits the others in the host's own count (the local human: slot 0).</summary>
		public int Attacker = 0;

		public int Steps { get; private set; }

		public MatchStatsTracker() => Reset();

		public void Reset()
		{
			FrameCount = 0;
			Steps = 0;
			for (int i = 0; i < Slots; i++)
			{
				_lastState[i] = -1;
				_lastPercent[i] = 0;
				_tookDamage[i] = false;
				_seen[i] = false;
				Falls[i] = SelfDestructs[i] = DamageTaken[i] = PeakDamage[i] = 0;
				ElimFrame[i] = -1;
				Last[i] = default;
				Engine[i] = default;
				for (int j = 0; j < Slots; j++)
					Kills[i, j] = 0;
			}
		}

		/// <summary>
		/// One engine step. <paramref name="counting"/>: the HUD is on (Melee counts frame_count only then; the KO frames before GO
		/// cannot happen anyway). <paramref name="engine"/>: the DLL's counters of this step, or null.
		/// </summary>
		public void Step(SlotObservation[] obs, bool counting, EngineSlotStats[] engine = null)
		{
			Steps++;
			if (counting)
				FrameCount++;
			for (int i = 0; i < Slots && obs != null && i < obs.Length; i++)
			{
				SlotObservation o = obs[i];
				if (!o.Present)
					continue;
				Last[i] = o;
				if (engine != null && i < engine.Length && engine[i].Valid)
					Engine[i] = engine[i];
				if (!_seen[i])
				{
					_seen[i] = true;
					_lastState[i] = o.State;
					_lastPercent[i] = o.Percent;
					PeakDamage[i] = Math.Max(PeakDamage[i], o.Percent);
					continue;
				}
				int was = _lastState[i];
				bool wasIn = was == 0 || was == 2;
				if (o.Percent > _lastPercent[i] && (o.State == 0 || o.State == 2 || o.State == 3))
				{
					DamageTaken[i] += o.Percent - _lastPercent[i];
					_tookDamage[i] = true;
				}
				PeakDamage[i] = Math.Max(PeakDamage[i], o.Percent);
				bool blastDeath = o.State == 1 || (o.State == 3 && !o.StaminaDead);
				if (wasIn && blastDeath)
				{
					Falls[i]++;
					if (_tookDamage[i] && i != Attacker && Attacker >= 0 && Attacker < Slots)
						Kills[Attacker, i]++;
					else
						SelfDestructs[i]++;
					_tookDamage[i] = false;
				}
				if (o.State == 3 && was != 3 && ElimFrame[i] < 0)
					ElimFrame[i] = FrameCount;
				if (wasIn && o.State != was && o.State == 2)
					_tookDamage[i] = false;
				_lastState[i] = o.State;
				_lastPercent[i] = o.Percent;
			}
		}

		/// <summary>True when the slot was ever seen in this match.</summary>
		public bool Seen(int slot) => slot >= 0 && slot < Slots && _seen[slot];

		/// <summary>The results row of a slot: the engine's counters when it gave them, else the host's.</summary>
		public void Fill(ResultPlayer p, int slot)
		{
			if (p == null || slot < 0 || slot >= Slots)
				return;
			SlotObservation o = Last[slot];
			p.Stocks = o.Stocks;
			p.Percent = o.Percent;
			p.HpLeft = o.HpLeft;
			EngineSlotStats e = Engine[slot];
			if (e.Valid && e.Kills != null)
			{
				p.EngineStats = true;
				p.Falls = e.Falls;
				p.SelfDestructs = e.SelfDestructs;
				for (int j = 0; j < Slots && j < e.Kills.Length; j++)
					p.Kills[j] = e.Kills[j];
				p.ElimFrame = e.MatchFrames >= 0 && e.FrameCount > 0 ? e.MatchFrames : ElimFrame[slot];
				p.DamageGiven = e.DamageGiven;
				p.DamageTaken = e.DamageTaken;
				p.PeakDamage = e.PeakDamage;
				p.DamageRecovered = e.DamageRecovered;
				return;
			}
			p.EngineStats = false;
			p.Falls = Falls[slot];
			p.SelfDestructs = SelfDestructs[slot];
			for (int j = 0; j < Slots; j++)
				p.Kills[j] = Kills[slot, j];
			p.ElimFrame = ElimFrame[slot];
			p.DamageTaken = DamageTaken[slot];
			p.PeakDamage = PeakDamage[slot];
			int given = 0;
			for (int j = 0; j < Slots; j++)
				if (j != slot && slot == Attacker)
					given += DamageTaken[j];
			p.DamageGiven = given;
			p.DamageRecovered = -1;
		}
	}
}
