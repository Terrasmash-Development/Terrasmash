// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.Engine
{
	// The native Versus AI only searches fighter slots. A detached player has no slot.
	// Keep dummy ownership and use the same processed pad ABI as a human opponent.
	internal static class TerrarianCpu
	{
		private static readonly MtbPad[] Inputs = new MtbPad[4];
		private static readonly TerrarianSeek Seek = new();

		internal static MtbPad[] Pads(Player p, EngineSession s)
		{
			var plan = TerrasmashSystem.Plan;
			if (plan?.Port0IsTerrarian != true || !plan.TerrarianPvp || !TerrarianDuel.Active ||
				CssMatchStart.TerrarianHeld || CssSystem.IsOpen || s.Mesh == null) return null;
			Array.Clear(Inputs);
			Seek.Sync(plan, s, s.Spawns); // oo7-match
			for (int i = 1; i < 4; i++)
			{
				if (!s.IsDummy(i) || TerrarianGrab.Owns(i)) continue;
				int port = s.OtherSpec(i).Port;
				if (port < 1 || port > 3) continue;
				var st = s.OtherStates[i];
				if (!CpuFocusRules.Acts(st.Exists, st.ActionState))
				{
					Seek.Forget(i); // oo7-life
					continue;
				}
				Vector2 from = EngineDriver.UnitsToWorld(st.PosX, st.PosY);
				bool player = TerrarianDuel.Allows(p, s, i, targeting: true);
				Vector2 to = p.Bottom;
				float best = player ? Vector2.DistanceSquared(from, to) : float.PositiveInfinity;
				// A teammate, or a CPU after P1's last life, still has the other fighters.
				for (int j = 1; j < 4; j++)
				{
					if (j == i || !s.IsPlanned(j)) continue;
					int other = s.OtherSpec(j).Port;
					if (other < 1 || other > 3 || (plan.Teams && plan.TeamOf[port] == plan.TeamOf[other])) continue;
					var enemy = s.OtherStates[j];
					if (DummyBody.Bodyless(in enemy)) continue;
					Vector2 pos = EngineDriver.UnitsToWorld(enemy.PosX, enemy.PosY);
					float distance = Vector2.DistanceSquared(pos, from);
					if (distance >= best) continue;
					player = false;
					best = distance;
					to = pos;
				}
				if (!float.IsFinite(best)) continue;
				Vector2 delta = to - from;
				int side = Math.Sign(delta.X);
				bool wall = Collision.SolidCollision(from + new Vector2(side * 22 - 5, -28), 10, 24);
				bool gap = st.Airborne == 0 && !Collision.SolidCollision(from + new Vector2(side * 36 - 6, 2), 12, 70, true);
				bool down = Seek.Step(i, delta.X, delta.Y);
				bool solidFloor = down && st.Airborne == 0 && Collision.SolidCollision(from + new Vector2(-6, 2), 12, 12);
				int exit = !solidFloor ? 0 : TerrarianCpuRules.Exit(
					n => !Collision.SolidCollision(from + new Vector2(n * 16 - 6, 2), 12, 40),   // a platform is a way down too
					n => Collision.SolidCollision(from + new Vector2(n * 16 - 5, -28), 10, 24), 24, side);
				var raw = TerrarianCpuRules.Decide(plan.CpuLevels[port], st.Frame + (uint)(7 * i), delta.X, delta.Y,
					st.Airborne != 0, st.JumpsUsed < st.MaxJumps, wall, gap, st.Facing, solidFloor, exit,
					st.ActionState == 252 || st.ActionState == 253, down);   // CliffCatch, CliffWait
				if (player && CpuFocusRules.AimsProjectile(st.CharKind) && AutoAimSystem.AimAtPlayer(s, i, p) && !wall && !gap &&
					st.Airborne == 0 && delta.X * st.Facing > 140 && best < 600 * 600 &&
					(st.Frame + (uint)i) % 75 == 0)
					raw = new Input.MeleePad { Buttons = Input.PadButton.B };
				if (player && TerrarianCpuRules.Shields(plan.CpuLevels[port], st.Frame + (uint)(11 * i),
					Threatens(p, from + new Vector2(0, -24)) && !HitBridge.Recovering(s, i, TerrarianCpuRules.ShieldLead), st.Airborne != 0, st.ShieldHealth,
					ShieldRule.IsRaised(st.Exists != 0, st.FighterKind, st.ActionState, st.ShieldHealth)))
					raw = TerrarianCpuRules.Shield;
				Inputs[i] = EnginePad.FromRaw(in raw);
			}
			return Inputs;
		}

		/// <summary>An attack of the Terrarian about to reach this place: his weapon in use close by, or a shot coming.</summary>
		private static bool Threatens(Player p, Vector2 at)
		{
			if (TerrarianGrab.Held) return false;
			var item = p.HeldItem;
			if (p.itemAnimation > 0 && item.damage > 0 && !item.noMelee &&
				Vector2.DistanceSquared(p.Center, at) < 110 * 110) return true;
			for (int k = 0; k < Main.maxProjectiles; k++)
			{
				var shot = Main.projectile[k];
				if (!shot.active || shot.owner != p.whoAmI || !shot.friendly || shot.damage <= 0) continue;
				Vector2 way = at - shot.Center;
				float distance = way.Length();
				if (distance < 48 + Math.Max(shot.width, shot.height) / 2f ||
					(distance < 220 && Vector2.Dot(way, shot.velocity) > .8f * distance * shot.velocity.Length() && shot.velocity != Vector2.Zero))
					return true;
			}
			return false;
		}
	}
}
