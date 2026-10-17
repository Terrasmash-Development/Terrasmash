// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Task fighter-hpbar (user, 2026-10-15: the Terrasmash players "now" carry Terraria's own health bar, "un detalle que no me gustó").
	/// Pure rule, no Terraria types, so it runs in a console test. Terraria's Main.DrawInterface_14_EntityHealthBars (layer "Vanilla:
	/// Entity Health Bars") draws a small bar under every player slot k that passes
	/// <c>k != myPlayer &amp;&amp; active &amp;&amp; !ghost &amp;&amp; !dead &amp;&amp; !invis &amp;&amp; statLife != statLifeMax2</c> (decompiled tModLoader 2026.8,
	/// the loop right after the NPC loop). The local humans P2-P4 are private Player leases in Main.player (LocalParticipantRegistry) whose
	/// statLife/statLifeMax2 mirror the engine's stamina HP, so in Stamina rules (150 HP) the lease passes that test from the first hit.
	/// A fighter shows no Terraria bar: while the vanilla pass runs, EphemeralAvatarGate shows it the full life, so the test above fails for
	/// it; every other player (a Terraria player, Melee mode off) is shown its own life and keeps Terraria's behaviour.
	/// </summary>
	public static class FighterHealthBarRule
	{
		/// <summary>The life the vanilla health-bar pass sees for a player: the max life for a Melee fighter lease, its own life otherwise.</summary>
		public static int ShownLife(bool fighter, int life, int lifeMax) => fighter ? lifeMax : life;
	}
}
