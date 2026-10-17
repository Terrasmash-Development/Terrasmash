// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Melee's actual death rule.
	///
	/// Melee has no percent at which you die. Percent decides how FAR a hit throws you, and
	/// you die by crossing the stage's blast zone. That is why a 40% hit can kill with the
	/// right move and a 200% fighter can survive a weak one -- and it is why a flat
	/// "die at 500%" reads wrong: it makes huge launches harmless and then kills out of
	/// nowhere.
	///
	/// Terraria has no stage, so the arena is a box pinned where the stock began. Its size
	/// is in Melee world units, so it scales with MeleeUnits.ToPixels along with everything
	/// else, and the distances are the ones a Melee player's hands already know.
	///
	/// APPROXIMATION: the real numbers live in the stage files (GrNBa.dat and friends),
	/// which are not extracted. These are Final-Destination-shaped: wide sides, a close
	/// floor, a generous ceiling. Listed in PARITY.md.
	/// </summary>
	public static class BlastZone
	{
		/// <summary>Half-width of the arena, Melee world units from the centre.</summary>
		public static float HalfWidth = 225f;

		/// <summary>How far below the centre the bottom blast zone sits.</summary>
		public static float Below = 130f;

		/// <summary>How far above the centre the ceiling sits. Melee's is far away.</summary>
		public static float Above = 200f;

		/// <summary>Where this stock's arena is centred, in Terraria pixels.</summary>
		public static Vector2 Center;

		public static bool Placed;

		/// <summary>
		/// Off while the launch physics is still being worked on. With it off the match
		/// ends on percent instead, which is cruder but predictable. Turn it back on with
		/// /melee blastzones once launches land where they should.
		/// </summary>
		public static bool Enabled = false;

		/// <summary>Pins the arena to where the fighter is standing.</summary>
		public static void PlaceAt(Vector2 worldPosition)
		{
			Center = worldPosition;
			Placed = true;
		}

		public static Rectangle Bounds
		{
			get
			{
				int left = (int)(Center.X - MeleeUnits.Px(HalfWidth));
				int right = (int)(Center.X + MeleeUnits.Px(HalfWidth));
				int top = (int)(Center.Y - MeleeUnits.Px(Above));
				int bottom = (int)(Center.Y + MeleeUnits.Px(Below));
				return new Rectangle(left, top, right - left, bottom - top);
			}
		}

		/// <summary>True when the fighter has crossed a blast zone.</summary>
		public static bool IsOut(Vector2 position)
		{
			if (!Enabled || !Placed)
				return false;
			Rectangle b = Bounds;
			return position.X < b.Left || position.X > b.Right
			    || position.Y < b.Top || position.Y > b.Bottom;
		}

		/// <summary>Which side was crossed, for the KO message.</summary>
		public static string Side(Vector2 position)
		{
			Rectangle b = Bounds;
			if (position.Y > b.Bottom) return "bottom";
			if (position.Y < b.Top) return "top";
			return position.X < b.Left ? "left" : "right";
		}

		/// <summary>
		/// How close to the edge the fighter is, 0 at the centre and 1 at the blast zone.
		/// The HUD uses it so a player can see a KO coming, the way Melee's camera does by
		/// zooming out.
		/// </summary>
		public static float Danger(Vector2 position)
		{
			if (!Placed)
				return 0f;
			float dx = System.MathF.Abs(position.X - Center.X) / MeleeUnits.Px(HalfWidth);
			float dy = position.Y > Center.Y
				? (position.Y - Center.Y) / MeleeUnits.Px(Below)
				: (Center.Y - position.Y) / MeleeUnits.Px(Above);
			return MathHelper.Clamp(System.MathF.Max(dx, dy), 0f, 1f);
		}
	}
}
