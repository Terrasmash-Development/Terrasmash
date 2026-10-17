// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Debug;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Moves
{
	/// <summary>
	/// Runs one attack: picks the move from the input, advances it a frame at a time,
	/// and keeps each hitbox live over exactly the frames the subaction script gives it.
	/// The move ends on its own first actionable frame, not on a guess.
	/// </summary>
	public class AttackState
	{
		public MeleeMove Current;

		/// <summary>Frame of the move, counting from 0 the frame it started.</summary>
		public int Frame;

		public bool Active => Current != null;

		/// <summary>Hitboxes live this frame, for the debug overlay to draw.</summary>
		public readonly List<Hitbox> LiveThisFrame = new();

		/// <summary>
		/// The move frame LiveThisFrame belongs to. Frame has already advanced past it by
		/// the time anything observes the state, so anyone reporting hitbox timings has
		/// to read this instead -- otherwise every move looks one frame slower than it is.
		/// </summary>
		public int LiveFrame { get; private set; } = -1;

		/// <summary>Charge held, 0 to 1. Only ever non-zero on a chargeable move.</summary>
		public float Charge;

		/// <summary>Frames spent charging.</summary>
		private int _chargeFrames;

		/// <summary>True while the move is frozen on its charge frame.</summary>
		public bool Charging;

		/// <summary>
		/// One entry per (hitbox slot, the frame that slot was created). Melee lets a move
		/// connect again when a new Create Hitbox refreshes the slot, which is exactly how
		/// Mario's dair lands seven separate hits, so the key has to include the frame.
		/// </summary>
		private readonly HashSet<long> _connected = new();

		private const float StickDeadzone = 0.3f;
		private const float SmashThreshold = 0.79f;

		private static Vector2 Stick(Player p)
		{
			if (LabScript.Driving)
				return new Vector2(LabScript.StickX, LabScript.StickY);

			Vector2 s = PlayerInput.GamepadThumbstickLeft;
			if (s.LengthSquared() > 0.04f) return new Vector2(s.X, -s.Y);
			return new Vector2(
				(p.controlRight ? 1f : 0f) - (p.controlLeft ? 1f : 0f),
				(p.controlUp ? 1f : 0f) - (p.controlDown ? 1f : 0f));
		}

		/// <summary>
		/// Melee's move selection: grounded vs airborne, then the stick direction, then how
		/// hard it was pushed (a hard push turns a tilt into a smash).
		/// </summary>
		/// <summary>
		/// Which attack comes out, as a priority chain rather than a lookup.
		///
		/// Melee decides this in a fixed order and the order matters: a forward smash
		/// and a dash share the same stick condition and differ only in whether A was
		/// pressed, so the smash has to be tested first or it can never come out of a
		/// dash. Each move also has its OWN threshold and its OWN window -- an up smash
		/// wants 0.6625 within 4 frames, a forward smash 0.8 within 2 -- which is why
		/// this takes the processed input rather than a raw stick vector.
		/// </summary>
		public static string PickMove(Player p, bool grounded, bool special,
		                              MeleeInputState input, bool dashing = false)
		{
			float x = input.X, y = input.Y;
			float ax = Math.Abs(x), ay = Math.Abs(y);

			if (special)
			{
				// The B latches, in Melee's own order: side, up, down, then neutral.
				if (ax >= MeleeCommon.SpecialSideThreshold) return "SideB";
				if (y >= MeleeCommon.SpecialUpDownThreshold) return "UpB";
				if (y <= -MeleeCommon.SpecialUpDownThreshold) return "DownB";
				return "NeutralB";
			}

			if (!grounded)
			{
				if (ay > ax && ay > MeleeCommon.AerialNeutralGateY) return y > 0 ? "Uair" : "Dair";
				if (ax > MeleeCommon.AerialNeutralGateX)
					return Math.Sign(x) == p.direction ? "Fair" : "Bair";
				return "Nair";
			}

			// Smashes first, each with its own threshold and window.
			if (input.SmashUp(MeleeCommon.UpSmashThresholdY, (int)MeleeCommon.UpSmashWindow))
				return "USmash";
			if (input.SmashDown(-MeleeCommon.DownSmashThresholdY, (int)MeleeCommon.DownSmashWindow))
				return "DSmash";
			if (input.SmashX(MeleeCommon.DashSmashStickThreshold, MeleeCommon.DashSmashWindow))
				return "FSmash";

			// Only then does a dash turn an attack into the dash attack.
			if (dashing) return "DashAttack";

			if (ay > ax && ay > MeleeCommon.WalkStickThreshold) return y > 0 ? "UTilt" : "DTilt";
			if (ax > MeleeCommon.WalkStickThreshold) return "FTilt";
			return "Jab1";
		}

		public void Begin(MeleeMove move)
		{
			Current = move; Frame = 0; _connected.Clear(); LiveThisFrame.Clear();
			Charge = 0f; _chargeFrames = 0; Charging = false;
		}

		public void Cancel()
		{
			Current = null; Frame = 0; _connected.Clear(); LiveThisFrame.Clear();
			Charge = 0f; _chargeFrames = 0; Charging = false; LiveFrame = -1;
		}

		/// <summary>Frames left before the fighter can act again.</summary>
		public int FramesLeft => Current == null ? 0 : Math.Max(0, Current.Faf - Frame);

		/// <summary>
		/// Advances one frame and resolves every hitbox that is live on it.
		///
		/// A chargeable move stops at its charge frame while the button is held. The
		/// script's own "Start Smash Charge" event gives both the frame and how many
		/// frames of charge the move accepts, so this is not a guess about smashes in
		/// general -- it is this move's window.
		/// </summary>
		public void Update(Player player, Fighter fighter, bool grounded,
		                   bool attackHeld = false)
		{
			if (Current == null) return;

			if (Current.Chargeable && Frame == Current.ChargeFrame
			    && attackHeld && _chargeFrames < Current.ChargeFrames)
			{
				_chargeFrames++;
				Charge = _chargeFrames / (float)Current.ChargeFrames;
				Charging = true;
				LiveThisFrame.Clear();
				return;           // the move is frozen here; nothing else advances
			}
			Charging = false;

			LiveThisFrame.Clear();
			LiveFrame = Frame;
			foreach (Hitbox hb in Current.Hitboxes)
			{
				if (!hb.LiveOn(Frame)) continue;
				LiveThisFrame.Add(hb);

				long key = ((long)hb.Id << 32) | (uint)hb.Frame;
				if (_connected.Contains(key)) continue;
				if (Resolve(player, fighter, hb, MeleeMove.ChargeMultiplier(Charge)))
					_connected.Add(key);
			}

			Frame++;
			if (Frame >= Current.Faf) Cancel();
		}

		// ------------------------------------------------------------- NPC calibration
		//
		// Melee's knockback is tuned against Melee fighters, who weigh 60 to 117 and get
		// launched across a stage. Terraria enemies are a different animal, so the
		// question is what a Melee hit should DO to one -- and the answer the player
		// recognises is "about what a good sword does".
		//
		// So the scale is taken from Terraria's own swords: the average knockback of
		// every broadsword in the game. That is a real number from the host's data, not
		// a feel-good constant, and it moves if the game's item set does.

		private static float _swordKnockback;
		private static bool _swordKnockbackReady;

		/// <summary>
		/// Average knockback across every broadsword Terraria ships. Computed once, from
		/// ContentSamples, so it is the host's own idea of a normal melee hit.
		/// </summary>
		public static float AverageSwordKnockback
		{
			get
			{
				if (_swordKnockbackReady)
					return _swordKnockback;

				float total = 0f;
				int count = 0;
				foreach (var kv in Terraria.ID.ContentSamples.ItemsByType)
				{
					Item it = kv.Value;
					if (it == null || it.type <= 0) continue;
					if (it.DamageType != Terraria.ModLoader.DamageClass.Melee) continue;
					if (it.useStyle != Terraria.ID.ItemUseStyleID.Swing) continue;
					if (it.pick > 0 || it.axe > 0 || it.hammer > 0) continue;   // tools
					if (it.knockBack <= 0f) continue;
					total += it.knockBack;
					count++;
				}

				_swordKnockback = count > 0 ? total / count : 5.5f;
				_swordKnockbackReady = true;
				return _swordKnockback;
			}
		}

		/// <summary>
		/// A Melee hit to measure the sword average against: a 12% move at 50% on a
		/// weight-100 target with ordinary base knockback and growth. Whatever that comes
		/// out as, it is defined to feel like an average sword.
		/// </summary>
		private static float ReferenceKnockback => KnockbackMath.Knockback(
			percentAfterHit: 50f, damage: 12f, weight: 100f,
			baseKnockback: 20f, knockbackGrowth: 100f);

		/// <summary>Turns a Melee knockback value into pixels per tick for an NPC.</summary>
		public static float NpcLaunchPixels(float knockback)
		{
			// Terraria's knockBack is a push in its own units; a sword at 5.5 shoves a
			// zombie a few tiles. Mapping the reference hit onto it keeps the whole Melee
			// curve -- weak hits stay weak, a charged smash still sends them flying --
			// while putting the middle of that curve where a player expects it.
			float perKnockback = AverageSwordKnockback / Math.Max(1f, ReferenceKnockback);
			return knockback * perKnockback * MeleeUnits.ToPixels;
		}

		/// <summary>
		/// A Melee weight for a Terraria NPC, derived from its knockback resistance.
		/// SUBSTITUTION: NPCs have no weight. Listed in PARITY.md.
		/// </summary>
		public static float NpcWeight(NPC npc)
			=> MathHelper.Clamp(npc.knockBackResist <= 0f ? 150f
			                    : 100f / Math.Max(npc.knockBackResist, 0.1f), 40f, 200f);

		/// <summary>
		/// A Melee percent for a Terraria NPC: how much of its health is already gone.
		/// It makes a wounded enemy launch further, which is the Melee behaviour the
		/// player is looking for.
		/// </summary>
		public static float NpcPercent(NPC npc)
			=> npc.life > 0
				? 100f * (1f - npc.life / (float)Math.Max(npc.lifeMax, 1))
				: 0f;

		/// <summary>Where a hitbox sits in the world, in Terraria pixels.</summary>
		public static Vector2 HitboxCenter(Player player, Hitbox hb)
		{
			// Reach is signed in Melee's own facing space, so it flips with the fighter.
			float x = player.Center.X + MeleeUnits.Px(hb.Reach) * player.direction;
			float y = player.position.Y + player.height - MeleeUnits.Px(hb.Height);
			return new Vector2(x, y);
		}

		/// <summary>
		/// Applies one hitbox. Damage, angle, base knockback, knockback growth and
		/// weight-set knockback are the game's own Create Hitbox parameters, fed straight
		/// into the Melee knockback formula.
		///
		/// SUBSTITUTION: Terraria NPCs have no Melee weight, so one is derived from their
		/// knockback resistance. Listed in PARITY.md.
		/// </summary>
		private bool Resolve(Player player, Fighter fighter, Hitbox hb, float chargeMul)
		{
			float radiusPx = MeleeUnits.Px(hb.Size);
			Vector2 origin = HitboxCenter(player, hb);

			bool connected = false;
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (!npc.active || npc.friendly || npc.dontTakeDamage || npc.immortal) continue;

				bool npcGrounded = npc.velocity.Y == 0f;
				if (npcGrounded && !hb.HitGrounded) continue;
				if (!npcGrounded && !hb.HitAerial) continue;

				if (Vector2.Distance(npc.Center, origin) > radiusPx + npc.width * 0.5f) continue;

				float damage = hb.Damage * chargeMul;
				NpcDamageProfile.Strike(npc, damage, player.direction);
				NpcMeleeLaunch.Apply(npc, damage, (int)hb.Angle, hb.BaseKnockback, hb.KnockbackGrowth,
					hb.WeightSetKnockback, player.direction);
				connected = true;
			}
			return connected;
		}
	}
}
