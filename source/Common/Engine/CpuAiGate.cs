// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// Where Melee's Versus CPU (brain 4, levels 1..9) is created. Terraria-free.
	/// Stock, Time and Stamina are the arena modes, on Final Destination, Big Battlefield or any other arena stage:
	/// the stage is <see cref="TerrasmashMatchPlan.Stage"/>, not the mode. Terrasmash is the open world
	/// (<see cref="TerrasmashModes.Arena"/> is <see cref="ArenaKind.World"/>) and has no CPU
	/// (<see cref="TerrasmashModes.AllowsCpuSelect(TerrasmashMode)"/>, <see cref="TerrasmashMatchPlan.ExcludeTerrasmashCpus"/>):
	/// its hand-over chat is empty. Boss Rush is also
	/// <see cref="ArenaKind.MapAnchor"/>, so "not the world" is not this gate: Boss Rush CPUs stay closed
	/// (<see cref="TerrasmashMatchPlan.ExcludeBossRushCpus"/>) and never get a brain here.
	/// A DLL without mtb_set_slot_cpu keeps every arena port a neutral dummy.
	/// cpu-focus phase A: the Experimental option "CPUs vs enemies" (captured by the character screen, <see cref="TerrasmashMatchPlan.TerrasmashCpus"/>)
	/// is the one exception: with it on and the export present Terrasmash also offers CPU ports P2-P4 with Melee's Versus AI
	/// (<see cref="TerrasmashAi"/>, <see cref="PortAi"/>). With it off every rule above is unchanged.
	/// </summary>
	public static class CpuAiGate
	{
		public static bool VersusMode(TerrasmashMode mode)
			=> mode == TerrasmashMode.Stock || mode == TerrasmashMode.Time || mode == TerrasmashMode.Stamina;

		public static bool VersusAi(TerrasmashMode mode, bool exportAvailable)
			=> exportAvailable && VersusMode(mode);

		/// <summary>
		/// Same decision as <see cref="VersusAi"/>. <paramref name="stage"/> is ArenaStage's value
		/// (0 Final Destination, 1 Big Battlefield, FinalDestinationShape.cs) and is not a switch:
		/// any stage of a Versus mode stays on. A negative stage is not one of those arenas.
		/// </summary>
		public static bool VersusAiOnStage(TerrasmashMode mode, int stage, bool exportAvailable)
			=> exportAvailable && VersusMode(mode) && stage >= 0;

		/// <summary>
		/// cpu-focus phase A: Terrasmash's CPU, only for a captured option and the CPU export. Boss Rush and the arena modes are not it
		/// (the arena modes have <see cref="VersusAi"/>; Boss Rush has neither).
		/// </summary>
		public static bool TerrasmashAi(TerrasmashMode mode, bool exportAvailable, bool terrasmashCpus)
			=> exportAvailable && terrasmashCpus && mode == TerrasmashMode.Terrasmash; // cpu-focus-gate

		/// <summary>The brain decision of a CPU port in any mode: the arena modes' Versus AI, or Terrasmash's with the option on.</summary>
		public static bool PortAi(TerrasmashMode mode, bool exportAvailable, bool terrasmashCpus)
			=> VersusAi(mode, exportAvailable) || TerrasmashAi(mode, exportAvailable, terrasmashCpus);

		public static int LevelFor(TerrasmashMode mode, bool human, int plannedLevel, bool exportAvailable)
			=> LevelFor(mode, human, plannedLevel, exportAvailable, false);

		/// <summary>Same, with Terrasmash's CPU option (the plan's <see cref="TerrasmashMatchPlan.TerrasmashCpus"/>).</summary>
		public static int LevelFor(TerrasmashMode mode, bool human, int plannedLevel, bool exportAvailable, bool terrasmashCpus)
		{
			if (human || !PortAi(mode, exportAvailable, terrasmashCpus))
				return 0;
			if (plannedLevel < 1)
				return 1;
			if (plannedLevel > 9)
				return 9;
			return plannedLevel;
		}

		/// <summary>The character-select chat line. The dummy sentence is main's, including when the export is missing.
		/// Terrasmash returns empty: that mode has no CPU chat.</summary>
		public static string HandOverNotice(string names, int count, bool engineOn, bool gaveUp, TerrasmashMode mode, bool exportAvailable)
			=> HandOverNotice(names, count, engineOn, gaveUp, mode, exportAvailable, false);

		/// <summary>Same, with Terrasmash's CPU option: with it on the world has a CPU chat line like the arena modes (off: still empty).</summary>
		public static string HandOverNotice(string names, int count, bool engineOn, bool gaveUp, TerrasmashMode mode, bool exportAvailable, bool terrasmashCpus)
		{
			if (mode == TerrasmashMode.Terrasmash && !terrasmashCpus)
				return "";
			bool one = count == 1;
			if (!engineOn || gaveUp)
				return $"CPU dummies need the Melee engine ({names} {(one ? "sits" : "sit")} out).";
			if (PortAi(mode, exportAvailable, terrasmashCpus))
				return $"{names}: Melee CPU AI, levels selected in character select.";
			return $"{names} {(one ? "joins as a CPU dummy" : "join as CPU dummies")} until the Melee AI arrives: " +
			       $"{(one ? "it stands" : "they stand")} still and {(one ? "takes" : "take")} hits.";
		}
	}
}
