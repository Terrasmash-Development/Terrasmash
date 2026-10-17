// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Terraria;
using Terraria.ID;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>Incoming reaction policy only; damage, shielding, immunity and deduplication belong to the existing bridge.</summary>
	public static class IncomingHitReactions
	{
		// Explicit vanilla archetypes: never infer humanoid status from dimensions, sprite shape or a mod's AI style.
		public static bool VanillaHumanoid(int type) => type > 0 && type < NPCID.Count
			&& (NPCID.Sets.Zombies[type] || NPCID.Sets.Skeletons[type] || type is NPCID.Zombie or NPCID.Skeleton or NPCID.AngryBones
			or NPCID.DarkCaster or NPCID.Tim or NPCID.GoblinPeon or NPCID.GoblinThief or NPCID.GoblinWarrior
			or NPCID.GoblinSorcerer or NPCID.GoblinArcher or NPCID.ChaosElemental or NPCID.PossessedArmor
			or NPCID.Werewolf or NPCID.Clown or NPCID.PirateDeckhand or NPCID.PirateCorsair
			or NPCID.PirateDeadeye or NPCID.PirateCrossbower or NPCID.PirateCaptain or NPCID.RayGunner
			or NPCID.MartianEngineer or NPCID.MartianOfficer or NPCID.SkeletonArcher or NPCID.ArmoredSkeleton
			or NPCID.UndeadMiner or NPCID.UndeadViking or NPCID.ArmoredViking or NPCID.Mummy or NPCID.DarkMummy
			or NPCID.LightMummy or NPCID.BloodMummy or NPCID.Frankenstein or NPCID.Butcher or NPCID.Psycho
			or NPCID.DrManFly or NPCID.ThePossessed);

		public static bool Humanoid(int type, int rootType, HitBridgeConfig cfg)
		{
			if (cfg.NormalIncomingNpcTypes?.Contains(type) == true || cfg.NormalIncomingNpcTypes?.Contains(rootType) == true)
				return false;
			return cfg.LightIncomingNpcTypes?.Contains(type) == true || cfg.LightIncomingNpcTypes?.Contains(rootType) == true
				|| VanillaHumanoid(type) || VanillaHumanoid(rootType);
		}

		public static HitBridgeLogic.IncomingReaction ForNpc(NPC npc, HitBridgeConfig cfg, bool human = true)
		{
			NPC root = NpcDamageProfile.Root(npc);
			bool miniboss = NpcDamageProfile.Miniboss(npc.type) || NpcDamageProfile.Miniboss(root.type);
			bool normalOverride = cfg.NormalIncomingNpcTypes?.Contains(npc.type) == true
				|| cfg.NormalIncomingNpcTypes?.Contains(root.type) == true;
			return (HitBridgeLogic.IncomingReaction)IncomingKnockbackPolicy.Npc(cfg.EnableProjectileFlinchless,
				BossOrMiniboss(npc), miniboss, normalOverride, SmashOptionActs(cfg),
				human ? cfg.NormalEnemyKnockback : IncomingKnockbackChoice.Legacy,
				human ? cfg.BossKnockbackReaction : IncomingKnockbackChoice.Legacy,
				human ? cfg.MinibossKnockback : IncomingKnockbackChoice.Legacy);
		}

		/// <summary>
		/// The flag is live only while <see cref="HitBridgeConfig.FullMeleeKnockbackWithAnchor"/> is on, the placed
		/// anchor is the Smash match the engine last created, and the host match is actually running. Menus, the
		/// character select, stage select, exploration and a stamina anchor do not count. IncomingKnockbackPolicy
		/// then uses Normal for an ordinary NPC (g75b). P1 and P2-P4 both call <see cref="ForNpc"/>; projectiles
		/// stay on <see cref="ForProjectile"/>.
		/// </summary>
		private static bool SmashOptionActs(HitBridgeConfig cfg)
		{
			bool otherMenu = Main.inFancyUI || CharacterSelectSystem.IsOpen || StageSelectSystem.IsOpen || SelectScreenLink.IsOpen;
			bool matchLive = SmashKnockbackPolicy.MatchLive(
				MatchModeSystem.MatchActive, Main.gameMenu, Main.ingameOptionsWindow, CharacterSelectSystem.IsOpen, otherMenu);
			return SmashKnockbackPolicy.OptionActs(
				cfg.FullMeleeKnockbackWithAnchor, MeleeModes.AnchorActive, MeleeModes.AnchorStamina,
				(int)MeleeModes.AppliedRules, matchLive);
		}

		public static bool BossOrMiniboss(NPC npc) => NpcDamageProfile.IsBossOrMiniboss(npc)
			|| Priority(npc) > 0 || Priority(NpcDamageProfile.Root(npc)) > 0;

		private static int Priority(NPC npc) => (uint)npc.type < (uint)NPCID.Sets.ShouldBeCountedAsBoss.Length
			&& (uint)npc.type < (uint)NPCID.Sets.BossHeadTextures.Length ? AutoAimNpcPriority.Get(npc) : 0;

		public static HitBridgeLogic.IncomingReaction ForProjectile(Projectile projectile, int damage, HitBridgeConfig cfg, bool human = true)
			=> ForProjectile(projectile, damage, cfg, projectile.GetGlobalProjectile<HitBridgeProjectile>(), human);

		public static HitBridgeLogic.IncomingReaction ForProjectile(Projectile projectile, int damage, HitBridgeConfig cfg, HitBridgeProjectile source, bool human = true)
		{
			if (!cfg.EnableProjectileFlinchless) return HitBridgeLogic.IncomingReaction.Normal;
			// Explicit strong overrides win, including conflicts with the weak list.
			if (cfg.StrongProjectileTypes?.Contains(projectile.type) == true)
				return HitBridgeLogic.IncomingReaction.Normal;
			if (cfg.WeakProjectileTypes?.Contains(projectile.type) == true)
				return HitBridgeLogic.IncomingReaction.None;
			// Only known vanilla geometry is inferred. Modded projectiles opt in with the weak list.
			bool known = projectile.type > 0 && projectile.type < ProjectileID.Count;
			// Explosives, long deathrays and lightning arcs have small anchor hitboxes, not small impacts.
			bool forceStrong = projectile.aiStyle is 16 or 79 or 84 or 88
				|| (uint)projectile.type < (uint)ProjectileID.Sets.Explosive.Length && ProjectileID.Sets.Explosive[projectile.type]
				|| projectile.type is ProjectileID.BombSkeletronPrime or ProjectileID.RocketSkeleton
					or ProjectileID.SaucerDeathray or ProjectileID.PhantasmalDeathray or ProjectileID.VortexLightning
					or ProjectileID.VortexBeaterRocket;
			float size = Math.Max(projectile.width, projectile.height) * projectile.scale;
			bool small = known && !forceStrong && projectile.width > 0 && projectile.height > 0
				&& float.IsFinite(projectile.scale) && projectile.scale > 0f
				&& float.IsFinite(size) && size > 0f
				&& float.IsFinite(cfg.WeakProjectileMaxSize) && cfg.WeakProjectileMaxSize > 0f
				&& size <= cfg.WeakProjectileMaxSize;
			// Legacy keeps small bullets flinchless regardless of difficulty or source rank.
			// An explicit category choice replaces geometry; boss projectiles remain projectiles.
			return (HitBridgeLogic.IncomingReaction)IncomingKnockbackPolicy.Projectile(true, false, false, small, human ? cfg.ProjectileKnockback : IncomingKnockbackChoice.Legacy);
		}

		/// <summary>g78: a contact shot (Burning Sphere, the other projectile NPCs, Ancient Light) uses the projectile knockback rule.
		/// Small ones are flinchless. Source kind stays the NPC, so the elemental lookup still reads the NPC.</summary>
		public static HitBridgeLogic.IncomingReaction ForContactShot(int width, int height, float scale, HitBridgeConfig cfg, bool human = true)
		{
			if (cfg == null || !cfg.EnableProjectileFlinchless) return HitBridgeLogic.IncomingReaction.Normal;
			bool small = DeflectPolicy.ShotNpcFlinchless(width, height, scale, cfg.WeakProjectileMaxSize);
			return (HitBridgeLogic.IncomingReaction)IncomingKnockbackPolicy.Projectile(true, false, false, small, human ? cfg.ProjectileKnockback : IncomingKnockbackChoice.Legacy);
		}
	}
}
