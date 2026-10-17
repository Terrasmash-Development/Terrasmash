// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// R20: where every enemy stood at the END of the last two ticks (positions are read in PostUpdateNPCs, after every NPC moved, which
	/// is also what Player.Update_NPCCollision sees next tick). The step between them is the enemy's own movement of the last tick, and
	/// only when it is a movement: a spawn, a teleport (Lunatic Cultist), a recycled slot or a worm segment placed on its head is not
	/// (FastContact.Continuous), and then <see cref="TryStep"/> says no and the original swing rules stand.
	/// </summary>
	internal static class NpcMotion
	{
		private static readonly Vector2[] _pos = new Vector2[Main.maxNPCs + 1], _prev = new Vector2[Main.maxNPCs + 1];
		private static readonly Vector2[] _vel = new Vector2[Main.maxNPCs + 1], _prevVel = new Vector2[Main.maxNPCs + 1];
		private static readonly uint[] _serial = new uint[Main.maxNPCs + 1], _seen = new uint[Main.maxNPCs + 1];
		private static readonly bool[] _hasPrev = new bool[Main.maxNPCs + 1];
		private static uint _tick = uint.MaxValue;

		/// <summary>Records this tick once (the first caller of the tick does it; the rest find it done).</summary>
		public static void Update()
		{
			uint tick = Main.GameUpdateCount;
			if (tick == _tick)
				return;
			uint last = _tick;
			_tick = tick;
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (!npc.active)
				{
					_hasPrev[i] = false;
					_serial[i] = 0;
					continue;
				}
				uint serial = ElementalNpcIdentity.GetSerial(npc);
				// the same enemy, recorded on the tick just before this one
				bool consecutive = _serial[i] == serial && last != uint.MaxValue && unchecked(_seen[i] + 1u) == tick;
				_hasPrev[i] = consecutive;
				if (consecutive)
				{
					_prev[i] = _pos[i];
					_prevVel[i] = _vel[i];
				}
				_serial[i] = serial;
				_seen[i] = tick;
				_pos[i] = npc.position;
				_vel[i] = npc.velocity;
			}
		}

		/// <summary>
		/// The step recorded LAST tick, for code that runs in the next tick's Player.Update (the direction of a swept hit): same rules as
		/// <see cref="TryStep"/> but valid one tick later.
		/// </summary>
		public static bool TryLastStep(NPC npc, out Vector2 step)
		{
			step = Vector2.Zero;
			int i = npc.whoAmI;
			if (i < 0 || i >= _hasPrev.Length || !_hasPrev[i] || unchecked(Main.GameUpdateCount - _tick) > 1u)
				return false;
			step = _pos[i] - _prev[i];
			return FastContact.Continuous(step.X, step.Y, _vel[i].X, _vel[i].Y, _prevVel[i].X, _prevVel[i].Y);
		}

		/// <summary>The enemy's own movement during the last tick (top-left corner), false when it is not one.</summary>
		public static bool TryStep(NPC npc, out Vector2 step)
		{
			step = Vector2.Zero;
			int i = npc.whoAmI;
			if (i < 0 || i >= _hasPrev.Length || !_hasPrev[i] || _tick != Main.GameUpdateCount)
				return false;
			step = _pos[i] - _prev[i];
			return FastContact.Continuous(step.X, step.Y, _vel[i].X, _vel[i].Y, _prevVel[i].X, _prevVel[i].Y);
		}
	}

	/// <summary>
	/// R20: an enemy that crossed the fighter between two ticks (NpcSwing marked it <see cref="NpcSwing.SweptNow"/>) is hurting it as the
	/// rectangle test would have, had it sampled the crossing. Player.Update_NPCCollision asks every enemy's rectangle through
	/// NPC.GetMeleeCollisionData; for a marked enemy, and only for the local fighter's own rectangle, this hands back the fighter's own
	/// rectangle, so Terraria itself runs the rest unchanged: modded vetoes (CanHitPlayer), damage, hit direction, Hurt -> ImmuneTo ->
	/// the bridge's arbiter with the same source id as any other contact (one hit per swing, whichever path saw it first). Only while the
	/// bridge OWNS the player (single player, native engine, Melee mode, not handed to Terraria for a hook, a mount or the Wall of
	/// Flesh's tongue): otherwise the contact is vanilla's, and vanilla's rectangle test stays as it is.
	/// </summary>
	public class FastContactNpc : GlobalNPC
	{
		public override bool ModifyCollisionData(NPC npc, Rectangle victimHitbox, ref int immunityCooldownSlot,
		                                         ref MultipliableFloat damageMultiplier, ref Rectangle npcHitbox)
		{
			if (NpcSwing.SweptNow(npc.whoAmI))
			{
				Player p = Main.LocalPlayer;
				if (p != null && victimHitbox.X == (int)p.position.X && victimHitbox.Y == (int)p.position.Y
				    && victimHitbox.Width == p.width && victimHitbox.Height == p.height && HitBridge.Owns(p))
					npcHitbox = victimHitbox;
			}
			return true;
		}
	}
}
