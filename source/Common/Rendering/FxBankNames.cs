// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>File names in native read order. Availability flags are read live every frame.</summary>
	internal sealed class FxBankNames
	{
		private readonly MtbFxBank[] _previous;
		private readonly string[] _names;
		private int _count;

		public FxBankNames(int capacity)
		{
			_previous = new MtbFxBank[capacity];
			_names = new string[capacity];
		}

		public string this[int i] => _names[i];

		public void Update(MtbFxBank[] banks, int count, Dictionary<int, string> stems)
		{
			bool changed = count != _count;
			for (int i = 0; i < count; i++)
			{
				ref MtbFxBank old = ref _previous[i];
				ref readonly MtbFxBank b = ref banks[i];
				if (i < _count && old.Index == b.Index && old.File0 == b.File0 && old.File1 == b.File1
				    && old.File2 == b.File2 && old.File3 == b.File3)
					continue;
				old = b;
				_names[i] = b.Stem;
				changed = true;
			}
			if (!changed) return;
			_count = count;
			stems.Clear();
			for (int i = 0; i < count; i++) stems[banks[i].Index] = _names[i];
		}
	}
}
