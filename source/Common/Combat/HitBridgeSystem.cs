// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Wiring of the hit bridge (docs/HIT_BRIDGE.md, last section):
	///  - EngineDriver.AfterStep -> HitBridge.AfterEngineStep (direction A, once per engine step);
	///  - a MonoMod detour on Player.Hurt, the overload with "out HurtInfo" every NPC, projectile and tile hurt goes through
	///    (Player.cs.patch of tModLoader 1.4.4, lines 5858-5869): it notes the int damage BEFORE defense, the hit
	///    direction and the knockback, then calls orig; ImmuneTo (HitBridgePlayer) takes the note. Shimmer and god mode
	///    return 0 before ImmuneTo, so their hurts never reach the bridge. The detour changes nothing else: orig always runs;
	///  - after the NPCs update: the swing bookkeeping of direction B;
	///  - at the end of the tick (PostUpdateEverything, after the players, the NPCs and the projectiles ran, so every Hurt of
	///    the tick was offered): HitBridge.FlushTick queues the tick's ONE hit (B2).
	/// </summary>
	public class HitBridgeSystem : ModSystem
	{
		private struct PendingHurt
		{
			public int Player, Damage, HitDirection;
			public float Knockback;
		}

		private static PendingHurt? _pending;

		public override void Load()
		{
			EngineDriver.AfterStep += HitBridge.AfterEngineStep;
			On_Player.Hurt_PlayerDeathReason_int_int_refHurtInfo_bool_bool_int_bool_float_float_float += HurtDetour;
		}

		public override void Unload()
		{
			EngineDriver.AfterStep -= HitBridge.AfterEngineStep;
			On_Player.Hurt_PlayerDeathReason_int_int_refHurtInfo_bool_bool_int_bool_float_float_float -= HurtDetour;
			_pending = null;
			HitBridge.Reset();
		}

		public override void OnWorldLoad() => HitBridge.Reset();

		public override void OnWorldUnload() => HitBridge.Reset();

		public override void PostUpdateNPCs() => HitBridge.PostUpdateNpcs();

		public override void PostUpdateEverything() => HitBridge.FlushTick();

		private static double HurtDetour(On_Player.orig_Hurt_PlayerDeathReason_int_int_refHurtInfo_bool_bool_int_bool_float_float_float orig,
			Player self, PlayerDeathReason damageSource, int Damage, int hitDirection, out Player.HurtInfo info, bool pvp, bool quiet,
			int cooldownCounter, bool dodgeable, float armorPenetration, float scalingArmorPenetration, float knockback)
		{
			PendingHurt? outer = _pending;
			_pending = HitBridge.Owns(self)
				? new PendingHurt { Player = self.whoAmI, Damage = Damage, HitDirection = hitDirection, Knockback = knockback }
				: null;
			try
			{
				return orig(self, damageSource, Damage, hitDirection, out info, pvp, quiet, cooldownCounter, dodgeable, armorPenetration,
				            scalingArmorPenetration, knockback);
			}
			finally
			{
				_pending = outer;
			}
		}

		/// <summary>The damage the detour noted for this player's Player.Hurt in progress (consumed: one hit per Hurt).</summary>
		public static bool TakePending(Player p, out int damage, out int hitDirection, out float knockback)
		{
			damage = 0;
			hitDirection = 0;
			knockback = 0f;
			if (_pending is not PendingHurt ph || ph.Player != p.whoAmI)
				return false;
			_pending = null;
			damage = ph.Damage;
			hitDirection = ph.HitDirection;
			knockback = ph.Knockback;
			return true;
		}
	}
}
