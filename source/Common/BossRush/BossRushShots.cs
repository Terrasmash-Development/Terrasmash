// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// Which projectiles of the world came from the run's bosses, by projectile index: what a run that ends (lost, left, failed, won)
	/// takes away with its bosses. A trap's, another enemy's or a fighter's projectile is never marked. Every spawn writes its index,
	/// so a reused one never keeps the mark of the projectile before.
	/// THIS FILE IS TERRARIA-FREE (tools/damage/runshots.csproj compiles it).
	/// </summary>
	public sealed class BossRushShots
	{
		private readonly bool[] _ofRun;

		public BossRushShots(int capacity) => _ofRun = new bool[capacity];

		public bool OfRun(int index) => index >= 0 && index < _ofRun.Length && _ofRun[index];

		/// <summary>
		/// A projectile appeared. The run's when one of its NPCs is the source, or when it came out of a projectile of the run
		/// (<paramref name="parentShot"/>, -1 for none). Made inside the AI of one of its NPCs (<paramref name="insideOwnedAi"/>) it is the
		/// run's too, unless its source says it is somebody else's (<paramref name="otherOrigin"/>: another NPC, another projectile, a
		/// trap): a callback inside that AI can make those.
		/// </summary>
		public void Note(int index, bool running, bool insideOwnedAi, bool ownedParent, int parentShot, bool otherOrigin)
		{
			if (index >= 0 && index < _ofRun.Length)
				_ofRun[index] = running && (ownedParent || OfRun(parentShot) || insideOwnedAi && !otherOrigin);
		}

		/// <summary>The run is over: this projectile goes. One a fighter reflected (friendly now) stays the fighter's.</summary>
		public bool Goes(int index, bool active, bool friendly) => active && !friendly && OfRun(index);

		public void Clear() => Array.Clear(_ofRun, 0, _ofRun.Length);
	}
}
