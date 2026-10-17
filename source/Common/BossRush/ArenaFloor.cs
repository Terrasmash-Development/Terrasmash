// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// The extended Final Destination of the boss rush (user request 2026-10-15, v2; R2 of review R1, findings 4 and 6): for the
	/// bosses that depend on the ground (<see cref="BossStage.NeedsGround"/>: King Slime, the worms, Deerclops, Queen Slime,
	/// Plantera's hooks, Golem) the stage's floor covers the WHOLE VISIBLE WORLD below the deck: as wide as the widest view the
	/// camera can show in a boss rush and down to its bottom edge (<see cref="VisibleWorldRect"/>: the screen at Terraria's
	/// forced minimum zoom, around any camera centre inside Final Destination's camera bounds, plus a margin); for the others the
	/// normal Final Destination stays.
	/// Safety (user: "solo en espacio vacío por si cualquier cosa"): the floor NEVER replaces or alters anything of the world.
	/// A cell takes a floor tile only when its WHOLE state is the default (<see cref="IsDefaultCell"/>: no tile, no wall, no
	/// liquid, not actuated, no actuator, no wire of any colour, no slope or half block, no paint, no coating, nothing
	/// invisible) AND none of its eight neighbours is original terrain (a neighbour is empty, Final Destination's or the floor's
	/// own), so no original tile is ever written, cleared or even re-framed (Terraria's TileFrame is called on the floor's own
	/// cells only). A cell that is not like that is skipped. Removal clears the floor's own tile type and nothing else; Terraria's
	/// Tile.ClearTile (decompiled: slope 0, halfBrick false, active false, inActive false) puts a default cell back to default
	/// exactly. The footprint record is a journal kept with the world (WorldJournal) so a game closed mid-run removes the floor at
	/// the next load. Terraria-free: the Terraria side is BossRushFloorWorld / FloorCellReader.
	/// </summary>
	public static class ArenaFloor
	{
		/// <summary>Terraria pixels per tile.</summary>
		public const int TilePx = 16;

		/// <summary>Tiles added around the visible rectangle on each side and below (the camera eases and the view edges round).</summary>
		public const int MarginTiles = 4;

		/// <summary>
		/// Terraria's forced minimum zoom (Main.DoDraw / cctor, decompiled 2026-10-15: ForcedMinimumZoom = max(1, screenWidth /
		/// MinimumZoomComparerX, screenHeight / MinimumZoomComparerY) with the comparers 1920 and 1200): the view never shows more
		/// than 1920 x 1200 world pixels, whatever the resolution. The host passes Main.ForcedMinimumZoom itself; this is the same
		/// rule for the tests and the report.
		/// </summary>
		public const float MinimumZoomComparerX = 1920f, MinimumZoomComparerY = 1200f;

		public static float TerrariaForcedMinimumZoom(int screenWidth, int screenHeight)
			=> Math.Max(Math.Max(1f, screenWidth / MinimumZoomComparerX), screenHeight / MinimumZoomComparerY);

		/// <summary>The largest world rectangle the camera can show, in pixels relative to the anchor (x right, y down from the deck row).</summary>
		public readonly struct VisibleRect
		{
			/// <summary>The screen and the zoom it was computed from.</summary>
			public readonly int ScreenWidth, ScreenHeight;
			public readonly float Zoom;
			/// <summary>World pixels the screen shows at that zoom.</summary>
			public readonly float ViewWidthPx, ViewHeightPx;
			/// <summary>Half the width and the depth below the deck that the floor must cover (camera bounds + half the view).</summary>
			public readonly float HalfWidthPx, BottomPx;

			public VisibleRect(int w, int h, float zoom, float viewW, float viewH, float halfWidth, float bottom)
			{
				ScreenWidth = w; ScreenHeight = h; Zoom = zoom; ViewWidthPx = viewW; ViewHeightPx = viewH; HalfWidthPx = halfWidth; BottomPx = bottom;
			}

			public override string ToString() => $"{ScreenWidth}x{ScreenHeight} at zoom {Zoom:F3}: view {ViewWidthPx:F0}x{ViewHeightPx:F0} px, floor must reach +-{HalfWidthPx:F0} px and {BottomPx:F0} px down";
		}

		/// <summary>
		/// The visible world around the arena, as an upper bound: the camera's centre can be anywhere inside Final Destination's
		/// camera bounds (FinalDestinationShape.CamLeftUnits..CamRightUnits, CamBottomUnits; the stage's own limits, which
		/// MeleeModes sends to the engine with the blast zones), and the view extends half the screen divided by the zoom from
		/// there; the zoom is never below <paramref name="forcedMinimumZoom"/> (Terraria's floor; CameraRig: "ForcedMinimumZoom
		/// still wins"). The 16:9 framing of the boss rush changes where Melee draws, not what the screen shows, so the whole
		/// screen counts. Letterbox or not, the result is the largest rectangle, never the typical one.
		/// big-battlefield: <paramref name="stage"/>'s camera bounds (the standing stage; null: Final Destination's).
		/// </summary>
		public static VisibleRect VisibleWorldRect(int screenWidth, int screenHeight, float forcedMinimumZoom, FinalDestinationShape stage = null)
		{
			float zoom = Math.Max(1f, float.IsFinite(forcedMinimumZoom) ? forcedMinimumZoom : 1f);
			float viewW = Math.Max(0, screenWidth) / zoom, viewH = Math.Max(0, screenHeight) / zoom;
			var cam = stage?.CameraUnits ?? (FinalDestinationShape.CamLeftUnits, FinalDestinationShape.CamRightUnits, FinalDestinationShape.CamTopUnits, FinalDestinationShape.CamBottomUnits);
			float camHalfWidth = Math.Max(Math.Abs(cam.Left), Math.Abs(cam.Right)) * Physics.MeleeUnits.ToPixels;
			float camBelow = Math.Max(0f, -cam.Bottom) * Physics.MeleeUnits.ToPixels;
			return new VisibleRect(screenWidth, screenHeight, zoom, viewW, viewH, camHalfWidth + viewW * 0.5f, camBelow + viewH * 0.5f);
		}

		/// <summary>The floor's footprint in tiles relative to the anchor: columns -HalfWidth..HalfWidth, rows 0 (the deck row)..RowsDown.</summary>
		public readonly struct Footprint
		{
			public readonly int HalfWidth, RowsDown;
			public Footprint(int halfWidth, int rowsDown) { HalfWidth = Math.Max(0, halfWidth); RowsDown = Math.Max(0, rowsDown); }
			public int Width => HalfWidth * 2 + 1;
			public int Rows => RowsDown + 1;
			public int Count => Width * Rows;
			public override string ToString() => $"{Width} columns x {Rows} rows (+-{HalfWidth} tiles, {RowsDown} rows down)";
		}

		/// <summary>The footprint that covers a visible rectangle plus the margin.</summary>
		public static Footprint FootprintFor(in VisibleRect v)
			=> new((int)Math.Ceiling(v.HalfWidthPx / TilePx) + MarginTiles, (int)Math.Ceiling(v.BottomPx / TilePx) + MarginTiles);

		/// <summary>True when the footprint reaches at least the visible rectangle on both axes (the check the host logs).</summary>
		public static bool Covers(in Footprint f, in VisibleRect v)
			=> f.HalfWidth * TilePx >= v.HalfWidthPx && f.RowsDown * TilePx >= v.BottomPx;

		/// <summary>The v2 footprint (the blast-zone box: 54 tiles each side, 30 rows down), kept for comparison in the report.</summary>
		public static Footprint BlastBoxFootprint()
		{
			var b = FinalDestinationShape.BlastBoxOffsets();
			return new Footprint(Math.Max(-b.Left, b.Right), b.Bottom);
		}

		// ---------------------------------------------------------------- the cells

		/// <summary>
		/// Everything a Terraria tile holds (Terraria.Tile / TileWallWireStateData / LiquidData, decompiled 2026-10-15): the
		/// Terraria side fills it (FloorCellReader), the tests their grid. A floor tile may only go where all of it is default.
		/// </summary>
		public struct CellState
		{
			public bool HasTile;
			public int TileType, WallType;
			public int TileFrameX, TileFrameY, WallFrameX, WallFrameY, TileFrameNumber, WallFrameNumber;
			public int LiquidAmount, LiquidType;
			public bool SkipLiquid, CheckingLiquid;
			public bool IsActuated, HasActuator;
			public int TileColor, WallColor;
			public bool IsHalfBlock;
			/// <summary>SlopeType as an int: 0 = none (solid).</summary>
			public int Slope;
			public bool RedWire, BlueWire, GreenWire, YellowWire;
			public bool IsTileInvisible, IsWallInvisible, IsTileFullbright, IsWallFullbright;

			public override string ToString()
				=> $"tile {(HasTile ? "yes" : "no")}/{TileType} frames {TileFrameX},{TileFrameY},{TileFrameNumber} wall {WallType} frames {WallFrameX},{WallFrameY},{WallFrameNumber} liquid {LiquidAmount}/{LiquidType} {SkipLiquid}/{CheckingLiquid} act {IsActuated}/{HasActuator} paint {TileColor}/{WallColor} half {IsHalfBlock} slope {Slope} wires {(RedWire ? "R" : "")}{(BlueWire ? "B" : "")}{(GreenWire ? "G" : "")}{(YellowWire ? "Y" : "")} coat {IsTileInvisible}/{IsWallInvisible}/{IsTileFullbright}/{IsWallFullbright}";
		}

		/// <summary>
		/// The only kind of cell a floor tile may go into: EVERY member of its state is the default (R3 of review R2, finding 5:
		/// the type and the frames too, even without a tile: a residual type or frame is a state the removal could not restore).
		/// </summary>
		public static bool IsDefaultCell(in CellState c)
			=> !c.HasTile && c.TileType == 0 && c.WallType == 0
			   && c.TileFrameX == 0 && c.TileFrameY == 0 && c.WallFrameX == 0 && c.WallFrameY == 0 && c.TileFrameNumber == 0 && c.WallFrameNumber == 0
			   && c.LiquidAmount == 0 && c.LiquidType == 0 && !c.SkipLiquid && !c.CheckingLiquid
			   && !c.IsActuated && !c.HasActuator && c.TileColor == 0 && c.WallColor == 0
			   && !c.IsHalfBlock && c.Slope == 0
			   && !c.RedWire && !c.BlueWire && !c.GreenWire && !c.YellowWire
			   && !c.IsTileInvisible && !c.IsWallInvisible && !c.IsTileFullbright && !c.IsWallFullbright;

		/// <summary>How many state members a cell has (the tests flip each one): the 27 Tile members of the installed XML that are not derived (BlockType, the four side slopes and HasUnactuatedTile derive from Slope / IsHalfBlock / HasTile / IsActuated).</summary>
		public const int CellStateMembers = 27;

		/// <summary>The record of a floor built at an anchor (the journal): the inclusive tile box it may own.</summary>
		public sealed class FloorRecord
		{
			public const int CurrentVersion = 1;
			public int Version = CurrentVersion;
			public int AnchorX, AnchorY, Left, Right, Top, Bottom;

			public bool IsValid => Version == CurrentVersion && Right >= Left && Bottom >= Top && Left >= 0 && Top >= 0;

			public static FloorRecord At(int ax, int ay, in Footprint f)
				=> new FloorRecord { AnchorX = ax, AnchorY = ay, Left = ax - f.HalfWidth, Right = ax + f.HalfWidth, Top = ay, Bottom = ay + f.RowsDown };

			/// <summary>Every tile of the box, row by row.</summary>
			public IEnumerable<(int X, int Y)> Tiles()
			{
				for (int y = Top; y <= Bottom; y++)
					for (int x = Left; x <= Right; x++)
						yield return (x, y);
			}

			public int Count => (Right - Left + 1) * (Bottom - Top + 1);

			public Dictionary<string, object> ToFields() => new()
			{
				["version"] = Version, ["anchorX"] = AnchorX, ["anchorY"] = AnchorY,
				["left"] = Left, ["right"] = Right, ["top"] = Top, ["bottom"] = Bottom,
			};

			public static FloorRecord FromFields(IReadOnlyDictionary<string, object> f)
			{
				if (f == null)
					return null;
				try
				{
					var r = new FloorRecord
					{
						Version = Convert.ToInt32(f["version"]), AnchorX = Convert.ToInt32(f["anchorX"]), AnchorY = Convert.ToInt32(f["anchorY"]),
						Left = Convert.ToInt32(f["left"]), Right = Convert.ToInt32(f["right"]), Top = Convert.ToInt32(f["top"]), Bottom = Convert.ToInt32(f["bottom"]),
					};
					return r.IsValid ? r : null;
				}
				catch (Exception)
				{
					return null;
				}
			}

			public override string ToString() => $"anchor ({AnchorX}, {AnchorY}), box {Left}..{Right} x {Top}..{Bottom} ({Count} cells)";
		}

		/// <summary>The cells as the floor's builder sees them (Terraria: Main.tile through FloorCellReader; tests: a grid).</summary>
		public interface IFloorWorld
		{
			bool InWorld(int x, int y);
			/// <summary>The whole state of the cell is the default (<see cref="IsDefaultCell"/>): the only kind of cell a floor tile may go into.</summary>
			bool IsEmpty(int x, int y);
			/// <summary>The cell holds the floor's own tile type.</summary>
			bool IsFloor(int x, int y);
			/// <summary>The cell holds the mod's own arena (Final Destination's tile or the floor's): never original terrain.</summary>
			bool IsArena(int x, int y);
			void PlaceFloor(int x, int y);
			/// <summary>Clears the tile only (a floor tile); walls, liquids, wires and actuators are not touched.</summary>
			void ClearFloor(int x, int y);
		}

		/// <summary>
		/// A cell may take a floor tile: it is default-empty and none of its eight neighbours is original terrain (each neighbour
		/// is default-empty, the arena's own, or outside the world). The floor then never touches an original tile, not even to
		/// re-frame it.
		/// </summary>
		public static bool CanHold(IFloorWorld w, int x, int y)
		{
			if (!w.InWorld(x, y) || !w.IsEmpty(x, y))
				return false;
			for (int dy = -1; dy <= 1; dy++)
				for (int dx = -1; dx <= 1; dx++)
				{
					if (dx == 0 && dy == 0)
						continue;
					int nx = x + dx, ny = y + dy;
					if (!w.InWorld(nx, ny))
						continue;
					if (!w.IsEmpty(nx, ny) && !w.IsArena(nx, ny))
						return false;
				}
			return true;
		}

		/// <summary>Places the floor into the cells of the record's box that may hold it; returns how many were placed (never over anything).</summary>
		public static int Place(IFloorWorld w, FloorRecord r, out int skipped)
		{
			int n = 0;
			skipped = 0;
			foreach (var (x, y) in r.Tiles())
			{
				if (!w.InWorld(x, y))
					continue;
				if (!CanHold(w, x, y))
				{
					skipped++;   // Final Destination's own tiles, anything of the world, or a cell next to the world's terrain: left alone
					continue;
				}
				w.PlaceFloor(x, y);
				n++;
			}
			return n;
		}

		/// <summary>Removes the floor's own tiles inside the record's box and nothing else; returns how many (<paramref name="removed"/>, hotfix-bossrush item 5: lists them, for the map).</summary>
		public static int Remove(IFloorWorld w, FloorRecord r, List<(int X, int Y)> removed = null)
		{
			int n = 0;
			foreach (var (x, y) in r.Tiles())
			{
				if (!w.InWorld(x, y) || !w.IsFloor(x, y))
					continue;
				w.ClearFloor(x, y);
				removed?.Add((x, y));
				n++;
			}
			return n;
		}

		/// <summary>
		/// The floor may be taken away now: no fighter stands on a cell that is floor-only (outside Final Destination's own deck).
		/// <paramref name="fighterTiles"/>: each fighter's feet tile; <paramref name="isFdTile"/>: the cell is Final Destination's.
		/// A fighter on the extension would fall into the blast zone below: the removal waits (the caller retries each tick).
		/// </summary>
		public static bool CanRemove(FloorRecord r, IEnumerable<(int X, int Y)> fighterTiles, Func<int, int, bool> isFdTile)
		{
			if (r == null)
				return true;
			foreach (var (fx, fy) in fighterTiles)
			{
				int tx = fx, ty = fy;
				if (tx < r.Left || tx > r.Right || ty < r.Top || ty > r.Bottom)
					continue;
				if (isFdTile != null && isFdTile(tx, ty))
					continue;
				return false;
			}
			return true;
		}
	}
}
