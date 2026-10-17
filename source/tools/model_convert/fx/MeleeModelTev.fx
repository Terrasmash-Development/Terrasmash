// SPDX-License-Identifier: GPL-3.0-or-later
// MeleeModelTev.fx -- agent:renderer-2 (docs/ARTICLES_MODELS.md "Ronda 2 del renderer"): the TEV path of the fighter /
// article renderer (Common/Rendering/ModelTev.cs). Compiled with fxc /T fx_2_0 into ModelTevShader.cs (embedded bytes).
// For the meshes whose texture chain the BasicEffect passes cannot do (a second texture that modulates the ALPHA, with its
// own UV matrix: Peach's Toad spores, PlPe_art3 mesh 1), and for the coverage pass of the SRCCLR PE (Fox's Illusion and
// Falco's Phantasm afterimages). Source of each formula (decomp, sysdolphin/baselib):
//  * light: BasicEffect's vertex lighting with the renderer's rig (FighterLighting.LightRig: ambient + key + fill), so a
//    mesh on this path is lit exactly like its neighbours on BasicEffect; unlit meshes get the flat tint;
//  * the chain: mobj.c MObjMakeTExp + tobj.c TObjMakeTExp: prev = material diffuse / alpha, then each TObj stage
//    out = prev * (w0 + w1 * tex + w2 * texA) + tex * (w3 + w4 * texA) (BLEND, MODULATE, REPLACE, ALPHA_MASK, ADD, PASS),
//    alpha the same with 4 weights, clamped like GX's TEV; LIGHTMAP_DIFFUSE / AMBIENT stages before the light, EXT after;
//  * texture coordinates: the CPU applies each TObj's own matrix (tobj.c MakeTextureMtx, HsdMaterial.TexCoord) and gives
//    one coordinate set per stage (TEXCOORD0 / TEXCOORD1), so each stage samples at its own UV.

float4x4 WorldViewProj;

float3 Ambient;   // rig ambient (BasicEffect.AmbientLightColor)
float3 L0Dir;     // key direction (BasicEffect.DirectionalLight0.Direction) and colour
float3 L0Col;
float3 L1Dir;     // fill (zero colour when off)
float3 L1Col;
float Lit;        // 1: the lit channel (RENDER_DIFFUSE); 0: flat (Flat x material)
float3 Flat;      // the unlit tint (FighterRenderer._unlitTint)
float4 HealingOverlay; // native selected color, applied by ftMaterial_800BF6BC after the texture chain
float4 Base;      // material diffuse rgb, material alpha
float UseVertex;  // 1: RENDER_VERTEX colour multiplies the channel (as BasicEffect's VertexColorEnabled)
float4 C0w; float C0w4; float4 A0w; float Tex0On; float Tex0Pre;
float4 C1w; float C1w4; float4 A1w; float Tex1On; float Tex1Pre;
float4 AlphaCompare; // GX comp0, ref0, comp1, ref1 (byte alpha)
float AlphaOp;       // GX_AOP_AND / OR / XOR / XNOR
float AlphaOut;   // 0: the chain's alpha; 1: 1 - mean(rgb) (the coverage pass of the SRCCLR PE)

texture Tex0;
texture Tex1;
// Registers fixed so the C# side sets GraphicsDevice.SamplerStates[0] / [1] for each stage's wrap.
sampler2D S0 : register(s0) = sampler_state { Texture = <Tex0>; };
sampler2D S1 : register(s1) = sampler_state { Texture = <Tex1>; };

struct VsIn { float4 Pos : POSITION0; float3 Nrm : NORMAL0; float4 Col : COLOR0; float2 Uv0 : TEXCOORD0; float2 Uv1 : TEXCOORD1; };
struct VsOut { float4 Pos : POSITION0; float4 Col : COLOR0; float2 Uv0 : TEXCOORD0; float2 Uv1 : TEXCOORD1; float3 Light : TEXCOORD2; };

VsOut TevVS(VsIn i)
{
    VsOut o;
    o.Pos = mul(i.Pos, WorldViewProj);
    float3 n = normalize(i.Nrm);
    float3 l = Ambient + max(0, dot(n, -L0Dir)) * L0Col + max(0, dot(n, -L1Dir)) * L1Col;
    o.Light = Lit > 0.5 ? l : Flat;
    o.Col = i.Col;
    o.Uv0 = i.Uv0;
    o.Uv1 = i.Uv1;
    return o;
}

float4 Stage(float4 prev, float4 t, float4 cw, float cw4, float4 aw)
{
    float4 o;
    if (cw4 < 0) o.rgb = prev.rgb * (1 - t.rgb) + t.rgb * t.rgb;
    else o.rgb = prev.rgb * (cw.x + cw.y * t.rgb + cw.z * t.a) + t.rgb * (cw.w + cw4 * t.a);
    o.a = prev.a * (aw.x + aw.y * t.a) + t.a * (aw.z + aw.w * t.a);
    return saturate(o);
}

bool GxCompare(float a, float reference, float op)
{
    if (op < 0.5) return false;
    if (op < 1.5) return a < reference;
    if (op < 2.5) return a == reference;
    if (op < 3.5) return a <= reference;
    if (op < 4.5) return a > reference;
    if (op < 5.5) return a != reference;
    if (op < 6.5) return a >= reference;
    return true;
}

float4 TevPS(VsOut i) : COLOR0
{
    float4 c = Base;
    float4 t0 = tex2D(S0, i.Uv0);
    float4 t1 = tex2D(S1, i.Uv1);
    if (Tex0On > 0.5 && Tex0Pre > 0.5) c = Stage(c, t0, C0w, C0w4, A0w);
    if (Tex1On > 0.5 && Tex1Pre > 0.5) c = Stage(c, t1, C1w, C1w4, A1w);
    float4 ch = lerp(float4(1, 1, 1, 1), i.Col, UseVertex);
    c.rgb *= i.Light * ch.rgb;
    c.a *= ch.a;
    if (Tex0On > 0.5 && Tex0Pre < 0.5) c = Stage(c, t0, C0w, C0w4, A0w);
    if (Tex1On > 0.5 && Tex1Pre < 0.5) c = Stage(c, t1, C1w, C1w4, A1w);
    c.rgb = lerp(c.rgb, HealingOverlay.rgb, HealingOverlay.a);
    float alphaByte = floor(saturate(c.a) * 255 + 0.5);
    bool a0 = GxCompare(alphaByte, AlphaCompare.y, AlphaCompare.x);
    bool a1 = GxCompare(alphaByte, AlphaCompare.w, AlphaCompare.z);
    bool accepted = AlphaOp < 0.5 ? (a0 && a1) : AlphaOp < 1.5 ? (a0 || a1) : AlphaOp < 2.5 ? (a0 != a1) : (a0 == a1);
    clip(accepted ? 1 : -1);
    if (AlphaOut > 0.5) c.a = 1 - saturate(dot(c.rgb, float3(1, 1, 1) / 3));
    return c;
}

technique Tev { pass P0 { VertexShader = compile vs_3_0 TevVS(); PixelShader = compile ps_3_0 TevPS(); } }
