// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// br-rounds-results: the damage the players dealt to the run's bosses, for the final results. Terraria-free: BossRushSystem feeds it
	/// the life of every NPC the run owns once per tick (<see cref="Observe"/>) and tells it when one really died (<see cref="Killed"/>).
	/// The damage is the life they lost, tick by tick: a life that rises (regeneration, a heal, a phase change) counts nothing and
	/// does not give the damage back; the first sight of an NPC is its baseline (a boss that spawns at 40 % of its life after a flight
	/// counts nothing); the blow that kills adds the life the NPC had left (the tick before); an NPC that vanishes without a death (a
	/// flight, a despawn) adds nothing. The whole boss counts: its parts and segments too, as the bosses' own life bars do.
	/// </summary>
	public sealed class DamageLedger
	{
		private readonly Dictionary<NpcKey, int> _seen = new();

		/// <summary>The life lost by everything observed so far, in HP (Classic or whatever difficulty the bosses were spawned at).</summary>
		public long Total { get; private set; }

		/// <summary>A new run: nothing counted, nothing seen.</summary>
		public void Clear()
		{
			Total = 0;
			_seen.Clear();
		}

		/// <summary>A new stage: the NPCs of the last one are forgotten (their keys are not seen again), the total stays.</summary>
		public void ForgetNpcs() => _seen.Clear();

		/// <summary>One tick: this live NPC has <paramref name="life"/> HP now.</summary>
		public void Observe(NpcKey key, int life)
		{
			if (_seen.TryGetValue(key, out int last) && life < last)
				Total += last - life;
			_seen[key] = life;
		}

		/// <summary>This NPC really died (OnKill): the life it had at the last tick is what the killing blow took.</summary>
		public void Killed(NpcKey key)
		{
			if (_seen.TryGetValue(key, out int rest))
			{
				if (rest > 0)
					Total += rest;
				_seen.Remove(key);
			}
		}
	}
}
