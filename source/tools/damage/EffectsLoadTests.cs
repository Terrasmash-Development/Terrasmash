// SPDX-License-Identifier: GPL-3.0-or-later
global using File = TestReader;
using MeleeTerraria.Common.Rendering;
using Microsoft.Xna.Framework.Graphics;
using System.Diagnostics;
using System.IO;
using IOFile = System.IO.File;

var root = Path.Combine(AppContext.BaseDirectory, "fx-" + Guid.NewGuid());
var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGO4JKeRAgAEWwF9PASeBQAAAABJRU5ErkJggg==");
string Folder(string bank, string folder) => Directory.CreateDirectory(Path.Combine(root, bank, folder)).FullName;
void Images(string bank, uint n)
{
    string dir = Folder(bank, "img");
    for (uint i = 0; i < n; i++) IOFile.WriteAllBytes(Path.Combine(dir, $"{i:x8}.png"), png);
}
Images("EfCoData", 310);
Images("EfKpData", 88);
Images("EfMnData", 5);
int main = Environment.CurrentManagedThreadId;
TestReader.MainThread = main;
bool pass = true;
Texture2D.OnCreate = () => { if (Environment.CurrentManagedThreadId != main) pass = false; };
using var assets = new EffectsAssets(new GraphicsDevice(), root);
var banks = new[] { assets.Bank("EfCoData"), assets.Bank("EfKpData"), assets.Bank("EfMnData") };
var clock = Stopwatch.StartNew();
foreach (var bank in banks) bank.Preload();
double begin = clock.Elapsed.TotalMilliseconds;
int peak = 0;
double worst = 0;
while (assets.Loaded < 403 && clock.Elapsed.TotalSeconds < 25)
{
    Thread.Sleep(1);
    int before = assets.Loaded;
    long start = Stopwatch.GetTimestamp();
    foreach (var bank in banks) bank.Preload();
    assets.UploadReady();
    worst = Math.Max(worst, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    peak = Math.Max(peak, assets.Loaded - before);
}
Console.WriteLine($"start={begin:F2} ms worst pump={worst:F2} ms peak={peak} loaded={assets.Loaded} main reads={TestReader.MainReads} total={TestReader.Reads}");
pass &= begin < 1000 && assets.Loaded == 403 && TestReader.Reads == 403 && TestReader.MainReads == 0 && peak is > 0 and <= 8;
foreach (var (bank, count) in new[] { (banks[0], 310), (banks[1], 88), (banks[2], 5) })
    for (uint i = 0; i < count; i++)
        pass &= bank.Image(i)?.Pixels is [210, 30, 40, 100];
pass &= TestReader.Reads == 403;
TestReader.Delay = false;

Images("Later", 20);
string particles = Folder("Later", "ptcl");
IOFile.WriteAllBytes(Path.Combine(particles, "g2_i3_p1.png"), png);
IOFile.WriteAllBytes(Path.Combine(particles, "g4_i2.png"), png);
foreach (string name in new[] { "m1.mtbm", "m2.mtbm" })
{
    using var model = new BinaryWriter(IOFile.Create(Path.Combine(root, "Later", name)));
    foreach (int value in new[] { 0x4D42544D, 1, 84, 0, 0, 0, 2, 0 }) model.Write(value);
}
var later = assets.Bank("Later");
TestReader.Gate.Reset();
later.Preload();
var early = later.Image(19);
var particle = later.Particle(2, 3, 1);
var mesh = later.Model(1);
pass &= early != null && particle != null && mesh != null;
TestReader.Gate.Set();
clock.Restart();
while (TestReader.Reads < 427 && clock.ElapsedMilliseconds < 3000) Thread.Sleep(1);
Texture2D.OnCreate = () => { if (Environment.CurrentManagedThreadId != main) pass = false; Thread.Sleep(3); };
int loaded = assets.Loaded;
assets.UploadReady();
int slow = assets.Loaded - loaded;
pass &= slow == 1;
Texture2D.OnCreate = null;
clock.Restart();
while (assets.Loaded < 425 && clock.ElapsedMilliseconds < 3000) { assets.UploadReady(); Thread.Sleep(1); }
pass &= assets.Loaded == 425 && Texture2D.Created == 425 && later.Image(19) == early &&
    later.Particle(2, 3, 1) == particle && later.Model(1) == mesh && later.Particle(4, 2, 255) != null;
pass &= later.Model(2) != null && TestReader.MainReads == 3;
pass &= later.Image(800) == null && later.Image(800) == null && assets.Missing == 1;

Images("Retired", 70);
int initialReads = TestReader.Reads;
assets.Bank("Retired").Preload();
pass &= SpinWait.SpinUntil(() => TestReader.Reads >= initialReads + 10, 2000);
assets.Dispose();
assets.UploadReady();
pass &= Texture2D.Created == 425 && Texture2D.Disposed == 425 && early?.IsDisposed == true;
Console.WriteLine($"TEST {(pass ? "PASS" : "FAIL")} slow uploads={slow} created={Texture2D.Created} disposed={Texture2D.Disposed}");
return pass ? 0 : 1;

static class TestReader
{
    public static int MainThread, Reads, MainReads;
    public static bool Delay = true;
    public static ManualResetEventSlim Gate = new(true);
    static void Read()
    {
        if (Environment.CurrentManagedThreadId == MainThread) Interlocked.Increment(ref MainReads);
        else Gate.Wait(5000);
        if (Delay) Thread.Sleep(3);
        Interlocked.Increment(ref Reads);
    }
    public static bool Exists(string path) => IOFile.Exists(path);
    public static byte[] ReadAllBytes(string path) { Read(); return IOFile.ReadAllBytes(path); }
    public static FileStream OpenRead(string path) { Read(); return IOFile.OpenRead(path); }
}
