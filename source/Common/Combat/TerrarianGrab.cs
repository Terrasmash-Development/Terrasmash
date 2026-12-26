// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.Combat
{
	// The current native seam has VictimNpc only. A catch capsule can still hold
	// the actual player. Never allocate an NPC, impersonate a human or borrow P1.
	internal static class TerrarianGrab
	{
		private static readonly TerrarianHold Hold = new();
		private static EngineSession _session;
		private static int _spawn, _sub;
		private static uint _life;
		private static Vector2 _feet;
		private static bool _jump;
		private static uint _shots;
		/// <summary>True for a projectile born while he is held (an accessory's stars, a summon's shot).</summary>
		internal static bool BornHeld(uint serial) => Held && serial > _shots;
		internal static bool Held => Hold.Slot > 0;
		internal static bool Owns(int slot) => Held && Hold.Slot == slot;
		internal static void Cancel() { Hold.Clear(); _session = null; }

		internal static bool Catch(Player p, EngineSession s, in MtbHitbox h)
		{
			int slot = h.OwnerSlot;
			int sub = (h.Flags & HitBridgeNative.HbSub) != 0 ? 1 : 0;
			if (Held || p.immune || p.tongued || p.shimmering || h.OwnerKind != HitBridgeNative.OwnerFighter ||
				NpcGrab.HoldsVictimSub(slot, sub) || !TerrarianDuel.Allows(p, s, slot)) return false;
			if (GrabSeamNative.Available && GrabSeamNative.ReadGrabSub(slot, sub, out var grab) == 0 &&
				(grab.Held != 0 || grab.Grabbing != 0 || (grab.CatchArmed != 0 &&
					(grab.CatchKind & NpcGrabPolicy.CatchKindsServed) == 0))) return false;
			uint life = p.GetModPlayer<TerrarianDuel>().Life;   // a new match clears the old life (and its hold) first
			if (!Hold.Begin(slot)) return false;
			_session = s;
			_spawn = s.Spawns;
			_sub = sub;
			_life = life;
			_feet = p.Bottom;
			_jump = p.controlJump;
			_shots = HitBridgeProjectile.LastSerial;
			p.RemoveAllGrapplingHooks();
			if (p.mount.Active) p.mount.Dismount(p);
			p.itemAnimation = p.itemTime = p.reuseDelay = 0;
			for (int i = 0; i < Main.maxProjectiles; i++)
			{
				var shot = Main.projectile[i];
				if (shot.active && shot.owner == p.whoAmI && InHand(p, shot)) shot.Kill();
			}
			Pin(p);
			Restrain(p);
			return true;
		}

		internal static void Pin(Player p)
		{
			if (!Held || p.whoAmI != Main.myPlayer) return;
			if (!TerrarianDuel.Active || _session != EngineDriver.Session || p.dead) { Cancel(); return; }
			p.Bottom = _feet;
			p.velocity = Vector2.Zero;
			p.fallStart = (int)(p.position.Y / 16);
		}

		/// <summary>A weapon still attached to him (a swing, a spear, a channelled beam), not a shot that already left.</summary>
		internal static bool InHand(Player p, Projectile shot) => shot.ownerHitCheck || p.heldProj == shot.whoAmI;

		/// <summary>
		/// While he is held he can only struggle. Player.Update runs the quick keys (heal, mana, buffs, mount, equipment loadout) and the
		/// double taps of the armour sets before SetControls: these flags, read at the start of the next update and cleared
		/// by its ResetEffects, refuse them.
		/// </summary>
		internal static void Restrain(Player p)
		{
			if (!Held || p.whoAmI != Main.myPlayer) return;
			p.cursed = p.noItems = true;
			p.channel = false;
			Main.playerInventory = false;
			p.itemTime = 2;
			Array.Clear(p.doubleTapCardinalTimer);
		}

		internal static void EscapeInput(bool jump)
		{
			if (jump && !_jump) Hold.Struggle();
			_jump = jump;
		}

		internal static void Step(Player p, EngineSession s)
		{
			if (!Held) return;
			int slot = Hold.Slot;
			var duel = p.GetModPlayer<TerrarianDuel>();
			if (_session != s || _spawn != s.Spawns || !TerrarianDuel.Allows(p, s, slot) ||
				duel.Life != _life || p.shimmering || p.tongued || NpcGrab.HoldsVictimSub(slot, _sub))
			{ Cancel(); return; }
			var st = s.OtherStates[slot];
			if (_sub != 0 && NativeNana.ReadStateSub(slot, _sub, out st) != 0) { Cancel(); return; }
			if (DummyBody.Bodyless(in st) || !TerrarianPvpPolicy.CanHold(st.ActionState))
			{ Cancel(); return; }
			int dir = st.Facing < 0 ? -1 : 1;
			Vector2 feet = EngineDriver.UnitsToWorld(st.PosX, st.PosY) + new Vector2(24 * dir, -3);
			if (Vector2.DistanceSquared(feet, _feet) > 120 * 120) { Cancel(); return; }
			// A step or a wall in front of the fighter: he stays where he was caught.
			if (Collision.SolidCollision(feet - new Vector2(p.width / 2f, p.height), p.width, p.height)) feet = _feet;
			_feet = feet;
			Pin(p);
			var pad = s.OtherPads[slot];
			bool cpu = s.IsDummy(slot);
			var action = Hold.Step(cpu, Math.Abs(pad.StickX) > .6f || Math.Abs(pad.StickY) > .6f,
				(pad.Buttons & (uint)PadButton.A) != 0);
			if (action == TerrarianHold.Action.Wait) return;
			if (action == TerrarianHold.Action.Release)
			{
				Cancel();
				p.immune = true;   // free for a moment: another fighter does not catch him in the same step
				p.immuneTime = Math.Max(p.immuneTime, TerrarianPvpPolicy.Immunity(0));
				return;
			}
			bool toss = action == TerrarianHold.Action.Throw;
			if (toss)
			{
				if (!cpu && Math.Abs(pad.StickX) > .6f) dir = Math.Sign(pad.StickX);
				Cancel();
				p.immune = false;   // the recovery of the last hit of the hold does not refuse the throw
				p.immuneTime = 0;
			}
			var hit = new MtbHitbox { OwnerSlot = slot, Damage = toss ? 9 : 2, BaseKb = toss ? 58u : 0,
				KbGrowth = toss ? 95u : 0, KbAngle = !cpu && pad.StickY > .6f ? 83 : !cpu && pad.StickY < -.6f ? 25 : 43 };
			if (duel.Hurt(in hit, dir, dodgeable: false) && !toss && duel.Life == _life) p.immuneTime = 4;
		}
	}
}
