// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
namespace MeleeTerraria.Common.Combat {
 internal static partial class EnemyElementalHits {
  internal static bool Enabled => ModContent.GetInstance<EngineConfig>()?.EnemyElementalProcs==true;
  internal static uint NpcFamily(int type,bool cold) => cold || type is 147 or 150 or 184 ? 1u :
   type is 23 or 25 or 277 or 278 or 279 or 280 or 525 ? 2u : 0u;
  internal static uint ProjectileFamily(int type,bool cold) => cold || type is 961 or 128 or 174 or 348 or 349 or 177 or 257 ? 1u :
   type is 467 or 687 or 292 or 258 or 291 or 82 or 96 or 101 ? 2u : 0u;
  internal static uint Family(in MtbIncomingHit h) {
   if(h.Element!=0)return 0;
   if(h.SourceKind==1 && (uint)h.SourceIndex<(uint)Main.maxNPCs) {
    var n=Main.npc[h.SourceIndex];
    if(n==null || !n.active || n.friendly || n.townNPC || ElementalNpcIdentity.GetSerial(n)!=h.SourceGen)return 0;
    return NpcFamily(n.type,n.coldDamage);
   }
   if(h.SourceKind==2 && (uint)h.SourceIndex<(uint)Main.maxProjectiles) {
    var p=Main.projectile[h.SourceIndex];
    if(p==null || !p.active || !p.hostile || p.friendly || p.trap || p.GetGlobalProjectile<HitBridgeProjectile>().Serial!=h.SourceGen)return 0;
    return ProjectileFamily(p.type,p.coldDamage);
   }
   return 0;
  }
 }
}
