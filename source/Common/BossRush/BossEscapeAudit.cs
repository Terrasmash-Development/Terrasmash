// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>The player zone flags a boss AI reads (Player.ZoneCorrupt ...) that the sky arena never has.</summary>
	[Flags]
	public enum ArenaZones
	{
		None = 0,
		Corrupt = 1,
		Crimson = 2,
		Snow = 4,
		Jungle = 8,
		Ocean = 16,
		Temple = 32,
		/// <summary>The player stands above Main.worldSurface (the sky arena always does).</summary>
		AboveSurface = 64,
		Desert = 128,
		Dungeon = 256,
	}

	/// <summary>What the AI of one boss sees in one tick of the arena (the tests build these).</summary>
	public readonly struct EscapeSituation
	{
		/// <summary>Main.dayTime is false (the run holds midnight, NightRules).</summary>
		public readonly bool Night;
		/// <summary>The AI reads its target as dead: the player is in the engine's KO (LocalParticipantRegistry) or really dead.</summary>
		public readonly bool TargetReadDead;
		/// <summary>Boss to target, px.</summary>
		public readonly float Dx, Dy;
		/// <summary>The zones the player really has.</summary>
		public readonly ArenaZones Zones;

		public EscapeSituation(bool night, bool targetReadDead, float dx, float dy, ArenaZones zones)
		{
			Night = night; TargetReadDead = targetReadDead; Dx = dx; Dy = dy; Zones = zones;
		}

		public EscapeSituation With(bool? night = null, bool? targetReadDead = null, float? dx = null, float? dy = null, ArenaZones? zones = null)
			=> new(night ?? Night, targetReadDead ?? TargetReadDead, dx ?? Dx, dy ?? Dy, zones ?? Zones);
	}

	/// <summary>How the run answers one vanilla escape or despawn condition.</summary>
	public enum EscapeStatus
	{
		/// <summary>Already covered by the hotfix-bossrush layers (night, A timer, B target context, C leash, D re-summon).</summary>
		Handled,
		/// <summary>Reachable in the arena and not covered before: fixed by br-worms-loot.</summary>
		FixedNow,
		/// <summary>The condition cannot happen in the arena (and why).</summary>
		NotReachable,
		/// <summary>Not an escape: the AI only gets stronger (enrage); left as vanilla, the user decides.</summary>
		EnrageOnly,
	}

	/// <summary>
	/// br-worms-loot (user, 2026-10-15 22:28: "Brain of Cthulhu tambien sale que escapo" and "cada condicion de ESCAPE/DESPAWN de su
	/// AI que la arena puede disparar"): every way a vanilla boss of the roster leaves, shrinks away or gets angrier, read from the
	/// decompiled AI (product-builds/ans-grab/decomp/out_NPC_all.txt, raw line numbers), with the arena's answer. Terraria-free: the
	/// predicates are the decompiled conditions as arithmetic over <see cref="EscapeSituation"/>; <see cref="Fires"/> says whether the
	/// vanilla condition holds and <see cref="FiresInRun"/> whether it still holds with the run's guards (always night; the AI of an
	/// owned NPC keeps seeing P1 through the KO, BossFleeRules.KoTargetRule; the zone flags an owned Brain / Eater reads are forced,
	/// <see cref="ZonesFor"/>; the leash pulls a boss back before its exit distance, BossFleeRules layer C).
	///
	/// The finding of this task: the Brain of Cthulhu (aiStyle 54, :31720) and the Eater of Worlds (AI_006, :53935-53959) both read the
	/// target's Crimson / Corruption zone and, outside it, dive for good: the Brain falls with a growing push and leaves at 6000 px
	/// MANHATTAN from its target (:31455-31465, active = false; the table assumed Euclidean), the Eater runs straight down and removes
	/// itself below the middle of the underground. The Boss Rush arena hangs in the sky, which is in neither zone, so both left
	/// every time (the user's client.log of 2026-10-15 22:07-22:09: "Eater of Worlds despawned 3 times"; the Brain's "escaped").
	/// </summary>
	public static class BossEscapeAudit
	{
		/// <summary>The zone flags the host sets true on the local player for the whole AI of an owned NPC of this type, and puts back after it.</summary>
		public static ArenaZones ZonesFor(int npcType) => BossEnvironment.ForVanilla(npcType).Zones;

		/// <summary>What the condition does when it holds.</summary>
		public enum Effect { Leaves, Enrages }

		public sealed class Condition
		{
			public string BossId, What, Source, Arena;
			public Effect Effect;
			public EscapeStatus Status;
			/// <summary>The decompiled condition over the situation and the boss's type (the Eater's three types differ in nothing here).</summary>
			public Func<EscapeSituation, bool> Holds;
			/// <summary>The boss type whose guards apply (the roster's core).</summary>
			public int Type;
		}

		private static Condition C(string boss, int type, string what, Effect effect, EscapeStatus status, string source, string arena, Func<EscapeSituation, bool> holds)
			=> new() { BossId = boss, Type = type, What = what, Effect = effect, Status = status, Source = source, Arena = arena, Holds = holds };

		private const string File = "ans-grab out_NPC_all.txt";

		private static bool Far(in EscapeSituation s, BossFleeRules.DistanceMetric m, float px) => BossFleeRules.Distance(m, 0, 0, s.Dx, s.Dy) > px;

		/// <summary>The audit: at least one row per boss of <see cref="BossRushRoster.Default"/>.</summary>
		public static readonly IReadOnlyList<Condition> All = new[]
		{
			C("king-slime", BossRushRoster.KingSlime, "target dead or farther than 3000 px: EncourageDespawn(10) and the teleport to the world's corner", Effect.Leaves, EscapeStatus.Handled,
				File + " :22112-22137", "hotfix-bossrush: P1 kept through its KO, own 3000 px leash, the corner teleport lands in the arena", s => s.TargetReadDead || Far(s, BossFleeRules.DistanceMetric.Euclidean, 3000)),
			C("eye-of-cthulhu", BossRushRoster.EyeofCthulhu, "day, or target dead: EncourageDespawn(10)", Effect.Leaves, EscapeStatus.Handled,
				File + " :18734-18737", "always night + timer layer A + P1 kept through the KO", s => !s.Night || s.TargetReadDead),
			C("eater-of-worlds", BossRushRoster.EaterofWorldsHead, "target outside the Corruption / Crimson (or dead): runs straight down and deactivates itself below the middle of the underground", Effect.Leaves, EscapeStatus.FixedNow,
				File + " :53935-53959", "br-worms-loot: ZoneCorrupt forced true for the whole AI of an owned Eater segment, restored after it", s => s.TargetReadDead || !(s.Zones.HasFlag(ArenaZones.Corrupt) || s.Zones.HasFlag(ArenaZones.Crimson))),
			C("brain-of-cthulhu", BossRushRoster.BrainofCthulhu, "target outside the Crimson (or dead): a growing downward push, then active = false at 6000 px MANHATTAN from the target", Effect.Leaves, EscapeStatus.FixedNow,
				File + " :31720-31730, :31455-31465", "br-worms-loot: ZoneCrimson forced true for the whole AI of an owned Brain, restored after it; the leash now measures Manhattan 6000", s => s.TargetReadDead || !s.Zones.HasFlag(ArenaZones.Crimson) || Far(s, BossFleeRules.DistanceMetric.Manhattan, 6000)),
			C("queen-bee", BossRushRoster.QueenBee, "target dead: ai[0] = 5, flies off with EncourageDespawn(10); far (3000 px): charges (not a flight); the jungle and the surface only make it more aggressive", Effect.Leaves, EscapeStatus.Handled,
				File + " :29166-29245", "P1 kept through the KO + timer layer A", s => s.TargetReadDead),
			C("queen-bee", BossRushRoster.QueenBee, "target outside the jungle or the bee above the surface: aggression score up to 2 (more attacks, faster charges, earlier stingers; :29171-29182)", Effect.Enrages, EscapeStatus.FixedNow,
				File + " :29171-29182", "round 2 (G15): ZoneJungle true and worldSurface 0 for the AI of an owned Queen Bee (Calamity's QueenBeeAI reads the same two)", s => !s.Zones.HasFlag(ArenaZones.Jungle) || s.Zones.HasFlag(ArenaZones.AboveSurface)),
			C("skeletron", BossRushRoster.SkeletronHead, "target dead or 2000 px away on an axis: ai[1] = 3 for good; day: ai[1] = 2 (the dawn rage)", Effect.Leaves, EscapeStatus.Handled,
				File + " :20544-20552", "always night + P1 kept through the KO + 2000 px per axis leash + ai[1] = 3 cleared", s => s.TargetReadDead || !s.Night || Far(s, BossFleeRules.DistanceMetric.Chebyshev, 2000)),
			C("deerclops", BossRushRoster.Deerclops, "target dead or 2400 px away: retreats home (state 6); with no snow it cannot turn back until the player is within 480 px of its spawn tile, but it teleports home and chases again by itself (state 7)", Effect.Leaves, EscapeStatus.Handled,
				File + " :43385-43389, :43060-43100", "P1 kept through the KO + 2400 px leash", s => s.TargetReadDead || Far(s, BossFleeRules.DistanceMetric.Euclidean, 2400)),
			C("queen-slime", BossRushRoster.QueenSlimeBoss, "target dead or 500 tiles away horizontally (8000 px): EncourageDespawn(10)", Effect.Leaves, EscapeStatus.Handled,
				File + " :44702-44707", "P1 kept through the KO + timer layer A; 8000 px is farther than anything in the arena", s => s.TargetReadDead || Math.Abs(s.Dx) > 8000),
			C("the-twins", BossRushRoster.Retinazer, "day or target dead: EncourageDespawn(10) (both eyes)", Effect.Leaves, EscapeStatus.Handled,
				File + " :25326-25329, :25971-25974", "always night + P1 kept through the KO + timer layer A", s => !s.Night || s.TargetReadDead),
			C("the-destroyer", BossRushRoster.TheDestroyer, "day or target dead: dives with +1 gravity and, below the underground's top, deactivates every aiStyle 37 NPC", Effect.Leaves, EscapeStatus.Handled,
				File + " :51510-51527", "always night + P1 kept through the KO (head and every segment are owned); its spawn point is the other fix of this task (BossSpawn)", s => !s.Night || s.TargetReadDead),
			C("skeletron-prime", BossRushRoster.SkeletronPrime, "target dead or 6000 px away on an axis: ai[1] = 3 for good; day: ai[1] = 2", Effect.Leaves, EscapeStatus.Handled,
				File + " :26554-26562", "always night + P1 kept through the KO + 6000 px per axis leash + ai[1] = 3 cleared", s => s.TargetReadDead || !s.Night || Far(s, BossFleeRules.DistanceMetric.Chebyshev, 6000)),
			C("plantera", BossRushRoster.Plantera, "target dead: flees (moves away, its timer is not refreshed)", Effect.Leaves, EscapeStatus.Handled,
				File + " :30767-30779", "P1 kept through the KO + timer layer A", s => s.TargetReadDead),
			C("plantera", BossRushRoster.Plantera, "target outside the jungle, above the surface or below the underworld's top: ENRAGED (speed +8, defense and damage x2)", Effect.Enrages, EscapeStatus.FixedNow,
				File + " :30820-30825, :30874-30881", "round 2 (G15): ZoneJungle true and Main.worldSurface 0 for the whole AI of an owned Plantera / hook (BossEnvironment)", s => !s.Zones.HasFlag(ArenaZones.Jungle) || s.Zones.HasFlag(ArenaZones.AboveSurface)),
			C("golem", BossRushRoster.Golem, "target dead after a retry or 3000 px MANHATTAN away: active = false", Effect.Leaves, EscapeStatus.Handled,
				File + " :13162-13172", "P1 kept through the KO + 3000 px Manhattan leash", s => s.TargetReadDead || Far(s, BossFleeRules.DistanceMetric.Manhattan, 3000)),
			C("golem", BossRushRoster.Golem, "target outside the temple and the jungle, or above the surface: balance x2 (enraged)", Effect.Enrages, EscapeStatus.FixedNow,
				File + " :12912-12915", "round 2 (G15): jungle + temple zones and worldSurface 0 for the AI of an owned Golem part (vanilla; with Calamity's GolemAI its Lihzahrd-wall test is not done)", s => !(s.Zones.HasFlag(ArenaZones.Temple) || s.Zones.HasFlag(ArenaZones.Jungle)) || s.Zones.HasFlag(ArenaZones.AboveSurface)),
			C("duke-fishron", BossRushRoster.DukeFishron, "target dead or 5600 px away: EncourageDespawn(10)", Effect.Leaves, EscapeStatus.Handled,
				File + " :50333-50342", "P1 kept through the KO + timer layer A + 5600 px leash", s => s.TargetReadDead || Far(s, BossFleeRules.DistanceMetric.Euclidean, 5600)),
			C("duke-fishron", BossRushRoster.DukeFishron, "target outside the ocean (above the surface, or away from the beaches): enraged", Effect.Enrages, EscapeStatus.FixedNow,
				File + " :50353", "round 2 (G15): worldSurface = the world's height and maxTilesX narrowed to the target's X + 6400 px for the AI of an owned Duke", s => !s.Zones.HasFlag(ArenaZones.Ocean)),
			C("empress-of-light", BossRushRoster.HallowBoss, "an Empress that began enraged (summoned by day, or in a Remix world above the surface) leaves at night; target dead or 6400 px away: fades out and active = false", Effect.Leaves, EscapeStatus.NotReachable,
				File + " :46405-46425, :47060-47125, :45507-45534", "ShouldEmpressBeEnraged is Main.dayTime outside Remix worlds and the run holds midnight; P1 kept through the KO; 6400 px is beyond the arena", s => s.TargetReadDead || Math.Abs(s.Dx) > 6400 || Math.Abs(s.Dy) > 6400),
			C("empress-of-light", BossRushRoster.HallowBoss, "the day form (ShouldEmpressBeEnraged: Main.dayTime; Remix: above the surface): 9999 contact and projectile damage, expert patterns", Effect.Enrages, EscapeStatus.FixedNow,
				File + " :45507-45534, :46142-46146", "always night; round 2 (G15): ai[3] 2 -> 0 and 3 -> 1 before her AI, and in a Remix world rage mode off and worldSurface 0 during it", s => !s.Night),
			C("lunatic-cultist", BossRushRoster.CultistBoss, "target dead or inactive, or 5600 px away, after a retry: active = false (and its clones with it)", Effect.Leaves, EscapeStatus.Handled,
				File + " :68366-68376", "P1 kept through the KO + 5600 px leash", s => s.TargetReadDead || Far(s, BossFleeRules.DistanceMetric.Euclidean, 5600)),
			C("moon-lord", BossRushRoster.MoonLordCore, "its parts deactivate when the core is gone; the core leaves when no player is alive", Effect.Leaves, EscapeStatus.Handled,
				File + " :37328, :37788, :37882, :37932, :38017, :38064", "P1 kept through the KO (the core's own reads); the family is brought back as a whole by the leash", s => s.TargetReadDead),
		};

		/// <summary>The conditions of one boss.</summary>
		public static IEnumerable<Condition> Of(string bossId)
		{
			foreach (Condition c in All)
				if (c.BossId == bossId)
					yield return c;
		}

		/// <summary>Does the vanilla AI take this exit in this situation (no guard at all).</summary>
		public static bool Fires(Condition c, in EscapeSituation s) => c.Holds(s);

		/// <summary>
		/// The same condition with the run's guards: night is held; an owned NPC's reads of the target are never "dead" through the
		/// engine KO (a REAL Terraria death, <paramref name="reallyDead"/>, still is); the zone flags of <see cref="ZonesFor"/> are set;
		/// a boss that went past its exit minus the margin was pulled back before the AI could see it.
		/// </summary>
		public static bool FiresInRun(Condition c, in EscapeSituation s, bool forceZones = true, bool reallyDead = false)
		{
			EnvironmentLie lie = forceZones ? BossEnvironment.ForVanilla(c.Type) : default;
			ArenaZones zones = s.Zones | lie.Zones;
			if (lie.Surface == SurfaceLie.Zero)
				zones &= ~ArenaZones.AboveSurface;                        // "the target is above the surface" is false with worldSurface 0
			if (lie.Surface == SurfaceLie.Deep && lie.NarrowBandPx > 0)
				zones |= ArenaZones.Ocean;                                // the ocean clause is false with the world deep and narrowed
			float dx = s.Dx, dy = s.Dy;
			BossFleeRules.ExitRule rule = BossFleeRules.ExitRuleFor(c.Type);
			if (BossFleeRules.NeedsPullBack(dx, dy, 0, 0, in rule))
			{
				var (px, py) = BossFleeRules.PullBack(dx, dy, 0, 0, in rule);
				dx = px; dy = py;
			}
			var guarded = new EscapeSituation(true, reallyDead, dx, dy, zones);
			return c.Holds(guarded);
		}
	}
}
