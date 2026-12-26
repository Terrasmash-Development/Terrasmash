// SPDX-License-Identifier: GPL-3.0-or-later
// boss-hits-debuffs-team: the two types CssSession takes from Common/Terrasmash/TerrasmashMatchPlan.cs (which also links the Boss Rush plan,
// its songs and the menus, so it cannot be compiled alone): the plan's fields RestoreFromPlan reads (terrarian-p1: the old TerrariaGuyRule is TerrarianPick now).
using MeleeTerraria.Common.Multiplayer;

namespace MeleeTerraria.Common.Terrasmash
{
	public sealed class TerrasmashMatchPlan
	{
		public const int PortCount = 4;
		public TerrasmashMode Mode = TerrasmashModes.Default;
		public readonly PortKind[] Kinds = new PortKind[PortCount];
		public readonly int[] OwnCostumes = new int[PortCount];
		public readonly int[] CpuLevels = new int[PortCount];
		public bool Teams, FriendlyFire;
		public readonly int[] TeamOf = new int[PortCount];
	}
}
