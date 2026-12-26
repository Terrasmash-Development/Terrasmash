// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using Terraria;
using Terraria.ID;

internal static class DoorReachTests
{
    private static int _failures;

    private static int Main()
    {
        var system = new WorldInteractSystem();
        system.Load();
        foreach (int dir in new[] { 1, -1 })
        {
            Case(dir, "landing at a door", TileID.ClosedDoor, 0);
            Case(dir, "farther door within reach", 0, TileID.ClosedDoor);
            Case(dir, "wall first", TileID.Stone, TileID.ClosedDoor);
            Case(dir, "locked door first", TileID.ClosedDoor, TileID.ClosedDoor, locked: true);
            Case(dir, "jammed door first", TileID.ClosedDoor, TileID.ClosedDoor, jammed: true);
            Case(dir, "two doors, nearest first", TileID.ClosedDoor, TileID.ClosedDoor);
            Case(dir, "wall before horizontal hatch", TileID.Stone, TileID.TrapdoorClosed);
            Case(dir, "door behind fighter", 0, 0);
            Case(dir, "hurtboxes dip into the floor", 0, TileID.ClosedDoor, boxBottom: 180);
            Case(dir, "half block step before the door", TileID.HalfBlock, TileID.ClosedDoor, feetY: 168);
        }
        foreach (int dir in new[] { 1, -1 })
        {
            // fix-1225-aa: walking over a hatch never opens it through the block that covers it
            Hatch(dir, "hatch under a half block floor", hatchY: 11, coverY: 10, cover: TileID.HalfBlock, feetY: 168, opens: false);
            Hatch(dir, "hatch over a ceiling", hatchY: 7, coverY: 8, cover: TileID.Stone, feetY: 176, opens: false);
            Hatch(dir, "bare hatch in the floor", hatchY: 11, coverY: 0, cover: 0, feetY: 176, opens: true);
            Hatch(dir, "bare hatch overhead", hatchY: 7, coverY: 0, cover: 0, feetY: 176, opens: true);
        }
        system.Unload();
        Console.WriteLine(_failures == 0 ? "TEST PASS door reach" : $"TEST FAIL door reach ({_failures})");
        return _failures == 0 ? 0 : 1;
    }

    /// <summary>A fighter walking along a floor, over (or under) a two-tile hatch.</summary>
    private static void Hatch(int dir, string name, int hatchY, int coverY, int cover, float feetY, bool opens)
    {
        const int near = 10;
        WorldGen.Reset();
        for (int x = 3; x < Terraria.Main.maxTilesX - 3; x++) WorldGen.Place(x, 11, TileID.Stone);
        foreach (int x in new[] { near, near + dir })
        {
            WorldGen.Place(x, hatchY, TileID.TrapdoorClosed);
            if (cover != 0) WorldGen.Place(x, coverY, cover);
        }
        var session = new EngineSession();
        float feet = 16 * near + 8;
        session.OtherStates[1] = new MtbFighterState
        {
            Exists = 1, ActionState = 16, PosX = feet, PosY = feetY,
            BoxLeft = feet - (dir > 0 ? 18 : 11), BoxRight = feet + (dir > 0 ? 11 : 18)
        };
        session.OtherPads[1].StickX = dir;
        EngineDriver.Step(session);
        if ((WorldGen.Opened.Count > 0) != opens)
        {
            Console.WriteLine($"FAIL {name} dir={dir}: opened [{string.Join(", ", WorldGen.Opened)}], expected {(opens ? "the hatch" : "nothing")}");
            _failures++;
        }
    }

    private static void Case(int dir, string name, int nearType, int farType, bool locked = false, bool jammed = false,
        float feetY = 176, float boxBottom = 0)
    {
        const int near = 10, y = 10;
        int far = near + dir, behind = near - 3 * dir;
        float edge = 16 * (dir > 0 ? near : near + 1) - dir * 0.1f;
        float feet = edge - dir * 20;
        float hurtEdge = edge + dir * 13;
        WorldGen.Reset();
        WorldGen.Place(near, y, nearType, locked, jammed);
        WorldGen.Place(far, y, farType);
        WorldGen.Place(behind, y, TileID.ClosedDoor);
        for (int x = 3; x < Terraria.Main.maxTilesX - 3; x++) WorldGen.Place(x, y + 1, TileID.Stone);
        var session = new EngineSession();
        session.OtherStates[1] = new MtbFighterState
        {
            Exists = 1, ActionState = 16, PosX = feet, PosY = feetY, BoxBottom = boxBottom,
            BoxLeft = dir > 0 ? feet - 17 : hurtEdge,
            BoxRight = dir > 0 ? hurtEdge : feet + 17
        };
        session.OtherPads[1].StickX = dir;
        EngineDriver.Step(session);
        int expected = nearType == TileID.ClosedDoor && !locked && !jammed ? near
            : nearType is 0 or TileID.HalfBlock && farType == TileID.ClosedDoor ? far : -1;
        if (!WorldGen.Opened.SequenceEqual(expected < 0 ? Array.Empty<int>() : new[] { expected }))
        {
            Console.WriteLine($"FAIL {name} dir={dir}: [{string.Join(", ", WorldGen.Opened)}], expected {expected}");
            _failures++;
        }
    }
}
