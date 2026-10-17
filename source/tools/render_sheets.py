#!/usr/bin/env python3
"""Render a fighter's Melee animations into the vertical sprite sheets the mod loads.

Runs Blender head-less over the fighter's own model and FigaTree animations, then packs
each one into a single-column strip with no padding, because Terraria slices a sheet by
texture height / frame count and any padding shears every cell.

This is the step that keeps Melee's assets out of the mod: the sheets are built on the
player's machine from the player's own copy, and only the generated PNGs land in Assets/.

Usage:
    python render_sheets.py <Fighter.glb> <flags.json> <anims-dir> <out-dir> \
                            [--cell 32x45] [--frames 8] [--only A,B,C] [--all]

Without --only or --all it renders the default action list below, which is the set the
mod's animation map can actually ask for.
"""
import argparse
import glob
import json
import os
import re
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
BATCH = os.path.join(HERE, "batch_render.py")

# Everything MeleeAnimMap and the moveset can select, in the order it matters.
DEFAULT_ACTIONS = [
    # movement
    "Wait1", "WalkSlow", "WalkMiddle", "WalkFast", "Run", "RunBrake", "Turn", "TurnRun",
    "Squat", "SquatWait", "SquatRv", "JumpF", "JumpB", "JumpAerialF", "JumpAerialB",
    "Fall", "FallAerial", "FallSpecial", "Landing",
    "LandingAirN", "LandingAirF", "LandingAirB", "LandingAirHi", "LandingAirLw",
    # taking a hit, and being launched -- this is what a Melee launch looks like
    "DamageN1", "DamageN2", "DamageN3", "DamageHi1", "DamageLw1", "DamageAir1",
    "DamageFlyN", "DamageFlyHi", "DamageFlyLw", "DamageFlyTop", "DamageFlyRoll",
    "DamageFall", "DownBoundU", "DownBoundD", "DownWaitU", "DownWaitD",
    "DownStandU", "DownStandD",
    "Passive", "PassiveStandF", "PassiveStandB", "PassiveCeil", "PassiveWall",
    # defence
    "Guard", "GuardOn", "GuardOff", "GuardDamage",
    "EscapeN", "EscapeF", "EscapeB", "EscapeAir",
    # grab and throws
    "Catch", "CatchWait", "CatchAttack", "CatchCut", "CatchDash",
    "ThrowF", "ThrowB", "ThrowHi", "ThrowLw",
    # ledge
    "CliffCatch", "CliffWait", "CliffClimbQuick", "CliffClimbSlow",
    "CliffAttackQuick", "CliffEscapeQuick", "CliffJumpQuick1",
    # attacks
    "Attack11", "Attack12", "Attack13", "AttackDash",
    "AttackS3S", "AttackHi3", "AttackLw3",
    "AttackS4S", "AttackHi4", "AttackLw4",
    "AttackAirN", "AttackAirF", "AttackAirB", "AttackAirHi", "AttackAirLw",
    "SpecialN", "SpecialS", "SpecialHi", "SpecialLw",
]


def blender_exe():
    env = os.environ.get("BLENDER")
    if env and os.path.exists(env):
        return env
    found = shutil.which("blender")
    if found:
        return found
    for pattern in (r"C:\Program Files\Blender Foundation\Blender *\blender.exe",
                    r"C:\Program Files\Blender *\blender.exe"):
        hits = sorted(glob.glob(pattern))
        if hits:
            return hits[-1]
    sys.exit("no Blender found; set BLENDER=<path to blender.exe>")


def available(anims_dir):
    out = set()
    for f in glob.glob(os.path.join(anims_dir, "*_figatree.anim")):
        m = re.search(r"ACTION_(.+?)_figatree", os.path.basename(f))
        if m:
            out.add(m.group(1))
    return out


def measure(dirs):
    """Bounding box of every rendered frame, together, in render pixels.

    One box for the whole fighter, not one per action: if each action were fitted to
    its own cell the character would change size every time he changed what he was
    doing, which is precisely the bug a player notices as "he gets smaller when he
    punches".
    """
    from PIL import Image
    boxes = []
    size = None
    for d in dirs:
        for f in sorted(glob.glob(os.path.join(d, "f*_*.png"))):
            im = Image.open(f).convert("RGBA")
            size = im.size
            bb = im.getbbox()
            if bb:
                boxes.append(bb)
    if not boxes:
        return None, None

    # Percentiles, not the union. A throw or a ledge jump throws the body a long way
    # from its root even after the root motion is cancelled, and one such frame is
    # enough to stretch the union across the whole render -- after which every ordinary
    # frame gets scaled down to fit it and the fighter comes out tiny. Clipping the
    # extreme 2% is the right trade.
    def pct(values, q):
        vs = sorted(values)
        k = min(len(vs) - 1, max(0, int(round(q * (len(vs) - 1)))))
        return vs[k]

    box = (pct([b[0] for b in boxes], 0.02),
           pct([b[1] for b in boxes], 0.02),
           pct([b[2] for b in boxes], 0.98),
           pct([b[3] for b in boxes], 0.98))
    return box, size


def foot_line(work, idle="Wait1"):
    """Where the standing fighter's feet are, in render pixels.

    Not the bottom of the box: poses that lie down or kick low reach further, and
    anchoring to the box bottom leaves the standing fighter hovering a few pixels over
    the ground -- which is exactly what a player sees and reports as "he floats".
    The idle pose is the one whose feet are on the floor by definition.
    """
    from PIL import Image
    d = os.path.join(work, idle)
    bottom = None
    for f in sorted(glob.glob(os.path.join(d, "f*_*.png"))):
        bb = Image.open(f).convert("RGBA").getbbox()
        if bb:
            bottom = bb[3] if bottom is None else max(bottom, bb[3])
    return bottom


def pack(src_dir, out_png, cell_w, cell_h, box, render_size, foot_pad=2, foot=None):
    """Stack a folder of frames into one column, fitted with the fighter's own box.

    The whole fighter is scaled once, with nearest neighbour, so every cell shares a
    scale, nothing is cropped, and the feet land foot_pad pixels above the bottom edge
    where the mod's draw layer anchors them.
    """
    from PIL import Image
    frames = sorted(glob.glob(os.path.join(src_dir, "f*_*.png")))
    if not frames:
        return 0

    bw = box[2] - box[0]
    bh = box[3] - box[1]
    usable_h = cell_h - foot_pad
    scale = min(cell_w / float(bw), usable_h / float(bh))
    out_w = max(1, int(round(bw * scale)))
    out_h = max(1, int(round(bh * scale)))
    x0 = (cell_w - out_w) // 2

    if foot is not None:
        # Put the standing foot line exactly where the mod's draw layer anchors, and
        # let the poses that reach lower hang below it, as they do in the game.
        foot_in_box = (foot - box[1]) * scale
        y0 = int(round((cell_h - foot_pad) - foot_in_box))
        if y0 > 0:
            y0 = 0                      # never leave a gap above a tall pose
    else:
        y0 = cell_h - foot_pad - out_h

    sheet = Image.new("RGBA", (cell_w, cell_h * len(frames)), (0, 0, 0, 0))
    for i, f in enumerate(frames):
        im = Image.open(f).convert("RGBA")
        im = im.crop(box).resize((out_w, out_h), Image.NEAREST)
        sheet.paste(im, (x0, i * cell_h + y0))
    sheet.save(out_png)
    return len(frames)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("glb")
    ap.add_argument("flags")
    ap.add_argument("anims")
    ap.add_argument("out")
    ap.add_argument("--cell", default="32x45")
    ap.add_argument("--frames", type=int, default=8)
    ap.add_argument("--only", default="")
    ap.add_argument("--all", action="store_true")
    ap.add_argument("--work", default=None, help="scratch dir for the raw frames")
    ap.add_argument("--box", default="",
                    help="l,t,r,b from a full run; pass it when rendering only a few "
                         "actions so they are fitted with the same scale as the rest")
    ap.add_argument("--cell-units", type=float, default=0.0,
                    help="Melee units one cell spans; use MeleeUnits.CellUnits so the "
                         "sprite and the physics share a scale")
    args = ap.parse_args()

    cell_w, cell_h = (int(x) for x in args.cell.lower().split("x"))
    have = available(args.anims)

    if args.only:
        wanted = [a.strip() for a in args.only.split(",") if a.strip()]
    elif args.all:
        wanted = sorted(have)
    else:
        wanted = DEFAULT_ACTIONS

    missing = [a for a in wanted if a not in have]
    wanted = [a for a in wanted if a in have]
    if missing:
        print("not in this fighter's animations: " + ", ".join(missing))
    if not wanted:
        sys.exit("nothing to render")

    work = args.work or os.path.join(args.out, "_frames")
    os.makedirs(work, exist_ok=True)
    os.makedirs(args.out, exist_ok=True)

    print(f"rendering {len(wanted)} actions x {args.frames} frames at {cell_w}x{cell_h}")
    cmd = [blender_exe(), "-b", "--python", BATCH, "--",
           args.glb, args.flags, args.anims, work,
           str(cell_w), str(cell_h), str(args.frames), ",".join(wanted),
           str(args.cell_units)]
    r = subprocess.run(cmd, capture_output=True, text=True)
    tail = "\n".join(r.stdout.strip().splitlines()[-12:])
    print(tail)
    if r.returncode != 0:
        print(r.stderr[-2000:])
        sys.exit("Blender failed")

    frames_path = os.path.join(args.out, "frames.json")
    manifest = {}
    if os.path.exists(frames_path):
        manifest = json.load(open(frames_path))

    dirs = [os.path.join(work, n) for n in wanted if os.path.isdir(os.path.join(work, n))]
    if args.box:
        box = tuple(int(v) for v in args.box.split(","))
        render_size = None
        print(f"usando el encuadre dado: {box}")
    else:
        box, render_size = measure(dirs)
    if box is None:
        sys.exit("every rendered frame came out empty")
    foot = foot_line(work)
    print(f"linea del pie (pose de reposo): {foot}")
    print(f"fighter box {box} inside a {render_size} render "
          f"({box[2]-box[0]}x{box[3]-box[1]} px used)")

    packed = 0
    for name in wanted:
        d = os.path.join(work, name)
        if not os.path.isdir(d):
            continue
        n = pack(d, os.path.join(args.out, name + ".png"), cell_w, cell_h, box,
                 render_size, foot=foot)
        if n:
            manifest[name] = n
            packed += 1

    json.dump(dict(sorted(manifest.items())), open(frames_path, "w"), indent=1)
    print(f"packed {packed} sheets, frames.json now lists {len(manifest)}")
    print("now regenerate the clip table:  python tools/gen_clips.py "
          f"{frames_path} <anims-dir> <Fighter> > Common/Fighters/<Fighter>Clips.cs")


if __name__ == "__main__":
    main()
