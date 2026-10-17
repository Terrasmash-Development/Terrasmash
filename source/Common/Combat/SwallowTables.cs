using Terraria.ID;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// U08 (task d2c-swallow): which vanilla enemy gives Kirby which copy when he swallows it, and R15's demons. The proposal of
	/// phase 1 (TASK_REPORT.md of d2c-swallow, table U08), taken as is by the user's defaults (Drakin out by size); NpcSwallow
	/// passes it to the engine (mtb_set_swallow_copy). Every enemy not listed gives no copy (U08 "los enemigos normales que no son
	/// transformaciones curan vida"); since row 95 (2026-10-15) the listed ones heal too, and since row 128 (same day) the table also covers the enemies of the events. The copy is Melee's own neutral-B of that fighter (ftKb_SpecialN_800F1BAC with a FighterKind,
	/// ft/forward.h:92-118, the same numbers as MeleeRoster.Internal). Only Terraria.ID constants: the names are checked by the mod's
	/// compiler, the values by tModLoader's own metadata (the test stub was generated from it).
	/// </summary>
	public static class SwallowTables
	{
		/// <summary>FighterKind (ft/forward.h); -1 = no copy.</summary>
		public const int NoCopy = -1, FtMario = 0, FtFox = 1, FtCaptain = 2, FtDonkey = 3, FtKirby = 4, FtKoopa = 5, FtLink = 6, FtSeak = 7, FtNess = 8,
			FtPeach = 9, FtPopo = 10, FtNana = 11, FtPikachu = 12, FtSamus = 13, FtYoshi = 14, FtPurin = 15, FtMewtwo = 16, FtLuigi = 17, FtMars = 18,
			FtZelda = 19, FtCLink = 20, FtDrMario = 21, FtFalco = 22, FtPichu = 23, FtGameWatch = 24, FtGanon = 25, FtEmblem = 26;

		/// <summary>How sure the proposal is: High = the name or the mechanic says it; Medium = a clear theme; Low = a loose theme.</summary>
		public enum Confidence : byte { Low, Medium, High }

		public readonly struct Entry
		{
			public readonly int NpcType, CopyKind;
			public readonly Confidence Sure;
			/// <summary>True when R15's size gate (SwallowPolicy) keeps the enemy out: listed for the user, never swallowed.</summary>
			public readonly bool SizeBlocked;
			public readonly string Why;

			public Entry(int npcType, int copyKind, Confidence sure, string why, bool sizeBlocked = false)
			{
				NpcType = npcType; CopyKind = copyKind; Sure = sure; Why = why; SizeBlocked = sizeBlocked;
			}
		}

		/// <summary>The proposal, by copy (one enemy, one copy).</summary>
		public static readonly Entry[] Proposed =
		{
			// Mario: Fireball
			new(NPCID.FireImp, FtMario, Confidence.High, "casts fireballs (Burning Sphere)"),
			new(NPCID.Hellbat, FtMario, Confidence.Low, "a fire bat of the Underworld (On Fire!)"),
			new(NPCID.Lavabat, FtMario, Confidence.Low, "a lava bat (On Fire!)"),
			// Luigi: the green fireball (D10/R26: Cursed Inferno)
			new(NPCID.Clinger, FtLuigi, Confidence.High, "spits Cursed Flames: green fire, Luigi's own element in this mod"),
			// Dr. Mario: Megavitamins
			new(NPCID.DrManFly, FtDrMario, Confidence.High, "a doctor that throws flasks"),
			new(NPCID.ZombieDoctor, FtDrMario, Confidence.Medium, "a zombie dressed as a doctor (Halloween)"),
			// Bowser: Fire Breath (a Koopa is a turtle-dragon)
			new(NPCID.GiantTortoise, FtKoopa, Confidence.Medium, "a big tortoise with a spiked shell, like a Koopa"),
			new(NPCID.DD2DrakinT2, FtKoopa, Confidence.Medium, "a drake that breathes fire", sizeBlocked: true),
			new(NPCID.DD2DrakinT3, FtKoopa, Confidence.Medium, "a drake that breathes fire", sizeBlocked: true),
			// Peach: Toad (his counter releases spores)
			new(NPCID.ZombieMushroom, FtPeach, Confidence.High, "Spore Zombie: a mushroom creature full of spores"),
			new(NPCID.ZombieMushroomHat, FtPeach, Confidence.High, "Spore Zombie (hat): a mushroom creature full of spores"),
			new(NPCID.SporeSkeleton, FtPeach, Confidence.High, "Spore Skeleton: mushroom spores"),
			new(NPCID.FungiBulb, FtPeach, Confidence.Medium, "a mushroom plant that shoots spores"),
			new(NPCID.AnomuraFungus, FtPeach, Confidence.Medium, "a mushroom crab"),
			new(NPCID.SporeBat, FtPeach, Confidence.Medium, "a mushroom bat"),
			new(NPCID.MushiLadybug, FtPeach, Confidence.Low, "a mushroom ladybug"),
			// Yoshi: Egg Lay (he eats the foe)
			new(NPCID.ManEater, FtYoshi, Confidence.Medium, "a plant that bites and swallows"),
			new(NPCID.Snatcher, FtYoshi, Confidence.Medium, "a plant that bites and swallows"),
			new(NPCID.AngryTrapper, FtYoshi, Confidence.Medium, "a plant that bites and swallows"),
			new(NPCID.Lihzahrd, FtYoshi, Confidence.Low, "a reptile"),
			// Captain Falcon: Falcon Punch
			new(NPCID.BoneLee, FtCaptain, Confidence.Medium, "a martial-arts fighter"),
			new(NPCID.GrayGrunt, FtCaptain, Confidence.Low, "a Martian that punches"),
			// Ganondorf: Warlock Punch (dark)
			new(NPCID.RedDevil, FtGanon, Confidence.Medium, "a demon lord of the Underworld (Unholy Trident); a demon R15 lets Kirby eat"),
			new(NPCID.DiabolistRed, FtGanon, Confidence.Medium, "a dark caster of infernal fire"),
			new(NPCID.DiabolistWhite, FtGanon, Confidence.Medium, "a dark caster of infernal fire"),
			new(NPCID.Necromancer, FtGanon, Confidence.Low, "a dark caster (shadow beams)"),
			new(NPCID.NecromancerArmored, FtGanon, Confidence.Low, "a dark caster (shadow beams)"),
			// Mewtwo: Shadow Ball (and teleports)
			new(NPCID.Demon, FtMewtwo, Confidence.Medium, "throws dark Demon Scythes; a demon R15 lets Kirby eat"),
			new(NPCID.VoodooDemon, FtMewtwo, Confidence.Medium, "throws dark Demon Scythes; a demon R15 lets Kirby eat"),
			new(NPCID.GoblinSorcerer, FtMewtwo, Confidence.Medium, "throws purple Chaos Balls and teleports"),
			new(NPCID.ChaosElemental, FtMewtwo, Confidence.Medium, "a psychic-looking enemy that teleports"),
			// Zelda: Nayru's Love (magic)
			new(NPCID.RuneWizard, FtZelda, Confidence.Medium, "a rune mage"),
			new(NPCID.Tim, FtZelda, Confidence.Medium, "a wizard"),
			new(NPCID.DarkCaster, FtZelda, Confidence.Low, "a caster (water bolts)"),
			new(NPCID.Nymph, FtZelda, Confidence.Low, "an enchantress"),
			// Sheik: Needle Storm
			new(NPCID.Hornet, FtSeak, Confidence.Medium, "shoots stingers, like needles"),
			new(NPCID.MossHornet, FtSeak, Confidence.Medium, "shoots stingers, like needles"),
			new(NPCID.HornetFatty, FtSeak, Confidence.Medium, "shoots stingers, like needles"),
			new(NPCID.HornetHoney, FtSeak, Confidence.Medium, "shoots stingers, like needles"),
			new(NPCID.HornetLeafy, FtSeak, Confidence.Medium, "shoots stingers, like needles"),
			new(NPCID.HornetSpikey, FtSeak, Confidence.Medium, "shoots stingers, like needles"),
			new(NPCID.HornetStingy, FtSeak, Confidence.Medium, "shoots stingers, like needles"),
			new(NPCID.Psycho, FtSeak, Confidence.Medium, "a stealthy knife killer that vanishes"),
			new(NPCID.GoblinThief, FtSeak, Confidence.Low, "a nimble thief with a knife"),
			// Ness: PK Flash (psychic)
			new(NPCID.BrainScrambler, FtNess, Confidence.Medium, "a Martian 'brain scrambler'"),
			new(NPCID.NebulaBrain, FtNess, Confidence.Medium, "Nebula Floater: a floating brain"),
			new(NPCID.NebulaSoldier, FtNess, Confidence.Low, "Predictor: Nebula (mind) soldier"),
			new(NPCID.NebulaHeadcrab, FtNess, Confidence.Low, "Brain Suckler"),
			// Ice Climbers: Ice Shot (Popo; Nana is copied as Popo, ftCo_800BD9E0)
			new(NPCID.ZombieEskimo, FtPopo, Confidence.High, "a frozen zombie in a parka: an eskimo, like the Ice Climbers"),
			new(NPCID.ArmedZombieEskimo, FtPopo, Confidence.High, "a frozen zombie in a parka: an eskimo, like the Ice Climbers"),
			new(NPCID.IceElemental, FtPopo, Confidence.Medium, "shoots frost"),
			new(NPCID.IcyMerman, FtPopo, Confidence.Medium, "throws ice"),
			// Jigglypuff: Rollout
			new(NPCID.Tumbleweed, FtPurin, Confidence.High, "Angry Tumbleweed: it rolls at you"),
			new(NPCID.GiantShelly, FtPurin, Confidence.Medium, "rolls in its shell"),
			new(NPCID.GiantShelly2, FtPurin, Confidence.Medium, "rolls in its shell"),
			new(NPCID.SolarSroller, FtPurin, Confidence.Medium, "Sroller: it rolls"),
			new(NPCID.IceTortoise, FtPurin, Confidence.Low, "spins in its shell"),
			// Samus: Charge Shot
			new(NPCID.SkeletonCommando, FtSamus, Confidence.Medium, "fires rockets, like missiles"),
			new(NPCID.DeadlySphere, FtSamus, Confidence.Low, "a metal ball, like the Morph Ball"),
			// Fox: Blaster (and the reflector)
			new(NPCID.RayGunner, FtFox, Confidence.Medium, "a ray gun"),
			new(NPCID.MartianOfficer, FtFox, Confidence.Medium, "a ray gun and a force bubble (a reflector)"),
			new(NPCID.SkeletonSniper, FtFox, Confidence.Low, "a rifle"),
			// Falco: Blaster
			new(NPCID.VortexRifleman, FtFalco, Confidence.Medium, "Storm Diver: dives from the sky with a laser rifle"),
			new(NPCID.PirateDeadeye, FtFalco, Confidence.Low, "pistols"),
			new(NPCID.TacticalSkeleton, FtFalco, Confidence.Low, "a shotgun"),
			// Pikachu: Thunder Jolt
			new(NPCID.GigaZapper, FtPikachu, Confidence.High, "a Martian with an electric zapper"),
			new(NPCID.MartianTurret, FtPikachu, Confidence.High, "Tesla Turret: shoots electric bolts"),
			new(NPCID.DD2LightningBugT3, FtPikachu, Confidence.Medium, "Etherian Lightning Bug: shoots lightning"),
			// Pichu: Thunder Jolt (small, electric, hurts whoever touches it)
			new(NPCID.BlueJellyfish, FtPichu, Confidence.Medium, "an electric jellyfish"),
			new(NPCID.PinkJellyfish, FtPichu, Confidence.Medium, "an electric jellyfish"),
			new(NPCID.GreenJellyfish, FtPichu, Confidence.Medium, "an electric jellyfish"),
			new(NPCID.BloodJelly, FtPichu, Confidence.Low, "the Crimson jellyfish"),
			// Mr. Game & Watch: Chef
			new(NPCID.Butcher, FtGameWatch, Confidence.Low, "a butcher (meat) for the Chef's sausages"),
			new(NPCID.GingerbreadMan, FtGameWatch, Confidence.Low, "food"),
			// Link: Bow (Kirby's Link copy) / a sword
			new(NPCID.RustyArmoredBonesSword, FtLink, Confidence.High, "a sword (the name says so)"),
			new(NPCID.RustyArmoredBonesSwordNoArmor, FtLink, Confidence.High, "a sword (the name says so)"),
			new(NPCID.GoblinArcher, FtLink, Confidence.Medium, "a bow: Kirby's Link copy is the bow"),
			new(NPCID.ElfArcher, FtLink, Confidence.Medium, "a bow: Kirby's Link copy is the bow"),
			new(NPCID.CultistArcherBlue, FtLink, Confidence.Medium, "a bow: Kirby's Link copy is the bow"),
			new(NPCID.CultistArcherWhite, FtLink, Confidence.Medium, "a bow: Kirby's Link copy is the bow"),
			new(NPCID.ArmoredSkeleton, FtLink, Confidence.Low, "an armored skeleton warrior (a sword in its sprite, not checked)"),
			// Young Link: Fire Bow
			new(NPCID.SkeletonArcher, FtCLink, Confidence.Medium, "shoots flaming arrows: Young Link's copy is the fire bow"),
			new(NPCID.DD2GoblinT1, FtCLink, Confidence.Low, "Etherian Goblin: a small blade fighter"),
			new(NPCID.DD2GoblinT2, FtCLink, Confidence.Low, "Etherian Goblin: a small blade fighter"),
			new(NPCID.DD2GoblinT3, FtCLink, Confidence.Low, "Etherian Goblin: a small blade fighter"),
			// Marth: Shield Breaker (a sword)
			new(NPCID.EnchantedSword, FtMars, Confidence.High, "a living sword"),
			new(NPCID.BlueArmoredBonesSword, FtMars, Confidence.High, "a sword (the name says so)"),
			new(NPCID.PirateCorsair, FtMars, Confidence.Medium, "a cutlass"),
			// Roy: Flare Blade (a sword of fire)
			new(NPCID.HellArmoredBonesSword, FtEmblem, Confidence.High, "a sword (the name says so) from the hellish dungeon: a fire sword"),

			// Row 128 (user: Kirby also swallows event enemies and "hasta transformarse en los candidatos"): the event enemies the table did not
			// cover yet, by the same rules (one enemy, one copy; the theme of what it throws or wields). The earlier rows already hold the event
			// enemies Goblin Sorcerer / Archer / Thief, Pirate Corsair / Deadeye, the Martians, the Etherian Goblins and Lightning Bug, Gingerbread
			// Man, Elf Archer, Storm Diver, Sroller and the Nebula creatures. Events with no candidate here (no clear theme): Goblin Peon / Warrior,
			// Pirate Deckhand, Scarecrow, Splinterling, Hellhound, Zombie Elf, Present Mimic, the Etherian Bomber / Wyvern / Kobold / Wither Beast.
			// Goblin Army
			new(NPCID.ShadowFlameApparition, FtGanon, Confidence.Low, "a ghost of shadowflame, dark fire like Warlock Punch"),
			// Frost Legion (before this row it had no candidate at all)
			new(NPCID.SnowmanGangsta, FtFalco, Confidence.Low, "fires a tommy gun (bullets) at you"),
			new(NPCID.MisterStabby, FtSeak, Confidence.Low, "a snowman with a knife, like Sheik's"),
			new(NPCID.SnowBalla, FtPopo, Confidence.Medium, "throws snowballs: the Ice Climbers' Ice Shot"),
			// Pirate Invasion
			new(NPCID.PirateCrossbower, FtLink, Confidence.Medium, "a crossbow: Kirby's Link copy is the bow"),
			new(NPCID.PirateCaptain, FtCaptain, Confidence.Low, "a captain (the name), as Captain Falcon"),
			// Pumpkin Moon (before this row it had no candidate at all)
			new(NPCID.Poltergeist, FtNess, Confidence.Medium, "a poltergeist moves things with its mind: Ness' PSI"),
			// Lunar Events
			new(NPCID.SolarCorite, FtMario, Confidence.Low, "Solar Pillar: a flaming rock that charges, fire like the Hellbat and Lavabat"),
			new(NPCID.VortexHornet, FtSeak, Confidence.Low, "Storm Pillar: the Alien Hornet, a hornet like the other Hornets (stingers)"),
			// Old One's Army
			new(NPCID.DD2JavelinstT1, FtLink, Confidence.Low, "Etherian Javelin Thrower: throws javelins, Link's thrown weapons"),
			new(NPCID.DD2JavelinstT2, FtLink, Confidence.Low, "Etherian Javelin Thrower: throws javelins, Link's thrown weapons"),
			new(NPCID.DD2JavelinstT3, FtLink, Confidence.Low, "Etherian Javelin Thrower: throws javelins, Link's thrown weapons"),
			// Donkey Kong: the Yeti (Frost Moon) is the only ape-like enemy of Terraria, 38 x 78, so tall R15's size gate keeps it out: listed
			// for the user, never swallowed (Drakin's case); so Donkey Kong still has no swallowable candidate.
			new(NPCID.Yeti, FtDonkey, Confidence.Medium, "an ape-like brute of the Frost Moon", sizeBlocked: true),
			// Kirby: no candidate (copying Kirby gives nothing in Melee).
		};

		/// <summary>The copies the table gives (bit = FighterKind): what mtb_kirby_preload_copies loads after a creation (phase 2).</summary>
		public static readonly uint CopyMask = BuildCopyMask();

		private static uint BuildCopyMask()
		{
			uint m = 0;
			foreach (Entry e in Proposed)
				if (!e.SizeBlocked && IsCopyKind(e.CopyKind))
					m |= 1u << e.CopyKind;
			return m;
		}

		/// <summary>The copy an enemy gives (a FighterKind), or <see cref="NoCopy"/>: it heals instead.</summary>
		public static int CopyOf(int npcType)
		{
			foreach (Entry e in Proposed)
				if (e.NpcType == npcType)
					return e.SizeBlocked ? NoCopy : e.CopyKind;
			return NoCopy;
		}

		/// <summary>A copy Kirby can take with the native override (phase 2): a playable FighterKind, never Kirby (no ability) or Nana (copied as Popo).</summary>
		public static bool IsCopyKind(int kind) => kind >= FtMario && kind <= FtEmblem && kind != FtKirby && kind != FtNana;

		/// <summary>R15's demons ("pero también demonios"): eaten whatever their size (today all three fit the humanoid gate: 28 x 48).</summary>
		public static bool IsDemon(int npcType) => npcType == NPCID.Demon || npcType == NPCID.VoodooDemon || npcType == NPCID.RedDevil;
	}
}
