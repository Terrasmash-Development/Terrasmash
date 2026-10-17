// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using MeleeTerraria.Common.Rendering;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Hold AI and physics while stunned, including shared-health segments. U14: a stun that is Melee's sleep (Sing) also carries
	/// Melee's Zzz over the NPC (NpcSleepFx, painted by EffectsRenderer). Row 78 (round 2): this class draws NO status icon over the NPC,
	/// neither for the sleep nor for Mewtwo's Confusion stun; the Zzz are the only visual, and the buff itself is untouched.
	/// </summary>
	public class NpcStunned : GlobalNPC
	{
		public override bool InstancePerEntity => true;
		private bool _holding, _noGravity, _sleep;
		private Vector2 _position;
		private NpcSleepFx _sleepFx;

		/// <summary>U14: the Zzz of this NPC; null until a Sing puts it to sleep.</summary>
		public NpcSleepFx SleepFx => _sleepFx;

		/// <summary>U14: called right after the Stunned buff is added: true for Nap / Sleep (Sing), false for Confusion.</summary>
		internal void MarkSleep(bool sleep)
		{
			_sleep = sleep;
			if (sleep) _sleepFx ??= new NpcSleepFx();
		}

		private static bool Active(NPC npc)
			=> !NpcDamageProfile.IsBossOrMiniboss(npc) && !NpcDamageProfile.BossPart(npc.type)
				&& NpcDamageProfile.Root(npc).HasBuff(ModContent.BuffType<Stunned>());

		public override bool PreAI(NPC npc)
		{
			if (!Active(npc))
			{
				if (_holding) npc.noGravity = _noGravity;
				_holding = false;
				_sleep = false;
				return true;
			}
			if (!_holding) { _position = npc.position; _noGravity = npc.noGravity; _holding = true; }
			npc.position = _position;
			npc.velocity = Vector2.Zero;
			npc.noGravity = true;
			return false;
		}

		public override void PostAI(NPC npc)
		{
			if (_holding)
			{
				npc.position = _position;
				npc.velocity = Vector2.Zero;
			}
			if (_sleepFx == null) return;
			// The Zzz start with the stun and stop with it; the ones already out live their 60 ticks, like Melee's.
			bool sleeping = _holding && _sleep;
			if (sleeping && !_sleepFx.Emitting) _sleepFx.Begin((uint)npc.whoAmI * 2654435761u + (uint)Main.GameUpdateCount * 40503u + 1u);
			else if (!sleeping && _sleepFx.Emitting) _sleepFx.End();
			_sleepFx.Tick(npc.Top.X, npc.Top.Y, npc.direction, npc.height);
		}
	}
}
