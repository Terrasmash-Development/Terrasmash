// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Terrasmash;

// fix-fastanchor-spawn: the spawn site follows the creation reason. Placing or removing the arena anchor
// stays on the player's feet (float pixels, the player's facing, no lift). A match start, a KO respawn and
// a Boss Rush run use the arena point. Round 2: cheats turn off when the mode becomes an original one,
// the fast anchor gathers P2-P4, and No enemy loot removes an NPC's loot. Round 3: a double of the creation
// checks Popo's 5 u offset, gather checks the whole body (low ceiling, lava, slopes), and a slot with no
// spot stays at its current position. No-loot is single player only. run_private.py runs this as
// "fastanchor-new". The fa-*, ch-*, ag-*, nl-* and popo-* controls put one rule back and must fail.
// Exit 0 = every TEST passed.

static class FastAnchorSpawnTests
{
	static int _n, _fail;

	static void Test(string name, bool ok)
	{
		_n++;
		Console.WriteLine((ok ? "TEST PASS " : "TEST FAIL ") + name);
		if (!ok)
			_fail++;
	}

	static bool Near(float a, float b) => MathF.Abs(a - b) <= 1e-4f;

	static void Main()
	{
		Test("placing the anchor stays on the feet",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.AnchorPlaced) == SpawnPlacement.Site.ExactFeet);
		Test("removing the anchor stays on the feet",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.AnchorRemoved) == SpawnPlacement.Site.ExactFeet);
		Test("a match start uses the arena spawn",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.MatchStart) == SpawnPlacement.Site.ArenaSpawn);
		Test("a KO respawn uses the arena spawn",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.KoRespawn) == SpawnPlacement.Site.ArenaSpawn);
		Test("a Boss Rush run uses the arena spawn",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.BossRush) == SpawnPlacement.Site.ArenaSpawn);
		Test("entry, a fighter change and a resync keep the lifted feet and do not ask for the arena",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.Entry) == SpawnPlacement.Site.FeetWithLift
			&& SpawnPlacement.SiteFor(SpawnPlacement.Reason.FighterChange) == SpawnPlacement.Site.FeetWithLift
			&& SpawnPlacement.SiteFor(SpawnPlacement.Reason.Resync) == SpawnPlacement.Site.FeetWithLift);

		// The feet from the reported placement, with a fraction, and the same origin SpawnAt builds:
		// X rounded to a pixel, Y snapped to a 16 px tile (TileCollision.TilePx).
		const float fx = 79124.2f, fy = 13520.4f;
		int ox = (int)MathF.Round(fx);
		int oy = (int)MathF.Round(fy / 16f) * 16;
		var exact = SpawnPlacement.Units(SpawnPlacement.Site.ExactFeet, fx, fy, ox, oy);
		var lifted = SpawnPlacement.Units(SpawnPlacement.Site.FeetWithLift, fx, fy, ox, oy);
		float wantX = (fx - ox) / MeleeUnits.ToPixels;
		float wantY = (oy - fy) / MeleeUnits.ToPixels;
		Test("in-place feet keep the fractional pixels and add no lift",
			Near(exact.X, wantX) && Near(exact.Y, wantY) && MathF.Abs(exact.Y - lifted.Y) > 0.5f
			&& MathF.Abs(exact.X - lifted.X) > 0.01f);
		Test("the rounded creation is still one unit above the rounded feet",
			SpawnPlacement.LiftUnits == 1f
			&& Near(lifted.X, ((int)MathF.Round(fx) - ox) / MeleeUnits.ToPixels)
			&& Near(lifted.Y, (oy - (int)MathF.Round(fy)) / MeleeUnits.ToPixels + SpawnPlacement.LiftUnits));
		Test("in-place feet are not Final Destination's P1 (60 u left of the anchor)",
			Near(exact.X, wantX)
			&& MathF.Abs(exact.X - (wantX + SpawnPlacement.ArenaSpawn0XUnits)) > 1f
			&& SpawnPlacement.ArenaSpawn0XUnits == -60f);

		var placed = SpawnPlacement.Choose(SpawnPlacement.Reason.AnchorPlaced, fx, fy, ox, oy, playerDirection: -1);
		Test("placing keeps those feet, the player's left facing, and is not lifted off the floor",
			placed.Site == SpawnPlacement.Site.ExactFeet && Near(placed.X, exact.X) && Near(placed.Y, exact.Y)
			&& placed.Facing == -1f && placed.KeepPoint);
		var removed = SpawnPlacement.Choose(SpawnPlacement.Reason.AnchorRemoved, fx, fy, ox, oy, playerDirection: 1);
		Test("removing keeps those feet and the player's right facing",
			removed.Site == SpawnPlacement.Site.ExactFeet && Near(removed.X, exact.X) && Near(removed.Y, exact.Y)
			&& removed.Facing == 1f && removed.KeepPoint
			&& SpawnPlacement.FacingOf(0) == 1f && SpawnPlacement.FacingOf(-1) == -1f);

		var match = SpawnPlacement.Choose(SpawnPlacement.Reason.MatchStart, fx, fy, ox, oy, 1);
		Test("a match start asks for the arena point; its fallback is the lifted feet, facing unchanged",
			match.Site == SpawnPlacement.Site.ArenaSpawn && !match.KeepPoint && match.Facing == 1f
			&& Near(match.X, lifted.X) && Near(match.Y, lifted.Y));
		var ko = SpawnPlacement.Choose(SpawnPlacement.Reason.KoRespawn, fx, fy, ox, oy, -1);
		Test("a KO respawn asks for the arena point and keeps the facing",
			ko.Site == SpawnPlacement.Site.ArenaSpawn && !ko.KeepPoint && ko.Facing == -1f
			&& Near(ko.X, lifted.X) && Near(ko.Y, lifted.Y));
		var boss = SpawnPlacement.Choose(SpawnPlacement.Reason.BossRush, fx, fy, ox, oy, 1);
		Test("a Boss Rush run asks for the arena point",
			boss.Site == SpawnPlacement.Site.ArenaSpawn && !boss.KeepPoint && Near(boss.X, lifted.X) && Near(boss.Y, lifted.Y));

		var whole = SpawnPlacement.Units(SpawnPlacement.Site.ExactFeet, 100f, 192f, 100, 192);
		var wholeLift = SpawnPlacement.Units(SpawnPlacement.Site.FeetWithLift, 100f, 192f, 100, 192);
		Test("whole-pixel feet are still not the lifted spawn: skipping the arena point alone is not exact",
			Near(whole.X, 0f) && Near(whole.Y, 0f) && Near(wholeLift.X, 0f)
			&& Near(wholeLift.Y, SpawnPlacement.LiftUnits) && MathF.Abs(whole.Y - wholeLift.Y) > 0.5f);

		Test("only the in-place creation skips the solid lift",
			SpawnPlacement.SkipSolidLift(SpawnPlacement.Site.ExactFeet)
			&& !SpawnPlacement.SkipSolidLift(SpawnPlacement.Site.FeetWithLift)
			&& !SpawnPlacement.SkipSolidLift(SpawnPlacement.Site.ArenaSpawn));

		// The old rule sent every damage-mode creation to the arena, including the anchor toggle.
		Test("anchor place is not the arena site",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.AnchorPlaced) != SpawnPlacement.Site.ArenaSpawn);
		Test("anchor remove is not the arena site",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.AnchorRemoved) != SpawnPlacement.Site.ArenaSpawn);
		Test("a match start is not the in-place feet",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.MatchStart) != SpawnPlacement.Site.ExactFeet);
		Test("a KO respawn is not the in-place feet",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.KoRespawn) != SpawnPlacement.Site.ExactFeet);
		Test("a Boss Rush run is not the in-place feet",
			SpawnPlacement.SiteFor(SpawnPlacement.Reason.BossRush) != SpawnPlacement.Site.ExactFeet);

		Popo();
		Cheats();
		Gather();
		NoLoot();

		Console.WriteLine("FAST ANCHOR SPAWN TESTS " + (_n - _fail) + "/" + _n);
		Environment.Exit(_fail == 0 ? 0 : 1);
	}

	static CheatFlags Only(int which) => new CheatFlags(which == 0, which == 1, which == 2, which == 3);

	static void Cheats()
	{
		Test("Terrasmash is not an original mode", !CheatModePolicy.IsOriginal(TerrasmashMode.Terrasmash));
		Test("STOCK, TIME, STAMINA and BOSS RUSH are original modes",
			CheatModePolicy.IsOriginal(TerrasmashMode.Stock) && CheatModePolicy.IsOriginal(TerrasmashMode.Time)
			&& CheatModePolicy.IsOriginal(TerrasmashMode.Stamina) && CheatModePolicy.IsOriginal(TerrasmashMode.BossRush));
		Test("a switch into STOCK clears and a switch back, or staying, does not",
			CheatModePolicy.ShouldClear(TerrasmashMode.Terrasmash, TerrasmashMode.Stock)
			&& !CheatModePolicy.ShouldClear(TerrasmashMode.Stock, TerrasmashMode.Terrasmash)
			&& !CheatModePolicy.ShouldClear(TerrasmashMode.Terrasmash, TerrasmashMode.Terrasmash)
			&& !CheatModePolicy.RestoreOnReturn(TerrasmashMode.Stock, TerrasmashMode.Terrasmash));

		string[] names = { "Infinite Air Jumps", "Immune To Everything", "Respect boss enrage", "No enemy loot" };
		TerrasmashMode[] originals = { TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush };
		for (int i = 0; i < 4; i++)
		{
			CheatFlags on = Only(i);
			foreach (TerrasmashMode to in originals)
			{
				CheatFlags after = CheatModePolicy.After(TerrasmashMode.Terrasmash, to, on);
				Test(names[i] + " turns off when the mode becomes " + to,
					!after.Any && !after.InfiniteAirJumps && !after.ImmuneToEverything && !after.RespectBossEnrage && !after.NoEnemyLoot);
			}
			CheatFlags back = CheatModePolicy.After(originals[i], TerrasmashMode.Terrasmash, default);
			Test(names[i] + " stays off when the mode returns to Terrasmash", !back.Any && back.Same(default));
		}

		var mixed = new CheatFlags(true, false, true, false);
		CheatFlags stay = CheatModePolicy.After(TerrasmashMode.Terrasmash, TerrasmashMode.Terrasmash, mixed);
		Test("staying in Terrasmash keeps the saved cheats", stay.Same(mixed) && stay.InfiniteAirJumps && stay.RespectBossEnrage && !stay.NoEnemyLoot);
		CheatFlags again = CheatModePolicy.After(TerrasmashMode.Stock, TerrasmashMode.Stock, Only(0));
		Test("the same original mode again does not clear a cheat", again.InfiniteAirJumps && again.Same(Only(0)));
	}

	static bool At(AnchorGather.Spot spot, int x, int y) => spot.Found && spot.X == x && spot.Y == y;

	static bool BodyOk(AnchorGather.Cell c) => c == AnchorGather.Cell.Air || c == AnchorGather.Cell.Platform;

	static bool FloorOk(AnchorGather.Cell c) => c == AnchorGather.Cell.Solid || c == AnchorGather.Cell.Platform
		|| c == AnchorGather.Cell.Half || c == AnchorGather.Cell.SlopeDownLeft || c == AnchorGather.Cell.SlopeDownRight;

	/// <summary>
	/// The whole 3 x 5 body, written out so a shrunk check cannot satisfy it. The box and the floor under it are inside
	/// the blast, the body is air (or a platform), the floor is real, and the feet stay 2 tiles off P1 and each other.
	/// </summary>
	static bool SafeSpots(AnchorGather.Spot[] spots, Func<int, int, AnchorGather.Cell> cell, AnchorGather.Box blast, int p1x, int p1y)
	{
		if (spots == null)
			return false;
		const int half = 1, height = 5;
		for (int i = 0; i < spots.Length; i++)
		{
			AnchorGather.Spot s = spots[i];
			if (!s.Found)
				return false;
			for (int dx = -half; dx <= half; dx++)
			{
				for (int dy = -(height - 1); dy <= 1; dy++)
					if (!blast.Contains(s.X + dx, s.Y + dy))
						return false;
				for (int dy = -(height - 1); dy <= 0; dy++)
					if (!BodyOk(cell(s.X + dx, s.Y + dy)))
						return false;
				if (!FloorOk(cell(s.X + dx, s.Y + 1)))
					return false;
			}
			if (s.X == p1x && s.Y == p1y)
				return false;
			if (Math.Max(Math.Abs(s.X - p1x), Math.Abs(s.Y - p1y)) < 2)
				return false;
			for (int k = 0; k < i; k++)
				if (Math.Max(Math.Abs(s.X - spots[k].X), Math.Abs(s.Y - spots[k].Y)) < 2)
					return false;
		}
		return true;
	}

	static void Gather()
	{
		Test("placing the fast anchor gathers the others", AnchorGather.Gathers(SpawnPlacement.Reason.AnchorPlaced));
		Test("removing the anchor does not gather", !AnchorGather.Gathers(SpawnPlacement.Reason.AnchorRemoved));
		Test("a match start does not gather", !AnchorGather.Gathers(SpawnPlacement.Reason.MatchStart));

		var wide = new AnchorGather.Box(0, 0, 40, 20);
		Func<int, int, AnchorGather.Cell> flat = (x, y) => y == 9 ? AnchorGather.Cell.Solid : AnchorGather.Cell.Air;
		AnchorGather.Spot[] one = AnchorGather.Place(20, 8, 1, flat, wide);
		AnchorGather.Spot[] two = AnchorGather.Place(20, 8, 2, flat, wide);
		AnchorGather.Spot[] three = AnchorGather.Place(20, 8, 3, flat, wide);
		Test("one other stands two tiles to P1's right", one.Length == 1 && At(one[0], 22, 8));
		Test("two others stand right then left", two.Length == 2 && At(two[0], 22, 8) && At(two[1], 18, 8));
		Test("three others stand right, left, then further right",
			three.Length == 3 && At(three[0], 22, 8) && At(three[1], 18, 8) && At(three[2], 24, 8));
		Test("the flat spots are inside the blast, off P1, and on solid ground",
			SafeSpots(one, flat, wide, 20, 8) && SafeSpots(two, flat, wide, 20, 8) && SafeSpots(three, flat, wide, 20, 8));

		Func<int, int, AnchorGather.Cell> deck = (x, y) => y == 9 ? AnchorGather.Cell.Platform : AnchorGather.Cell.Air;
		AnchorGather.Spot[] onDeck = AnchorGather.Place(20, 8, 1, deck, wide);
		Test("a platform is ground", onDeck.Length == 1 && At(onDeck[0], 22, 8) && SafeSpots(onDeck, deck, wide, 20, 8));

		var box = new AnchorGather.Box(4, 0, 24, 10);
		Func<int, int, AnchorGather.Cell> hazard = (x, y) =>
		{
			if (y == 5 && x == 14)
				return AnchorGather.Cell.Solid;
			if (y == 6 && x == 12)
				return AnchorGather.Cell.Lava;
			if (y == 6 && x == 8)
				return AnchorGather.Cell.Hole;
			if (y == 6)
				return AnchorGather.Cell.Solid;
			return AnchorGather.Cell.Air;
		};
		AnchorGather.Spot[] got = AnchorGather.Place(10, 5, 3, hazard, box);
		Test("lava, a hole and a solid cell are stepped around the whole body",
			got.Length == 3 && At(got[0], 6, 5) && At(got[1], 16, 5) && At(got[2], 18, 5));
		Test("those spots are inside the blast and the body never touches a solid, lava or hole", SafeSpots(got, hazard, box, 10, 5));

		Func<int, int, AnchorGather.Cell> beside = (x, y) =>
		{
			if (y == 9)
				return AnchorGather.Cell.Solid;
			if ((x == 21 || x == 22) && y >= 4 && y <= 8)
				return AnchorGather.Cell.Lava;
			return AnchorGather.Cell.Air;
		};
		AnchorGather.Spot[] lavaBy = AnchorGather.Place(20, 8, 1, beside, wide);
		Test("lava next to P1 is not where the other stands", lavaBy.Length == 1 && At(lavaBy[0], 18, 8) && SafeSpots(lavaBy, beside, wide, 20, 8));

		Func<int, int, AnchorGather.Cell> wet = (x, y) =>
		{
			if (y == 9)
				return AnchorGather.Cell.Solid;
			if (x == 22 && y == 8)
				return AnchorGather.Cell.Liquid;
			return AnchorGather.Cell.Air;
		};
		AnchorGather.Spot[] wetSpot = AnchorGather.Place(20, 8, 1, wet, wide);
		Test("liquid in the body is not a spot", wetSpot.Length == 1 && At(wetSpot[0], 18, 8));

		Func<int, int, AnchorGather.Cell> low = (x, y) =>
		{
			if (y == 9)
				return AnchorGather.Cell.Solid;
			if (y == 6 && x >= 21 && x <= 23)
				return AnchorGather.Cell.Solid;
			return AnchorGather.Cell.Air;
		};
		AnchorGather.Spot[] under = AnchorGather.Place(20, 8, 1, low, wide);
		Test("a low ceiling the body does not fit is refused", under.Length == 1 && At(under[0], 18, 8) && SafeSpots(under, low, wide, 20, 8));

		Test("a half block is a real floor", At(AnchorGather.Place(20, 8, 1, (x, y) => y == 9 ? AnchorGather.Cell.Half : AnchorGather.Cell.Air, wide)[0], 22, 8));
		Test("a down slope is a real floor", At(AnchorGather.Place(20, 8, 1, (x, y) => y == 9 ? AnchorGather.Cell.SlopeDownRight : AnchorGather.Cell.Air, wide)[0], 22, 8));
		AnchorGather.Spot[] ceiling = AnchorGather.Place(20, 8, 1, (x, y) => y == 9 ? AnchorGather.Cell.SlopeUpLeft : AnchorGather.Cell.Air, wide);
		Test("a ceiling slope is not a floor", ceiling.Length == 1 && !ceiling[0].Found);

		var edge = new AnchorGather.Box(22, 0, 40, 20);
		AnchorGather.Spot[] shoulder = AnchorGather.Place(20, 8, 1, flat, edge);
		Test("a body that sticks out of the blast is not a spot", shoulder.Length == 1 && At(shoulder[0], 23, 8));

		AnchorGather.Spot[] blocked = AnchorGather.Place(5, 5, 2, (x, y) => AnchorGather.Cell.Solid, new AnchorGather.Box(0, 0, 30, 30));
		Test("no safe cell inside the search is not a found spot", blocked.Length == 2 && !blocked[0].Found && !blocked[1].Found);
		bool stayed = AnchorGather.TryStand(false, 100f, 80f, 1f, true, 3.5f, 4.25f, -1f, out float sx, out float sy, out float sf, out bool kept);
		Test("no safe spot keeps the current position, not the unvalidated fallback",
			stayed && kept && Near(sx, 3.5f) && Near(sy, 4.25f) && sf == -1f);
		bool invented = AnchorGather.TryStand(false, 100f, 80f, 1f, false, 0f, 0f, 1f, out float ix, out float iy, out float iFacing, out bool iKept);
		Test("no safe spot and no current position does not invent a spawn", !invented && ix == 0f && iy == 0f && iFacing == 1f && !iKept);
		bool moved = AnchorGather.TryStand(true, 8f, 9f, -1f, true, 3.5f, 4.25f, 1f, out float mx, out float my, out float mf, out bool mKept);
		Test("a validated spot is used instead of the current position", moved && !mKept && mx == 8f && my == 9f && mf == -1f);
	}

	/// <summary>The engine's creation rule, not SpawnShift's: CharacterKind 14 moves facing * 5, every other kind stays.</summary>
	static float DllCreatedX(int kind, float requested, float facing)
	{
		float offset = kind == 14 ? 5f : 0f;
		return requested + (facing < 0f ? -1f : 1f) * offset;
	}

	static float ReadAfterCreate(int kind, float wantX, float facing, bool exactFeet, float learned)
	{
		float send = SpawnShift.RequestX(exactFeet, wantX, facing, SpawnShift.Units(kind, learned));
		return DllCreatedX(kind, send, facing);
	}

	static void Popo()
	{
		const float want = 12.5f;
		int popo = SpawnShift.PopoCharKind;
		Test("Popo ExactFeet, facing right, reads back on the feet",
			SpawnShift.OnFeet(ReadAfterCreate(popo, want, 1f, true, float.NaN), want));
		Test("Popo ExactFeet, facing left, reads back on the feet",
			SpawnShift.OnFeet(ReadAfterCreate(popo, want, -1f, true, float.NaN), want));
		Test("a learned Popo shift of 5 still lands on the feet",
			SpawnShift.OnFeet(ReadAfterCreate(popo, want, -1f, true, 5f), want));
		Test("Mario ExactFeet is not shifted", MathF.Abs(ReadAfterCreate(8, want, 1f, true, float.NaN) - want) < 1e-4f);
		Test("a normal Popo spawn keeps the 5 u offset",
			MathF.Abs(ReadAfterCreate(popo, want, 1f, false, float.NaN) - (want + 5f)) < 1e-4f);
		Test("a normal Popo spawn facing left keeps the offset",
			MathF.Abs(ReadAfterCreate(popo, want, -1f, false, float.NaN) - (want - 5f)) < 1e-4f);
	}

	static void NoLoot()
	{
		Test("loot and coins from an NPC are removed when the cheat is on in Terrasmash single player",
			NoLootDecision.Remove(true, true, true, NpcDropSource.Loot, NpcDropKind.Item)
			&& NoLootDecision.Remove(true, true, true, NpcDropSource.Loot, NpcDropKind.Coin));
		Test("a heart and a mana star stay",
			!NoLootDecision.Remove(true, true, true, NpcDropSource.Loot, NpcDropKind.Heart)
			&& !NoLootDecision.Remove(true, true, true, NpcDropSource.Loot, NpcDropKind.ManaStar));
		Test("the cheat off keeps the loot",
			!NoLootDecision.Remove(false, true, true, NpcDropSource.Loot, NpcDropKind.Item)
			&& !NoLootDecision.Remove(false, true, true, NpcDropSource.Loot, NpcDropKind.Coin));
		Test("an original mode keeps the loot", !NoLootDecision.Remove(true, false, true, NpcDropSource.Loot, NpcDropKind.Item));
		Test("a drop that is not NPC loot stays",
			!NoLootDecision.Remove(true, true, true, NpcDropSource.Other, NpcDropKind.Item)
			&& !NoLootDecision.Remove(true, true, true, NpcDropSource.Other, NpcDropKind.Coin));
		Test("multiplayer keeps the loot",
			!NoLootDecision.Remove(true, true, false, NpcDropSource.Loot, NpcDropKind.Item)
			&& !NoLootDecision.Remove(true, true, false, NpcDropSource.Loot, NpcDropKind.Coin));
	}
}
