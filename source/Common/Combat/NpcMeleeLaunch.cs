// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>Brief AI suppression so the enemy cannot overwrite its launch on the next tick.</summary>
	public class NpcMeleeLaunch : GlobalNPC
	{
		public override bool InstancePerEntity => true;
		private int _frames;
		// N03: the flight a fighter's hit started, until the enemy lands or MaxFlightTicks pass (blast-zone KOs need it).
		private bool _flying;
		private uint _launchTick;
		private const uint MaxFlightTicks = 180;

		/// <summary>N03: true while this enemy is in the hitstun or the flight of a launch from a Melee fighter's hit.</summary>
		public static bool InFighterLaunch(NPC npc)
		{
			if (npc == null || !npc.active || !npc.TryGetGlobalNPC(out NpcMeleeLaunch g)) return false;
			return g._frames > 0 || (g._flying && Main.GameUpdateCount - g._launchTick <= MaxFlightTicks);
		}

		/// <summary>
		/// R16 (task d2b-grabs): a launch from the engine's own knockback velocity of the phantom victim (Melee units per frame;
		/// a command grab's throw, which has no ThrowData), through the same scales as <see cref="Apply"/>: the enemy's resistance,
		/// NpcKnockbackScale, the boss rule and the hitstun of that knockback.
		/// </summary>
		public static void ApplyVelocity(NPC npc, float velUnitsX, float velUnitsY)
		{
			var cfg = HitBridgeConfig.Instance;
			float speedUnits = MathF.Sqrt(velUnitsX * velUnitsX + velUnitsY * velUnitsY);
			if (!npc.active || npc.life <= 0 || !(speedUnits > 0f)) return;
			float kb = speedUnits / KnockbackMath.MeleeSpeedPerKB;
			float angle = MathF.Atan2(velUnitsY, MathF.Abs(velUnitsX)) * (180f / MathF.PI);
			float resistance = Math.Clamp(npc.knockBackResist, 0f, 1f);
			float speed = MeleeUnits.Px(speedUnits) * Math.Max(0f, cfg.NpcKnockbackScale) * resistance
				* (npc.boss ? (cfg.BossKnockback ? Math.Clamp(cfg.NpcBossKnockbackScale, 0f, 0.1f) : 0f) : 1f);
			var launch = new NpcKnockbackMath.Launch(kb, angle, speed, velUnitsX < 0f ? -1 : 1, Math.Max(0f, cfg.NpcHitstunScale));
			if (launch.Speed <= 0f) return;
			npc.velocity = new Vector2(launch.X, launch.Y);
			var self = npc.GetGlobalNPC<NpcMeleeLaunch>();
			self._frames = npc.boss ? 0 : launch.Hitstun;
			self._flying = true;
			self._launchTick = Main.GameUpdateCount;
			npc.netUpdate = true;
		}

		public static void Apply(NPC npc, float damage, int angle, float bkb, float kbg, float setKb, int direction)
		{
			var cfg = HitBridgeConfig.Instance;
			var launch = NpcKnockbackMath.Calculate(damage, angle, bkb, kbg, setKb, npc.width, npc.height,
				npc.knockBackResist, npc.boss, npc.velocity.Y == 0f, direction, cfg.NpcReferencePercent,
				cfg.NpcWeightScale, cfg.NpcKnockbackScale, cfg.BossKnockback ? cfg.NpcBossKnockbackScale : 0f,
				cfg.NpcHitstunScale);
			if (!npc.active || npc.life <= 0 || launch.Speed <= 0f) return;
			npc.velocity = new Vector2(launch.X, launch.Y);
			// Boss AI is never suspended; immunity and scale zero leave every existing motion untouched.
			var self = npc.GetGlobalNPC<NpcMeleeLaunch>();
			self._frames = npc.boss ? 0 : launch.Hitstun;
			self._flying = true;
			self._launchTick = Main.GameUpdateCount;
			npc.netUpdate = true;
		}

		public override bool PreAI(NPC npc)
		{
			if (_frames <= 0) return true;
			_frames--;
			if (npc.boss || npc.knockBackResist <= 0f) { _frames = 0; return true; }
			float speed = npc.velocity.Length();
			if (speed > 0f)
				npc.velocity *= Math.Max(0f, speed - MeleeUnits.Px(KnockbackMath.MeleeDecayPerFrame)) / speed;
			// Host tile collision and gravity still run in NPC.Update, outside AI.
			return false;
		}

		public override void PostAI(NPC npc)
		{
			// Landing (after the launch tick) ends the flight; hitstun alone keeps InFighterLaunch true.
			if (_flying && Main.GameUpdateCount != _launchTick && npc.collideY && npc.velocity.Y >= 0f)
				_flying = false;
		}
	}
}
