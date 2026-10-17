// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Moves
{
	/// <summary>
	/// One hitbox, carrying the parameters Melee's "Create Hitbox" subaction event stores.
	/// Damage, angle, base knockback, knockback growth and weight-set knockback feed
	/// KnockbackMath directly; nothing here is tuned by hand.
	/// </summary>
	public readonly struct Hitbox
	{
		/// <summary>Hitbox slot. Melee has four per fighter, and a new Create Hitbox replaces one.</summary>
		public readonly int Id;

		/// <summary>First frame of the move on which this hitbox is live.</summary>
		public readonly int Frame;

		/// <summary>Last frame it is live, inclusive -- up to a Clear Hitboxes or a reuse of its slot.</summary>
		public readonly int EndFrame;

		public readonly float Damage;

		/// <summary>Raw angle. 361 is the Sakurai-angle sentinel, not an angle.</summary>
		public readonly int Angle;

		public readonly float BaseKnockback;
		public readonly float KnockbackGrowth;

		/// <summary>Non-zero makes this a set-knockback hitbox. See KnockbackMath.Knockback.</summary>
		public readonly float WeightSetKnockback;

		/// <summary>Radius in Melee world units (Mario is about 12 units tall).</summary>
		public readonly float Size;

		/// <summary>Bone the hitbox hangs off, kept for reference and for debugging overlays.</summary>
		public readonly int Bone;

		/// <summary>
		/// Forward reach from the fighter's own origin, in Melee world units. Negative means
		/// behind -- Mario's down smash really does have a backward hitbox at -10.5.
		/// Resolved from (bone, offset) against the model's rest pose by tools/gen_moves.py.
		/// </summary>
		public readonly float Reach;

		/// <summary>Height above the fighter's feet, in Melee world units.</summary>
		public readonly float Height;

		public readonly float ShieldDamage;
		public readonly bool HitGrounded;
		public readonly bool HitAerial;

		public Hitbox(int id, int frame, int endFrame, float damage, int angle,
		              float baseKnockback, float knockbackGrowth, float weightSetKnockback,
		              float size, int bone, float reach, float height,
		              float shieldDamage, bool hitGrounded, bool hitAerial)
		{
			Id = id; Frame = frame; EndFrame = endFrame;
			Damage = damage; Angle = angle;
			BaseKnockback = baseKnockback; KnockbackGrowth = knockbackGrowth;
			WeightSetKnockback = weightSetKnockback;
			Size = size; Bone = bone; Reach = reach; Height = height;
			ShieldDamage = shieldDamage; HitGrounded = hitGrounded; HitAerial = hitAerial;
		}

		public bool LiveOn(int frame) => frame >= Frame && frame <= EndFrame;

		/// <summary>
		/// Melee's Sakurai angle: 361 means 0 degrees against a grounded target and 44
		/// against an airborne one. Every other value is the angle itself.
		/// </summary>
		public float ResolveAngle(bool victimGrounded)
			=> Angle == 361 ? (victimGrounded ? 0f : 44f) : Angle;
	}

	public class MeleeMove
	{
		/// <summary>The mod's name for the move, e.g. "FSmash".</summary>
		public readonly string Name;

		/// <summary>
		/// Melee's own action name, e.g. "AttackS4S". This doubles as the animation sheet
		/// name, which is why the animation table needs no per-move mapping of its own.
		/// </summary>
		public readonly string Clip;

		/// <summary>
		/// First Actionable Frame: the frame the fighter can act again. From the script's
		/// "Allow Interrupt" event, or the animation length where there is none.
		/// Replaces the "last hitbox + 12" guess this mod used before.
		/// </summary>
		public readonly int Faf;

		/// <summary>Length of the source animation in frames, used to pace the sprite sheet.</summary>
		public readonly int AnimFrames;

		/// <summary>
		/// Frame the move can start charging on, or -1 if it cannot. Melee holds the
		/// animation here while the button is down and lets the hit grow.
		/// </summary>
		public readonly int ChargeFrame;

		/// <summary>How many frames of charge the move accepts. Mario's smashes: 60.</summary>
		public readonly int ChargeFrames;

		public bool Chargeable => ChargeFrame >= 0 && ChargeFrames > 0;

		public readonly Hitbox[] Hitboxes;

		public MeleeMove(string name, string clip, int faf, int animFrames,
		                 Hitbox[] hitboxes, int chargeFrame = -1, int chargeFrames = 0)
		{
			Name = name; Clip = clip; Faf = faf; AnimFrames = animFrames;
			Hitboxes = hitboxes; ChargeFrame = chargeFrame; ChargeFrames = chargeFrames;
		}

		/// <summary>
		/// Damage multiplier at a given charge, 0 to 1. Melee tops out at 1.4x, and the
		/// knockback follows on its own because damage appears in the knockback formula.
		/// </summary>
		public static float ChargeMultiplier(float charge) => 1f + 0.4f * charge;

		/// <summary>First frame any hitbox is live.</summary>
		public int StartupFrame
		{
			get
			{
				int f = int.MaxValue;
				foreach (Hitbox h in Hitboxes) if (h.Frame < f) f = h.Frame;
				return f == int.MaxValue ? 0 : f;
			}
		}

		/// <summary>Strongest hitbox, the one that defines the move's identity.</summary>
		public Hitbox Strongest
		{
			get
			{
				Hitbox best = Hitboxes[0];
				foreach (Hitbox h in Hitboxes) if (h.Damage > best.Damage) best = h;
				return best;
			}
		}

		/// <summary>Hitboxes live on a given frame of the move.</summary>
		public Hitbox[] LiveOn(int frame)
			=> Array.FindAll(Hitboxes, h => h.LiveOn(frame));
	}
}
