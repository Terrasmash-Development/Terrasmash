// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.DataStructures;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.Combat
{
	public sealed class TerrarianDuel : ModPlayer
	{
		private static uint _serial;
		private uint _life, _swing;
		private int _animation, _stun;
		private uint _lastSwingTick;
		private float _percent;
		private TerrasmashMatchPlan _plan;
		internal static bool Active => EngineDriver.CompanionsOnly && TerrasmashSystem.Plan?.Port0IsTerrarian == true
			&& (TerrarianStock.Active || (TerrasmashSystem.Plan.Mode == TerrasmashMode.Terrasmash
				&& ExperimentalConfig.Instance?.TerrarianPvpEnabled == true));

		internal static bool Allows(Player p, EngineSession s, int slot, bool targeting = false)
		{
			if (!Active || slot <= 0 || slot >= 4 || s == null || !s.LocalDetached || !s.IsPlanned(slot)
				|| p == null || TerrarianStock.Waiting || CssMatchStart.TerrarianHeld || CssSystem.IsOpen) return false;
			var plan = TerrasmashSystem.Plan;
			int port = s.OtherSpec(slot)?.Port ?? -1;
			if (port <= 0 || port >= 4 || plan.CharKinds[port] < 0 || plan.Kinds[0] != PortKind.Human) return false;
			bool participant = plan.Kinds[port] == PortKind.Human ? s.IsHuman(slot)
				: plan.Kinds[port] == PortKind.Cpu && s.IsDummy(slot);
			return TerrarianPvpPolicy.Allows(HitBridgeConfig.Instance?.EnableHitBridge == true,
				Main.netMode == NetmodeID.SinglePlayer && p.whoAmI == Main.myPlayer,
				p.GetModPlayer<MeleePlayer>().TerrarianSelected, p.active && !p.dead && p.statLife > 0, participant,
				plan.Teams && plan.TeamOf[0] == plan.TeamOf[port], plan.FriendlyFire, targeting);
		}

		internal uint Life
		{
			get
			{
				if (_life == 0 || _plan != TerrasmashSystem.Plan)
				{
					if (_life != 0) ResetLife();
					_plan = TerrasmashSystem.Plan;
					_life = ++_serial;
					_percent = 0;
					_stun = 0;
				}
				return _life;
			}
		}

		internal float Percent => _percent;
		private int _stunBuff;
		// Record both timers so an existing world effect survives a shorter duel.
		private Dictionary<int, (uint start, int duration, int previous)> _effects;
		private int Remaining(int buff)
		{
			int slot = Player.FindBuffIndex(buff);
			return slot < 0 ? 0 : Player.buffTime[slot];
		}

		private bool Applied(int buff, out int previous)
		{
			previous = 0;
			if (_effects == null || !_effects.TryGetValue(buff, out var value)) return false;
			uint elapsed = Main.GameUpdateCount - value.start;
			int left = Remaining(buff);
			// A refresh from the world takes precedence over the duel's timer.
			if (elapsed >= value.duration || left <= 0 || left > value.duration - elapsed + 1) return false;
			previous = Math.Max(0, value.previous - (int)elapsed);
			return true;
		}

		internal bool DamagingEffect => Applied(BuffID.OnFire, out _) || Applied(BuffID.ShadowFlame, out _) ||
			Applied(BuffID.CursedInferno, out _);
		internal void Effect(uint element, int kind, bool confusion)
		{
			int buff = confusion ? ModContent.BuffType<Stunned>() : NpcHitEffects.BuffFor(element, kind);
			if ((uint)buff >= Player.buffImmune.Length || Player.buffImmune[buff]) return;
			int duration = NpcStunHits.IsSleep(element) ? NpcHitEffects.SleepTicks(element, _percent) : NpcHitEffects.TicksFor(buff);
			int before = Remaining(buff);
			int original = Applied(buff, out int previous) ? previous : before;
			Player.AddBuff(buff, duration);
			int after = Remaining(buff);
			if (after <= before) return;
			_effects ??= new();
			_effects[buff] = (Main.GameUpdateCount, after, original);
			if (buff == ModContent.BuffType<Stunned>()) _stunBuff = buff;
		}

		public override void PostUpdate()
		{
			TerrarianGrab.Pin(Player);
			TerrarianGrab.Restrain(Player);
		}
		public override void PostUpdateRunSpeeds() => TerrarianGrab.Pin(Player);
		internal void ResetLife()
		{
			TerrarianGrab.Cancel();
			if (_effects != null)
			{
				foreach (int buff in _effects.Keys)
				{
					if (!Applied(buff, out int previous)) continue;
					if (previous == 0) Player.ClearBuff(buff);
					else
					{
						int slot = Player.FindBuffIndex(buff);
						Player.buffTime[slot] = Math.Min(previous, Player.buffTime[slot]);
					}
				}
				_effects.Clear();
			}
			_stunBuff = 0;
			_life = 0;
			_percent = 0;
			_stun = 0;
		}

		public override void OnRespawn() => ResetLife();

		public override void SetControls()
		{
			if (Player.whoAmI != Main.myPlayer) return;
			if (!Active || _plan != TerrasmashSystem.Plan)
			{
				if (_life != 0) ResetLife();
				if (!TerrarianStock.Waiting) return;
			}
			if (TerrarianGrab.Held) TerrarianGrab.EscapeInput(Player.controlJump);
			if (_stun <= 0 && !TerrarianStock.Waiting && !TerrarianGrab.Held &&
				(_stunBuff == 0 || !Player.HasBuff(_stunBuff))) return;
			if (_stun > 0) _stun--;
			if (TerrarianGrab.Held) Player.controlThrow = Player.controlTorch = Player.controlSmart = false;
			Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = Player.controlJump =
				Player.controlUseItem = Player.controlUseTile = Player.controlHook = Player.controlMount = false;
		}

		internal bool Hurt(in MtbHitbox h, int dir, bool dodgeable = true)
		{
			int hp = TerrarianPvpPolicy.Hp(h.Damage);
			if (hp == 0 || Player.immune) return false;
			bool grounded = Player.velocity.Y == 0;
			var reason = PlayerDeathReason.ByCustomReason(Terraria.Localization.NetworkText.FromLiteral(Player.name + " was knocked out."));
			TerrarianStock.Hitting = h.OwnerSlot;
			try { if (Player.Hurt(reason, hp, 0, dodgeable: dodgeable, knockback: 0) <= 0) return false; }
			finally { TerrarianStock.Hitting = 0; }
			if (Player.dead || Player.statLife <= 0 || _life == 0 || TerrarianStock.Waiting) return true;
			TerrarianStock.NoteAttacker(h.OwnerSlot);
			Player.immuneTime = TerrarianPvpPolicy.Immunity(0);
			_percent = Math.Min(999, _percent + h.Damage);
			float kb = KnockbackMath.Knockback(_percent, h.Damage, 100, h.BaseKb, h.KbGrowth, h.SetKb);
			var launch = new NpcKnockbackMath.Launch(kb, NpcKnockbackMath.Angle(h.KbAngle, kb, grounded),
				Math.Min(36f, MeleeUnits.Px(KnockbackMath.LaunchSpeed(kb))), dir, 1f);
			if (launch.Speed > 0)
			{
				Player.velocity = new Vector2(launch.X, launch.Y);
				_stun = Math.Clamp(launch.Hitstun, 0, 60);
				Player.immuneTime = TerrarianPvpPolicy.Immunity(_stun);
			}
			return true;
		}

		public override void MeleeEffects(Item item, Rectangle hitbox)
		{
			if (!Active || TerrarianGrab.Held || TerrarianStock.Waiting || item.noMelee || item.damage <= 0 || Player.itemAnimation <= 0 || !HitBridge.OwnsCompanions(Player)) return;
			uint tick = Main.GameUpdateCount;
			if (_swing == 0 || tick - _lastSwingTick > 1 || (tick != _lastSwingTick && Player.itemAnimation >= _animation))
				_swing = ++_serial;
			_lastSwingTick = tick;
			_animation = Player.itemAnimation;
			HitBridgeDummies.PlayerAttack(Player, hitbox, Player.GetWeaponDamage(item), item.knockBack, _swing, null);
		}
	}

	public static partial class HitBridge
	{
		private static void ResolvePlayerAttacks()
		{
			if (TerrarianDuel.Active)
				for (int v = 1; v < HitVictimSet.Victims; v++)
				{
					var id = _victims.Brains[v].LastQueued;
					if (id.Kind != HitBridgeLogic.KindTerrarian || _fates[v] is not
						(HitTickBrain.Fate.Applied or HitTickBrain.Fate.ShieldHit or HitTickBrain.Fate.Shielded or HitTickBrain.Fate.Countered)) continue;
					if (_fates[v] == HitTickBrain.Fate.Applied && !HitVictimSet.IsPartner(v))
						Terrasmash.TerrarianStock.NotePlayerStrike(v);
					if ((uint)id.Index >= Main.maxProjectiles) continue;
					var shot = Main.projectile[id.Index];
					if (shot.active && shot.owner == Main.myPlayer && shot.aiStyle == ProjAIStyleID.Explosive && shot.timeLeft > 3
						&& shot.TryGetGlobalProjectile(out HitBridgeProjectile bomb) && bomb.Serial == id.Serial)
						shot.timeLeft = 3;   // a rocket or a grenade goes off on contact, as on an enemy
					else if (shot.active && shot.aiStyle != ProjAIStyleID.Explosive && shot.owner == Main.myPlayer && !shot.minion && !shot.sentry && shot.penetrate > 0
						&& shot.TryGetGlobalProjectile(out HitBridgeProjectile src) && src.Serial == id.Serial && --shot.penetrate == 0)
						shot.Kill();
				}
		}

		private static void TryStrikePlayer(Player p, EngineSession s, in MtbHitbox h)
		{
			bool grab = (h.Flags & HitBridgeNative.HbCatch) != 0;
			if (TerrarianGrab.Held || p.immune || !TerrarianDuel.Allows(p, s, h.OwnerSlot) ||
				(!grab && ((h.Flags & HitBridgeNative.HbFighters) == 0 ||
				(h.Flags & (HitBridgeNative.HbInert | HitBridgeNative.HbGrabOnly)) != 0)) ||
				(h.Flags & (p.velocity.Y == 0 ? HitBridgeNative.HbGrounded : HitBridgeNative.HbAerial)) == 0) return;
			var key = ActKeyOf(in h);
			if (!_acts.TryGetValue(key, out ActHits hits)) _acts[key] = hits = new ActHits();
			hits.LastSeenStep = _steps;
			var duel = p.GetModPlayer<TerrarianDuel>();
			uint life = duel.Life;
			if (hits.PlayerLife == life) return;
			Vector2 a = EngineDriver.UnitsToWorld(h.PrevX, h.PrevY);
			Vector2 b = EngineDriver.UnitsToWorld(h.PosX, h.PosY);
			float r = h.Radius * Px;
			// Fighters push each other apart and the Terrarian is not pushed: standing inside the fighter he is between its body and the hand.
			if (!(SegRectDist2(a, b, p.Hitbox) <= r * r) && !(grab && h.OwnerKind == HitBridgeNative.OwnerFighter &&
				TryOwnerPosition(s, h.OwnerSlot, out float bodyX, out float bodyY, (h.Flags & HitBridgeNative.HbSub) != 0) &&
				Math.Abs(EngineDriver.UnitsToWorld(bodyX, bodyY).X - p.Center.X) <= p.width &&
				SegRectDist2(new Vector2(EngineDriver.UnitsToWorld(bodyX, bodyY).X, b.Y), b, p.Hitbox) <= r * r)) return;
			bool confusion = TryOwnerMotion(s, h.OwnerSlot, out int fighter, out int motion)
				&& NpcStunHits.IsConfusion(h.OwnerKind, fighter, motion, h.Element);
			if (confusion || NpcStunHits.IsSleep(h.Element))
			{
				duel.Effect(h.Element, -1, confusion);
				hits.PlayerLife = life;
				return;
			}
			if (grab)
			{
				if (TerrarianGrab.Catch(p, s, in h)) hits.PlayerLife = life;
				return;
			}
			float origin = b.X;
			if (h.OwnerKind == HitBridgeNative.OwnerFighter && TryOwnerPosition(s, h.OwnerSlot, out float x, out float y, (h.Flags & HitBridgeNative.HbSub) != 0))
				origin = EngineDriver.UnitsToWorld(x, y).X;
			int dir = p.Center.X < origin ? -1 : 1;
			if (h.OwnerKind == HitBridgeNative.OwnerItem && TryItem(s, h.ItemUid, out var it))
				dir = NpcLaunchDirection.FromItem(origin, it.VelX, ItemDirThreshold(), p.Center.X);
			if (duel.Hurt(in h, dir))
			{
				hits.PlayerLife = life;
				if (!TerrarianStock.Waiting && duel.Life == life && !p.dead)
					duel.Effect(h.Element, h.Element == NpcHitEffects.ElementFire ? ItemKindOf(s, in h) : -1, false);
			}
		}
	}

	public static partial class HitBridgeDummies
	{
		/// <summary>While he is held only the shots that had already left act: not his weapon, his summons or anything born during the hold.</summary>
		internal static bool HeldBack(Projectile shot, HitBridgeProjectile source)
			=> TerrarianGrab.Held && (TerrarianGrab.BornHeld(source.Serial) || shot.minion || shot.sentry || ProjectileID.Sets.MinionShot[shot.type] ||
				ProjectileID.Sets.SentryShot[shot.type] || TerrarianGrab.InHand(Main.LocalPlayer, shot));

		internal static void PlayerShot(Projectile shot, HitBridgeProjectile source)
		{
			if (!TerrarianDuel.Active || source.Origin != InteractionPolicy.Origin.Terrarian || source.Reflected ||
				shot.owner != Main.myPlayer || shot.hostile || shot.trap || shot.damage <= 0 ||
				!shot.active || !HitBridge.OwnsCompanions(Main.LocalPlayer)) return;
			if (source.ReturnedBy > 0) { Return(shot, source); return; }
			if (HeldBack(shot, source)) return;
			if ((shot.minion || shot.sentry) && shot.numUpdates == -1) AssistSummon(shot, source.Serial);
			if (!shot.friendly || ProjectileLoader.CanDamage(shot) == false) return;
			PlayerAttack(Main.LocalPlayer, DamageHitbox(shot), shot.damage, shot.knockBack, source.Serial, shot);
		}

		/// <summary>A shot of his that a fighter reflected: it hits him once, as that fighter's attack.</summary>
		private static void Return(Projectile shot, HitBridgeProjectile source)
		{
			var p = Main.LocalPlayer;
			if (p.immune || TerrarianGrab.Held || !TerrarianDuel.Allows(p, EngineDriver.Session, source.ReturnedBy) ||
				!shot.Colliding(DamageHitbox(shot), p.Hitbox)) return;
			var hit = new MtbHitbox { OwnerSlot = source.ReturnedBy, Damage = source.ReflectedPercent, BaseKb = 10, KbGrowth = 50, KbAngle = 361 };
			p.GetModPlayer<TerrarianDuel>().Hurt(in hit, shot.velocity.X < 0 ? -1 : 1);
			shot.Kill();
		}

		// Vanilla minions only scan Main.npc. Give a single visible enemy fighter a periodic
		// ranged attack (once per tick: numUpdates is -1 in the last update of the tick) when the summon has no NPC orders. No fake NPC, global target or world bullet.
		private static void AssistSummon(Projectile shot, uint serial)
		{
			var p = Main.LocalPlayer;
			var s = EngineDriver.Session;
			if (shot.ModProjectile != null || p.HasMinionAttackTargetNPC || (Main.GameUpdateCount + serial) % 45 != 0 ||
				RefreshBodies(s) == 0) return;
			float best = 480 * 480;
			int target = -1;
			Vector2 to = default;
			for (int v = 1; v < _bodies.Length; v++)
			{
				var b = _bodies[v];
				if (!b.Live || !TerrarianDuel.Allows(p, s, HitVictimSet.SlotOf(v), true)) continue;
				Vector2 at = BoxRect(b).Center.ToVector2();
				float d = Vector2.DistanceSquared(at, shot.Center);
				if (d >= best || !Collision.CanHitLine(shot.Center, 1, 1, at, 1, 1)) continue;
				target = v;
				best = d;
				to = at;
			}
			if (target < 0) return;
			for (int i = 0; i < Main.maxNPCs; i++)
				if (Main.npc[i].CanBeChasedBy(shot) && Vector2.DistanceSquared(Main.npc[i].Center, shot.Center) < best) return;
			PlayerAttack(p, default, shot.damage, shot.knockBack, serial, shot, target);
			for (int i = 1; i <= 16; i++)
				Dust.NewDustPerfect(Vector2.Lerp(shot.Center, to, i / 16f), DustID.MagicMirror, Vector2.Zero).noGravity = true;
		}

		internal static void PlayerAttack(Player p, Rectangle hitbox, int damage, float kb, uint serial, Projectile shot, int summonTarget = -1)
		{
			var s = EngineDriver.Session;
			if (damage <= 0 || RefreshBodies(s) == 0) return;
			int index = shot?.whoAmI ?? -1;
			int window = shot == null || shot.penetrate == 1 ? int.MaxValue :
				shot.usesLocalNPCImmunity ? (shot.localNPCHitCooldown == -1 ? int.MaxValue : Math.Max(1, shot.localNPCHitCooldown))
				: shot.usesIDStaticNPCImmunity ? Math.Max(1, shot.idStaticNPCHitCooldown) : 12;
			var id = new HitSourceId(HitBridgeLogic.KindTerrarian, index, serial, 0);
			var cfg = HitBridgeConfig.Instance;
			for (int v = 1; v < _bodies.Length; v++)
			{
				var b = _bodies[v];
				int slot = HitVictimSet.SlotOf(v);
				if (!b.Live || !TerrarianDuel.Allows(p, s, slot)) continue;
				var box = BoxRect(b);
				if (shot != null && shot.TryGetGlobalProjectile(out HitBridgeProjectile turned) && (turned.DeflectedBy & (1 << slot)) != 0) continue;
				// As in Terraria, a sword, a spear or a whip does not reach through a wall.
				if ((shot == null || shot.ownerHitCheck) && !Collision.CanHit(p.position, p.width, p.height, box.TopLeft(), box.Width, box.Height)) continue;
				if (summonTarget >= 0 ? v != summonTarget : shot == null
					? !b.Touches(hitbox.X, hitbox.Y, hitbox.Width, hitbox.Height)
					: !shot.Colliding(hitbox, box)) continue;
				var req = Request(s, slot, s.State.Frame, cfg, damage, HitBridgeLogic.KindProjectile,
					shot == null ? HitBridgeNative.HiContact : HitBridgeNative.HiProjectile, index, serial,
					p.direction, shot?.Center ?? p.Center, shot?.velocity ?? Vector2.Zero, b);
				req.Percent = cfg.Percent(damage, balanceEnemyHit: false);
				if (HitBridge.OfferTo(v, id, req, kb, damage, window, cfg) && shot?.penetrate == 1) break;
			}
		}
	}
}
