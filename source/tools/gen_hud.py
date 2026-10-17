#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Pack Melee's own HUD textures into the sheets the mod draws.

The percent display has to BE Melee's, not something that resembles it, so the digits
come out of the game's own interface file rather than being drawn by hand.

Where they live, which took finding: IfAll.usd has a root called `DmgNum_scene_models`,
but walking its model finds exactly one "0". Melee shows ten different digits with a
single object by animating the material's texture, so the other nine are in the scene
description's MaterialAnimations, reachable as
    HSD_SOBJ -> JOBJDescs[] -> MaterialAnimations[] -> HSD_MatAnim -> HSD_TexAnim.ToTOBJs()
tools/HudCli (in the HSDRaw tree) does that walk; this script packs what it produced.

Usage:
    python gen_hud.py <HudCli out dir with digits> <HudCli out dir with the rest> <mod Assets/HUD>
"""
import glob
import json
import os
import re
import sys

from PIL import Image

DIGIT_GLOB = "*_d2_mat0_f0*.png"      # the animated damage digits, 0 through 9
PERCENT_GLOB = "*DmgNum*32x24*.png"   # the % sign (DmgMrk is the Smash logo)
STOCK_GLOB = "*Stc_scemdls*24x24*.png"  # the head that counts your stocks


def pick(folder, pattern):
    hits = sorted(glob.glob(os.path.join(folder, pattern)))
    return hits


def trim_uniform(images):
    """Crop every image by the same box, so the digits keep their relative widths."""
    left = top = 10 ** 9
    right = bottom = -10 ** 9
    for im in images:
        bb = im.getbbox()
        if not bb:
            continue
        left = min(left, bb[0]); top = min(top, bb[1])
        right = max(right, bb[2]); bottom = max(bottom, bb[3])
    if right < 0:
        return images, (0, 0, images[0].width, images[0].height)
    box = (left, top, right, bottom)
    return [im.crop(box) for im in images], box


def main():
    digits_dir, rest_dir, out_dir = sys.argv[1:4]
    os.makedirs(out_dir, exist_ok=True)

    files = pick(digits_dir, DIGIT_GLOB)[:10]
    if len(files) < 10:
        sys.exit(f"expected 10 digits, found {len(files)}")

    images = [Image.open(f).convert("RGBA") for f in files]
    images, box = trim_uniform(images)
    w, h = images[0].size

    # One column, index 0..9, which is how the mod indexes a digit.
    sheet = Image.new("RGBA", (w, h * 10), (0, 0, 0, 0))
    for i, im in enumerate(images):
        sheet.paste(im, (0, i * h))
    sheet.save(os.path.join(out_dir, "Digits.png"))
    print(f"Digits.png  {w}x{h} per cell, 10 cells (trimmed from {box})")

    manifest = {"digitWidth": w, "digitHeight": h}

    for name, pattern, folder in (("Percent", PERCENT_GLOB, rest_dir),
                                  ("Stock", STOCK_GLOB, rest_dir)):
        hits = pick(folder, pattern)
        if not hits:
            print(f"{name}: not found ({pattern})")
            continue
        im = Image.open(hits[0]).convert("RGBA")
        bb = im.getbbox()
        if bb:
            im = im.crop(bb)
        im.save(os.path.join(out_dir, name + ".png"))
        manifest[name.lower() + "Width"] = im.width
        manifest[name.lower() + "Height"] = im.height
        print(f"{name}.png  {im.width}x{im.height}  <- {os.path.basename(hits[0])}")

    json.dump(manifest, open(os.path.join(out_dir, "hud.json"), "w"), indent=1)


if __name__ == "__main__":
    main()
