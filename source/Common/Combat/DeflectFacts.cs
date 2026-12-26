// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Task d2d-reflect: the Terraria facts DeflectPolicy reads (it is Terraria-free), and the compile-time proof that every id
	/// VanillaDeflectTable names is the ProjectileID / NPCID of that name in the tModLoader this mod builds against (CS0020 otherwise:
	/// a renumbered id fails the build instead of reclassifying a projectile silently). DeflectBridge and the Hit Bridge log use it.
	/// </summary>
	public static class DeflectFacts
	{
		private const int IsDemonSickle = 1 / (ProjectileID.DemonSickle == VanillaDeflectTable.DemonSickle ? 1 : 0);
		private const int IsEyeLaser = 1 / (ProjectileID.EyeLaser == VanillaDeflectTable.EyeLaser ? 1 : 0);
		private const int IsPinkLaser = 1 / (ProjectileID.PinkLaser == VanillaDeflectTable.PinkLaser ? 1 : 0);
		private const int IsCursedFlameHostile = 1 / (ProjectileID.CursedFlameHostile == VanillaDeflectTable.CursedFlameHostile ? 1 : 0);
		private const int IsDeathLaser = 1 / (ProjectileID.DeathLaser == VanillaDeflectTable.DeathLaser ? 1 : 0);
		private const int IsUnholyTridentHostile = 1 / (ProjectileID.UnholyTridentHostile == VanillaDeflectTable.UnholyTridentHostile ? 1 : 0);
		private const int IsFrostBlastHostile = 1 / (ProjectileID.FrostBlastHostile == VanillaDeflectTable.FrostBlastHostile ? 1 : 0);
		private const int IsRuneBlast = 1 / (ProjectileID.RuneBlast == VanillaDeflectTable.RuneBlast ? 1 : 0);
		private const int IsFrostBeam = 1 / (ProjectileID.FrostBeam == VanillaDeflectTable.FrostBeam ? 1 : 0);
		private const int IsFireball = 1 / (ProjectileID.Fireball == VanillaDeflectTable.Fireball ? 1 : 0);
		private const int IsEyeBeam = 1 / (ProjectileID.EyeBeam == VanillaDeflectTable.EyeBeam ? 1 : 0);
		private const int IsShadowflames = 1 / (ProjectileID.Shadowflames == VanillaDeflectTable.Shadowflames ? 1 : 0);
		private const int IsFrostWave = 1 / (ProjectileID.FrostWave == VanillaDeflectTable.FrostWave ? 1 : 0);
		private const int IsMartianTurretBolt = 1 / (ProjectileID.MartianTurretBolt == VanillaDeflectTable.MartianTurretBolt ? 1 : 0);
		private const int IsBrainScramblerBolt = 1 / (ProjectileID.BrainScramblerBolt == VanillaDeflectTable.BrainScramblerBolt ? 1 : 0);
		private const int IsGigaZapperSpear = 1 / (ProjectileID.GigaZapperSpear == VanillaDeflectTable.GigaZapperSpear ? 1 : 0);
		private const int IsRayGunnerLaser = 1 / (ProjectileID.RayGunnerLaser == VanillaDeflectTable.RayGunnerLaser ? 1 : 0);
		private const int IsSaucerLaser = 1 / (ProjectileID.SaucerLaser == VanillaDeflectTable.SaucerLaser ? 1 : 0);
		private const int IsPhantasmalBolt = 1 / (ProjectileID.PhantasmalBolt == VanillaDeflectTable.PhantasmalBolt ? 1 : 0);
		private const int IsTwinkle = 1 / (ProjectileID.Twinkle == VanillaDeflectTable.Twinkle ? 1 : 0);
		private const int IsNebulaLaser = 1 / (ProjectileID.NebulaLaser == VanillaDeflectTable.NebulaLaser ? 1 : 0);
		private const int IsVortexLaser = 1 / (ProjectileID.VortexLaser == VanillaDeflectTable.VortexLaser ? 1 : 0);
		private const int IsMartianWalkerLaser = 1 / (ProjectileID.MartianWalkerLaser == VanillaDeflectTable.MartianWalkerLaser ? 1 : 0);
		private const int IsAncientDoomProjectile = 1 / (ProjectileID.AncientDoomProjectile == VanillaDeflectTable.AncientDoomProjectile ? 1 : 0);
		private const int IsDD2DrakinShot = 1 / (ProjectileID.DD2DrakinShot == VanillaDeflectTable.DD2DrakinShot ? 1 : 0);
		private const int IsDD2DarkMageBolt = 1 / (ProjectileID.DD2DarkMageBolt == VanillaDeflectTable.DD2DarkMageBolt ? 1 : 0);
		private const int IsDD2LightningBugZap = 1 / (ProjectileID.DD2LightningBugZap == VanillaDeflectTable.DD2LightningBugZap ? 1 : 0);
		private const int IsDD2BetsyFireball = 1 / (ProjectileID.DD2BetsyFireball == VanillaDeflectTable.DD2BetsyFireball ? 1 : 0);
		private const int IsSkull = 1 / (ProjectileID.Skull == VanillaDeflectTable.Skull ? 1 : 0);
		private const int IsShadowBeamHostile = 1 / (ProjectileID.ShadowBeamHostile == VanillaDeflectTable.ShadowBeamHostile ? 1 : 0);
		private const int IsInfernoHostileBolt = 1 / (ProjectileID.InfernoHostileBolt == VanillaDeflectTable.InfernoHostileBolt ? 1 : 0);
		private const int IsLostSoulHostile = 1 / (ProjectileID.LostSoulHostile == VanillaDeflectTable.LostSoulHostile ? 1 : 0);
		private const int IsFlamingScythe = 1 / (ProjectileID.FlamingScythe == VanillaDeflectTable.FlamingScythe ? 1 : 0);
		private const int IsPhantasmalEye = 1 / (ProjectileID.PhantasmalEye == VanillaDeflectTable.PhantasmalEye ? 1 : 0);
		private const int IsPhantasmalSphere = 1 / (ProjectileID.PhantasmalSphere == VanillaDeflectTable.PhantasmalSphere ? 1 : 0);
		private const int IsCultistBossIceMist = 1 / (ProjectileID.CultistBossIceMist == VanillaDeflectTable.CultistBossIceMist ? 1 : 0);
		private const int IsCultistBossFireBall = 1 / (ProjectileID.CultistBossFireBall == VanillaDeflectTable.CultistBossFireBall ? 1 : 0);
		private const int IsCultistBossFireBallClone = 1 / (ProjectileID.CultistBossFireBallClone == VanillaDeflectTable.CultistBossFireBallClone ? 1 : 0);
		private const int IsStardustJellyfishSmall = 1 / (ProjectileID.StardustJellyfishSmall == VanillaDeflectTable.StardustJellyfishSmall ? 1 : 0);
		private const int IsNebulaBolt = 1 / (ProjectileID.NebulaBolt == VanillaDeflectTable.NebulaBolt ? 1 : 0);
		private const int IsNebulaEye = 1 / (ProjectileID.NebulaEye == VanillaDeflectTable.NebulaEye ? 1 : 0);
		private const int IsNebulaSphere = 1 / (ProjectileID.NebulaSphere == VanillaDeflectTable.NebulaSphere ? 1 : 0);
		private const int IsDesertDjinnCurse = 1 / (ProjectileID.DesertDjinnCurse == VanillaDeflectTable.DesertDjinnCurse ? 1 : 0);
		private const int IsHallowBossSplitShotCore = 1 / (ProjectileID.HallowBossSplitShotCore == VanillaDeflectTable.HallowBossSplitShotCore ? 1 : 0);
		private const int IsHallowBossLastingRainbow = 1 / (ProjectileID.HallowBossLastingRainbow == VanillaDeflectTable.HallowBossLastingRainbow ? 1 : 0);
		private const int IsHallowBossRainbowStreak = 1 / (ProjectileID.HallowBossRainbowStreak == VanillaDeflectTable.HallowBossRainbowStreak ? 1 : 0);
		private const int IsFairyQueenLance = 1 / (ProjectileID.FairyQueenLance == VanillaDeflectTable.FairyQueenLance ? 1 : 0);
		private const int IsHorsemanPumpkin = 1 / (ProjectileID.HorsemanPumpkin == VanillaDeflectTable.HorsemanPumpkin ? 1 : 0);
		private const int IsHarpyFeather = 1 / (ProjectileID.HarpyFeather == VanillaDeflectTable.HarpyFeather ? 1 : 0);
		private const int IsStinger = 1 / (ProjectileID.Stinger == VanillaDeflectTable.Stinger ? 1 : 0);
		private const int IsWoodenArrowHostile = 1 / (ProjectileID.WoodenArrowHostile == VanillaDeflectTable.WoodenArrowHostile ? 1 : 0);
		private const int IsFlamingArrow = 1 / (ProjectileID.FlamingArrow == VanillaDeflectTable.FlamingArrow ? 1 : 0);
		private const int IsPoisonDart = 1 / (ProjectileID.PoisonDart == VanillaDeflectTable.PoisonDart ? 1 : 0);
		private const int IsBulletSnowman = 1 / (ProjectileID.BulletSnowman == VanillaDeflectTable.BulletSnowman ? 1 : 0);
		private const int IsIceSpike = 1 / (ProjectileID.IceSpike == VanillaDeflectTable.IceSpike ? 1 : 0);
		private const int IsJungleSpike = 1 / (ProjectileID.JungleSpike == VanillaDeflectTable.JungleSpike ? 1 : 0);
		private const int IsIcewaterSpit = 1 / (ProjectileID.IcewaterSpit == VanillaDeflectTable.IcewaterSpit ? 1 : 0);
		private const int IsBulletDeadeye = 1 / (ProjectileID.BulletDeadeye == VanillaDeflectTable.BulletDeadeye ? 1 : 0);
		private const int IsPoisonDartTrap = 1 / (ProjectileID.PoisonDartTrap == VanillaDeflectTable.PoisonDartTrap ? 1 : 0);
		private const int IsPaladinsHammerHostile = 1 / (ProjectileID.PaladinsHammerHostile == VanillaDeflectTable.PaladinsHammerHostile ? 1 : 0);
		private const int IsSniperBullet = 1 / (ProjectileID.SniperBullet == VanillaDeflectTable.SniperBullet ? 1 : 0);
		private const int IsFlamingWood = 1 / (ProjectileID.FlamingWood == VanillaDeflectTable.FlamingWood ? 1 : 0);
		private const int IsPineNeedleHostile = 1 / (ProjectileID.PineNeedleHostile == VanillaDeflectTable.PineNeedleHostile ? 1 : 0);
		private const int IsOrnamentHostileShrapnel = 1 / (ProjectileID.OrnamentHostileShrapnel == VanillaDeflectTable.OrnamentHostileShrapnel ? 1 : 0);
		private const int IsFrostShard = 1 / (ProjectileID.FrostShard == VanillaDeflectTable.FrostShard ? 1 : 0);
		private const int IsMissile = 1 / (ProjectileID.Missile == VanillaDeflectTable.Missile ? 1 : 0);
		private const int IsSpike = 1 / (ProjectileID.Spike == VanillaDeflectTable.Spike ? 1 : 0);
		private const int IsSkeletonBone = 1 / (ProjectileID.SkeletonBone == VanillaDeflectTable.SkeletonBone ? 1 : 0);
		private const int IsWebSpit = 1 / (ProjectileID.WebSpit == VanillaDeflectTable.WebSpit ? 1 : 0);
		private const int IsJavelinHostile = 1 / (ProjectileID.JavelinHostile == VanillaDeflectTable.JavelinHostile ? 1 : 0);
		private const int IsSalamanderSpit = 1 / (ProjectileID.SalamanderSpit == VanillaDeflectTable.SalamanderSpit ? 1 : 0);
		private const int IsVortexAcid = 1 / (ProjectileID.VortexAcid == VanillaDeflectTable.VortexAcid ? 1 : 0);
		private const int IsSpikedSlimeSpike = 1 / (ProjectileID.SpikedSlimeSpike == VanillaDeflectTable.SpikedSlimeSpike ? 1 : 0);
		private const int IsDD2JavelinHostile = 1 / (ProjectileID.DD2JavelinHostile == VanillaDeflectTable.DD2JavelinHostile ? 1 : 0);
		private const int IsDD2OgreSpit = 1 / (ProjectileID.DD2OgreSpit == VanillaDeflectTable.DD2OgreSpit ? 1 : 0);
		private const int IsDD2JavelinHostileT3 = 1 / (ProjectileID.DD2JavelinHostileT3 == VanillaDeflectTable.DD2JavelinHostileT3 ? 1 : 0);
		private const int IsQueenBeeStinger = 1 / (ProjectileID.QueenBeeStinger == VanillaDeflectTable.QueenBeeStinger ? 1 : 0);
		private const int IsRollingCactusSpike = 1 / (ProjectileID.RollingCactusSpike == VanillaDeflectTable.RollingCactusSpike ? 1 : 0);
		private const int IsBloodShot = 1 / (ProjectileID.BloodShot == VanillaDeflectTable.BloodShot ? 1 : 0);
		private const int IsBloodNautilusShot = 1 / (ProjectileID.BloodNautilusShot == VanillaDeflectTable.BloodNautilusShot ? 1 : 0);
		private const int IsRockGolemRock = 1 / (ProjectileID.RockGolemRock == VanillaDeflectTable.RockGolemRock ? 1 : 0);
		private const int IsQueenSlimeMinionBlueSpike = 1 / (ProjectileID.QueenSlimeMinionBlueSpike == VanillaDeflectTable.QueenSlimeMinionBlueSpike ? 1 : 0);
		private const int IsQueenSlimeMinionPinkBall = 1 / (ProjectileID.QueenSlimeMinionPinkBall == VanillaDeflectTable.QueenSlimeMinionPinkBall ? 1 : 0);
		private const int IsQueenSlimeGelAttack = 1 / (ProjectileID.QueenSlimeGelAttack == VanillaDeflectTable.QueenSlimeGelAttack ? 1 : 0);
		private const int IsDeerclopsRangedProjectile = 1 / (ProjectileID.DeerclopsRangedProjectile == VanillaDeflectTable.DeerclopsRangedProjectile ? 1 : 0);
		private const int IsVenomDartTrap = 1 / (ProjectileID.VenomDartTrap == VanillaDeflectTable.VenomDartTrap ? 1 : 0);
		private const int IsBurningSphere = 1 / (NPCID.BurningSphere == VanillaDeflectTable.BurningSphere ? 1 : 0);
		private const int IsChaosBall = 1 / (NPCID.ChaosBall == VanillaDeflectTable.ChaosBall ? 1 : 0);
		private const int IsWaterSphere = 1 / (NPCID.WaterSphere == VanillaDeflectTable.WaterSphere ? 1 : 0);
		private const int IsSolarFlare = 1 / (NPCID.SolarFlare == VanillaDeflectTable.SolarFlare ? 1 : 0);
		private const int IsChaosBallTim = 1 / (NPCID.ChaosBallTim == VanillaDeflectTable.ChaosBallTim ? 1 : 0);
		private const int IsVileSpit = 1 / (NPCID.VileSpit == VanillaDeflectTable.VileSpit ? 1 : 0);
		private const int IsVileSpitEaterOfWorlds = 1 / (NPCID.VileSpitEaterOfWorlds == VanillaDeflectTable.VileSpitEaterOfWorlds ? 1 : 0);
		private const int IsAncientLight = 1 / (NPCID.AncientLight == VanillaDeflectTable.AncientLight ? 1 : 0);

		/// <summary>The facts of one projectile as it is now (its hostility, damage and motion change over its life).</summary>
		public static DeflectPolicy.ProjectileFacts Of(Projectile p)
		{
			int t = p.type;
			bool known = t >= 0 && t < ProjectileID.Sets.Explosive.Length;
			return new DeflectPolicy.ProjectileFacts
			{
				Type = t,
				AiStyle = p.aiStyle,
				Damage = p.damage,
				Vanilla = t > 0 && t < ProjectileID.Count && p.ModProjectile == null,
				Hostile = p.hostile,
				Friendly = p.friendly,
				VelX = p.velocity.X,
				VelY = p.velocity.Y,
				Explosive = known && ProjectileID.Sets.Explosive[t],
				Magic = p.DamageType != null && p.DamageType.CountsAsClass(DamageClass.Magic),
				Summon = p.minion || p.sentry || (known && (ProjectileID.Sets.MinionShot[t] || ProjectileID.Sets.SentryShot[t] || ProjectileID.Sets.IsAWhip[t])),
			};
		}

		public static DeflectPolicy.Deflect Classify(Projectile p) => DeflectPolicy.Classify(Of(p));

		/// <summary>A shot of the Terrarian that fights the fighters: the same rules as an enemy's shot.</summary>
		public static DeflectPolicy.Deflect ClassifyDuel(Projectile p)
		{
			DeflectPolicy.ProjectileFacts f = Of(p);
			f.Hostile = true;
			f.Friendly = false;
			return DeflectPolicy.Classify(f);
		}

		/// <summary>A vanilla "projectile NPC" (NPCID.Sets.ProjectileNPC: the casters' orbs, the spits); every other NPC is never deflected.</summary>
		public static DeflectPolicy.Deflect Classify(NPC npc)
			=> npc != null && npc.ModNPC == null && npc.type > NPCID.None && npc.type < NPCID.Count && NPCID.Sets.ProjectileNPC[npc.type]
				? DeflectPolicy.ClassifyOrbNpc(npc.type) : DeflectPolicy.Deflect.None;

		/// <summary>True for an NPC the log line describes (a projectile NPC); ordinary enemies are contact, not projectiles.</summary>
		public static bool IsProjectileNpc(NPC npc)
			=> npc != null && npc.type > NPCID.None && npc.type < NPCID.Sets.ProjectileNPC.Length && NPCID.Sets.ProjectileNPC[npc.type];
	}
}
