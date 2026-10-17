// SPDX-License-Identifier: GPL-3.0-or-later
/* core/src/ppc_fma.c -- agent:engine-fma-fix, 2026-10-09.
 *
 * A correctly rounded single-precision fused multiply-add for melee_core.dll.
 *
 * Why. aurora emulates the Gekko's fused single-precision instructions (fnmsubs in ppc_rsqrte,
 * extern/aurora/include/dolphin/ppc_math.h; ps_madd / ps_sum0 in PSVECSquareMag, mtx/vec.c) with
 * fmaf(). On Linux that is glibc's fmaf: one rounding of the exact a*b+c, which is what the
 * PowerPC instruction does. The mingw-w64 CRT's fmaf (libmingwex.a, member fmaf.o) splits the
 * operands into halves and adds the partial products in float, rounding several times. For the
 * normal of the 150-unit floor line of Final Destination it gave normal.y = 3F800001 where Melee
 * gives 3F7FFFFF (docs/VERIFY_engine_api_v2.md, section 4), and positions drifted from frame 1529.
 *
 * What. This object is linked before the CRT archives, so the linker takes this fmaf and never
 * pulls libmingwex's. Nothing in aurora, the game library or the Linux port changes.
 *
 * How. a*b of two floats is exact in double (24 + 24 <= 53 significant bits; no overflow or
 * underflow is possible). p + c is rounded to double; TwoSum (Knuth) gives the exact error e
 * with p + c == s + e. If e != 0 and s is even, s steps one ulp towards the exact value: that is
 * round-to-odd at 53 bits. Round-to-odd at precision p' followed by one round-to-nearest at
 * precision p <= p' - 2 equals a single round-to-nearest of the exact value, and 53 >= 24 + 2.
 * Plain (float)fma((double)a, (double)b, (double)c) rounds twice (to nearest double, then to
 * nearest float) and is wrong when the first rounding lands exactly on a float midpoint, e.g.
 * a = 1 + 2^-20, b = 0.5 * (1 - 2^-20), c = 8388609: exact = 8388609.5 - 2^-41, so the correct
 * float is 8388609, but the double rounds to the tie 8388609.5 and then to even, 8388610.
 *
 * Compiled with the game's flags (-O2 -ffp-contract=off -fno-fast-math, SSE2 doubles), so the
 * compiler neither contracts nor reassociates TwoSum. No headers: the game's include path holds
 * the MSL math.h.
 */
#ifndef PPC_FMA_NAME
#define PPC_FMA_NAME fmaf
#endif

float PPC_FMA_NAME(float a, float b, float c);

float PPC_FMA_NAME(float a, float b, float c)
{
    double p = (double)a * (double)b; /* exact for finite a, b */
    double s = p + (double)c;         /* round to nearest double */
    unsigned long long u;
    __builtin_memcpy(&u, &s, sizeof u);
    if ((u & 0x7FF0000000000000ULL) == 0x7FF0000000000000ULL) {
        return (float)s; /* inf or NaN: the IEEE result already */
    }
    if ((u & 1ULL) == 0) {
        double bv = s - p; /* TwoSum: p + c == s + e exactly */
        double e = (p - (s - bv)) + ((double)c - bv);
        if (e != 0.0) {
            /* inexact and even: one ulp towards the exact value (round-to-odd). s != 0 here,
             * because a sum that rounds to zero is exact. */
            if ((e > 0.0) == (s > 0.0)) {
                u += 1;
            } else {
                u -= 1;
            }
            __builtin_memcpy(&s, &u, sizeof s);
        }
    }
    return (float)s;
}
