// SPDX-License-Identifier: GPL-3.0-or-later
// g38-debug-teaser-tools: blast-zone suppression starts off, a blast side is dropped only while it is on,
// percent and command still KO, npc blast zones follow that switch, only the blast points open to +-99999,
// 20 m is 12500/381 tiles, the ground search wants a solid with empty above, and a spawn on the right faces left.
// g54: F6's Enchanted Sword flies (NPCID.EnchantedSword in TeaserDebug, not this Terraria-free suite), centred on the player's height.
// run_private.py runs it as "tdt-new" (exit 0) and the tdt-* mutations as controls (each must fail).
using MeleeTerraria.Common.Debug;
using R = MeleeTerraria.Common.Debug.TeaserDebugRules;

static class TeaserDebugTests
{
	static int _failed;

	static void Test(string what, bool ok, string detail = "")
	{
		Console.WriteLine($"TEST {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " [" + detail + "]" : "")}");
		if (!ok) _failed++;
	}

	static int Main()
	{
		Test("blast zones work until the key",
			!R.BlastZonesOffDefault && !R.SuppressesBlastKo(R.BlastZonesOffDefault, "bottom")
			&& !R.SuppressesCameraLimitKo(R.BlastZonesOffDefault)
			&& !R.SuppressesNpcBlastKo(R.BlastZonesOffDefault));

		string[] blast = { "bottom", "top", "left", "right", "blast zone" };
		bool suppressed = true;
		foreach (string side in blast)
			suppressed &= R.SuppressesBlastKo(true, side);
		Test("an open blast zone does not KO", suppressed);
		Test("suppression off still KOs", !R.SuppressesBlastKo(false, "bottom") && !R.SuppressesBlastKo(false, "blast zone"));
		Test("percent and command still KO",
			!R.SuppressesBlastKo(true, "percent") && !R.SuppressesBlastKo(true, "command"));
		Test("a null or other side is not a blast KO",
			!R.SuppressesBlastKo(true, null) && !R.SuppressesBlastKo(true, "camera"));
		Test("the camera-limit KO follows the same switch",
			R.SuppressesCameraLimitKo(true) && !R.SuppressesCameraLimitKo(false));
		Test("npc blast zones follow the same switch",
			R.SuppressesNpcBlastKo(true) && !R.SuppressesNpcBlastKo(false));

		float x = 1f, y = 2f;
		R.ApplyBlast(false, R.PointBlastTopLeft, ref x, ref y);
		Test("off leaves the blast point", x == 1f && y == 2f);
		R.ApplyBlast(true, 0x97, ref x, ref y);
		Test("on opens the top-left blast point", x == -99999f && y == 99999f);
		x = 3f; y = 4f;
		R.ApplyBlast(true, 0x98, ref x, ref y);
		Test("on opens the bottom-right blast point", x == 99999f && y == -99999f);
		x = 5f; y = 6f;
		R.ApplyBlast(true, 0x95, ref x, ref y);
		Test("on leaves the camera point", x == 5f && y == 6f);
		x = 7f; y = 8f;
		R.ApplyBlast(true, 0, ref x, ref y);
		Test("on leaves a spawn point", x == 7f && y == 8f);

		Test("a carried re-creation needs the anchor, a read life and the engine",
			R.ShouldRecreateForBlast(true, true, true)
			&& !R.ShouldRecreateForBlast(false, true, true)
			&& !R.ShouldRecreateForBlast(true, false, true)
			&& !R.ShouldRecreateForBlast(true, true, false));

		Test("the spawn distance is 20 m", R.SpawnMeters == 20.0);
		double tiles = 12500.0 / 381.0;
		double pixels = 200000.0 / 381.0;
		Test("20 m is 12500/381 tiles", Math.Abs(R.TilesForMeters(20) - tiles) < 1e-6, R.TilesForMeters(20).ToString("R"));
		Test("20 m is 200000/381 pixels", Math.Abs(R.PixelsForMeters(20) - pixels) < 1e-4, R.PixelsForMeters(20).ToString("R"));
		Test("20 m from x 0 rounds to 525 pixels", (int)Math.Round(pixels) == 525 && R.SpawnPixelX(0f, 20) == 525);

		Test("the feet tile is the surface when the tile above is empty",
			R.StandTileY(y => y == 5, 5, R.GroundDownTiles, R.GroundUpTiles) == 5);
		Test("search down through GroundDownTiles",
			R.StandTileY(y => y == 10, 0, R.GroundDownTiles, R.GroundUpTiles) == 10);
		Test("search up through GroundUpTiles",
			R.StandTileY(y => y == -15, 0, R.GroundDownTiles, R.GroundUpTiles) == -15);
		Test("an embedded solid is skipped for the surface under it",
			R.StandTileY(y => y == 5 || y == 4 || y == 8, 5, 10, 10) == 8);
		Test("down wins when the feet are already a surface",
			R.StandTileY(y => y == 5 || y == 2, 5, 10, 10) == 5);
		Test("no ground in range", R.StandTileY(y => false, 3, 4, 4) == int.MinValue && R.NoGround == int.MinValue);
		Test("a missing predicate is no ground", R.StandTileY(null, 0, 4, 4) == int.MinValue);
		Test("feet sit on the top of the solid tile", R.FeetOnSurfaceY(10, 40) == 10 * 16 - 40);
		Test("a flying sword is centred on the player's height",
			R.FlyerTopY(200f, 40) == 180f && R.FlyerTopY(200f, 41) == 179.5f);
		Test("a flying sword is not stood on that tile", R.FlyerTopY(200f, 40) != R.FeetOnSurfaceY(10, 40));

		Test("spawned on the right faces left", R.FacePlayer(true) == -1);
		Test("spawned on the left would face right", R.FacePlayer(false) == 1);

		return _failed == 0 ? 0 : 1;
	}
}
