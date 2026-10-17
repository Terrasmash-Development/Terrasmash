// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_coll.c -- MTB v2.7 collision (agent:w1-collision; MeleeTerraria docs/COLLISION_MELEE.md, "Implementacion").
 *
 *   mtbi_load_collision_ex   the caller's verts, lines AND joints -> a multi-joint MapCollData in this file's buffers,
 *                            checked whole before anything is written, then handed to mtb_core.c (mtbi_coll_commit),
 *                            which installs it exactly like mtb_load_collision does (mpLibLoad, record/replay).
 *   mtbi_coll_remap_save /   around every LIVE install (fighters exist), for both load calls: the line indices that
 *   mtbi_coll_remap_apply    fighters and items hold are saved with their geometry and carried to the new collision.
 *
 * Why joints: the ledge grab rejects a ledge only when its probes touch a line of ANOTHER joint (mpcoll.c 1266-1280,
 * mpJointFromLine); with the single joint of mtb_load_collision nothing ever occludes a grab.
 * Why the remap: a reload under live fighters renumbers lines. An index the game keeps (CollData.floor.index...) would
 * then name another line (the fighter is projected onto it: a jump) or one past line_count (mpLib_80054ED8 spins
 * forever, mplib.c 4554-4557).
 *
 * Attempt 4: the callback pass of mtbi_coll_remap_apply also covers a fighter in the air that rests on its floor line
 * (a ground action in the airborne stretch of its animation), see the comment there.
 *
 * The disc structs are big-endian in memory (DISC_STRUCT): every field is assigned one by one, as mtb_core.c does.
 * This object's .bss is renamed into the rollback sections by build.sh like mtb_core.c's: mtb_reset puts it back.
 */
#include <Runtime/platform.h>

#include <melee/ft/forward.h>
#include <melee/it/forward.h>

#include <melee/ft/fighter.h>
#include <melee/ft/inlines.h>
#include <melee/ft/types.h>
#include <melee/ft/kinds/ftCommon/forward.h>
#include <melee/ft/kinds/ftCommon/types.h>
#include <melee/it/inlines.h>
#include <melee/it/itCharItems.h>
#include <melee/it/types.h>
#include <melee/lb/types.h>
#include <melee/mp/forward.h>
#include <melee/mp/mplib.h>
#include <melee/mp/types.h>
#include <sysdolphin/baselib/gobj.h>
#include <sysdolphin/baselib/memory.h>

#include <math.h>
#include <stdint.h>
#include <string.h>

#define MTB_BUILD 1
#include "mtb_internal.h"

/* The buffers of mtb_load_collision_ex: allocated once (maximum sizes), overwritten in place by every later call. */
static MapCollData* x_cd;
static DiscVec2* x_v;
static MapLine* x_l;
static MapJoint* x_j;
static uint32_t x_loads;

static int kind_group(int32_t flags)
{
    switch (flags & 0xF) {
    case MTB_LINE_FLOOR: return MTB_GROUP_FLOOR;
    case MTB_LINE_CEILING: return MTB_GROUP_CEILING;
    case MTB_LINE_RIGHTWALL: return MTB_GROUP_RIGHTWALL;
    case MTB_LINE_LEFTWALL: return MTB_GROUP_LEFTWALL;
    default: return -1;
    }
}

/* Following link k (MTB_LINE_NEXT0 or MTB_LINE_PREV0) through lines of one kind must end. With injective links a walk
 * that comes back can only come back to a line of its own walk: stamp each walk and refuse a line stamped by it. */
static int links_acyclic(const int32_t* lines, int32_t nlines, int k, int32_t* stamp)
{
    int32_t i, j;
    for (i = 0; i < nlines; i++) {
        stamp[i] = -1;
    }
    for (i = 0; i < nlines; i++) {
        int32_t kind;
        if (stamp[i] != -1) {
            continue;
        }
        kind = lines[(size_t) i * MTB_LINE_INTS + MTB_LINE_FLAGS] & 0xF;
        j = i;
        while (j != -1 && stamp[j] == -1 && (lines[(size_t) j * MTB_LINE_INTS + MTB_LINE_FLAGS] & 0xF) == kind) {
            stamp[j] = i;
            j = lines[(size_t) j * MTB_LINE_INTS + k];
        }
        if (j != -1 && stamp[j] == i && (lines[(size_t) j * MTB_LINE_INTS + MTB_LINE_FLAGS] & 0xF) == kind) {
            return 0;
        }
    }
    return 1;
}

int32_t mtbi_load_collision_ex(const float* verts, int32_t nverts, const int32_t* lines, int32_t nlines,
                               const MtbCollJoint* joints, int32_t njoints, const int32_t* group_ranges)
{
    int16_t owner[MTB_MAX_LINES];
    int16_t vowner[MTB_MAX_VERTS];
    int32_t stamp[MTB_MAX_LINES];
    uint8_t hit_next[MTB_MAX_LINES], hit_prev[MTB_MAX_LINES];
    int32_t gstart[MTB_GROUP_COUNT], gend[MTB_GROUP_COUNT], gsum[MTB_GROUP_COUNT];
    int32_t i, j, g, live;

    if (mtbi_coll_state() == 0) {
        return MTB_E_STATE;
    }
    if (verts == NULL || lines == NULL || joints == NULL || nverts < 2 || nverts > MTB_MAX_VERTS || nlines < 1 ||
        nlines > MTB_MAX_LINES || njoints < 1 || njoints > MTB_MAX_JOINTS)
    {
        return MTB_E_ARG;
    }
    /* attempt 3: the room of the disabled copies (MTB_COLL_RESERVE_LINES) */
    if (nlines > MTB_MAX_LINES - MTB_COLL_RESERVE_LINES || nverts > MTB_MAX_VERTS - 2 * MTB_COLL_RESERVE_LINES) {
        return MTB_E_ARG;
    }
    for (i = 0; i < nverts; i++) {
        if (!isfinite(verts[2 * i]) || !isfinite(verts[2 * i + 1])) {
            return MTB_E_ARG;
        }
    }
    memset(hit_next, 0, (size_t) nlines);
    memset(hit_prev, 0, (size_t) nlines);
    for (i = 0; i < nlines; i++) {
        const int32_t* ln = lines + (size_t) i * MTB_LINE_INTS;
        if (ln[MTB_LINE_V0] < 0 || ln[MTB_LINE_V0] >= nverts || ln[MTB_LINE_V1] < 0 || ln[MTB_LINE_V1] >= nverts ||
            ln[MTB_LINE_V0] == ln[MTB_LINE_V1])
        {
            return MTB_E_ARG;
        }
        if (ln[MTB_LINE_PREV0] < -1 || ln[MTB_LINE_PREV0] >= nlines || ln[MTB_LINE_NEXT0] < -1 ||
            ln[MTB_LINE_NEXT0] >= nlines || ln[MTB_LINE_PREV1] != -1 || ln[MTB_LINE_NEXT1] != -1)
        {
            return MTB_E_ARG;
        }
        if ((ln[MTB_LINE_FLAGS] & ~(0xF | MTB_LINE_PLATFORM | MTB_LINE_LEDGE)) != 0 || kind_group(ln[MTB_LINE_FLAGS]) < 0 ||
            ln[MTB_LINE_MATERIAL] < 0 || ln[MTB_LINE_MATERIAL] > 0xFFFF)
        {
            return MTB_E_ARG;
        }
        if (ln[MTB_LINE_NEXT0] >= 0 && hit_next[ln[MTB_LINE_NEXT0]]++ != 0) {
            return MTB_E_ARG; /* two lines with the same next_id0 */
        }
        if (ln[MTB_LINE_PREV0] >= 0 && hit_prev[ln[MTB_LINE_PREV0]]++ != 0) {
            return MTB_E_ARG;
        }
    }
    if (!links_acyclic(lines, nlines, MTB_LINE_NEXT0, stamp) || !links_acyclic(lines, nlines, MTB_LINE_PREV0, stamp)) {
        return MTB_E_ARG;
    }

    for (i = 0; i < nlines; i++) {
        owner[i] = -1;
    }
    for (i = 0; i < nverts; i++) {
        vowner[i] = -1;
    }
    for (g = 0; g < MTB_GROUP_COUNT; g++) {
        gstart[g] = INT32_MAX;
        gend[g] = -1;
        gsum[g] = 0;
    }
    for (j = 0; j < njoints; j++) {
        const MtbCollJoint* jt = &joints[j];
        if (jt->reserved[0] != 0 || jt->reserved[1] != 0 || jt->vtx_start < 0 || jt->vtx_count < 0 ||
            jt->vtx_start > nverts - jt->vtx_count)
        {
            return MTB_E_ARG;
        }
        if (!isfinite(jt->left) || !isfinite(jt->bottom) || !isfinite(jt->right) || !isfinite(jt->top) ||
            !(jt->left <= jt->right) || !(jt->bottom <= jt->top))
        {
            return MTB_E_ARG;
        }
        for (i = jt->vtx_start; i < jt->vtx_start + jt->vtx_count; i++) {
            if (vowner[i] != -1) {
                return MTB_E_ARG; /* two joints claim one vertex */
            }
            vowner[i] = (int16_t) j;
        }
        for (g = 0; g < MTB_GROUP_COUNT; g++) {
            int32_t s = jt->line_start[g], c = jt->line_count[g];
            if (s < 0 || c < 0 || s > nlines - c || (g == MTB_GROUP_DYNAMIC && c != 0)) {
                return MTB_E_ARG;
            }
            if (c == 0) {
                continue;
            }
            if (s < gstart[g]) gstart[g] = s;
            if (s + c > gend[g]) gend[g] = s + c;
            gsum[g] += c;
            for (i = s; i < s + c; i++) {
                const int32_t* ln = lines + (size_t) i * MTB_LINE_INTS;
                int32_t k;
                if (owner[i] != -1 || kind_group(ln[MTB_LINE_FLAGS]) != g) {
                    return MTB_E_ARG; /* in two sub-ranges, or in the range of another kind */
                }
                owner[i] = (int16_t) j;
                for (k = MTB_LINE_V0; k <= MTB_LINE_V1; k++) {
                    int32_t v = ln[k];
                    float x = verts[2 * v], y = verts[2 * v + 1];
                    if (v < jt->vtx_start || v >= jt->vtx_start + jt->vtx_count) {
                        return MTB_E_ARG; /* a vertex outside its joint's range */
                    }
                    if (x < jt->left || x > jt->right || y < jt->bottom || y > jt->top) {
                        return MTB_E_ARG; /* a vertex outside its joint's box */
                    }
                }
            }
        }
    }
    for (i = 0; i < nlines; i++) {
        if (owner[i] == -1) {
            return MTB_E_ARG; /* a line in no joint */
        }
    }
    for (g = 0; g < MTB_GROUP_COUNT; g++) {
        if (gsum[g] == 0) {
            gstart[g] = 0;
            gend[g] = 0;
        } else if (gend[g] - gstart[g] != gsum[g]) {
            return MTB_E_ARG; /* the joints' sub-ranges of this group leave a gap */
        }
        if (group_ranges != NULL &&
            (group_ranges[2 * g + 1] != gsum[g] || (gsum[g] != 0 && group_ranges[2 * g] != gstart[g]) ||
             group_ranges[2 * g] < 0 || group_ranges[2 * g] > nlines))
        {
            return MTB_E_ARG; /* the global range is not the union of the joints' */
        }
    }

    if (x_cd == NULL) {
        size_t need = sizeof(MapCollData) + sizeof(DiscVec2) * MTB_MAX_VERTS + sizeof(MapLine) * MTB_MAX_LINES +
                      sizeof(MapJoint) * MTB_MAX_JOINTS + 4 * 32;
        if (mtbo_arena_free() < need) {
            return MTB_E_ARENA; /* checked before HSD_MemAlloc can panic: engine not faulted */
        }
        x_cd = HSD_MemAlloc(sizeof(MapCollData));
        x_v = HSD_MemAlloc(sizeof(DiscVec2) * MTB_MAX_VERTS);
        x_l = HSD_MemAlloc(sizeof(MapLine) * MTB_MAX_LINES);
        x_j = HSD_MemAlloc(sizeof(MapJoint) * MTB_MAX_JOINTS);
    }

    live = mtbi_coll_state() == 2;
    if (live) {
        mtbi_coll_remap_save();
    }
    for (i = 0; i < nverts; i++) {
        x_v[i].x = verts[2 * i];
        x_v[i].y = verts[2 * i + 1];
    }
    for (i = 0; i < nlines; i++) {
        const int32_t* ln = lines + (size_t) i * MTB_LINE_INTS;
        MapLine* d = &x_l[i];
        d->v0_idx = (u16) ln[MTB_LINE_V0];
        d->v1_idx = (u16) ln[MTB_LINE_V1];
        d->prev_id0 = (s16) ln[MTB_LINE_PREV0];
        d->next_id0 = (s16) ln[MTB_LINE_NEXT0];
        d->prev_id1 = -1;
        d->next_id1 = -1;
        d->hi_flags = (u16) ln[MTB_LINE_FLAGS];
        d->lo_flags = (u16) ln[MTB_LINE_MATERIAL];
    }
    for (j = 0; j < njoints; j++) {
        const MtbCollJoint* jt = &joints[j];
        MapJoint* d = &x_j[j];
        for (g = 0; g < MTB_GROUP_COUNT; g++) {
            d->ranges[g].start = (s16) (jt->line_count[g] != 0 ? jt->line_start[g] : 0);
            d->ranges[g].count = (s16) jt->line_count[g];
        }
        d->left_bound = jt->left;
        d->bottom_bound = jt->bottom;
        d->right_bound = jt->right;
        d->top_bound = jt->top;
        d->vtx_start = (s16) jt->vtx_start;
        d->vtx_count = (s16) jt->vtx_count;
    }
    for (g = 0; g < MTB_GROUP_COUNT; g++) {
        x_cd->ranges[g].start = (s16) gstart[g];
        x_cd->ranges[g].count = (s16) gsum[g];
    }
    DP_SET(x_cd->verts, x_v);
    x_cd->vert_count = nverts;
    DP_SET(x_cd->lines, x_l);
    x_cd->line_count = nlines;
    DP_SET(x_cd->joints, x_j);
    x_cd->joint_count = njoints;
    x_cd->x2C = 0;
    x_loads++;
    if (live) {
        mtbi_coll_add_ghosts(x_cd, x_v, x_l); /* attempt 2: disabled copies of the lines live indices name */
    }

    i = mtbi_coll_commit(x_cd, nlines, njoints);
    if (live) {
        mtbi_coll_remap_apply();
    }
    return i;
}

/* ---------------------------------------------------------------- the remap of live line indices
 *
 * Attempt 2 (docs/COLLISION_MELEE.md "Intento 2"): an index whose line is gone NEVER becomes -1. Melee keeps the
 * invariant "a fighter on the ground has a real line in floor.index": ftCommon_8007DD7C (ftcommon.c 757-777, the
 * push between fighters) calls mpLineGetNext(floor.index) of every grounded fighter without checking it, and
 * mpLineGetNext reads groundCollLine[id].x0 (mplib.c 1037-1056): -1 crashed with two fighters (VERIFY_collision_impl
 * 4.1). The vanished line is kept instead, as a DISABLED copy appended after the caller's lines ("ghost"): the state
 * Melee is in when a stage disables a line under a fighter. mpLib_80054ED8 then answers false, so the fighter's own
 * collision drops it to the air by the game's own per-action code on its next step, and any other reader still finds
 * a real MapLine (links -1, the old ends, the old lo_flags). Ghosts sit outside every group range: mpLibLoad gives them
 * no CollLine, the queries and islands never see them; mtbi_coll_remap_apply points their CollLine at their MapLine with
 * flags = kind and no LINE_FLAG_ENABLED.
 * Second net (fire tests, attempt 2): the installed line_count never shrinks during live play. A reload with fewer
 * lines is padded with disabled filler lines (two existing vertices, links -1, no kind) up to the count installed
 * before it. In Melee a stage never deletes a line, it disables it: an index the remap does not know (a field of an
 * item or a special move not listed below) can then never pass line_count, where mpLib_80054ED8 spins forever
 * (mplib.c 4554-4557); found with Link's arrows (itLinkarrow_UnkMotion4_Coll, linkarrow.xE4) before they were listed. */

#define REMAP_MAX 512
#define GHOST_MAX MTB_COLL_RESERVE_LINES
enum { REMAP_EXACT = 0, REMAP_FLOOR = 1 };

typedef struct RemapRef {
    int32_t* field;           /* the game's int that holds a line index */
    int32_t kind;             /* CollLine_* of the old line */
    int32_t mode;             /* REMAP_EXACT / REMAP_FLOOR */
    float x0, y0, x1, y1;     /* the old line's ends (CollVtx.pos, what the queries read) */
    float u0x, u0y, u1x, u1y; /* the same ends as MapCollData stores them (before Ground_801C0498's scale) */
    uint16_t lo_flags;        /* the old MapLine.lo_flags (PLATFORM / LEDGE / material) */
    float px;                 /* REMAP_FLOOR: the x the floor must cover (the ECB bottom) */
    int32_t ghost;            /* index of its disabled copy in the new collision, -1 if there was no room */
} RemapRef;

static RemapRef s_ref[REMAP_MAX];
static int32_t s_nref;
static int32_t s_ghost_line[GHOST_MAX];
static int32_t s_nghost;
static int32_t s_prev_count;   /* line_count installed before this reload */
static int32_t s_filler_from, s_filler_to;
static uint32_t s_remap_kept, s_remap_moved, s_remap_ghost, s_remap_lost;
static uint32_t s_ground_collided, s_ground_left;
static uint32_t s_air_collided, s_air_changed; /* attempt 4: the same for fighters in the air that rest on the floor */
#define DROP_MAX 16
/* attempt 3: fighters on the ground on an enabled floor when the reload began; attempt 4: and the ones in the air that
 * touch it (a ground action in the airborne stretch of its animation) */
static HSD_GObj* s_drop[DROP_MAX];
static int32_t s_ndrop;

/* An id that is a line of the installed collision and is enabled. mpLib_80054ED8 spins forever on an id past line_count
 * (mplib.c 4554-4557), and a fighter in the air keeps whatever floor.index it had when it left the ground. */
static int floor_enabled(int32_t id)
{
    MapCollData* cd = mpLib_8004D164();
    return cd != NULL && id >= 0 && id < cd->line_count && mpLib_80054ED8(id);
}

static void save_ref(int32_t* field, int32_t mode, float px)
{
    MapCollData* cd = mpLib_8004D164();
    CollLine* cl = mpGetGroundCollLine();
    CollVtx* vtx = mpGetGroundCollVtx();
    int32_t id = *field;
    RemapRef* r;
    DiscVec2* uv;
    if (id < 0) {
        return;
    }
    if (cd == NULL || cl == NULL || vtx == NULL || id >= cd->line_count || cl[id].x0 == NULL || s_nref >= REMAP_MAX) {
        *field = -1; /* not a line of the installed collision (cannot happen), or no room to carry it */
        s_remap_lost++;
        return;
    }
    uv = DP(DiscVec2, cd->verts);
    r = &s_ref[s_nref++];
    r->field = field;
    r->kind = (int32_t) (cl[id].flags & LINE_FLAG_KIND);
    r->mode = mode;
    r->x0 = vtx[cl[id].x0->v0_idx].pos.x;
    r->y0 = vtx[cl[id].x0->v0_idx].pos.y;
    r->x1 = vtx[cl[id].x0->v1_idx].pos.x;
    r->y1 = vtx[cl[id].x0->v1_idx].pos.y;
    r->u0x = uv[cl[id].x0->v0_idx].x;
    r->u0y = uv[cl[id].x0->v0_idx].y;
    r->u1x = uv[cl[id].x0->v1_idx].x;
    r->u1y = uv[cl[id].x0->v1_idx].y;
    r->lo_flags = cl[id].x0->lo_flags;
    r->px = px;
    r->ghost = -1;
}

static void save_coll(CollData* c)
{
    float bx = c->cur_pos.x + c->ecb.bottom.x;
    save_ref(&c->floor.index, REMAP_FLOOR, bx);
    save_ref(&c->floor_skip, REMAP_FLOOR, bx);
    save_ref(&c->left_facing_wall.index, REMAP_EXACT, 0);
    save_ref(&c->right_facing_wall.index, REMAP_EXACT, 0);
    save_ref(&c->ceiling.index, REMAP_EXACT, 0);
    save_ref(&c->ledge_id_left, REMAP_EXACT, 0);
    save_ref(&c->ledge_id_right, REMAP_EXACT, 0);
}

void mtbi_coll_remap_save(void)
{
    HSD_GObj* g;
    MapCollData* installed = mpLib_8004D164();
    s_nref = 0;
    s_nghost = 0;
    s_ndrop = 0;
    s_prev_count = installed != NULL ? installed->line_count : 0;
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_FIGHTER]; g != NULL; g = g->next) {
        Fighter* fp = GET_FIGHTER(g);
        if (fp == NULL) {
            continue;
        }
        if (!fp->is_sleeping && s_ndrop < DROP_MAX && floor_enabled(fp->coll_data.floor.index) &&
            (fp->ground_or_air == GA_Ground || (fp->coll_data.env_flags & Collide_FloorMask) != 0))
        {
            s_drop[s_ndrop++] = g; /* attempts 3 and 4: resting on an enabled floor line when the reload began */
        }
        save_coll(&fp->coll_data);
        save_ref(&fp->x213C, REMAP_EXACT, 0);
        if (fp->motion_id >= ftCo_MS_CliffCatch && fp->motion_id <= ftCo_MS_CliffJumpQuick2) {
            save_ref(&fp->mv.co.cliff.ledge_id, REMAP_EXACT, 0);
        } else if (fp->motion_id >= ftCo_MS_Bury && fp->motion_id <= ftCo_MS_BuryJump) {
            save_ref((int32_t*) &fp->mv.co.bury.x20, REMAP_FLOOR,
                     fp->coll_data.cur_pos.x + fp->coll_data.ecb.bottom.x);
        }
    }
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
        Item* ip = GET_ITEM(g);
        if (ip == NULL) {
            continue;
        }
        save_coll(&ip->x378_itemColl);
        /* the other line indices items keep (every mp* call on an item field in it/, read with grep):
         * xC30 (itgroundcoll.c, itmaplib.c, item.c, itwhitebea.c), the line an arrow or a needle is stuck in
         * (itlinkarrow.c 528-741, itseakneedlethrown.c 279-383) and Ho-Oh's (ithouou.c 399-400). */
        save_ref(&ip->xC30, REMAP_EXACT, 0);
        switch (ip->kind) {
        case It_Kind_Link_Arrow:
        case It_Kind_CLink_Arrow:
        case It_Kind_Kirby_LinkArrow:
        case It_Kind_Kirby_CLinkArrow:
            save_ref(&ip->xDD4_itemVar.linkarrow.xE4, REMAP_EXACT, 0);
            break;
        case It_Kind_Seak_NeedleThrow:
        case It_Kind_Kirby_SeakNeedleThrow:
            save_ref(&ip->xDD4_itemVar.seakneedlethrown.xDF4, REMAP_EXACT, 0);
            break;
        case It_PKind_Houou:
            save_ref(&ip->xDD4_itemVar.houou.timer, REMAP_EXACT, 0);
            break;
        default:
            break;
        }
    }
    /* The links of Link's hookshot, Samus' grapple, Sheik's chain, Ness' yo-yo and the Ice Climbers' string: GObj
     * class HSD_GOBJ_CLASS_ITEMLINK on p_link 10 (it/kinds/it*.c: GObj_Create(7, 0xA, 0)), each with its own CollData
     * and x1CC, the wall it hangs from (itsamusgrapple.c 1135-1138, read by itlinkhookshot.c 1091 / 1515). */
    for (g = HSD_GObjPLinkHead[0xA]; g != NULL; g = g->next) {
        ItemLink* lk = (ItemLink*) g->user_data;
        if (g->classifier != HSD_GOBJ_CLASS_ITEMLINK || lk == NULL) {
            continue;
        }
        save_coll(&lk->coll_data);
        save_ref(&lk->x1CC, REMAP_EXACT, 0);
    }
}

/* Called after the new lines are copied into cd and before mpLibLoad: one disabled copy of every line a saved index
 * names (deduplicated), appended after the caller's lines, with two vertices of its own. */
void mtbi_coll_add_ghosts(void* map_coll_data, void* verts, void* lines)
{
    MapCollData* cd = (MapCollData*) map_coll_data;
    DiscVec2* v = (DiscVec2*) verts;
    MapLine* l = (MapLine*) lines;
    int32_t i, k;
    s_nghost = 0;
    for (i = 0; i < s_nref; i++) {
        RemapRef* r = &s_ref[i];
        r->ghost = -1;
        for (k = 0; k < i; k++) {
            RemapRef* q = &s_ref[k];
            if (q->ghost >= 0 && q->kind == r->kind && q->lo_flags == r->lo_flags && q->u0x == r->u0x &&
                q->u0y == r->u0y && q->u1x == r->u1x && q->u1y == r->u1y)
            {
                r->ghost = q->ghost;
                break;
            }
        }
        if (r->ghost >= 0) {
            continue;
        }
        if (s_nghost >= GHOST_MAX || cd->line_count >= MTB_MAX_LINES || cd->vert_count > MTB_MAX_VERTS - 2) {
            continue; /* no room: this index will become -1 (the caller kept no reserve) */
        }
        {
            int32_t vi = cd->vert_count, li = cd->line_count;
            MapLine* d = &l[li];
            v[vi].x = r->u0x;
            v[vi].y = r->u0y;
            v[vi + 1].x = r->u1x;
            v[vi + 1].y = r->u1y;
            d->v0_idx = (u16) vi;
            d->v1_idx = (u16) (vi + 1);
            d->prev_id0 = -1;
            d->next_id0 = -1;
            d->prev_id1 = -1;
            d->next_id1 = -1;
            d->hi_flags = (u16) r->kind;
            d->lo_flags = r->lo_flags;
            cd->vert_count = vi + 2;
            cd->line_count = li + 1;
            s_ghost_line[s_nghost++] = li;
            r->ghost = li;
        }
    }
    /* never fewer lines than before: disabled fillers (see the top of this section) */
    s_filler_from = cd->line_count;
    while (cd->line_count < s_prev_count && cd->line_count < MTB_MAX_LINES) {
        MapLine* d = &l[cd->line_count];
        d->v0_idx = 0;
        d->v1_idx = 1;
        d->prev_id0 = -1;
        d->next_id0 = -1;
        d->prev_id1 = -1;
        d->next_id1 = -1;
        d->hi_flags = 0;
        d->lo_flags = 0;
        cd->line_count++;
    }
    s_filler_to = cd->line_count;
}

static int same_point(float ax, float ay, float bx, float by)
{
    return ax == bx && ay == by;
}

/* Distance of (x, y) from the infinite line through (ax, ay) -> (bx, by). */
static float line_dist(float ax, float ay, float bx, float by, float x, float y)
{
    float dx = bx - ax, dy = by - ay;
    float len = sqrtf(dx * dx + dy * dy);
    if (len <= 0.0F) {
        return F32_MAX;
    }
    return fabsf(dx * (y - ay) - dy * (x - ax)) / len;
}

static int usable(CollLine* cl, int32_t i, int32_t kind)
{
    return cl[i].x0 != NULL && (cl[i].flags & LINE_FLAG_ENABLED) && !(cl[i].flags & LINE_FLAG_EMPTY) &&
           (int32_t) (cl[i].flags & LINE_FLAG_KIND) == kind;
}

/* The line of the new collision that IS the old one: same kind and ends bit for bit; else, for a floor, the collinear
 * floor of the same kind under px (within the floor walkers' 0.1 u, mplib.c 1134 / 1152). Ghosts are disabled and
 * never match. -1 if none. */
static int32_t find_line(const RemapRef* r)
{
    MapCollData* cd = mpLib_8004D164();
    CollLine* cl = mpGetGroundCollLine();
    CollVtx* vtx = mpGetGroundCollVtx();
    int32_t i, n = cd != NULL ? cd->line_count : 0, best = -1;
    float best_out = 0.1F;
    for (i = 0; i < n; i++) {
        MapLine* ml = cl[i].x0;
        if (!usable(cl, i, r->kind)) {
            continue;
        }
        if (same_point(vtx[ml->v0_idx].pos.x, vtx[ml->v0_idx].pos.y, r->x0, r->y0) &&
            same_point(vtx[ml->v1_idx].pos.x, vtx[ml->v1_idx].pos.y, r->x1, r->y1))
        {
            return i;
        }
    }
    if (r->mode != REMAP_FLOOR) {
        return -1;
    }
    for (i = 0; i < n; i++) {
        MapLine* ml = cl[i].x0;
        float ax, ay, bx, by, out;
        if (!usable(cl, i, r->kind)) {
            continue;
        }
        ax = vtx[ml->v0_idx].pos.x;
        ay = vtx[ml->v0_idx].pos.y;
        bx = vtx[ml->v1_idx].pos.x;
        by = vtx[ml->v1_idx].pos.y;
        if (line_dist(r->x0, r->y0, r->x1, r->y1, ax, ay) > 0.01F ||
            line_dist(r->x0, r->y0, r->x1, r->y1, bx, by) > 0.01F)
        {
            continue; /* not on the old floor's line */
        }
        out = r->px < ax ? ax - r->px : r->px > bx ? r->px - bx : 0.0F;
        if (out < best_out) {
            best_out = out;
            best = i;
            if (out == 0.0F) {
                break;
            }
        }
    }
    return best;
}

static void fix_joint_ids(CollData* c, int32_t njoints)
{
    if (c->joint_id_skip >= njoints) {
        c->joint_id_skip = -1;
    }
    if (c->joint_id_only >= njoints) {
        c->joint_id_only = -1;
    }
}

void mtbi_coll_remap_apply(void)
{
    HSD_GObj* g;
    MapCollData* cd = mpLib_8004D164();
    CollLine* cl = mpGetGroundCollLine();
    MapLine* ml = cd != NULL ? DP(MapLine, cd->lines) : NULL;
    int32_t i, nj = cd != NULL ? cd->joint_count : 0;
    /* the ghosts: a real MapLine behind them, the kind bit, and NOT enabled */
    for (i = 0; i < s_nghost && ml != NULL; i++) {
        int32_t li = s_ghost_line[i];
        cl[li].x0 = ml + li;
        cl[li].flags = (u32) (ml[li].hi_flags & LINE_FLAG_KIND);
    }
    for (i = s_filler_from; i < s_filler_to && ml != NULL; i++) {
        cl[i].x0 = ml + i;
        cl[i].flags = 0; /* no kind, not enabled */
    }
    s_filler_from = s_filler_to = 0;
    for (i = 0; i < s_nref; i++) {
        RemapRef* r = &s_ref[i];
        int32_t old = *r->field;
        int32_t nw = find_line(r);
        if (nw < 0) {
            nw = r->ghost;
            if (nw >= 0) {
                s_remap_ghost++;
            } else {
                s_remap_lost++;
            }
        } else if (nw == old) {
            s_remap_kept++;
        } else {
            s_remap_moved++;
        }
        *r->field = nw;
    }
    s_nref = 0;
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_FIGHTER]; g != NULL; g = g->next) {
        Fighter* fp = GET_FIGHTER(g);
        if (fp != NULL) {
            fix_joint_ids(&fp->coll_data, nj);
        }
    }
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
        Item* ip = GET_ITEM(g);
        if (ip != NULL) {
            fix_joint_ids(&ip->x378_itemColl, nj);
        }
    }
    for (g = HSD_GObjPLinkHead[0xA]; g != NULL; g = g->next) {
        ItemLink* lk = (ItemLink*) g->user_data;
        if (g->classifier == HSD_GOBJ_CLASS_ITEMLINK && lk != NULL) {
            fix_joint_ids(&lk->coll_data, nj);
        }
    }
    /* Attempts 3 and 4. A fighter that rested on an enabled floor line when the reload began and whose floor line is no
     * longer enabled (its disabled copy, or -1 without room) runs its own collision callback now: the one
     * Fighter_procMap runs (fighter.c 2512-2513), i.e. the game's per-action answer to a lost floor (ft_80084104 ->
     * ftCo_Fall_Enter, ft_800841B8's air version of a special, ftCo_DownBound_Coll: ft_80082708 is false off the floor,
     * then ftCo_Fall_Enter...). Melee orders it the same way: a stage disables its lines from its gobj proc, s_link 4
     * (ground.c 953, Ground_801C1D38 -> xC_callback -> mpLib_80057BC0/800575B0), after Fighter_procInput (s_link 3) and
     * before Fighter_procMap (s_link 6) of the same frame (fighter.c 908-910), so the fighter's collision always sees the
     * lost floor before its next input. A host reload comes between two steps, after Fighter_procMap; without this, an
     * input that enters a ground action (ftCommon_8007D7FC -> 8007D6A4) asserts that the floor is enabled first
     * (ftcommon.c 576-579, MTB_E_PANIC: Samus, Link or Fox pressing B on the frame their block breaks,
     * VERIFY_collision_impl R3).
     * "Rested" (attempt 4) is the fighter on the ground (attempt 3) OR in the air with its last collision pass touching the
     * floor (Collide_FloorMask). The second kind is a ground action in the airborne stretch of its animation: a subaction
     * event "set airborne state" (ftAction_80071998, state 1 = ftCommon_8007D5D4) lifts the flag off the floor while the
     * action goes on, as in the down-bound bounce of Bowser or DK (DownBoundU/D); its collision callback keeps the
     * body on the floor line meanwhile. The end of the stretch is another event (state 0 = ftCommon_8007D7FC) or the end of
     * the animation (ftCo_80097E8C, ft_8008A348...), both run by Fighter_procAnim (s_link 1), i.e. BEFORE the collision
     * of the same step, and both assert that floor.index is enabled. A reload that takes the line during the stretch and
     * lands on the frame of that event stopped the engine (MTB_E_PANIC ftcommon.c:579, VERIFY_collision_impl att3
     * 3.3, seed 41 frame 473 / Bowser). The callback is the one the fighter would run the same frame in Melee: it either
     * finds the new geometry under the body (and sets floor.index to it) or ends the action with ftCo_Fall_Enter. A fighter
     * that is in the air without touching the floor is in a real air action: its floor.index is stale and no
     * action reads it, so it is left alone. */
    for (i = 0; i < s_ndrop; i++) {
        HSD_GObj* fg = s_drop[i];
        Fighter* fp = GET_FIGHTER(fg);
        int32_t was_ga, was_motion;
        if (fp == NULL || fp->is_sleeping || floor_enabled(fp->coll_data.floor.index)) {
            continue;
        }
        if (fp->coll_cb == NULL) {
            continue;
        }
        was_ga = fp->ground_or_air;
        was_motion = fp->motion_id;
        fp->coll_cb(fg);
        if (was_ga == GA_Ground) {
            s_ground_collided++;
            if (fp->ground_or_air == GA_Ground && !floor_enabled(fp->coll_data.floor.index)) {
                s_ground_left++;
                mtbg_log("[mtb] collision remap: fighter kind %d motion %d is still on the ground on a disabled floor\n",
                         (int) fp->kind, (int) fp->motion_id);
            }
        } else {
            s_air_collided++;
            if (fp->motion_id != was_motion) {
                s_air_changed++;
                mtbg_log("[mtb] collision remap: fighter kind %d in the air in motion %d lost its floor, now motion %d\n",
                         (int) fp->kind, (int) was_motion, (int) fp->motion_id);
            }
        }
    }
    s_ndrop = 0;
    mtbg_log("[mtb] collision remap: %u kept, %u moved, %u to a disabled copy, %u lost (totals); %d disabled copies\n",
             (unsigned) s_remap_kept, (unsigned) s_remap_moved, (unsigned) s_remap_ghost, (unsigned) s_remap_lost,
             (int) s_nghost);
}

/* ------------------------------------------------------- attempt 3: the cap of core/coll_src.py, the counters */

#define MTBX_SQUEEZE_CAP 64
static int32_t s_sq_max[3];
static uint32_t s_sq_capped[3];

/* Called by the patched copy of mpcoll.c (core/coll_src.py) at the end of each pass of the two fixed-point loops that
 * want another pass: records the deepest loop and stops one at MTBX_SQUEEZE_CAP passes, where the body keeps the
 * position of the last pass (the next frame starts from there, as from any other collision result). Melee's loops
 * settle in at most 3 more passes in the 29 recordings (bit-identical) and 4 in the fire tests; a body jammed in a tiny
 * tile hole oscillates forever (v2.5 too: COLLISION_MELEE.md "Intento 3"). The deepest loops are in
 * mtb_debug_collision_stats. */
int mtbx_squeeze_more(int site, int passes, const void* coll)
{
    if (site < 1 || site > 2) {
        site = 0;
    }
    if (passes > s_sq_max[site]) {
        s_sq_max[site] = passes;
    }
    if (passes >= MTBX_SQUEEZE_CAP) {
        const CollData* c = (const CollData*) coll;
        s_sq_capped[site]++;
        if ((s_sq_capped[site] & (s_sq_capped[site] - 1)) == 0 && c != NULL) { /* 1st, 2nd, 4th, 8th... */
            mtbg_log("[mtb] collision: the %s squeeze loop did not settle in %d passes (stop #%u) at (%.3f, %.3f), ECB "
                     "top %.3f bottom %.3f left %.3f right %.3f; the body stays where the last pass put it\n",
                     site == 1 ? "air" : "ground", passes, (unsigned) s_sq_capped[site], (double) c->cur_pos.x,
                     (double) c->cur_pos.y, (double) c->ecb.top.y, (double) c->ecb.bottom.y, (double) c->ecb.left.x,
                     (double) c->ecb.right.x);
        }
        return 0;
    }
    return 1;
}

int32_t mtbi_coll_stats(uint32_t* out, int32_t n)
{
    MapCollData* cd = mtbi_coll_state() == 2 ? mpLib_8004D164() : NULL;
    uint32_t v[MTB_CSTAT_COUNT];
    int32_t i;
    v[MTB_CSTAT_SQUEEZE_MAX_AIR] = (uint32_t) s_sq_max[1];
    v[MTB_CSTAT_SQUEEZE_MAX_GROUND] = (uint32_t) s_sq_max[2];
    v[MTB_CSTAT_SQUEEZE_CAPPED_AIR] = s_sq_capped[1];
    v[MTB_CSTAT_SQUEEZE_CAPPED_GROUND] = s_sq_capped[2];
    v[MTB_CSTAT_REMAP_KEPT] = s_remap_kept;
    v[MTB_CSTAT_REMAP_MOVED] = s_remap_moved;
    v[MTB_CSTAT_REMAP_DISABLED] = s_remap_ghost;
    v[MTB_CSTAT_REMAP_LOST] = s_remap_lost;
    v[MTB_CSTAT_GROUND_COLLIDED] = s_ground_collided;
    v[MTB_CSTAT_GROUND_LEFT] = s_ground_left;
    v[MTB_CSTAT_AIR_COLLIDED] = s_air_collided;
    v[MTB_CSTAT_AIR_CHANGED] = s_air_changed;
    v[MTB_CSTAT_LINES] = cd != NULL ? (uint32_t) cd->line_count : 0;
    v[MTB_CSTAT_COPIES] = (uint32_t) s_nghost;
    for (i = 0; i < n && i < MTB_CSTAT_COUNT; i++) {
        out[i] = v[i];
    }
    return MTB_CSTAT_COUNT;
}
