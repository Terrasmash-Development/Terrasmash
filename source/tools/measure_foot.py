#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Measure where a packed fighter's feet sit, to set Fighter.FootPadding.

The draw layer anchors the sprite at (cell height - FootPadding). The renderer aims
the camera to put the standing foot line there, but lands a few pixels off, and a few
pixels is the difference between standing on the ground and hovering over it. So the
value is measured off the sheets that actually shipped rather than assumed.

Usage:  python measure_foot.py <Assets/Fighters/<Name>> [cellW] [cellH]
"""
import glob
import os
import statistics
import sys
from PIL import Image

GROUNDED = ("Wait1", "WalkMiddle", "WalkSlow", "WalkFast", "Run", "Squat", "Landing")


def main():
    d = sys.argv[1]
    cw = int(sys.argv[2]) if len(sys.argv) > 2 else 56
    ch = int(sys.argv[3]) if len(sys.argv) > 3 else 45

    bottoms = []
    for name in GROUNDED:
        p = os.path.join(d, name + ".png")
        if not os.path.exists(p):
            continue
        im = Image.open(p).convert("RGBA")
        for r in range(im.size[1] // ch):
            bb = im.crop((0, r * ch, cw, (r + 1) * ch)).getbbox()
            if bb:
                bottoms.append(bb[3])
    if not bottoms:
        sys.exit("no grounded poses found")

    foot = int(statistics.median(bottoms))
    print(f"foot line at row {foot} of {ch}  ->  FootPadding = {ch - foot}")
    print(f"(spread {min(bottoms)}..{max(bottoms)} across {len(bottoms)} grounded frames)")


if __name__ == "__main__":
    main()
