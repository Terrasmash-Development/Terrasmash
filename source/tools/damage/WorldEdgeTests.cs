// SPDX-License-Identifier: GPL-3.0-or-later
// S18-H1 (2026-12-25): the edge of the world. The mod's real TileCollisionWorld.Classify (extracted into ClassifyHost.cs), the real
// WorldBorder and Terraria's REAL Player.BordersMovement (the installed tModLoader.dll, loaded by reflection) under EngineDriver's three
// rules (PreUpdate: more than ResyncMarginPx from the fighter's feet = the fighter is created again; PostUpdateRunSpeeds: the player
// goes onto the feet; PostUpdate: a smaller nudge is undone). The engine is a stand-in: a body with an ECB (half width, height) that
// moves at a constant speed and stops at the first solid cell. Arguments: <CpuDummies.cs> <EngineDriver.cs> [tModLoader folder].
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace Terraria
{
	public enum SlopeType : byte { Solid, SlopeDownLeft, SlopeDownRight, SlopeUpLeft, SlopeUpRight }
	public struct Tile
	{
		public bool HasUnactuatedTile, IsHalfBlock;
		public ushort TileType;
		public short TileFrameY;
		public SlopeType Slope;
	}
	public sealed class Tiles
	{
		/// <summary>The solid blocks of the test world; everything else is air.</summary>
		public readonly HashSet<(int, int)> Blocks = new();
		public Tile this[int x, int y]
		{
			get
			{
				if (x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY)
					throw new IndexOutOfRangeException($"Main.tile[{x}, {y}]");
				return Blocks.Contains((x, y)) ? new Tile { HasUnactuatedTile = true, TileType = 1 } : default;
			}
		}
	}
	public static class Main
	{
		public static int maxTilesX = 4200, maxTilesY = 1200;
		public static readonly Tiles tile = new();
		public static readonly bool[] tileSolid = { false, true }, tileSolidTop = { false, false };
	}
	public static class WorldGen
	{
		public static bool InWorld(int x, int y) => x >= 0 && x < Main.maxTilesX && y >= 0 && y < Main.maxTilesY;
	}
}
namespace Terraria.ID
{
	public static class TileID { public static class Sets { public static readonly bool[] Platforms = new bool[2]; } }
}

internal static class WorldEdgeTests
{
	private const float Margin = 16f;   // EngineDriver.ResyncMarginPx (checked against its source below)
	private static int _checks, _failed;

	private static void Check(bool ok, string what)
	{
		_checks++;
		if (ok) return;
		_failed++;
		Console.WriteLine("FAIL " + what);
	}

	private static object _player;
	private static FieldInfo _position;
	private static MethodInfo _borders;

	private static void LoadTerraria(string tml)
	{
		string libs = Path.Combine(tml, "Libraries");
		AssemblyLoadContext.Default.Resolving += (ctx, n) =>
		{
			string f = Directory.GetFiles(libs, n.Name + ".dll", SearchOption.AllDirectories).FirstOrDefault();
			return f == null ? null : ctx.LoadFromAssemblyPath(f);
		};
		Assembly game = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(tml, "tModLoader.dll"));
		const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
		// Main's static constructor combines Program.SavePath: a folder of this harness, nothing in My Games.
		Type program = game.GetType("Terraria.Program", true);
		string save = Path.Combine(AppContext.BaseDirectory, "save");
		if (program.GetField("SavePath", Any) is { } f) f.SetValue(null, save);
		else program.GetProperty("SavePath", Any).GetSetMethod(true).Invoke(null, new object[] { save });
		Type main = game.GetType("Terraria.Main", true), player = game.GetType("Terraria.Player", true);
		main.GetField("leftWorld", Any).SetValue(null, 0f);
		main.GetField("topWorld", Any).SetValue(null, 0f);
		main.GetField("myPlayer", Any).SetValue(null, 255);   // not the local player: the top and bottom lines report no achievement
		main.GetField("rightWorld", Any).SetValue(null, Terraria.Main.maxTilesX * 16f);
		main.GetField("bottomWorld", Any).SetValue(null, Terraria.Main.maxTilesY * 16f);
		_player = RuntimeHelpers.GetUninitializedObject(player);
		player.GetField("width", Any).SetValue(_player, 20);
		player.GetField("height", Any).SetValue(_player, 42);
		_position = player.GetField("position", Any);
		_borders = player.GetMethod("BordersMovement", Any);
	}

	private static (float X, float Y) Position
	{
		get
		{
			object v = _position.GetValue(_player);
			return ((float)v.GetType().GetField("X").GetValue(v), (float)v.GetType().GetField("Y").GetValue(v));
		}
		set
		{
			object v = Activator.CreateInstance(_position.FieldType, value.X, value.Y);
			_position.SetValue(_player, v);
		}
	}

	private static bool Solid(float px, float py)
		=> TileCollisionWorld.Classify((int)MathF.Floor(px / 16f), (int)MathF.Floor(py / 16f)) != TileCell.Empty;

	/// <summary>True when a body with its feet at (x, y) overlaps a solid cell (the floor line itself is not inside).</summary>
	private static bool Blocked(float x, float y, float halfW, float height)
	{
		float l = x - halfW + 0.001f, r = x + halfW - 0.001f, t = y - height + 0.001f, b = y - 0.001f;
		return Solid(l, t) || Solid(r, t) || Solid(l, b) || Solid(r, b) || Solid(x, t) || Solid(x, b);
	}

	/// <summary>Holds one direction for <paramref name="ticks"/> ticks; returns the re-creations and where the feet end.</summary>
	private static (int Resyncs, float X, float Y) Run(float x, float y, float dx, float dy, float halfW, float height, int ticks = 400)
	{
		float ex = x, ey = y, tx = x, ty = y;
		Position = (x - 10f, y - 42f);
		int resyncs = 0;
		for (int tick = 0; tick < ticks; tick++)
		{
			var p = Position;
			float feetX = p.X + 10f, feetY = p.Y + 42f;
			if (MathF.Sqrt((feetX - tx) * (feetX - tx) + (feetY - ty) * (feetY - ty)) > Margin)   // PreUpdate: a new fighter at the player's feet
			{
				resyncs++;
				ex = feetX;
				ey = feetY;
			}
			float length = MathF.Max(MathF.Abs(dx), MathF.Abs(dy));
			int steps = (int)MathF.Ceiling(length / 0.25f);
			for (int i = 0; i < steps; i++)
			{
				float nx = ex + dx / steps, ny = ey + dy / steps;
				if (Blocked(nx, ny, halfW, height))
					break;
				ex = nx;
				ey = ny;
			}
			tx = ex;
			ty = ey;
			var want = (tx - 10f, ty - 42f);
			Position = want;                 // PostUpdateRunSpeeds
			_borders.Invoke(_player, null);  // vanilla, later in the same Player.Update
			var at = Position;
			if (MathF.Sqrt((at.X - want.Item1) * (at.X - want.Item1) + (at.Y - want.Item2) * (at.Y - want.Item2)) <= Margin)
				Position = want;             // PostUpdate
		}
		return (resyncs, ex, ey);
	}

	private static int Main(string[] args)
	{
		string dummies = File.ReadAllText(args[0]), driver = File.ReadAllText(args[1]);
		string tml = args.Length > 2 ? args[2] : @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
		Check(driver.Contains("public const float ResyncMarginPx = 16f;"), "the margin of this test is EngineDriver's");
		LoadTerraria(tml);
		float right = Terraria.Main.maxTilesX * 16f, bottom = Terraria.Main.maxTilesY * 16f;

		// Every body Melee has, from the smallest ECB it allows (left.x <= -1 u, right.x >= 1 u, top >= 1 u) to a tall, wide one.
		float[] halves = { 1f, 2f, 2.86f, 5f, 9f };
		float[] heights = { 1f, 4f, 8f, 12f, 17f };
		float[] speeds = { 1.6f, 2.2f, 5f, 10f };   // u per tick: walk, run, launched, launched hard
		var sides = new (string Name, float X, float Y, float Dx, float Dy)[]
		{
			("west", 1000f, 4000f, -1f, 0f), ("east", right - 1000f, 4000f, 1f, 0f),
			("top", 8000f, 1000f, 0f, -1f), ("bottom", 8000f, bottom - 1000f, 0f, 1f),
		};
		foreach (var side in sides)
		{
			int total = 0, cases = 0;
			string worst = null;
			foreach (float half in halves)
				foreach (float tall in heights)
					foreach (float speed in speeds)
					{
						float v = speed * MeleeUnits.ToPixels;
						var r = Run(side.X, side.Y, side.Dx * v, side.Dy * v, half * MeleeUnits.ToPixels, tall * MeleeUnits.ToPixels);
						cases++;
						total += r.Resyncs;
						if (r.Resyncs > 0)
							worst ??= $"ECB half {half} u, height {tall} u, {speed} u/tick: {r.Resyncs} re-creations";
					}
			Check(total == 0, $"{side.Name}: {total} fighter re-creations holding toward the edge in {cases} cases (first: {worst})");
		}

		// Far from the edge nothing changes: the body moves freely and stops at real blocks only.
		Terraria.Main.tile.Blocks.Add((100, 249));
		var far = Run(1000f, 4000f, 8f, 0f, 14f, 42f, 100);
		Check(far.Resyncs == 0 && MathF.Abs(far.X - (1600f - 14f)) <= 0.5f && far.Y == 4000f, $"far from the edge a block stops the walk and nothing else does (x {far.X})");
		Terraria.Main.tile.Blocks.Clear();
		var rng = new Random(1);
		for (int i = 0; i < 20000; i++)
		{
			int x = rng.Next(WorldBorder.WestTiles, Terraria.Main.maxTilesX - WorldBorder.EastTiles);
			int y = rng.Next(WorldBorder.TopTiles, Terraria.Main.maxTilesY - WorldBorder.BottomTiles);
			bool block = rng.Next(2) == 0;
			if (block) Terraria.Main.tile.Blocks.Add((x, y));
			if (TileCollisionWorld.Classify(x, y) != (block ? TileCell.Solid : TileCell.Empty))
			{
				Check(false, $"cell ({x}, {y}) inside the band reads as its tile");
				break;
			}
			Terraria.Main.tile.Blocks.Remove((x, y));
		}
		Check(TileCollisionWorld.Classify(-1, 500) == TileCell.Solid && TileCollisionWorld.Classify(9999, 500) == TileCell.Solid
		      && TileCollisionWorld.Classify(500, -3) == TileCell.Solid && TileCollisionWorld.Classify(500, 5000) == TileCell.Solid, "outside the world stays solid");

		// The engine's own mesh has a wall on Terraria's line, not only the stand-in body above.
		var grid = new TileCell[60, 34];
		for (int i = 0; i < 60; i++)
			for (int j = 0; j < 34; j++)
				grid[i, j] = TileCollisionWorld.Classify(20 + i, 240 + j);
		CollisionMesh mesh = TileCollision.Build(grid, 20, 240, 656, 4000, out string why);
		bool wall = false;
		for (int line = 0; mesh != null && line < mesh.LineCount; line++)
			wall |= MathF.Abs(mesh.X(mesh.V0(line))) < 0.01f && MathF.Abs(mesh.X(mesh.V1(line))) < 0.01f;   // origin x = 656 px = 0 u
		Check(wall && mesh.LineCount == 1, $"the engine's mesh of that window is one wall on x = 656 px (lines {mesh?.LineCount}, {why})");

		// P2-P4 are created a few units beside P1: at the limit of the world that is inside the wall.
		foreach (var (feet, name) in new[] { (666f, "west"), (right - 682f, "east") })
		{
			int origin = (int)feet;
			for (int slot = 1; slot < 4; slot++)
			{
				var sp = CpuDummyRules.WorldSpawn(slot, 0f, 1f);
				float ux = WorldBorder.InsideSides(sp.X, origin, Terraria.Main.maxTilesX);
				float px = origin + ux * MeleeUnits.ToPixels;
				Check(TileCollisionWorld.Classify((int)MathF.Floor(px / 16f), 250) == TileCell.Empty, $"{name}: slot {slot} is created outside the wall (x {px})");
			}
		}
		for (int slot = 1; slot < 4; slot++)
		{
			var sp = CpuDummyRules.WorldSpawn(slot, 0f, 1f);
			Check(WorldBorder.InsideSides(sp.X, 8000, Terraria.Main.maxTilesX) == sp.X, $"slot {slot} far from the edge keeps its exact place");
		}
		// A creation at the very top of the world (the player's feet can be at 698 px, inside the ceiling) goes under the ceiling.
		float created = WorldBorder.BelowCeiling(698f);
		Check(TileCollisionWorld.Classify(500, (int)MathF.Floor((created - 60f) / 16f)) == TileCell.Empty, $"a fighter created at the top of the world is under the ceiling, head and feet (feet {created})");
		Check(WorldBorder.BelowCeiling(4000f) == 4000f, "a creation anywhere else keeps its height");
		Check(driver.Contains("feet.Y = WorldBorder.BelowCeiling(feet.Y);")
		      && driver.IndexOf("feet.Y = WorldBorder.BelowCeiling(", StringComparison.Ordinal) < driver.IndexOf("BuildWindow(feet, ox, oy", StringComparison.Ordinal),
		      "EngineDriver.SpawnAt creates the fighter under the ceiling");
		Check(dummies.Contains("x = WorldBorder.InsideSides(x, originPxX, Main.maxTilesX);")
		      && dummies.IndexOf("x = WorldBorder.InsideSides(", StringComparison.Ordinal) < dummies.IndexOf("list.Add(new SlotSpec", StringComparison.Ordinal),
		      "CpuDummies.ForCreation keeps every extra fighter inside the walls");

		Console.WriteLine(_failed == 0 ? $"TEST PASS world edge ({_checks} checks)" : $"TEST FAIL world edge ({_failed} of {_checks})");
		return _failed == 0 ? 0 : 1;
	}
}
