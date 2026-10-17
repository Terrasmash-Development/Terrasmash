// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Task boss-damage-norm, round 4 (user request 2026-10-15 22:15: "depending on the number of players the boss's max life goes up
	/// x.5"). While a Boss Rush run is on, every NPC that <see cref="NpcDamageProfile.ScalesWithPlayers"/> (bosses, the Eater's
	/// segments, boss parts, known mod parts; minions never, shared-life segments through their root) gets max life x (1 +
	/// HitBridgeConfig.BossRushLifePerExtraPlayer x (fighters - 1)) in its SetDefaults, which runs before Terraria's own difficulty
	/// scaling (ScaleStats multiplies on top and sets life = lifeMax at its end) and before Boss Rush's re-summon memory reads it. The
	/// fighters are P1 (engine slot 0) and the plan's local humans P2-P4 (EngineSession.IsHuman), as Boss Rush's own referee counts
	/// them; Boss Rush has no CPUs. A fighter's hit takes a FRACTION of the max life, so NpcDamageProfile.NormalizedDamage divides
	/// that fraction by the same multiplier: a hit takes what it takes with one fighter, the bar is x m and the fight x m hits. Outside
	/// a run, or with the value at 0, nothing changes (Terraria's own multiplayer scaling is untouched).
	/// </summary>
	public sealed class BossRushPlayerLife : GlobalNPC
	{
		public override void SetDefaults(NPC npc)
		{
			float m = 1f;
			if (BossRushSystem.Running && NpcDamageProfile.ScalesWithPlayers(npc))
				m = NpcDamageProfile.PlayerLifeMultiplier(Fighters(), HitBridgeConfig.Instance?.BossRushLifePerExtraPlayer ?? 0f);
			NpcDamageProfile.ApplyPlayerLife(npc, m);
		}

		/// <summary>P1 plus the local humans P2-P4 of the engine's session (1 without a session).</summary>
		public static int Fighters()
		{
			EngineSession s = EngineDriver.Session;
			if (s == null)
				return 1;
			int n = 1;
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
				if (s.IsHuman(slot))
					n++;
			return n;
		}
	}
}
