# SPDX-License-Identifier: GPL-3.0-or-later
"""gen_msl_tables.py -- write src/msl_tables.inc next to this script. Do not commit it.

katan comes from pin atan_lut (the decomp's atanf_lookup decimals), packed with
struct.pack('>f'). Those decimals may not round-trip to the disc bits. Before
this file is the one that ships, diff the 46 words against the parent table
(native-tree native/src/msl_trig.c, the katan array). If a word differs, do
not publish this generator.

BITWISE_THRESHOLD_0..3 are the hex in pin atan_thr (lbtrigf.c defines), not
decimals. MTB_SILVER_RATIO and MTB_SILVER_CONJ are packed from the two decimals
in pin atan_silver, the same way as katan. Diff those two words as well.

kquad is 8 big-endian float words at VA 0x803B9358. kpoly is 10 at VA 0x803B9378.
Both exist only on the disc: set MELEE_DOL to a local image.

k4pim1[4], K_2_PI, K_HALF and K_SMALL are float32 math, not a VA in the clone.
This script derives them (Cody-Waite split of 4/pi, float32(2/pi), 1/2,
float32(sqrt(2^-23))) and then requires each big-endian word to occur in
MELEE_DOL. MELEE_MSL_R2 is an optional override: a file outside the repo with
exactly 7 hex words, same order as above. If it is unset, nothing is read.
If MELEE_DOL is missing, nothing is written.

usage: python3 -I gen_msl_tables.py <melee-pc-root>
"""
import os, re, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pinloc

KQUAD_VA = 0x803B9358
KPOLY_VA = 0x803B9378
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "src", "msl_tables.inc")
# 22-bit head (a 24-bit field with 2 trailing zeros), then a middle piece
# whose quantum is 2^-37, then one float32 closed on bit -59.
# 59 = 36 + 23: the last piece is normalized with its leading bit on -36.
CW_BITS = 59
WORD_NAMES = (
    "k4pim1[0]", "k4pim1[1]", "k4pim1[2]", "k4pim1[3]",
    "K_2_PI", "K_HALF", "K_SMALL",
)


def dol_slice(blob, va, n):
    if len(blob) < 0xE0:
        pinloc._die("PARADA gen_msl: DOL header is shorter than 0xE0")
    for i in range(18):
        off = struct.unpack_from(">I", blob, i * 4)[0]
        addr = struct.unpack_from(">I", blob, 0x48 + i * 4)[0]
        size = struct.unpack_from(">I", blob, 0x90 + i * 4)[0]
        if size and addr <= va and va + n <= addr + size:
            start = off + (va - addr)
            if start < 0 or start + n > len(blob):
                pinloc._die("PARADA gen_msl: VA 0x%08X is past the image" % va)
            return blob[start:start + n]
    pinloc._die("PARADA gen_msl: VA 0x%08X is not in a DOL section" % va)


def words_be(blob):
    if len(blob) % 4:
        pinloc._die("PARADA gen_msl: DOL slice is not a multiple of 4")
    return [struct.unpack_from(">I", blob, i)[0] for i in range(0, len(blob), 4)]


def r2_words(path):
    parts = open(path).read().split()
    if len(parts) != 7:
        pinloc._die("PARADA gen_msl: MELEE_MSL_R2 wants 7 hex words, found %d" % len(parts))
    out = []
    for p in parts:
        if len(p) != 8 or any(c not in "0123456789abcdefABCDEF" for c in p):
            pinloc._die("PARADA gen_msl: MELEE_MSL_R2 word is not 8 hex digits")
        out.append(int(p, 16))
    return out


def c_array(name, words):
    body = ", ".join("0x%08x" % w for w in words)
    return "static const uint32_t %s[%d] = { %s };" % (name, len(words), body)


def thr_defines(raw):
    found = {}
    for name, val in re.findall(r"#define\s+(BITWISE_THRESHOLD_[0-3])\s+(0x[0-9A-Fa-f]+)", raw):
        found[name] = int(val, 16)
    want = ["BITWISE_THRESHOLD_%d" % i for i in range(4)]
    if sorted(found) != sorted(want):
        pinloc._die("PARADA gen_msl: atan_thr defines")
    return ["#define %s 0x%08xu" % (name, found[name]) for name in want]


def silver_defines(raw):
    ratio = re.search(r"silver_ratio\s*=\s*([0-9.]+)f\s*;", raw)
    conj = re.search(r"silver_ratio_conjugate\s*=\s*([0-9.]+)f\s*;", raw)
    if ratio is None or conj is None:
        pinloc._die("PARADA gen_msl: atan_silver decimals")
    def pack(text):
        return struct.unpack(">I", struct.pack(">f", float(text)))[0]
    return ["#define MTB_SILVER_RATIO 0x%08xu" % pack(ratio.group(1)),
            "#define MTB_SILVER_CONJ 0x%08xu" % pack(conj.group(1))]


def _fgcd(a, b):
    a, b = abs(a), abs(b)
    while b:
        a, b = b, a % b
    return a or 1


def _fred(n, d):
    if d < 0:
        n, d = -n, -d
    g = _fgcd(n, d)
    return (n // g, d // g)


def _fadd(a, b):
    return _fred(a[0] * b[1] + b[0] * a[1], a[1] * b[1])


def _fsub(a, b):
    return _fred(a[0] * b[1] - b[0] * a[1], a[1] * b[1])


def _fmul_int(k, f):
    return _fred(k * f[0], f[1])


def _atan_inv_bounds(k, nterms):
    """Bounds for atan(1/k). The omitted alternating tail is strictly
    smaller than the next term and has that term's sign."""
    num, den = 0, 1
    powk = k
    for n in range(nterms):
        td = (2 * n + 1) * powk
        if n % 2 == 0:
            num = num * td + den
        else:
            num = num * td - den
        den *= td
        num, den = _fred(num, den)
        powk *= k * k
    partial = (num, den)
    nxt = (1, (2 * nterms + 1) * powk)
    if nterms % 2 == 0:
        return partial, _fadd(partial, nxt)
    return _fsub(partial, nxt), partial


def _machin_bounds():
    # pi/4 = 4*atan(1/5) - atan(1/239). 4/pi = 1 / (pi/4).
    a_lo, a_hi = _atan_inv_bounds(5, 24)
    b_lo, b_hi = _atan_inv_bounds(239, 8)
    d_lo = _fsub(_fmul_int(4, a_lo), b_hi)
    d_hi = _fsub(_fmul_int(4, a_hi), b_lo)
    if d_lo[0] <= 0 or d_hi[0] <= 0:
        pinloc._die("PARADA gen_msl: Machin bracket is not positive")
    return d_lo, d_hi


def _floor_unique(lo, hi, bits):
    """floor(x * 2^bits) for every x in [lo, hi). hi is an exclusive upper bound."""
    n = (lo[0] << bits) // lo[1]
    if (lo[0] << bits) < n * lo[1]:
        pinloc._die("PARADA gen_msl: floor lower bound")
    if ((hi[0] << bits) - 1) // hi[1] != n:
        pinloc._die("PARADA gen_msl: 4/pi bracket is wider than one unit at bit -%d" % bits)
    return n


def _f32_exact_dyadic(num, q):
    """Bits of num / 2^q, which must be a normal float32 with no rounding."""
    if num <= 0:
        pinloc._die("PARADA gen_msl: dyadic is not positive")
    top = num.bit_length()
    exp = top - 1 - q
    shift = top - 24
    if shift >= 0:
        lost = num & ((1 << shift) - 1)
        sig = num >> shift
        if lost:
            pinloc._die("PARADA gen_msl: Cody-Waite piece is not an exact float32")
    else:
        sig = num << (-shift)
    if sig < (1 << 23) or sig >= (1 << 24):
        pinloc._die("PARADA gen_msl: dyadic significand")
    biased = exp + 127
    if biased <= 0 or biased >= 255:
        pinloc._die("PARADA gen_msl: dyadic exponent")
    return (biased << 23) | (sig & 0x7FFFFF)


def _f32_rn_fraction(num, den):
    """Round-to-nearest, ties to even, of the positive ratio num/den."""
    if num <= 0 or den <= 0:
        pinloc._die("PARADA gen_msl: ratio")

    def ge_pow(e):
        if e >= 0:
            return num >= (den << e)
        return (num << (-e)) >= den

    exp = num.bit_length() - den.bit_length()
    while not ge_pow(exp):
        exp -= 1
    while ge_pow(exp + 1):
        exp += 1
    scale = 23 - exp
    if scale >= 0:
        num_use = num << scale
        den_use = den
    else:
        num_use = num
        den_use = den << (-scale)
    sig = num_use // den_use
    rem = num_use - sig * den_use
    if sig < (1 << 23) or sig > (1 << 24):
        pinloc._die("PARADA gen_msl: ratio significand")
    twice = rem << 1
    if twice > den_use or (twice == den_use and (sig & 1)):
        sig += 1
    if sig == (1 << 24):
        sig >>= 1
        exp += 1
    if sig < (1 << 23) or sig >= (1 << 24):
        pinloc._die("PARADA gen_msl: ratio significand")
    biased = exp + 127
    if biased <= 0 or biased >= 255:
        pinloc._die("PARADA gen_msl: ratio exponent")
    return (biased << 23) | (sig & 0x7FFFFF)


def _f32_from_bracket(lo, hi):
    a = _f32_rn_fraction(lo[0], lo[1])
    b = _f32_rn_fraction(hi[0], hi[1])
    if a != b:
        pinloc._die("PARADA gen_msl: float32 rounding bracket straddles two floats")
    return a


def _isqrt(n):
    if n < 2:
        return n
    lo, hi = 1, 1 << ((n.bit_length() + 1) // 2)
    while lo + 1 < hi:
        mid = (lo + hi) // 2
        if mid * mid <= n:
            lo = mid
        else:
            hi = mid
    return lo


def _f32_sqrt_eps():
    """float32(sqrt(2^-23)), the small-path threshold. Power-of-two scale
    of the rounded square root, so this is ldexp(float32(sqrt(2)), -12)."""
    target = 1 << 47
    s = _isqrt(target)
    # Midpoint in the significand is s+1/2. (s+1/2)^2 = s^2 + s + 1/4,
    # so 4*target ? 4*s^2 + 4*s + 1. Ties (equal) round to even.
    left = target << 2
    right = (s * s << 2) + (s << 2) + 1
    if left > right or (left == right and (s & 1)):
        s += 1
    if s < (1 << 23) or s >= (1 << 24):
        pinloc._die("PARADA gen_msl: sqrt(2) significand")
    biased = 127 - 12
    return (biased << 23) | (s & 0x7FFFFF)


def _cody_waite_units(t_units, bits):
    """Split floor((4/pi-1) * 2^bits) into four exact float32 pieces.

    Head: chop to 2^-2, then chop the remainder to 2^-22 (24-bit field
    with the low 2 bits cleared). The tail of that 59-bit truncation is
    one middle piece on quantum 2^-37 plus one float32. The middle piece
    is the greatest multiple of 2^-37 that leaves the last piece normalized
    with its leading bit on bit -36 (a 24-bit field ending on bit -59).
    """
    if bits != CW_BITS:
        pinloc._die("PARADA gen_msl: Cody-Waite width")
    u0 = 1 << (bits - 2)
    if t_units < u0:
        pinloc._die("PARADA gen_msl: 4/pi-1 is below 1/4")
    q1 = 1 << (bits - 22)
    n1 = (t_units - u0) // q1
    u1 = n1 * q1
    residual = t_units - u0 - u1
    min_tail = 1 << (bits - 36)
    q2 = 1 << (bits - 37)
    if residual < min_tail:
        pinloc._die("PARADA gen_msl: Cody-Waite tail has no leading bit on -36")
    n2 = (residual - min_tail) // q2
    u2 = n2 * q2
    u3 = residual - u2
    if u3 < min_tail or u3 >= (1 << (bits - 35)):
        pinloc._die("PARADA gen_msl: last Cody-Waite piece is not normalized on bit -36")
    if u0 + u1 + u2 + u3 != t_units:
        pinloc._die("PARADA gen_msl: Cody-Waite pieces do not sum to 4/pi-1")
    return (
        _f32_exact_dyadic(1, 2),
        _f32_exact_dyadic(n1, 22),
        _f32_exact_dyadic(n2, 37),
        _f32_exact_dyadic(u3, bits),
    )


def derive_msl_words():
    d_lo, d_hi = _machin_bounds()
    # 4/pi - 1 = 1/D - 1, and D_lo <= pi/4 <= D_hi, so the reciprocal flips.
    one = (1, 1)
    f_lo = _fsub((d_hi[1], d_hi[0]), one)
    f_hi = _fsub((d_lo[1], d_lo[0]), one)
    if f_lo[0] <= 0 or f_hi[0] <= 0:
        pinloc._die("PARADA gen_msl: 4/pi-1 bracket")
    # truth < f_hi (Machin tails are strict), so the high bound is exclusive.
    t_units = _floor_unique(f_lo, f_hi, CW_BITS)
    four = _cody_waite_units(t_units, CW_BITS)
    two_pi_lo = (d_hi[1], d_hi[0] * 2)   # 1/(2*D_hi) <= 2/pi
    two_pi_hi = (d_lo[1], d_lo[0] * 2)
    k_2_pi = _f32_from_bracket(two_pi_lo, two_pi_hi)
    k_half = _f32_rn_fraction(1, 2)
    k_small = _f32_sqrt_eps()
    return (four[0], four[1], four[2], four[3], k_2_pi, k_half, k_small)


def _require_words(blob, words):
    for name, word in zip(WORD_NAMES, words):
        if blob.find(struct.pack(">I", word)) < 0:
            pinloc._die(
                "PARADA gen_msl: %s is not a big-endian word in MELEE_DOL. "
                "The derived constant does not match this disc. Nothing was written."
                % name)


def main(argv):
    if len(argv) != 2:
        pinloc._die("usage: python3 -I gen_msl_tables.py <melee-pc-root>")
    root = argv[1]
    head = pinloc.git_head(root)
    if head != pinloc.PIN_COMMIT:
        pinloc._die("PARADA gen_msl: HEAD %s != pin %s" % (head[:12], pinloc.PIN_COMMIT[:12]))
    span = pinloc.need(root, "atan_lut")
    cuts = thr_defines(pinloc.need(root, "atan_thr").raw)
    cuts += silver_defines(pinloc.need(root, "atan_silver").raw)
    nums = re.findall(r"[-+]?(?:\d+\.\d*|\.\d+)(?:[eE][-+]?\d+)?", span.raw)
    if len(nums) != 46:
        pinloc._die("PARADA gen_msl: atan_lut has %d decimals, want 46" % len(nums))
    katan = [struct.unpack(">I", struct.pack(">f", float(s)))[0] for s in nums]
    dol = os.environ.get("MELEE_DOL", "").strip()
    if not dol or not os.path.isfile(dol):
        pinloc._die(
            "PARADA gen_msl: falta MELEE_DOL (main.dol). "
            "Ejecuta Setup-Terrasmash.bat o define MELEE_DOL. Nothing was written.")
    image = open(dol, "rb").read()
    kquad = words_be(dol_slice(image, KQUAD_VA, 32))
    kpoly = words_be(dol_slice(image, KPOLY_VA, 40))
    if len(kquad) != 8 or len(kpoly) != 10:
        pinloc._die("PARADA gen_msl: unexpected DOL word count")
    derived = derive_msl_words()
    _require_words(image, derived)
    r2 = os.environ.get("MELEE_MSL_R2", "").strip()
    if r2:
        four = tuple(r2_words(r2))
        how = "override MELEE_MSL_R2"
    else:
        four = derived
        how = "derived"
    lines = [
        "/* GENERATED by gen_msl_tables.py. Local file. Do not commit. */",
        "#define MTB_MSL_TABLES 1",
        c_array("k4pim1", four[:4]),
        c_array("kquad", kquad),
        c_array("kpoly", kpoly),
        "#define K_2_PI 0x%08xu" % four[4],
        "#define K_HALF 0x%08xu" % four[5],
        "#define K_SMALL 0x%08xu" % four[6],
    ]
    lines.extend(cuts)
    lines.append(c_array("katan", katan))
    lines.append("")
    text = "\n".join(lines)
    open(OUT, "w", newline="\n").write(text)
    print("gen_msl: wrote %s (%d katan, %d kquad, %d kpoly, 7 words %s)"
          % (OUT, len(katan), len(kquad), len(kpoly), how))
    print("gen_msl: diff the 46 katan words and MTB_SILVER_RATIO / MTB_SILVER_CONJ "
          "against the parent table before publishing this generator")


if __name__ == "__main__":
    main(sys.argv)
