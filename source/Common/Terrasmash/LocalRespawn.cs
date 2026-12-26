// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>Snapshot all lives before respawning: a revived slot must not become another KO's partner.</summary>
	public static class LocalRespawn
	{
		public const int SearchBudget = 32, RetryTicks = 120;
		/// <summary>
		/// R07: a KO'd slot comes back this many engine steps after the step its KO was read (3 s at 60 Hz), each slot on its
		/// own clock. The engine does not step while the game is paused or a UI owns the fighters (EngineDriver.PreUpdate), so
		/// that time never counts. The safe-spot search runs meanwhile; at the deadline a slot without a found spot comes back
		/// above its living partner: Melee's platform height when that column has the air, otherwise the free air under the
		/// ceiling. The partner's own feet are used only when that spot is clear. The spawn platform (nobody left alive, or
		/// that cave shorter than the body) is clamped the same way; if the body does not fit, the platform sits in the air
		/// above that solid, still on the world-spawn column. The body is never placed in a solid (a low cave used to bury
		/// it, and the old search could wait for ever).
		/// </summary>
		public const int RespawnDelaySteps = 180;
		/// <summary>R07: the old fallback lift, one unit, kept so a caller can still name it. The respawn itself uses Melee's platform height.</summary>
		public const float FallbackLiftUnits = 1f;
		private static readonly SafeSpawnFinder.Search[] _searches = new SafeSpawnFinder.Search[MeleeCore.MaxSlots];
		private static readonly int[] _retry = new int[MeleeCore.MaxSlots];
		private static readonly long[] _retryTick = new long[MeleeCore.MaxSlots];
		private static readonly int[] _deadSteps = { -1, -1, -1, -1 };
		private static readonly long[] _deadOwner = { long.MinValue, long.MinValue, long.MinValue, long.MinValue };
		private static int _deadMask, _originX, _originY, _immediateMask;
		private static bool _forcedPending;

		/// <summary>DeadDown..DeadUpFallHitCameraIce (MagnifierMath: 0..10). Sleep (11) is not a KO.</summary>
		public static bool DownAction(int action) => action >= 0 && action <= 10;

		/// <summary>g32: this percent-threshold life owes a Terrasmash respawn. The clock still waits RespawnDelaySteps.</summary>
		public static void NoteImmediate(int slot)
		{
			if ((uint)slot < MeleeCore.MaxSlots)
				_immediateMask |= 1 << slot;
		}

		/// <summary>True after <see cref="NoteImmediate"/> until that slot's respawn is accepted.</summary>
		public static bool ImmediatePending(int slot)
			=> (uint)slot < MeleeCore.MaxSlots && (_immediateMask & (1 << slot)) != 0;

		/// <summary>
		/// Who the Terrasmash dead-time clock counts. Stamina HP (stamina_dead), a blast or camera-limit body
		/// (DeadDown..DeadUp, player_state dead or eliminated) and a percent threshold all start the same wait.
		/// </summary>
		public static bool ClockDead(int staminaDead, int playerState, int actionState, bool exists, bool immediate, bool forced)
			=> staminaDead != 0
			   || playerState == MeleeModesNative.StateDead
			   || playerState == MeleeModesNative.StateEliminated
			   || (exists && DownAction(actionState) && playerState != MeleeModesNative.StateRebirth)
			   || immediate
			   || forced;

		private static long _budgetTick = -1;
		private static int _remainingBudget;
		internal static void ForgetLocal()
		{
			_forcedPending = false;
			_deadMask &= ~1;
			_immediateMask &= ~1;
			_searches[0] = null;
			_retry[0] = 0;
			_retryTick[0] = -1;
			_deadSteps[0] = -1;
			_deadOwner[0] = long.MinValue;
		}

		public static void ResetSearch(bool newLife = true)
		{
			Array.Clear(_searches, 0, _searches.Length);
			Array.Clear(_retry, 0, _retry.Length);
			Array.Fill(_retryTick, -1);
			_deadMask = 0;
			if (newLife) { _forcedPending = false; _budgetTick = -1; _immediateMask = 0; ResetClocks(); }
		}

		/// <summary>R07: every slot's dead-time clock back to "not dead" (a new world, a new match plan).</summary>
		public static void ResetClocks()
		{
			Array.Fill(_deadSteps, -1);
			Array.Fill(_deadOwner, long.MinValue);
		}

		/// <summary>True while slot 0 waits for the respawn a Terraria death asked for (PreKill), not an engine KO.</summary>
		public static bool ForcedPending => _forcedPending;

		/// <summary>
		/// R07: one engine step of one slot's dead-time clock (TerrasmashSystem.AfterStep calls it once per step for every slot).
		/// <paramref name="dead"/>: the slot is KO'd after this step. <paramref name="participant"/>: who the slot holds (the plan's
		/// port and fighter); a different value is another participant in a recycled slot, whose clock starts again. The step the
		/// KO is first read counts 0, the next one 1, and so on.
		/// </summary>
		public static void CountDeadStep(int slot, bool dead, long participant)
		{
			if ((uint)slot >= MeleeCore.MaxSlots)
				return;
			if (!dead || participant != _deadOwner[slot] || _deadSteps[slot] < 0)
			{
				_deadSteps[slot] = dead ? 0 : -1;
				_deadOwner[slot] = participant;
				return;
			}
			if (_deadSteps[slot] < int.MaxValue)
				_deadSteps[slot]++;
		}

		/// <summary>R07: engine steps since the slot's KO was read (-1 = not dead).</summary>
		public static int DeadSteps(int slot) => (uint)slot < MeleeCore.MaxSlots ? _deadSteps[slot] : -1;

		/// <summary>R07: the slot's 3 s are over: its respawn is due now.</summary>
		public static bool Due(int slot) => DeadSteps(slot) >= RespawnDelaySteps;

		/// <summary>
		/// The respawn point in stage units. Placement and the camera-limit acceptance both use it: the feet column,
		/// <see cref="SpawnHeight.PlatformUnits"/> above that floor. Not the old 8-tile platform.
		/// </summary>
		public static (float X, float Y) PlatformPoint(int feetX, int feetY, int originX, int originY)
		{
			var feet = SafeSpawnFinder.FeetPixel(feetX, feetY);
			return (
				TileCollision.PxToUnitsX(feet.X, originX),
				SpawnHeight.AboveGround(TileCollision.PxToUnitsY(feet.Y, originY), SpawnHeight.PlatformUnits));
		}

		public static bool FitsCollision(CollisionMesh mesh, int x, int y)
		{
			for (int row = y - SafeSpawnFinder.ClearanceHeight + 1; row <= y + 1; row++)
			for (int col = x - 3; col <= x + 3; col++)
				if (!LocalCollisionWindows.Contains(mesh, col, row, 0)) return false;
			return true;
		}

		public static int NearPartners(IArenaWorld world, int originX, int originY, Func<int, bool> planned,
		                              bool forceLocal, out bool localHasPartner, Func<int, int, bool> accepts = null, long searchTick = -1,
		                              int[] teamOfSlots = null, uint engineFrame = uint.MaxValue, Func<(float X, float Y)> alonePlatform = null)
		{
			_forcedPending |= forceLocal;
			var states = new MtbFighterState[MeleeCore.MaxSlots];
			var dead = new bool[MeleeCore.MaxSlots];
			var alive = new bool[MeleeCore.MaxSlots];
			var engineKo = new bool[MeleeCore.MaxSlots];
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				if ((slot != 0 && !planned(slot)) || MeleeModesNative.ReadSlotMatch(slot, out var m) < 0 ||
				    MeleeCore.ReadStateSlot(slot, out states[slot]) < 0 || states[slot].Exists == 0)
					continue;
				bool immediate = (_immediateMask & (1 << slot)) != 0;
				engineKo[slot] = m.StaminaDead != 0 || immediate
				    || m.PlayerState == MeleeModesNative.StateDead
				    || m.PlayerState == MeleeModesNative.StateEliminated
				    || (DownAction(states[slot].ActionState) && m.PlayerState != MeleeModesNative.StateRebirth);
				dead[slot] = engineKo[slot] || (slot == 0 && _forcedPending);
				// A living player counts wherever they stand. The camera rect used to drop anyone outside it, and the
				// KO'd fighter then had nobody to come back to.
				alive[slot] = !dead[slot] && (m.PlayerState == MeleeModesNative.StateAlive ||
				                            m.PlayerState == MeleeModesNative.StateRebirth);
			}
			localHasPartner = false;
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
				localHasPartner |= dead[0] && alive[slot];
			int deadMask = 0, partners = 0;
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{ if (dead[slot]) deadMask |= 1 << slot; if (alive[slot]) partners++; }
			if (deadMask != _deadMask || originX != _originX || originY != _originY)
				ResetSearch(newLife: false);
			_deadMask = deadMask; _originX = originX; _originY = originY;
			var spots = new (int X, int Y)?[MeleeCore.MaxSlots];
			if (searchTick < 0 || searchTick != _budgetTick) { _remainingBudget = SearchBudget; _budgetTick = searchTick; }
			int budget = _remainingBudget;
			for (int partner = 0; partner < MeleeCore.MaxSlots && deadMask != 0; partner++)
			{
				if (!alive[partner]) { _searches[partner] = null; continue; }
				int x = (int)MathF.Floor(TileCollision.UnitsToPxX(states[partner].PosX, originX) / 16f);
				int y = (int)MathF.Ceiling(TileCollision.UnitsToPxY(states[partner].PosY, originY) / 16f) - 1;
				var search = _searches[partner];
				bool retryTick = searchTick < 0 || _retryTick[partner] != searchTick;
				_retryTick[partner] = searchTick;
				if (search == null || Math.Abs(search.X - x) > 4 || Math.Abs(search.Y - y) > 4 ||
				    (search.Done && search.Spot == null && retryTick && --_retry[partner] <= 0))
					search = _searches[partner] = new SafeSpawnFinder.Search(x, y);
				int share = budget / partners--;
				int left = share;
				search.Advance(world, ref left, accepts);
				budget -= share - left;
				if (search.Done && search.Spot == null && _retry[partner] <= 0) _retry[partner] = RetryTicks;
				if (search.Spot is {} spot)
				{
					// The terrain/window can change while a search is pending; validate before publishing a life.
					if ((accepts == null || accepts(spot.X, spot.Y)) && SafeSpawnFinder.Check(world, spot.X, spot.Y) == SpawnSpotVerdict.Ok)
						spots[partner] = spot;
					else _searches[partner] = null;
				}
			}
			_remainingBudget = budget;
			int respawned = 0;
			(float X, float Y)? aloneAt = null;
			bool Place(int slot, float x, float y, float facing)
			{
				if (MeleeModesNative.RespawnPercent(slot, x, y, facing) < 0)
					return false;
				respawned |= 1 << slot;
				_immediateMask &= ~(1 << slot);
				// agent:ans-camera (row 43): a respawn cuts the camera but keeps the others' camera-limit seniority
				global::MeleeTerraria.Common.Camera.MeleeCameraSystem.CutForRespawn();
				return true;
			}
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				if (!dead[slot]) continue;
				// R07: an engine KO comes back after its own 3 s (the engine's collapse and KO sound play meanwhile). A respawn that a
				// Terraria death asked for (slot 0, PreKill: the fighter is not KO'd) keeps the earlier rule: as soon as a spot is found.
				// A percent threshold does not skip this wait: NoteImmediate only starts the clock.
				bool due = Due(slot);
				if (engineKo[slot] && !due) continue;
				if (engineFrame != uint.MaxValue && global::MeleeTerraria.Common.Combat.NpcTargetWofLifecycle.SuppressRespawn(slot, engineFrame))
				{ global::MeleeTerraria.Common.Combat.NpcTargetWofLifecycle.NoteSuppressed(); continue; }
				int partner = NearestPartner(states, alive, teamOfSlots, slot);
				if (partner >= 0 && spots[partner] is {} spot)
				{
					// G50 keeps this column (the spot next to the nearest living player). The height is the same point
					// the camera limit accepted: Melee's platform, not the old 8-tile one.
					var atSpot = PlatformPoint(spot.X, spot.Y, originX, originY);
					if (Place(slot, atSpot.X, atSpot.Y, states[partner].Facing < 0f ? 1f : -1f))
						continue;
				}
				// Before the deadline a Terraria death keeps searching. At the deadline the life is placed anyway,
				// clamped so the body stays in the free air above that floor.
				if (!due) continue;
				if (partner >= 0 && TryUnderCeiling(world, originX, originY, states[partner].PosX, states[partner].PosY, out float py)
				    && Place(slot, states[partner].PosX, py, states[partner].Facing < 0f ? 1f : -1f))
					continue;
				(float X, float Y) at;
				if (alonePlatform != null)
				{
					aloneAt ??= alonePlatform();
					// The callback is already feet + platform height. Clamp it like the partner column. A cave shorter
					// than the body moves that same column up onto the solid's top, never into the solid and never onto the corpse.
					if (!TryAlonePlatform(world, originX, originY, aloneAt.Value.X, aloneAt.Value.Y, out float ay)) continue;
					at = (aloneAt.Value.X, ay);
				}
				else if (!TryUnderCeiling(world, originX, originY, states[slot].PosX, states[slot].PosY, out float cy))
					continue;
				else
					at = (states[slot].PosX, cy);
				Place(slot, at.X, at.Y, states[slot].Facing < 0f ? -1f : 1f);
			}
			if ((respawned & 1) != 0 || !localHasPartner) _forcedPending = false;
			return respawned;
		}

		/// <summary>The closest living player. Same team first when <paramref name="teamOfSlots"/> is set; a tie keeps the lower slot.</summary>
		private static int NearestPartner(MtbFighterState[] states, bool[] alive, int[] teamOfSlots, int slot)
		{
			int Pick(bool? sameTeam)
			{
				int best = -1;
				float nearestDist = float.PositiveInfinity;
				for (int other = 0; other < MeleeCore.MaxSlots; other++)
				{
					if (!alive[other]) continue;
					if (teamOfSlots != null && sameTeam != null && (teamOfSlots[slot] == teamOfSlots[other]) != sameTeam.Value)
						continue;
					float dx = states[other].PosX - states[slot].PosX;
					float dy = states[other].PosY - states[slot].PosY;
					float dist = dx * dx + dy * dy;
					if (dist < nearestDist)
					{
						nearestDist = dist;
						best = other;
					}
				}
				return best;
			}
			if (teamOfSlots == null)
				return Pick(null);
			int mate = Pick(true);
			return mate >= 0 ? mate : Pick(false);
		}

		/// <summary>
		/// <paramref name="platformY"/> is the engine's spawn platform (feet + <see cref="SpawnHeight.PlatformUnits"/>).
		/// The lift is clamped to the free air under the ceiling, the same rule as the partner column. When that cave is
		/// shorter than the body, the platform is the air above the solid, still at this X (the world-spawn column).
		/// False only when no such air exists: the caller must not place inside the solid.
		/// </summary>
		static bool TryAlonePlatform(IArenaWorld world, int originX, int originY, float x, float platformY, out float y)
		{
			y = platformY;
			float floor = platformY - SpawnHeight.PlatformUnits;
			for (int hop = 0; hop < 8; hop++)
			{
				if (TryUnderCeiling(world, originX, originY, x, floor, out y))
					return true;
				if (!TrySolidTop(world, originX, originY, x, floor, out float top) || top <= floor + 0.05f)
					return false;
				floor = top;
			}
			return false;
		}

		/// <summary>The top edge of the lowest solid above <paramref name="groundUnits"/>, across the body's three columns, as a floor (units, up).</summary>
		static bool TrySolidTop(IArenaWorld world, int originX, int originY, float xUnits, float groundUnits, out float topUnits)
		{
			topUnits = 0f;
			if (world == null)
				return false;
			float groundPx = TileCollision.UnitsToPxY(groundUnits, originY);
			int col = (int)MathF.Floor(TileCollision.UnitsToPxX(xUnits, originX) / 16f);
			int start = (int)MathF.Floor((groundPx - 1e-3f) / 16f);
			int topRow = int.MaxValue;
			bool hit = false;
			for (int dx = -1; dx <= 1; dx++)
			{
				int row = start;
				int guard = 0;
				while (guard++ < 80 && !BlocksColumn(world, col + dx, row))
					row--;
				if (!BlocksColumn(world, col + dx, row))
					continue;
				while (guard++ < 160 && BlocksColumn(world, col + dx, row - 1))
					row--;
				if (row < topRow)
					topRow = row;
				hit = true;
			}
			if (!hit)
				return false;
			topUnits = TileCollision.PxToUnitsY(topRow * 16f, originY);
			return true;
		}

		/// <summary>
		/// <paramref name="groundUnits"/> plus Melee's platform height, lowered so a <see cref="SafeSpawnFinder.BodyHeight"/>
		/// body stays under the first solid above that floor. Open sky keeps the full height. False when even the feet
		/// would overlap a solid: the caller must not place there.
		/// </summary>
		static bool TryUnderCeiling(IArenaWorld world, int originX, int originY, float xUnits, float groundUnits, out float y)
		{
			y = SpawnHeight.AboveGround(groundUnits, SpawnHeight.PlatformUnits);
			if (world == null)
				return true;
			float groundPx = TileCollision.UnitsToPxY(groundUnits, originY);
			float liftedPx = TileCollision.UnitsToPxY(y, originY);
			float wantPx = MathF.Abs(groundPx - liftedPx);
			float bodyPx = SafeSpawnFinder.BodyHeight * 16f;
			int col = (int)MathF.Floor(TileCollision.UnitsToPxX(xUnits, originX) / 16f);
			float free = float.PositiveInfinity;
			for (int dx = -1; dx <= 1; dx++)
			{
				float column = ColumnAirPx(world, col + dx, groundPx, wantPx + bodyPx);
				if (column < free)
					free = column;
			}
			if (free + 0.05f < bodyPx)
				return false;
			if (float.IsPositiveInfinity(free))
				return true;
			float liftPx = MathF.Min(wantPx, MathF.Max(0f, free - bodyPx));
			y = liftPx >= wantPx - 0.05f ? SpawnHeight.AboveGround(groundUnits, SpawnHeight.PlatformUnits) : TileCollision.PxToUnitsY(groundPx - liftPx, originY);
			return true;
		}

		static float ColumnAirPx(IArenaWorld world, int col, float groundPx, float lookPx)
		{
			int row = (int)MathF.Floor((groundPx - 1e-3f) / 16f);
			float stop = groundPx - lookPx - 16f;
			for (int guard = 0; guard < 80 && row * 16f > stop; guard++)
			{
				if (BlocksColumn(world, col, row))
					return groundPx - (row + 1) * 16f;
				row--;
			}
			return float.PositiveInfinity;
		}

		static bool BlocksColumn(IArenaWorld world, int col, int row)
		{
			if (world == null || row < 0)
				return false;
			if ((uint)col >= (uint)Math.Max(world.Width, 0) || row >= world.Height)
				return false;
			return (world.At(col, row) & CellStuff.Solid) != 0;
		}
	}
}
