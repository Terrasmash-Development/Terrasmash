// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// The four General - Cheats flags, as the mode switch reads and writes them. Terraria-free.
	/// Off is every flag false (each option's default).
	/// </summary>
	public readonly struct CheatFlags
	{
		public readonly bool InfiniteAirJumps, ImmuneToEverything, RespectBossEnrage, NoEnemyLoot;

		public CheatFlags(bool infiniteAirJumps, bool immuneToEverything, bool respectBossEnrage, bool noEnemyLoot)
		{
			InfiniteAirJumps = infiniteAirJumps;
			ImmuneToEverything = immuneToEverything;
			RespectBossEnrage = respectBossEnrage;
			NoEnemyLoot = noEnemyLoot;
		}

		public bool Any => InfiniteAirJumps || ImmuneToEverything || RespectBossEnrage || NoEnemyLoot;

		public bool Same(CheatFlags other)
			=> InfiniteAirJumps == other.InfiniteAirJumps && ImmuneToEverything == other.ImmuneToEverything
			   && RespectBossEnrage == other.RespectBossEnrage && NoEnemyLoot == other.NoEnemyLoot;

		/// <summary>Every flag the same value. The return-to-Terrasmash path must not use <c>true</c>.</summary>
		public static CheatFlags All(bool value) => new(value, value, value, value);
	}

	/// <summary>
	/// What happens to the saved cheats when the match mode changes. Terrasmash keeps whatever is saved, including
	/// across a restart of the same mode. Entering an original mode (STOCK, TIME, STAMINA, or BOSS RUSH: anything that
	/// is not Terrasmash) turns every cheat off. Coming back does not turn them on: there is no memory of the old flags.
	/// </summary>
	public static class CheatModePolicy
	{
		/// <summary>STOCK, TIME, STAMINA and BOSS RUSH. Terrasmash is the mode the cheats belong to.</summary>
		public static bool IsOriginal(TerrasmashMode mode) => mode != TerrasmashMode.Terrasmash; // ch-original

		/// <summary>True only when the mode actually changes into an original mode. The same mode again does not clear.</summary>
		public static bool ShouldClear(TerrasmashMode from, TerrasmashMode to)
			=> from != to && IsOriginal(to); // ch-clear

		/// <summary>Coming back to Terrasmash must not turn a cheat on. This stays false.</summary>
		public static bool RestoreOnReturn(TerrasmashMode from, TerrasmashMode to) => false; // ch-back

		/// <summary>The flags after the mode change. A clear writes them all off. Anything else returns <paramref name="now"/>.</summary>
		public static CheatFlags After(TerrasmashMode from, TerrasmashMode to, CheatFlags now)
		{
			if (ShouldClear(from, to))
				return default;
			if (RestoreOnReturn(from, to))
				return CheatFlags.All(true);
			return now; // ch-keep
		}
	}
}
