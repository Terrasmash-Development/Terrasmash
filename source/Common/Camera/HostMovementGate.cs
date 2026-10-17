// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// Terraria does not move the player while the engine owns it (docs/RENDER_BUGS.md "Implementacion", and
	/// docs/COLLISION_MELEE.md "Intento 2", point 5). In Player.Update, PlayerLoader.PostUpdateRunSpeeds (where EngineDriver puts
	/// the player on the fighter's feet, velocity 0) runs BEFORE SlopeDownMovement, Collision.StepDown, Collision.StepUp (twice),
	/// Shimmer/Honey/Water/DryCollision, SlopingCollision and Collision.StepConveyorBelt (IL of the installed tModLoader.dll,
	/// scratchpad w1-collision/ildump/p_Update.txt): those pushed the 20x42 rectangle out of slopes and down steps after the
	/// engine had placed it, the camera followed the pushed rectangle (the jitter) and a push of more than 16 px re-created the
	/// fighter (the squash). Between EngineDriver.PostUpdateRunSpeeds (Begin) and MeleePlayer.PostUpdate (End) of the local
	/// player whose position the engine wrote this tick, those calls return without doing anything.
	///
	/// What still uses the rectangle is untouched and now sees the engine's place: NPC contact (Player.Update_NPCCollision) and
	/// hurting tiles (GetHurtTile) run before the movement block; pressure plates (Collision.SwitchTiles,
	/// PressurePlateHelper.UpdatePlayerPosition), touched tiles and FloorVisuals run after it; projectiles and traps hit the
	/// rectangle after the update. Every other player, every NPC and the C# engine are never gated.
	/// </summary>
	public sealed class HostMovementGate : ModSystem
	{
		private static int _owner = -1;

		/// <summary>Calls skipped since the mod loaded, by method (diagnostics; the first of each is logged).</summary>
		public static int SlopeDown, Step, Collisions, Sloping, Conveyor;
		private static bool _logged;

		/// <summary>From EngineDriver.PostUpdateRunSpeeds, after it wrote this player's position.</summary>
		public static void Begin(Player p) => _owner = p.whoAmI;

		/// <summary>From MeleePlayer.PostUpdate (always), and from any later safety point.</summary>
		public static void End() => _owner = -1;

		/// <summary>True while Terraria's movement of this player is gated.</summary>
		public static bool Gated(Player p) => p != null && p.whoAmI == _owner && p.whoAmI == Main.myPlayer;

		private static bool GatedOwner => _owner >= 0 && _owner == Main.myPlayer;

		public override void Load()
		{
			On_Player.SlopeDownMovement += SlopeDownMovement;
			On_Player.SlopingCollision += SlopingCollision;
			On_Player.DryCollision += DryCollision;
			On_Player.WaterCollision += WaterCollision;
			On_Player.HoneyCollision += HoneyCollision;
			On_Player.ShimmerCollision += ShimmerCollision;
			On_Collision.StepDown += StepDown;
			On_Collision.StepUp += StepUp;
			On_Collision.StepConveyorBelt += StepConveyorBelt;
		}

		public override void Unload()
		{
			_owner = -1;
		}

		public override void PreUpdatePlayers() => _owner = -1;   // nothing carries over from a tick that threw

		private static void Note(ref int counter, string what)
		{
			counter++;
			if (!_logged)
			{
				_logged = true;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[camera] Terraria's movement of the player is skipped while the engine owns it (first: {what}); the rectangle stays on the fighter's feet");
			}
		}

		private static void SlopeDownMovement(On_Player.orig_SlopeDownMovement orig, Player self)
		{
			if (Gated(self)) { Note(ref SlopeDown, "SlopeDownMovement"); return; }
			orig(self);
		}

		private static void SlopingCollision(On_Player.orig_SlopingCollision orig, Player self, bool fallThrough, bool ignorePlats)
		{
			if (Gated(self)) { Note(ref Sloping, "SlopingCollision"); return; }
			orig(self, fallThrough, ignorePlats);
		}

		private static void DryCollision(On_Player.orig_DryCollision orig, Player self, bool fallThrough, bool ignorePlats)
		{
			if (Gated(self)) { Note(ref Collisions, "DryCollision"); return; }
			orig(self, fallThrough, ignorePlats);
		}

		private static void WaterCollision(On_Player.orig_WaterCollision orig, Player self, bool fallThrough, bool ignorePlats)
		{
			if (Gated(self)) { Note(ref Collisions, "WaterCollision"); return; }
			orig(self, fallThrough, ignorePlats);
		}

		private static void HoneyCollision(On_Player.orig_HoneyCollision orig, Player self, bool fallThrough, bool ignorePlats)
		{
			if (Gated(self)) { Note(ref Collisions, "HoneyCollision"); return; }
			orig(self, fallThrough, ignorePlats);
		}

		private static void ShimmerCollision(On_Player.orig_ShimmerCollision orig, Player self, bool fallThrough, bool ignorePlats, bool noCollision)
		{
			if (Gated(self)) { Note(ref Collisions, "ShimmerCollision"); return; }
			orig(self, fallThrough, ignorePlats, noCollision);
		}

		// Collision.StepDown / StepUp get no player: inside the gated player's update they can only be its own calls (NPCs and
		// projectiles update after the players).
		private static void StepDown(On_Collision.orig_StepDown orig, ref Vector2 position, ref Vector2 velocity, int width, int height,
			ref float stepSpeed, ref float gfxOffY, int gravDir, bool waterWalk)
		{
			if (GatedOwner) { Note(ref Step, "Collision.StepDown"); return; }
			orig(ref position, ref velocity, width, height, ref stepSpeed, ref gfxOffY, gravDir, waterWalk);
		}

		private static void StepUp(On_Collision.orig_StepUp orig, ref Vector2 position, ref Vector2 velocity, int width, int height,
			ref float stepSpeed, ref float gfxOffY, int gravDir, bool holdsUp, int specialChecksMode)
		{
			if (GatedOwner) { Note(ref Step, "Collision.StepUp"); return; }
			orig(ref position, ref velocity, width, height, ref stepSpeed, ref gfxOffY, gravDir, holdsUp, specialChecksMode);
		}

		private static void StepConveyorBelt(On_Collision.orig_StepConveyorBelt orig, Entity entity, float gravDir)
		{
			if (entity is Player p && Gated(p)) { Note(ref Conveyor, "Collision.StepConveyorBelt"); return; }
			orig(entity, gravDir);
		}
	}
}
