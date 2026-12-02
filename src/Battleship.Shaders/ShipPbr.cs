using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using YotsubaShader.SpirvSyntax.Resources.Types;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;

namespace Battleship.Shaders;

public struct PbrVsOut
{
    [BuiltIn_Position]
    public vec4 Position;
    [Location(0)] public vec3 WorldPos;
    [Location(1)] public vec3 Normal;
    [Location(2)] public vec2 Uv;
    [Location(3)] public vec4 Tangent;
    [Location(4)] public vec4 Inst;
}

public struct PbrFsIn
{
    [Location(0)] public vec3 WorldPos;
    [Location(1)] public vec3 Normal;
    [Location(2)] public vec2 Uv;
    [Location(3)] public vec4 Tangent;
    [Location(4)] public vec4 Inst;
}

/// <summary>
/// Textured PBR ship shader for Tripo GLB models.
/// Set 0: b0 SceneGlobals, b3 instances (pos xyz, yaw | scale, flash, pitch, roll).
/// Set 1 (per model): b0 vertices (12 floats: pos, normal, uv, tangent), b1 albedo, b2 normal, b3 metal-rough (G rough, B metal).
/// </summary>
public class ShipPbr
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(0)] [Binding(3)]
    public float[] Inst;

    [StorageBuffer] [DescriptorSet(1)] [Binding(0)]
    public float[] Verts;

    [DescriptorSet(1)] [Binding(1)]
    public sampler2D Albedo;

    [DescriptorSet(1)] [Binding(2)]
    public sampler2D NormalMap;

    [DescriptorSet(1)] [Binding(3)]
    public sampler2D MetalRough;

    [ShaderStage(Stage.Vertex)]
    public PbrVsOut Vertex([BuiltIn_VertexIndex] int id, [BuiltIn_InstanceIndex] int inst)
    {
        int b = id * 12;
        vec3 lp = vec3(Verts[b], Verts[b + 1], Verts[b + 2]);
        vec3 ln = vec3(Verts[b + 3], Verts[b + 4], Verts[b + 5]);
        vec2 uv = vec2(Verts[b + 6], Verts[b + 7]);
        vec3 lt = vec3(Verts[b + 8], Verts[b + 9], Verts[b + 10]);

        int ib = inst * 8;
        vec3 ipos = vec3(Inst[ib], Inst[ib + 1], Inst[ib + 2]);
        float yaw = Inst[ib + 3];
        float scale = Inst[ib + 4];
        float flash = Inst[ib + 5];
        float pitch = Inst[ib + 6];
        float roll = Inst[ib + 7];

        float cy = Cos(yaw); float sy = Sin(yaw);
        float cp = Cos(pitch); float sp = Sin(pitch);
        float cr = Cos(roll); float sr = Sin(roll);

        // local -> roll (around Z) -> pitch (around X) -> yaw (around Y)
        vec3 r1 = vec3(lp.X * cr - lp.Y * sr, lp.X * sr + lp.Y * cr, lp.Z);
        vec3 r2 = vec3(r1.X, r1.Y * cp - r1.Z * sp, r1.Y * sp + r1.Z * cp);
        vec3 wp = vec3(r2.X * cy + r2.Z * sy, r2.Y, -r2.X * sy + r2.Z * cy) * scale + ipos;

        vec3 n1 = vec3(ln.X * cr - ln.Y * sr, ln.X * sr + ln.Y * cr, ln.Z);
        vec3 n2 = vec3(n1.X, n1.Y * cp - n1.Z * sp, n1.Y * sp + n1.Z * cp);
        vec3 wn = vec3(n2.X * cy + n2.Z * sy, n2.Y, -n2.X * sy + n2.Z * cy);

        vec3 t1 = vec3(lt.X * cr - lt.Y * sr, lt.X * sr + lt.Y * cr, lt.Z);
        vec3 t2 = vec3(t1.X, t1.Y * cp - t1.Z * sp, t1.Y * sp + t1.Z * cp);
        vec3 wt = vec3(t2.X * cy + t2.Z * sy, t2.Y, -t2.X * sy + t2.Z * cy);

        vec3 v = wp - vec3(G.CamPos.X, G.CamPos.Y, G.CamPos.Z);
        float x = OpDot(v, vec3(G.CamRight.X, G.CamRight.Y, G.CamRight.Z));
        float y = OpDot(v, vec3(G.CamUp.X, G.CamUp.Y, G.CamUp.Z));
        float z = OpDot(v, vec3(G.CamFwd.X, G.CamFwd.Y, G.CamFwd.Z));

        vec4 clip;
        clip.X = x / (G.Proj.X * G.Proj.Y);
        clip.Y = -y / G.Proj.X;
        clip.Z = (z * G.Proj.W - G.Proj.Z * G.Proj.W) / (G.Proj.W - G.Proj.Z);
        clip.W = z;

        PbrVsOut o;
        o.Position = clip;
        o.WorldPos = wp;
        o.Normal = wn;
        o.Uv = uv;
        o.Tangent = vec4(wt.X, wt.Y, wt.Z, Verts[b + 11]);
        o.Inst = vec4(flash, scale, 0.0f, 0.0f);
        return o;
    }

    static vec3 Aces(vec3 x)
    {
        vec3 a = x * (x * 2.51f + vec3(0.03f, 0.03f, 0.03f));
        vec3 d = x * (x * 2.43f + vec3(0.59f, 0.59f, 0.59f)) + vec3(0.14f, 0.14f, 0.14f);
        return vec3(FClamp(a.X / d.X, 0.0f, 1.0f), FClamp(a.Y / d.Y, 0.0f, 1.0f), FClamp(a.Z / d.Z, 0.0f, 1.0f));
    }

    static float Hash21(vec2 p)
    {
        return Fract((Fract(p.X * 0.1031f) + Fract(p.Y * 0.1030f) + 0.5f) * (Fract(p.X * 0.0973f + p.Y * 0.1099f) + 33.33f) * 7.31f + p.X * p.Y * 0.0173f);
    }

    /// <summary>Tier colour: the same hue walk as Armory.TintFor so the shop card and the projectile agree.</summary>
    static vec3 TierTint(float kind, float style)
    {
        float h = Fract(style * 0.137f + kind * 0.31f);
        float s = FClamp(0.8f + 0.01f * style, 0.0f, 1.0f);
        float r = FClamp(FAbs(h * 6.0f - 3.0f) - 1.0f, 0.0f, 1.0f);
        float g = FClamp(2.0f - FAbs(h * 6.0f - 2.0f), 0.0f, 1.0f);
        float b = FClamp(2.0f - FAbs(h * 6.0f - 4.0f), 0.0f, 1.0f);
        return vec3(1.0f - s + r * s, 1.0f - s + g * s, 1.0f - s + b * s) * 0.95f;
    }

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(PbrFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Albedo, i.Uv);
        vec3 albedo = vec3(tex.X, tex.Y, tex.Z);   // texture is uploaded as sRGB: already linear here
        vec4 mr = OpImageSampleImplicitLod(MetalRough, i.Uv);
        float rough = FClamp(mr.Y, 0.08f, 1.0f);
        float metal = FClamp(mr.Z, 0.0f, 1.0f);

        vec3 nv = Normalize(i.Normal);
        vec3 tv = Normalize(vec3(i.Tangent.X, i.Tangent.Y, i.Tangent.Z));
        tv = Normalize(tv - nv * OpDot(tv, nv));
        vec3 bv = Cross(nv, tv) * i.Tangent.W;
        vec4 nm = OpImageSampleImplicitLod(NormalMap, i.Uv);
        vec3 nt = vec3(nm.X * 2.0f - 1.0f, nm.Y * 2.0f - 1.0f, nm.Z * 2.0f - 1.0f);
        vec3 n = Normalize(tv * nt.X + bv * nt.Y + nv * nt.Z);

        vec3 camPos = vec3(G.CamPos.X, G.CamPos.Y, G.CamPos.Z);
        vec3 v = Normalize(camPos - i.WorldPos);
        float sm = G.Cin0.X;
        vec3 l = Normalize(FMix(vec3(-0.45f, 0.75f, -0.5f), vec3(G.Cin1.X, G.Cin1.Y, G.Cin1.Z), sm));
        vec3 h = Normalize(l + v);
        float nl = FClamp(OpDot(n, l), 0.0f, 1.0f);
        float nh = FClamp(OpDot(n, h), 0.0f, 1.0f);
        float nvd = FClamp(OpDot(n, v), 0.001f, 1.0f);
        float vh = FClamp(OpDot(v, h), 0.0f, 1.0f);

        // GGX
        float a = rough * rough;
        float a2 = a * a;
        float dd = nh * nh * (a2 - 1.0f) + 1.0f;
        float D = a2 / (3.14159265f * dd * dd);
        float k = (rough + 1.0f) * (rough + 1.0f) / 8.0f;
        float Gv = (nvd / (nvd * (1.0f - k) + k)) * (nl / (nl * (1.0f - k) + k));
        vec3 f0 = FMix(vec3(0.04f, 0.04f, 0.04f), albedo, metal);
        float fw = Pow(1.0f - vh, 5.0f);
        vec3 F = f0 + (vec3(1.0f, 1.0f, 1.0f) - f0) * fw;
        vec3 spec = F * (D * Gv / (4.0f * nvd * nl + 0.001f));
        vec3 kd = (vec3(1.0f, 1.0f, 1.0f) - F) * (1.0f - metal);

        vec3 sunCol = FMix(vec3(3.2f, 2.9f, 2.5f), vec3(5.2f, 4.8f, 4.2f), sm);
        vec3 direct = (kd * albedo / 3.14159265f + spec) * sunCol * nl;

        // hemispheric ambient: sky from above, teal sea bounce from below
        float up = n.Y * 0.5f + 0.5f;
        vec3 sky = FMix(vec3(0.42f, 0.58f, 0.82f), vec3(0.015f, 0.02f, 0.04f), sm);
        vec3 sea = FMix(vec3(0.04f, 0.16f, 0.22f), vec3(0.06f, 0.15f, 0.32f), sm);
        vec3 amb = FMix(sea, sky, up) * albedo * kd * 1.1f;

        // analytic environment reflection (sky gradient + sun glint)
        vec3 r = Reflect(vec3(-v.X, -v.Y, -v.Z), n);
        float ry = FClamp(r.Y, -1.0f, 1.0f);
        vec3 envSky = FMix(vec3(0.55f, 0.72f, 0.9f), vec3(0.18f, 0.34f, 0.7f), FClamp(ry, 0.0f, 1.0f));
        vec3 env = FMix(vec3(0.04f, 0.18f, 0.24f), envSky, SmoothStep(-0.15f, 0.1f, ry));
        env = FMix(env, FMix(vec3(0.08f, 0.2f, 0.45f), vec3(0.01f, 0.012f, 0.025f), SmoothStep(-0.5f, 0.3f, ry)), sm);
        float fe = Pow(1.0f - nvd, 5.0f);
        vec3 fenv = f0 + (vec3(1.0f, 1.0f, 1.0f) - f0) * fe * (1.0f - rough);
        vec3 refl = env * fenv * (1.0f - rough * 0.65f);

        vec3 col = direct + amb + refl;

        // atmospheric haze toward the horizon
        float dist = Length(camPos - i.WorldPos);
        float fog = 1.0f - Exp2(-dist * 0.0035f);
        col = FMix(col, vec3(0.45f, 0.62f, 0.78f), FClamp(fog, 0.0f, 0.6f) * (1.0f - sm));

        // munition variants: instance code = kind*20 + style (+ hit flash fraction). Style 0 is the stock model.
        float code = Floor(i.Inst.X + 0.001f);
        float flash = i.Inst.X - code;
        float kind = Floor(code / 20.0f);
        float style = code - kind * 20.0f;
        float on = Step(0.5f, style);
        float uniq = Step(15.5f, style);          // tiers 16-19 have their own Tripo model: keep its texture, add only rim glow + halo
        float paint = on * (1.0f - uniq);
        float tier = style / 19.0f;
        float ts = G.Misc.X;
        vec3 tint = TierTint(kind, style);
        float pat = style - 5.0f * Floor(style / 5.0f);
        // 1) paint coat: pull the albedo toward the tier colour (stronger with tier)
        float lum = col.X * 0.3f + col.Y * 0.59f + col.Z * 0.11f;
        col = FMix(col, tint * tint * (0.12f + lum * 0.85f), paint * (0.8f + 0.2f * tier));
        // 2) fresnel rim light
        float rim = Pow(1.0f - nvd, 3.0f);
        col = col + tint * tint * rim * (1.6f + 4.5f * tier) * on * (1.0f - 0.45f * uniq);
        // 3) energy veins scrolling along the body (pattern 1)
        float vein = SmoothStep(0.55f, 0.95f, Sin(i.Uv.Y * 60.0f + Sin(i.Uv.X * 25.0f) * 2.0f - ts * 5.0f) * 0.5f + 0.5f);
        col = col + tint * vein * FClamp(1.0f - FAbs(pat - 1.0f), 0.0f, 1.0f) * 4.0f * paint;
        // 4) scanlines / hologram stripes (pattern 2)
        float scan = Step(0.55f, Fract(i.Uv.X * 40.0f + i.Uv.Y * 12.0f - ts * 1.5f));
        col = col + tint * scan * FClamp(1.0f - FAbs(pat - 2.0f), 0.0f, 1.0f) * 2.4f * paint;
        // 5) pulsing plasma core (pattern 3)
        float plasma = 0.5f + 0.5f * Sin(ts * 7.0f + i.Uv.X * 14.0f + i.Uv.Y * 9.0f);
        col = col + tint * plasma * plasma * FClamp(1.0f - FAbs(pat - 3.0f), 0.0f, 1.0f) * 3.2f * paint;
        // 6) hot shimmer / spark noise (pattern 4 and every tier above 14)
        float spark = Step(0.93f, Hash21(Floor(i.Uv * 140.0f) + Floor(ts * 9.0f)));
        col = col + vec3(1.0f, 0.95f, 0.8f) * spark * FClamp(1.0f - FAbs(pat - 4.0f) + Step(14.5f, style), 0.0f, 1.0f) * 1.8f * paint;
        // 7) tier halo: a faint extra glow on the top tiers
        col = col + tint * Step(14.5f, style) * (0.5f + 0.4f * Sin(ts * 3.0f)) * on;

        // hit flash
        col = col + vec3(1.2f, 0.55f, 0.25f) * flash;

        vec3 tm = Aces(col);
        return vec4(Pow(tm.X, 0.4545f), Pow(tm.Y, 0.4545f), Pow(tm.Z, 0.4545f), 1.0f);
    }
}
