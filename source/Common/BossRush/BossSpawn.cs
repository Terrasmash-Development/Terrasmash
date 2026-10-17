// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// br-worms-loot (user, 2026-10-15 22:20: "el destructor tampoco se spawneo bien ... que spawnee en un punto que no lo tire del
	/// mapa"): where a boss may appear in the arena. Terraria-free; the host (BossRushSystem) builds the <see cref="Arena"/> from the
	/// anchor, the blast-zone box, the standing floor and the world, and the tests build it from the same real numbers.
	///
	/// Why it exists. The summon path of every stage but the Golem and Duke Fishron is NPC.SpawnOnPlayer (decompiled,
	/// product-builds/ans-grab/decomp/out_NPC_all.txt :89978-90322): a RANDOM tile inside +-168 x +-104 tiles around the player, the
	/// first solid tile below a random point, outside +-62 x +-39 tiles (the screen), and after 1000 failed rounds (m == 999) ANY solid
	/// tile below any point. It knows nothing of the arena: with the normal Final Destination (a deck 37 tiles wide inside the screen)
	/// nothing in the sky qualifies, so the boss lands on whatever real terrain lies below the arena, hundreds of tiles away; with the
	/// extended floor (+-83 tiles) it lands on the floor's far edge, beyond the blast zones (+-54 tiles). A worm is the worst case: the
	/// Destroyer's head (AI_037, :51254) and the Eater of Worlds' (AI_006, :52692) fall under gravity while they touch no tile, and
	/// chase through tiles only after touching one. <see cref="Plan"/> gives the point instead; <see cref="Check"/> judges any
	/// point (the host uses it to move a ring spawn that landed outside the arena, and the tests to judge every boss).
	/// Coordinates are world pixels with NPC.NewNPC's meaning: X = the centre, Y = the bottom of the body.
	/// </summary>
	public static class BossSpawn
	{
		public const float TilePx = 16f;

		/// <summary>
		/// Move a core that SpawnOnPlayer put outside the arena to the plan (BossRushSystem.KeepRingSpawnInArena). The one switch to turn the
		/// move off: the worms still appear at the plan (their ring tile is the Destroyer's reported problem), everything else would keep vanilla's tile.
		/// </summary>
		public const bool RelocateRingSpawns = true;

		/// <summary>The body's box keeps this many tiles from every world edge (the worm AI reads tiles one tile around the head: AI_006 :53xxx).</summary>
		public const int WorldMarginTiles = 10;

		/// <summary>
		/// How far past the blast-zone box a spawn may be (tiles): the extended floor reaches 83 tiles from the anchor and the box 54, so a
		/// boss that the vanilla ring put on the far edge of the floor is still "in the arena"; anything beyond is not.
		/// </summary>
		public const int ZoneSlackTiles = 30;

		/// <summary>How high above the deck a flier appears, how high a worm head (it falls onto the floor, :51477 gravity branch), and the edge padding (px).</summary>
		public const float AirLiftTiles = 18f, WormLiftTiles = 3f, EdgePadPx = 32f;

		/// <summary>
		/// A worm's turning radius is about 1700 px (16 px/tick at 0.1-0.15 px/tick^2, AI_037 :51520-51700): after passing through the player it
		/// swings ~110 tiles beyond. An arena with less room than that on one side makes the worm appear on that side, so its first pass
		/// through the player carries it inward.
		/// </summary>
		public const float WormSwingTiles = 110f;

		/// <summary>The share of the free half-width where each kind appears (away from the player's side): worms and walkers far, fliers nearer.</summary>
		public const float WormOffsetShare = 0.6f, GroundOffsetShare = 0.55f, AirOffsetShare = 0.4f;

		/// <summary>What the body needs under it at the start.</summary>
		public enum Kind
		{
			/// <summary>Flies: any point of the arena's air.</summary>
			Air,
			/// <summary>Walks, hops or grabs tiles: its feet on the floor.</summary>
			Ground,
			/// <summary>A worm head: just above the floor (it falls onto it and tunnels), every segment starts at the head.</summary>
			Worm,
		}

		/// <summary>
		/// Round 3 (review finding 3): what is really in the arena's way. <see cref="Solid"/>: true when a box (left, top, width, height) touches
		/// solid tiles (the host: Collision.SolidCollision; the tests: their grid); <see cref="Players"/>: the live players' boxes. A body whose box
		/// touches a solid tile, or lies within <see cref="PlayerMarginPx"/> of a player, is not a spawn.
		/// </summary>
		public sealed class Obstacles
		{
			public Func<float, float, float, float, bool> Solid;
			public IReadOnlyList<BossFleeRules.Box> Players;
			public float PlayerMarginPx = BossFleeRules.LandingPlayerMarginPx;
		}

		/// <summary>The arena, all in world pixels (y down) and world tiles.</summary>
		public readonly struct Arena
		{
			/// <summary>The deck's centre and surface (MeleeModes.AnchorOriginPx): the feet line.</summary>
			public readonly float AnchorX, AnchorY;
			/// <summary>The blast-zone box (MeleeModes.TryAnchorBox).</summary>
			public readonly float BlastLeft, BlastTop, BlastRight, BlastBottom;
			/// <summary>Half the width of what stands on the feet line: the extended floor when it stands, else Final Destination's deck.</summary>
			public readonly float SupportHalfWidthPx;
			/// <summary>The world, in tiles.</summary>
			public readonly int WorldTilesX, WorldTilesY;

			public Arena(float anchorX, float anchorY, float blastLeft, float blastTop, float blastRight, float blastBottom, float supportHalfWidthPx, int worldTilesX, int worldTilesY)
			{
				AnchorX = anchorX; AnchorY = anchorY; BlastLeft = blastLeft; BlastTop = blastTop; BlastRight = blastRight; BlastBottom = blastBottom;
				SupportHalfWidthPx = supportHalfWidthPx; WorldTilesX = worldTilesX; WorldTilesY = worldTilesY;
			}

			public float HalfBlastPx => Math.Min(AnchorX - BlastLeft, BlastRight - AnchorX);

			public override string ToString() => $"anchor ({AnchorX:F0}, {AnchorY:F0}), blast {BlastLeft:F0}..{BlastRight:F0} x {BlastTop:F0}..{BlastBottom:F0}, support +-{SupportHalfWidthPx:F0}, world {WorldTilesX}x{WorldTilesY} tiles";
		}

		/// <summary>One body: its size (pixels), what it needs and, for a worm, its length.</summary>
		public readonly struct Body
		{
			public readonly float W, H;
			public readonly Kind Kind;
			public Body(float w, float h, Kind kind) { W = w; H = h; Kind = kind; }
		}

		/// <summary>A spawn point and why.</summary>
		public readonly struct Point
		{
			public readonly float X, Y;
			public readonly string How;
			public Point(float x, float y, string how) { X = x; Y = y; How = how; }
			public override string ToString() => $"({X:F0}, {Y:F0}) {How}";
		}

		/// <summary>The vanilla worms: the Eater of Worlds (13, 14, 15) and the Destroyer (134, 135, 136).</summary>
		public static bool IsVanillaWorm(int npcType) => npcType is 13 or 14 or 15 or 134 or 135 or 136;

		/// <summary>
		/// What the stage's core needs: a worm (the vanilla two, or a mod boss whose ground reason says worm or burrower), a walker
		/// (the stage needs the ground) or a flier.
		/// </summary>
		public static Kind KindOf(BossStage stage)
		{
			if (stage == null)
				return Kind.Air;
			foreach (int t in stage.Cores)
				if (IsVanillaWorm(t))
					return Kind.Worm;
			if (stage.GroundReason != null && (stage.GroundReason.StartsWith("worm", StringComparison.Ordinal) || stage.GroundReason.StartsWith("burrows", StringComparison.Ordinal)))
				return Kind.Worm;
			return stage.NeedsGround ? Kind.Ground : Kind.Air;
		}

		/// <summary>
		/// What a LIVE mod core says about the ground while it fights (BossRushSystem.WatchGroundBosses): a worm AI, gravity on, or tile
		/// collision on (its AI may turn them on after SetDefaults, as Calamity's Ravager and Astrum Aureus do). Null: it flies free.
		/// </summary>
		public static string RuntimeGroundReason(int aiStyle, bool noGravity, bool noTileCollide)
		{
			if (aiStyle == ModdedBossCatalog.WormAiStyle || aiStyle == ModdedBossCatalog.DestroyerAiStyle)
				return $"has a worm AI (aiStyle {aiStyle})";
			if (!noGravity)
				return "is pulled by gravity";
			if (!noTileCollide)
				return "collides with tiles";
			return null;
		}

		/// <summary>The stages that appear at <see cref="Plan"/>'s point instead of NPC.SpawnOnPlayer's random one: the worms.</summary>
		public static bool UsesExplicitPoint(BossStage stage) => KindOf(stage) == Kind.Worm;

		/// <summary>
		/// The point for a body, away from the player's side (<paramref name="playerX"/>: where the player stands), inside the arena and the world.
		/// Candidates in order: the preferred side at its offset, the other side, half the offset on each side, over the anchor; the first that
		/// passes <see cref="Check"/> (with <paramref name="obstacles"/> when given: not inside solid tiles, not on a player) is the answer. When none
		/// passes, the preferred candidate is returned and the caller's own Check says why it fails.
		/// </summary>
		public static Point Plan(in Arena a, in Body b, float playerX, Obstacles obstacles = null)
		{
			float worldW = a.WorldTilesX * TilePx, margin = WorldMarginTiles * TilePx;
			float usable = Math.Max(0f, Math.Min(a.HalfBlastPx, a.SupportHalfWidthPx) - b.W * 0.5f - EdgePadPx);
			float share = b.Kind == Kind.Worm ? WormOffsetShare : b.Kind == Kind.Ground ? GroundOffsetShare : AirOffsetShare;
			float off = Math.Min(usable, share * a.HalfBlastPx);
			float lo = margin + b.W * 0.5f, hi = worldW - margin - b.W * 0.5f;
			float side = playerX <= a.AnchorX ? 1f : -1f;
			if (b.Kind == Kind.Worm)
			{
				float roomLeft = a.AnchorX - margin, roomRight = worldW - margin - a.AnchorX, swing = WormSwingTiles * TilePx;
				if (Math.Min(roomLeft, roomRight) < swing)
					side = roomLeft < roomRight ? -1f : 1f;   // beside the nearest world edge: it passes through the player and swings inward
			}
			float y;
			switch (b.Kind)
			{
				case Kind.Ground:
					y = a.AnchorY;
					break;
				case Kind.Worm:
					y = a.AnchorY - WormLiftTiles * TilePx;
					break;
				default:
					y = a.AnchorY - AirLiftTiles * TilePx;
					break;
			}
			// a flier stays under the blast zone's top and the world's top margin; the body's top is y - H
			float topLimit = Math.Max(margin, a.BlastTop + 2f * TilePx);
			if (y - b.H < topLimit)
				y = Math.Min(a.AnchorY, topLimit + b.H);

			string name(float s2) => s2 > 0 ? "right of the anchor" : "left of the anchor";
			var tries = new List<(float X, string How)>
			{
				(a.AnchorX + side * off, name(side)),
				(a.AnchorX - side * off, name(-side) + " (the preferred side does not fit)"),
				(a.AnchorX + side * off * 0.5f, name(side) + " at half the offset"),
				(a.AnchorX - side * off * 0.5f, name(-side) + " at half the offset"),
				(a.AnchorX, "over the anchor"),
			};
			Point first = default;
			bool haveFirst = false;
			foreach (var (tx, how) in tries)
			{
				if (tx < lo || tx > hi)
					continue;   // outside the world (or its margin): the next candidate
				float x = tx;
				if (!haveFirst)
				{
					first = new Point(x, y, $"{b.Kind} {how}");
					haveFirst = true;
				}
				if (Check(in a, in b, x, y, obstacles) == null)
					return new Point(x, y, $"{b.Kind} {how}");
			}
			if (haveFirst)
				return first;
			return new Point(Math.Clamp(a.AnchorX, lo, Math.Max(lo, hi)), y, $"{b.Kind} over the anchor (neither side fits the world)");
		}

		/// <summary>Why a point is not a good spawn (the first broken rule), or null. The same judgement for the planned point and a random one.</summary>
		public static string Check(in Arena a, in Body b, float x, float y, Obstacles obstacles = null)
		{
			if (!float.IsFinite(x) || !float.IsFinite(y))
				return "not a number";
			float worldW = a.WorldTilesX * TilePx, worldH = a.WorldTilesY * TilePx, margin = WorldMarginTiles * TilePx;
			float left = x - b.W * 0.5f, right = x + b.W * 0.5f, top = y - b.H;
			if (left < margin || right > worldW - margin || top < margin || y > worldH - margin)
				return "the body leaves the world (or its margin)";
			float slack = ZoneSlackTiles * TilePx;
			if (left < a.BlastLeft - slack || right > a.BlastRight + slack || top < a.BlastTop - slack)
				return "outside the arena (blast-zone box and slack)";
			if (y > a.AnchorY + 2f)
				return "under the floor line";
			if (b.Kind != Kind.Air)
			{
				if (Math.Abs(x - a.AnchorX) > a.SupportHalfWidthPx)
					return "not over the floor";
				if (y < a.AnchorY - 6f * TilePx)
					return "too high above the floor";
			}
			if (obstacles != null)
			{
				// the feet may stand ON a tile (the box is 2 px shorter than the body, so a body resting on a surface is not "inside" it)
				if (obstacles.Solid != null && obstacles.Solid(left, top, b.W, Math.Max(1f, b.H - 2f)))
					return "inside solid tiles";
				if (obstacles.Players != null)
				{
					var box = new BossFleeRules.Box(left, top, b.W, b.H);
					if (!BossFleeRules.LandingClear(in box, obstacles.Players, obstacles.PlayerMarginPx))
						return "on top of a player";
				}
			}
			return null;
		}

		/// <summary>The planned point is itself a good spawn (the tests assert it for every body and arena).</summary>
		public static bool PlanIsValid(in Arena a, in Body b, float playerX, out Point p, out string why, Obstacles obstacles = null)
		{
			p = Plan(in a, in b, playerX, obstacles);
			why = Check(in a, in b, p.X, p.Y, obstacles);
			return why == null;
		}
	}
}
