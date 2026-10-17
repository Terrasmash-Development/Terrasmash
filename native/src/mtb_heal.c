// SPDX-License-Identifier: GPL-3.0-or-later
/* Original Melee heal producer, with a bounded deterministic host receipt lane.
 * Included by mtb_core.c: all state is inside its rollback/reset sections. */
#include <melee/ft/ftdevice.h>
#include <melee/ft/ftcolanim.h>
#include <melee/lb/types.h>
enum { MTB_HEAL_RECEIPTS = 64 };
typedef struct HealLife { uint32_t epoch; HSD_GObj* entity; int alive; } HealLife;
typedef struct HealReceipt {
    uint32_t lo, hi, life, frame;
    int slot, amount, result, queued;
} HealReceipt;
static HealLife heal_lives[MTB_MAX_SLOTS];
static HealReceipt heal_receipts[MTB_HEAL_RECEIPTS];
static unsigned heal_next;
static uint32_t heal_audio_external;
static int heal_audio_credits[MTB_MAX_SLOTS];
static uint32_t heal_custom_count; /* v2.46 (agent:d2c-swallow): mtb_queue_heal requests accepted */
int32_t mtbi_set_heal_audio(uint32_t enabled) { if(enabled>1)return MTB_E_ARG;heal_audio_external=enabled;return MTB_OK; }
int mtbx_heal_audio(Fighter* fp)
{
    int slot=fp->player_idx;
    if(slot<0 || slot>=MTB_MAX_SLOTS || fp->is_sub_fighter || heal_audio_credits[slot]<=0) return 0;
    heal_audio_credits[slot]--;
    return heal_audio_external!=0;
}
int32_t mtbi_read_heart_receipt(const MtbHeartRequest* q)
{
    for(unsigned i=0;i<MTB_HEAL_RECEIPTS;i++) {
        HealReceipt* r=&heal_receipts[i];
        if(r->lo==q->item_id_lo && r->hi==q->item_id_hi && r->slot==q->slot && r->life==q->life)
            return r->result;
    }
    return MTB_E_STATE;
}
_Static_assert(sizeof(MtbHealState)==72, "heal state size");
_Static_assert(sizeof(MtbHeartRequest)==40, "heart request size");
static int mtbheal_live(HSD_GObj* g)
{
    Fighter* f;
    if (!g || !g->user_data) return 0;
    f=GET_FIGHTER(g);
    return !f->stamina_dead && !f->is_sleeping &&
        !(f->motion_id>=ftCo_MS_DeadDown && f->motion_id<=ftCo_MS_RebirthWait) &&
        Player_GetPlayerState(f->player_idx)==2 /* raw pl/player.c state, not MTB_PS_ALIVE */;
}
static void mtbheal_forget_slot(int slot)
{
    int i; HealLife* l=&heal_lives[slot];
    l->epoch++; if (!l->epoch) l->epoch=1;
    l->entity=NULL; l->alive=0; heal_audio_credits[slot]=0;
    for(i=0;i<MTB_HEAL_RECEIPTS;i++) if(heal_receipts[i].slot==slot) heal_receipts[i]=(HealReceipt){0};
}
static void mtbheal_after_procs(void)
{
    int slot;
    for(slot=0;slot<MTB_MAX_SLOTS;slot++) {
        HSD_GObj* g=s_cfg[slot].used?Player_GetEntity(slot):NULL;
        int live=mtbheal_live(g); HealLife* l=&heal_lives[slot];
        if(g!=l->entity || (!live && l->alive)) mtbheal_forget_slot(slot);
        l->entity=g; l->alive=live;
        if(!live || GET_FIGHTER(g)->dmg.x18F0==0) heal_audio_credits[slot]=0;
    }
}
static void mtbheal_reset_lives(void)
{
    int i; memset(heal_receipts,0,sizeof heal_receipts); heal_next=0; heal_custom_count=0;
    for(i=0;i<MTB_MAX_SLOTS;i++) mtbheal_forget_slot(i);
    mtbheal_after_procs();
}
static void mtbheal_before_procs(void)
{
    unsigned i;
    /* Slot order is stable; multiple hearts in the same frame add their original counters. */
    for(int slot=0;slot<MTB_MAX_SLOTS;slot++) for(i=0;i<MTB_HEAL_RECEIPTS;i++) {
        HealReceipt* r=&heal_receipts[i];
        if(!r->queued || r->slot!=slot) continue;
        r->queued=0;
        if(r->life!=heal_lives[slot].epoch || !mtbheal_live(Player_GetEntity(slot))) {r->result=MTB_E_STATE;continue;}
        Fighter* f=GET_FIGHTER(Player_GetEntity(slot));
        if(f->dmg.x1830_percent<=0) { r->result=MTB_HEAL_FULL; continue; }
        heal_audio_credits[slot]+=r->amount;
        Fighter_8006CF5C(f,r->amount);
        r->result=4; /* applied producer, queryable without consuming */
    }
}
int32_t mtbi_queue_heart(const MtbHeartRequest* q)
{
    unsigned i; Fighter* f; HealReceipt* r;
    if(s_state!=ST_FIGHTER) return MTB_E_STATE;
    if(!s_cfg[q->slot].used || !mtbheal_live(Player_GetEntity(q->slot))) return MTB_E_STATE;
    if(q->life!=heal_lives[q->slot].epoch) return MTB_E_STATE;
    for(i=0;i<MTB_HEAL_RECEIPTS;i++) {
        r=&heal_receipts[i];
        if((r->lo || r->hi) && r->lo==q->item_id_lo && r->hi==q->item_id_hi) {
            if(r->slot!=q->slot || r->life!=q->life) return MTB_E_STATE;
            return r->result>0?MTB_HEAL_DUPLICATE:r->result;
        }
    }
    if(q->frame!=s_frame) return MTB_E_STATE;
    r=&heal_receipts[heal_next%MTB_HEAL_RECEIPTS];
    /* Never overwrite an accepted command awaiting simulation. */
    if(r->queued) return -25; /* explicit receipt lane full; no mutation */
    f=GET_FIGHTER(Player_GetEntity(q->slot));
    if(!isfinite(f->dmg.x1830_percent)) return MTB_E_STATE;
    *r=(HealReceipt){q->item_id_lo,q->item_id_hi,q->life,q->frame,q->slot,
        Player_GetMoreFlagsBit2(q->slot)?25:10,
        f->dmg.x1830_percent>0?MTB_HEAL_QUEUED:MTB_HEAL_FULL,
        f->dmg.x1830_percent>0};
    heal_next++;
    return r->result;
}
static uint32_t mtbheal_rgba(GXColor c) { return ((uint32_t)c.r)|((uint32_t)c.g<<8)|((uint32_t)c.b<<16)|((uint32_t)c.a<<24); }
int32_t mtbi_read_heal_state(int32_t slot,int32_t sub,MtbHealState* o)
{
    HSD_GObj* g; Fighter* f; ColorOverlay* c;
    if(s_state!=ST_FIGHTER) return MTB_E_STATE;
    g=sub?(HSD_GObj*)mtbn_partner(slot):Player_GetEntity(slot);
    if(!s_cfg[slot].used || !g || !g->user_data) return MTB_E_NO_FIGHTER;
    f=GET_FIGHTER(g); c=ftCo_800C0658(f);
    memset(o,0,sizeof *o);
    o->size=sizeof *o; o->version=MTB_HEAL_VERSION; o->frame=s_frame;
    o->slot=slot;o->sub=sub;o->life=heal_lives[slot].epoch;o->alive=mtbheal_live(g);
    o->uses_hp=Player_GetMoreFlagsBit2(slot)!=0;
    o->hp_max=o->uses_hp?Player_GetOtherStamina(slot):0;
    o->hp_left=o->uses_hp?Player_GetRemainingHPByIndex(slot,sub):0;
    o->pending=f->dmg.x18F0;
    o->colanim_id=c->x28_colanim.i;o->colanim_priority=c->x4_pri;o->colanim_timer=c->x0_timer;
    o->color_flags=(c->x7C_color_enable?1:0)|(c->x7C_flag2?2:0)|(c->x7C_light_enable?4:0);
    o->rgba=mtbheal_rgba(c->x2C_hex);o->light_rgba=mtbheal_rgba(c->x50_light_color);
    return MTB_OK;
}

uint32_t mtbx_heal_life(int slot) { return (slot>=0 && slot<MTB_MAX_SLOTS)?heal_lives[slot].epoch:0; }

/* v2.46 (agent:d2c-swallow; mtb.h block "d2c-swallow (v2.46)" 5): a heal with the host's amounts through the hearts' own
 * lane (the same receipts, checks, audio credits and Melee's gradual heal Fighter_8006CF5C in mtbheal_before_procs), for the
 * swallows of R15 (Kirby 15 HP / 10 %) and U05 (Yoshi 25 / 10). Human slots only (R29). */
uint32_t mtbx_contact_mask(void); /* mtb_hit.c: the human mask of mtb_set_contact_slots */
uint32_t mtbx_heal_custom_count(void) { return heal_custom_count; }
int32_t mtbi_queue_heal(const MtbHealRequest* q)
{
    unsigned i; Fighter* f; HealReceipt* r; int amount;
    if(q->size!=sizeof(MtbHealRequest) || q->version!=MTB_HEAL_REQ_VERSION || q->reserved!=0 ||
       q->amount_stamina<1 || q->amount_stamina>999 || q->amount_percent<1 || q->amount_percent>999 ||
       (q->source_type!=MTB_HEAL_SOURCE_KIRBY && q->source_type!=MTB_HEAL_SOURCE_YOSHI)) return MTB_E_HEAL;
    if(s_state!=ST_FIGHTER) return MTB_E_STATE;
    if(q->slot<0 || q->slot>=MTB_MAX_SLOTS) return MTB_E_SLOT;
    if(((mtbx_contact_mask()>>q->slot)&1u)==0) return MTB_E_GRAB_SLOT;
    if(!s_cfg[q->slot].used || !mtbheal_live(Player_GetEntity(q->slot))) return MTB_E_STATE;
    if(q->life!=heal_lives[q->slot].epoch) return MTB_E_STATE;
    for(i=0;i<MTB_HEAL_RECEIPTS;i++) {
        r=&heal_receipts[i];
        if((r->lo || r->hi) && r->lo==q->source_lo && r->hi==q->source_hi) {
            if(r->slot!=q->slot || r->life!=q->life) return MTB_E_STATE;
            return r->result>0?MTB_HEAL_DUPLICATE:r->result;
        }
    }
    if(q->frame!=s_frame) return MTB_E_STATE;
    r=&heal_receipts[heal_next%MTB_HEAL_RECEIPTS];
    if(r->queued) return -25; /* explicit receipt lane full; no mutation (as mtbi_queue_heart) */
    f=GET_FIGHTER(Player_GetEntity(q->slot));
    if(!isfinite(f->dmg.x1830_percent)) return MTB_E_STATE;
    amount=Player_GetMoreFlagsBit2(q->slot)?q->amount_stamina:q->amount_percent; /* the hearts: ?25:10 */
    *r=(HealReceipt){q->source_lo,q->source_hi,q->life,q->frame,q->slot,amount,
        f->dmg.x1830_percent>0?MTB_HEAL_QUEUED:MTB_HEAL_FULL,
        f->dmg.x1830_percent>0};
    heal_next++;
    heal_custom_count++;
    return r->result;
}
