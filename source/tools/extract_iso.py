#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Extract every file from a GameCube disc image into a flat directory.

WHY THIS EXISTS. melee-pc reads loose files from the host filesystem through
src/pc/file_cache.cpp, which resolves <MELEE_FILES_DIR>/<name>. Whatever is not there
falls through to the DVD path instead, and with the DVD layer stubbed out that path
returns a garbage entry number and then a zero size, which trips
`HSD_ASSERT(0x1F2, size != 0)` in devcom.c. So the cache has to hold everything the
game asks for, not just the fighter files.

WHY NOT DolphinTool. It was used twice before and both times created DIRECTORIES named
after the files (a `PlCo.dat/` folder containing a `PlCo.dat`), which had to be flattened
by hand afterwards. The GameCube filesystem is twelve bytes per entry and a string table;
writing it out directly is less code than cleaning up after the tool.

THE FORMAT (all big-endian):
    0x0420  DOL file offset (the executable; it is not an FST entry)
    0x0424  FST offset
    0x0428  FST size
    DOL size is not in the disc header. It is the max of (section offset +
    section size) over the 18 DOL sections. BSS is not part of the file.
    The bytes are written as main.dol. A same-named FST entry is replaced.
    FST entry, 12 bytes:
        [0]      flags, 1 = directory
        [1:4]    offset of the name in the string table
        [4:8]    file: offset on the disc      directory: index of the parent
        [8:12]   file: length in bytes         directory: index just past the subtree
    Entry 0 is the root, and its length field is the number of entries, which is how
    the string table's position is found.

Usage:
    python extract_iso.py <image> <output dir> [--dry-run]
"""
import argparse
import os
import struct
import sys


def be32(buf, at):
    return struct.unpack_from(">I", buf, at)[0]


def dol_file_size(hdr):
    """Byte length of a DOL. 18 sections: offsets at 0, sizes at 0x90.
    BSS (0xD8 / 0xDC) is memory, not file bytes."""
    end = 0
    for i in range(18):
        off = be32(hdr, i * 4)
        size = be32(hdr, 0x90 + i * 4)
        if size and off + size > end:
            end = off + size
    return end


def read_dol_span(fh, image_size):
    if image_size < 0x424:
        print("short: image of %d bytes, the offset at 0x420 is missing" % image_size)
        sys.exit(0)
    fh.seek(0x420)
    dol_off = be32(fh.read(4), 0)
    if dol_off == 0 or dol_off >= image_size:
        sys.exit("no parece una imagen de GameCube: DOL en %#x" % dol_off)
    fh.seek(dol_off)
    hdr = fh.read(0xE0)
    if len(hdr) < 0xE0:
        print("short: main.dol (header %d of 224 bytes)" % len(hdr))
        sys.exit(0)
    dol_size = dol_file_size(hdr)
    if dol_size <= 0:
        sys.exit("DOL sin secciones de fichero")
    if dol_off + dol_size > image_size:
        print("short: main.dol (%d bytes asked, the image ends at %d)"
              % (dol_size, image_size - dol_off))
        sys.exit(0)
    return dol_off, dol_size


def read_fst(fh):
    fh.seek(0x0424)
    fst_offset, fst_size = struct.unpack(">II", fh.read(8))
    if fst_offset == 0 or fst_size == 0 or fst_size > 64 * 1024 * 1024:
        sys.exit("no parece una imagen de GameCube: FST en %#x, tamano %d"
                 % (fst_offset, fst_size))
    fh.seek(fst_offset)
    fst = fh.read(fst_size)
    count = be32(fst, 8)                      # la longitud de la raiz ES el numero de entradas
    if count * 12 > fst_size:
        sys.exit("FST incoherente: %d entradas no caben en %d bytes" % (count, fst_size))
    return fst, count, count * 12             # lo ultimo es donde empieza la tabla de cadenas


def name_at(fst, strings_at, off):
    end = fst.index(b"\0", strings_at + off)
    return fst[strings_at + off:end].decode("shift_jis", errors="replace")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("image")
    ap.add_argument("outdir")
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    with open(args.image, "rb") as fh:
        fh.seek(0, os.SEEK_END)
        image_size = fh.tell()
        dol_off, dol_size = read_dol_span(fh, image_size)
        fst, count, strings_at = read_fst(fh)
        print("%d entradas en el FST" % count)
        print("main.dol en %#x, %d bytes" % (dol_off, dol_size))

        if not args.dry_run:
            os.makedirs(args.outdir, exist_ok=True)

        files = dirs = written = 0
        total = 0
        collisions = []
        seen = set()

        for i in range(1, count):
            e = i * 12
            flags = fst[e]
            name_off = be32(fst, e) & 0x00FFFFFF
            a = be32(fst, e + 4)
            b = be32(fst, e + 8)
            name = name_at(fst, strings_at, name_off)

            if flags & 1:
                dirs += 1
                continue

            files += 1
            total += b

            # Plano a proposito: el juego pide los ficheros por nombre, no por ruta, y
            # resolve_loose_path en file_cache.cpp solo junta el directorio y el nombre.
            # Melee tiene nombres unicos en todo el disco, pero se comprueba igual en vez
            # de confiar.
            if name in seen:
                collisions.append(name)
                continue
            seen.add(name)

            if args.dry_run:
                continue

            fh.seek(a)
            data = fh.read(b)
            if len(data) != b:
                print("  short: %s (%d of %d bytes)" % (name, len(data), b))
            with open(os.path.join(args.outdir, name), "wb") as out:
                out.write(data)
            written += 1

        replaced = "main.dol" in seen
        if replaced:
            print("main.dol from the file table is replaced by the executable at 0x420")
        if args.dry_run:
            pass
        else:
            fh.seek(dol_off)
            data = fh.read(dol_size)
            if len(data) != dol_size:
                print("short: main.dol (%d of %d bytes)" % (len(data), dol_size))
            with open(os.path.join(args.outdir, "main.dol"), "wb") as out:
                out.write(data)
            if not replaced:
                written += 1

    print("%d ficheros, %d directorios, %.1f MB en total"
          % (files, dirs, total / (1024.0 * 1024.0)))
    if collisions:
        print("NOMBRES REPETIDOS (%d), no extraidos dos veces: %s"
              % (len(collisions), ", ".join(collisions[:8])))
    if not args.dry_run:
        print("escritos %d en %s" % (written, args.outdir))


if __name__ == "__main__":
    main()
