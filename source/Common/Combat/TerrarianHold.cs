// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Combat
{
	public sealed class TerrarianHold
	{
		public enum Action { Wait, Pummel, Throw, Release }
		public int Slot { get; private set; }
		private int _age, _escape, _next;

		public bool Begin(int slot)
		{
			if (Slot != 0 || slot < 1 || slot > 3) return false;
			Slot = slot;
			_age = _escape = 0;
			_next = 8;
			return true;
		}

		public void Clear() => Slot = 0;
		public void Struggle() => _escape += 12;

		public Action Step(bool cpu, bool direction, bool attack)
		{
			if (Slot == 0 || ++_age + _escape >= 64) return Action.Release;
			if (_age < 8) return Action.Wait;
			if (cpu ? _age >= 28 : direction) return Action.Throw;
			if (_age >= _next && _age < 54 && (cpu || attack))
			{
				_next = _age + 16;
				return Action.Pummel;
			}
			return Action.Wait;
		}
	}
}
