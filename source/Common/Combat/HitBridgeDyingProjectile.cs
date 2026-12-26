// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// traps-switches: a hostile projectile that dies inside the tick (a trap's dart at a wall, a spiky ball or a boulder that breaks, a wired
	/// explosion's last frame) is offered to P2-P4's bodies before it goes (HitBridgeDummies.OfferDying), because the tick's sampling at
	/// HitBridge.FlushTick only sees projectiles still active then. P1 needs nothing: Terraria hurts the local player inside the projectile's update.
	/// </summary>
	public sealed class HitBridgeDyingProjectile : GlobalProjectile
	{
		public override void OnKill(Projectile projectile, int timeLeft)
		{
			if (projectile.hostile && !Main.dedServ)
				HitBridgeDummies.OfferDying(projectile); // hb-dying
		}
	}
}
