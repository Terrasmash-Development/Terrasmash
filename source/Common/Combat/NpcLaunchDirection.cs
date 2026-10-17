// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The direction (and, for angle 362, the angle) Melee gives a launch, for a Terraria enemy standing in for the victim.
	/// ftColl_8007A06C (ft/ftcoll.c, the switch on the best log entry) sets the victim's facing TOWARDS the source
	/// (dmg.facing_dir_1), and ftCo_Damage_CalcKnockback (ftCo_Damage.c: CalcVel(-x * facing_dir, y)) launches the OTHER way.
	/// So a launch goes away from the attacker's BODY, never away from the capsule that touched (task d2-contact-u06, U06: a
	/// dash attack's capsule has often passed the enemy's centre by the time the host sees the contact, which sent the enemy
	/// backwards):
	///   fighter hitbox   away from the attacker's cur_pos.x; an exact tie launches to the left, as the game's compare does
	///   item hitbox      a slow item (|vel.x| below it_804D6D28->x78, MtbHitStats.ItemDirThreshold) launches away from the
	///                    item's position; a fast one along its motion
	///   angle 362        from the hit point towards the victim's centre, the angle being atan(dy / |dx|) in degrees
	/// Pure (no Terraria types); tested outside the mod by tests/LaunchDirectionTests.
	/// </summary>
	public static class NpcLaunchDirection
	{
		/// <summary>Melee's 0x16A: the angle and direction come from the hit point and the victim, not from the hitbox.</summary>
		public const int AutolinkAngle = 362;

		/// <summary>+1 when the victim is right of the attacker's body, else -1 (victim.x > attacker.x ? -1 : 1, then negated).</summary>
		public static int FromFighter(float attackerX, float victimX) => victimX > attackerX ? 1 : -1;

		/// <summary>
		/// Item hitboxes (ftcoll.c, case 2): |vel.x| under the threshold uses the positions; otherwise the item's motion
		/// (facing = vel.x &lt; 0 ? 1 : -1, negated). velX and the threshold share one unit (Melee units per frame). A threshold
		/// of 0 or less means the DLL could not say: every item then uses the positions (the safe rule for a resting item).
		/// </summary>
		public static int FromItem(float itemX, float itemVelX, float fastThreshold, float victimX)
			=> fastThreshold <= 0f || MathF.Abs(itemVelX) < fastThreshold ? FromFighter(itemX, victimX) : (itemVelX < 0f ? -1 : 1);

		/// <summary>
		/// Angle 362: dx, dy from the hit point to the victim's centre (+Y up, any unit). Direction = sign(dx) (dx &lt; 0 ? 1 : -1
		/// as the facing, negated); angle = atan(dy / |dx|) in whole degrees, 0 when |dx| &lt; 1e-5.
		/// </summary>
		public static (int Dir, int Angle) Autolink(float hitX, float hitY, float victimX, float victimY)
		{
			float dx = victimX - hitX, dy = victimY - hitY;
			int dir = dx < 0f ? -1 : 1;
			float adx = MathF.Abs(dx);
			int angle = adx < 1e-5f ? 0 : (int)(MathF.Atan(dy / adx) * (180f / MathF.PI));
			return (dir, angle);
		}
	}
}
