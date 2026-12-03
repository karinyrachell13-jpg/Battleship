using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using YotsubaShader.SpirvSyntax.Resources.Types;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;
using YotsubaShader.HlslSyntax;

namespace Battleship.Shaders;

/// <summary>
/// The sea shaded from PRECOMPUTED lighting (no ray tracing at run time). Two baked seamless wave tiles (slope, height, sun visibility x cavity occlusion
/// found offline by marching rays over the height field) are sampled with mip LOD and scrolled by the CPU; a baked spherical-harmonics light probe gives the
/// sky irradiance. Only the view-dependent terms (fresnel, sun glint, fog) are evaluated per pixel. Not used by the strike cinematic, which keeps the
/// analytic <see cref="OceanC"/>.
/// Set 0: 0 SceneGlobals, 1 swell tile, 2 chop tile, 3 destination buffer.
/// </summary>
public class OceanBakedC
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [DescriptorSet(0)] [Binding(1)]
    public sampler2D TexL;

    [DescriptorSet(0)] [Binding(2)]
    public sampler2D TexH;

    [StorageBuffer] [DescriptorSet(0)] [Binding(3)]
    public uint[] Dst;

    vec3 Aces(vec3 x)
    {
        return FClamp((x * (x * 2.51f + vec3(0.03f))) / (x * (x * 2.43f + vec3(0.59f)) + vec3(0.14f)), 0.0f, 1.0f);
    }

    vec3 Sky(vec3 d, vec3 sunDir)
    {
        float y = FClamp(d.Y, 0.0f, 1.0f);
        vec3 horizon = vec3(0.62f, 0.76f, 0.88f);
        vec3 zenith = vec3(0.10f, 0.26f, 0.55f);
        vec3 col = FMix(horizon, zenith, Pow(y, 0.55f));
        float s = FClamp(OpDot(d, sunDir), 0.0f, 1.0f);
        col += vec3(1.0f, 0.85f, 0.6f) * (Pow(s, 900.0f) * 6.0f);
        return col;
    }

    public float ShadowAt(vec2 q, vec4 a, vec4 b)
    {
        vec2 d = q - vec2(a.X, a.Y);
        float along = d.X * a.Z + d.Y * a.W;
        float side = d.X * a.W - d.Y * a.Z;
        float hl = FMax(b.X, 0.001f);
        float hb = FMax(b.Y, 0.001f);
        float e = (along * along) / (hl * hl) + (side * side) / (hb * hb);
        return b.Z * (1.0f - SmoothStep(0.25f, 1.0f, e));
    }

    vec3 Probe(vec3 n)
    {
        float x = n.X;
        float y = n.Y;
        float z = n.Z;
        return vec3(G.Sh0.X, G.Sh0.Y, G.Sh0.Z) + vec3(G.Sh1.X, G.Sh1.Y, G.Sh1.Z) * y + vec3(G.Sh2.X, G.Sh2.Y, G.Sh2.Z) * z + vec3(G.Sh3.X, G.Sh3.Y, G.Sh3.Z) * x
             + vec3(G.Sh4.X, G.Sh4.Y, G.Sh4.Z) * (x * y) + vec3(G.Sh5.X, G.Sh5.Y, G.Sh5.Z) * (y * z) + vec3(G.Sh6.X, G.Sh6.Y, G.Sh6.Z) * (3.0f * z * z - 1.0f)
             + vec3(G.Sh7.X, G.Sh7.Y, G.Sh7.Z) * (x * z) + vec3(G.Sh8.X, G.Sh8.Y, G.Sh8.Z) * (x * x - y * y);
    }

    [ShaderStage(Stage.Compute)]
    [numthreads(8, 8, 1)]
    public void Main([BuiltIn_GlobalInvocationId] uvec3 gid)
    {
        float ow = Floor((G.Misc.Y + 1.0f) * 0.5f);
        float oh = Floor((G.Misc.Z + 1.0f) * 0.5f);
        int x = (int)gid.X;
        int y = (int)gid.Y;
        if (x >= (int)ow || y >= (int)oh) { return; }
        float nx = ((float)x + 0.5f) / ow * 2.0f - 1.0f;
        float ny = ((float)y + 0.5f) / oh * 2.0f - 1.0f;
        vec3 right = vec3(G.CamRight.X, G.CamRight.Y, G.CamRight.Z);
        vec3 up = vec3(G.CamUp.X, G.CamUp.Y, G.CamUp.Z);
        vec3 fwd = vec3(G.CamFwd.X, G.CamFwd.Y, G.CamFwd.Z);
        vec3 cam = vec3(G.CamPos.X, G.CamPos.Y, G.CamPos.Z);
        vec3 dir = Normalize(fwd + right * (nx * G.Proj.X * G.Proj.Y) + up * (-ny * G.Proj.X));
        vec3 sunDir = vec3(G.Oc5.X, G.Oc5.Y, G.Oc5.Z);

        float dist = -cam.Y / FMin(dir.Y, -0.02f);
        vec3 hit = cam + dir * dist;
        vec2 p = vec2(hit.X, hit.Z);
        float lod = 1.0f - SmoothStep(25.0f, 160.0f, dist);

        // texel footprint -> mip level, so far water filters itself
        float foot = dist * G.Proj.X * 2.0f / oh;
        float lodL = FMax(Log2(FMax(foot / 0.125f, 1.0f)), 0.0f);
        float lodH = FMax(Log2(FMax(foot / 0.03125f, 1.0f)), 0.0f);

        // CPU-provided scroll offsets (Oc0) and rotation of the chop tile (Oc1); both tiles are seamless
        vec2 uvL = p * (1.0f / 64.0f) + vec2(G.Oc0.X, G.Oc0.Y);
        vec2 q = vec2(p.X * G.Oc1.X - p.Y * G.Oc1.Y, p.X * G.Oc1.Y + p.Y * G.Oc1.X);
        vec2 uvH = q * (1.0f / 16.0f) + vec2(G.Oc0.Z, G.Oc0.W);
        vec4 tl = OpImageSampleExplicitLod(TexL, uvL, lodL);
        vec4 th = OpImageSampleExplicitLod(TexH, uvH, lodH);

        // decode: slope = (rg*2-1)*SMax, height = (b*2-1)*HMax; the chop tile is rotated, so its slope rotates back to world space
        float lsx = (tl.X * 2.0f - 1.0f) * 0.6f;
        float lsz = (tl.Y * 2.0f - 1.0f) * 0.6f;
        float hsx = (th.X * 2.0f - 1.0f) * 1.5f;
        float hsz = (th.Y * 2.0f - 1.0f) * 1.5f;
        float wsx = hsx * G.Oc1.X + hsz * G.Oc1.Y;
        float wsz = hsz * G.Oc1.X - hsx * G.Oc1.Y;
        float h0 = (tl.Z * 2.0f - 1.0f) * 1.25f + (th.Z * 2.0f - 1.0f) * 0.5f * lod;
        vec3 n = Normalize(vec3(-(lsx + wsx * lod), 1.0f, -(lsz + wsz * lod)));
        n = Normalize(FMix(n, vec3(0.0f, 1.0f, 0.0f), 1.0f - lod * 0.6f));
        float vis = tl.W * FMix(1.0f, th.W, 0.5f * lod);

        vec3 v = Normalize(cam - hit);
        float ndv = FClamp(OpDot(n, v), 0.0f, 1.0f);
        float fres = 0.02f + 0.98f * Pow(1.0f - ndv, 5.0f);

        // body colour lit by the baked probe (sky irradiance) and the baked sun visibility
        vec3 deep = vec3(0.003f, 0.06f, 0.10f);
        vec3 shallow = vec3(0.02f, 0.28f, 0.32f);
        float crest = FClamp(h0 * 0.5f + 0.5f, 0.0f, 1.0f);
        float sss = Pow(FClamp(OpDot(dir, sunDir) * 0.5f + 0.5f, 0.0f, 1.0f), 3.0f) * crest;
        vec3 body = FMix(deep, shallow, crest * 0.7f) + vec3(0.03f, 0.22f, 0.16f) * sss * 0.5f * vis;
        float diff = FClamp(OpDot(n, sunDir), 0.0f, 1.0f);
        vec3 amb = Probe(n) * 0.65f + vec3(0.22f);
        body *= amb + vec3(diff * 0.9f * vis);

        vec3 rd = Reflect(-v, n);
        rd.Y = FMax(rd.Y, 0.02f);
        vec3 skyRefl = Sky(rd, sunDir);
        vec3 col = FMix(body, skyRefl, fres * 0.6f);

        vec3 hv = Normalize(sunDir + v);
        float ndh = FClamp(OpDot(n, hv), 0.0f, 1.0f);
        float a2 = 0.012f;
        float dd = ndh * ndh * (a2 - 1.0f) + 1.0f;
        float ggx = a2 / (3.14159f * dd * dd);
        col += vec3(1.0f, 0.9f, 0.7f) * ggx * 0.035f * diff * vis;

        float shadow = FClamp(ShadowAt(p, G.ShA0, G.ShB0) + ShadowAt(p, G.ShA1, G.ShB1) + ShadowAt(p, G.ShA2, G.ShB2) + ShadowAt(p, G.ShA3, G.ShB3) + ShadowAt(p, G.ShA4, G.ShB4) + ShadowAt(p, G.ShA5, G.ShB5) + ShadowAt(p, G.ShA6, G.ShB6) + ShadowAt(p, G.ShA7, G.ShB7), 0.0f, 1.0f);
        col *= 1.0f - 0.55f * shadow;

        // foam: crest height plus the chop tile re-sampled at another scale as the breakup pattern
        vec4 tf = OpImageSampleExplicitLod(TexH, p * (1.0f / 16.0f) * 1.73f + vec2(0.31f + G.Oc0.Z * 0.6f, 0.77f + G.Oc0.W * 0.6f), lodH);
        float fn = tf.Z;
        float foam = SmoothStep(1.12f, 1.4f, crest + (fn - 0.5f) * 0.45f) * lod;
        col = FMix(col, vec3(0.80f, 0.88f, 0.90f) * (0.55f + diff * 0.5f), foam * 0.6f);

        vec3 horizon = vec3(0.62f, 0.76f, 0.88f);
        float fog = 1.0f - Exp2(-dist * 0.0014f);
        col = FMix(col, horizon * 0.9f, fog);
        float skyMask = SmoothStep(-0.06f, -0.01f, dir.Y);
        col = FMix(col, Sky(Normalize(vec3(dir.X, FMax(dir.Y, 0.0f), dir.Z)), sunDir), skyMask);

        float vig = 1.0f - 0.25f * FClamp(nx * nx * 0.5f + ny * ny * 0.5f, 0.0f, 1.0f);
        col = Aces(col * vig * 1.1f);
        col = vec3(Pow(col.X, 0.4545f), Pow(col.Y, 0.4545f), Pow(col.Z, 0.4545f));
        vec3 c = FClamp(col, 0.0f, 1.0f);
        uint r = (uint)(c.X * 255.0f + 0.5f);
        uint g = (uint)(c.Y * 255.0f + 0.5f);
        uint b = (uint)(c.Z * 255.0f + 0.5f);
        Dst[y * (int)ow + x] = r | (g << 8) | (b << 16) | 4278190080u;
    }
}
