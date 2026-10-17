// SPDX-License-Identifier: GPL-3.0-or-later
// MeleeEffects.fx -- agent:w1-effects: the two pixel pipelines of Melee's effects, for the mod's effects renderer
// (Common/Rendering/EffectsRenderer.cs). Compiled with fxc /T fx_2_0 into EffectsShader.cs (embedded bytes).
// Source of each formula (decomp, sysdolphin/baselib):
//  * Particle: psdisptev.c psSetupTev. With a texture, colour = lerp(B, A, tex) per channel, where A/B are TEV
//    registers C0/C1 (prim/env) or the rasterised colour, then x M (the other TEV stages: material colour, trail alpha).
//    Without a texture the C# side binds a 1x1 white texture, so lerp(B, A, 1) = A. Alpha compare: GXSetAlphaCompare
//    with the particle's mode and refs (psdisp.c psDispParticles).
//  * Model: mobj.c MObjMakeTExp + tobj.c TObjMakeTExp for up to two textures: base = material diffuse / alpha (or the
//    vertex colour with RENDER_VERTEX), then each texture stage out = prev * (w0 + w1 * tex + w2 * texA) + tex * (w3 + w4 *
//    texA) (BLEND, MODULATE, REPLACE, ALPHA_MASK, ADD, PASS all fit), alpha the same with 4 weights; UV = the TObj matrix
//    (tobj.c MakeTextureMtx) applied to the raw texcoord.

float4x4 WorldViewProj;

texture Tex0;
texture Tex1;
// Registers fixed so the C# side can set GraphicsDevice.SamplerStates[0] / [1] for wrap and filter.
sampler2D S0 : register(s0) = sampler_state { Texture = <Tex0>; };
sampler2D S1 : register(s1) = sampler_state { Texture = <Tex1>; };

// ---- particles ----
struct PVsIn { float4 Pos : POSITION0; float4 A : COLOR0; float4 B : COLOR1; float2 Uv : TEXCOORD0; float4 M : TEXCOORD1; float4 Cmp : TEXCOORD2; };
struct PVsOut { float4 Pos : POSITION0; float4 A : COLOR0; float4 B : COLOR1; float2 Uv : TEXCOORD0; float4 M : TEXCOORD1; float4 Cmp : TEXCOORD2; };

PVsOut ParticleVS(PVsIn i)
{
    PVsOut o;
    o.Pos = mul(i.Pos, WorldViewProj);
    o.A = i.A; o.B = i.B; o.Uv = i.Uv; o.M = i.M; o.Cmp = i.Cmp;
    return o;
}

// GXCompare: 0 never, 1 less, 2 equal, 3 lequal, 4 greater, 5 nequal, 6 gequal, 7 always (on 8-bit values).
float Compare(float a, float r, float c)
{
    float lt = a < r ? 1 : 0, eq = abs(a - r) < 0.5 ? 1 : 0, gt = a > r ? 1 : 0;
    if (c < 0.5) return 0;
    if (c < 1.5) return lt;
    if (c < 2.5) return eq;
    if (c < 3.5) return max(lt, eq);
    if (c < 4.5) return gt;
    if (c < 5.5) return 1 - eq;
    if (c < 6.5) return max(gt, eq);
    return 1;
}

float4 ParticlePS(PVsOut i) : COLOR0
{
    float4 t = tex2D(S0, i.Uv);
    float4 c = lerp(i.B, i.A, t) * i.M;
    // Cmp = (ref0, ref1, comp0 + 8 * comp1, op) in 0..255 units; op 0 AND, 1 OR, 2 XOR, 3 XNOR.
    float a8 = floor(saturate(c.a) * 255 + 0.5);
    float c1 = floor(i.Cmp.z / 8 + 0.01), c0 = i.Cmp.z - 8 * c1;
    float p0 = Compare(a8, i.Cmp.x, c0), p1 = Compare(a8, i.Cmp.y, c1), ok;
    if (i.Cmp.w < 0.5) ok = p0 * p1;
    else if (i.Cmp.w < 1.5) ok = max(p0, p1);
    else if (i.Cmp.w < 2.5) ok = abs(p0 - p1);
    else ok = 1 - abs(p0 - p1);
    clip(ok - 0.5);
    return c;
}

// ---- effect models ----
float4 Base;      // material diffuse rgb, material alpha (when not UseVertex)
float UseVertex;  // 1: the base colour is the vertex colour (RENDER_VERTEX)
float UseVertexA; // 1: the base alpha is the vertex alpha (RENDER_VERTEX without RENDER_ALPHA_MAT)
float4 C0w; float C0w4; float4 A0w; float4 T0r0; float4 T0r1; float Tex0On; float Tex0Src;
float4 C1w; float C1w4; float4 A1w; float4 T1r0; float4 T1r1; float Tex1On; float Tex1Src;
// tobj.c MakeColorGenTExp (HSD_TObjTev): the texture's own TEV stage. Each colour input a..d = TcT * tex.rgb + TcA *
// tex.aaa + TcK (konst / tev0 / tev1 / 1 / 1/2 resolved on the CPU); out = (d +- lerp(a, b, c) + bias) * scale, clamped.
float4 Tc0T; float4 Tc0A; float4 Tc0Ka; float4 Tc0Kb; float4 Tc0Kc; float4 Tc0Kd; float4 Ta0T; float4 Ta0K; float4 Tc0Op; float4 Ta0Op; float Tev0C; float Tev0A;
float4 Tc1T; float4 Tc1A; float4 Tc1Ka; float4 Tc1Kb; float4 Tc1Kc; float4 Tc1Kd; float4 Ta1T; float4 Ta1K; float4 Tc1Op; float4 Ta1Op; float Tev1C; float Tev1A;

struct MVsIn { float4 Pos : POSITION0; float4 Col : COLOR0; float2 Uv0 : TEXCOORD0; float2 Uv1 : TEXCOORD1; };
struct MVsOut { float4 Pos : POSITION0; float4 Col : COLOR0; float2 Uv0 : TEXCOORD0; float2 Uv1 : TEXCOORD1; };

MVsOut ModelVS(MVsIn i)
{
    MVsOut o;
    o.Pos = mul(i.Pos, WorldViewProj);
    o.Col = i.Col; o.Uv0 = i.Uv0; o.Uv1 = i.Uv1;
    return o;
}

float4 Stage(float4 prev, float4 t, float4 cw, float cw4, float4 aw)
{
    float4 o;
    o.rgb = prev.rgb * (cw.x + cw.y * t.rgb + cw.z * t.a) + t.rgb * (cw.w + cw4 * t.a);
    o.a = prev.a * (aw.x + aw.y * t.a) + t.a * (aw.z + aw.w * t.a);
    return saturate(o);
}

float4 TObjTev(float4 t, float4 cT, float4 cA, float4 ka, float4 kb, float4 kc, float4 kd, float4 cop, float4 aT, float4 aK, float4 aop, float onC, float onA)
{
    float4 o = t;
    if (onC > 0.5) {
        float3 a = cT.x * t.rgb + cA.x * t.aaa + ka.rgb, b = cT.y * t.rgb + cA.y * t.aaa + kb.rgb;
        float3 c = cT.z * t.rgb + cA.z * t.aaa + kc.rgb, d = cT.w * t.rgb + cA.w * t.aaa + kd.rgb;
        float3 r = (d + cop.x * lerp(a, b, c) + cop.y) * cop.z;
        o.rgb = cop.w > 0.5 ? saturate(r) : r;
    }
    if (onA > 0.5) {
        float4 v = aT * t.a + aK;
        float r = (v.w + aop.x * lerp(v.x, v.y, v.z) + aop.y) * aop.z;
        o.a = aop.w > 0.5 ? saturate(r) : r;
    }
    return o;
}

float4 ModelPS(MVsOut i) : COLOR0
{
    float4 c;
    c.rgb = lerp(Base.rgb, i.Col.rgb, UseVertex);
    c.a = lerp(Base.a, i.Col.a, UseVertexA);
    if (Tex0On > 0.5) {
        float3 s = float3(Tex0Src > 0.5 ? i.Uv1 : i.Uv0, 1);
        float4 t = TObjTev(tex2D(S0, float2(dot(T0r0.xyz, s), dot(T0r1.xyz, s))), Tc0T, Tc0A, Tc0Ka, Tc0Kb, Tc0Kc, Tc0Kd, Tc0Op, Ta0T, Ta0K, Ta0Op, Tev0C, Tev0A);
        c = Stage(c, t, C0w, C0w4, A0w);
    }
    if (Tex1On > 0.5) {
        float3 s = float3(Tex1Src > 0.5 ? i.Uv1 : i.Uv0, 1);
        float4 t = TObjTev(tex2D(S1, float2(dot(T1r0.xyz, s), dot(T1r1.xyz, s))), Tc1T, Tc1A, Tc1Ka, Tc1Kb, Tc1Kc, Tc1Kd, Tc1Op, Ta1T, Ta1K, Ta1Op, Tev1C, Tev1A);
        c = Stage(c, t, C1w, C1w4, A1w);
    }
    return c;
}

technique Particle { pass P0 { VertexShader = compile vs_3_0 ParticleVS(); PixelShader = compile ps_3_0 ParticlePS(); } }
technique Model { pass P0 { VertexShader = compile vs_3_0 ModelVS(); PixelShader = compile ps_3_0 ModelPS(); } }
