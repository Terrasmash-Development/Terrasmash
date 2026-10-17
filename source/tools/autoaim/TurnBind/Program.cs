// SPDX-License-Identifier: GPL-3.0-or-later
// R21 turn wire: the production binding of mtb_set_article_turn (Common/Engine/Native.ArticleTurn.cs) against a fake loaded DLL.
// No real DLL, game or user profile is opened; the export is an [UnmanagedCallersOnly] cdecl function of this test.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MeleeTerraria.Common.Engine;

int checks = 0, failures = 0;
void Check(bool ok, string name) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL " + name); } }
var log = new List<string>();
NativeArticleTurn.Log = log.Add;
var calls = FakeEngine.Calls;
IntPtr export;
unsafe { export = (IntPtr)(delegate* unmanaged[Cdecl]<int, int, int>)&FakeEngine.SetArticleTurn; }

// No DLL loaded: inert, nothing to say.
MeleeCore.Loaded = null;
Check(!NativeArticleTurn.Available && NativeArticleTurn.Set(0, true) == MeleeCore.E_STATE && log.Count == 0 && calls.Count == 0,
    "no DLL: inert, nothing logged");
// A DLL older than v2.45 (no export): inert, and client.log says so once however often the caller sends it.
MeleeCore.Loaded = @"C:\fake\v2.44\melee_core.dll"; MeleeCore.Exports.Clear();
int refused = 0;
for (int i = 0; i < 100; i++) refused += NativeArticleTurn.Set(i % 4, true) == MeleeCore.E_STATE ? 1 : 0;
Check(!NativeArticleTurn.Available && refused == 100 && calls.Count == 0, "DLL without mtb_set_article_turn: 100 sends, all inert");
Check(log.Count == 1 && log[0].Contains("mtb_set_article_turn") && log[0].Contains("Turn Toward Target When Firing"), "DLL without the export: one log line naming the export and the option");
// The v2.45 DLL: bound by name, (slot, 1/0) passed through unchanged.
MeleeCore.Loaded = @"C:\fake\v2.45\melee_core.dll"; MeleeCore.Exports["mtb_set_article_turn"] = export;
Check(NativeArticleTurn.Available && NativeArticleTurn.Set(2, true) == 0 && NativeArticleTurn.Set(3, false) == 0, "v2.45: bound by name, Set returns the engine's 0");
Check(calls.SequenceEqual(new[] { (2, 1), (3, 0) }) && log.Count == 1, "v2.45: the engine receives (2, 1) then (3, 0); nothing logged");
// Another DLL without it in the same process: inert again, said once for that DLL.
MeleeCore.Loaded = @"C:\fake\other\melee_core.dll"; MeleeCore.Exports.Clear();
Check(!NativeArticleTurn.Available && NativeArticleTurn.Set(1, true) == MeleeCore.E_STATE && calls.Count == 2 && log.Count == 2,
    "a different DLL without the export: inert, one more log line");
// The DLL unloaded (mod reload): inert, and nothing to say about a DLL that is not there.
MeleeCore.Loaded = null;
Check(!NativeArticleTurn.Available && NativeArticleTurn.Set(0, true) == MeleeCore.E_STATE && log.Count == 2 && calls.Count == 2,
    "no DLL after one was loaded: inert, nothing logged");
Console.WriteLine($"{checks - failures}/{checks} PASS; {failures} FAIL; mtb_set_article_turn binding");
return failures == 0 ? 0 : 1;

static class FakeEngine
{
    public static readonly List<(int Slot, int Enabled)> Calls = new();
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int SetArticleTurn(int slot, int enabled) { Calls.Add((slot, enabled)); return 0; }
}
