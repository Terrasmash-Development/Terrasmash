// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;

namespace MeleeTerraria.Common.Moves
{
	/// <summary>Movesets by fighter name. Add a fighter by dumping its PlXx.dat.</summary>
	public static class MoveRegistry
	{
		private static readonly Dictionary<string, Dictionary<string, MeleeMove>> _byFighter = new(System.StringComparer.OrdinalIgnoreCase);

		public static void Register(string fighter, MeleeMove[] moves)
		{
			// insensible a mayusculas: el chat de tModLoader llega en minusculas
			var d = new Dictionary<string, MeleeMove>(System.StringComparer.OrdinalIgnoreCase);
			foreach (MeleeMove m in moves) d[m.Name] = m;
			_byFighter[fighter] = d;
		}

		public static MeleeMove Get(string fighter, string move)
			=> _byFighter.TryGetValue(fighter, out var d) && d.TryGetValue(move, out var m) ? m : null;

		public static int Count(string fighter)
			=> _byFighter.TryGetValue(fighter, out var d) ? d.Count : 0;

		public static void Clear() => _byFighter.Clear();
	}
}
