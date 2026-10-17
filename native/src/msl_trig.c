// SPDX-License-Identifier: GPL-3.0-or-later
/* msl_trig.c -- melee_core.dll only.
 * sinf / cosf / tanf / atanf for the DLL. Tables and the six atanf cuts
 * (BITWISE_THRESHOLD_0..3, MTB_SILVER_RATIO, MTB_SILVER_CONJ) are not in this file:
 * python3 -I gen_msl_tables.py <melee-pc-root> writes src/msl_tables.inc
 * (local, gitignored). fadds/fsubs/fdivs = double op, then single;
 * fmuls = double product, then single; fmadds = fma in double, then single.
 * Build with -ffp-contract=off.
 */
#include <stdint.h>
#include <string.h>
#if defined(__has_include)
#  if !__has_include("msl_tables.inc")
#    error "msl_tables.inc missing: python3 -I gen_msl_tables.py <melee-pc-root>"
#  endif
#endif
#include "msl_tables.inc"

static inline float B2F(uint32_t u) { float f; memcpy(&f, &u, 4); return f; }
static inline uint32_t F2B(float f) { uint32_t u; memcpy(&u, &f, 4); return u; }

static inline float p_adds(float a, float b) { return (float) ((double) a + (double) b); }
static inline float p_subs(float a, float b) { return (float) ((double) a - (double) b); }
static inline float p_muls(float a, float c) { return (float) ((double) a * (double) c); }
static inline float p_divs(float a, float b) { return (float) ((double) a / (double) b); }
static inline float p_madds(float a, float c, float b) { return (float) ((double) a * (double) c + (double) b); }
static inline float p_nmadds(float a, float c, float b) { return -(float) ((double) a * (double) c + (double) b); }
static inline float p_nmsubs(float a, float c, float b) { return -(float) ((double) a * (double) c - (double) b); }
static inline int32_t p_fctiwz(float v)
{
    double d = v;
    if (d != d) return INT32_MIN;
    if (d >= 2147483648.0) return INT32_MAX;
    if (d <= -2147483649.0) return INT32_MIN;
    return (int32_t) d;
}

/* y = x*4/pi - 2n in four parts, q = n & 3. Tables come from msl_tables.inc. */
static float msl_reduce(float x, uint32_t* q)
{
    float z = p_muls(B2F(K_2_PI), x);
    int32_t n = (F2B(x) & 0x80000000u) ? p_fctiwz(p_subs(z, B2F(K_HALF))) : p_fctiwz(p_adds(B2F(K_HALF), z));
    /* (double)(int32)(n << 1) through the 0x43300000 magic, then fsubs -> single */
    float fn = (float) (double) (int32_t) ((uint32_t) n << 1);
    float y = p_subs(x, fn);
    y = p_madds(B2F(k4pim1[0]), x, y);
    y = p_madds(B2F(k4pim1[1]), x, y);
    y = p_madds(B2F(k4pim1[2]), x, y);
    y = p_madds(B2F(k4pim1[3]), x, y);
    *q = (uint32_t) n & 3;
    return y;
}

static inline int msl_small(float y)  /* fabs + fcmpo: lt; NaN is unordered -> not small */
{
    float a = B2F(F2B(y) & 0x7fffffffu);
    return a < B2F(K_SMALL);
}

float pc_cosf(float x)
{
    uint32_t q;
    float y = msl_reduce(x, &q), y2, f1, f2, f3;
    if (msl_small(y)) return p_nmsubs(y, B2F(kquad[2 * q]), B2F(kquad[2 * q + 1]));
    y2 = p_muls(y, y);
    if (q & 1) {
        f3 = p_madds(B2F(kpoly[1]), y2, B2F(kpoly[3]));
        f3 = p_madds(y2, f3, B2F(kpoly[5]));
        f2 = p_madds(y2, f3, B2F(kpoly[7]));
        f1 = p_nmadds(y2, f2, B2F(kpoly[9]));
        f1 = p_muls(y, f1);
        return p_muls(f1, B2F(kquad[2 * q]));
    }
    f3 = p_madds(B2F(kpoly[0]), y2, B2F(kpoly[2]));
    f3 = p_madds(y2, f3, B2F(kpoly[4]));
    f2 = p_madds(y2, f3, B2F(kpoly[6]));
    f1 = p_madds(y2, f2, B2F(kpoly[8]));
    return p_muls(f1, B2F(kquad[2 * q + 1]));
}

float pc_sinf(float x)
{
    uint32_t q;
    float y = msl_reduce(x, &q), y2, f1, f2, f3;
    if (msl_small(y)) {
        f1 = p_muls(y, B2F(kquad[2 * q + 1]));
        return p_madds(B2F(kpoly[9]), f1, B2F(kquad[2 * q]));
    }
    y2 = p_muls(y, y);
    if (q & 1) {
        f3 = p_madds(B2F(kpoly[0]), y2, B2F(kpoly[2]));
        f3 = p_madds(y2, f3, B2F(kpoly[4]));
        f2 = p_madds(y2, f3, B2F(kpoly[6]));
        f1 = p_madds(y2, f2, B2F(kpoly[8]));
        return p_muls(f1, B2F(kquad[2 * q]));
    }
    f3 = p_madds(B2F(kpoly[1]), y2, B2F(kpoly[3]));
    f3 = p_madds(y2, f3, B2F(kpoly[5]));
    f2 = p_madds(y2, f3, B2F(kpoly[7]));
    f1 = p_madds(y2, f2, B2F(kpoly[9]));
    f1 = p_muls(y, f1);
    return p_muls(f1, B2F(kquad[2 * q + 1]));
}

float pc_tanf(float x)
{
    float c = pc_cosf(x);
    float s = pc_sinf(x);
    return p_divs(s, c);
}

#define K(i) B2F(katan[(i)])  /* absolute index; lookup_ptr[k] = K(idx + k), idx >= -1 */

float pc_atanf(float xin)
{
    uint32_t ux = F2B(xin) & 0x7fffffffu, sign = F2B(xin) & 0x80000000u;
    float x = B2F(ux), r, rs, r_rs, p;
    int32_t idx = -1;
    int ge = 0;
    if (x >= B2F(MTB_SILVER_RATIO)) {          /* fcmpo + cror gt|eq */
        ge = 1;
        r = p_divs(B2F(0x3f800000u), x);
    } else if (B2F(MTB_SILVER_CONJ) < x) {
        uint32_t e = ux & 0x7f800000u;
        idx = 0;
        if (e == 0x3f800000u) {
            idx = (int32_t) ux < BITWISE_THRESHOLD_2 ? 2 : 3;
            if (!((int32_t) ux < BITWISE_THRESHOLD_3)) idx += 1;
        } else if ((int32_t) e < 0x3f800000) {
            if (e == 0x3f000000u) {
                if (!((int32_t) ux < BITWISE_THRESHOLD_0)) idx = 1;
                if (!((int32_t) ux < BITWISE_THRESHOLD_1)) idx += 1;
            }
        } else if (e == 0x40000000u) {
            idx = 4;
        }
        {
            float o39 = K(idx + 39), o33 = K(idx + 33), a, b;
            r = p_divs(B2F(0x3f800000u), p_adds(o33, p_adds(x, o39)));
            a = p_nmsubs(r, K(idx + 7), o33);
            b = p_nmsubs(r, K(idx + 13), o39);
            r = p_adds(a, b);
        }
    } else {
        r = x;
    }
    rs = p_muls(r, r);
    p = p_madds(rs, K(6), K(5));
    r_rs = p_muls(r, rs);
    p = p_madds(rs, p, K(4));
    p = p_madds(rs, p, K(3));
    p = p_madds(rs, p, K(2));
    p = p_madds(rs, p, K(1));
    r = p_madds(r_rs, p, r);
    r = p_adds(r, K(idx + 27));
    r = p_adds(r, K(idx + 20));
    if (ge) {
        r = p_subs(r, B2F(0x3fc90fdbu));
        return sign ? r : -r;
    }
    return B2F(F2B(r) | sign);
}
#undef K
