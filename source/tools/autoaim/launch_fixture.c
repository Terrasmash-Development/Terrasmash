// SPDX-License-Identifier: GPL-3.0-or-later

#include "mtb_items.c"
#include <stdio.h>
uintptr_t OSBaseAddress;
static HSD_GObj* heads[32];
HSD_GObj** HSD_GObjPLinkHead = heads;
int32_t mtbi_lifecycle(void) { return 2; }
ItemCommonData* it_804D6D28;
HSD_GObj* Player_GetEntityAtIndex(int slot, int index) { return NULL; }
static int checks, failed;
static Item item;
static Fighter fighter;
static HSD_GObj projectile, owner;
static itSamusMissileAttributes missile_attributes;
void* pc_resolve_ext_ptr(uint32_t id) { return &missile_attributes; }
uint32_t pc_register_ext_ptr(const void* p) { return 1; }
void check(int ok, const char* name) { checks++; if(!ok) {failed++; if(failed<12) printf("FAIL %s\n",name);} }
static void launch(void) {
#ifndef OLD_CODE
 mtbaim_launch(&projectile);
#endif
}
int main(void) {
 int kinds[]={It_Kind_Mario_Fire,It_Kind_DrMario_Vitamin,It_Kind_Fox_Laser,It_Kind_Falco_Laser,It_Kind_Link_Arrow,It_Kind_CLink_Arrow,It_Kind_Link_Boomerang,It_Kind_CLink_Boomerang,It_Kind_Ness_PKFire,It_Kind_Ness_PKFlush,It_Kind_Seak_NeedleThrow,It_Kind_Pikachu_TJolt_Ground,It_Kind_Pikachu_TJolt_Air,It_Kind_Pichu_TJolt_Ground,It_Kind_Pichu_TJolt_Air,It_Kind_Samus_Charge,It_Kind_Samus_Missile,It_Kind_Peach_Turnip,It_Kind_Mewtwo_ShadowBall,It_Kind_Luigi_Fire,It_Kind_Yoshi_EggThrow,It_Kind_IceClimber_Ice,It_Kind_GameWatch_Chef,It_Kind_Koopa_Flame,It_Kind_Peach_ToadSpore,It_Kind_Kirby_MarioFire,It_Kind_Kirby_DrMarioVitamin,It_Kind_Kirby_LuigiFire,It_Kind_Kirby_IceClimberIce,It_Kind_Kirby_PeachToadSpore,It_Kind_Kirby_FoxLaser,It_Kind_Kirby_FalcoLaser,It_Kind_Kirby_LinkArrow,It_Kind_Kirby_CLinkArrow,It_Kind_Kirby_MewtwoShadowBall,It_Kind_Kirby_NessPKFlush,It_Kind_Kirby_PikachuTJolt_Ground,It_Kind_Kirby_PikachuTJolt_Air,It_Kind_Kirby_PichuTJolt_Ground,It_Kind_Kirby_PichuTJolt_Air,It_Kind_Kirby_SamusCharge,It_Kind_Kirby_SeakNeedleThrow,It_Kind_Kirby_KoopaFlame,It_Kind_Kirby_GameWatchChef,It_Kind_Kirby_CBeam}; int count=sizeof(kinds)/sizeof(kinds[0]);
 float targets[][2]={{120,80},{120,-80},{-120,80},{-120,-80},{0,160},{0,-160},{160,0},{-160,0}};
 projectile.user_data=&item; owner.user_data=&fighter; owner.classifier=HSD_GOBJ_CLASS_FIGHTER;
 for(int k=0;k<count;k++) for(int slot=0;slot<4;slot++) for(int ray=0;ray<8;ray++) {
  memset(&item,0,sizeof item); memset(s_launch,0,sizeof s_launch);s_launch_count=0;
  item.owner=&owner;item.entity=&projectile;item.kind=kinds[k];item.x1C=123;
  item.pos.x=7;item.pos.y=3;item.facing_dir=slot%2?-1:1;item.x40_vel.x=7;item.x40_vel.y=0;
  fighter.player_idx=slot;
  if(item.kind==It_Kind_Samus_Charge || item.kind==It_Kind_Kirby_SamusCharge) item.xDD4_itemVar.samuschargeshot.xDE8=1;
  if(item.kind==It_Kind_Mewtwo_ShadowBall || item.kind==It_Kind_Kirby_MewtwoShadowBall) item.xDD4_itemVar.mewtwoshadowball.x14=1;
  check(mtbi_set_article_aim(slot,1,item.pos.x+targets[ray][0],item.pos.y+targets[ray][1])==0,"target export");
  launch();
  float dx=targets[ray][0],dy=targets[ray][1];
  check(fabsf(item.x40_vel.x*dy-item.x40_vel.y*dx)<0.001F && item.x40_vel.x*dx+item.x40_vel.y*dy>0,"initial ray toward NPC");
  check(fabsf(sqrtf(item.x40_vel.x*item.x40_vel.x+item.x40_vel.y*item.x40_vel.y)-7)<0.0001F,"speed preserved");

#ifndef OLD_CODE
  if(item.kind==It_Kind_Pikachu_TJolt_Ground || item.kind==It_Kind_Pichu_TJolt_Ground || item.kind==It_Kind_Kirby_PikachuTJolt_Ground || item.kind==It_Kind_Kirby_PichuTJolt_Ground) {
   float angle=item.xDD4_itemVar.pikachujoltground.xDD4;
   check(fabsf(cosf(angle)*dy-sinf(angle)*dx)<0.0001f,"jolt stored angle used by next physics");
  }
  if(item.kind==It_Kind_Koopa_Flame || item.kind==It_Kind_Kirby_KoopaFlame) {
   float angle=item.xDD4_itemVar.koopaflame.x24_angle;
   check(fabsf(sinf(angle)*dy-cosf(angle)*dx)<0.0001f,"flame stored angle used by next physics");
  }
  if(item.kind==It_Kind_Kirby_CBeam) {
   float angle=item.xDD4_itemVar.kirbycutterbeam.angle;
   check(fabsf(item.facing_dir*cosf(angle)*dy+sinf(angle)*dx)<0.0001f,"cutter stored facing-relative angle");
   check(item.ground_or_air==(dy>0?GA_Air:GA_Ground),"upward cutter uses existing air path only");
  }
#endif
  float vx=item.x40_vel.x,vy=item.x40_vel.y;
  mtbi_set_article_aim(slot,1,-700,900);launch();
  check(item.x40_vel.x==vx && item.x40_vel.y==vy,"never re-aim in flight");
 }
 for(int kind=-1;kind<300;kind++) if(!aim_kind(kind)) {
  memset(&item,0,sizeof item);s_launch_count=0;item.owner=&owner;item.kind=kind;item.x40_vel.x=7;item.x1C=124;
  launch();check(item.x40_vel.x==7 && item.x40_vel.y==0,"body/props/common item unchanged");
 }
 memset(&item,0,sizeof item);s_launch_count=0;fighter.player_idx=0;item.owner=&owner;item.kind=It_Kind_Mario_Fire;item.x1C=3;item.x40_vel.x=7;
 mtbi_set_article_aim(0,0,0,0); launch();mtbi_set_article_aim(0,1,0,100); launch();
 check(item.x40_vel.x==7 && item.x40_vel.y==0,"enabling aim never redirects old shots");
 s_launch_count=0;item.xDC8_word.flags.x13=1;launch();check(item.x40_vel.y==0 && (s_launch_count==0 || !s_launch[0].launched),"held turnip/prop never redirected");
 item.xDC8_word.flags.x13=0;item.kind=It_Kind_Samus_Charge;item.xDD4_itemVar.samuschargeshot.xDE8=0;launch();
 check(item.x40_vel.y==0 && (s_launch_count==0 || !s_launch[0].launched),"charging orb not redirected");
 check(mtbi_set_article_aim(-1,1,0,0)==MTB_E_SLOT,"invalid slot");
 check(mtbi_set_article_aim(4,1,0,0)==MTB_E_SLOT,"invalid slot four");
 check(mtbi_set_article_aim(0,2,0,0)==MTB_E_ARG,"invalid enable");
 check(mtbi_set_article_aim(0,1,NAN,0)==MTB_E_ARG,"NaN target");
 check(mtbi_set_article_aim(0,1,INFINITY,0)==MTB_E_ARG,"infinite target");

#ifndef OLD_CODE
 for(int ray=0;ray<8;ray++) for(int state=0;state<2;state++) {
  memset(&item,0,sizeof item);s_launch_count=0;fighter.player_idx=0;item.owner=&owner;item.kind=It_Kind_Samus_Missile;item.x1C=5;item.x40_vel.x=0.6f;item.msid=state;
  struct Article article={0};DP_SET(article.x4_specialAttributes,&missile_attributes);item.xC4_article_data=&article;
  missile_attributes.xC=0.6f;missile_attributes.x14=3;missile_attributes.x10=0.9f;missile_attributes.x30=0.4f;missile_attributes.x34=3;
  mtbi_set_article_aim(0,1,targets[ray][0],targets[ray][1]);launch();
  item.xDAC_itcmd_var0=1;item.xDB0_itcmd_var1=1;
  for(int frame=0;frame<90;frame++) {
   check(mtbaim_missile(&projectile)==1,"aimed missile bypasses fighter seeking");
   float dx=targets[ray][0],dy=targets[ray][1];
   check(fabsf(item.x40_vel.x*dy-item.x40_vel.y*dx)<0.001F && item.x40_vel.x*dx+item.x40_vel.y*dy>0,"missile fixed launch ray across acceleration");
  }
 }
#endif
 printf("RESULT %d kinds x 4 ports x 8 rays; %d checks, %d failures; production mtb_items.c included directly\n",count,checks,failed);
 return failed?1:0;
}
