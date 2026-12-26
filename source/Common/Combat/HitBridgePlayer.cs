// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The Terraria side of direction B for the local fighter (docs/HIT_BRIDGE.md 4.5). While the bridge owns the player:
	///  - ImmuneTo returns true for EVERY hurt. Player.Hurt then returns 0 before ModifyHurt, the dodges (black belt,
	///    hallowed armor, brain of confusion), Hurt(info) and OnHurt: Terraria's damage never reaches the fighter, and the
	///    callers' debuffs (StatusFromNPC / StatusPlayer) need Hurt > 0, so they do not run either. Before returning, the
	///    Terraria hit is handed to the bridge (HitBridge.OnHurtAttempt) with the damage and the knockback the Player.Hurt
	///    detour captured; the bridge queues one hit per tick.
	///  - PostUpdateBuffs removes every debuff except the world's (see below) and makes the fighter immune to them for the
	///    rest of the update (AddBuff returns early on buffImmune), so a debuff from any other path cannot stick either.
	///    EXCEPTION, a decision of the coordinator (B1 of the second review): Horrified (37), The Tongue (38) and Shimmer
	///    (353) are mechanics of the Wall of Flesh and of the world; they are neither removed nor blocked, as
	///    TERRARIA_LOCKOUT.md rule 3 says ("what the world forces stays"). U01: The Tongue is blocked on the real local player
	///    while the native Wall of Flesh bridge drives the tongue for its fighter (the engine pulls it; see PostUpdateBuffs).
	/// Outside that (the engine off, multiplayer, Terraria owning the player, a DLL without the bridge) nothing changes.
	/// </summary>
	public class HitBridgePlayer : ModPlayer
	{
		// Compile-time proof that the ids kept by HitBridgeLogic are the buffs they claim to be (CS0020 if one is not).
		private const int AssertHorrified = 1 / (BuffID.Horrified == HitBridgeLogic.BuffHorrified ? 1 : 0);
		private const int AssertTheTongue = 1 / (BuffID.TheTongue == HitBridgeLogic.BuffTheTongue ? 1 : 0);
		private const int AssertShimmer = 1 / (BuffID.Shimmer == HitBridgeLogic.BuffShimmer ? 1 : 0);

		private Action<int> _delBuff;

		public override bool ImmuneTo(PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable)
		{
			// A held P1 (EngineDriver.HoldLocal) is out of the fight while the partners go on: no hit on his body, so no life spent.
			if (EngineDriver.LocalHeld && Player.whoAmI == Main.myPlayer && Player.GetModPlayer<MeleePlayer>().HostOwnsMovement)
				return true;
			if (!HitBridge.Owns(Player))
				return false;
			if (HitBridgeSystem.TakePending(Player, out int damage, out int hitDirection, out float knockback)
			    && !BossRush.BossRushSystem.LocalOut)   // a fighter out of the run takes nothing (its player may be standing in for a partner)
				HitBridge.OnHurtAttempt(Player, damageSource, cooldownCounter, damage, hitDirection, knockback);
			return true;
		}

		internal static void PrepareNativeTongue(Player player)
		{
			if (!LocalParticipantSystem.WallOfFleshFight() || !HitBridge.Owns(player, ignoreTongue: true))
				return;
			player.buffImmune[BuffID.TheTongue] = true;
			player.ClearBuff(BuffID.TheTongue);
			player.tongued = false;
		}

		public override void PostUpdateBuffs()
		{
			PrepareNativeTongue(Player);
			if (!HitBridge.Owns(Player))
				return;
			_delBuff ??= Player.DelBuff;
			// Backwards inside StripDebuffs: DelBuff compacts the list, moving only the slots after i (already visited).
			HitBridgeLogic.StripDebuffs(Player.buffType, Main.debuff, _delBuff);
			HitBridgeLogic.ImmunizeAgainstDebuffs(Main.debuff, Player.buffImmune);
		}
	}
}
