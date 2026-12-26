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
	/// ("SlopeDownLeft: Only the bottom and left sides are solid", ...). Outside the world is solid, and so is its outer band,
	/// which Terraria keeps the player out of (<see cref="WorldBorder"/>).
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
			if (WorldBorder.Solid(x, y, Main.maxTilesX, Main.maxTilesY))
				return TileCell.Solid;   // the edge of the world blocks, where Terraria holds the player (WorldBorder)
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
	///    mesh caps with every fighter's supporting neighbourhood retained.
	///  - PARTNERS (Nana fix, 2026-10-22): the DLL exposes a slot's sub-fighter, the Ice Climbers' Nana (NativeNana.ReadStateSub,
	///    MTB v2.8; <see cref="ReadPartners"/>). She is a fighter of the union and of the keep-out, after the mains: her own ring,
	///    else her 8 x 8 support, before a main's ring shrinks (LocalCollisionWindows.Build). Before this she was covered only
	///    while she stayed inside Popo's window, about the screen around him: off screen she lost her floor (and a new step ramp
	///    could close over her feet) and fell through the world, with no blast zone to end it in Terrasmash. When she does not
	///    fit at all the window is built for the mains alone, as before (a partner never costs a main its floor), and she is
	///    tried again after <see cref="PartnerRetryTicks"/> ticks.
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
		public const int PollTicks = WindowPlanner.PollTicks;
		public const int LeadFrames = 30;
		public const int MinTicksBetweenMoves = WindowPlanner.MinTicksBetweenMoves;
		public const int DiagnosticEveryTicks = 30;
		public const int StatsEveryTicks = 60;

		private static readonly (int W, int H)[] Sizes = { (EngineDriver.WindowTilesW, EngineDriver.WindowTilesH), (60, 34), (30, 20), (24, 16), (16, 16) };   // the last two: fire run, finding 5 (EngineDriver.WindowSizes)

		/// <summary>
		/// Grok review of the Nana fix: when the partners (Nana) are tried again, shared with EngineDriver's reload so neither retries every
		/// few ticks. The streamer's decision itself (when to move, what to build) is <see cref="WindowPlanner"/>, which the tests run.
		/// </summary>
		public static readonly PartnerCadence Cadence = new();
		private static readonly WindowPlanner Planner = new(Cadence, Sizes);

		private static uint _lastDiag, _lastStats;
		private static readonly uint[] _stats = new uint[MeleeCoreCollision.StatCount];
		private static uint _seenCapped, _seenGroundLeft;
		private static float _lastX, _lastY;
		private static bool _haveLast;

		/// <summary>A per-frame move of slot 0 above this (Melee units) is a jump of the host (a re-creation), not motion
		/// (Kirby's up throw carries its victim at about 24.5 u per frame).</summary>
		public const float MaxLeadDeltaUnits = 64f;
		private static readonly WindowPlanner.Positions _fighters = new(MeleeCore.MaxSlots);

		/// <summary>Ticks before partners left out of the window (they did not fit with the mains) are tried again.</summary>
		public const int PartnerRetryTicks = PartnerCadence.RetryTicks;
		private static readonly List<(int Slot, MtbFighterState State)> _partnerStates = new();
		private static readonly WindowPlanner.Positions _partners = new(MeleeCore.MaxSlots);

		/// <summary>Counters for the log and the lab.</summary>
		public static int TileReloads, WindowMoves, ConverterReloads, BuildFailures, NotAllCovered, HostMoves;

		/// <summary>How many times the partners (Nana) were left out of a window (the streamer's and EngineDriver's reload).</summary>
		public static int PartnersLeftOut => Cadence.TimesLeftOut;

		/// <summary>From the tile hooks: (i, j) changed; the next tick re-reads the window if it is inside.</summary>
		public static void MarkDirty(int i, int j)
		{
			CollisionMesh m = EngineDriver.Session?.Mesh;
			if (m != null && i >= m.TileX - 1 && i <= m.TileX + m.Width && j >= m.TileY - 1 && j <= m.TileY + m.Height)
				Planner.MarkDirty();
		}

		public override void OnWorldUnload()
		{
			Planner.Reset();
			_lastDiag = _lastStats = 0;
			_seenCapped = _seenGroundLeft = 0;
			_haveLast = false;
			TileCollision.KeepOut.Clear();
			TileCollision.Installed = null;
			HoleDiagLog.WorldChanged();
		}

		/// <summary>
		/// D-user-terrasmash-stepup: the 1-block and half-block steps of Terraria's terrain are 45 degree ramps in the engine's
		/// collision in Terrasmash only (the world arena, no arena anchor). The original modes (an anchor: STOCK, TIME, STAMINA,
		/// key G) keep the plain tile collision. Read by every TileCollision.Build (EngineDriver's spawn and reload, this streamer).
		/// </summary>
		public static bool StepRampsWanted()
			=> global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode == global::MeleeTerraria.Common.Terrasmash.TerrasmashMode.Terrasmash
			   && !global::MeleeTerraria.Common.Modes.MeleeModes.AnchorActive;

		public override void Load()
		{
			TileCollision.StepRampsGate = StepRampsWanted;
			// 1-tile holes are a floor in every mode that builds Melee collision from Terraria tiles (Terrasmash and the
			// anchor modes on that terrain). Narrow to Terrasmash only by changing the next line to:
			// () => StepRampsWanted() ? 1 : 0
			TileCollision.GapBridgeGate = () => 1;
			// Hole diagnostics (2026-10-23): a "[holediag]" line when the gap pass rejects a 1-tile hole near a fighter and when a fighter stays
			// inside a 1-tile column (HoleDiagPolicy.cs). Throttled; reads tiles and fighters, changes none.
			HoleDiagLog.Install(line => Mod.Logger.Info(line), () => Main.GameUpdateCount, HoleLiquidChar, HoleRawCell);
		}

		public override void Unload()
		{
			TileCollision.StepRampsGate = null;
			TileCollision.GapBridgeGate = null;
			HoleDiagLog.Uninstall();
		}

		/// <summary>Hole diagnostics: the liquid in a world tile ('.' none, 'w' water, 'l' lava, 'h' honey, 's' shimmer). The gap pass never reads it: Classify sees no liquid.</summary>
		private static char HoleLiquidChar(int x, int y)
		{
			if (!WorldGen.InWorld(x, y))
				return '?';
			Tile t = Main.tile[x, y];
			if (t.LiquidAmount == 0)
				return '.';
			return t.LiquidType switch
			{
				LiquidID.Water => 'w',
				LiquidID.Lava => 'l',
				LiquidID.Honey => 'h',
				LiquidID.Shimmer => 's',
				_ => '?',
			};
		}

		/// <summary>Hole diagnostics: Terraria's own view of a tile (type and the flags Classify reads), so a rim that is not what it looks like shows in the log.</summary>
		private static string HoleRawCell(int x, int y)
		{
			if (!WorldGen.InWorld(x, y))
				return "outside";
			Tile t = Main.tile[x, y];
			if (!t.HasTile)
				return t.WallType > 0 ? "none+wall" : "none";
			int type = t.TileType;
			string flags = (Main.tileSolid[type] ? "solid" : "notsolid") + (Main.tileSolidTop[type] ? ",solidtop" : "") + (TileID.Sets.Platforms[type] ? ",platform" : "")
				+ (t.IsActuated ? ",actuated" : "") + (t.IsHalfBlock ? ",half" : "") + (t.Slope != SlopeType.Solid ? ",slope" + (int)t.Slope : "")
				+ (t.LiquidAmount > 0 ? ",liquid" : "");
			return "T" + type + "[" + flags + "]";
		}

		private static (int X, int Y) TileOf(float ux, float uy, CollisionMesh m)
		{
			float px = TileCollision.UnitsToPxX(ux, m.OriginPxX), py = TileCollision.UnitsToPxY(uy, m.OriginPxY);
			return ((int)MathF.Floor(px / TileCollision.TilePx), (int)MathF.Floor(py / TileCollision.TilePx));
		}

		/// <summary>
		/// Nana fix (2026-10-22): the partner fighters the collision must cover (LocalCollisionWindows.CoversPartner), with their slot:
		/// sub-fighter 1 of every slot that has a fighter (NativeNana.ReadStateSub; today only the Ice Climbers' Nana), slot 0 while
		/// it is the local fighter. Empty with a DLL without mtb_read_state_sub. EngineDriver's own reload reads them here too.
		/// </summary>
		public static void ReadPartners(EngineSession s, List<(int Slot, MtbFighterState State)> into)
		{
			into.Clear();
			if (s == null || !NativeNana.HasStateSub)
				return;
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				if (slot == 0 ? !s.HasFighter || s.LocalDetached : !s.HasOther(slot))
					continue;
				if (NativeNana.ReadStateSub(slot, NativeNana.SubPartner, out MtbFighterState st) >= 0
				    && LocalCollisionWindows.CoversPartner(st.Exists, st.ActionState, st.PosX, st.PosY))
					into.Add((slot, st));
			}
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

			// Nana fix: the partners (the Ice Climbers' Nana) are always in the keep-out, and in the window unless they were left out
			// less than PartnerRetryTicks ago (they did not fit with the mains; the planner's cadence decides).
			ReadPartners(s, _partnerStates);

			// D-user-terrasmash-stepup: every fighter's feet, so no build of this tick (this one, EngineDriver's) puts a NEW ramp's
			// virtual solid around a fighter (TileCollision.KeepOut; the ramps of the installed mesh stay).
			TileCollision.Installed = m;
			TileCollision.KeepOut.Clear();
			TileCollision.KeepOut.Add((TileCollision.UnitsToPxX(st.PosX, m.OriginPxX), TileCollision.UnitsToPxY(st.PosY, m.OriginPxY)));
			for (int i = 1; i < MeleeCore.MaxSlots; i++)
				if (s.HasOther(i))
					TileCollision.KeepOut.Add((TileCollision.UnitsToPxX(s.OtherStates[i].PosX, m.OriginPxX), TileCollision.UnitsToPxY(s.OtherStates[i].PosY, m.OriginPxY)));
			foreach (var (_, ps) in _partnerStates)
				TileCollision.KeepOut.Add((TileCollision.UnitsToPxX(ps.PosX, m.OriginPxX), TileCollision.UnitsToPxY(ps.PosY, m.OriginPxY)));
			// Hole diagnostics: a fighter that stays inside a 1-tile column gets a "[holediag] fall-in" line (allocation free until one is due).
			HoleDiagLog.Watch.Step(now, m, TileCollision.KeepOut);

			_fighters.Clear();
			_fighters.Add(TileOf(st.PosX, st.PosY, m));
			// Slots 1..3 too (the lab rival, the CPU dummies of docs/TERRASMASH_MODES.md "CPU de entrenamiento"), except a dummy that
			// is dead or asleep (ActionState 0..11, Dead* / Sleep: past a blast zone, waiting for the respawn platform).
			for (int i = 1; i < MeleeCore.MaxSlots; i++)
				if (s.HasOther(i) && !(s.IsPlanned(i) && s.OtherStates[i].ActionState >= 0 && s.OtherStates[i].ActionState <= 11))   // agent:fable-p2: local humans too
					_fighters.Add(TileOf(s.OtherStates[i].PosX, s.OtherStates[i].PosY, m));
			_partners.Clear();
			foreach (var (_, ps) in _partnerStates)
				_partners.Add(TileOf(ps.PosX, ps.PosY, m));

			// Slot 0's motion (vx, vy above), Melee units per frame -> tiles per frame (Y flips), LeadFrames ahead; ChooseWindow
			// clamps it with the margins of the size it builds, and so does a union with partners for the local fighter's ring.
			float k = MeleeUnits.ToPixels / TileCollision.TilePx;
			int leadX = (int)MathF.Round(vx * k * LeadFrames);
			int leadY = (int)MathF.Round(-vy * k * LeadFrames);

			var input = new WindowPlanner.WindowInput(m, _fighters.Current(), _partners.Current(), now, leadX, leadY);
			WindowPlanner.WindowResult r = Planner.Step(in input, TileCollisionWorld.Classify, TileCollisionWorld.Sample, mesh => s.ReloadCollision(mesh) ? s.Mesh : null);
			if (r.PartnersTried)
				NotePartners(r);
			switch (r.Kind)
			{
				case WindowPlanner.StepKind.None:
					return;
				case WindowPlanner.StepKind.BuildFailed:
					BuildFailures++;
					Mod.Logger.Warn($"[engine] collision kept: the terrain does not fit the engine's limits ({(string.IsNullOrEmpty(r.Why) ? "no window fits" : r.Why)})");
					return;
				case WindowPlanner.StepKind.ReloadFailed:
					Mod.Logger.Warn($"[engine] collision reload ({r.Reason}) failed: {s.FailReason}");
					return;   // the session failed: EngineDriver gives up on its next PreUpdate
			}
			if (!r.All)
				NotAllCovered++;
			switch (r.Reason)
			{
				case "window": WindowMoves++; break;
				case "converter": ConverterReloads++; break;
				default: TileReloads++; break;
			}
			// Grok review: a window move writes its line at most every MoveLogGate.EveryTicks ticks (a Nana on her 8 x 8 support and a hit of 9 u per
			// frame moved it every tick and wrote every one).
			if (r.LogMove)
				Mod.Logger.Info($"[engine] collision ({r.Reason}): {s.Mesh.Summary()}; ex {s.LastLoadWasEx}, skipped {s.SkippedReloads}" +
				                (r.All ? "" : "; the fighters are too far apart: the window follows slot 0 only") +
				                (r.PartnersIn ? $"; with {_partners.Count} partner(s) (Nana)" : r.PartnersTried ? "; the partners (Nana) left out" : "") +
				                (r.HeldMoves > 0 ? $"; {r.HeldMoves} more window move(s) since the last line" : "") +
				                $"; f={Main.GameUpdateCount}");
		}

		/// <summary>
		/// Nana fix: after a build with the partners, whether they fit. Left out (the mains alone were built), they wait
		/// <see cref="PartnerRetryTicks"/> ticks (<see cref="Cadence"/>); one log line when they leave the window, with where they are and why
		/// (never empty), and one when they come back.
		/// </summary>
		private static void NotePartners(in WindowPlanner.WindowResult r)
		{
			var log = ModContent.GetInstance<MeleeTerraria>()?.Logger;
			switch (r.PartnerOutcome)
			{
				case PartnerCadence.Outcome.BackAgain:
					log?.Info("[engine] collision: the partners (Nana) are covered again");
					break;
				case PartnerCadence.Outcome.FirstLeftOut:
					var who = new System.Text.StringBuilder();
					foreach (var (slot, ps) in _partnerStates)
						who.Append($"; slot {slot}'s partner at ({ps.PosX:F1}, {ps.PosY:F1}) u, action {ps.ActionState} ({EngineActionClips.MotionName(ps.ActionState) ?? "?"}), " +
						           $"airborne {ps.Airborne}, floor line {ps.FloorLine}");
					log?.Warn($"[engine] collision: the partners (Nana) do not fit with the mains ({r.PartnerWhy}): the window covers the mains only, " +
					          $"partners tried again every {PartnerRetryTicks} ticks (left out {Cadence.TimesLeftOut} time(s))" + who);
					break;
			}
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
