// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_modes.c -- damage modes, MTB v2.11 (agent:w1-modes; mtb.h "damage modes (v2.11)", MeleeTerraria
 * docs/DAMAGE_MODES.md). INCLUDED at the end of mtb_core.c: it uses that file's statics (s_state, s_cfg, s_smd) and
 * its own statics live in the same rollback sections, so mtb_reset forgets the rules like everything else.
 * Game side: called only inside the guard (mtb_guard.c). */

#include <melee/gm/gmstamina.h>
#include <melee/gm/gmmain_lib.h>
#include <melee/lb/lb_0219.h>
#include <melee/ft/ft_0D31.h>
#include <melee/ft/ftcolanim.h>
#include <melee/ft/ft_0C8C.h>
#include <melee/ft/ft_0D4D.h>

#ifdef MTB_MODESACC
/* core/game_fma.py tag modesacc: appended to copies of gm/gmstamina.c and gm/gm_1A3F.c (their statics). */
void mtbx_stamina_solo_start(void);
void mtbx_set_current_game_mode(u8 mode);
#endif

static MtbMatch s_mm;     /* the rules of the last mtb_set_match (valid when s_mm_set) */
static int s_mm_set;
static MtbTeams s_teams;
static int s_teams_set;

int32_t mtbi_set_teams(const MtbTeams* t)
{
    int i;
    if (s_state != ST_BOOTED) return MTB_E_STATE;
    if (t->size < sizeof *t || (t->enabled != 0 && t->enabled != 1) ||
        (t->friendly_fire != 0 && t->friendly_fire != 1)) return MTB_E_ARG;
    for (i = 0; i < MTB_MAX_SLOTS; i++)
        if (t->team[i] < 0 || t->team[i] > 2 || t->costume[i] < 0 || t->costume[i] > 5)
            return MTB_E_ARG;
    s_teams = *t;
    s_teams_set = 1;
    return MTB_OK;
}
static int32_t s_mm_end;  /* the end policy the creation installed: MTB_END_HOLD / MTB_END_RETAIL, 0 = none */
/* attempt 2: what a re-creation gives back to the slot (mtb_set_slot_carry); consumed by the creation, forgotten by mtb_reset */
static MtbSlotCarry s_carry[MTB_MAX_SLOTS];
static int s_carry_set[MTB_MAX_SLOTS];

/* v2.44 (agent:d2b-grabs, mtb_grab.c): are the last rules stamina rules? (the phantom wakes at 0 % there) */
int mtbm_stamina_rules(void)
{
    return s_mm_set && s_mm.rules_mode == MTB_RULES_STAMINA;
}

int32_t mtbi_set_match(const MtbMatch* m)
{
    MtbMatch c;
    if (s_state != ST_BOOTED) {
        return MTB_E_STATE;
    }
    if (m->size < MTB_MATCH_SIZE_V1) {
        return MTB_E_ARG;
    }
    memset(&c, 0, sizeof c);
    memcpy(&c, m, m->size >= sizeof c ? sizeof c : MTB_MATCH_SIZE_V1); /* never past the caller's size */
    if (m->size < sizeof c) {
        c.rules_mode = MTB_RULES_SMASH; /* the 16-byte prefix is a stock match */
    }
    if ((c.match_kind != 0 && c.match_kind != 1) || c.reserved2 != 0 ||
        (c.rules_mode != MTB_RULES_SMASH && c.rules_mode != MTB_RULES_STAMINA) ||
        c.end_policy < MTB_END_AUTO || c.end_policy > MTB_END_RETAIL)
    {
        return MTB_E_ARG;
    }
    if (c.rules_mode == MTB_RULES_STAMINA) {
        if (c.match_kind != 1 || c.start_hp < 0 || c.start_hp > 999) {
            return MTB_E_ARG;
        }
#ifndef MTB_MODESACC
        return MTB_E_UNSUPPORTED;
#endif
    } else if ((c.match_kind == 1 && c.stocks < 1) || c.stocks < 0 || c.stocks > 99 || c.time_limit_s < 0 || c.time_limit_s > 359999) {
        return MTB_E_ARG;
    }
    c.size = (uint32_t) sizeof c;
    s_mm = c;
    s_mm_set = 1;
    return MTB_OK;
}

int32_t mtbi_set_slot_carry(int32_t slot, const MtbSlotCarry* c)
{
    MtbSlotCarry t;
    if (s_state != ST_BOOTED) {
        return MTB_E_STATE;
    }
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (c->size < sizeof t || !s_cfg[slot].used) {
        return MTB_E_ARG;
    }
    memcpy(&t, c, sizeof t); /* never past the caller's size: 32 is the whole struct */
    if (t.stocks < 0 || t.stocks > 99 || t.state < MTB_PS_ALIVE || t.state > MTB_PS_ELIMINATED ||
        (t.stamina_dead != 0 && t.stamina_dead != 1) || !isfinite(t.percent) || t.percent < 0.0F || t.percent > 999.0F ||
        !isfinite(t.sub_percent) || t.sub_percent < -1.0F || t.sub_percent > 999.0F || t.sub_state < -1 ||
        t.sub_state > 1 || t.reserved != 0)
    {
        return MTB_E_ARG;
    }
    if (t.sub_percent < 0.0F) {
        t.sub_percent = -1.0F; /* any negative means none */
    }
    s_carry[slot] = t;
    s_carry_set[slot] = 1;
    return MTB_OK;
}

/* attempt 2: the helpers of the carry and of the respawns. */
static HSD_GObj* mtbm_sub_gobj(int slot)
{
    return s_cfg[slot].ckind == CKind_PopoNana ? Player_GetEntityAtIndex(slot, 1) : NULL;
}

/* The death cleanup every Dead* state starts with, then Sleep (ftcolanim.c ftCo_800BFD04). Not twice. */
static void mtbm_sleep(HSD_GObj* g)
{
    if (g != NULL && !GET_FIGHTER(g)->is_sleeping) {
        ftCo_800D331C(g);
        ftCo_800BFD04(g);
    }
}

/* The tail of what fn_8016719C does at a respawn point, with the caller's position (mtb_respawn_percent). */
static void mtbm_rebirth_at(int slot, float x, float y, float facing)
{
    Vec3 p;
    p.x = x;
    p.y = y;
    p.z = 0.0F;
    Player_SetSpawnPlatformPos(slot, &p);
    Player_80032768(slot, &p);
    Player_SetFacingDirection(slot, facing);
    Player_SetHUDDamage(slot, 0);
    Player_80032070(slot, 0);
    Player_SetHUDDamage(slot, 0);
}

/* mtbi_create_all, before fn_8016DCC0: the carry's integers into the match data. `damage` (not `damage1`) so that the
 * respawn of a later KO (fn_8016719C: Player_SetHPByIndex(.., fighters[slot].x6 = damage1)) still brings 0. */
static void mtbm_carry_before(void)
{
    int i;
    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        if (!s_cfg[i].used || !s_carry_set[i]) {
            continue;
        }
        s_smd.players[i].damage = (u16) (int) s_carry[i].percent;
        if (s_mm_set && s_mm.match_kind == 1 && s_mm.rules_mode == MTB_RULES_SMASH) {
            s_smd.players[i].stocks = (s8) s_carry[i].stocks;
        }
        mtbg_log("[mtb] create: carry slot %d: %d stock(s), %.4f %%, state %d\n", i, (int) s_carry[i].stocks,
                 (double) s_carry[i].percent, (int) s_carry[i].state);
    }
}

/* mtbi_create_all, after rules.on_match_start (fn_801B9850 would clear the stamina eliminated flags): the carry's floats
 * and states, with the game's own functions. */
static void mtbm_carry_after(void)
{
    int slot;
    for (slot = 0; slot < MTB_MAX_SLOTS; slot++) {
        const MtbSlotCarry* c = &s_carry[slot];
        HSD_GObj* g;
        HSD_GObj* n;
        if (!s_cfg[slot].used || !s_carry_set[slot] || (g = Player_GetEntity(slot)) == NULL) {
            continue;
        }
        n = mtbm_sub_gobj(slot);
        GET_FIGHTER(g)->dmg.x1830_percent = c->percent;
        if (n != NULL && c->sub_percent >= 0.0F) {
            GET_FIGHTER(n)->dmg.x1830_percent = c->sub_percent;
            Player_SetHPByIndex(slot, 1, (s32) c->sub_percent);
        }
        if (c->state == MTB_PS_DEAD || c->state == MTB_PS_REBIRTH) {
            mtbm_sleep(g);
            mtbm_sleep(n); /* asleep with the main fighter: the respawn wakes her (Player_80032070) */
            if (s_npts > 0) {
                fn_8016719C(slot, 0); /* the game's respawn: the stage points 4..7, percent x6 = 0 */
            } else {
                mtbm_rebirth_at(slot, s_cfg[slot].x, s_cfg[slot].y,
                                s_cfg[slot].facing != 0.0F ? s_cfg[slot].facing : Player_GetFacingDirection(slot));
            }
        } else if (c->state == MTB_PS_ELIMINATED && c->stamina_dead) {
            s32 hp = Player_GetOtherStamina(slot);
            if (Player_GetDamage(slot) < hp) { /* the rules changed under the KO: the HP is 0 again */
                Player_SetHPByIndex(slot, 0, hp);
                if (GET_FIGHTER(g)->dmg.x1830_percent < (float) hp) {
                    GET_FIGHTER(g)->dmg.x1830_percent = (float) hp;
                }
            }
            if (ftCo_800C8C84(g)) { /* Fighter_TakeDamage's check: fn_800C8E74 marks the KO (kb_applied is 0 now) ... */
                ftCo_800C8D00(g);   /* ... and ftCo_800C8D00 does it: stamina_dead, gm_80167470, the collapse */
            } else {
                mtbg_log("[mtb] create: carry slot %d: the stamina KO could not be restored (not a stamina slot?)\n", slot);
            }
        } else if (c->state == MTB_PS_ELIMINATED) {
            mtbm_sleep(g); /* a stock match with 0 stocks: it stays out, as after the last death */
            mtbm_sleep(n);
        } else if (n != NULL && c->sub_state == 1) {
            mtbm_sleep(n);
        }
    }
}

/* mtbi_create_all, right before fn_8016DCC0(&s_smd): the rules into the match data (gm_801B931C's order: rules, then
 * the players), only for the configured slots. */
static void mtbm_rules_before_players(void)
{
    struct StartMeleeRules* r = &s_smd.rules;
    int i, n = 0;
    s_mm_end = 0;
    if (!s_mm_set) {
        return;
    }
    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        n += s_cfg[i].used ? 1 : 0;
    }
    r->match_kind = s_mm.match_kind;
    if (s_mm.rules_mode == MTB_RULES_STAMINA) {
#ifdef MTB_MODESACC
        int32_t hp = s_mm.start_hp != 0 ? s_mm.start_hp : MTB_STAMINA_HP_DEFAULT;
        r->x2_5 = false;
        r->timer_enabled = false;
        r->x3_0 = false;
        s_mm_end = s_mm.end_policy != MTB_END_AUTO ? s_mm.end_policy : (n == 1 ? MTB_END_HOLD : MTB_END_RETAIL);
        r->on_match_start = s_mm_end == MTB_END_HOLD ? mtbx_stamina_solo_start : fn_801B9850;
        for (i = 0; i < MTB_MAX_SLOTS; i++) {
            if (s_cfg[i].used) {
                s_smd.players[i].xC_b7 = true;
                s_smd.players[i].stocks = 1;
                s_smd.players[i].hp = (u16) hp;
            }
        }
        /* The game's stamina scene runs as GM_STAMINA_VS; restored by mtb_reset (the state machine is rollback data). */
        mtbx_set_current_game_mode(GM_STAMINA_VS);
        mtbg_log("[mtb] create: stamina rules, %d slot(s), %d HP, end policy %s\n", n, (int) hp,
                 s_mm_end == MTB_END_HOLD ? "hold" : "fn_801B9850");
#endif
    } else {
        r->is_stock = s_mm.match_kind == 1; /* gmVsMelee_EnterVs sets it for every stock match (read only by the HUD) */
        r->timer_enabled = s_mm.time_limit_s != 0;
        if (s_mm.time_limit_s != 0) {
            r->timer_enabled = true;
            r->time_limit = (u32) s_mm.time_limit_s;
        }
        for (i = 0; i < MTB_MAX_SLOTS; i++) {
            if (s_cfg[i].used) {
                s_smd.players[i].stocks = (s8) s_mm.stocks;
            }
        }
        mtbg_log("[mtb] create: stock rules, %d slot(s), %d stock(s), timer %d s\n", n, (int) s_mm.stocks,
                 (int) s_mm.time_limit_s);
    }
}

static void mtbm_before_players(void)
{
    int i;
    mtbm_rules_before_players();
    if (s_teams_set) {
        s_smd.rules.is_teams = s_teams.enabled;
        s_smd.rules.friendly_fire = s_teams.friendly_fire;
        for (i = 0; i < MTB_MAX_SLOTS; i++) {
            if (s_cfg[i].used) {
                s_smd.players[i].team = s_teams.team[i];
                s_smd.players[i].color = s_teams.costume[i];
            }
        }
        /* The stamina proc reads this saved setup instead of controller.start. */
        gmMainLib_804D3EE0->modes.table[GmVsMode_Stamina].start.rules.is_teams = s_teams.enabled;
    }
    mtbm_carry_before();
}

/* mtbi_create_all, where fn_8016E730 calls rules.on_match_start: after the fighters, the stage and the crowd. Right
 * before it fn_8016E730 runs lbBgFlash_Init(0xFF) (the background flash: LbBf.dat, its GObj and overlay camera; drawing
 * only), which the v2.5 creation omitted. lbBgFlash_80021C48 dereferences that GObj, and the game calls it at the KO at 0
 * (ft_0C8C.c fn_800C8_inline) and at EVERY launch with kb_applied > 160 (ftCo_Damage.c ftCo_8008DB10, ftCommonData
 * x178..x188): a v2.5 match crashed (MTB_E_CRASH, reading 0x48) at the first such hit, ~100 % with a forward smash
 * (mdh.exe strong_default). So it runs in EVERY creation, with or without mtb_set_match (the 29 recordings stay
 * bit-identical: drawing state only); -DMTB_BGFLASH_ALWAYS=0 keeps the v2.5 creation (then only matches made through
 * mtb_set_match get it). */
#ifndef MTB_BGFLASH_ALWAYS
#define MTB_BGFLASH_ALWAYS 1
#endif
static void mtbm_match_start(void)
{
    if (MTB_BGFLASH_ALWAYS || s_mm_set) {
        lbBgFlash_Init(0xFF);
    }
    if (s_mm_set && s_smd.rules.on_match_start != NULL) {
        s_smd.rules.on_match_start();
    }
    mtbm_carry_after();
}

int32_t mtbi_read_slot_match(int32_t slot, MtbSlotMatch* o)
{
    MtbSlotMatch t;
    uint32_t n = o->size >= sizeof t ? (uint32_t) sizeof t : o->size >= 40 ? 40u : MTB_MATCH_SIZE_V1;
    HSD_GObj* sub;
    HSD_GObj* gobj;
    Fighter* fp = NULL;
    int stock_match, ms;

    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    if (!s_cfg[slot].used) {
        return MTB_E_NO_FIGHTER;
    }
    memset(&t, 0, sizeof t);
    t.size = n;
    t.stocks_left = Player_GetStocks(slot);
    t.flags_b2 = Player_GetMoreFlagsBit2(slot) ? 1 : 0;
    t.hp_left = t.flags_b2 ? Player_GetRemainingHP(slot) : -1;
    t.hp_max = t.flags_b2 ? Player_GetOtherStamina(slot) : 0;
    t.damage_int = Player_GetDamage(slot);
    t.match_over = gmVs_GetSceneState()->terminate_match != 0 ? 1 : 0;
    if (s_teams_set && s_teams.enabled && s_mm_set && s_mm.rules_mode == MTB_RULES_SMASH &&
        s_mm.match_kind == 1 && gm_GetTeamBattleOutcome() == OUTCOME_TEAM_ELIMINATION)
        t.match_over = 1;
    gobj = Player_GetEntity(slot);
    if (gobj != NULL) {
        fp = GET_FIGHTER(gobj);
        t.stamina_dead = fp->stamina_dead ? 1 : 0;
    }
    stock_match = gm_8016B094(); /* match_kind == 1: the game spends stocks (ftCo_800D34E0) */
    ms = fp != NULL ? (int) fp->motion_id : ftCo_MS_Sleep;
    if (t.flags_b2 && t.stamina_dead) {
        t.player_state = MTB_PS_ELIMINATED;
    } else if (ms >= ftCo_MS_DeadDown && ms <= ftCo_MS_Sleep) {
        t.player_state = stock_match && t.stocks_left <= 0 ? MTB_PS_ELIMINATED : MTB_PS_DEAD;
    } else if (ms == ftCo_MS_Rebirth || ms == ftCo_MS_RebirthWait) {
        t.player_state = MTB_PS_REBIRTH;
    } else {
        t.player_state = MTB_PS_ALIVE;
    }
    sub = mtbm_sub_gobj(slot);
    if (sub != NULL) {
        Fighter* sf = GET_FIGHTER(sub);
        t.sub_exists = 1;
        t.sub_asleep = sf->is_sleeping ? 1 : 0;
        t.sub_stamina_dead = sf->stamina_dead ? 1 : 0;
        t.sub_percent = sf->dmg.x1830_percent;
        t.sub_hitlag = sf->dmg.x195c_hitlag_frames;
    }
    memcpy(o, &t, n);
    return MTB_OK;
}

/* mtb_respawn_percent (the PercentKO mode's next life, docs/DAMAGE_MODES.md section 8): the host ended the life when the
 * float crossed its threshold. The blast-zone KO's own sequence without the blast zone and without the stock: the death
 * cleanup every Dead* state starts with (ft_0D31.c ftCo_800D331C: grab released, held item dropped, the fighter's death
 * callbacks, metal off), the Sleep state (ftcolanim.c ftCo_800BFD04), then what fn_8016719C does at a respawn point:
 * spawn-platform position, position, facing, the integer damage to 0 (Fighter_Spawn copies it into the float,
 * fighter.c Fighter_UnkInitReset_80067C98) and Player_80032070 -> ftCo_800D4FF4 (Fighter_Spawn and the Rebirth platform).
 * No Player_LoseStock, no points, no blast zones. A last Player_SetHUDDamage(slot, 0) writes the float through
 * ftLib_SetPercent on the respawned fighter. */
int32_t mtbi_respawn_percent(int32_t slot, float x, float y, float facing);

int32_t mtbi_respawn_percent_ex(int32_t slot, int32_t which, float x, float y, float facing)
{
    HSD_GObj* n;
    Fighter* nf;
    Vec3 p;
    if (which == 0) {
        return mtbi_respawn_percent(slot, x, y, facing);
    }
    if (which != 1) {
        return MTB_E_ARG;
    }
    if (s_state != ST_FIGHTER || !s_cfg[slot].used || Player_GetEntity(slot) == NULL ||
        (n = mtbm_sub_gobj(slot)) == NULL)
    {
        return MTB_E_STATE;
    }
    if (!finite2(x, y) || (facing != 1.0F && facing != -1.0F)) {
        return MTB_E_ARG;
    }
    /* Her own KO and next life; the main fighter is not touched. The platform position and the facing are the slot's (shared
     * with the main fighter, who has no use for them while he plays). */
    mtbm_sleep(n);
    p.x = x;
    p.y = y;
    p.z = 0.0F;
    Player_SetSpawnPlatformPos(slot, &p);
    Player_80032768(slot, &p);
    Player_SetFacingDirection(slot, facing);
    Player_SetHPByIndex(slot, 1, 0);
    ftCo_800D4FF4(n); /* what Player_80032070 does for a sleeping Nana: Fighter_Spawn and the Rebirth platform */
    nf = GET_FIGHTER(n);
    nf->dmg.x1830_percent = 0.0F; /* Fighter_Spawn copied the MAIN fighter's integer into it */
    Player_SetHPByIndex(slot, 1, 0);
    mtbg_log("[mtb] respawn_percent_ex: slot %d second fighter at (%.4f, %.4f) facing %+.0f\n", (int) slot, x, y, facing);
    return MTB_OK;
}

int32_t mtbi_respawn_percent(int32_t slot, float x, float y, float facing)
{
    HSD_GObj* g;
    Vec3 p;
    if (s_state != ST_FIGHTER || !s_cfg[slot].used || (g = Player_GetEntity(slot)) == NULL) {
        return MTB_E_STATE;
    }
    if (!finite2(x, y) || (facing != 1.0F && facing != -1.0F)) {
        return MTB_E_ARG;
    }
    /* Stock rules spend stocks. stocks <= 0 is elimination: do not rebirth it.
     * Stamina sets a stock of 1 and does not take it on KO, so this does not block a stamina life.
     * A WOF death applied on frame F is not undone while the engine is still on F+1.
     * Both refusals return before any mutation, forget, or life bump. */
    if (gm_8016B094() && Player_GetStocks(slot) <= 0) {
        return MTB_E_STATE;
    }
    if (mtbw_block_same_step_respawn(slot)) {
        return MTB_E_STATE;
    }
    /* Union: a refused respawn returned above, so this forget cannot clear a rejected victim. */
    mtbheal_forget_slot(slot);
    ftCo_800D331C(g);
    ftCo_800BFD04(g);
    p.x = x;
    p.y = y;
    p.z = 0.0F;
    Player_SetSpawnPlatformPos(slot, &p);
    Player_80032768(slot, &p);
    Player_SetFacingDirection(slot, facing);
    Player_SetHUDDamage(slot, 0);
    Player_80032070(slot, 0);
    Player_SetHUDDamage(slot, 0);
    mtbw_forget_slot(slot);
    mtbg_log("[mtb] respawn_percent: slot %d at (%.4f, %.4f) facing %+.0f\n", (int) slot, x, y, facing);
    return MTB_OK;
}

/* Host heart pickup: the same percent + player damage synchronization as Ness's PSI Magnet
 * (ftnessspeciallw.c ftNs_AbsorbThink_DecideAction). Keep fractional damage. */
int32_t mtbi_collect_heart(int32_t slot)
{
    HSD_GObj* g;
    Fighter* fp;
    float amount;
    if (s_state != ST_FIGHTER) return MTB_E_STATE;
    if (!s_cfg[slot].used || (g = Player_GetEntity(slot)) == NULL) return MTB_E_NO_FIGHTER;
    fp = GET_FIGHTER(g);
    if (fp->stamina_dead || fp->is_sleeping ||
        (fp->motion_id >= ftCo_MS_DeadDown && fp->motion_id <= ftCo_MS_RebirthWait)) return MTB_E_STATE;
    amount = Player_GetMoreFlagsBit2(slot) ? 25.0F : 10.0F;
    if (!isfinite(fp->dmg.x1830_percent)) return MTB_E_STATE;
    if (fp->dmg.x1830_percent <= 0.0F) return 0;
    fp->dmg.x1830_percent = fmaxf(0.0F, fp->dmg.x1830_percent - amount);
    Player_SetHPByIndex(slot, 0, (s32) fp->dmg.x1830_percent);
    return 1;
}
