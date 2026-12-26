// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;

bool pass = true;
int reloads = 0, samples = 0;
bool changed = false;
TileCell Cell(int x, int y) => changed && x == 2 && y == 2 ? TileCell.Solid :
    (y < 63 && y % 7 == 3 && x % 7 == 3 ? TileCell.Solid : TileCell.Empty);
TileCell[,] Sample(int x, int y, int w, int h)
{
    samples++;
    var grid = new TileCell[w, h];
    for (int i = 0; i < w; i++)
        for (int j = 0; j < h; j++) grid[i, j] = Cell(x + i, y + j);
    return grid;
}
CollisionMesh Build() => TileCollision.Build(Sample(0, 0, 120, 68), 0, 0, 0, 0, out _);
CollisionMesh Reload(CollisionMesh mesh) { reloads++; return mesh; }
var planner = new WindowPlanner(new PartnerCadence(), new[] { (120, 68) });
var home = new[] { (60, 34) };
var empty = Array.Empty<(int, int)>();
var built = Build();
Func<int, int, TileCell> cell = Cell;
Func<int, int, int, int, TileCell[,]> sample = Sample;
Func<CollisionMesh, CollisionMesh> reload = Reload;
WindowPlanner.StepKind First(CollisionMesh mesh, (int, int)[] fighters, (int, int)[] partners)
{
    planner.Reset();
    var input = new WindowPlanner.WindowInput(mesh, fighters, partners, 1, 0, 0);
    return planner.Step(input, cell, sample, reload).Kind;
}

First(built, home, empty);
reloads = samples = 0;
long start = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < 30; i++) First(built, home, empty);
long bytes = (GC.GetAllocatedBytesForCurrentThread() - start) / 30;
Console.WriteLine($"lines={built.Lines.Length / TileCollision.LineStride} samples={samples} reloads={reloads} bytes/step={bytes}");
pass &= samples == 0 && reloads == 0 && ReferenceEquals(planner.Mine, built);
void Rebuild()
{
    var old = Build();
    pass &= First(built, home, empty) == WindowPlanner.StepKind.Reloaded &&
        planner.Mine.Hash == old.Hash && planner.Mine.Lines.SequenceEqual(old.Lines);
}
changed = true;
Rebuild();
changed = false;
built.DeferredRamps = 1;
Rebuild();
built.DeferredRamps = 0;
built.DeferredGaps = 1;
Rebuild();
built.DeferredGaps = 0;
TileCollision.StepRampsGate = () => true;
Rebuild();
TileCollision.StepRampsGate = null;
TileCollision.GapBridgeGate = () => 1;
Rebuild();
TileCollision.GapBridgeGate = null;
pass &= First(built, new[] { (119, 34) }, empty) == WindowPlanner.StepKind.Reloaded;
var two = new[] { (60, 34), (210, 34) };
var union = LocalCollisionWindows.Build(two, Cell, 0, 0, out _);
pass &= First(union, two, empty) == WindowPlanner.StepKind.None;
pass &= First(union, two, new[] { (135, 34) }) == WindowPlanner.StepKind.Reloaded;
pass &= First(built, home, new[] { (62, 34) }) == WindowPlanner.StepKind.Reloaded;

var fighters = new WindowPlanner.Positions(4);
var partners = new WindowPlanner.Positions(4);
void Positions(int n)
{
    fighters.Clear();
    partners.Clear();
    for (int i = 0; i < n; i++) fighters.Add((n, i));
    for (int i = n; i < 4; i++) partners.Add((i, n));
    var f = fighters.Current();
    var p = partners.Current();
    pass &= f.Length == n && p.Length == 4 - n && f[n - 1] == (n, n - 1) && (n == 4 || p[^1] == (3, n));
}
for (int i = 1; i <= 4; i++) Positions(i);
start = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < 12000; i++) Positions(i % 4 + 1);
bytes = (GC.GetAllocatedBytesForCurrentThread() - start) / 12000;
pass &= bytes == 0;
Console.WriteLine($"TEST {(pass ? "PASS" : "FAIL")} positions bytes/tick={bytes}");
return pass ? 0 : 1;
