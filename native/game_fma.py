# SPDX-License-Identifier: GPL-3.0-or-later
"""core/game_fma.py -- DLL only, used by core/build.sh when MTB_GAME_FMA=1.

Patched COPIES go to <outdir>. Each statement is located by pin_e833835.tsv
(path, lines, SHA-256 of the pinned melee-pc commit). The text of the located
region is not stored here. The replacement is our fusion or our bridge call.
One function, it_802A3C98, is copied from the pin at build time and fused.

Tags (MTB_GAME_FMA_FILES, default below; a subset is for causal experiments):
  fighter h1 ftcoll pkhi camacc slpoff kbinhale hook hitacc wofacc grabacc
  swallow phantomslot korng lbury
  slpdyn is on unless MTB_GAME_FMA_SLPDYN=0, whatever the tag list says.
  modesacc is on unless MTB_GAME_FMA_MODESACC=0.
  MTB_GAME_FMA_CONTRACT="rel/path.c ..." compiles those files unpatched with
  -mfma -ffp-contract=fast. Experiments only.

usage: python3 -I game_fma.py [--verify] <root> <outdir>
"""
import os, re, shlex, subprocess, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pinloc

verify, (root, out) = pinloc.parse_args(sys.argv, 2)
os.makedirs(out, exist_ok=True)

def fuse_kb(match):
    """Fuse the pinned KNOCKBACK mul-adds. The macro text stays in the clone."""
    logical = " ".join(re.sub(r"\\\n", " ", match).split())
    if not logical.startswith("#define KNOCKBACK("):
        pinloc._die("PARADA game_fma: ftcoll_kb shape")
    found = re.search(
        r"\(\(0\.01F \* \(hit\)->x24 \* \(\(ftd\)->x11C \* "
        r"(?P<inner>.+) \+ \(ftd\)->x120\)\) \+ \(hit\)->x2C\)", logical)
    if found is None:
        pinloc._die("PARADA game_fma: ftcoll_kb mul-add")
    fused = ("__builtin_fmaf(0.01F * (hit)->x24, __builtin_fmaf((ftd)->x11C, %s, (ftd)->x120), (hit)->x2C)"
             % found.group("inner"))
    logical = logical[:found.start()] + fused + logical[found.end():]
    return "/* core/game_fma.py: the pinned spot fuses two Gekko fmadds */ " + logical


def fuse_procmap(match):
    """Insert the wof call. The function head is the clone's, collapsed as the parent did."""
    sig = " ".join(match.split())
    if "Fighter_procMap" not in sig or not sig.endswith("GET_FIGHTER(gobj);"):
        pinloc._die("PARADA game_fma: ft_procmap shape")
    return (sig + " { extern int mtbx_wof_motion(HSD_GObj*); "
            "if (mtbx_wof_motion(gobj)) { HSD_JObjSetTranslate(gobj->hsd_obj, &fp->cur_pos); return; } }")


HOOK_NOTE = ("/* core/game_fma.py tag hook: it_802A3C98 as MWCC inlines it in this file "
             "(the pinned inline fuses fmuls y*y, fmadds x*x + yy, fmadds z*z + that); "
             "the out-of-line copy above has no fusion */ ")


def hook_inline(root):
    """The fused inline, built from the pinned signature and body. No body is stored."""
    sig = pinloc.need(root, "hook_sig").raw.strip()
    mark = "float it_802A3C98("
    if not sig.startswith(mark) or not sig.endswith(")"):
        pinloc._die("PARADA game_fma: hook_sig shape")
    params = sig[len(mark):-1]
    raw = pinloc.need(root, "hook_body").raw
    joined = " ".join(ln.strip() for ln in raw.splitlines() if ln.strip())
    found = re.search(r"sqrtf\(([^()]*)\)", joined)
    if found is None:
        pinloc._die("PARADA game_fma: hook_body has no sqrtf")
    shape = re.fullmatch(r"(\S+) \* \1 \+ (\S+) \* \2 \+ (\S+) \* \3", found.group(1))
    if shape is None:
        pinloc._die("PARADA game_fma: hook_body product shape")
    a, b, c = shape.group(1), shape.group(2), shape.group(3)
    fused = "__builtin_fmaf(%s, %s, __builtin_fmaf(%s, %s, %s * %s))" % (c, c, a, a, b, b)
    joined = joined[:found.start(1)] + fused + joined[found.end(1):]
    at = pinloc.need(root, "hook_at").blob.strip()
    return (HOOK_NOTE + "static inline float it_802A3C98_fma(" + params + ") { " + joined
            + " } " + at)


# (tag, pin or None to append, new, expected count). new is ours.
FILES = {
    "fighter": ("ft/fighter.c", [
        ("fighter", "ft_decay_x",
         """p_kb_vel->x = -__builtin_fmaf(p_ftCommonData->x204_knockbackFrameDecay, cosf(kb_angle), -p_kb_vel->x); /* Gekko fnmsubs: fused negated multiply-subtract */""", 1),
        ("fighter", "ft_decay_y",
         """p_kb_vel->y = -__builtin_fmaf(p_ftCommonData->x204_knockbackFrameDecay, sinf(kb_angle), -p_kb_vel->y); /* Gekko fnmsubs: fused negated multiply-subtract */""", 1),
        ("h1", "ft_sqrt_vel",
         """sqrtf(__builtin_fmaf(kb_vel_x, kb_vel_x, kb_vel_y * kb_vel_y)) /* Gekko fmadds */""", 1),
        ("h1", "ft_sqrt_kb",
         """sqrtf(__builtin_fmaf(kb_x, kb_x, kb_y * kb_y)) /* Gekko fmadds */""", 1),
        ("h1", "ft_sh_x",
         """pAtkShieldKB->x = -__builtin_fmaf(p_ftCommonData->x3E8_shieldKnockbackFrameDecay, cosf(atkShieldKBAngle), -pAtkShieldKB->x); /* Gekko fnmsubs */""", 1),
        ("h1", "ft_sh_y",
         """pAtkShieldKB->y = -__builtin_fmaf(p_ftCommonData->x3E8_shieldKnockbackFrameDecay, sinf(atkShieldKBAngle), -pAtkShieldKB->y); /* Gekko fnmsubs */""", 1),
        ("slpoff", "ft_magnify",
         """({ extern int mtbx_offscreen_for_damage(Fighter*); mtbx_offscreen_for_damage(fp); }) && /* Slippi BrawlOffscreenDamage Gecko code */""", 1),
        ("hitacc", "ft_percent",
         """if ((forceAppliedOnHit || fp->dmg.x1838_percentTemp > 0.0f) && !fp->no_kb) { extern void mtbx_hit_effect_resolved(HSD_GObj*); mtbx_hit_effect_resolved(gobj); } fp->dmg.x1838_percentTemp = 0.0f; fp->dmg.x183C_applied = 0;""", 1),
        ("hitacc", "ft_heal",
         """{ extern int mtbx_heal_audio(Fighter*); if (!mtbx_heal_audio(fp)) ft_80088640(fp, 0x7D, 0x7F, 0x40); }""", 1),
        ("wofacc", "ft_wof",
         """{ extern int mtbx_wof_motion(HSD_GObj*); mtbx_wof_motion(gobj); } ftCo_800D3158(gobj);""", 1),
        ("wofacc", "ft_procmap", fuse_procmap, 1),
        ("hitacc", "ft_drain",
         """ft_8007C4BC(gobj); { extern void mtbx_hit_drain(HSD_GObj*); mtbx_hit_drain(gobj); } ftColl_8007AB48(gobj); /* core/game_fma.py tag hitacc: the hit bridge's drain (mtb_hit.c) */""", 1),
        ("grabacc", "ft_grab",
         """ftColl_80078A2C(gobj); { extern void mtbx_grab_drain(HSD_GObj*); mtbx_grab_drain(gobj); } /* core/game_fma.py tag grabacc: the phantom grab's drain (mtb_grab.c) */""", 1),
        ("phantomslot", "ft_input",
         """static inline const HSD_PadStatus* mtbx_pad(const Fighter* fp) { static const HSD_PadStatus mtbx_neutral; return fp->player_idx < 4 ? HSD_PadGameStatus + fp->pad_port : &mtbx_neutral; } /* core/game_fma.py tag phantomslot */ void Fighter_procInput(Fighter_GObj* gobj)""", 1),
        ("phantomslot", "ft_pad", """(*mtbx_pad(fp))""", 7),
        ("phantomslot", "ft_ucf_h",
         """s8 mtbx_h[3] = { 0, 0, 0 }; s8* h = fp->player_idx < 4 ? ftCo_ucf_raw_x[fp->player_idx] : mtbx_h; /* tag phantomslot */""", 1),
        ("phantomslot", "ft_ucf_raw",
         """h[0] = fp->player_idx < 4 ? pc_pad_game_raw_x[fp->player_idx] : 0; /* tag phantomslot */""", 1)]),
    "ftCo_Turn": ("ft/kinds/ftCommon/ftCo_Turn.c", [
        ("phantomslot", "turn_ucf",
         """s8 mtbx_h[3] = { 0, 0, 0 }; s8* h = fp->player_idx < 4 ? ftCo_ucf_raw_x[fp->player_idx] : mtbx_h; /* core/game_fma.py tag phantomslot */""", 1)]),
    "eflib": ("ef/eflib.c", [
        ("korng", "ef_korng1",
         """hsd_8039EE24(PTCL_SKIP_LINKNO_1 | PTCL_SKIP_LINKNO_2); { extern void mtbx_ko_particles(u32); mtbx_ko_particles(PTCL_SKIP_LINKNO_1 | PTCL_SKIP_LINKNO_2); } /* core/game_fma.py tag korng */""", 1),
        ("korng", "ef_korng0",
         """hsd_8039EE24(PTCL_SKIP_LINKNO_0); { extern void mtbx_ko_particles(u32); mtbx_ko_particles(PTCL_SKIP_LINKNO_0); } /* core/game_fma.py tag korng */""", 1),
        ("lbury", "ef_lbury",
         """{ extern int mtbx_lbury_mound(EF_Effect*); if (mtbx_lbury_mound(effect)) return; } ftCo_800C0FCC(effect->gobj, effect->parent_gobj); /* core/game_fma.py tag lbury */""", 1)]),
    "ftcommon": ("ft/ftcommon.c", [
        ("grabacc", "ft_body",
         """ftCommon_8007DD7C(gobj, &sp10); { extern void mtbx_body_push(HSD_GObj*, Vec3*); mtbx_body_push(gobj, &sp10); } /* core/game_fma.py tag grabacc: the body block (mtb_grab.c) */""", 1)]),
    "ftCo_ThrownKirby": ("ft/kinds/ftCommon/ftCo_ThrownKirby.c", [
        ("swallow", "ft_swallow",
         """FighterKind victim_kind = victim_fp->kind; { extern int mtbx_swallow_copy(HSD_GObj*, HSD_GObj*); int mtbx_k = mtbx_swallow_copy(gobj, victim_gobj); if (mtbx_k >= 0) return (FighterKind) mtbx_k; } /* core/game_fma.py tag swallow: the host's copy for the phantom (mtb_grab.c) */""", 1)]),
    "ftcoll": ("ft/ftcoll.c", [
        ("ftcoll", "ftcoll_kb", fuse_kb, 1),
        ("ftcoll", "ftcoll_x118",
         """__builtin_fmaf(x118, ftd->x110, ftd->x114 * (x118 * hit->x28) /* fmadds */""", 2),
        ("ftcoll", "ftcoll_x110",
         """__builtin_fmaf(ftd->x110, (count + fp->dmg.x1838_percentTemp), ftd->x114 * (unk_count * (count + fp->dmg.x1838_percentTemp))) /* fmadds */""", 2),
        ("hitacc", "ftcoll_copy",
         """lbColl_CopyHitCapsule(hitbox, dst); return; } } lbColl_80008440(dst); { extern void mtbx_hit_group_new(Fighter*, HitCapsule*); mtbx_hit_group_new(fp, dst); } /* core/game_fma.py tag hitacc */""", 1),
        ("hitacc", "ftcoll_group",
         """lbColl_80008434(capsule); lbColl_80008440(capsule); fp->x2219_b3 = true; { extern void mtbx_hit_group_new(Fighter*, HitCapsule*); mtbx_hit_group_new(fp, capsule); } /* core/game_fma.py tag hitacc */""", 1),
        ("hitacc", None, "\n/* core/game_fma.py (tag hitacc, agent:w1-hit-bridge): read access to the static dmg_log0_idx for the hit "
         "bridge (core/src/mtb_hit.c), DLL only. */\nint mtbx_dmg_log0_count(void);\nint mtbx_dmg_log0_count(void)\n{\n"
         "    return dmg_log0_idx;\n}\n", 0)]),
    "ftpikachuspecialhi": ("ft/kinds/ftPikachu/ftpikachuspecialhi.c", [
        ("pkhi", "pk_x6", """vec2.x += __builtin_fmaf(6, tempf, -3); /* fmsubs */""", 1),
        ("pkhi", "pk_y6", """vec2.y += __builtin_fmaf(6, tempf, -3); /* fmsubs */""", 1),
        ("pkhi", "pk_x10", """vec2.x += __builtin_fmaf(10, tempf, -5); /* fmsubs */""", 1),
        ("pkhi", "pk_y10", """vec2.y += __builtin_fmaf(10, tempf, -5); /* fmsubs */""", 1),
        ("pkhi", "pk_tempf",
         """float tempf = __builtin_fmaf(fp->facing_dir, angle, (pika_attr->x78 - half_pi)); /* fmadds */""", 1),
        ("pkhi", "pk_angle2",
         """float angle2 = __builtin_fmaf(fighter2->facing_dir, angle, pika_attr->x68); /* fmadds */""", 1),
        ("pkhi", "pk_angle",
         """float angle = __builtin_fmaf(fp->facing_dir, atan2f(collData->floor.normal.x, collData->floor.normal.y), pika_attr->x68); /* fmadds */""", 1),
        ("pkhi", "pk_gr",
         """fp->gr_vel = __builtin_fmaf(pika_attr->x90, stick_mag, pika_attr->x94); /* fmadds */""", 1),
        ("pkhi", "pk_zip",
         """temp_f2_2 = __builtin_fmaf(pika_attr->x90, final_stick_mag, pika_attr->x94) * cosf(some_angle); /* fmadds */""", 1),
        ("pkhi", "pk_zipy",
         """fp->self_vel.y = __builtin_fmaf(pika_attr->x90, final_stick_mag, pika_attr->x94) * sinf(some_angle); /* fmadds */""", 1)]),
    "itlinkhookshot": ("it/kinds/itlinkhookshot.c", [
        ("hook", "hook_ret",
         "return __builtin_fmaf(t, a, (1.0F - t) * b); /* fmadds */", 1),
        ("hook", "hook_at", "", 1),
        ("hook", "hook_call", "= it_802A3C98_fma(", 18),
        ("hook", "hook_link", "link_1 = link_0->prev; it_802A3C98_fma(", 2),
        ("hook", "hook_len",
         "__builtin_fmaf(vec->z, vec->z, __builtin_fmaf(vec->x, vec->x, vec->y * vec->y))", 3),
        ("hook", "hook_a8x", "__builtin_fmaf(vec.x, arg8, arg1->x)", 2),
        ("hook", "hook_a8y", "__builtin_fmaf(vec.y, arg8, arg1->y)", 2),
        ("hook", "hook_a8z", "__builtin_fmaf(vec.z, arg8, arg1->z)", 2),
        ("hook", "hook_l0x", "__builtin_fmaf(vec.x, arg2->x30, link_0->pos.x)", 4),
        ("hook", "hook_l0y", "__builtin_fmaf(vec.y, arg2->x30, link_0->pos.y)", 4),
        ("hook", "hook_l0z", "__builtin_fmaf(vec.z, arg2->x30, link_0->pos.z)", 4),
        ("hook", "hook_alx", "__builtin_fmaf(vec.x, attr->x30, link_0->pos.x)", 2),
        ("hook", "hook_aly", "__builtin_fmaf(vec.y, attr->x30, link_0->pos.y)", 2),
        ("hook", "hook_alz", "__builtin_fmaf(vec.z, attr->x30, link_0->pos.z)", 2),
        ("hook", "hook_acx", "__builtin_fmaf(vec.x, attr->x30, cur->pos.x)", 3),
        ("hook", "hook_acy", "__builtin_fmaf(vec.y, attr->x30, cur->pos.y)", 3),
        ("hook", "hook_acz", "__builtin_fmaf(vec.z, attr->x30, cur->pos.z)", 3),
        ("hook", "hook_anx", "__builtin_fmaf(vec.x, attr->x30, anchor->x)", 1),
        ("hook", "hook_any", "__builtin_fmaf(vec.y, attr->x30, anchor->y)", 1),
        ("hook", "hook_anz", "__builtin_fmaf(vec.z, attr->x30, anchor->z)", 1),
        ("hook", "hook_c2x", "__builtin_fmaf(vec.x, arg2->x30, cur->pos.x)", 2),
        ("hook", "hook_c2y", "__builtin_fmaf(vec.y, arg2->x30, cur->pos.y)", 2),
        ("hook", "hook_c2z", "__builtin_fmaf(vec.z, arg2->x30, cur->pos.z)", 2),
        ("hook", "hook_a3x", "__builtin_fmaf(vec.x, arg3->x30, link_2->pos.x)", 2),
        ("hook", "hook_a3y", "__builtin_fmaf(vec.y, arg3->x30, link_2->pos.y)", 2),
        ("hook", "hook_a3z", "__builtin_fmaf(vec.z, arg3->x30, link_2->pos.z)", 2),
        ("hook", "hook_v2x", "__builtin_fmaf(vec2->x, *arg2, vec1->x)", 1),
        ("hook", "hook_dx", "__builtin_fmaf(dir.x, attrs->x30, cur->pos.x)", 2),
        ("hook", "hook_v2y", "__builtin_fmaf(vec2->y, *arg2, vec1->y)", 1),
        ("hook", "hook_dy", "__builtin_fmaf(dir.y, attrs->x30, cur->pos.y)", 2),
        ("hook", "hook_v2z", "__builtin_fmaf(vec2->z, *arg2, vec1->z)", 1),
        ("hook", "hook_dz", "__builtin_fmaf(dir.z, attrs->x30, cur->pos.z)", 2)]),
    "ftkirbyspecialn": ("ft/kinds/ftKirby/ftkirbyspecialn.c", [
        ("kbinhale", "kb_inhale",
         """fp->u.kb.xE4 = (s16) ((u32) da->jumpaerial_unk >> 16); /* the pinned halfword load of the aerial flag */""", 2)]),
    "camera": ("cm/camera.c", [
        ("camacc", None, "\n/* core/game_fma.py (tag camacc, agent:engine-residuals-2): read access to the static game_camera "
         "for mtb_read_camera, DLL only. */\nCamera* mtbx_game_camera(void);\nCamera* mtbx_game_camera(void)\n{\n"
         "    return &game_camera;\n}\n", 0)]),
}
want = os.environ.get("MTB_GAME_FMA_FILES", "fighter h1 ftcoll pkhi camacc slpoff kbinhale hook hitacc wofacc grabacc swallow phantomslot korng lbury").split()
unknown = set(want) - {t for _, reps in FILES.values() for t, _, _, _ in reps}
if unknown:
    sys.exit("game_fma: unknown tag(s) %s" % sorted(unknown))

SLPDYN_WALK = r"""
/* core/game_fma.py (tag slpdyn, agent:draw-effects-step): Slippi's Common/FastForward/DynamicsFix.asm, see game_fma.py.
 * The Gecko code's recursion: the joint, then its child's subtree, then its next sibling's. */
static void mtbx_slpdyn_walk(HSD_JObj* jobj)
{
    if (!(jobj->flags & JOBJ_USER_DEF_MTX) && (jobj->flags & JOBJ_MTX_DIRTY)) {
        HSD_JObjSetupMatrixSub(jobj);
    }
    if (jobj->child != NULL) {
        mtbx_slpdyn_walk(jobj->child);
    }
    if (jobj->next != NULL) {
        mtbx_slpdyn_walk(jobj->next);
    }
}
void mtbx_slp_dynamics_fix(Fighter* fp);
void mtbx_slp_dynamics_fix(Fighter* fp)
{
    if (fp->gobj != NULL && fp->gobj->hsd_obj != NULL) {
        mtbx_slpdyn_walk((HSD_JObj*) fp->gobj->hsd_obj);
    }
}
"""
FILES["ftdynamics"] = ("ft/ftdynamics.c", [
    ("slpdyn", "dyn_call",
     """ftCo_8009DD94(gobj, GET_FIGHTER(gobj)->x2228_b1); { extern void mtbx_slp_dynamics_fix(Fighter*); """
     """mtbx_slp_dynamics_fix(GET_FIGHTER(gobj)); } /* Slippi DynamicsFix Gecko code */""", 1),
    ("slpdyn", None, SLPDYN_WALK, 0)])
if os.environ.get("MTB_GAME_FMA_SLPDYN", "1") != "0" and "slpdyn" not in want:
    want.append("slpdyn")
MODES_STAMINA = r"""
/* core/game_fma.py (tag modesacc, agent:w1-modes): the stamina match of ONE participant (MeleeTerraria
 * docs/DAMAGE_MODES.md section 3). fn_801B9850 installs fn_801B96E8, whose second half ends the match when
 * gm_801B9600() <= 1, which is true from the first proc when only one slot plays. The hold proc below is the FIRST half
 * only (the slow-motion counters that gm_801B97C4 starts at a KO go back to speed 1.0 after 100 procs); it never
 * counts the players left and never calls gm_8016B33C / gm_8016B328. */
static void mtbx_stamina_hold(HSD_GObj* unused)
{
    int i;
    for (i = 0; i < 4; i++) {
        if (Player_GetPlayerSlotType(i) != Gm_PKind_NA) {
            if (gm_804975F8.slomo_counter[i] > 0 &&
                gm_804975F8.slomo_counter[i] < 100)
            {
                gm_804975F8.slomo_counter[i]++;
            } else if (gm_804975F8.slomo_counter[i] == 100) {
                gm_804975F8.slomo_counter[i] = 0;
                gm_SetGameSpeed(1.0F);
            }
        }
    }
}
/* fn_801B9850 line for line, with the hold proc instead of fn_801B96E8 (same GObj, s_link and priority 0x15). */
void mtbx_stamina_solo_start(void);
void mtbx_stamina_solo_start(void)
{
    int i;
    gm_804975F8.done_counter = 0;
    for (i = 0; i < 4; i++) {
        if (Player_GetPlayerSlotType(i) == Gm_PKind_NA) {
            gm_804975F8.eliminated[i] = true;
        } else {
            gm_804975F8.eliminated[i] = false;
        }
        gm_804975F8.slomo_counter[i] = 0;
    }
    HSD_GObj_SetupProc(GObj_Create(0xF, 0x11, 0), mtbx_stamina_hold, 0x15);
}
/* Read access for the benches: done_counter, eliminated[] and slomo_counter[] of the static. */
void mtbx_stamina_peek(int* done_counter, int* eliminated, int* slomo);
void mtbx_stamina_peek(int* done_counter, int* eliminated, int* slomo)
{
    int i;
    *done_counter = gm_804975F8.done_counter;
    for (i = 0; i < 4; i++) {
        eliminated[i] = gm_804975F8.eliminated[i];
        slomo[i] = gm_804975F8.slomo_counter[i];
    }
}
"""
MODES_MODE = r"""
/* core/game_fma.py (tag modesacc, agent:w1-modes): the current game mode, static here. mtb_set_match's stamina rules run
 * the match as GM_STAMINA_VS, as the game's stamina scene does (gm_80167470 sends the KO at 0 to gm_801B97C4 only in that
 * mode). The state machine is rollback data: mtb_reset puts the previous mode back. */
void mtbx_set_current_game_mode(u8 mode);
void mtbx_set_current_game_mode(u8 mode)
{
    state_machine.routing.curr_mode = mode;
}
"""
FILES["gmstamina"] = ("gm/gmstamina.c", [("modesacc", None, MODES_STAMINA, 0)])
FILES["gm_1A3F"] = ("gm/gm_1A3F.c", [("modesacc", None, MODES_MODE, 0)])
if os.environ.get("MTB_GAME_FMA_MODESACC", "1") != "0" and "modesacc" not in want:
    want.append("modesacc")
CONTRACT = set()
for rel in os.environ.get("MTB_GAME_FMA_CONTRACT", "").split():
    FILES[os.path.basename(rel)[:-2]] = (rel, [("contract", None, "", 0)])
    CONTRACT.add(os.path.basename(rel)[:-2])
    want.append("contract")

FILE_PIN = {
    "ftcoll": "ftcoll_file",
    "camera": "cam_file",
    "ftdynamics": "dyn_file",
    "gmstamina": "stam_file",
    "gm_1A3F": "mode_file",
}
_HOOK = {}


def replacement(root, pin, new):
    if pin == "hook_at":
        if "v" not in _HOOK:
            _HOOK["v"] = hook_inline(root)
        return _HOOK["v"]
    return new


cc = None
if not verify:
    cc = pinloc.load_cc(root)
for name, (rel, allreps) in FILES.items():
    reps = [r for r in allreps if r[0] in want]
    if not reps:
        continue
    src = os.path.join(root, "src/melee", rel)
    if name in FILE_PIN:
        pinloc.need(root, FILE_PIN[name])
    text = open(src).read()
    for tag, pin, new, n_exp in reps:
        if pin is None:
            text = text + new
            continue
        new = replacement(root, pin, new)
        text = pinloc.sub(text, pinloc.need(root, pin), new, n_exp, "game", "game_fma: %s" % src)
    mod = os.path.join(out, name + ".c")
    src_fwd = src.replace("\\", "/")
    data = "/* GENERATED by core/game_fma.py from %s -- do not edit */\n#line 1 \"%s\"\n" % (src_fwd, src_fwd) + text
    open(mod, "w").write(data)
    pinloc.note("game_fma.py", name + ".c", data)
    if verify:
        continue
    hits = []
    for e in cc:
        a = shlex.split(e["command"]) if "command" in e else list(e["arguments"])
        if os.path.realpath(e["file"]) == os.path.realpath(src) and "-o" in a and "melee_game" in a[a.index("-o") + 1]:
            hits.append((e, a))
    if len(hits) != 1:
        sys.exit("game_fma: %d compile commands for %s" % (len(hits), src))
    e, a = hits[0]
    a[a.index("-o") + 1] = os.path.join(out, name + ".c.obj")
    a = [mod if x == e["file"] else x for x in a if not x.startswith("-fdiagnostics-color")] + ["-iquote", os.path.dirname(src)]
    if name in CONTRACT:
        a = ["-ffp-contract=fast" if x == "-ffp-contract=off" else x for x in a] + ["-mfma"]
    r = subprocess.run(a, cwd=e["directory"], capture_output=True, text=True)
    if r.returncode:
        sys.exit("game_fma: compile %s failed:\n%s" % (name, r.stderr[-1500:]))
    print("  game_fma: %s.c patched (%d statements; tags %s) and compiled" % (name, sum(n for _, _, _, n in reps),
                                                                           " ".join(sorted({t for t, _, _, _ in reps}))))
pinloc.finish()
