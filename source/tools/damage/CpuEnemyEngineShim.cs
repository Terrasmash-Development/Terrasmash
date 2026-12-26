// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// Stand-in for EngineSession in the cpu-enemies suite. ContactFeedback and HumanBalance read only the role bits.
	/// Slot 0 is the local human (IsHuman is false there, as in the real session: the slot-0 rule is separate).
	/// </summary>
	public sealed class EngineSession
	{
		public const int MaxItems = 64;
		public int Spawns;
		public MtbFighterState State;
		public readonly bool[] Live = new bool[4];
		public readonly bool[] Human = new bool[4];
		public readonly bool[] Dummy = new bool[4];

		public bool HasOther(int slot) => slot > 0 && slot < 4 && Live[slot];

		public bool IsHuman(int slot) => HasOther(slot) && Human[slot];

		public bool IsDummy(int slot) => HasOther(slot) && Dummy[slot];
	}
}
