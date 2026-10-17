// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Deerclops' ice spike (vanilla projectile 961, ProjectileID.DeerclopsIceSpike) as a launching hit on the fighter.
	/// The generic projectile reaction treats a vanilla projectile whose max(width, height) * scale is at most
	/// <see cref="HitBridgeAdvancedConfig.WeakProjectileMaxSize"/> (30) as flinchless: base knockback 0, growth 0, set knockback 0
	/// (<see cref="IncomingHitReactions.ForProjectile"/>, <see cref="HitBridgeLogic.ApplyReaction"/>). The spike's body is 32×32,
	/// but while it is rising its scale is Opacity * ai[1], and ai[1] is born near 0.1–1.2, so the hit is usually under 30 px
	/// and arrives with no knockback. A boss contact that keeps the normal reaction uses the bridge defaults
	/// <see cref="HitBridgeAdvancedConfig.IncomingKnockbackGrowth"/> 100 and <see cref="HitBridgeAdvancedConfig.IncomingBaseKnockback"/> 20,
	/// and leaves set knockback at 0 so the launch grows with percent. Those three numbers are copied here.
	/// The angle is not the boss contact's 361 (the Sakurai angle every Terraria hit starts with). The spike erupts under the
	/// fighter, so the trajectory is 80°: up, with a horizontal component. The bridge already places the source on the spike,
	/// so that component points away from it. 90° would be straight up.
	/// DeerclopsRangedProjectile (962) is the rubble throw. It is cold (<c>coldDamage</c>) but it is not this spike, its scale
	/// stays 1 (32 px, above the weak threshold), and it already keeps the normal reaction. It is not stamped.
	/// InsanityShadowHostile (965) is not cold and is not stamped. Damage, shields, invincibility and hitlag are untouched:
	/// this only rewrites the knockback fields of a hit that the bridge was already going to offer.
	/// </summary>
	public static class DeerclopsIceLaunch
	{
		/// <summary>ProjectileID.DeerclopsIceSpike.</summary>
		public const int IceSpike = 961;

		/// <summary>Upward and away. 0 is horizontal, 90 is straight up. Not 361.</summary>
		public const int Angle = 80;

		/// <summary>HitBridgeAdvancedConfig.IncomingKnockbackGrowth, the growth a boss contact keeps.</summary>
		public const int Growth = 100;

		/// <summary>HitBridgeAdvancedConfig.IncomingBaseKnockback, the base a boss contact keeps.</summary>
		public const int BaseKb = 20;

		/// <summary>A boss contact leaves set knockback at 0, so percent scales the launch.</summary>
		public const int SetKb = 0;

		public static bool IsIceSpike(int projectileType) => projectileType == IceSpike;

		/// <summary>Rewrites the knockback of an ice spike. Any other projectile type is left as the caller built it.</summary>
		public static void Stamp(int projectileType, ref HitBridgeLogic.HitRequest request)
		{
			if (!IsIceSpike(projectileType))
				return;
			request.Angle = Angle;
			request.Growth = Growth;
			request.BaseKb = BaseKb;
			request.SetKb = SetKb;
			request.Flinchless = false;
		}
	}
}
