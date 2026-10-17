// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using MeleeTerraria.Common.Engine;
namespace MeleeTerraria.Common.Combat {
 /// <summary>mtb_apply_elemental_hit. The parameter is in, so the export gets a stamped copy. Family lookup is the other file.</summary>
 internal static partial class EnemyElementalHits {
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int ApplyFn(in MtbIncomingHit hit,uint family);
  /// <summary>Null in the game. The header suite sets it to read the copy the export receives.</summary>
  internal static ApplyFn Export;
  internal static int Apply(in MtbIncomingHit hit,uint family) {
   MtbIncomingHit copy=hit;
   HitBridgeNative.Stamp(ref copy);
   ApplyFn export=Export;
   if (export != null)
    return MeleeCore.IsLoaded && !MeleeCore.EnterLive() ? MeleeCore.E_STATE : export(in copy, family);
   return Send(in copy, family);
  }
  static int Send(in MtbIncomingHit hit,uint family)
  {
   if (!MeleeCore.EnterLive()) return MeleeCore.E_STATE;
   return MeleeCore.TryGetLoadedExport("mtb_apply_elemental_hit",out var p)
    ? Marshal.GetDelegateForFunctionPointer<ApplyFn>(p)(in hit,family) : HitEffectsNative.Apply(in hit,0);
  }
 }
}
