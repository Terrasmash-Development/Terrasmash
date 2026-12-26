// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using Terraria;
using Terraria.ID;

internal static class DoorPartnerTests
{
    private static int _failures;

    private static int Main()
    {
        var system = new WorldInteractSystem();
        system.Load();
        Check("Nana moves right, Popo's input points left", x: 10, y: 10, TileID.ClosedDoor, expected: true);
        Check("Nana moves left, her facing points right", x: 7, y: 10, TileID.ClosedDoor, expected: true, vx: -1);
        Check("Nana keeps walking when the wall zeros her speed", x: 10, y: 10, TileID.ClosedDoor, expected: true, vx: 0);
        Check("Nana walks up to a hatch", x: 10, y: 10, TileID.TrapdoorClosed, expected: true);
        Check("Nana falls onto a hatch", x: 9, y: 11, TileID.TrapdoorClosed, expected: true, vx: 0, vy: -2);
        Check("Nana can approach with Popo out of play", x: 10, y: 10, TileID.ClosedDoor, expected: true, popo: 7);
        Check("Nana cannot open a locked door", x: 10, y: 10, TileID.ClosedDoor, expected: false, locked: true);
        // ftCo_MS 15-17 walk, 20 dash, 21-22 run: a stopped Nana is pushing. 14 wait, 18-19 turn, 23 brake: she is not.
        foreach (int action in new[] { 15, 16, 17, 20, 21, 22 })
            Check($"blocked Nana in state {action} pushes the door", x: 10, y: 10, TileID.ClosedDoor, expected: true, vx: 0, action: action);
        foreach (int action in new[] { 14, 18, 19, 23 })
            Check($"stopped Nana in state {action} leaves the door", x: 10, y: 10, TileID.ClosedDoor, expected: false, vx: 0, action: action);
        Check("airborne Nana leaves a side door, as the leader does", x: 10, y: 10, TileID.ClosedDoor, expected: false, vy: -2, action: 25);
        Check("asleep Nana cannot open a door", x: 10, y: 10, TileID.ClosedDoor, expected: false, action: 11);
        Check("absent Nana cannot open a door", x: 10, y: 10, TileID.ClosedDoor, expected: false, exists: false);
        Check("CPU Nana cannot open a door", x: 10, y: 10, TileID.ClosedDoor, expected: false, human: false);
        system.Unload();
        Console.WriteLine(_failures == 0 ? "TEST PASS partner doors and hatches" : $"TEST FAIL partner doors and hatches ({_failures})");
        return _failures == 0 ? 0 : 1;
    }

    private static void Check(string name, int x, int y, int type, bool expected, float vx = 1, float vy = 0,
        int action = 16, int popo = 14, bool locked = false, bool exists = true, bool human = true)
    {
        WorldGen.Reset();
        WorldGen.Place(x, y, type, locked);
        var session = new EngineSession { OtherHuman = human };
        session.OtherStates[1] = new MtbFighterState { Exists = 1, ActionState = popo, PosX = 320, PosY = 176, BoxLeft = 310, BoxRight = 330 };
        session.OtherPads[1].StickX = -1;
        session.Partner = new MtbFighterState
        {
            Exists = exists ? 1 : 0, ActionState = action, Facing = 1, PosX = 144, PosY = 176,
            SelfVelX = vx, SelfVelY = vy, BoxLeft = 132, BoxRight = 156,
            Airborne = vy != 0 ? 1 : 0
        };
        EngineDriver.Step(session);
        if (!WorldGen.Opened.SequenceEqual(expected ? new[] { x } : Array.Empty<int>()))
        {
            Console.WriteLine($"FAIL {name}: opened [{string.Join(", ", WorldGen.Opened)}]");
            _failures++;
        }
    }
}
