// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Task d2d-reflect (R18 Melee's reflectors, the 2026-10-15 decision on Ness's PSI Magnet, U13 Game &amp; Watch's bucket): which
	/// Terraria projectiles a Melee reflector may send back and which an absorber may take, and the arithmetic Melee applies to what it
	/// reflects. Terraria-free: tools/damage/DeflectTests.cs compiles it as it ships. DeflectBridge (phase 2, MTB v2.47) asks it for every
	/// hostile projectile that meets a human fighter's bubble; the Hit Bridge log (Log Hits) prints the class of those that reach the fighter.
	///
	/// Melee (decomp ft/ftcoll.c:1833-1879, ftColl_8007925C): only an item hitbox flagged as a projectile (x42_b4) is tested; a reflector
	/// (fp-&gt;reflecting) sends back the ones flagged reflectable (x41_b7), an absorber (x2218_b6) takes the ones flagged absorbable (x42_b0,
	/// "energy": lasers, fireballs, PK, shadow balls). Terraria has no such flags, so this file is the substitute:
	///  - vanilla projectiles that are hostile by default (164 in tModLoader 1.4.4.9, read from Projectile.SetDefaults): an explicit table,
	///    <see cref="VanillaDeflectTable"/>, curated by what the projectile is and by what its AI does after a reflection;
	///  - anything else (modded, or a vanilla type fired hostile at run time): the rule in <see cref="Classify"/>. Reflectable only when its
	///    AI never steers it (Terraria's own reflect test, Projectile.CanBeReflected, accepts exactly aiStyle 1, 2, 8, 21, 24, 28, 29, 131:
	///    a homing projectile would turn back on the fighter), absorbable only when it is magic (DamageType counts as Magic), never an
	///    explosive (ProjectileID.Sets.Explosive), a minion's, a sentry's or a whip. D12: what cannot be traced does nothing.
	/// R29 / D11: only a human fighter deflects (<see cref="MayDeflect"/>); a CPU fighter never meets a Terraria projectile at all.
	/// </summary>
	public static class DeflectPolicy
	{
		/// <summary>Row 108 (user, 2026-10-15: "25 HP fijos"): the PSI Magnet heals a fixed 25 HP per absorption under stamina rules; under
		/// percent rules the same ratio as the hearts and Kirby's swallow, 10 % (the heal lane caps both at the mode's limit).</summary>
		public const int MagnetHealHp = 25, MagnetHealPercent = 10;

		/// <summary>The absorb notice's counts (MtbDeflect.counts): 1 for the bucket (Game &amp; Watch, it charges with x1A44 / x1A48), 0 for
		/// Ness (8): absorbed with Melee's own reaction but no damage-based heal (x1A44 stays 0), the fixed heal goes through mtb_queue_heal.</summary>
		public static uint AbsorbCounts(int fighterKind) => fighterKind == 8 ? 0u : 1u;

		/// <summary>Row 101 (user: "como b mejor"): the Melee percent a reflected projectile carries against an enemy, the percent it would have
		/// done to the fighter with Melee's reflect arithmetic (Item_80269F14, x the reflector's multiplier); the bridge's normal fighter-to-NPC
		/// conversion (NpcDamageProfile.NormalizedDamage: N12 categories, G10 difficulty) turns it into the enemy's damage at the hit.</summary>
		public static int ReflectedPercent(float percent, float multiplier)
			=> ReflectedDamage(Math.Max(1, (int)percent), multiplier);

		[Flags]
		public enum Deflect : byte { None = 0, Reflect = 1, Absorb = 2 }

		/// <summary>What the policy needs to know about one Terraria projectile (the Terraria side fills it: DeflectFacts.Of).</summary>
		public struct ProjectileFacts
		{
			public int Type, AiStyle, Damage;
			/// <summary>A vanilla type (type &lt; ProjectileID.Count): the table may decide.</summary>
			public bool Vanilla;
			public bool Hostile, Friendly;
			public float VelX, VelY;
			/// <summary>ProjectileID.Sets.Explosive.</summary>
			public bool Explosive;
			/// <summary>DamageType counts as Magic (vanilla's legacy "magic = true" sets it, modded projectiles declare it).</summary>
			public bool Magic;
			/// <summary>A minion, a sentry, their shots (ProjectileID.Sets.MinionShot / SentryShot) or a whip.</summary>
			public bool Summon;
		}

		/// <summary>Terraria's own reflectable shapes (Projectile.CanBeReflected, tModLoader 1.4.4.9): AIs that never steer the projectile.</summary>
		public static readonly int[] FreeFlightAiStyles = { 1, 2, 8, 21, 24, 28, 29, 131 };

		public static bool FreeFlight(int aiStyle) => Array.IndexOf(FreeFlightAiStyles, aiStyle) >= 0;

		private static readonly Dictionary<int, Deflect> _vanilla = BuildVanilla();

		private static Dictionary<int, Deflect> BuildVanilla()
		{
			var d = new Dictionary<int, Deflect>();
			foreach (short t in VanillaDeflectTable.HostileByDefault) d[t] = Deflect.None;
			foreach (short t in VanillaDeflectTable.Energy) d[t] = Deflect.Reflect | Deflect.Absorb;
			foreach (short t in VanillaDeflectTable.AbsorbOnly) d[t] = Deflect.Absorb;
			foreach (short t in VanillaDeflectTable.Physical) d[t] = Deflect.Reflect;
			return d;
		}

		/// <summary>The class a vanilla type has in the table; false for a type the table does not list.</summary>
		public static bool TryVanilla(int type, out Deflect d) => _vanilla.TryGetValue(type, out d);

		/// <summary>
		/// What a reflector / an absorber may do with this projectile now. Never anything for a projectile that cannot hurt the fighter
		/// (not hostile, no damage), a still one, a summon's or a whip. A listed vanilla type takes its table entry (traps' darts are
		/// hostile and friendly at once and stay reflectable); any other type the rule (see the class comment).
		/// </summary>
		public static Deflect Classify(in ProjectileFacts f)
		{
			if (!f.Hostile || f.Damage <= 0 || f.Summon || !Moving(f.VelX, f.VelY))
				return Deflect.None;
			if (f.Vanilla && _vanilla.TryGetValue(f.Type, out Deflect listed))
				return listed;
			if (f.Friendly || f.Explosive)
				return Deflect.None;
			Deflect r = Deflect.None;
			if (FreeFlight(f.AiStyle)) r |= Deflect.Reflect;
			if (f.Magic) r |= Deflect.Absorb;
			return r;
		}

		private static bool Moving(float vx, float vy) => float.IsFinite(vx) && float.IsFinite(vy) && vx * vx + vy * vy > 1e-6f;

		/// <summary>
		/// Terraria's "projectile NPCs" (NPCID.Sets.ProjectileNPC), which hit by contact. A straight energy orb (Fire Imp's Burning
		/// Sphere, the Goblin Sorcerer's and Tim's Chaos Balls, the Dark Caster's Water Sphere) is reflected and absorbed, like a magic
		/// bolt. Solar Flare is absorbed only: its AI steers it at the player every frame, so a reflect would turn it back onto the
		/// fighter. A straight spit (Vile Spit) is reflected, not absorbed. A spore, the Detonating Bubble and Solar Goop are neither:
		/// the spores steer, the bubble homes and then explodes, the goop falls and then dies in place. Vanilla types only.
		/// </summary>
		public static Deflect ClassifyOrbNpc(int npcType)
		{
			short t = (short)npcType;
			// g78: Solar Flare steers every frame. Checked before OrbNpcEnergy, which also lists it.
			if (t == VanillaDeflectTable.SolarFlare)
				return Deflect.Absorb;
			if (Array.IndexOf(VanillaDeflectTable.OrbNpcEnergy, t) >= 0)
				return Deflect.Reflect | Deflect.Absorb;
			if (Array.IndexOf(VanillaDeflectTable.OrbNpcPhysical, t) >= 0)
				return Deflect.Reflect;
			return Deflect.None;
		}

		/// <summary>g78: the NPC is a contact shot (the projectile-NPC set, or the Lunatic Cultist's Ancient Light, which flies and is not
		/// in that set). A body that merely hovers (Ancient Doom) is not.</summary>
		public static bool ContactShot(bool projectileNpcSet, int type) => projectileNpcSet || type == VanillaDeflectTable.AncientLight;

		/// <summary>g78: the projectile knockback rule for a contact shot. At or under the weak-projectile size it is flinchless.</summary>
		public static bool ShotNpcFlinchless(int width, int height, float scale, float weakMaxSize)
		{
			if (width <= 0 || height <= 0 || !float.IsFinite(weakMaxSize) || !(weakMaxSize > 0f))
				return false;
			float s = float.IsFinite(scale) && scale > 0f ? scale : 1f;
			float size = Math.Max(width, height) * s;
			return float.IsFinite(size) && size > 0f && size <= weakMaxSize;
		}

		/// <summary>g78: a reflected projectile NPC strikes one enemy. The second overlap does not strike again.</summary>
		public static bool SpendOnce(ref bool spent)
		{
			if (spent) return false;
			spent = true;
			return true;
		}

		public static string Describe(Deflect d) => d switch
		{
			Deflect.Reflect | Deflect.Absorb => "reflectable, absorbable (energy)",
			Deflect.Reflect => "reflectable (physical, not absorbable)",
			Deflect.Absorb => "absorbable only (energy that steers or a beam: not reflected)",
			_ => "neither reflected nor absorbed",
		};

		/// <summary>R29 / D11: only a human fighter reflects or absorbs a Terraria projectile (the verdict of InteractionPolicy).</summary>
		public static bool MayDeflect(InteractionPolicy.Role fighter, InteractionPolicy.Operation op = InteractionPolicy.Operation.Reflect)
			=> InteractionPolicy.FighterAndNpc(fighter, op).Allowed;

		// ================================================================ Melee's arithmetic for what it deflects (phase 2 applies it)

		/// <summary>
		/// The damage a hostile projectile deals a Terrarian before defense: Projectile.Damage passes Main.DamageVar(damage) * 2 to
		/// Player.Hurt (tModLoader 1.4.4.9; the bridge receives that value in OnHurtAttempt). Without the random variation.
		/// </summary>
		public static int TerrariaHitDamage(int projectileDamage, bool duel = false)   // duel: the Terrarian's own shot hits for its plain damage
			=> projectileDamage <= 0 ? 0 : duel ? projectileDamage : projectileDamage * 2;

		/// <summary>Integer damage of a hitbox: truncated, and 1 when a non-zero damage truncates to 0.</summary>
		public static int MeleeDamageInt(float damage)
		{
			if (!(damage != 0f) || !float.IsFinite(damage))
				return 0;
			int i = (int)damage;
			return i != 0 ? i : 1;
		}

		/// <summary>
		/// A projectile whose integer damage passes the reflector's max is not reflected. The max and the
		/// reflect multipliers come from the engine (mtb_read_deflect), not from a table in this file.
		/// </summary>
		public static bool ReflectBreaks(float meleeDamage, int maxDamage) => MeleeDamageInt(meleeDamage) > maxDamage;

		/// <summary>Direction of the reflected hit: against the projectile's motion, or away from the fighter when the projectile is still.</summary>
		public static float ReflectHitDirection(float projectileVelX, float projectileX, float fighterX)
			=> projectileVelX != 0f ? (projectileVelX > 0f ? -1f : 1f) : (projectileX > fighterX ? -1f : 1f);

		/// <summary>
		/// Both velocity components reversed and scaled by the reflector's speed multiplier.
		/// That multiplier comes from the engine (mtb_read_deflect).
		/// </summary>
		public static void ReflectedVelocity(float vx, float vy, float speedMul, out float rx, out float ry)
		{
			rx = -vx * speedMul;
			ry = -vy * speedMul;
		}

		/// <summary>
		/// Reflected hitbox damage: the product with the engine's damage multiplier, then the community-documented
		/// bias of 0.99 so the truncation lands on the same integer as the public knockback rounding. This file
		/// does not carry the reflect coefficients themselves.
		/// </summary>
		public static int ReflectedDamage(int damage, float damageMul, int cap = int.MaxValue)
		{
			if (damage <= 0 || !(damageMul > 0f) || !float.IsFinite(damageMul))
				return 0;
			double v = damage * (double)damageMul + 0.99;
			if (v >= cap) return cap;
			return (int)v;
		}

		// ================================================================ phase 2 (MTB v2.47): what the host does with a projectile

		public enum Response : byte { None, Reflect, Absorb }

		/// <summary>
		/// Which bubble takes a projectile of class <paramref name="cls"/> that the engine's own test found touching the reflect bubble
		/// (<paramref name="inReflect"/>) and / or the absorb bubble (<paramref name="inAbsorb"/>). Melee tests the reflect bubble first
		/// and only for a reflectable item, then the absorb bubble only for an absorbable one (ft/ftcoll.c:1836-1879): a physical arrow
		/// inside a PSI Magnet is not absorbed, and an energy shot that misses (or may not use) the reflector can still be absorbed.
		/// </summary>
		public static Response Choose(Deflect cls, bool inReflect, bool inAbsorb, bool reflectors, bool absorbers)
		{
			if (reflectors && inReflect && (cls & Deflect.Reflect) != 0)
				return Response.Reflect;
			if (absorbers && inAbsorb && (cls & Deflect.Absorb) != 0)
				return Response.Absorb;
			return Response.None;
		}

		/// <summary>The probe's radius in Melee units for a projectile of that size in pixels: half its larger side (generous on the
		/// rectangle's narrow axis, as Melee's round item capsules are), kept inside what mtb_test_deflect accepts (0, 100].</summary>
		public static float ProbeRadiusUnits(float widthPx, float heightPx, float scale, float pxPerUnit)
		{
			float s = float.IsFinite(scale) && scale > 0f ? scale : 1f;
			float r = 0.5f * Math.Max(Math.Max(widthPx, heightPx), 1f) * s / (pxPerUnit > 0f ? pxPerUnit : 1f);
			return float.IsFinite(r) ? Math.Clamp(r, 0.25f, 100f) : 0.25f;
		}

		/// <summary>
		/// The cheap first look before asking the engine: can the projectile's path this update (x0, y0) -> (x1, y1), radius r, come
		/// near a bubble centred at (cx, cy) of size <paramref name="size"/>? Generous on purpose (the bone matrix may scale the bubble;
		/// x 1.5 + 2 u); the engine's test is the judge.
		/// </summary>
		public static bool NearBubble(float cx, float cy, float size, float scaleY, float x0, float y0, float x1, float y1, float r)
		{
			if (!float.IsFinite(cx) || !float.IsFinite(cy) || !float.IsFinite(x0) || !float.IsFinite(y0) || !float.IsFinite(x1) || !float.IsFinite(y1))
				return false;
			float reach = size * Math.Max(1f, float.IsFinite(scaleY) ? Math.Abs(scaleY) : 1f) * 1.5f + r + 2f;
			float dx = x1 - x0, dy = y1 - y0, len2 = dx * dx + dy * dy;
			float t = len2 > 0f ? Math.Clamp(((cx - x0) * dx + (cy - y0) * dy) / len2, 0f, 1f) : 0f;
			float px = x0 + dx * t - cx, py = y0 + dy * t - cy;
			return px * px + py * py <= reach * reach;
		}

		/// <summary>it_80273030 resets a reflected item's life to its half-life timer: a reflected projectile lives half the life it was born
		/// with (at least 1 tick); without a known birth life it keeps what it has.</summary>
		public static int ReflectedTimeLeft(int spawnTimeLeft, int timeLeft) => spawnTimeLeft > 1 ? Math.Max(1, spawnTimeLeft / 2) : timeLeft;
	}

	/// <summary>
	/// The curated class of every vanilla projectile that is hostile by default (tModLoader 1.4.4.9: the projectiles whose
	/// Projectile.SetDefaults sets hostile = true, read from its decompilation; generated, then curated by hand). Energy = reflected and
	/// absorbed; AbsorbOnly = energy whose AI steers it at a player (it would turn back on the fighter: Skull 270, AI_001's cultist fireballs
	/// 467/468, the homing AIs 50, 51, 56, 82, 83, 102, 107, 171-173, 179, 194) or an instant beam (ShadowBeamHostile, extraUpdates 100);
	/// Physical = reflected, not absorbed (arrows, bullets, darts, stingers, spikes, bones, rocks, spit).
	/// Neither (every other listed type): falling blocks and the Snow Balla's snowball (aiStyle 10: once the local player owns it, which a
	/// reflection makes it, AI_010 turns its tile collision off and steers it to the cursor while the player channels), boulders and rolling cactus (25), explosives and bombs (16 and the
	/// Explosive set: they would detonate as the fighter's), projectiles whose death is an area hit (Projectile.Kill grows the hitbox and
	/// calls Damage(): the pirates' CannonballHostile 240, Dr. Man Fly's DrManFlyFlask 501; review R1), projectiles whose death spawns
	/// hostile children (OrnamentHostile, SharknadoBolt, SaucerMissile), streams and breaths (EyeFire, GoldenShowerHostile, FlamesTrap, DD2BetsyFlameBreath), deathrays, auras, tornados,
	/// lightning arcs, ritual and tower marks, ground spikes and stomps, tile-bound traps (spear, geyser, gas, spiky balls), Plantera's seeds
	/// and thorn balls (they home in Expert: AI_001 type 275/276, aiStyle 14 type 277) and the hostile-and-friendly ShadowFlameKnife.
	/// DeflectFacts (Terraria side) proves every named id equals its ProjectileID / NPCID at compile time.
	/// </summary>
	public static class VanillaDeflectTable
	{
		// Energy: reflected and absorbed (lasers, magic bolts, fireballs, frost and shadow magic, the Martians' and the pillars' bolts).
		public const short
			DemonSickle = 44, EyeLaser = 83, PinkLaser = 84, CursedFlameHostile = 96, DeathLaser = 100, UnholyTridentHostile = 115, FrostBlastHostile = 128,
			RuneBlast = 129, FrostBeam = 257, Fireball = 258, EyeBeam = 259, Shadowflames = 299, FrostWave = 348, MartianTurretBolt = 435,
			BrainScramblerBolt = 436, GigaZapperSpear = 437, RayGunnerLaser = 438, SaucerLaser = 449, PhantasmalBolt = 462, Twinkle = 538, NebulaLaser = 576,
			VortexLaser = 577, MartianWalkerLaser = 592, AncientDoomProjectile = 593, DD2DrakinShot = 671, DD2DarkMageBolt = 675, DD2LightningBugZap = 682,
			DD2BetsyFireball = 686;

		public static readonly short[] Energy =
		{
			DemonSickle, EyeLaser, PinkLaser, CursedFlameHostile, DeathLaser, UnholyTridentHostile, FrostBlastHostile, RuneBlast, FrostBeam, Fireball,
			EyeBeam, Shadowflames, FrostWave, MartianTurretBolt, BrainScramblerBolt, GigaZapperSpear, RayGunnerLaser, SaucerLaser, PhantasmalBolt, Twinkle,
			NebulaLaser, VortexLaser, MartianWalkerLaser, AncientDoomProjectile, DD2DrakinShot, DD2DarkMageBolt, DD2LightningBugZap, DD2BetsyFireball
		};

		// AbsorbOnly: energy that steers at a player after it is fired, or an instant beam: absorbed, never reflected.
		public const short
			Skull = 270, ShadowBeamHostile = 290, InfernoHostileBolt = 291, LostSoulHostile = 293, FlamingScythe = 329, PhantasmalEye = 452,
			PhantasmalSphere = 454, CultistBossIceMist = 464, CultistBossFireBall = 467, CultistBossFireBallClone = 468, StardustJellyfishSmall = 539,
			NebulaBolt = 573, NebulaEye = 574, NebulaSphere = 575, DesertDjinnCurse = 596, HallowBossSplitShotCore = 871, HallowBossLastingRainbow = 872,
			HallowBossRainbowStreak = 873, FairyQueenLance = 919, HorsemanPumpkin = 1001;

		public static readonly short[] AbsorbOnly =
		{
			Skull, ShadowBeamHostile, InfernoHostileBolt, LostSoulHostile, FlamingScythe, PhantasmalEye, PhantasmalSphere, CultistBossIceMist,
			CultistBossFireBall, CultistBossFireBallClone, StardustJellyfishSmall, NebulaBolt, NebulaEye, NebulaSphere, DesertDjinnCurse,
			HallowBossSplitShotCore, HallowBossLastingRainbow, HallowBossRainbowStreak, FairyQueenLance, HorsemanPumpkin
		};

		// Physical: reflected, never absorbed (arrows, bullets, darts, stingers, spikes, javelins, bones, rocks, spit).
		public const short
			HarpyFeather = 38, Stinger = 55, WoodenArrowHostile = 81, FlamingArrow = 82, PoisonDart = 98, BulletSnowman = 110,
			IceSpike = 174, JungleSpike = 176, IcewaterSpit = 177, BulletDeadeye = 180, PoisonDartTrap = 184,
			PaladinsHammerHostile = 300, SniperBullet = 302, FlamingWood = 325, PineNeedleHostile = 345, OrnamentHostileShrapnel = 347, FrostShard = 349,
			Missile = 350, Spike = 352, SkeletonBone = 471, WebSpit = 472, JavelinHostile = 508, SalamanderSpit = 572, VortexAcid = 581,
			SpikedSlimeSpike = 605, DD2JavelinHostile = 662, DD2OgreSpit = 676, DD2JavelinHostileT3 = 685, QueenBeeStinger = 719, RollingCactusSpike = 763,
			BloodShot = 811, BloodNautilusShot = 814, RockGolemRock = 909, QueenSlimeMinionBlueSpike = 920, QueenSlimeMinionPinkBall = 921,
			QueenSlimeGelAttack = 926, DeerclopsRangedProjectile = 962, VenomDartTrap = 980;

		public static readonly short[] Physical =
		{
			HarpyFeather, Stinger, WoodenArrowHostile, FlamingArrow, PoisonDart, BulletSnowman, IceSpike, JungleSpike, IcewaterSpit,
			BulletDeadeye, PoisonDartTrap, PaladinsHammerHostile, SniperBullet, FlamingWood, PineNeedleHostile, OrnamentHostileShrapnel,
			FrostShard, Missile, Spike, SkeletonBone, WebSpit, JavelinHostile, SalamanderSpit, VortexAcid, SpikedSlimeSpike, DD2JavelinHostile,
			DD2OgreSpit, DD2JavelinHostileT3, QueenBeeStinger, RollingCactusSpike, BloodShot, BloodNautilusShot, RockGolemRock, QueenSlimeMinionBlueSpike,
			QueenSlimeMinionPinkBall, QueenSlimeGelAttack, DeerclopsRangedProjectile, VenomDartTrap
		};

		/// <summary>Every vanilla type that is hostile by default (164): the table decides these; any other type takes the rule.</summary>
		public static readonly short[] HostileByDefault =
		{
			31, 38, 39, 40, 44, 55, 56, 67, 71, 75, 81, 82, 83, 84, 96, 98, 99, 100, 101, 102, 108, 109, 110, 115, 128, 129, 164, 174, 176, 177, 179, 180,
			184, 185, 186, 188, 240, 241, 257, 258, 259, 264, 270, 275, 276, 277, 288, 290, 291, 292, 293, 299, 300, 302, 303, 325, 326, 327, 328, 329, 345,
			346, 347, 348, 349, 350, 351, 352, 384, 385, 386, 435, 436, 437, 438, 447, 448, 449, 450, 452, 454, 455, 456, 462, 464, 465, 466, 467, 468, 471,
			472, 490, 497, 501, 508, 537, 538, 539, 540, 572, 573, 574, 575, 576, 577, 578, 579, 580, 581, 592, 593, 596, 605, 629, 654, 655, 657, 658, 662,
			670, 671, 672, 673, 674, 675, 676, 681, 682, 683, 685, 686, 687, 713, 719, 727, 763, 811, 812, 813, 814, 836, 871, 872, 873, 874, 909, 919, 920,
			921, 922, 923, 926, 949, 961, 962, 965, 980, 1001, 1002, 1005, 1007, 1013, 1014, 1021
		};

		/// <summary>NPCID.Sets.ProjectileNPC (tModLoader 1.4.4.9): BurningSphere 25, ChaosBall 30, ChaosBallTim 665, WaterSphere 33, VileSpit 112,
		/// VileSpitEaterOfWorlds 666, FungiSpore 261, Spore 265, DetonatingBubble 371, SolarFlare 516, SolarGoop 519. AncientLight 522 is not
		/// in that set; it is still a flying shot. The energy ones (Solar Flare is absorbed only; the other four are reflected too):</summary>
		public const short BurningSphere = 25, ChaosBall = 30, WaterSphere = 33, SolarFlare = 516, ChaosBallTim = 665;
		public const short VileSpit = 112, VileSpitEaterOfWorlds = 666, AncientLight = 522;

		public static readonly short[] OrbNpcEnergy = { BurningSphere, ChaosBall, WaterSphere, SolarFlare, ChaosBallTim };

		/// <summary>Straight spits: reflected, never absorbed.</summary>
		public static readonly short[] OrbNpcPhysical = { VileSpit, VileSpitEaterOfWorlds };
	}
}
