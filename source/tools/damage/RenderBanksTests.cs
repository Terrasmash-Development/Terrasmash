// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Rendering;

var banks = new MtbFxBank[35];
for (int i = 0; i < banks.Length; i++)
    banks[i] = new MtbFxBank { Index = 70 - i, File0 = 0x41416645, File1 = 0x41414141u + (uint)i,
        File2 = 0x7461642e, Flags = i < 3 ? NativeEffects.BLoaded : 0 };
var names = new FxBankNames(banks.Length);
var map = new Dictionary<int, string>();
int Draw(int n)
{
    names.Update(banks, n, map);
    int count = 0;
    for (int i = 0; i < n; i++)
        if ((banks[i].Flags & NativeEffects.BLoaded) != 0 && names[i].Length != 0) count++;
    return count;
}

bool Matches(int n, int loaded) => Draw(n) == loaded && map.Count == n &&
    banks.Take(n).Select((b, i) => names[i] == b.Stem && map[b.Index] == b.Stem).All(ok => ok);

for (int i = 0; i < 100; i++) Draw(35);
long start = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < 12000; i++) Draw(35);
long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
banks[16].File2 = 0x42424242;
banks[16].File3 = 65;
banks[16].Flags = NativeEffects.BLoaded;
bool valid = Matches(35, 4);
banks[16].File3++;
valid &= Matches(35, 4);
(banks[1], banks[10]) = (banks[10], banks[1]);
banks[0].Index = 101;
valid &= Matches(34, 4) && Matches(0, 0) && Matches(35, 4);

string root = Path.Combine(AppContext.BaseDirectory, "fx-" + Guid.NewGuid());
using var missing = new EffectsAssets(null, root);
Directory.CreateDirectory(root);
using var found = new EffectsAssets(null, root);
Directory.Delete(root);
bool cached = !missing.RootExists && found.RootExists;
bool pass = bytes == 0 && valid && cached;
Console.WriteLine($"TEST {(pass ? "PASS" : "FAIL")} bytes/draw={bytes / 12000} mapping={valid} cachedRoot={cached}");
return pass ? 0 : 1;
