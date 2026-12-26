// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// Where a fighter creation stands. The reason is this enum, not the log string
	/// <c>SpawnAt</c> prints ("damage mode", "entry", "resync", "fighter change").
	/// Placing or removing the arena anchor (G, Insert, Select held, the pause menu's Fast anchor)
	/// recreates on the player's own feet. A match start, a KO respawn and a Boss Rush run use the arena point.
	/// </summary>
	public static class SpawnPlacement
	{
		public enum Reason
		{
			/// <summary>The first creation on entering the world. Rounded feet plus the 1 u lift.</summary>
			Entry = 0,
			/// <summary>The panel picked another fighter. Same place as a resync.</summary>
			FighterChange = 1,
			/// <summary>Terraria moved the player. The fighter goes back to those feet, with the 1 u lift.</summary>
			Resync = 2,
			/// <summary>The player placed the arena anchor in place (G, Insert, Select held, pause Fast anchor).</summary>
			AnchorPlaced = 3,
			/// <summary>The player removed the arena anchor the same way.</summary>
			AnchorRemoved = 4,
			/// <summary>Character-select Start of a stock or time match, or any other new match that owns the arena point.</summary>
			MatchStart = 5,
			/// <summary>Respawn after a KO. The arena point, not the spot the blast carried the fighter to.</summary>
			KoRespawn = 6,
			/// <summary>A Boss Rush creation: a new round, regained stocks, the referee, a fight started on a stage.</summary>
			BossRush = 7,
		}

		public enum Site
		{
			/// <summary>Pixel-rounded feet plus <see cref="LiftUnits"/>. Entry, a fighter change, a resync.</summary>
			FeetWithLift = 0,
			/// <summary>The player's feet in float pixels. No rounding, no lift, no arena point.</summary>
			ExactFeet = 1,
			/// <summary>The stage's P1 (the built point, or that height over the terrain column).</summary>
			ArenaSpawn = 2,
		}

		/// <summary>The 1 u clearance the rounded-feet creations add. EngineDriver.SpawnLiftUnits is this value. Not used in place.</summary>
		public const float LiftUnits = 1f;

		/// <summary>Final Destination's P1 is 60 u left of the anchor (210 px). An in-place creation never adds it.</summary>
		public const float ArenaSpawn0XUnits = -60f;

		/// <summary>fa-site: anchor place and remove stay on the feet; a match start, a KO respawn and Boss Rush use the arena point.</summary>
		public static Site SiteFor(Reason reason) => reason switch
		{
			Reason.AnchorPlaced => Site.ExactFeet, // fa-place
			Reason.AnchorRemoved => Site.ExactFeet, // fa-remove
			Reason.MatchStart => Site.ArenaSpawn, // fa-match
			Reason.KoRespawn => Site.ArenaSpawn, // fa-ko
			Reason.BossRush => Site.ArenaSpawn, // fa-boss
			_ => Site.FeetWithLift,
		};

		/// <summary>
		/// Melee units of a feet creation. Exact feet: the float pixels, no tile rounding and no lift, so the fighter
		/// is created on the floor it is already standing on. A rounded creation keeps the old lift. An arena creation
		/// does not use this as its point; <see cref="Choose"/> returns the lifted feet only as the fallback for when
		/// the stage point cannot be built.
		/// </summary>
		public static (float X, float Y) Units(Site site, float feetPxX, float feetPxY, int originPxX, int originPxY)
		{
			if (site == Site.ExactFeet) // fa-exact
				return ((feetPxX - originPxX) / MeleeUnits.ToPixels, (originPxY - feetPxY) / MeleeUnits.ToPixels);
			int rx = (int)MathF.Round(feetPxX);
			int ry = (int)MathF.Round(feetPxY);
			return ((rx - originPxX) / MeleeUnits.ToPixels, (originPxY - ry) / MeleeUnits.ToPixels + LiftUnits);
		}

		/// <summary>The player's facing, unchanged. Left stays left.</summary>
		public static float FacingOf(int playerDirection) => playerDirection < 0 ? -1f : 1f; // fa-facing

		/// <summary>
		/// The solid-lift safety (EngineSession.Spawn) must not move a point the player is already standing on.
		/// An exact-feet creation skips it. Every other site keeps the lift.
		/// </summary>
		public static bool SkipSolidLift(Site site) => site == Site.ExactFeet; // fa-lift-skip

		/// <summary>The decision for one creation. <see cref="Choice.X"/> and <see cref="Choice.Y"/> are the feet units;
		/// an <see cref="Site.ArenaSpawn"/> choice is replaced by the stage point when that point exists.</summary>
		public readonly struct Choice
		{
			public readonly Site Site;
			public readonly float X, Y, Facing;
			public readonly bool KeepPoint;

			public Choice(Site site, float x, float y, float facing, bool keepPoint)
			{
				Site = site;
				X = x;
				Y = y;
				Facing = facing;
				KeepPoint = keepPoint;
			}
		}

		public static Choice Choose(Reason reason, float feetPxX, float feetPxY, int originPxX, int originPxY, int playerDirection)
		{
			Site site = SiteFor(reason);
			Site unitsSite = site == Site.ArenaSpawn ? Site.FeetWithLift : site;
			var (x, y) = Units(unitsSite, feetPxX, feetPxY, originPxX, originPxY);
			return new Choice(site, x, y, FacingOf(playerDirection), SkipSolidLift(site));
		}
	}
}
