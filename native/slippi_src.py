# SPDX-License-Identifier: GPL-3.0-or-later
"""core/slippi_src.py -- DLL only. Slippi $Required rules as build tags.

Each statement is located by pin_e833835.tsv against the pinned melee-pc
commit. The located text is not stored. The replacement is our transcription.
MTB_SLIPPI_RULES (space separated) picks the tags; the default is all of them.
Chaining: if game_fma or fire_src already wrote <outdir>/../<step>/<name>.c,
this script patches that text. Writes <outdir>/mtb_slippi_mask.h.
MTB_SLIPPI_DIAG=1 adds log lines. MTB_SLIPPI_WOBTEST=N needs DIAG and is a
test knob.

usage: python3 -I slippi_src.py [--verify] <root> <outdir>
"""
import os, shlex, subprocess, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pinloc

verify, (root, out) = pinloc.parse_args(sys.argv, 2)
os.makedirs(out, exist_ok=True)
for f in os.listdir(out):
    os.remove(os.path.join(out, f))
ALL = ["slpwob", "slpfreeze", "slpdead", "slpspawn", "slpwhispy", "slpfd", "slppscam"]
want = os.environ.get("MTB_SLIPPI_RULES", " ".join(ALL)).split()
unknown = set(want) - set(ALL)
if unknown:
    sys.exit("slippi_src: unknown tag(s) %s" % sorted(unknown))
DIAG = os.environ.get("MTB_SLIPPI_DIAG", "0") == "1"
LOG = '{ extern void mtbg_log(const char*, ...); mtbg_log('


def diag(s):
    return (LOG + s + "); } ") if DIAG else ""


WOBTEST = os.environ.get("MTB_SLIPPI_WOBTEST", "")
if WOBTEST and not DIAG:
    sys.exit("slippi_src: MTB_SLIPPI_WOBTEST is a test knob: only with MTB_SLIPPI_DIAG=1")

FILES = {
    "ftwobble": ("ft/ftwobble.c", [
        ("slpwob", "slp_woba",
         """    /* core/slippi_src.py slpwob: Gecko C20DB880 / C20DBBD4 run in every match (no pc_net_deterministic gate) */
    fp->mv.co.wobble.count = 0;""", 1),
        ("slpwob", "slp_wobb",
         """    /* core/slippi_src.py slpwob: Gecko C208F090 runs in every match (no pc_net_deterministic gate) */
    if (fp->motion_id < ftCo_MS_CapturePulledHi ||""", 1)] + ([
        ("slpwob", "slp_wobc",
         """    fp->mv.co.wobble.count++; """ + diag('"[slp-diag] wobble count slot %d motion %d move_id %u prev %u count %d\\n", (int) fp->player_idx, (int) fp->motion_id, (unsigned) move_id, (unsigned) prev_move_id, (int) fp->mv.co.wobble.count'), 1),
        ("slpwob", "slp_wobd",
         """    ftCo_800DA698(grabber, prev_move_id != 0); """ + diag('"[slp-diag] wobble BREAK slot %d count %d r4 %d\\n", (int) fp->player_idx, (int) fp->mv.co.wobble.count, (int) (prev_move_id != 0)'), 1)] if DIAG else []) + ([
        ("slpwob", "slp_wobe",
         """    if (fp->mv.co.wobble.count <= """ + str(int(WOBTEST)) + """) { /* MTB_SLIPPI_WOBTEST: TEST ONLY */""", 1)] if WOBTEST else [])),
    "ftnanaspecials": ("ft/kinds/ftNana/ftnanaspecials.c", [
        ("slpfreeze", "slp_frz",
         """            /* core/slippi_src.py slpfreeze: FreezeGlitchFix Gecko code: nop of the pinned store
             * (Nana keeps x1A5C; retail clears it). */
            """ + diag('"[slp-diag] freeze nana slot %d nibble %d motion %d x1A5C %p kept\\n", (int) nana_fp->player_idx, (int) nana_fp->x2070.x2071_b0_3, (int) nana_fp->motion_id, (void*) nana_fp->x1A5C') + """
            ret = true;""", 1)]),
    "ft_0D31": ("ft/ft_0D31.c", [
        ("slpdead", "slp_dead2",
         """            fp->mv.co.unk_deadup.x40 = data->x530;
            fp->mv.co.unk_deadup.x44 = 3;
            /* core/slippi_src.py slpdead: InitHitVelocity Gecko code (this store):
             * fp+0x2348 = x550, fp+0x234C = x55C, self_vel = 0 (stw of 0 to fp+0x80/0x84/0x88). */
            fp->mv.co.walk.slow_anim_frame = data->x550; fp->mv.co.unk_deadup.x4C = data->x55C;
            fp->self_vel.x = 0.0F; fp->self_vel.y = 0.0F; fp->self_vel.z = 0.0F; """ + diag('"[slp-diag] deadup case2 slot %d motion %d y %.6f z %.6f\\n", (int) fp->player_idx, (int) fp->motion_id, (double) data->x550, (double) data->x55C') + """
            return;""", 1),
        ("slpdead", "slp_dead3",
         """    case 3:
        /* core/slippi_src.py slpdead: UpdateFallVelocity Gecko code in place of the pinned
         * fall-velocity update (the retail fall plus the vector add of x5C and self_vel): fsub in double,
         * fcmpo/bgt against -x558, stfs; then two fadds. */
        {
            double slp_y = (double) fp->mv.co.walk.slow_anim_frame - (double) ca->x554;
            double slp_term = -(double) ca->x558;
            if (!(slp_y > slp_term)) {
                slp_y = slp_term;
            }
            fp->mv.co.walk.slow_anim_frame = (f32) slp_y;
            fp->mv.co.unk_deadup.x5C.y = fp->mv.co.unk_deadup.x5C.y + fp->mv.co.walk.slow_anim_frame;
            fp->mv.co.unk_deadup.x5C.z = fp->mv.co.unk_deadup.x4C + fp->mv.co.unk_deadup.x5C.z;
        }""", 1)]),
    "ftdrawcommon": ("ft/ftdrawcommon.c", [
        ("slpdead", "slp_draw",
         """    if (1) { /* core/slippi_src.py slpdead: UpdateModelPos, Gecko C2080E80, in every match */
        Vec3 model;""", 1)]),
    "ftlib": ("ft/ftlib.c", [
        ("slpwhispy", "slp_whispy",
         """            ftLib_GetCameraBonePos(cur, &vec);
            if (cur_fp->motion_id > 11) { /* core/slippi_src.py slpwhispy: WhispyBlowDirFix, Gecko C208653C (cmpwi 11; bgt) */
                result += sgn(vec.x - v->x);
            } else { """ + diag('"[slp-diag] whispy skip slot %d motion %d (retail would add %d)\\n", (int) cur_fp->player_idx, (int) cur_fp->motion_id, (int) sgn(vec.x - v->x)') + """}""", 1)] + ([
        ("slpwhispy", "slp_whispy2",
         """            ftLib_GetCameraBonePos(cur, &vec); """ + diag('"[slp-diag] whispy look slot %d motion %d\\n", (int) cur_fp->player_idx, (int) cur_fp->motion_id'), 1)] if DIAG else [])),
    "grlast": ("gr/grlast.c", [
        ("slpfd", "slp_fd",
         """    if (!gp->u.map.xC4_b1 && !gp->u.map.xC4_b0) {
        { u32 slp_seed = *HSD_RandSeedPtr; grLast_8021B2E8(gobj); *HSD_RandSeedPtr = slp_seed; } /* core/slippi_src.py slpfd: DesyncProofBGTransformations, Gecko C221AAE4 */""", 1)]),
    "grpstadium": ("gr/grpstadium.c", [
        ("slppscam", "slp_ps",
         """            Player_8003219C(gp->u.display.xEE) || !({ /* core/slippi_src.py slppscam: PSCameraIndependentMonitor, Gecko C21D24FC */
                Fighter* slp_fp = GET_FIGHTER(Player_GetEntity(gp->u.display.xEE));
                grStadium_801D32D0(gobj);
                !(slp_fp->cur_pos.x < -120.0F) && !(slp_fp->cur_pos.x > 120.0F) && !(slp_fp->cur_pos.y > 80.0F) &&
                    !(slp_fp->cur_pos.y < -20.0F); }))""", 1)]),
}


def base_text(name, src):
    """The text an earlier step of this build already patched, else the port's file."""
    prev = [os.path.join(out, "..", d, name + ".c") for d in ("game_fma", "fire_src")]
    prev = [p for p in prev if os.path.exists(p)]
    if len(prev) > 1:
        sys.exit("slippi_src: %s.c was patched by two earlier steps (%s): merge them first" % (name, prev))
    if not prev:
        return open(src).read(), None
    lines = open(prev[0]).read().split("\n")
    if not (lines[0].startswith("/* GENERATED by") and lines[1].startswith("#line 1 ")):
        sys.exit("slippi_src: unexpected header in %s" % prev[0])
    return "\n".join(lines[2:]), prev[0]


cc = None
if not verify:
    cc = pinloc.load_cc(root)
done = set()
for name, (rel, allreps) in FILES.items():
    reps = [r for r in allreps if r[0] in want]
    if not reps:
        continue
    src = os.path.join(root, "src/melee", rel)
    text, chained = base_text(name, src)
    for tag, pin, new, n_exp in reps:
        text = pinloc.sub(text, pinloc.need(root, pin), new, n_exp, "plain", "slippi_src: %s" % src)
    mod = os.path.join(out, name + ".c")
    data = ("/* GENERATED by core/slippi_src.py from %s%s -- do not edit */\n#line 1 \"%s\"\n"
            % (src.replace(chr(92), "/"), " (on top of %s)" % os.path.relpath(chained, out) if chained else "", src.replace(chr(92), "/")) + text)
    open(mod, "w").write(data)
    pinloc.note("slippi_src.py", name + ".c", data)
    if not verify:
        hits = []
        for e in cc:
            a = shlex.split(e["command"]) if "command" in e else list(e["arguments"])
            if os.path.realpath(e["file"]) == os.path.realpath(src) and "-o" in a and "melee_game" in a[a.index("-o") + 1]:
                hits.append((e, a))
        if len(hits) != 1:
            sys.exit("slippi_src: %d compile commands for %s" % (len(hits), src))
        e, a = hits[0]
        a[a.index("-o") + 1] = os.path.join(out, name + ".c.obj")
        a = [mod if x == e["file"] else x for x in a if not x.startswith("-fdiagnostics-color")] + ["-iquote", os.path.dirname(src)]
        r = subprocess.run(a, cwd=e["directory"], capture_output=True, text=True)
        if r.returncode:
            sys.exit("slippi_src: compile %s failed:\n%s" % (name, r.stderr[-2000:]))
        print("  slippi_src: %s.c patched (%d statements; %s)%s%s and compiled" % (name, sum(n for _, _, _, n in reps),
              " ".join(sorted({t for t, _, _, _ in reps})), " on top of " + os.path.relpath(chained, out) if chained else "",
              " DIAG" if DIAG else ""))
    done |= {t for t, _, _, _ in reps}
if "slpspawn" in want:
    done.add("slpspawn")


def contains(path, s):
    return os.path.exists(path) and s in open(path).read()


BITS = {"slpoff": 0x1, "slpdyn": 0x2, "slpwob": 0x4, "slpfreeze": 0x8, "slpdead": 0x10, "slpspawn": 0x20,
        "slpwhispy": 0x40, "slpfd": 0x80, "slppscam": 0x100, "slpnana": 0x200}
if contains(os.path.join(out, "..", "game_fma", "fighter.c"), "mtbx_offscreen_for_damage"):
    done.add("slpoff")
if contains(os.path.join(out, "..", "game_fma", "ftdynamics.c"), "mtbx_slp_dynamics_fix"):
    done.add("slpdyn")
pinloc.need(root, "slp_nana")
done.add("slpnana")
mask = sum(BITS[t] for t in done)
mask_txt = ("/* GENERATED by core/slippi_src.py: the Slippi $Required rules this build carries (%s) */\n"
            "#define MTB_SLIPPI_BUILD_MASK 0x%Xu\n" % (" ".join(sorted(done)) or "none", mask))
open(os.path.join(out, "mtb_slippi_mask.h"), "w").write(mask_txt)
pinloc.note("slippi_src.py", "mtb_slippi_mask.h", mask_txt)
print("  slippi_src: rules in this build: %s (mask 0x%X)" % (" ".join(sorted(done)) or "none", mask))
pinloc.finish()
