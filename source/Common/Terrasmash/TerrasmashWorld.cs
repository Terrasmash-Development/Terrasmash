// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.ObjectData;
using MeleeTerraria.Common.Modes;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>The live world as the arena rules read it (Main.tile, Main.Map, the surface, the beach distance).</summary>
	public sealed class TerrasmashWorld : IArenaWorld
	{
		public int Width => Main.maxTilesX;
		public int Height => Main.maxTilesY;
		public double Surface => Main.worldSurface;
		public int BeachDistance => WorldGen.beachDistance;

		public CellStuff At(int x, int y)
		{
			if (!WorldGen.InWorld(x, y))
				return CellStuff.Solid | CellStuff.Tile;
			Tile t = Main.tile[x, y];
			CellStuff c = CellStuff.Empty;
			if (t.HasTile)
			{
				c |= CellStuff.Tile;
				int type = t.TileType;
				if (TileID.Sets.Platforms[type] || Main.tileSolidTop[type])
					c |= CellStuff.Platform;
				else if (Main.tileSolid[type] && t.HasUnactuatedTile)
					c |= CellStuff.Solid;
			}
			if (t.WallType != 0)
				c |= CellStuff.Wall;
			if (t.LiquidAmount > 0)
				c |= t.LiquidType == LiquidID.Lava ? CellStuff.Lava : CellStuff.Water;
			return c;
		}

		public bool Revealed(int x, int y) => WorldGen.InWorld(x, y) && Main.Map != null && Main.Map.IsRevealed(x, y);
	}

	/// <summary>
	/// Final Destination's block: this mod's own tile (its own 16 x 16 art, nothing of the game), solid, unbreakable
	/// and explosion-proof, so a match never loses its floor and "remove" can be exact: only tiles of this type are ever
	/// touched when Final Destination goes away.
	/// </summary>
	public class FinalDestinationTile : ModTile
	{
		public override string Texture => "MeleeTerraria/Assets/Terrasmash/FinalDestinationTile";

		public override void SetStaticDefaults()
		{
			Main.tileSolid[Type] = true;
			Main.tileMergeDirt[Type] = false;
			Main.tileBlockLight[Type] = true;
			Main.tileLighted[Type] = false;
			Main.tileNoFail[Type] = true;
			TileID.Sets.CanBeClearedDuringGeneration[Type] = false;
			MineResist = 1000f;
			MinPick = int.MaxValue;
			DustType = DustID.BlueCrystalShard;
			AddMapEntry(new Color(70, 90, 150), CreateMapEntryName());
		}

		public override bool CanKillTile(int i, int j, ref bool blockDamaged) => false;

		public override bool CanExplode(int i, int j) => false;

		public override bool CanDrop(int i, int j) => false;
	}

	/// <summary>
	/// big-battlefield: the pass-through platforms of Big Battlefield. Final Destination's art and rules (unbreakable, explosion-proof,
	/// no drop) under their own type, solid AND solid-top: Terraria's collision and the engine's converter (TileCollisionWorld.Classify:
	/// tileSolid, then tileSolidTop) make it a one-way platform, and its type is the engine's NoLedgePlatformType (TileCell.PlatformNoLedge):
	/// in Ultimate the six platforms have no ledge. It is not TileID.Sets.Platforms (Terraria would frame it as a platform sheet, which
	/// the block texture is not); WorldGen.SolidTile and Collision.SolidCollision skip solid-top tiles, so landings, spawn checks and
	/// King Slime's rescue keep to the deck. Only the arena's builder places it (FinalDestinationBuild), and its removal is exact.
	/// </summary>
	public class BigBattlefieldPlatformTile : ModTile
	{
		public override string Texture => "MeleeTerraria/Assets/Terrasmash/FinalDestinationTile";

		public override void SetStaticDefaults()
		{
			Main.tileSolid[Type] = true;
			Main.tileSolidTop[Type] = true;
			Main.tileMergeDirt[Type] = false;
			Main.tileBlockLight[Type] = false;
			Main.tileLighted[Type] = false;
			Main.tileNoFail[Type] = true;
			TileID.Sets.CanBeClearedDuringGeneration[Type] = false;
			MineResist = 1000f;
			MinPick = int.MaxValue;
			DustType = DustID.BlueCrystalShard;
			AddMapEntry(new Color(70, 90, 150), CreateMapEntryName());
			Engine.TileCollisionWorld.NoLedgePlatformType = Type;
		}

		public override void Unload() => Engine.TileCollisionWorld.NoLedgePlatformType = -1;

		public override bool CanKillTile(int i, int j, ref bool blockDamaged) => false;

		public override bool CanExplode(int i, int j) => false;

		public override bool CanDrop(int i, int j) => false;
	}

	/// <summary>
	/// Builds and removes Final Destination in the world and keeps the record with the world's data
	/// (docs/TERRASMASH_MODES.md). FD NEVER replaces anything: it is placed only where FinalDestinationPlacement says the
	/// whole blast-zone box is empty (no tile, wall or liquid). The record (anchor and footprint) is saved in the world tag: a game
	/// closed mid-match removes FD at the next load of that world (tiles and mod data are saved together, so they agree).
	/// hotfix-bossrush (item 5): the life of FD is FdLife (Terraria-free, tested): the record keeps every footprint cell that was not
	/// default and the removal writes each cell back exactly (FinalDestinationBuild); Save and Exit removes FD BEFORE the world is
	/// saved (PreSaveAndQuit; OnWorldUnload ran after the save, so the file kept FD until the next load); a world load sweeps away
	/// any FD tile left without a record by older builds (ArenaSweep); the player's map is refreshed where FD stood (ArenaMapRefresh).
	/// big-battlefield: the same life for Big Battlefield (the stage select's default): its deck and hull are FinalDestinationTile, its six
	/// platforms BigBattlefieldPlatformTile, all in the one record (version 3) and written back exactly on every exit.
	/// </summary>
	public class FinalDestinationWorld : ModSystem
	{
		public const string TagKey = "terrasmashFinalDestination";

		/// <summary>The Final Destination (big-battlefield: or Big Battlefield) standing in this world, or null.</summary>
		public static FinalDestinationPlacement.FdRecord Current => _life.Current;

		/// <summary>FD's life in this world: the record, the journal (applied at PostWorldLoad, see WorldJournal) and the exits.</summary>
		private static readonly FdLife _life = new();
		/// <summary>g28: a crash's journal removed the arena at PostWorldLoad, before the player had spawned. OnEnterWorld applies it.</summary>
		private static LoadReturn _loadReturn;
		private static FinalDestinationShape _shape, _big;
		private static Action<bool> _onAnchor;

		/// <summary>The live cells FD is built in (Main.tile through FloorCellReader: every member read and written).</summary>
		private sealed class LiveFdCells : IFdCells
		{
			private readonly ushort _type = (ushort)ModContent.TileType<FinalDestinationTile>();
			private readonly ushort _platform = (ushort)ModContent.TileType<BigBattlefieldPlatformTile>();
			public bool InWorld(int x, int y) => WorldGen.InWorld(x, y);
			public BossRush.ArenaFloor.CellState Read(int x, int y) => FloorCellReader.Read(Main.tile[x, y]);
			public bool IsOurs(int x, int y) { Tile t = Main.tile[x, y]; return t.HasTile && (t.TileType == _type || t.TileType == _platform); }
			public void PlaceFd(int x, int y) => Place(x, y, _type);
			public void PlacePlatform(int x, int y) => Place(x, y, _platform);
			private static void Place(int x, int y, ushort type)
			{
				Tile t = Main.tile[x, y];
				t.HasTile = true;
				t.TileType = type;
				t.IsActuated = false;
				t.IsHalfBlock = false;
				t.Slope = SlopeType.Solid;
			}
			public void Write(int x, int y, in BossRush.ArenaFloor.CellState state) => FloorCellReader.Write(Main.tile[x, y], in state);
			public void Frame(int x, int y, bool reset) => WorldGen.TileFrame(x, y, resetFrame: reset, noBreak: true);
		}

		private static void Log(string s) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[terrasmash] " + s);

		/// <summary>FD's shape from the user's GrNLa.dat (EngineConfig.MeleeFilesDir), read once; built-in when missing.</summary>
		public static FinalDestinationShape FinalDestinationStage
		{
			get
			{
				if (_shape == null)
				{
					var ec = ModContent.GetInstance<Configs.EngineConfig>();
					string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ec?.MeleeFilesDir);
					_shape = FinalDestinationShape.FromFile(System.IO.Path.Combine(dir, FinalDestinationShape.FinalDestinationFile), out string why);
					ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[terrasmash] Final Destination shape: {_shape.Source}, deck {_shape.DeckWidthTiles} tiles, {_shape.Rows} rows, {_shape.FootprintCount} tiles" + (why != null ? $" ({why})" : ""));
				}
				return _shape;
			}
		}

		/// <summary>big-battlefield: Big Battlefield's shape (Smash Ultimate's numbers, built in), made once.</summary>
		public static FinalDestinationShape BigBattlefieldStage
		{
			get
			{
				if (_big == null)
				{
					_big = FinalDestinationShape.BigBattlefield();
					Log($"Big Battlefield shape: {_big.Source}, deck {_big.DeckWidthTiles} tiles, {_big.Rows} rows, {_big.Platforms.Length} platforms, {_big.FootprintCount} tiles; " +
					    $"blast box {FinalDestinationShape.BlastBoxOffsets(_big)}, camera box {FinalDestinationShape.CameraBoxOffsets(_big)}");
				}
				return _big;
			}
		}

		/// <summary>big-battlefield: the shape of a stage.</summary>
		public static FinalDestinationShape ShapeFor(ArenaStage stage) => stage == ArenaStage.BigBattlefield ? BigBattlefieldStage : FinalDestinationStage;

		/// <summary>
		/// The STANDING arena's shape (big-battlefield): Big Battlefield's while one stands, else Final Destination's (from the user's
		/// GrNLa.dat, read once; built-in when missing). What a reader of the arena's deck, platforms or ledges asks
		/// (BossRushSystem's rescue landing and spawn planner: DeckWidthTiles, Platforms, DeckRect, LedgeTiles).
		/// </summary>
		public static FinalDestinationShape Shape => Current != null ? ShapeFor((ArenaStage)Current.Stage) : FinalDestinationStage;

		public override void Load()
		{
			// The arena anchor removed = the match is over (or the anchor moved): Final Destination goes away with it.
			_onAnchor = active => { if (!active) RemoveIfPlaced("the arena anchor was removed"); };
			MeleeModes.AnchorChanged += _onAnchor;
		}

		public override void Unload()
		{
			if (_onAnchor != null)
				MeleeModes.AnchorChanged -= _onAnchor;
			_onAnchor = null;
			_life.Forget();
			_shape = null;
			_big = null;
			_loadReturn = default;
		}

		public override void SaveWorldData(TagCompound tag)
		{
			var f = _life.SaveFields();
			if (f == null)
				return;
			tag[TagKey] = new TagCompound
			{
				["version"] = (int)f["version"],
				["anchorX"] = (int)f["anchorX"],
				["anchorY"] = (int)f["anchorY"],
				["raster"] = (string)f["raster"],
				["rows"] = (int[])f["rows"],
				["placed"] = (long)f["placed"],
				["saved"] = (int[])f["saved"],
				["stage"] = (int)f["stage"],            // big-battlefield
				["platforms"] = (int[])f["platforms"],
				["spawnKind"] = (int)f["spawnKind"],   // g28
				["spawnX"] = (int)f["spawnX"],
				["spawnY"] = (int)f["spawnY"],
			};
		}

		public override void LoadWorldData(TagCompound tag)
		{
			_life.LoadFields(null);
			if (!tag.ContainsKey(TagKey))
				return;
			TagCompound t = tag.GetCompound(TagKey);
			var fields = new Dictionary<string, object>
			{
				["version"] = t.GetInt("version"),
				["anchorX"] = t.GetInt("anchorX"),
				["anchorY"] = t.GetInt("anchorY"),
				["raster"] = t.GetString("raster"),
				["rows"] = t.GetIntArray("rows"),
				["placed"] = t.GetLong("placed"),
			};
			if (t.ContainsKey("saved"))
				fields["saved"] = t.GetIntArray("saved");   // hotfix-bossrush (item 5): version 2 only
			if (t.ContainsKey("stage"))
				fields["stage"] = t.GetInt("stage");        // big-battlefield: this build on
			if (t.ContainsKey("platforms"))
				fields["platforms"] = t.GetIntArray("platforms");
			if (t.ContainsKey("spawnKind"))
				fields["spawnKind"] = t.GetInt("spawnKind");   // g28: absent on a journal from before this
			if (t.ContainsKey("spawnX"))
				fields["spawnX"] = t.GetInt("spawnX");
			if (t.ContainsKey("spawnY"))
				fields["spawnY"] = t.GetInt("spawnY");
			_life.LoadFields(fields);
		}

		/// <summary>tModLoader calls this BEFORE LoadWorldData (WorldJournal): nothing to restore yet; a record of another world is dropped.</summary>
		public override void OnWorldLoad()
		{
			_life.OnWorldLoad();
			_loadReturn = default;
		}

		/// <summary>
		/// After LoadWorldData (R2, review R1 finding 1): a Final Destination left by a game closed mid-match is removed now, each cell
		/// written back. hotfix-bossrush (item 5): then any FD tile left WITHOUT a record (older builds) is swept away.
		/// </summary>
		public override void PostWorldLoad()
		{
			var restored = new List<(int X, int Y)>();
			int removed = _life.PostWorldLoad(new LiveFdCells(), restored);
			if (removed > 0 || restored.Count > 0)
				Log($"world load (PostWorldLoad): {removed} Final Destination tiles removed from the journal (each cell written back as it was)");
			if (_life.RestoredSpawn.Known)
			{
				// The player spawns after this (Player.Spawn, then OnEnterWorld). Remember the spawn; do not move anyone yet.
				_loadReturn = new LoadReturn
				{
					Pending = true, Spawn = _life.RestoredSpawn,
					AnchorX = _life.LastAnchorX, AnchorY = _life.LastAnchorY, Stage = _life.LastStage,
				};
				Log("world load: the spawn recorded before the arena is " + DescribeSpawn(_life.RestoredSpawn));
			}
			ushort type = (ushort)ModContent.TileType<FinalDestinationTile>();
			ushort platform = (ushort)ModContent.TileType<BigBattlefieldPlatformTile>();   // big-battlefield: its platforms too
			List<(int X, int Y)> orphans = SweepOrphans(type, platform);
			if (orphans.Count > 0)
				Log($"world load (PostWorldLoad): {orphans.Count} arena tiles (Final Destination's or Big Battlefield's) without a record cleared, around {Describe(orphans)}");
			restored.AddRange(orphans);
			ArenaMapRefresh.Refresh(restored);
		}

		/// <summary>hotfix-bossrush (item 5): every tile of this type in the world is an orphan at load time (no match runs then); its tile part is cleared (ArenaSweep).</summary>
		internal static List<(int X, int Y)> SweepOrphans(ushort type) => SweepOrphans(type, type);

		/// <summary>big-battlefield: the same for two types in one pass over the world.</summary>
		internal static List<(int X, int Y)> SweepOrphans(ushort type, ushort other)
			=> ArenaSweep.Sweep(Main.maxTilesX, Main.maxTilesY,
				(x, y) => { Tile t = Main.tile[x, y]; return t.HasTile && (t.TileType == type || t.TileType == other); },
				(x, y) => FloorCellReader.Read(Main.tile[x, y]),
				(x, y, st) => FloorCellReader.Write(Main.tile[x, y], in st));

		/// <summary>Where a list of cells lies, for the log: its box.</summary>
		internal static string Describe(List<(int X, int Y)> cells)
		{
			int l = int.MaxValue, r = int.MinValue, t = int.MaxValue, b = int.MinValue;
			foreach (var (x, y) in cells) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
			return $"tiles {l}..{r} x {t}..{b}";
		}

		/// <summary>hotfix-bossrush (item 5): Save and Exit: FD goes BEFORE the world (and the map) is saved, so the file never holds it.</summary>
		public override void PreSaveAndQuit()
		{
			if (Current != null)
				RemoveIfPlaced("save and exit: removed before the world is saved");
		}

		public override void OnWorldUnload()
		{
			// Leaving the world ends the match: FD goes away with it (Save and Exit already removed it before the save).
			RemoveIfPlaced("the world was left");
			_life.OnWorldUnload(new LiveFdCells());
			_loadReturn = default;
		}

		/// <summary>True when the cell holds this mod's Final Destination tile (big-battlefield: or a Big Battlefield platform tile).</summary>
		public static bool IsOurTile(int x, int y)
		{
			if (!WorldGen.InWorld(x, y))
				return false;
			Tile t = Main.tile[x, y];
			return t.HasTile && (t.TileType == ModContent.TileType<FinalDestinationTile>() || t.TileType == ModContent.TileType<BigBattlefieldPlatformTile>());
		}

		/// <summary>
		/// The world the stage select checks for a NEW match (play-test round M4): with a Final Destination of the match in
		/// progress still standing, its own tiles read as empty, because confirming a new arena removes it first.
		/// </summary>
		public static IArenaWorld ForNewMatch(IArenaWorld world)
			=> Current == null ? world : new FinalDestinationPlacement.WithoutStandingFd(world, Current, IsOurTile);

		/// <summary>
		/// Builds Final Destination with its deck surface at the top edge of the anchor tile's row. Refuses (false, with
		/// why) unless the whole blast-zone box is empty and there is no FD already. Single player (the engine's case).
		/// </summary>
		public static bool Place(int anchorTileX, int anchorTileY, out string why) => Place(anchorTileX, anchorTileY, FinalDestinationStage, out why);

		/// <summary>big-battlefield: the same for a stage (Big Battlefield: its deck, hull and six platforms, its own 129 x 79 blast-zone box empty).</summary>
		public static bool Place(int anchorTileX, int anchorTileY, FinalDestinationShape stage, out string why)
		{
			why = null;
			stage ??= FinalDestinationStage;
			string title = FinalDestinationShape.TitleOf(stage.Stage);
			if (Main.netMode != NetmodeID.SinglePlayer)
			{
				why = title + " can be built in single player only for now";
				return false;
			}
			if (Current != null)
			{
				why = $"a {FinalDestinationShape.TitleOf((ArenaStage)Current.Stage)} is already standing";
				return false;
			}
			var world = new TerrasmashWorld();
			AnchorCheck check = FinalDestinationPlacement.Check(world, anchorTileX, anchorTileY, createFd: true, stage);
			if (!check.Ok)
			{
				why = check.Message(true, stage.DisplayName);
				return false;
			}
			ArenaReturnSpawn prior = CaptureReturn(Main.LocalPlayer);
			_life.Place(new LiveFdCells(), stage, anchorTileX, anchorTileY, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), out int n, prior);
			Log($"{title} built: anchor tile ({anchorTileX}, {anchorTileY}), {n} tiles ({stage.Platforms.Length} platforms), shape {stage.Source}; {FinalDestinationBuild.SavedCount(Current)} cell(s) of the footprint were not default and are kept to be written back; the spawn returns to {DescribeSpawn(prior)} when it is removed");
			return true;
		}

		/// <summary>Takes away the standing Final Destination: every cell that still holds its tile is written back as it was. Returns how many.</summary>
		public static int RemoveIfPlaced(string why)
		{
			var record = Current;
			if (record == null)
				return 0;
			var restored = new List<(int X, int Y)>();
			int n = _life.Remove(new LiveFdCells(), restored);
			ArenaMapRefresh.Refresh(restored);
			Log($"{FinalDestinationShape.TitleOf((ArenaStage)record.Stage)} removed ({why}): {n} tiles at anchor ({record.AnchorX}, {record.AnchorY}), each cell written back as it was ({FinalDestinationBuild.SavedCount(record)} not default)");
			// Save and Exit calls this from PreSaveAndQuit, which runs before Player.SavePlayer (IngameOptions, then
			// WorldGen.SaveAndQuitCallBack). Moving now is what the player file keeps. A match end that already left the
			// blast box is not moved (SpawnDecision).
			if (_life.RestoredSpawn.Known)
				ApplyReturn(Main.LocalPlayer, _life.RestoredSpawn, record.AnchorX, record.AnchorY, record.Stage);
			return n;
		}

		/// <summary>g28: the bed if Player.CheckSpawn still accepts it, else the world start. The match may use the stage spawn meanwhile.</summary>
		private static ArenaReturnSpawn CaptureReturn(Player p)
		{
			int bx = -1, by = -1;
			bool bed = false;
			if (p != null && p.active)
			{
				p.FindSpawn();
				bx = p.SpawnX;
				by = p.SpawnY;
				bed = bx >= 0 && by >= 0 && Player.CheckSpawn(bx, by);
			}
			return ArenaReturnSpawn.Remember(bed, bx, by, Main.spawnTileX, Main.spawnTileY);
		}

		/// <summary>g28: OnEnterWorld, after a crash load armed the pending return in PostWorldLoad. Another character may be the first to enter: each keeps their own bed.</summary>
		internal static void ApplyPendingReturn(Player p)
		{
			if (!_loadReturn.Pending)
				return;
			LoadReturn job = _loadReturn;
			_loadReturn = default;
			ApplyReturn(p, ArenaSpawnRestore.ForEntering(CaptureReturn(p), job.Spawn), job.AnchorX, job.AnchorY, job.Stage);
		}

		/// <summary>
		/// Puts the spawn back (bed via ChangeSpawn, or a bed/world spawn that points inside the removed arena is dropped / put back)
		/// and, when the feet are still in the blast box, moves the player the way Player.Spawn_SetPosition does.
		/// </summary>
		private static void ApplyReturn(Player p, ArenaReturnSpawn spawn, int anchorX, int anchorY, int stageId)
		{
			if (!spawn.Known || p == null || !p.active || p.whoAmI != Main.myPlayer)
				return;
			FinalDestinationShape stage = ShapeFor((ArenaStage)stageId);
			int feetX = (int)((p.position.X + p.width * 0.5f) / 16f);
			int feetY = (int)((p.position.Y + p.height) / 16f);
			SpawnDecision d = ArenaSpawnRestore.Decide(spawn, ArenaSpawnRestore.InsideBlast(feetX, feetY, anchorX, anchorY, stage));
			if (d.Spawn.Bed)
			{
				p.FindSpawn();
				if (p.SpawnX != d.Spawn.X || p.SpawnY != d.Spawn.Y)
					p.ChangeSpawn(d.Spawn.X, d.Spawn.Y);
			}
			else
			{
				p.FindSpawn();
				if (p.SpawnX >= 0 && ArenaSpawnRestore.InsideBlast(p.SpawnX, p.SpawnY, anchorX, anchorY, stage))
					p.RemoveSpawn();
				if (ArenaSpawnRestore.InsideBlast(Main.spawnTileX, Main.spawnTileY, anchorX, anchorY, stage))
				{
					Main.spawnTileX = d.Spawn.X;
					Main.spawnTileY = d.Spawn.Y;
				}
			}
			if (!d.Move)
			{
				Log("spawn is " + DescribeSpawn(d.Spawn) + " (the player was not left on the arena)");
				return;
			}
			p.RemoveAllGrapplingHooks();
			// Player.Spawn_SetPosition (tModLoader, decompiled): floorX * 16 + 8 - width/2, floorY * 16 - height.
			p.position = new Vector2(d.Spawn.X * 16 + 8 - p.width / 2, d.Spawn.Y * 16 - p.height);
			p.velocity = Vector2.Zero;
			p.fallStart = (int)(p.position.Y / 16f);
			global::MeleeTerraria.Common.Camera.MeleeCameraSystem.CutForDiscontinuity();
			Log("spawn restored to " + DescribeSpawn(d.Spawn) + " and the player moved there (they were still on the arena)");
		}

		private static string DescribeSpawn(ArenaReturnSpawn spawn)
			=> !spawn.Known ? "unrecorded" : spawn.Bed ? $"the bed ({spawn.X}, {spawn.Y})" : $"the world start ({spawn.X}, {spawn.Y})";

		private struct LoadReturn
		{
			public bool Pending;
			public ArenaReturnSpawn Spawn;
			public int AnchorX, AnchorY, Stage;
		}
	}

	/// <summary>g28: a crash load removed the arena in PostWorldLoad. Once the player has spawned, their spawn is put back.</summary>
	public class ArenaSpawnPlayer : ModPlayer
	{
		public override void OnEnterWorld()
		{
			if (Player.whoAmI != Main.myPlayer)
				return;
			FinalDestinationWorld.ApplyPendingReturn(Player);
		}
	}

	/// <summary>
	/// hotfix-bossrush (item 5): the player's map shows the cells the arena gave back as they are now. Main.Map keeps what it last saw
	/// (WorldMap.UpdateType, decompiled 2026-10-15, re-reads one cell, keeping its light), so the map saved by Save and Exit and the
	/// map of the next session showed Final Destination where it no longer was. On the main thread in a world the cells are refreshed
	/// at once; during a world load (the map is read after PostWorldLoad) or an unload they wait for the next world tick.
	/// </summary>
	public sealed class ArenaMapRefresh : ModSystem
	{
		private static readonly object Gate = new();
		private static readonly List<(int X, int Y)> Pending = new();
		/// <summary>The thread that runs the world's update (PostUpdateEverything only runs there); -1 before the first tick.</summary>
		private static int _mainThread = -1;

		public override void PostUpdateEverything() => _mainThread = Environment.CurrentManagedThreadId;

		public override void OnWorldLoad()
		{
			lock (Gate)
				Pending.Clear();   // nothing of another world (an unload's cells) reaches this one
		}

		public static void Refresh(List<(int X, int Y)> cells)
		{
			if (cells == null || cells.Count == 0 || Main.dedServ)
				return;
			if (!Main.gameMenu && Environment.CurrentManagedThreadId == _mainThread)
			{
				Apply(cells);
				return;
			}
			lock (Gate)
				Pending.AddRange(cells);
		}

		public override void PostUpdateWorld()
		{
			List<(int X, int Y)> cells;
			lock (Gate)
			{
				if (Pending.Count == 0)
					return;
				cells = new List<(int X, int Y)>(Pending);
				Pending.Clear();
			}
			Apply(cells);
		}

		public override void OnWorldUnload()
		{
			lock (Gate)
				Pending.Clear();
		}

		private static void Apply(List<(int X, int Y)> cells)
		{
			try
			{
				if (Main.Map == null || !Main.mapEnabled)
					return;
				bool any = false;
				foreach (var (x, y) in cells)
					if (WorldGen.InWorld(x, y) && x < Main.Map.MaxWidth && y < Main.Map.MaxHeight && Main.Map.IsRevealed(x, y) && Main.Map.UpdateType(x, y))
						any = true;
				if (any)
				{
					Main.refreshMap = true;
					Main.updateMap = true;
				}
			}
			catch (Exception e)
			{
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[terrasmash] the map could not be refreshed where the arena stood: " + e.Message);
			}
		}
	}

	/// <summary>
	/// Boss Rush v2: the block of the extended floor (Common/BossRush/ArenaFloor.cs). Final Destination's own art and rules
	/// (solid, unbreakable, explosion-proof) under its own type, so its removal is exact and never touches FD's tiles.
	/// </summary>
	public class BossRushFloorTile : ModTile
	{
		public override string Texture => "MeleeTerraria/Assets/Terrasmash/FinalDestinationTile";

		public override void SetStaticDefaults()
		{
			Main.tileSolid[Type] = true;
			Main.tileMergeDirt[Type] = false;
			Main.tileBlockLight[Type] = true;
			Main.tileLighted[Type] = false;
			Main.tileNoFail[Type] = true;
			TileID.Sets.CanBeClearedDuringGeneration[Type] = false;
			MineResist = 1000f;
			MinPick = int.MaxValue;
			DustType = DustID.BlueCrystalShard;
			AddMapEntry(new Color(70, 90, 150), CreateMapEntryName());
		}

		public override bool CanKillTile(int i, int j, ref bool blockDamaged) => false;

		public override bool CanExplode(int i, int j) => false;

		public override bool CanDrop(int i, int j) => false;
	}

	/// <summary>
	/// Builds and removes the boss rush's extended floor (ArenaFloor) in the world and keeps its record with the world's data
	/// as a journal: a game closed mid-run removes the floor at the next load (PostWorldLoad, WorldJournal), the way
	/// FinalDestinationWorld does for FD. The floor needs a BUILT Final Destination (its anchor), is sized from the real visible
	/// world (ArenaFloor.VisibleWorldRect: the screen at Terraria's forced minimum zoom around FD's camera bounds), goes only
	/// into cells whose whole state is default and that touch no original terrain (ArenaFloor.CanHold, FloorCellReader), is the
	/// only tile type its removal clears (walls, liquids, wires, actuators, paints and coatings are never written nor cleared;
	/// the removal writes the whole default state back explicitly: FloorCellReader.ResetToDefault), frames its own cells only
	/// (never a neighbour), and leaves with the anchor, the world or the run.
	/// </summary>
	public class BossRushFloorWorld : ModSystem
	{
		public const string TagKey = "terrasmashBossRushFloor";

		/// <summary>The floor standing in this world, or null.</summary>
		public static BossRush.ArenaFloor.FloorRecord Current { get; private set; }

		private static readonly BossRush.WorldJournal<BossRush.ArenaFloor.FloorRecord> _journal = new();
		private static bool _removeWanted;
		private static Action<bool> _onAnchor;

		/// <summary>The live world as the floor's builder sees it (the cell reading is FloorCellReader, compiled by the tests too).</summary>
		private sealed class LiveFloorWorld : BossRush.ArenaFloor.IFloorWorld
		{
			private readonly ushort _type = (ushort)ModContent.TileType<BossRushFloorTile>();
			private readonly ushort _fd = (ushort)ModContent.TileType<FinalDestinationTile>();
			private readonly ushort _platform = (ushort)ModContent.TileType<BigBattlefieldPlatformTile>();
			public bool InWorld(int x, int y) => WorldGen.InWorld(x, y);
			public bool IsEmpty(int x, int y) => FloorCellReader.IsDefault(Main.tile[x, y]);
			public bool IsFloor(int x, int y) { Tile t = Main.tile[x, y]; return t.HasTile && t.TileType == _type; }
			public bool IsArena(int x, int y) { Tile t = Main.tile[x, y]; return t.HasTile && (t.TileType == _type || t.TileType == _fd || t.TileType == _platform); }
			public void PlaceFloor(int x, int y)
			{
				// only ever a default cell (CanHold): the type and HasTile are all that change; the frame is this cell's own
				Tile t = Main.tile[x, y];
				t.HasTile = true;
				t.TileType = _type;
				WorldGen.TileFrame(x, y, resetFrame: true, noBreak: true);
			}
			/// <summary>R3: every member written back to default explicitly (Tile.ClearTile, decompiled, would leave the type and the frames).</summary>
			public void ClearFloor(int x, int y) => FloorCellReader.ResetToDefault(Main.tile[x, y]);
		}

		private static void Log(string s) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[bossrush floor] " + s);

		public override void Load()
		{
			_onAnchor = active => { if (!active) RemoveNow("the arena anchor was removed"); };
			MeleeModes.AnchorChanged += _onAnchor;
		}

		public override void Unload()
		{
			if (_onAnchor != null)
				MeleeModes.AnchorChanged -= _onAnchor;
			_onAnchor = null;
			Current = null;
			_journal.OnWorldUnload();
			_removeWanted = false;
		}

		public override void SaveWorldData(TagCompound tag)
		{
			if (Current == null)
				return;
			var f = Current.ToFields();
			tag[TagKey] = new TagCompound
			{
				["version"] = (int)f["version"], ["anchorX"] = (int)f["anchorX"], ["anchorY"] = (int)f["anchorY"],
				["left"] = (int)f["left"], ["right"] = (int)f["right"], ["top"] = (int)f["top"], ["bottom"] = (int)f["bottom"],
			};
		}

		public override void LoadWorldData(TagCompound tag)
		{
			_journal.Load(null);
			if (!tag.ContainsKey(TagKey))
				return;
			TagCompound t = tag.GetCompound(TagKey);
			_journal.Load(BossRush.ArenaFloor.FloorRecord.FromFields(new Dictionary<string, object>
			{
				["version"] = t.GetInt("version"), ["anchorX"] = t.GetInt("anchorX"), ["anchorY"] = t.GetInt("anchorY"),
				["left"] = t.GetInt("left"), ["right"] = t.GetInt("right"), ["top"] = t.GetInt("top"), ["bottom"] = t.GetInt("bottom"),
			}));
		}

		/// <summary>tModLoader calls this BEFORE LoadWorldData (WorldJournal): nothing to restore yet; a record of another world is dropped.</summary>
		public override void OnWorldLoad()
		{
			_journal.OnWorldLoad();
			Current = null;
			_removeWanted = false;
		}

		/// <summary>
		/// After LoadWorldData (R2, review R1 finding 1): a floor left by a game closed mid-run is removed now, with the world's tiles
		/// loaded. hotfix-bossrush (item 5): then any floor tile left WITHOUT a record (older builds) is swept away (ArenaSweep).
		/// </summary>
		public override void PostWorldLoad()
		{
			var loaded = _journal.PostWorldLoad();
			if (loaded != null)
			{
				Current = loaded;
				int removed = RemoveNow("the world was loaded with a boss rush floor from an earlier run");
				Log($"world load (PostWorldLoad): {removed} floor tiles removed from the journal {loaded}");
			}
			List<(int X, int Y)> orphans = FinalDestinationWorld.SweepOrphans((ushort)ModContent.TileType<BossRushFloorTile>());
			if (orphans.Count > 0)
			{
				Log($"world load (PostWorldLoad): {orphans.Count} floor tiles without a record (left by an older build) cleared, around {FinalDestinationWorld.Describe(orphans)}");
				ArenaMapRefresh.Refresh(orphans);
			}
		}

		/// <summary>hotfix-bossrush (item 5): Save and Exit: the floor goes BEFORE the world (and the map) is saved, so the file never holds it.</summary>
		public override void PreSaveAndQuit()
		{
			if (Current != null)
				RemoveNow("save and exit: removed before the world is saved");
		}

		public override void OnWorldUnload()
		{
			RemoveNow("the world was left");
			Current = null;
			_removeWanted = false;
			_journal.OnWorldUnload();
		}

		public static bool IsOurTile(int x, int y)
		{
			if (!WorldGen.InWorld(x, y))
				return false;
			Tile t = Main.tile[x, y];
			return t.HasTile && t.TileType == ModContent.TileType<BossRushFloorTile>();
		}

		/// <summary>
		/// Extends the floor of the standing Final Destination (nothing without one: the anchor and the deck are FD's) over the
		/// visible world (ArenaFloor.VisibleWorldRect from Main.screenWidth / screenHeight / ForcedMinimumZoom), into the cells that
		/// may hold it only. Idempotent for the same anchor. Returns the tiles placed (0 when already there or refused).
		/// </summary>
		public static int Extend(out string why)
		{
			why = null;
			_removeWanted = false;
			if (Main.netMode != NetmodeID.SinglePlayer) { why = "single player only"; return 0; }
			var fd = FinalDestinationWorld.Current;
			if (fd == null) { why = "no Final Destination is built: the terrain is the floor"; return 0; }
			if (Current != null)
			{
				if (Current.AnchorX == fd.AnchorX && Current.AnchorY == fd.AnchorY)
					return 0;
				RemoveNow("another anchor");
			}
			// big-battlefield: the standing stage's camera bounds (Big Battlefield's reach +-220.4 u, Final Destination's +-170 u)
			var visible = BossRush.ArenaFloor.VisibleWorldRect(Main.screenWidth, Main.screenHeight, Main.ForcedMinimumZoom, FinalDestinationWorld.Shape);
			var footprint = BossRush.ArenaFloor.FootprintFor(in visible);
			var record = BossRush.ArenaFloor.FloorRecord.At(fd.AnchorX, fd.AnchorY, in footprint);
			int n = BossRush.ArenaFloor.Place(new LiveFloorWorld(), record, out int skipped);
			Current = record;
			Log($"extended floor built at anchor ({record.AnchorX}, {record.AnchorY}): {n} tiles placed, {skipped} cells left alone (FD's own, not default, or next to the world's terrain); " +
			    $"footprint {footprint} covers the visible world: {BossRush.ArenaFloor.Covers(in footprint, in visible)} ({visible}); box {record.Left}..{record.Right} x {record.Top}..{record.Bottom}");
			return n;
		}

		/// <summary>Asks for the normal Final Destination back; the removal waits while a fighter stands on the extension (Tick).</summary>
		public static void RequestNormal()
		{
			if (Current != null)
				_removeWanted = true;
		}

		/// <summary>
		/// A removal asked for outside a run (the pause menu's restart on the arena ends the run and starts the next one a countdown later)
		/// still runs as soon as no fighter stands on the extension; inside a run BossRushSystem ticks it.
		/// </summary>
		public override void PostUpdateWorld()
		{
			if (_removeWanted && !Main.dedServ && !Main.gameMenu && !BossRush.BossRushSystem.Running)
				Tick();
		}

		/// <summary>Every world tick (BossRushSystem): a pending removal runs as soon as no fighter stands on the extension.</summary>
		public static void Tick()
		{
			if (!_removeWanted || Current == null)
				return;
			if (!BossRush.ArenaFloor.CanRemove(Current, FighterTiles(), FinalDestinationWorld.IsOurTile))
				return;
			RemoveNow("the next boss does not need the ground");
		}

		/// <summary>The feet tiles of every fighter of the session (the tile row under the feet pixel).</summary>
		private static IEnumerable<(int X, int Y)> FighterTiles()
		{
			var s = Engine.EngineDriver.Session;
			if (s?.Mesh == null)
				yield break;
			var st = s.State;
			yield return ((int)Math.Floor(Engine.TileCollision.UnitsToPxX(st.PosX, s.Mesh.OriginPxX) / 16f), (int)Math.Floor(Engine.TileCollision.UnitsToPxY(st.PosY, s.Mesh.OriginPxY) / 16f));
			for (int slot = 1; slot < Engine.MeleeCore.MaxSlots; slot++)
			{
				if (!s.HasOther(slot))
					continue;
				var o = s.OtherStates[slot];
				yield return ((int)Math.Floor(Engine.TileCollision.UnitsToPxX(o.PosX, s.Mesh.OriginPxX) / 16f), (int)Math.Floor(Engine.TileCollision.UnitsToPxY(o.PosY, s.Mesh.OriginPxY) / 16f));
			}
		}

		/// <summary>Removes the floor's own tiles now (nothing else). Returns how many.</summary>
		public static int RemoveNow(string why)
		{
			_removeWanted = false;
			if (Current == null)
				return 0;
			var record = Current;
			Current = null;
			// the floor's own cells only (ClearTile); no neighbour is re-framed: the floor never touched one, and FD's own tiles keep their frames
			var removed = new List<(int X, int Y)>();
			int n = BossRush.ArenaFloor.Remove(new LiveFloorWorld(), record, removed);
			ArenaMapRefresh.Refresh(removed);   // hotfix-bossrush (item 5): the player's map too
			Log($"extended floor removed ({why}): {n} tiles at anchor ({record.AnchorX}, {record.AnchorY})");
			return n;
		}
	}
}
