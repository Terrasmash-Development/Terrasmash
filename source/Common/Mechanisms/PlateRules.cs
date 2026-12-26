// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Mechanisms
{
	/// <summary>
	/// traps-switches, design section 5: each fighter's body for pressure plates, the stable 20 x 42 rectangle on its feet (never its
	/// hurtboxes or animation), and where that body was on the previous confirmed step. Terraria's plates fire on ENTRY: Collision.SwitchTiles
	/// drops a plate the previous rectangle already touched (Terraria.Collision.SwitchTiles.cs:127), and Player.Update sets oldPosition =
	/// position (:3544) before the call (:3721), so P1, whose position only the engine moves, always looked like it never moved and never
	/// entered a plate. P2-P4 have no Terraria player at all. Here every slot keeps its own previous body; a new life, a slot that went
	/// bodyless (KO, respawn) or a jump longer than <see cref="TeleportPx"/> (a respawn, a teleport, a resync) starts the history again, so
	/// nothing is "entered" by appearing on a plate. Terraria-free; the tests drive it.
	/// </summary>
	public sealed class FighterStepHistory
	{
		public const int Slots = 4;

		/// <summary>A step longer than this is not a walk onto a plate: the fighter was put there (Terraria's own resync margin is 16 px a tick; a fast fall is ~ 20).</summary>
		public const float TeleportPx = 64f;   // ph-teleport

		private readonly float[] _x = new float[Slots], _y = new float[Slots];
		private readonly int[] _life = new int[Slots];
		private readonly bool[] _have = new bool[Slots];

		/// <summary>The body's top left from the feet.</summary>
		public static void BodyFromFeet(float feetX, float feetY, out float x, out float y)
		{
			x = feetX - MechanismGeometry.BodyWidth * 0.5f;
			y = feetY - MechanismGeometry.BodyHeight;
		}

		/// <summary>
		/// The body moved to (x, y) this step, in life <paramref name="life"/> of the slot. Returns the previous top left in old; with no usable
		/// history old is the current one (no entry this step). True when old is a real previous step.
		/// </summary>
		public bool Advance(int slot, float x, float y, int life, out float oldX, out float oldY)
		{
			oldX = x;
			oldY = y;
			if ((uint)slot >= Slots)
				return false;
			bool usable = _have[slot] && _life[slot] == life;   // ph-life
			if (usable)
			{
				float dx = x - _x[slot], dy = y - _y[slot];
				usable = dx * dx + dy * dy <= TeleportPx * TeleportPx;   // ph-jump
			}
			if (usable)
			{
				oldX = _x[slot];
				oldY = _y[slot];
			}
			_x[slot] = x;
			_y[slot] = y;
			_life[slot] = life;
			_have[slot] = true;
			return usable;
		}

		/// <summary>The previous body without advancing (P1's detour reads it, then <see cref="Advance"/>s once per tick).</summary>
		public bool Has(int slot) => (uint)slot < Slots && _have[slot];

		/// <summary>The slot is dead, bodyless, gone or its session ended: no plate is held by it any more.</summary>
		public void Forget(int slot)
		{
			if ((uint)slot < Slots)
				_have[slot] = false;   // ph-forget
		}

		public void ForgetAll()
		{
			for (int i = 0; i < Slots; i++)
				_have[i] = false;
		}
	}

	/// <summary>A pressure-plate tile as <see cref="PlateRules.WeightedTransitions"/> reads it.</summary>
	public interface IPlateGrid
	{
		/// <summary>An active weighted plate (TileID.Sets.PressurePlate == -3) at this tile.</summary>
		bool IsWeightedPlate(int x, int y);
	}

	/// <summary>Receives a weighted plate's occupancy changes for one fighter.</summary>
	public interface IPlateOccupancy
	{
		void Enter(int x, int y);
		void Leave(int x, int y);
	}

	/// <summary>traps-switches: which fighter runs which plate check, and the weighted plates' entry and exit for one fighter.</summary>
	public static class PlateRules
	{
		/// <summary>Collision.SwitchTiles's objType of a fighter: a player (Terraria's filters let the player plates and refuse the NPC-only ones).</summary>
		public const int ObjTypePlayer = 1;   // ph-objtype

		/// <summary>Weighted plates' pressed area: the bottom 16 x 10 of the tile (PressurePlateHelper.pressurePlateBounds).</summary>
		public const int WeightedHeight = 10;

		/// <summary>
		/// P1's own Collision.SwitchTiles call (Player.Update, objType 1, its own position) gets the fighter's previous body as oldPosition
		/// while the engine owns that player's movement (HostMovementGate): the one call stays, nothing is called twice.
		/// </summary>
		public static bool SubstituteOld(bool engineOwnsPlayer, bool isLocalPlayer, int objType)
			=> engineOwnsPlayer && isLocalPlayer && objType == ObjTypePlayer;   // ph-substitute

		/// <summary>Engine slots 1..3 (P2-P4, human or CPU) run the plate checks the mod calls for them; slot 0 is Terraria's own player.</summary>
		public static bool RunsForSlot(int slot, bool planned, bool bodyless)
			=> slot >= 1 && slot < FighterStepHistory.Slots && planned && !bodyless;   // ph-slots

		/// <summary>
		/// Terraria's entry rule for a normal plate at tile (i, j) (Collision.SwitchTiles :117 and :127): the body touches the plate's top 4 px band
		/// now and the previous body was not over the plate. Reference for the tests; the game calls Terraria's own code.
		/// </summary>
		public static bool NormalPlateEnters(int i, int j, float x, float y, float oldX, float oldY, int w, int h)
		{
			float vx = i * 16f, vy = j * 16f + 12f;
			if (!(x + w > vx && x < vx + 16f && y + h > vy && y < vy + 4.01f))
				return false;
			return !(oldX + w > vx && oldX < vx + 16f && oldY + h > vy && oldY < vy + 16.01f);
		}

		private static bool Over(float x, float y, int w, int h, int i, int j)
		{
			// PressurePlateHelper: the hitbox inflated by -1 against the plate's bottom 16 x 10.
			float l = x + 1f, t = y + 1f, r = x + w - 1f, b = y + h - 1f;
			float pl = i * 16f, pt = j * 16f + 16f - WeightedHeight, pr = pl + 16f, pb = pt + WeightedHeight;
			return l < pr && r > pl && t < pb && b > pt;
		}

		/// <summary>
		/// One fighter's weighted plates this step: Enter for each plate its body is over now and was not over before, Leave for each it was
		/// over and is not any more. Without a previous body (<paramref name="haveOld"/> false) only the plates it is over now are entered,
		/// so a fighter that appears on a plate holds it (and leaves it later) like PressurePlateHelper's first update does.
		/// </summary>
		public static void WeightedTransitions(IPlateGrid g, IPlateOccupancy occ, float x, float y, float oldX, float oldY, bool haveOld, int w, int h)
		{
			int x0 = (int)MathF.Floor(Math.Min(x, oldX) / 16f), x1 = (int)MathF.Floor((Math.Max(x, oldX) + w) / 16f);
			int y0 = (int)MathF.Floor(Math.Min(y, oldY) / 16f), y1 = (int)MathF.Floor((Math.Max(y, oldY) + h) / 16f);
			for (int i = x0; i <= x1; i++)
				for (int j = y0; j <= y1; j++)
				{
					if (!g.IsWeightedPlate(i, j))
						continue;
					bool now = Over(x, y, w, h, i, j);
					bool before = haveOld && Over(oldX, oldY, w, h, i, j);
					if (now && !before)
						occ.Enter(i, j);   // ph-enter
					else if (before && !now)
						occ.Leave(i, j);   // ph-leave
				}
		}
	}
}
