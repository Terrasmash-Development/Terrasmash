// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_grapple.c -- MTB v2.19 (agent:grapple-links; mtb.h block "accessory and chain links (v2.19)"; MeleeTerraria
 * docs/ARTICLES_MODELS.md "Rayo de agarre completo"): the poses of two kinds of joint trees that Melee draws with a
 * fighter or an item but that are neither (so mtb_read_pose / mtb_read_item_pose never see them):
 *
 *  - the fighter ACCESSORY, fp->x20A0_accessory (ftCommon_SetAccessory -> HSD_JObjLoadJoint). Samus's throws load her
 *    grapple beam there (ftSs_Init_CreateThrowGrappleBeam: x48_items[4]->x0_joint of PlSs.dat, 186 joints, animated
 *    by beam->x4_anim_joints[motion - ThrowF] and attached to FtPart_ThrowN by lb_8000C2F8's two robj constraints).
 *    Others: Yoshi's egg around a victim (ftCo_YoshiEgg), Kirby's star (ftCo_ThrownKirby), some Kirby copies.
 *    ftDrawCommon draws it (HSD_JObjDispAll(fp->x20A0_accessory)) whenever fp->x21FC_flag.b7, even when the fighter
 *    itself is invisible.
 *  - the LINKS of the chain items: ItemLink records (it/itCharItems.h), each with a GObj of its own (GObj_Create(7, 0xA,
 *    0), not in the item p_link that mtb_read_items walks) whose hsd_obj is a small JObj tree loaded from a joint
 *    pointer of the article's special attributes. Render callback it_802A24A0 (drawn only while link->x2C_b0) or
 *    HSD_GObj_JObjCallback (always). Kinds: Samus's grapple beam (It_Kind_Samus_GBeam, offsets 0x64/0x68/0x6C, tail
 *    0x70), Link's and Young Link's hookshot (0x54/0x58, tail 0x5C), Sheik's chain (0x64/0x68), Ness's yo-yo (string
 *    0x50, yo-yo 0x54), the Ice Climbers' belay string (0x24/0x28).
 *
 * Both are read by pp_read_pose (mtb_core.c, the pure replay of pose v1.1) with two new sources; this file only says
 * which tree, which model and whether the game draws it. The model is identified the way mtb_fx.c identifies effect
 * models: the first PObj display list of the live tree is the pointer into the file that HSD_JObjLoadJoint kept
 * (pobj.c: pobj->display = DP(u8, desc->display)), compared with the candidate HSD_Joint descriptors' own.
 *
 * #included at the END of mtb_core.c (after mtb_fx.c, whose fx_first_display_* it uses). PURE: nothing of the game is
 * written, nothing is allocated; the only state is the link index of the read in progress (s_gl, section .mtbpz like
 * s_pp: outside the rollback sections), set and cleared inside one guarded call. */

#include <melee/ft/kinds/ftSamus/types.h>
#include <melee/it/itCharItems.h>
#include <melee/it/itYoyo.h>
#include <melee/it/kinds/itlinkhookshot.h>

typedef struct GlPrivate {
    int32_t link;       /* the link index of the read in progress (mtbi_read_link_pose), -1 otherwise */
    int32_t art_offset; /* outputs of mtbgl_resolve for pp_read_pose's header */
    int32_t link_index;
    int32_t n_links;
    uint32_t link_flags;
} GlPrivate;
static GlPrivate s_gl __attribute__((section(".mtbpz"))); /* zero-filled like s_pp; link is set before every use */

#define GL_MAXLINKS 512

/* The item of uid (the p_link mtb_read_items walks), or NULL. */
static Item* mtbgl_item(uint32_t uid, HSD_GObj** gobj_out)
{
    HSD_GObj* g;
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
        Item* ip = g->user_data;
        if (ip != NULL && (uint32_t) ip->x1C == uid) {
            if (gobj_out != NULL) {
                *gobj_out = g;
            }
            return ip;
        }
    }
    return NULL;
}

/* One ItemLink of the item's chain (the kinds' own item vars), or NULL for a kind without links. */
static ItemLink* mtbgl_any_link(const Item* ip)
{
    switch (ip->kind) {
    case It_Kind_Samus_GBeam:
        return ip->xDD4_itemVar.samusgrapple.x4 != NULL ? ip->xDD4_itemVar.samusgrapple.x4 : ip->xDD4_itemVar.samusgrapple.x0;
    case It_Kind_Link_HShot:
    case It_Kind_CLink_HShot:
        return ip->xDD4_itemVar.linkhookshot.x4 != NULL ? ip->xDD4_itemVar.linkhookshot.x4 : ip->xDD4_itemVar.linkhookshot.x0;
    case It_Kind_Seak_Chain:
        return ip->xDD4_itemVar.seakchain.x0 != NULL ? ip->xDD4_itemVar.seakchain.x0 : ip->xDD4_itemVar.seakchain.x4;
    case It_Kind_Ness_Yoyo:
        return ip->xDD4_itemVar.nessyoyo.x8 != NULL ? ip->xDD4_itemVar.nessyoyo.x8 : ip->xDD4_itemVar.nessyoyo.xC;
    case It_Kind_IceClimber_GumStrings:
        return ip->xDD4_itemVar.climbersstring.x4 != NULL ? ip->xDD4_itemVar.climbersstring.x4 : ip->xDD4_itemVar.climbersstring.x8;
    default:
        return NULL;
    }
}

/* The chain in creation order: index 0 is the link with next == NULL (the first one the item made: link_idx 0 of
 * it_802B75FC / it_802A2568...), then ->prev up to the one with prev == NULL (the tail). Every record is checked
 * readable before it is followed; a loop or more than cap links ends the walk. Returns the count. */
static int mtbgl_chain(const Item* ip, ItemLink** out, int cap)
{
    ItemLink* l = mtbgl_any_link(ip);
    int n = 0, guard = 0;
    if (l == NULL || !mtbg_readable(l, sizeof *l)) {
        return 0;
    }
    while (l->next != NULL && guard++ < GL_MAXLINKS) {
        if (!mtbg_readable(l->next, sizeof *l->next)) {
            return 0;
        }
        l = l->next;
    }
    while (l != NULL && n < cap) {
        int k;
        if (!mtbg_readable(l, sizeof *l)) {
            break;
        }
        for (k = 0; k < n; k++) {
            if (out[k] == l) {
                return n; /* a loop */
            }
        }
        out[n++] = l;
        l = l->prev;
    }
    return n;
}

/* The candidate joint pointers of a chain kind's special attributes: offsets[] and descriptors[], in offset order. */
static int mtbgl_candidates(const Item* ip, int32_t* off, const HSD_Joint** jd)
{
    const void* sa;
    int n = 0;
    if (ip->xC4_article_data == NULL) {
        return 0;
    }
    sa = DP(void, ip->xC4_article_data->x4_specialAttributes);
    if (sa == NULL) {
        return 0;
    }
#define GL_CAND(T, field, o)                                                                  \
    do {                                                                                      \
        const T* a_ = (const T*) sa;                                                          \
        if (mtbg_readable(a_, (size_t) (o) + 4)) { /* no address of a disc field */ \
            off[n] = (o);                                                                     \
            jd[n] = DP(HSD_Joint, a_->field);                                                 \
            n++;                                                                              \
        }                                                                                     \
    } while (0)
    switch (ip->kind) {
    case It_Kind_Samus_GBeam:
        GL_CAND(itSamusGrappleAttributes, x64, 0x64);
        GL_CAND(itSamusGrappleAttributes, x68, 0x68);
        GL_CAND(itSamusGrappleAttributes, x6C, 0x6C);
        GL_CAND(itSamusGrappleAttributes, x70, 0x70);
        break;
    case It_Kind_Link_HShot:
    case It_Kind_CLink_HShot:
        GL_CAND(itLinkHookshotAttributes, x54, 0x54);
        GL_CAND(itLinkHookshotAttributes, x58, 0x58);
        GL_CAND(itLinkHookshotAttributes, x5C, 0x5C);
        break;
    case It_Kind_Seak_Chain:
        GL_CAND(itSeakChain_Attrs, x64_joint, 0x64);
        GL_CAND(itSeakChain_Attrs, x68_joint, 0x68);
        break;
    case It_Kind_Ness_Yoyo:
        GL_CAND(itYoyoAttributes, x50_string_joint, 0x50);
        GL_CAND(itYoyoAttributes, x54_yoyo_joint, 0x54);
        break;
    case It_Kind_IceClimber_GumStrings:
        GL_CAND(itClimbersStringAttributes, x24_joint, 0x24);
        GL_CAND(itClimbersStringAttributes, x28_joint, 0x28);
        break;
    default:
        break;
    }
#undef GL_CAND
    return n;
}

/* Does the game draw this link GObj this frame: in a GX link, and its render callback draws (it_802A24A0 only while
 * x2C_b0; HSD_GObj_JObjCallback always). */
static uint32_t mtbgl_link_flags(const ItemLink* l)
{
    const HSD_GObj* g = l->gobj;
    uint32_t f = 0;
    if (g == NULL || !mtbg_readable(g, sizeof *g)) {
        return 0;
    }
    if (g->render_cb == HSD_GObj_JObjCallback) {
        f |= MTB_LK_ALWAYS;
    }
    if (l->x2C_b0) {
        f |= MTB_LK_SHOWN;
    }
    if (g->gx_link != HSD_GOBJ_GXLINK_NONE &&
        (g->render_cb == HSD_GObj_JObjCallback || (g->render_cb == it_802A24A0 && l->x2C_b0))) {
        f |= MTB_LK_DRAWN;
    }
    return f;
}

/* pp_read_pose's hook for the two new sources: the tree's root, the header's kind / draw_flags, the article ext and
 * this file's ext2 fields (s_gl). Returns 0 or an MTB_E_* code (nothing written to the host's buffer then). */
static int32_t mtbgl_resolve(int32_t src, int32_t id, HSD_JObj** root, MtbPoseHeader* h, MtbPoseHeaderExt* x)
{
    s_gl.art_offset = -1;
    s_gl.link_index = -1;
    s_gl.n_links = 0;
    s_gl.link_flags = 0;
    *root = NULL;
    if (src == MTB_POSE_SRC_ACCESSORY) {
        HSD_GObj* g;
        Fighter* fp;
        if (id < 0 || id >= MTB_MAX_SLOTS) {
            return MTB_E_SLOT;
        }
        g = s_cfg[id].used ? Player_GetEntity(id) : NULL;
        if (g == NULL) {
            return MTB_E_NO_FIGHTER;
        }
        fp = GET_FIGHTER(g);
        if (fp == NULL || fp->x20A0_accessory == NULL) {
            return MTB_E_NO_FIGHTER; /* no accessory now */
        }
        *root = fp->x20A0_accessory;
        h->kind = (int32_t) fp->kind;
        h->draw_flags = MTB_PH_ACCESSORY | (fp->x21FC_flag.b7 ? MTB_PH_DRAWN : MTB_PH_NO_DRAW);
        /* Which model: Samus's throw beam is x48_items[4]->x0_joint (ftsamus.c); anything else is unknown here. */
        if (fp->kind == Ft_Kind_Samus && fp->ft_data != NULL) {
            DiscU32* list = DP(DiscU32, fp->ft_data->x48_items);
            if (list != NULL && mtbg_readable(&list[4], sizeof list[4])) {
                struct UNK_SAMUS_S1* beam = DP(struct UNK_SAMUS_S1, list[4].v);
                if (beam != NULL && mtbg_readable(beam, sizeof beam->x0_joint)) {
                    const void* want = fx_first_display_desc(DP(HSD_Joint, beam->x0_joint));
                    if (want != NULL && want == fx_first_display_live(*root)) {
                        x->art_source = MTB_ART_FIGHTER;
                        x->art_index = 4;
                        x->art_owner_kind = (int32_t) fp->kind;
                        x->pose_flags |= MTB_PX_ARTICLE;
                    }
                }
            }
        }
        return 0;
    }
    /* MTB_POSE_SRC_LINK: id = the item's uid, s_gl.link = the index */
    {
        HSD_GObj* ig = NULL;
        Item* ip = mtbgl_item((uint32_t) id, &ig);
        ItemLink* chain[GL_MAXLINKS];
        int32_t off[8];
        const HSD_Joint* jd[8];
        int n, nc, k;
        ItemLink* l;
        const void* disp;
        if (ip == NULL) {
            return MTB_E_ARG;
        }
        n = mtbgl_chain(ip, chain, GL_MAXLINKS);
        if (n == 0) {
            return MTB_E_NO_FIGHTER; /* no links (another kind, or none made yet) */
        }
        if (s_gl.link < 0 || s_gl.link >= n) {
            return MTB_E_ARG;
        }
        l = chain[s_gl.link];
        if (l->gobj == NULL || !mtbg_readable(l->gobj, sizeof *l->gobj) || l->gobj->hsd_obj == NULL) {
            return MTB_E_NO_FIGHTER;
        }
        *root = (HSD_JObj*) l->gobj->hsd_obj;
        h->kind = (int32_t) ip->kind;
        s_gl.link_index = s_gl.link;
        s_gl.n_links = n;
        s_gl.link_flags = mtbgl_link_flags(l);
        /* The article (x48_items[k] of the owner), then which of its joint pointers this link was loaded from. */
        pp_article(ip, x);
        disp = fx_first_display_live(*root);
        s_gl.art_offset = -1;
        /* A link loaded from the item's own model joint (Ness's string, Sheik's chain: the special attributes point at
         * the same HSD_Joint as ItemModelDesc.x0_joint) is the article's main model: Pl??_art<k>.mtbm. */
        if (disp != NULL && ip->xC8_joint != NULL && fx_first_display_desc(ip->xC8_joint) == disp) {
            if (x->art_source != MTB_ART_FIGHTER) {
                x->art_source = MTB_ART_NONE;
                x->art_index = -1;
                x->art_owner_kind = -1;
                x->pose_flags &= ~MTB_PX_ARTICLE;
            }
            return 0;
        }
        nc = mtbgl_candidates(ip, off, jd);
        for (k = 0; k < nc && disp != NULL; k++) {
            if (fx_first_display_desc(jd[k]) == disp) {
                s_gl.art_offset = off[k];
                break;
            }
        }
        if (x->art_source == MTB_ART_FIGHTER && s_gl.art_offset >= 0) {
            x->art_source = MTB_ART_FIGHTER_SPEC;
        } else {
            x->art_source = MTB_ART_NONE;
            x->art_index = -1;
            x->art_owner_kind = -1;
            x->pose_flags &= ~MTB_PX_ARTICLE;
            s_gl.art_offset = -1;
        }
        return 0;
    }
}

/* The ext2 block of the two new sources, after MtbPoseHeaderExt. */
static void mtbgl_ext2(MtbPoseHeaderExt2* x2)
{
    x2->art_offset = s_gl.art_offset;
    x2->link_index = s_gl.link_index;
    x2->n_links = s_gl.n_links;
    x2->link_flags = s_gl.link_flags;
}

int32_t mtbi_count_item_links(uint32_t uid)
{
    Item* ip;
    ItemLink* chain[GL_MAXLINKS];
    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    ip = mtbgl_item(uid, NULL);
    if (ip == NULL) {
        return MTB_E_ARG;
    }
    return mtbgl_chain(ip, chain, GL_MAXLINKS);
}

int32_t mtbi_read_link_pose(uint32_t uid, int32_t link, uint32_t what, void* buf, int32_t cap)
{
    int32_t r;
    if (link < 0) {
        return MTB_E_ARG;
    }
    s_gl.link = link;
    r = mtbi_read_pose(MTB_POSE_SRC_LINK, (int32_t) uid, what, buf, cap);
    s_gl.link = -1;
    return r;
}
