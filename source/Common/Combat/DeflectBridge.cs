// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Task d2d-reflect, phase 2 (R18 the reflectors, the PSI Magnet decision, U13 Game &amp; Watch's bucket, U15 the counters), the
	/// host side of the MTB v2.47 seam (mtb.h "d2d-reflect (v2.47)", Native.Deflect.cs; TASK_REPORT.md "Fase 2").
	///
	/// Melee tests every projectile against a fighter's reflect bubble, then its absorb bubble, before its hurtboxes (ft/ftcoll.c:1833-
	/// 1879). A Terraria projectile is no Melee item, so the host does it: after every engine step it reads the human fighters' bubbles
	/// (<see cref="AfterEngineStep"/>); in each hostile projectile's PostAI -- before Terraria moves it and checks it against the
	/// player (Projectile.Update: AI, HandleMovement, Damage) -- the policy's class (DeflectPolicy, the curated table) and the engine's own
	/// sphere test (mtb_test_deflect) decide; then the host turns the projectile around (reflect) or removes it (absorb) and tells the
	/// engine (mtb_notify_deflect), which writes on the fighter what Melee writes, so Melee's own reaction runs in the next step: Fox's
	/// and Falco's SpecialLwHit, the reflector breaking on a projectile above its max, Ness's fixed heal (25 HP / 10 %), the bucket's
	/// charge. The casters' orbs (projectile NPCs) meet the same bubbles in their PostAI: a straight one is reflected (velocity reversed,
	/// then it strikes one enemy and dies), a homing one is absorbed. Counters need no host work beyond
	/// mtb_set_victim_feedback: Terraria's hits already reach the engine (HitBridge.OfferTo -> mtb_apply_hit), and a countered one comes
	/// back as HitTickBrain.Fate.Countered (spent, no recovery window).
	///
	/// R29: only human fighters' bubbles are read (slot 0, and P2-P4 when the plan says human). The contact mask
	/// (ContactFeedback.SyncSlots) may also list an authorized CPU so a strike confirm is accepted; this file still reads humans
	/// only, so reflect, absorb and the counter bubbles stay closed for a CPU. R19 (the shield gate) and R10 (the recovery window) are
	/// untouched: a deflected projectile never reaches Player.Hurt, so it is never offered, never spent, never opens a window.
	/// With a DLL older than v2.47 everything here stays off after one log line.
	/// </summary>
	public static class DeflectBridge
	{
		private const float Px = MeleeUnits.ToPixels;
		private const int Slots = HitBridgeLogic.MaxSlots;

		private static readonly MtbDeflectState[] _bubble = new MtbDeflectState[Slots];
		private static bool _any;
		private static bool _warned;
		private static uint _seq;
		private static uint _feedbackSent = uint.MaxValue;
		private static EngineSession _feedbackSession;
		private static int _feedbackSpawns = -1;
		private static readonly HashSet<string> _once = new();

		/// <summary>Counters for the log line.</summary>
		public static int Reflected, Broken, Absorbed, Refused;

		/// <summary>True when the DLL has the v2.47 exports (binds once; one log line when it lacks them).</summary>
		public static bool Active(Action<string> log)
		{
			if (DeflectNative.Available)
				return true;
			if (!MeleeCore.IsLoaded)
				return false;
			if (DeflectNative.TryBind())
			{
				log?.Invoke($"[deflect] on: {MeleeCore.LoadedPath} has the MTB v2.47 reflect / absorb / counter exports");
				return true;
			}
			if (!_warned)
			{
				_warned = true;
				log?.Invoke($"[deflect] off: {DeflectNative.Why}. Reflectors, the PSI Magnet, Game & Watch's bucket and the counters ignore " +
				            "Terraria until a v2.47 melee_core.dll is installed.");
			}
			return false;
		}

		/// <summary>A new world or a mod reload: no bubbles, the engine's flags will be sent again.</summary>
		public static void Reset()
		{
			Array.Clear(_bubble, 0, _bubble.Length);
			_any = false;
			_feedbackSent = uint.MaxValue;
			_feedbackSession = null;
			_feedbackSpawns = -1;
			Reflected = Broken = Absorbed = Refused = 0;
		}

		/// <summary>The bridge lost the player: nothing is deflected until it owns one again.</summary>
		public static void Disown()
		{
			if (_any)
				Array.Clear(_bubble, 0, _bubble.Length);
			_any = false;
		}

		/// <summary>
		/// From HitBridge.AfterEngineStep while the bridge owns the player or its companions: declares the human slots (unless the
		/// contact seam just did: <paramref name="slotsSynced"/>) and the counter flag to the engine, and reads the human fighters'
		/// reflect / absorb bubbles for the projectiles of the coming Terraria tick.
		/// </summary>
		public static void AfterEngineStep(EngineSession s, HitBridgeConfig cfg, Action<string> log, bool slotsSynced = false)
		{
			_any = false;
			if (s == null || cfg == null || !Active(log))
				return;
			if (!slotsSynced)
			{
				if (!ContactSeamNative.Available)
					ContactSeamNative.TryBind();   // the same human mask serves the contact, grab, swallow and deflect seams
				ContactFeedback.SyncSlots(s, log);
			}
			uint want = cfg.EnableCounters ? DeflectNative.FeedbackCounter : 0u;
			if (want != _feedbackSent || !ReferenceEquals(_feedbackSession, s) || _feedbackSpawns != s.Spawns)
			{
				int rc = DeflectNative.SetVictimFeedback(want);
				if (rc < 0)
					LogOnce(log, $"mtb_set_victim_feedback({want}): {DeflectNative.Describe(rc)}");
				_feedbackSent = want;
				_feedbackSession = s;
				_feedbackSpawns = s.Spawns;
			}
			uint keep = (cfg.EnableReflectors ? DeflectNative.FlagReflect : 0u) | (cfg.EnableAbsorbers ? DeflectNative.FlagAbsorb : 0u);
			for (int slot = 0; slot < Slots; slot++)
			{
				_bubble[slot] = default;
				if (keep == 0u || !(IsHuman(s, slot) || (TerrarianDuel.Active && s.IsDummy(slot))) || DeflectNative.Read(slot, out MtbDeflectState st) != 0)
					continue;
				st.Flags &= keep | ~(DeflectNative.FlagReflect | DeflectNative.FlagAbsorb);
				if ((st.Flags & (DeflectNative.FlagReflect | DeflectNative.FlagAbsorb)) == 0u)
					continue;
				_bubble[slot] = st;
				_any = true;
			}
		}

		/// <summary>R29: slot 0 is the local player (human); P2-P4 only when the match plan says human (never a CPU, never the phantom).</summary>
		private static bool IsHuman(EngineSession s, int slot) => slot == 0 ? s.HasFighter && !s.LocalDetached : s.IsHuman(slot);

		/// <summary>d2d-reflect: the victim slot's "countered" counter (MtbDeflectStats.Countered), 0 without the seam. HitVictimSet reads it.</summary>
		public static uint CounteredOf(int slot)
			=> DeflectNative.Available && DeflectNative.ReadStats(slot < 0 ? -1 : slot, out MtbDeflectStats st) == 0 ? st.Countered : 0u;

		/// <summary>From HitBridgeProjectile.PostAI (every update of every projectile; returns at once while no human bubble is up).</summary>
		public static void ProjectilePostAI(Projectile proj, HitBridgeProjectile g)
		{
			if (!_any || !proj.active || proj.damage <= 0)
				return;
			bool duel = !proj.hostile && proj.friendly && g.Origin == InteractionPolicy.Origin.Terrarian && !g.Reflected && g.ReturnedBy == 0 &&
				proj.owner == Main.myPlayer && TerrarianDuel.Active && !TerrarianGrab.InHand(Main.LocalPlayer, proj) &&
				!proj.trap && !HitBridgeDummies.HeldBack(proj, g) && ProjectileLoader.CanDamage(proj) != false;
			if (!proj.hostile && !duel)
				return;
			EngineSession s = EngineDriver.Session;
			Player p = Main.LocalPlayer;
			if (s?.Mesh == null || (!HitBridge.Owns(p) && !HitBridge.OwnsCompanions(p)))
				return;
			HitBridgeConfig cfg = HitBridgeConfig.Instance;
			DeflectPolicy.Deflect cls = duel ? DeflectFacts.ClassifyDuel(proj) : DeflectFacts.Classify(proj);
			if (cls == DeflectPolicy.Deflect.None)
				return;
			Vector2 c = proj.Center;
			float x0 = TileCollision.PxToUnitsX(c.X, s.Mesh.OriginPxX), y0 = TileCollision.PxToUnitsY(c.Y, s.Mesh.OriginPxY);
			float x1 = TileCollision.PxToUnitsX(c.X + proj.velocity.X, s.Mesh.OriginPxX), y1 = TileCollision.PxToUnitsY(c.Y + proj.velocity.Y, s.Mesh.OriginPxY);
			float r = DeflectPolicy.ProbeRadiusUnits(proj.width, proj.height, proj.scale, Px);
			for (int slot = 0; slot < Slots; slot++)
			{
				if ((g.DeflectedBy & (1 << slot)) != 0)
					continue;   // Melee's victim list: an item meets each fighter's bubble once
				if (duel ? !TerrarianDuel.Allows(p, s, slot) : !IsHuman(s, slot))
					continue;   // a CPU's bubble only answers the Terrarian's shots
				DeflectPolicy.Response resp = Judge(slot, cls, x0, y0, x1, y1, r, cfg);
				if (resp == DeflectPolicy.Response.None)
					continue;
				float percent = cfg.Percent(DeflectPolicy.TerrariaHitDamage(proj.damage, duel), balanceEnemyHit: !duel && HumanBalance.Applies(s, slot));
				if (!(percent > 0f))
					return;
				var d = new MtbDeflect
				{
					ApplyFrame = s.State.Frame, Slot = slot, Damage = percent, SrcX = x0, SrcY = y0, VelX = proj.velocity.X / Px, VelY = -proj.velocity.Y / Px,
					Kind = resp == DeflectPolicy.Response.Reflect ? DeflectNative.KindReflect : DeflectNative.KindAbsorb,
					Counts = resp == DeflectPolicy.Response.Absorb ? DeflectPolicy.AbsorbCounts(_bubble[slot].FighterKind) : 0u, VictimIndex = proj.whoAmI, VictimGen = g.Serial, Seq = ++_seq,
				};
				int rc = DeflectNative.Notify(ref d);
				if (rc < 0)
				{
					Refused++;
					LogOnce(Log, $"mtb_notify_deflect: {DeflectNative.Describe(rc)} (the projectile was left alone)");
					return;
				}
				if (resp == DeflectPolicy.Response.Absorb && rc != DeflectNative.Duplicate) HealMagnet(slot, g.Serial, false);
				g.DeflectedBy |= 1 << slot;
				string what = resp == DeflectPolicy.Response.Reflect ? ReflectProjectile(proj, g, in _bubble[slot], percent, duel) : AbsorbProjectile(proj);
				if (cfg.LogHits)
					Log($"[hit bridge] D: slot {slot} ({FighterName(_bubble[slot].FighterKind)}) {what} {proj.Name} (type {proj.type}, {percent:0.##} %)" +
					    (rc == DeflectNative.Duplicate ? " [duplicate notice]" : ""));
				return;
			}
		}

		/// <summary>From DeflectOrbNpc.PostAI: a caster's orb meeting a bubble is reflected or absorbed. A straight energy orb reflects
		/// before it absorbs (DeflectPolicy.Choose). Solar Flare is absorb-only.</summary>
		public static void OrbPostAI(NPC npc, DeflectOrbNpc g)
		{
			if (!_any || !npc.active || npc.friendly || npc.damage <= 0 || g == null)
				return;
			DeflectPolicy.Deflect cls = DeflectFacts.Classify(npc);
			if (cls == DeflectPolicy.Deflect.None)
				return;
			EngineSession s = EngineDriver.Session;
			Player p = Main.LocalPlayer;
			if (s?.Mesh == null || (!HitBridge.Owns(p) && !HitBridge.OwnsCompanions(p)))
				return;
			HitBridgeConfig cfg = HitBridgeConfig.Instance;
			Vector2 c = npc.Center;
			float x0 = TileCollision.PxToUnitsX(c.X, s.Mesh.OriginPxX), y0 = TileCollision.PxToUnitsY(c.Y, s.Mesh.OriginPxY);
			float x1 = TileCollision.PxToUnitsX(c.X + npc.velocity.X, s.Mesh.OriginPxX), y1 = TileCollision.PxToUnitsY(c.Y + npc.velocity.Y, s.Mesh.OriginPxY);
			float r = DeflectPolicy.ProbeRadiusUnits(npc.width, npc.height, 1f, Px);
			for (int slot = 0; slot < Slots; slot++)
			{
				if (!IsHuman(s, slot))
					continue;   // a CPU's bubble only answers the Terrarian's shots
				DeflectPolicy.Response resp = Judge(slot, cls, x0, y0, x1, y1, r, cfg);
				if (resp == DeflectPolicy.Response.None)
					continue;
				float percent = cfg.Percent(npc.damage, balanceEnemyHit: HumanBalance.Applies(s, slot));
				if (!(percent > 0f))
					return;
				var d = new MtbDeflect
				{
					ApplyFrame = s.State.Frame, Slot = slot, Damage = percent, SrcX = x0, SrcY = y0, VelX = npc.velocity.X / Px, VelY = -npc.velocity.Y / Px,
					Kind = resp == DeflectPolicy.Response.Reflect ? DeflectNative.KindReflect : DeflectNative.KindAbsorb,
					Counts = resp == DeflectPolicy.Response.Absorb ? DeflectPolicy.AbsorbCounts(_bubble[slot].FighterKind) : 0u,
					VictimIndex = 1000 + npc.whoAmI, VictimGen = ElementalNpcIdentity.GetSerial(npc), Seq = ++_seq,
				};
				int rc = DeflectNative.Notify(ref d);
				if (rc < 0)
				{
					Refused++;
					LogOnce(Log, $"mtb_notify_deflect: {DeflectNative.Describe(rc)} (the orb was left alone)");
					return;
				}
				if (resp == DeflectPolicy.Response.Absorb && rc != DeflectNative.Duplicate) HealMagnet(slot, d.VictimGen, true);
				string what = resp == DeflectPolicy.Response.Reflect ? ReflectOrb(npc, g, in _bubble[slot], percent) : AbsorbOrb(npc);
				if (cfg.LogHits)
					Log($"[hit bridge] D: slot {slot} ({FighterName(_bubble[slot].FighterKind)}) {what} {npc.TypeName} (NPC type {npc.type}, {percent:0.##} %)" +
					    (rc == DeflectNative.Duplicate ? " [duplicate notice]" : ""));
				return;
			}
		}

		/// <summary>g78: Melee's reflect on a projectile NPC. Above the reflector's max it is gone (the reflector breaks). Otherwise its
		/// velocity reverses and it becomes the fighter's: it no longer touches the fighter, and the first enemy it overlaps is struck
		/// once through the normal fighter-to-NPC conversion, then the orb dies the way a 1 HP projectile NPC dies when it is struck.
		/// Mewtwo's Confusion (KEEP_OWNER) only turns it; it stays the enemy's. NPCs have no owner field: the strike goes through
		/// StrikeNPC, which on a multiplayer client sends one packet and does not apply it locally (the server owns the NPC).</summary>
		private static string ReflectOrb(NPC npc, DeflectOrbNpc g, in MtbDeflectState b, float percent)
		{
			if (DeflectPolicy.ReflectBreaks(percent, b.ReflectMaxDamage))
			{
				npc.active = false;
				npc.netUpdate = true;
				Broken++;
				return $"broke its reflector (max {b.ReflectMaxDamage} %) on the orb";
			}
			DeflectPolicy.ReflectedVelocity(npc.velocity.X, npc.velocity.Y, b.ReflectSpeedMul, out float vx, out float vy);
			npc.velocity = new Vector2(vx, vy);
			npc.direction = -npc.direction;
			npc.spriteDirection = npc.direction;
			g.VelX = vx;
			g.VelY = vy;
			g.ReflectedSlot = b.Slot;
			bool keepOwner = (b.Flags & DeflectNative.FlagKeepOwner) != 0;
			if (keepOwner)
			{
				g.Turned = true;
				g.ScaledDamage = Math.Max(1, DeflectPolicy.ReflectedDamage(npc.damage, b.ReflectDamageMul));
				npc.damage = g.ScaledDamage;
			}
			else
			{
				g.Reflected = true;
				g.ReflectedPercent = DeflectPolicy.ReflectedPercent(percent, b.ReflectDamageMul);
				npc.friendly = true;
				npc.damage = 0;
			}
			npc.netUpdate = true;
			Reflected++;
			return keepOwner ? $"turned the orb back (x{b.ReflectSpeedMul:0.##} speed, still the enemy's, damage {npc.damage})"
			                 : $"reflected the orb (x{b.ReflectSpeedMul:0.##} speed, now yours)";
		}

		/// <summary>The absorb: the orb is simply gone (no death, no loot, no contact). Same as before g78.</summary>
		private static string AbsorbOrb(NPC npc)
		{
			npc.active = false;
			npc.netUpdate = true;
			Absorbed++;
			return "absorbed the orb";
		}

		/// <summary>After the reflect: put the reversed velocity back (the orb's own AI may have written it), and strike one enemy.</summary>
		public static void SustainReflectedOrb(NPC npc, DeflectOrbNpc g)
		{
			if (npc == null || g == null || !npc.active)
				return;
			npc.friendly = true;
			npc.damage = 0;
			npc.velocity = new Vector2(g.VelX, g.VelY);
			npc.netUpdate = true;
			if (g.Spent)
			{
				KillReflectedOrb(npc);
				return;
			}
			HitBridgeConfig cfg = HitBridgeConfig.Instance;
			if (cfg == null)
				return;
			NPC victim = ReflectedOrbVictim(npc);
			if (victim == null)
				return;
			int damage = NpcDamageProfile.NormalizedDamage(victim, g.ReflectedPercent, cfg, true);
			if (damage <= 0 || !DeflectPolicy.SpendOnce(ref g.Spent))
				return;
			int dir = victim.Center.X >= npc.Center.X ? 1 : -1;
			NpcDamageProfile.Strike(victim, g.ReflectedPercent, dir);
			KillReflectedOrb(npc);
		}

		/// <summary>Confusion: the orb stays hostile, but the reversed velocity and the scaled damage survive its AI.</summary>
		public static void SustainTurnedOrb(NPC npc, DeflectOrbNpc g)
		{
			if (npc == null || g == null || !npc.active)
				return;
			npc.velocity = new Vector2(g.VelX, g.VelY);
			npc.damage = Math.Max(1, g.ScaledDamage);
			npc.netUpdate = true;
		}

		private static NPC ReflectedOrbVictim(NPC orb)
		{
			Rectangle box = orb.getRect();
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC target = Main.npc[i];
				if (target == null || !target.active || target.whoAmI == orb.whoAmI)
					continue;
				if (target.friendly || target.townNPC || target.dontTakeDamage || target.immortal)
					continue;
				if (target.type == NPCID.TargetDummy || DeflectFacts.IsProjectileNpc(target))
					continue;
				if (NpcDamageProfile.TypeFlag(NPCID.Sets.CountsAsCritter, target.type) || NpcGrab.IsHeld(target.whoAmI))
					continue;
				if (box.Intersects(target.getRect()))
					return target;
			}
			return null;
		}

		/// <summary>Die the way vanilla kills a struck 1 HP projectile NPC. A client only sends the strike (the server applies it once);
		/// active = false hides it here so the reflect does not leave a ghost on this side. Hearts stay off: it is friendly and, for the
		/// projectile-NPC set, HostileHeartPolicy already refuses the death.</summary>
		private static void KillReflectedOrb(NPC npc)
		{
			if (!npc.active)
				return;
			int damage = Math.Max(npc.life, 1);
			NPC.HitModifiers mods = npc.GetIncomingStrikeModifiers(DamageClass.Default, npc.direction);
			NPC.HitInfo info = mods.ToHitInfo(damage, false, 0f, damageVariation: false);
			info.Damage = damage;
			info.HideCombatText = true;
			npc.StrikeNPC(info);
			if (npc.active)
			{
				npc.life = 0;
				npc.active = false;
				npc.netUpdate = true;
			}
		}

		/// <summary>The policy and the engine's own test for one human fighter's bubbles (none when its bubbles are down).</summary>
		private static DeflectPolicy.Response Judge(int slot, DeflectPolicy.Deflect cls, float x0, float y0, float x1, float y1, float r, HitBridgeConfig cfg)
		{
			ref MtbDeflectState b = ref _bubble[slot];
			bool canReflect = (b.Flags & DeflectNative.FlagReflect) != 0 && (cls & DeflectPolicy.Deflect.Reflect) != 0
			                  && DeflectPolicy.NearBubble(b.ReflectX, b.ReflectY, b.ReflectSize, b.ScaleY, x0, y0, x1, y1, r);
			bool canAbsorb = (b.Flags & DeflectNative.FlagAbsorb) != 0 && (cls & DeflectPolicy.Deflect.Absorb) != 0
			                 && DeflectPolicy.NearBubble(b.AbsorbX, b.AbsorbY, b.AbsorbSize, b.ScaleY, x0, y0, x1, y1, r);
			if (!canReflect && !canAbsorb)
				return DeflectPolicy.Response.None;
			if (DeflectNative.Test(slot, x0, y0, x1, y1, r, out uint hit) != 0)
				return DeflectPolicy.Response.None;
			return DeflectPolicy.Choose(cls, canReflect && (hit & DeflectNative.FlagReflect) != 0, canAbsorb && (hit & DeflectNative.FlagAbsorb) != 0,
			                            cfg.EnableReflectors, cfg.EnableAbsorbers);
		}

		/// <summary>
		/// The reflect, as Melee does it to an item (ftColl_80077464, Item_80269F14, it_80273030): above the reflector's max it is not
		/// reflected (the item "dealt damage" and is gone; the engine breaks the reflector); else it turns around at the reflector's speed,
		/// lives half its birth life (taken at its first AI, after the shooter's own adjustments: review R1), and becomes the human's:
		/// friendly, the local player's, marked Reflected (TerrariaLockout lets it hit NPCs: review R1), its damage normalized per target
		/// from reflected Melee percent, through the normal fighter-to-NPC conversion, and it hits ONE
		/// enemy (penetrate 1: Melee's reflected item hits once, review R1). Mewtwo's Confusion (KEEP_OWNER) only turns it: it stays the
		/// enemy's, x the multiplier (Item_80269F14 scales it whatever the owner).
		/// </summary>
		private static string ReflectProjectile(Projectile proj, HitBridgeProjectile g, in MtbDeflectState b, float percent, bool duel)
		{
			if (DeflectPolicy.ReflectBreaks(percent, b.ReflectMaxDamage))
			{
				proj.active = false;
				proj.netUpdate = true;
				Broken++;
				return $"broke its reflector (max {b.ReflectMaxDamage} %) on";
			}
			DeflectPolicy.ReflectedVelocity(proj.velocity.X, proj.velocity.Y, b.ReflectSpeedMul, out float vx, out float vy);
			proj.velocity = new Vector2(vx, vy);
			proj.direction = -proj.direction;
			proj.timeLeft = DeflectPolicy.ReflectedTimeLeft(g.SpawnTimeLeft, proj.timeLeft);
			bool keepOwner = (b.Flags & DeflectNative.FlagKeepOwner) != 0;
			if (keepOwner)
				proj.damage = Math.Max(1, DeflectPolicy.ReflectedDamage(proj.damage, b.ReflectDamageMul));
			else if (duel)
			{
				// The fighter's now: it can only hit the Terrarian who shot it (HitBridgeDummies.PlayerShot).
				g.ReflectedPercent = DeflectPolicy.ReflectedPercent(percent, b.ReflectDamageMul);
				g.ReturnedBy = b.Slot;
				proj.friendly = false;
				proj.penetrate = 1;
			}
			else
			{
				g.ReflectedPercent = DeflectPolicy.ReflectedPercent(percent, b.ReflectDamageMul);
				g.ReflectedSlot = b.Slot;
				proj.damage = 1; // actual damage depends on the target, in ModifyHitNPC
				proj.hostile = false;
				proj.friendly = true;
				proj.trap = false;
				proj.owner = Main.myPlayer;
				proj.DamageType = DamageClass.Default;
				proj.CritChance = 0;
				proj.penetrate = 1;
				g.Reflected = true;
			}
			proj.netUpdate = true;
			Reflected++;
			return keepOwner ? $"turned back (x{b.ReflectSpeedMul:0.##} speed, still the enemy's, damage {proj.damage})"
			                 : $"reflected (x{b.ReflectSpeedMul:0.##} speed, now yours, damage {proj.damage})";
		}

		/// <summary>The absorb: the projectile is simply gone (no Kill: some explode or split when they die); the engine does the rest.</summary>
		private static string AbsorbProjectile(Projectile proj)
		{
			proj.active = false;
			proj.netUpdate = true;
			Absorbed++;
			return "absorbed";
		}

		/// <summary>
		/// Row 108: Ness's fixed heal per absorption (DeflectPolicy.MagnetHealHp / MagnetHealPercent; the mode picks one and caps it).
		/// The notice carried counts 0 (DeflectPolicy.AbsorbCounts), so Melee's own reaction runs but its damage-based heal (x1A44 x 2)
		/// is 0; the heal goes through d2c's heal lane (mtb_queue_heal), whose v2.47 contract accepts only the Kirby / Yoshi source types:
		/// the Kirby type with a receipt key of its own (high byte 3 for a projectile, 4 for an orb; the swallows use 1 and 2), one heal
		/// per projectile. No ABI change.
		/// </summary>
		private static void HealMagnet(int slot, uint serial, bool orb)
		{
			if (_bubble[slot].FighterKind != 8 || !SwallowSeamNative.TryBind()
			    || MeleeHealingNative.Read(slot, 0, out var hs) != 0 || hs.Alive == 0) return;
			var q = new MtbHealRequest
			{
				Generation = hs.Generation, Frame = hs.Frame, Slot = slot, Life = hs.Life,
				SourceLo = serial, SourceHi = orb ? 4u << 24 : 3u << 24,
				SourceType = SwallowSeamNative.HealSourceKirby,
				AmountStamina = DeflectPolicy.MagnetHealHp, AmountPercent = DeflectPolicy.MagnetHealPercent,
			};
			int rc = SwallowSeamNative.QueueHeal(ref q);
			if (rc < 0) LogOnce(Log, $"PSI Magnet heal refused: {rc}");
		}

		private static string FighterName(int fighterKind) => fighterKind switch
		{
			0 => "Mario", 1 => "Fox", 8 => "Ness", 9 => "Peach", 16 => "Mewtwo", 18 => "Marth", 19 => "Zelda", 21 => "Dr. Mario",
			22 => "Falco", 24 => "Game & Watch", 26 => "Roy", _ => "kind " + fighterKind,
		};

		private static void LogOnce(Action<string> log, string what)
		{
			if (_once.Add(what))
				log?.Invoke("[deflect] " + what + " (logged once)");
		}

		private static void Log(string msg) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(msg);
	}

	/// <summary>The casters' orbs (NPCID.Sets.ProjectileNPC) meet the reflect and absorb bubbles in their PostAI (d2d-reflect, g78).</summary>
	public class DeflectOrbNpc : GlobalNPC
	{
		public override bool InstancePerEntity => true;

		public bool Reflected, Turned, Spent;
		public float ReflectedPercent, VelX, VelY;
		public int ReflectedSlot = -1, ScaledDamage;

		public override void OnSpawn(NPC npc, IEntitySource source)
		{
			Reflected = Turned = Spent = false;
			ReflectedPercent = VelX = VelY = 0f;
			ReflectedSlot = -1;
			ScaledDamage = 0;
		}

		public static bool IsReflected(NPC npc) => npc != null && npc.TryGetGlobalNPC(out DeflectOrbNpc g) && g.Reflected;

		public override void PostAI(NPC npc)
		{
			if (Turned)
			{
				DeflectBridge.SustainTurnedOrb(npc, this);
				return;
			}
			if (!Reflected)
				DeflectBridge.OrbPostAI(npc, this);
			if (Reflected)
				DeflectBridge.SustainReflectedOrb(npc, this);
		}
	}
}
