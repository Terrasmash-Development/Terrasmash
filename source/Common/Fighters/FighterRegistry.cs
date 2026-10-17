// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Linq;

namespace MeleeTerraria.Common.Fighters
{
	public static class FighterRegistry
	{
		private static readonly List<Fighter> _fighters = new();

		public static IReadOnlyList<Fighter> All => _fighters;

		public static void Register(Fighter fighter)
		{
			if (_fighters.Any(f => f.InternalName == fighter.InternalName))
				return;
			_fighters.Add(fighter);
		}

		public static Fighter Get(string internalName)
			=> _fighters.FirstOrDefault(f => f.InternalName == internalName);

		public static Fighter GetOrDefault(string internalName)
			=> Get(internalName) ?? _fighters.FirstOrDefault();

		public static void Clear() => _fighters.Clear();
	}
}
