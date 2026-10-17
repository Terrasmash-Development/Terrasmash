// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Physics;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// The Terraria side of the collision (docs/COLLISION_MELEE.md, "Implementacion" and "Intento 2"): Main.tile ->
	/// <see cref="TileCell"/> shapes, and the window of tiles kept around the fighters. The geometry itself is
	/// <see cref="TileCollision"/> (Terraria-free, tested headless).
	///
	/// Classification, read in the IL of Terraria.Collision.TileCollision of the installed tModLoader.dll (attempt 2,
	/// scratchpad w1-collision/ildump): a tile collides if it is HasUnactuatedTile and (Main.tileSolid[type] or
	/// (Main.tileSolidTop[type] and TileFrameY == 0)): a solid-top piece of furniture (a table) is a platform on its top
	/// row only; platforms are tileSolid too, so every platform style collides. tileSolidTop tiles are one-way. A half
	/// block's box starts 8 px lower (halfBrick: tileY += 8, height -= 8): the bottom half. Slopes follow SlopeType
	/// ("SlopeDownLeft: Only the bottom and left sides are solid", ...). Outside the world is solid, as before.
	/// </summary>
	public static class TileCollisionWorld
	{
		/// <summary>
		/// big-battlefield: the tile type whose platforms have no grabbable ends (TileCell.PlatformNoLedge): the arena's Big Battlefield
		/// platform tile sets it when it loads (Terrasmash.BigBattlefieldPlatformTile); -1 = none.
		/// </summary>
		public static int NoLedgePlatformType = -1;

		public static TileCell Classify(int x, int y)
		{
			if (!WorldGen.InWorld(x, y))
				return TileCell.Solid;   // the edge of the world blocks
			Tile t = Main.tile[x, y];
			if (!t.HasUnactuatedTile)
				return TileCell.Empty;
			int type = t.TileType;
			bool solid = Main.tileSolid[type], top = Main.tileSolidTop[type];
			if (!solid && !(top && t.TileFrameY == 0))
				return TileCell.Empty;   // not collidable, or a lower row of solid-top furniture
			if (TileID.Sets.Platforms[type] || top)
			{
				if (type == NoLedgePlatformType && t.Slope == SlopeType.Solid)
					return TileCell.PlatformNoLedge;
				return t.Slope switch
				{
					SlopeType.SlopeDownLeft => TileCell.PlatformSlopeDownLeft,
					SlopeType.SlopeDownRight => TileCell.PlatformSlopeDownRight,
					_ => TileCell.Platform,
				};
			}
			if (t.IsHalfBlock)
				return TileCell.HalfBlock;
			return t.Slope switch
			{
				SlopeType.SlopeDownLeft => TileCell.SlopeDownLeft,
				SlopeType.SlopeDownRight => TileCell.SlopeDownRight,
				SlopeType.SlopeUpLeft => TileCell.SlopeUpLeft,
				SlopeType.SlopeUpRight => TileCell.SlopeUpRight,
				_ => TileCell.Solid,
			};
		}

		/// <summary>The cells of the window [x0, x0 + w) x [y0, y0 + h) in world tiles.</summary>
		public static TileCell[,] Sample(int x0, int y0, int w, int h)
		{
			var g = new TileCell[w, h];
			for (int i = 0; i < w; i++)
			for (int j = 0; j < h; j++)
				g[i, j] = Classify(x0 + i, y0 + j);
			return g;
		}

		/// <summary>True if the world still has exactly the cells of <paramref name="g"/> at (x0, y0).</summary>
		public static bool SameAsWorld(TileCell[,] g, int x0, int y0)
		{
			int w = g.GetLength(0), h = g.GetLength(1);
			for (int i = 0; i < w; i++)
			for (int j = 0; j < h; j++)
				if (g[i, j] != Classify(x0 + i, y0 + j))
					return false;
			return true;
		}
	}

	/// <summary>
	/// Keeps the engine's collision equal to the tiles around the fighters, every tick before the players update (so before
	/// MeleePlayer.PreUpdate steps the engine). Single player, and only while EngineConfig.Enabled and EngineDriver.Active:
	/// with the switch off every hook returns at its first check (tModLoader still loads the class; EngineDriver's rule
	/// "nothing in this folder may run" is kept as "nothing past one static read"). It reloads through
	/// EngineSession.ReloadCollision, which skips identical arrays (hash); a v2.7 DLL carries the fighters' line indices
	/// to the new lines, or to a disabled copy of a vanished one.
	///  - TILES: a broken, placed, hammered or wired tile inside the window (the hooks below mark it) is in the collision
	///    on the next step; every <see cref="PollTicks"/> ticks the window is re-read anyway (falling sand, doors...).
	///  - WINDOW: it keeps EVERY fighter of the session (slot 0 and the lab rival) inside with the margins of its own size
	///    (<see cref="TileCollision.ChooseWindow"/>), re-centred <see cref="LeadFrames"/> frames ahead of slot 0's motion
	///    (its velocity, or what it really moved in the last tick when that is more), before EngineDriver's own 16-tile
	///    reload box is reached; at most every <see cref="MinTicksBetweenMoves"/> ticks, at once when slot 0 is already
	///    outside it (attempt 3). Multiple fighters use the union of per-fighter windows, trimmed nearest-first under the
	///    mesh caps with every fighter's supporting neighbourhood retained. Nana is not exposed by the DLL: she is covered as
	///    long as she stays near Popo.
	///  - CONVERTER: a mesh EngineDriver built (its spawn or its reload, with its own sampler) is rebuilt with this one on
	///    the next tick. With EngineDriver.Sample calling TileCollisionWorld.Sample both give the same arrays and the
	///    reload is skipped by the hash.
	///  - DIAGNOSTIC (attempt 2): when Terraria has moved the player more than EngineDriver.ResyncMarginPx away from the
	///    fighter (what makes EngineDriver re-create it), one log line says by how much and over which tiles, so the cause
	///    of a resync loop is visible in client.log.
	///  - DIAGNOSTIC (attempt 3): every <see cref="StatsEveryTicks"/> ticks the DLL's collision counters are read
	///    (MeleeCoreCollision.Stats); when Melee's squeeze loop had to be stopped (a body jammed in a tiny hole of slopes or
	///    half blocks) or a fighter stayed on the ground on a removed floor, one log line says so and where the player is.
	/// </summary>
	public sealed class TileCollisionStreaming : ModSystem
	{
		public const int PollTicks = 4;
		public const int LeadFrames = 30;
		public const int MinTicksBetweenMoves = 10;
		public const int DiagnosticEveryTicks = 30;
		public const int StatsEveryTicks = 60;

		private static readonly (int W, int H)[] Sizes = { (EngineDriver.WindowTilesW, EngineDriver.WindowTilesH), (60, 34), (30, 20), (24, 16), (16, 16) };   // the last two: fire run, finding 5 (EngineDriver.WindowSizes)

		private static bool _dirty;
		private static CollisionMesh _mine;
		private static uint _lastMove, _lastPoll, _lastDiag, _lastStats;
		private static readonly uint[] _stats = new uint[MeleeCoreCollision.StatCount];
		private static uint _seenCapped, _seenGroundLeft;
		private static float _lastX, _lastY;
		private static bool _haveLast;

		/// <summary>A per-frame move of slot 0 above this (Melee units) is a jump of the host (a re-creation), not motion
		/// (Kirby's up throw carries its victim at about 24.5 u per frame).</summary>
		public const float MaxLeadDeltaUnits = 64f;
		private static readonly List<(int X, int Y)> _fighters = new();

		/// <summary>Counters for the log and the lab.</summary>
		public static int TileReloads, WindowMoves, ConverterReloads, BuildFailures, NotAllCovered, HostMoves;

		/// <summary>From the tile hooks: (i, j) changed; the next tick re-reads the window if it is inside.</summary>
		public static void MarkDirty(int i, int j)
		{
			CollisionMesh m = EngineDriver.Session?.Mesh;
			if (m != null && i >= m.TileX - 1 && i <= m.TileX + m.Width && j >= m.TileY - 1 && j <= m.TileY + m.Height)
				_dirty = true;
		}

		public override void OnWorldUnload()
		{
			_dirty = false;
			_mine = null;
			_lastMove = _lastPoll = _lastDiag = _lastStats = 0;
			_seenCapped = _seenGroundLeft = 0;
			_haveLast = false;
			TileCollision.KeepOut.Clear();
			TileCollision.Installed = null;
		}

		/// <summary>
		/// D-user-terrasmash-stepup: the 1-block and half-block steps of Terraria's terrain are 45 degree ramps in the engine's
		/// collision in TERRASMASH! only (the world arena, no arena anchor). The original modes (an anchor: STOCK, TIME, STAMINA,
		/// key G) keep the plain tile collision. Read by every TileCollision.Build (EngineDriver's spawn and reload, this streamer).
		/// </summary>
		public static bool StepRampsWanted()
			=> global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode == global::MeleeTerraria.Common.Terrasmash.TerrasmashMode.Terrasmash
			   && !global::MeleeTerraria.Common.Modes.MeleeModes.AnchorActive;

		public override void Load() => TileCollision.StepRampsGate = StepRampsWanted;

		public override void Unload() => TileCollision.StepRampsGate = null;

		private static (int X, int Y) TileOf(float ux, float uy, CollisionMesh m)
		{
			float px = TileCollision.UnitsToPxX(ux, m.OriginPxX), py = TileCollision.UnitsToPxY(uy, m.OriginPxY);
			return ((int)MathF.Floor(px / TileCollision.TilePx), (int)MathF.Floor(py / TileCollision.TilePx));
		}

		public override void PreUpdatePlayers()
		{
			if (!EngineConfig.Enabled || Main.netMode != NetmodeID.SinglePlayer || Main.gameMenu)
				return;
			EngineSession s = EngineDriver.Session;
			if (s == null || !s.Ready || !s.HasFighter || s.Mesh == null)
				return;
			Player p = Main.LocalPlayer;
			if (p == null || !p.active || (!EngineDriver.Active(p) && !EngineDriver.CompanionsOnly))
				return;

			CollisionMesh m = s.Mesh;
			uint now = Main.GameUpdateCount;
			MtbFighterState st = s.State;
			if (s.LocalDetached)
				for (int i = 1; i < MeleeCore.MaxSlots; i++)
					if (s.HasOther(i)) { st = s.OtherStates[i]; break; }
			// Attempt 3: slot 0's motion for the lead is its velocity, or what it really moved since the last tick when that is
			// more (thrown or carried by another fighter its own velocity is 0: Kirby's up throw took Young Link out of the
			// window for 17 frames in the fire tests).
			float vx = st.SelfVelX + st.KbVelX, vy = st.SelfVelY + st.KbVelY;
			if (_haveLast)
			{
				float dx = st.PosX - _lastX, dy = st.PosY - _lastY;
				if (MathF.Abs(dx) < MaxLeadDeltaUnits && MathF.Abs(dy) < MaxLeadDeltaUnits && dx * dx + dy * dy > vx * vx + vy * vy)
				{
					vx = dx;
					vy = dy;
				}
			}
			_lastX = st.PosX;
			_lastY = st.PosY;
			_haveLast = true;
			Diagnose(p, s, m, now);
			if (now - _lastStats >= StatsEveryTicks)
			{
				_lastStats = now;
				ReportStats(p);
			}

			// D-user-terrasmash-stepup: every fighter's feet, so no build of this tick (this one, EngineDriver's) puts a NEW ramp's
			// virtual solid around a fighter (TileCollision.KeepOut; the ramps of the installed mesh stay).
			TileCollision.Installed = m;
			TileCollision.KeepOut.Clear();
			TileCollision.KeepOut.Add((TileCollision.UnitsToPxX(st.PosX, m.OriginPxX), TileCollision.UnitsToPxY(st.PosY, m.OriginPxY)));
			for (int i = 1; i < MeleeCore.MaxSlots; i++)
				if (s.HasOther(i))
					TileCollision.KeepOut.Add((TileCollision.UnitsToPxX(s.OtherStates[i].PosX, m.OriginPxX), TileCollision.UnitsToPxY(s.OtherStates[i].PosY, m.OriginPxY)));

			_fighters.Clear();
			_fighters.Add(TileOf(st.PosX, st.PosY, m));
			// Slots 1..3 too (the lab rival, the CPU dummies of docs/TERRASMASH_MODES.md "CPU de entrenamiento"), except a dummy that
			// is dead or asleep (ActionState 0..11, Dead* / Sleep: past a blast zone, waiting for the respawn platform).
			for (int i = 1; i < MeleeCore.MaxSlots; i++)
				if (s.HasOther(i) && !(s.IsPlanned(i) && s.OtherStates[i].ActionState >= 0 && s.OtherStates[i].ActionState <= 11))   // agent:fable-p2: local humans too
					_fighters.Add(TileOf(s.OtherStates[i].PosX, s.OtherStates[i].PosY, m));

			string reason = null;
			bool near = false;
			foreach (var (fx, fy) in _fighters)
				near |= !LocalCollisionWindows.Contains(m, fx, fy, 3);
			// Any fighter already outside the sampled union moves it at once, without waiting
			// MinTicksBetweenMoves (a throw can carry it 5 tiles per frame).
			bool out0 = false;
			foreach (var (fx, fy) in _fighters)
				out0 |= !LocalCollisionWindows.Contains(m, fx, fy, 1);
			if (_fighters.Count > 1 && !ReferenceEquals(m, _mine)) out0 = near = true;
			if (near && (now - _lastMove >= MinTicksBetweenMoves || out0))
				reason = "window";
			else if (!ReferenceEquals(m, _mine))
				reason = "converter";
			else if (_dirty || now - _lastPoll >= PollTicks)
			{
				_lastPoll = now;
				_dirty = false;
				if (m.Grid != null && m.StepRamps == TileCollision.StepRampsActive && m.DeferredRamps == 0 && LocalCollisionWindows.SameAsWorld(m, TileCollisionWorld.Classify))
					return;   // (a flipped step-ramp gate, or a ramp waiting for a fighter to leave its corner: rebuilt as a tile change)
				reason = "tiles";
			}
			if (reason == null)
				return;

			// Slot 0's motion (vx, vy above), Melee units per frame -> tiles per frame (Y flips), LeadFrames ahead; ChooseWindow
			// clamps it with the margins of the size it builds.
			float k = MeleeUnits.ToPixels / TileCollision.TilePx;
			int leadX = (int)MathF.Round(vx * k * LeadFrames);
			int leadY = (int)MathF.Round(-vy * k * LeadFrames);

			CollisionMesh mesh = null;
			string why = null;
			bool all = true;
			var span = _fighters.ToArray();
			if (span.Length > 1)
				mesh = LocalCollisionWindows.Build(span, TileCollisionWorld.Classify, m.OriginPxX, m.OriginPxY, out why);
			if (span.Length == 1 && reason != "window")
				mesh = TileCollision.Build(TileCollisionWorld.Sample(m.TileX, m.TileY, m.Width, m.Height), m.TileX, m.TileY,
					m.OriginPxX, m.OriginPxY, out why);
			foreach (var (sw, sh) in Sizes)
			{
				if (span.Length > 1) break; // Never fall back to a P1-only window after a union build failure.
				if (mesh != null)
					break;
				if (reason != "window" && sw >= m.Width && sh >= m.Height)
					continue;   // already tried at that size
				all = TileCollision.ChooseWindow(span, leadX, leadY, sw, sh, out int ax, out int ay);
				mesh = TileCollision.Build(TileCollisionWorld.Sample(ax, ay, sw, sh), ax, ay, m.OriginPxX, m.OriginPxY, out why);
			}
			if (mesh == null)
			{
				BuildFailures++;
				_mine = m;   // keep the installed collision, and do not rebuild three windows every tick
				_lastPoll = now;
				_lastMove = now;
				Mod.Logger.Warn($"[engine] collision kept: the terrain does not fit the engine's limits ({why})");
				return;
			}
			if (!s.ReloadCollision(mesh))
			{
				Mod.Logger.Warn($"[engine] collision reload ({reason}) failed: {s.FailReason}");
				return;   // the session failed: EngineDriver gives up on its next PreUpdate
			}
			_mine = s.Mesh;
			_lastPoll = now;
			if (!all)
				NotAllCovered++;
			switch (reason)
			{
				case "window": WindowMoves++; _lastMove = now; break;
				case "converter": ConverterReloads++; break;
				default: TileReloads++; break;
			}
			if (reason != "tiles")
				Mod.Logger.Info($"[engine] collision ({reason}): {s.Mesh.Summary()}; ex {s.LastLoadWasEx}, skipped {s.SkippedReloads}" +
				                (all ? "" : "; the fighters are too far apart: the window follows slot 0 only"));
		}

		/// <summary>Attempt 3: one log line when the DLL's squeeze-loop cap or its lost-floor answer acted since the last look.</summary>
		private static void ReportStats(Player p)
		{
			if (!MeleeCoreCollision.Stats(_stats))
				return;
			uint capped = _stats[MeleeCoreCollision.StatSqueezeCappedAir] + _stats[MeleeCoreCollision.StatSqueezeCappedGround];
			uint left = _stats[MeleeCoreCollision.StatGroundLeft];
			if (capped < _seenCapped || left < _seenGroundLeft)
				_seenCapped = _seenGroundLeft = 0;   // the DLL was initialised again
			if (capped == _seenCapped && left == _seenGroundLeft)
				return;
			int tx = (int)MathF.Floor((p.position.X + p.width * 0.5f) / TileCollision.TilePx), ty = (int)MathF.Floor((p.position.Y + p.height - 1f) / TileCollision.TilePx);
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(
				$"[engine] collision counters: Melee's squeeze loop was stopped {capped - _seenCapped} more time(s) ({capped} in total; " +
				$"a body jammed in a tiny hole of slopes or half blocks), fighters left on the ground on a removed floor " +
				$"{left - _seenGroundLeft} more ({left} in total); player feet over tile ({tx},{ty}); " +
				$"deepest squeeze loops air {_stats[MeleeCoreCollision.StatSqueezeMaxAir]} ground {_stats[MeleeCoreCollision.StatSqueezeMaxGround]}");
			_seenCapped = capped;
			_seenGroundLeft = left;
		}

		/// <summary>Logs, at most every <see cref="DiagnosticEveryTicks"/> ticks, a host move that EngineDriver will answer with a resync.</summary>
		private static void Diagnose(Player p, EngineSession s, CollisionMesh m, uint now)
		{
			MtbFighterState st = s.State;
			var feet = new Vector2(p.position.X + p.width * 0.5f, p.position.Y + p.height);
			var fighter = new Vector2(TileCollision.UnitsToPxX(st.PosX, m.OriginPxX), TileCollision.UnitsToPxY(st.PosY, m.OriginPxY));
			float d = Vector2.Distance(feet, fighter);
			if (d <= EngineDriver.ResyncMarginPx)
				return;
			HostMoves++;
			if (now - _lastDiag < DiagnosticEveryTicks)
				return;
			_lastDiag = now;
			int tx = (int)MathF.Floor(feet.X / TileCollision.TilePx), ty = (int)MathF.Floor((feet.Y - 1f) / TileCollision.TilePx);
			int fx = (int)MathF.Floor(fighter.X / TileCollision.TilePx), fy = (int)MathF.Floor((fighter.Y - 1f) / TileCollision.TilePx);
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(
				$"[engine] the player was moved {d:F1} px ({feet.X - fighter.X:F1}, {feet.Y - fighter.Y:F1}) away from the fighter before the step " +
				$"(host moves so far {HostMoves}; EngineDriver re-creates the fighter past {EngineDriver.ResyncMarginPx} px): " +
				$"player feet over tile ({tx},{ty}) = {TileCollisionWorld.Classify(tx, ty)}, below {TileCollisionWorld.Classify(tx, ty + 1)}; " +
				$"fighter over tile ({fx},{fy}) = {TileCollisionWorld.Classify(fx, fy)}, below {TileCollisionWorld.Classify(fx, fy + 1)}; " +
				$"fighter action {st.ActionState} ({EngineActionClips.MotionName(st.ActionState) ?? "?"}), airborne {st.Airborne}, floor line {st.FloorLine}; " +
				$"player velocity ({p.velocity.X:F2}, {p.velocity.Y:F2})");
		}
	}

	/// <summary>Marks the collision window dirty when a tile in it is broken, placed, hammered or wired. Inert without a session.</summary>
	public sealed class TileCollisionDirtyTiles : GlobalTile
	{
		public override void KillTile(int i, int j, int type, ref bool fail, ref bool effectOnly, ref bool noItem)
		{
			if (EngineDriver.Session != null && !fail && !effectOnly)
				TileCollisionStreaming.MarkDirty(i, j);
		}

		public override void PlaceInWorld(int i, int j, int type, Item item)
		{
			if (EngineDriver.Session != null)
				TileCollisionStreaming.MarkDirty(i, j);
		}

		public override bool Slope(int i, int j, int type)
		{
			if (EngineDriver.Session != null)
				TileCollisionStreaming.MarkDirty(i, j);
			return true;   // the default: never stops a hammer
		}

		public override void HitWire(int i, int j, int type)
		{
			if (EngineDriver.Session != null)
				TileCollisionStreaming.MarkDirty(i, j);
		}
	}
}
