// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// Bosses never flee during a boss rush (user request 2026-10-15, v2: "no deberían huir y deben quedarse toda la pelea";
	/// R2 of review R1 finding 3 and R3 of review R2 findings 1-3: the direct exits, the real metric, safe relocation, the
	/// family and the encounter's progress). How vanilla makes a boss leave (tModLoader 1.4.4.9 decompile, Terraria.NPC,
	/// product-builds/ans-bossrush/decomp/out_NPC_all.txt, line numbers below):
	///  A. the timer: the AI asks to leave (EncourageDespawn(n) cuts timeLeft to n and sets despawnEncouraged, or it writes
	///     timeLeft) and NPC.CheckActive deactivates the NPC when timeLeft reaches 0. Layer A (<see cref="TimeLeftAfterAi"/>, after
	///     every AI, before CheckActive): timeLeft back to the full value, despawnEncouraged cleared.
	///  B. the target: some AIs deactivate themselves directly (active = false) when their target is dead or inactive after a
	///     TargetClosest retry: the Lunatic Cultist (AI_084 :68364-68377), Golem (AI_045 :13162-13173), and the ones that leave
	///     through the timer when the target is dead. Layer B (<see cref="TargetIsValid"/>, before every AI): an invalid, dead or
	///     inactive target becomes the local player, who is active and never dead in a run (TerrasmashSystem's PreKill).
	///     hotfix-bossrush (item 1): with the participant registry on (Hit Bridge > Experimental Extra Fighter Targeting, or a
	///     Wall of Flesh), a native engine KO of P1 made every vanilla AI read P1 as dead (LocalParticipantRegistry.ReadEligibility,
	///     through LocalParticipantConsumers' IL rewrite) from the KO to the engine's respawn, so layer B's real-field check passed
	///     and the AI still took its "target dead" branch. <see cref="KoTargetRule"/>: an AI of an NPC the run owns keeps P1.
	///  C. the distance: the direct exits also fire by DISTANCE TO THE TARGET, each AI with its own metric: the Cultist at 5600 px
	///     (Euclidean, :68364-68377), Golem at 3000 px MANHATTAN (|dx| + |dy|, :13166-13172), the Brain of Cthulhu at 6000 px MANHATTAN
	///     (br-worms-loot: ans-grab :31455-31465, |dx| + |dy|; it was read as Euclidean), Deerclops' leave sequence at 2400 px (:43389, then :43326-43330 active = false), Duke Fishron 5600 px
	///     (:50333-50342, timer). Layer C (<see cref="NeedsPullBack"/>, <see cref="PullBack"/>, <see cref="TryFindFreeSpot"/>,
	///     before the AI of a core): the real distance from the boss to ITS TARGET is measured with that AI's metric on both axes
	///     and, past the exit minus a margin, the boss is brought back toward the target to land well inside; the whole family
	///     of the stage (every NPC the run owns: parts, segments, minions) moves by the same offset in the same tick, so a worm
	///     keeps its chain and Moon Lord its parts, and the move is allowed only at a spot where EVERY member's hitbox is free of
	///     solid tiles (<see cref="FamilyFree"/>, walking back toward the target until one is found; none found = no relocation,
	///     layers A, B and D remain; R4, review R3 finding 1). A mod boss nobody read gets a 4000 px Euclidean net.
	///  D. the net: a boss that still disappears without dying is "gone" for the director, which restarts the stage (up to
	///     MaxRetries); the family comes back WITH THE PROGRESS IT HAD, member by member (<see cref="FamilyLifeMemory"/>, R4,
	///     review R3 finding 2): the memory counts the members ALIVE per type (a destroyed hand or limb stops counting at once, and
	///     a type with nobody alive counts zero), so the first N arrivals of a type are its N survivors and get their life (one of
	///     a type: its exact life; several, worm segments or Moon Lord's hands: that type's fraction, <see cref="ResummonLifeFor"/>);
	///     every arrival beyond N stands for a destroyed member: a core comes back with 1 HP (it must still die for the win), a
	///     part does not come back at all. No per-type "killed" flag exists, so a dead Eater segment never zeroes the healthy ones.
	/// The day flights (Eye of Cthulhu, the Destroyer, Skeletron and Prime's dawn enrage, the Empress's day form) are removed by
	/// the always-night rule (<see cref="NightRules"/>). Terraria-free.
	/// </summary>
	public static class BossFleeRules
	{
		/// <summary>Terraria's NPC.activeTime: the timeLeft a boss has while a player is near (the full timer).</summary>
		public const int ActiveTime = 750;

		/// <summary>The timeLeft to write after the AI of an NPC the run owns (always the full timer: the flight never completes).</summary>
		public static int TimeLeftAfterAi(int timeLeftNow, bool owned, bool running)
			=> owned && running ? Math.Max(timeLeftNow, ActiveTime) : timeLeftNow;

		/// <summary>despawnEncouraged after the AI of an NPC the run owns: never.</summary>
		public static bool DespawnEncouragedAfterAi(bool encouragedNow, bool owned, bool running) => owned && running ? false : encouragedNow;

		// ---------------------------------------------------------------- layer B: the target

		/// <summary>Terraria's "no target" index (NPC.target == 255) and the player array size.</summary>
		public const int NoTarget = 255, MaxPlayers = 255;

		/// <summary>A target index the AIs accept: inside the player array, that player active and not dead.</summary>
		public static bool TargetIsValid(int target, bool targetActive, bool targetDead)
			=> target >= 0 && target < MaxPlayers && targetActive && !targetDead;

		// ---------------------------------------------------------------- layer C: the exit distances and the leash

		/// <summary>How an AI measures the distance to its target (the decompiled check). Chebyshev: the larger axis (|dx| or |dy| over the limit).</summary>
		public enum DistanceMetric { Euclidean, Manhattan, Chebyshev }

		/// <summary>One AI's direct exit: its metric, the distance at which it leaves, and where that was read.</summary>
		public readonly struct ExitRule
		{
			public readonly DistanceMetric Metric;
			public readonly float ExitPx;
			public readonly string Source;
			public ExitRule(DistanceMetric metric, float exitPx, string source) { Metric = metric; ExitPx = exitPx; Source = source; }
			/// <summary>The distance at which the leash acts: the exit minus the margin (the AI must never see its threshold).</summary>
			public float TriggerPx => ExitPx - ExitMarginPx;
			/// <summary>Where a pulled-back boss lands: inside the trigger by <see cref="PullInsidePx"/>.</summary>
			public float LandPx => ExitPx - ExitMarginPx - PullInsidePx;
			public override string ToString() => $"{Metric} {ExitPx:F0} px ({Source})";
		}

		/// <summary>The margin under every exit (a tick of movement, rounding of the AI's own reads) and how far inside a boss lands.</summary>
		public const float ExitMarginPx = 200f, PullInsidePx = 400f;

		/// <summary>Vanilla's exit distances read from the decompile (px from the boss's target; Golem's is a Manhattan distance).</summary>
		public const float CultistExitPx = 5600f, FishronExitPx = 5600f, BrainExitPx = 6000f, DeerclopsExitPx = 2400f, GolemExitManhattanPx = 3000f;

		/// <summary>
		/// hotfix-bossrush (item 1), out_NPC_all.txt of product-builds/ans-grab/decomp (raw line numbers): King Slime (aiStyle 15)
		/// leaves past 3000 px Euclidean (:22112-22137: EncourageDespawn(10) and its teleport to the world's corner); Skeletron
		/// (aiStyle 11) past 2000 px on either axis (:20545-20550: ai[1] = 3, never reset); Skeletron Prime (aiStyle 32) past 6000 px
		/// on either axis (:26554-26560: the same ai[1] = 3). With the 4000 px net a pulled-back King Slime landed at 3400 px,
		/// still past its 3000: its AI armed the corner teleport again and the leash and the teleport took turns for good (the
		/// user's client.log 20:23:54-20:24:15: 55,7xx px every second).
		/// </summary>
		public const float KingSlimeExitPx = 3000f, SkeletronExitAxisPx = 2000f, PrimeExitAxisPx = 6000f;

		/// <summary>The net for an AI nobody read (a mod boss): Euclidean, well under the vanilla exits.</summary>
		public const float DefaultExitPx = 4000f;

		/// <summary>Where a player can stand inside the blast-zone box, relative to the anchor (FinalDestinationShape x 3.5 px): the worst cases the tests use.</summary>
		public const float PlayerReachPx = 246f * 3.5f, PlayerUpPx = 188f * 3.5f, PlayerDownPx = 140f * 3.5f;

		/// <summary>The exit rule of a boss type (the roster's NPCID values).</summary>
		public static ExitRule ExitRuleFor(int npcType) => npcType switch
		{
			BossRushRoster.CultistBoss => new ExitRule(DistanceMetric.Euclidean, CultistExitPx, "AI_084 :68364-68377, decompiled"),
			BossRushRoster.DukeFishron => new ExitRule(DistanceMetric.Euclidean, FishronExitPx, "AI_069 :50333-50342, decompiled (timer)"),
			BossRushRoster.BrainofCthulhu => new ExitRule(DistanceMetric.Manhattan, BrainExitPx, "aiStyle 54 ans-grab :31455-31465 (|dx| + |dy| > 6000), decompiled"),
			BossRushRoster.Deerclops => new ExitRule(DistanceMetric.Euclidean, DeerclopsExitPx, "AI_123 :43389, decompiled"),
			BossRushRoster.Golem or BossRushRoster.GolemHead or BossRushRoster.GolemHeadFree => new ExitRule(DistanceMetric.Manhattan, GolemExitManhattanPx, "AI_045 :13166-13172, decompiled"),
			BossRushRoster.KingSlime => new ExitRule(DistanceMetric.Euclidean, KingSlimeExitPx, "aiStyle 15 :22112-22137, decompiled"),
			BossRushRoster.SkeletronHead => new ExitRule(DistanceMetric.Chebyshev, SkeletronExitAxisPx, "aiStyle 11 :20545-20550, decompiled"),
			BossRushRoster.SkeletronPrime => new ExitRule(DistanceMetric.Chebyshev, PrimeExitAxisPx, "aiStyle 32 :26554-26560, decompiled"),
			_ => new ExitRule(DistanceMetric.Euclidean, DefaultExitPx, "synthetic net"),
		};

		public static float Distance(DistanceMetric metric, float ax, float ay, float bx, float by)
		{
			float dx = bx - ax, dy = by - ay;
			return metric switch
			{
				DistanceMetric.Manhattan => Math.Abs(dx) + Math.Abs(dy),
				DistanceMetric.Chebyshev => Math.Max(Math.Abs(dx), Math.Abs(dy)),
				_ => MathF.Sqrt(dx * dx + dy * dy),
			};
		}

		/// <summary>A boss farther from its target than the rule's trigger (both axes, the AI's own metric) is brought back.</summary>
		public static bool NeedsPullBack(float bossX, float bossY, float targetX, float targetY, in ExitRule rule)
		{
			float d = Distance(rule.Metric, targetX, targetY, bossX, bossY);
			return float.IsFinite(d) && d > rule.TriggerPx;
		}

		/// <summary>
		/// The point to put the boss at: on the line from the target to the boss, at the rule's landing distance in the rule's own
		/// metric (the same direction, so a circling boss keeps its side; both metrics are homogeneous, so scaling the offset works).
		/// A boss exactly on its target comes back above it.
		/// </summary>
		public static (float X, float Y) PullBack(float bossX, float bossY, float targetX, float targetY, in ExitRule rule)
		{
			float dx = bossX - targetX, dy = bossY - targetY;
			float d = Distance(rule.Metric, 0, 0, dx, dy);
			float land = Math.Max(0f, rule.LandPx);
			if (d < 1e-3f)
				return (targetX, targetY - land);
			float s = land / d;
			return (targetX + dx * s, targetY + dy * s);
		}

		/// <summary>The walk back toward the target looking for a free hitbox: the step and the most steps (64 x 32 px = 2048 px).</summary>
		public const float FreeSpotStepPx = 32f;
		public const int FreeSpotMaxSteps = 64;

		/// <summary>
		/// From the wanted point toward the target, the first spot whose hitbox is free of solid tiles (<paramref name="isFree"/>:
		/// Terraria's Collision.SolidCollision on the NPC's real size, a fake grid in the tests), never closer to the target than one
		/// step. False when no free spot exists on that line: the boss is NOT relocated (layers A, B and D remain).
		/// </summary>
		public static bool TryFindFreeSpot(float wantX, float wantY, float targetX, float targetY, Func<float, float, bool> isFree, out (float X, float Y) spot)
		{
			spot = (wantX, wantY);
			float dx = targetX - wantX, dy = targetY - wantY;
			float d = MathF.Sqrt(dx * dx + dy * dy);
			float ux = d < 1e-3f ? 0f : dx / d, uy = d < 1e-3f ? 0f : dy / d;
			for (int i = 0; i <= FreeSpotMaxSteps; i++)
			{
				float walked = i * FreeSpotStepPx;
				if (walked > d - FreeSpotStepPx && i > 0)
					break;   // never onto the target
				float x = wantX + ux * walked, y = wantY + uy * walked;
				if (isFree(x, y))
				{
					spot = (x, y);
					return true;
				}
			}
			return false;
		}

		// ---------------------------------------------------------------- hotfix-bossrush (item 1): the leave states vanilla never undoes

		/// <summary>King Slime's aiStyle: its "leave" teleport is a state of its own AI (ai[1] = 5), not the timer layer A undoes.</summary>
		public const int KingSlimeAiStyle = 15, SkeletronAiStyle = 11, PrimeAiStyle = 32;

		/// <summary>
		/// King Slime's leave teleport (aiStyle 15, :22127-22137): with its target dead or past 3000 px it sets ai[1] = 5 and the
		/// destination localAI[1] = Main.maxTilesX * 16, localAI[2] = Main.maxTilesY * 16 (the world's bottom-right corner), and 60
		/// ticks later puts its Bottom there (:22258). Its normal teleport uses the same ai[1] = 5 with a spot near the player, so the
		/// corner destination is what tells them apart.
		/// </summary>
		public static bool IsLeaveTeleport(float ai1, float destX, float destY, float worldRightPx, float worldBottomPx)
			=> ai1 == 5f && destX >= worldRightPx - 1f && destY >= worldBottomPx - 1f;

		/// <summary>
		/// Skeletron (aiStyle 11, :20545-20550) and Skeletron Prime (aiStyle 32, :26554-26560) set ai[1] = 3 when their target is dead
		/// or past their axis limit and vanilla never sets it back: they sink with EncourageDespawn for good (layer A only keeps them
		/// in the world, sinking). During a run the state is cleared once the target is valid and inside the limit minus the margin.
		/// </summary>
		public static bool ClearsStickyLeave(int aiStyle, float ai1, bool targetValid, float axisDistance)
		{
			if (ai1 != 3f || !targetValid || !float.IsFinite(axisDistance))
				return false;
			float limit = aiStyle == SkeletronAiStyle ? SkeletronExitAxisPx : aiStyle == PrimeAiStyle ? PrimeExitAxisPx : -1f;
			return limit > 0f && axisDistance < limit - ExitMarginPx;
		}

		/// <summary>
		/// hotfix-bossrush R2 (review R1, finding 2): where King Slime's rescue teleport may land. Candidates every
		/// <paramref name="stepPx"/> along the arena (anchor x +- <paramref name="halfRangePx"/>), each on the ground there
		/// (<paramref name="surfaceAt"/>: the top of the floor in that column, NaN = none), with the boss's box at its size on
		/// reappearing (<paramref name="bossW"/> x <paramref name="bossH"/>, its Bottom on the surface, lifted 2 px); a candidate counts
		/// only when that box is free of solid tiles (<paramref name="boxFree"/>) and clear of every live player's box grown by
		/// <paramref name="playerMarginPx"/>. Of those, the one farthest from the nearest player (edge to edge, horizontally), the
		/// nearest to the anchor on a tie. False: no spot at all (the host then gives the jump up: King Slime stays where it is).
		/// </summary>
		public static bool TryFindLanding(float anchorX, float halfRangePx, float stepPx, float bossW, float bossH, IReadOnlyList<Box> players,
		                                  float playerMarginPx, Func<float, float> surfaceAt, Func<Box, bool> boxFree, out float bottomX, out float bottomY)
		{
			bottomX = bottomY = float.NaN;
			if (!(stepPx > 0f) || !(halfRangePx >= 0f) || !(bossW > 0f) || !(bossH > 0f))
				return false;
			int steps = (int)Math.Floor(halfRangePx / stepPx);
			float bestGap = float.NegativeInfinity, bestOff = float.PositiveInfinity;
			bool found = false;
			for (int k = -steps; k <= steps; k++)
			{
				float x = anchorX + k * stepPx;
				float y = surfaceAt(x);
				if (!float.IsFinite(y))
					continue;
				Box box = LandingBox(x, y, bossW, bossH);
				if (!LandingClear(in box, players, playerMarginPx) || !boxFree(box))
					continue;
				float gap = float.PositiveInfinity;
				if (players != null)
					foreach (Box p in players)
						gap = Math.Min(gap, Math.Max(0f, Math.Max(p.X - (box.X + box.W), box.X - (p.X + p.W))));
				float off = Math.Abs(x - anchorX);
				if (gap > bestGap || (gap == bestGap && off < bestOff))
				{
					found = true;
					bestGap = gap;
					bestOff = off;
					bottomX = x;
					bottomY = y;
				}
			}
			return found;
		}

		/// <summary>The boss's box when its Bottom is put on (x, y) (NPC.Bottom = the destination), lifted 2 px off the surface.</summary>
		public static Box LandingBox(float bottomX, float bottomY, float w, float h) => new(bottomX - w * 0.5f, bottomY - h - 2f, w, h);

		/// <summary>The boss's box at a landing touches no live player's box grown by the margin.</summary>
		public static bool LandingClear(in Box boss, IReadOnlyList<Box> players, float marginPx)
		{
			if (players == null)
				return true;
			foreach (Box p in players)
				if (boss.X < p.X + p.W + marginPx && boss.X + boss.W > p.X - marginPx && boss.Y < p.Y + p.H + marginPx && boss.Y + boss.H > p.Y - marginPx)
					return false;
			return true;
		}

		/// <summary>King Slime's size when it reappears: 98 x 92 times its scale without the teleport's shrink (aiStyle 15, decompiled: life share x 0.5 + 0.75, x (2 - lost share) in a "for the worthy" world).</summary>
		public static (float W, float H) KingSlimeFullSize(int life, int lifeMax, bool getGoodWorld)
		{
			float share = lifeMax > 0 ? Math.Clamp(life / (float)lifeMax, 0f, 1f) : 1f;
			float scale = share * 0.5f + 0.75f;
			if (getGoodWorld)
				scale *= 2f - (1f - share);
			return (98f * scale, 92f * scale);
		}

		/// <summary>Players' margin around a landing (two tiles) and the candidates' step (one tile).</summary>
		public const float LandingPlayerMarginPx = 32f, LandingStepPx = 16f;

		/// <summary>How long an armed rescue jump may wait for a free landing (2 s) before it is given up.</summary>
		public const int RescueHoldTicks = 120;

		/// <summary>What happens before King Slime's AI while its rescue jump is armed (the players move during its 60 ticks of shrink).</summary>
		public enum RescueAction { Keep, Retarget, Hold, Cancel }

		/// <summary>The destination still free: keep it; else another free landing: retarget; none: hold the jump (ai[0] under 60), at most <see cref="RescueHoldTicks"/>, then cancel it.</summary>
		public static RescueAction RescueBeforeAi(bool destinationFree, bool otherLanding, int heldTicks)
			=> destinationFree ? RescueAction.Keep : otherLanding ? RescueAction.Retarget : heldTicks < RescueHoldTicks ? RescueAction.Hold : RescueAction.Cancel;

		/// <summary>King Slime jumps when its AI counts ai[0] to 60 (:22231-22258): held at 58, the AI's own +1 stays under 60.</summary>
		public static float HeldAi0(float ai0) => Math.Min(ai0, 58f);

		// ---------------------------------------------------------------- layer D: the re-summon

		/// <summary>The life a re-summoned core gets: what it had, never above its max, at least 1 (0 or less remembered = full).</summary>
		public static int ResummonLife(int rememberedLife, int lifeMax)
			=> rememberedLife <= 0 ? lifeMax : Math.Clamp(rememberedLife, 1, Math.Max(1, lifeMax));

		/// <summary>
		/// The life a re-summoned NPC of a type gets from the family's memory (per type: how many were alive, their lives' sum and
		/// their maxes' sum, the last exact life seen): one of a type keeps its exact life; several of a type (worm segments, Moon
		/// Lord's hands, Skeletron's hands, the Cultist's clones) keep that type's FRACTION of life, so the encounter's progress is
		/// restored across the re-spawned family. A core type that had already died comes back with 1 HP (<see cref="KilledLife"/>).
		/// </summary>
		public static int ResummonLifeFor(int count, long sumLife, long sumMax, int lastExactLife, int lifeMax)
		{
			if (count <= 0 || sumMax <= 0)
				return Math.Max(1, lifeMax);
			if (count == 1)
				return ResummonLife(lastExactLife, lifeMax);
			double fraction = Math.Clamp((double)sumLife / sumMax, 0.0, 1.0);
			return Math.Clamp((int)Math.Round(lifeMax * fraction), 1, Math.Max(1, lifeMax));
		}

		/// <summary>A core type that was already killed before the flight comes back as good as dead: one hit.</summary>
		public const int KilledLife = 1;

		/// <summary>What a re-summoned member gets (R4 of review R3, finding 2).</summary>
		public enum ArrivalFate
		{
			/// <summary>One of the members that were alive at the flight: its exact life or its type's fraction.</summary>
			Restored,
			/// <summary>A core beyond the living count (it had died): 1 HP, it must still be killed for the win.</summary>
			AsGoodAsDead,
			/// <summary>A part beyond the living count (it had been destroyed): it stays dead (despawned without loot).</summary>
			Despawn,
		}

		/// <summary>
		/// The life of the <paramref name="arrivalIndex"/>-th re-summoned member of a type (0-based, in order of appearance after
		/// the flight), from that type's memory: how many were ALIVE at the flight (<paramref name="aliveCount"/>), their lives' and
		/// maxes' sums and the last exact life. The first <paramref name="aliveCount"/> arrivals are the survivors and get their
		/// progress (<see cref="ResummonLifeFor"/>); every arrival beyond that count stands for a member that had been destroyed:
		/// a core comes back with <see cref="KilledLife"/> (it must still die for the win), a part does not come back at all. So
		/// killing one of Skeletron's two hands or a Prime limb is kept, and a killed Eater body never zeroes the healthy ones.
		/// </summary>
		public static int ResummonArrival(int arrivalIndex, int aliveCount, long sumLife, long sumMax, int lastExactLife, int lifeMax, bool core, out ArrivalFate fate)
		{
			if (arrivalIndex < Math.Max(0, aliveCount))
			{
				fate = ArrivalFate.Restored;
				return ResummonLifeFor(aliveCount, sumLife, sumMax, lastExactLife, lifeMax);
			}
			fate = core ? ArrivalFate.AsGoodAsDead : ArrivalFate.Despawn;
			return core ? KilledLife : 0;
		}

		/// <summary>
		/// A flight is under way when at least one core vanished without a death (<paramref name="coresGoneWithoutDeath"/>: inactive
		/// and no OnKill reported) and no core is left active: the same test the director applies a moment later (cores gone, none
		/// alive). In that tick the family is being torn down (its parts deactivate themselves with the core), so what the world
		/// looks like then is NOT the fight and must not become the memory (<see cref="FamilyLifeMemory.EndObservation"/>).
		/// </summary>
		public static bool FlightUnderway(int coresGoneWithoutDeath, int coresActive) => coresGoneWithoutDeath > 0 && coresActive <= 0;

		// ---------------------------------------------------------------- layer C: the family's boxes

		/// <summary>An axis-aligned hitbox in world pixels (top-left and size), as Terraria keeps an NPC's.</summary>
		public readonly struct Box
		{
			public readonly float X, Y, W, H;
			public Box(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
			public Box Moved(float dx, float dy) => new(X + dx, Y + dy, W, H);
			public float CenterX => X + W * 0.5f;
			public float CenterY => Y + H * 0.5f;
		}

		/// <summary>
		/// R4 (review R3, finding 1): a family may move by (dx, dy) only when EVERY member's box is free of solid tiles at its
		/// destination (<paramref name="boxFree"/>: Terraria's Collision.SolidCollision on each real box, a fake grid in the tests).
		/// One member in a solid vetoes the move; the caller then keeps walking the candidate toward the target or gives up.
		/// </summary>
		public static bool FamilyFree(System.Collections.Generic.IReadOnlyList<Box> family, float dx, float dy, Func<Box, bool> boxFree)
		{
			if (family == null || family.Count == 0)
				return false;
			for (int i = 0; i < family.Count; i++)
				if (!boxFree(family[i].Moved(dx, dy)))
					return false;
			return true;
		}

		/// <summary>
		/// The whole layer-C decision the host takes once <see cref="NeedsPullBack"/> says so: the offset (<paramref name="dx"/>,
		/// <paramref name="dy"/>) to move EVERY member of <paramref name="family"/> by so that the core (its centre at
		/// <paramref name="coreX"/>, <paramref name="coreY"/>) lands where <see cref="PullBack"/> wants it, or at the first spot toward
		/// the target (<see cref="TryFindFreeSpot"/>) where every member's box is free (<see cref="FamilyFree"/>). False = no spot keeps
		/// all the boxes out of solid tiles: nobody moves (layers A, B and D remain). The host (BossRushSystem.KeepNear) calls only this.
		/// </summary>
		public static bool TryRelocateFamily(System.Collections.Generic.IReadOnlyList<Box> family, float coreX, float coreY, float targetX, float targetY, in ExitRule rule, Func<Box, bool> boxFree, out float dx, out float dy)
		{
			dx = 0f;
			dy = 0f;
			var (wantX, wantY) = PullBack(coreX, coreY, targetX, targetY, in rule);
			if (!TryFindFreeSpot(wantX, wantY, targetX, targetY, (x, y) => FamilyFree(family, x - coreX, y - coreY, boxFree), out var spot))
				return false;
			dx = spot.X - coreX;
			dy = spot.Y - coreY;
			return true;
		}

		// ---------------------------------------------------------------- the table

		/// <summary>One row of the per-boss table (what vanilla does, which layers stop it, where it was read), for the report and the tests.</summary>
		public readonly struct Row
		{
			public readonly string Boss, VanillaFlight, Guard, Evidence;
			public Row(string boss, string vanillaFlight, string guard, string evidence) { Boss = boss; VanillaFlight = vanillaFlight; Guard = guard; Evidence = evidence; }
		}

		/// <summary>Evidence labels: read from the decompiled AI (file:line of out_NPC_all.txt) vs. synthetic (this file's rules only).</summary>
		public const string Decompiled = "decompiled AI", Synthetic = "synthetic rule";

		public static readonly Row[] Table =
		{
			new("King Slime (aiStyle 15)", "target dead or farther than 3000 px: EncourageDespawn(10) and the teleport to the world's bottom-right corner; teleports to the player", "A + B (P1 kept through its engine KO) + C (Euclidean 3000) + the corner teleport sent to a free spot of the arena, never on a player (none: given up)", Decompiled + " :22112-22137, :22258"),
			new("Eye of Cthulhu (aiStyle 4)", "day or target dead: EncourageDespawn(10)", "night + A + B", Decompiled + " :15006-15009"),
			new("Eater of Worlds (AI_006_Worms)", "target outside the Corruption / Crimson, or dead: runs straight down and deactivates itself below the middle of the underground (and EncourageDespawn(300))", "A + B + the zone the AI reads forced (br-worms-loot, BossEscapeAudit.ZonesFor); D: the living segments by fraction, a destroyed segment comes back with 1 HP", Decompiled + " ans-grab :53935-53959"),
			new("Brain of Cthulhu (aiStyle 54)", "target outside the Crimson or dead: a growing downward push; |dx| + |dy| over 6000 px: active = false", "A + B + the Crimson the AI reads forced (br-worms-loot) + C (MANHATTAN 6000, family with its creepers) + D (creepers come back fresh)", Decompiled + " ans-grab :31455-31465, :31720-31730"),
			new("Queen Bee (aiStyle 43)", "timeLeft floored at 60; target dead or far: EncourageDespawn(10); out of the jungle: faster", "A + B", Decompiled + " :25121-25183"),
			new("Skeletron (aiStyle 11)", "day: the dawn enrage; target dead or farther than 2000 px on an axis: ai[1] = 3 for good (it sinks with EncourageDespawn(50))", "night + A + B (P1 kept through its engine KO) + C (2000 px per axis) + ai[1] = 3 cleared once the target is back; D: head exact, the living hands keep their life, a destroyed hand stays dead", Decompiled + " :20545-20550, :20822-20830"),
			new("Deerclops (AI_123)", "target dead, or not chasing and no snow, or farther than 2400 px: the leave sequence, then active = false", "B + C (Euclidean 2400) + D", Decompiled + " :43389, :43326-43330"),
			new("Queen Slime (AI_121)", "target dead or far: EncourageDespawn(10)", "A + B", Decompiled + " :39587-39592"),
			new("The Twins / Skeletron Prime (aiStyle 32)", "day: the dawn enrage; target dead or far: EncourageDespawn(5); Prime past 6000 px on an axis or with its target dead: ai[1] = 3 for good", "night + A + B (P1 kept through its engine KO); Prime: C (6000 px per axis) + ai[1] = 3 cleared once the target is back; D: each eye / limb exact, a killed eye comes back with 1 HP, a destroyed Prime limb stays dead", Decompiled + " :25237-25329, :26554-26560"),
			new("The Destroyer (AI_037)", "day or target dead: the worm flies off and its segments go inactive", "night + A + B; D: head exact, the living segments by fraction, destroyed ones stay dead, probes fresh", Decompiled + " :44415-44430"),
			new("Plantera (aiStyle 51)", "target dead: flees (timer); its hooks EncourageDespawn(5); out of the jungle or above the surface: enraged", "A + B (the enrage stays); D: core exact, living hooks by fraction, destroyed ones stay dead", Decompiled + " :26679-26731, :26790-26795"),
			new("Golem (AI_045)", "target dead after a retry, or 3000 px Manhattan from it: active = false; out of the temple: enraged", "B + C (Manhattan 3000, family with head and fists) + D (body exact; head and each fist exact while alive, a destroyed fist stays dead)", Decompiled + " :13162-13173"),
			new("Duke Fishron (AI_069)", "target dead or farther than 5600 px: EncourageDespawn(10); out of the ocean: enraged", "A + B + C (Euclidean 5600)", Decompiled + " :50333-50342"),
			new("Empress of Light (AI_120)", "day: the deadly form; leaves by day; target dead: leaves", "night + A + B", Decompiled + " :40665-41344"),
			new("Lunatic Cultist (AI_084)", "target dead or inactive, or farther than 5600 px, after a TargetClosest retry: life 0, active = false", "B + C (Euclidean 5600, family with its clones) + D (living clones by fraction, destroyed ones stay dead)", Decompiled + " :68364-68377"),
			new("Moon Lord (aiStyle 81-83)", "parts go inactive without the core; the core leaves when nobody is alive", "B + D (core and head exact, the living hands by fraction, a destroyed hand stays dead; restored when the core spawns them)", Decompiled + " :33034, :33095"),
			new("a mod boss (unknown AI)", "whatever its code does", "A + B + C (Euclidean 4000 net, family) + D", Synthetic),
		};
	}

	/// <summary>
	/// Layer D's memory (R4, review R3 finding 2), Terraria-free so the host feeds it and the tests drive it tick by tick. Per NPC
	/// type of the stage (cores and parts; minions come back fresh) it keeps how many members were ALIVE the last time the family
	/// was observed healthy, their lives' and maxes' sums and the last exact life. Rules:
	///  - Observation (every tick, <see cref="BeginObservation"/> / <see cref="Add"/> / <see cref="EndObservation"/>): a member counts
	///    when it is active with life left and is not a minion; EVERY type already remembered takes this tick's count, so a type
	///    whose last member was destroyed drops to zero at once (a destroyed Prime limb cannot come back with its last live HP) and
	///    a destroyed hand lowers its type's count for good (two hands, one killed: the memory says one). A tick in which a flight is
	///    under way (<see cref="BossFleeRules.FlightUnderway"/>) is skipped: the parts that deactivate with the core are not "destroyed".
	///  - After a restart observation waits until Active, then preserves only pending arrivals for <see cref="ThawTicks"/> ticks; every
	///    arrival is judged against an immutable flight snapshot while restored members keep taking damage and dying; arrivals are judged only inside that window (<see cref="Judging"/>): a clone
	///    or hook that spawns later in the fight is a new spawn, never "beyond the survivors".
	///  - Judging (<see cref="Arrive"/>): the i-th arrival of a type is one of the survivors when i is below the remembered living
	///    count (its life, <see cref="BossFleeRules.ResummonArrival"/>), otherwise it stands for a destroyed member (a core 1 HP, a
	///    part despawned). A type the memory never met (not even dead) is unknown: the arrival keeps its fresh stats. There is no per-type "killed" flag.
	/// </summary>
	public sealed class FamilyLifeMemory
	{
		/// <summary>After a restart: ticks of grace past the stage being Active again, during which pending arrivals are preserved and judged (2 s).</summary>
		public const int ThawTicks = 120;

		private sealed class TypeLife { public int Count; public long SumLife, SumMax; public int LastExact; public int Arrived; public bool Seen; public bool Gone; public int BaselineCount; public long BaselineLife, BaselineMax; public int BaselineExact; }

		/// <summary>What <see cref="Arrive"/> decided for one arrival; <see cref="Known"/> false = the type was never met, alive or dead (nothing to judge).</summary>
		public readonly struct Verdict
		{
			public readonly bool Known;
			public readonly BossFleeRules.ArrivalFate Fate;
			public readonly int Life, ArrivalIndex, Alive;
			public readonly long SumLife, SumMax;
			public Verdict(BossFleeRules.ArrivalFate fate, int life, int arrivalIndex, int alive, long sumLife, long sumMax)
			{
				Known = true; Fate = fate; Life = life; ArrivalIndex = arrivalIndex; Alive = alive; SumLife = sumLife; SumMax = sumMax;
			}
		}

		private readonly Dictionary<int, TypeLife> _byType = new();
		private readonly Dictionary<int, TypeLife> _now = new();
		private int _coresGone, _coresActive;
		private long _thawAt = -1;
		private bool _pending;
		private readonly Dictionary<NpcKey, (int Life, int Max)> _members = new();
		private readonly List<(int Type, int Life, int Max)> _deaths = new();

		/// <summary>How many members of the type were alive at the last healthy observation (0 = none, or never seen).</summary>
		public int AliveCount(int type) => _byType.TryGetValue(type, out TypeLife m) ? m.Count : 0;

		public bool Knows(int type) => _byType.ContainsKey(type);

		/// <summary>Forgets everything (a new world, the end of the run).</summary>
		public void Clear()
		{
			_byType.Clear();
			_members.Clear();
			_now.Clear();
			_coresGone = _coresActive = 0;
			_thawAt = -1;
		}

		/// <summary>A stage begins (the director's StageBegin): a first attempt starts from nothing; a restart keeps the memory and counts its arrivals from zero.</summary>
		public void StageBegin(int retries)
		{
			_thawAt = -1;
			_members.Clear();
			if (retries <= 0)
			{
				_byType.Clear();
				return;
			}
			foreach (TypeLife m in _byType.Values)
				m.Arrived = 0;
			foreach (TypeLife m in _byType.Values)
			{
				m.BaselineCount = m.Count; m.BaselineLife = m.SumLife; m.BaselineMax = m.SumMax; m.BaselineExact = m.LastExact;
			}
		}

		/// <summary>True when this tick's world may update the memory: always on a first attempt; after a restart, once Active; only arrivals still pending are protected during grace.</summary>
		public bool Observing(long tick, int retries, bool stageActive)
		{
			if (retries <= 0)
			{
				_pending = false;
				return true;
			}
			if (!stageActive)
				return false;
			if (_thawAt < 0)
				_thawAt = tick + ThawTicks;
			_pending = tick < _thawAt;
			return true;
		}

		/// <summary>True while spawns are judged as arrivals of a restart: after a flight, until the grace past Active is over.</summary>
		public bool Judging(long tick, int retries) => retries > 0 && (_thawAt < 0 || tick < _thawAt);

		public void BeginObservation()
		{
			_deaths.Clear();
			foreach (TypeLife m in _now.Values)
			{
				m.Count = 0; m.SumLife = 0; m.SumMax = 0; m.LastExact = 0; m.Seen = false; m.Gone = false;
			}
			_coresGone = _coresActive = 0;
		}

		/// <summary>One NPC the run owns, as the host sees it this tick (<paramref name="killed"/>: its real death was reported). A core or part of a type the memory has not met yet makes the type known, alive or not (a member destroyed before it was ever seen alive still stays destroyed).</summary>
		public void Add(int type, bool core, bool minion, bool active, bool killed, int life, int lifeMax, NpcKey? identity = null)
		{
			bool vanished = core && !active && !killed;
			if (core)
			{
				if (active)
					_coresActive++;
				else if (!killed)
					_coresGone++;
			}
			if (minion)
				return;
			if (!_now.TryGetValue(type, out TypeLife t))
				_now[type] = t = new TypeLife();
			t.Seen = true;
			if (killed && identity.HasValue && _members.TryGetValue(identity.Value, out var dead))
			{
				_deaths.Add((type, dead.Life, dead.Max));
				_members.Remove(identity.Value);
			}
			if (vanished && identity.HasValue && _members.TryGetValue(identity.Value, out var previous))
			{ life = previous.Life; lifeMax = previous.Max; active = true; }
			else if (vanished && !identity.HasValue) t.Gone = true;
			if (identity.HasValue && active && !killed && life > 0)
				_members[identity.Value] = (life, lifeMax);
			if (!active || killed || life <= 0)
				return;
			t.Count++;
			t.SumLife += life;
			t.SumMax += Math.Max(1, lifeMax);
			t.LastExact = life;
		}

		/// <summary>Commits the observation; false = a flight is under way this tick and the memory is left as it was.</summary>
		public bool EndObservation()
		{
			if (BossFleeRules.FlightUnderway(_coresGone, _coresActive))
			{
				// Teardown is not a death, but an OnKill in this very tick still is.
				foreach (var death in _deaths)
					if (_byType.TryGetValue(death.Type, out TypeLife m))
					{
						m.Count = Math.Max(0, m.Count - 1);
						m.SumLife = Math.Max(0, m.SumLife - death.Life);
						m.SumMax = Math.Max(0, m.SumMax - death.Max);
						if (m.Count <= 1) m.LastExact = (int)m.SumLife;
					}
				return false;
			}
			foreach (KeyValuePair<int, TypeLife> kv in _now)
				if (kv.Value.Seen && !_byType.ContainsKey(kv.Key))
					_byType[kv.Key] = new TypeLife();
			foreach (KeyValuePair<int, TypeLife> kv in _byType)
			{
				TypeLife m = kv.Value;
				if (_now.TryGetValue(kv.Key, out TypeLife gone) && gone.Gone)
					continue; // A missing core without OnKill is still a survivor, even while another core fights.
				int pending = _pending ? Math.Max(0, m.BaselineCount - m.Arrived) : 0;
				long pendingLife = m.BaselineCount > 0 ? m.BaselineLife * pending / m.BaselineCount : 0;
				long pendingMax = m.BaselineCount > 0 ? m.BaselineMax * pending / m.BaselineCount : 0;
				if (_now.TryGetValue(kv.Key, out TypeLife n) && n.Count > 0)
				{
					m.Count = n.Count + pending; m.SumLife = n.SumLife + pendingLife; m.SumMax = n.SumMax + pendingMax; m.LastExact = n.LastExact;
				}
				else
				{
					m.Count = pending; m.SumLife = pendingLife; m.SumMax = pendingMax; m.LastExact = m.BaselineExact;   // only arrivals still pending survive an empty observation
				}
			}
			return true;
		}

		/// <summary>Judges the next arrival of a type (call once per spawn, inside <see cref="Judging"/>).</summary>
		public Verdict Arrive(int type, int lifeMax, bool core)
		{
			if (!_byType.TryGetValue(type, out TypeLife m))
				return default;
			int index = m.Arrived++;
			int life = BossFleeRules.ResummonArrival(index, m.BaselineCount, m.BaselineLife, m.BaselineMax, m.BaselineExact, lifeMax, core, out BossFleeRules.ArrivalFate fate);
			return new Verdict(fate, life, index, m.BaselineCount, m.BaselineLife, m.BaselineMax);
		}
	}

	/// <summary>
	/// Always night during a boss rush (user request: "los que se hacen fuertes por ser día ... como si fuera de noche siempre"),
	/// without changing the world's time for good: the match environment already saves the clock when the world pauses and
	/// writes it back exactly when the match ends (MatchEnvironmentSystem.Begin / End); the run only writes night over the
	/// paused clock after that save, so the restore returns the real time. A game closed mid-run keeps the saved clock in the
	/// world data (BossRushSystem.SaveWorldData) and restores it at the next load (PostWorldLoad: WorldJournal). Terraria-free.
	/// </summary>
	public static class NightRules
	{
		/// <summary>Terraria's night lasts 32400 ticks; this is its middle (the darkest, no dawn and no dusk).</summary>
		public const double Midnight = 16200.0;

		/// <summary>True when the run must write night now: a run is on, the world is paused by the match (its clock saved) and it is day, or the time is not midnight.</summary>
		public static bool MustWriteNight(bool running, bool worldPaused, bool dayTime, double time)
			=> running && worldPaused && (dayTime || time != Midnight);
	}

	/// <summary>
	/// The lock-on (U20 / R21 / U11) in the paused world: AutoAimSystem gates every candidate on the world not being frozen
	/// (the original modes' clean stage has no enemies), which also switched it off in the boss rush (user report 2026-10-15:
	/// "lock on no funcionaba"). The gate now admits a running boss rush. Terraria-free.
	/// </summary>
	public static class AutoAimWorldGate
	{
		public static bool Allows(bool timeFrozen, bool bossRushRunning) => !timeFrozen || bossRushRunning;
	}

	/// <summary>
	/// hotfix-bossrush (item 1), the real cause of "King Slime kills you and leaves for good". The participant registry
	/// (LocalParticipantRegistry, on with Hit Bridge > Experimental Extra Fighter Targeting, which the user's config has, or a Wall of
	/// Flesh) hides a P1 the engine KO'd from every vanilla AI until the engine respawns it: the AIs' reads of Main.player[i].active
	/// / .dead answer "inactive / dead" (ReadEligibility) and a target on P1 is cleared to 255 (ValidateRetainedTargets,
	/// ClearEmptyHostileTarget). Layer B reads the real fields, saw P1 alive and gave the target back, but the AI itself still saw it
	/// dead and took its "target dead" branch: King Slime's teleport to the world's corner, Skeletron's and Prime's sticky despawn,
	/// Deerclops' / Golem's / the Cultist's / the worms' active = false (a re-summon each, MaxRetries ends the run on the 3rd KO).
	/// The rule: while an NPC a running boss rush owns runs its AI, that NPC's own reads keep P1 visible and keep it as the target
	/// (<see cref="AiReaderContext"/>: the reader must BE that NPC); every other reader keeps the registry's view. An owned boss then
	/// sees P1 as every AI sees it with the option off (the default config). Terraria-free: the registry asks these functions.
	/// </summary>
	public static class KoTargetRule
	{
		/// <summary>The registry answers "inactive / dead" for the local player: it is on, P1 is in its engine KO, and the reader is not the owned boss whose AI runs.</summary>
		public static bool HidesLocal(bool registryEnabled, bool localEligible, bool readerExempt) => registryEnabled && !localEligible && !readerExempt;

		/// <summary>The local player is a target a hostile selector may keep: in the run's cohort and alive, or the selector is the owned boss whose AI runs.</summary>
		public static bool LocalIsTarget(bool localParticipant, bool localEligible, bool readerExempt) => localParticipant && (localEligible || readerExempt);
	}

	/// <summary>
	/// hotfix-bossrush R2 (review R1, finding 1): WHO may see P1 through P1's engine KO. One NPC's whole AI (tModLoader's
	/// NPCLoader.NPCAI: PreAI, VanillaAI, AI, PostAI, decompiled 2026-10-15: no try/finally of its own) runs inside
	/// <see cref="Enter"/> .. <see cref="Exit"/>, which the host calls from a try/finally around NPC.AI (BossRushSystem's On_NPC.AI
	/// detour): the reader of the call before always comes back, an exception or a nested NPC's AI included, and a nested AI of an
	/// NPC the run does not own runs with no exempt reader at all. <see cref="Exempts"/> asks for the reader's identity: only the NPC
	/// whose AI runs, when the run owns it (its own IL-rewritten reads, its own TargetClosest), is exempt; another NPC's selector
	/// called inside that AI, a projectile and a static reader (no NPC) never are. <see cref="Clear"/> is the end-of-update and
	/// reset defense. The first version was a bare boolean set in PreAI and cleared in PostAI: an exception in between left it set,
	/// and any reader got it. Terraria-free (the NPC is an object here).
	/// </summary>
	public sealed class AiReaderContext
	{
		/// <summary>The NPC whose AI runs now and may see P1 through its KO, or null.</summary>
		public object Current { get; private set; }

		/// <summary>An NPC's AI begins (owned: the run owns it). Returns the reader to give back to <see cref="Exit"/>.</summary>
		public object Enter(object npc, bool owned)
		{
			object previous = Current;
			Current = owned ? npc : null;
			return previous;
		}

		/// <summary>The AI ended, normally or by an exception (the host's finally): the reader of the call before comes back.</summary>
		public void Exit(object previous) => Current = previous;

		/// <summary>The whole call, as the host's detour makes it (the tests use this).</summary>
		public void Run(object npc, bool owned, Action ai)
		{
			object previous = Enter(npc, owned);
			try { ai?.Invoke(); }
			finally { Exit(previous); }
		}

		/// <summary>True only for the very NPC whose owned AI runs now; never for null (a projectile, a static reader).</summary>
		public bool Exempts(object reader) => reader != null && ReferenceEquals(reader, Current);

		public void Clear() => Current = null;
	}
}
