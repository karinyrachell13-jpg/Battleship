using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using YotsubaShader.SpirvSyntax.Resources.Types;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;
using YotsubaShader.HlslSyntax;

namespace Battleship.Shaders.Ultimates;

/// <summary>
/// The planet backdrop as a compute kernel at half the scene resolution (about 70 3D-noise evaluations per pixel at full resolution
/// were the single most expensive thing in the strike). Planet, atmosphere, Milky Way and sun are shaded here into a packed RGBA8
/// buffer (alpha = planet coverage); <see cref="IcbmBackdropBlit"/> upsamples it and adds the point stars at full resolution.
/// </summary>
public class IcbmBackdropC : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(0)] [Binding(1)]
    public float[] Unused;

    [StorageBuffer] [DescriptorSet(0)] [Binding(2)]
    public uint[] Dst;

    [DescriptorSet(0)] [Binding(3)]
    public sampler2D Scene;

    public vec3 Milky(vec3 rd)
    {
        vec3 nrm = Normalize(vec3(0.35f, 0.8f, 0.5f));
        float band = Exp(-Pow(OpDot(rd, nrm) * 3.2f, 2.0f));
        float dust = Fbm3(rd * 5.0f + vec3(2.0f));
        float mw = band * (0.25f + 0.9f * dust) * SmoothStep(0.25f, 0.8f, Fbm3(rd * 9.0f));
        vec3 milky = FMix(vec3(0.10f, 0.12f, 0.22f), vec3(0.32f, 0.26f, 0.2f), Noise3(rd * 4.0f)) * mw;
        return milky * 0.55f;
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
        float t = G.Misc.X;
        float nx = ((float)x + 0.5f) / ow * 2.0f - 1.0f;
        float ny = ((float)y + 0.5f) / oh * 2.0f - 1.0f;
        vec3 right = vec3(G.CamRight.X, G.CamRight.Y, G.CamRight.Z);
        vec3 up = vec3(G.CamUp.X, G.CamUp.Y, G.CamUp.Z);
        vec3 fwd = vec3(G.CamFwd.X, G.CamFwd.Y, G.CamFwd.Z);
        vec3 ro = vec3(G.CamPos.X, G.CamPos.Y, G.CamPos.Z);
        vec3 rd = Normalize(fwd + right * (nx * G.Proj.X * G.Proj.Y) + up * (-ny * G.Proj.X));
        vec3 L = Normalize(vec3(G.Cin1.X, G.Cin1.Y, G.Cin1.Z));
        vec3 C = vec3(G.Cin5.X, G.Cin5.Y, G.Cin5.Z);
        float R = G.Cin5.W;

        vec3 oc = ro - C;
        float b = OpDot(oc, rd);
        float c = OpDot(oc, oc) - R * R;
        float h = b * b - c;
        float hs = Sqrt(FMax(h, 0.0001f));
        float tt = -b - hs;
        float hit = (1.0f - SmoothStep(-0.5f, 0.0f, -h)) * SmoothStep(-1.0f, 0.0f, tt);

        // ── space: stars, sun disc + glare ──
        vec3 col = vec3(0.0f);
        if (hit < 0.999f) { col = Milky(rd); }
        float sd = FMax(OpDot(rd, L), 0.0f);
        col += vec3(1.0f, 0.93f, 0.8f) * (Pow(sd, 900.0f) * 14.0f + Pow(sd, 60.0f) * 0.5f + Pow(sd, 8.0f) * 0.06f);

        // ── atmosphere glow seen past the limb ──
        vec3 closest = oc + rd * (-b);
        float alt = Length(closest) - R;
        float litLimb = SmoothStep(-0.35f, 0.5f, OpDot(Normalize(closest), L));
        float glow = Exp(-FMax(alt, 0.0f) * 0.045f);
        vec3 atm = FMix(vec3(0.10f, 0.28f, 0.75f), vec3(0.55f, 0.82f, 1.0f), Exp(-FMax(alt, 0.0f) * 0.16f));
        float twi = Exp(-Pow(OpDot(Normalize(closest), L) * 4.5f, 2.0f));
        atm = atm + vec3(1.0f, 0.38f, 0.1f) * twi * 0.9f;
        col += atm * glow * litLimb * 1.0f * (1.0f - hit);

        // ── the planet surface ──
        vec3 ground = vec3(0.0f);
        if (hit > 0.002f)
        {
        vec3 p = ro + rd * FMax(tt, 0.0f);
        vec3 n = Normalize(p - C);
        vec3 axis = Normalize(vec3(0.25f, 0.2f, 0.95f));
        float spin = t * 0.004f;
        float cs = Cos(spin); float sn = Sin(spin);
        vec3 q = vec3(n.X * cs - n.Z * sn, n.Y, n.X * sn + n.Z * cs);
        float lat = OpDot(n, axis);

        float hgt = Fbm3(q * 2.4f);
        float detail = Fbm3(q * 22.0f);
        float land = SmoothStep(0.50f, 0.54f, hgt);
        float elev = SmoothStep(0.54f, 0.78f, hgt);
        vec3 grass = FMix(vec3(0.10f, 0.24f, 0.06f), vec3(0.34f, 0.30f, 0.14f), SmoothStep(0.35f, 0.7f, Fbm3(q * 5.0f + vec3(9.0f))));
        vec3 rock = FMix(grass, vec3(0.42f, 0.36f, 0.30f), elev);
        float ice = SmoothStep(0.80f, 0.93f, FAbs(lat) + (detail - 0.5f) * 0.12f);
        rock = FMix(rock * (0.75f + detail * 0.5f), vec3(0.92f, 0.95f, 1.0f), ice);
        float shore = SmoothStep(0.44f, 0.54f, hgt);
        vec3 sea = FMix(vec3(0.004f, 0.025f, 0.09f), vec3(0.02f, 0.22f, 0.34f), shore * shore);
        vec3 albedo = FMix(sea, rock, land);
        albedo = FMix(albedo, vec3(0.9f, 0.95f, 1.0f), SmoothStep(0.90f, 0.97f, FAbs(lat)) * (1.0f - land));

        // clouds + their shadow on the ground
        vec3 cq = q * 3.1f + vec3(t * 0.012f, 0.0f, t * 0.008f);
        float cl = SmoothStep(0.50f, 0.78f, Fbm3(cq) + 0.12f * Fbm3(cq * 4.0f));
        vec3 sq = Normalize(n - L * 0.012f);
        vec3 sqr = vec3(sq.X * cs - sq.Z * sn, sq.Y, sq.X * sn + sq.Z * cs);
        float csh = SmoothStep(0.50f, 0.78f, Fbm3(sqr * 3.1f + vec3(t * 0.012f, 0.0f, t * 0.008f)));

        float nd = OpDot(n, L);
        float day = SmoothStep(-0.08f, 0.18f, nd);
        float diff = FMax(nd, 0.0f);
        vec3 v = vec3(0.0f) - rd;
        vec3 hv = Normalize(L + v);
        float ndh = FClamp(OpDot(n, hv), 0.0f, 1.0f);
        float a2 = 0.006f;
        float dd = ndh * ndh * (a2 - 1.0f) + 1.0f;
        float ggx = a2 / (3.14159f * dd * dd);
        float fres = 0.02f + 0.98f * Pow(1.0f - FClamp(OpDot(n, v), 0.0f, 1.0f), 5.0f);

        vec3 surf = albedo * (diff * (1.0f - 0.55f * csh) * 1.0f + 0.025f);
        surf += vec3(1.0f, 0.9f, 0.75f) * ggx * 0.018f * (1.0f - land) * diff * (1.0f - cl);
        surf += vec3(0.25f, 0.45f, 0.8f) * fres * 0.5f * day;

        // night side: city lights clustered on land, faint ocean fluorescence
        float cityMask = land * (1.0f - ice) * SmoothStep(0.55f, 0.8f, Fbm3(q * 7.0f + vec3(4.0f)));
        float lights = Pow(Noise3(q * 70.0f), 9.0f) * 22.0f + Pow(Noise3(q * 160.0f), 12.0f) * 40.0f;
        vec3 night = vec3(1.0f, 0.72f, 0.38f) * lights * cityMask * (1.0f - cl * 0.85f) * (1.0f - day);
        vec3 earthshine = FMix(vec3(0.004f, 0.007f, 0.018f), vec3(0.01f, 0.014f, 0.03f), land);

        ground = surf * day + night + earthshine * (1.0f - day) * (0.6f + detail * 0.8f);
        vec3 cloudCol = vec3(0.9f, 0.93f, 1.0f) * (diff * 0.75f + 0.02f) + vec3(1.0f, 0.5f, 0.25f) * Exp(-Pow(nd * 6.0f, 2.0f)) * 0.5f;
        ground = FMix(ground, cloudCol * day + vec3(0.01f, 0.012f, 0.02f) * (1.0f - day), cl * 0.85f);

        // thin atmosphere rim + twilight band + aurora
        float rim = Pow(1.0f - FClamp(OpDot(n, v), 0.0f, 1.0f), 3.2f);
        ground += atm * rim * (0.1f + 0.6f * SmoothStep(-0.25f, 0.4f, nd)) * 0.7f;
        float aur = SmoothStep(0.76f, 0.9f, FAbs(lat)) * (1.0f - SmoothStep(0.9f, 0.99f, FAbs(lat))) * (1.0f - day);
        float curtain = Pow(Noise3(vec3(q.X * 14.0f + t * 0.4f, q.Y * 14.0f, q.Z * 14.0f - t * 0.3f)), 2.0f);
        ground += vec3(0.1f, 1.0f, 0.5f) * aur * curtain * 0.9f + vec3(0.6f, 0.2f, 0.9f) * aur * curtain * rim * 0.5f;
        }

        col = FMix(col, ground, hit);

        float vig = 1.0f - 0.22f * FClamp(nx * nx * 0.5f + ny * ny * 0.5f, 0.0f, 1.0f);
        col = Aces(col * vig * 0.9f);
        col = Gamma(col);
        vec3 pc = FClamp(col, 0.0f, 1.0f);
        uint pr = (uint)(pc.X * 255.0f + 0.5f);
        uint pg = (uint)(pc.Y * 255.0f + 0.5f);
        uint pb = (uint)(pc.Z * 255.0f + 0.5f);
        uint pa = (uint)(FClamp(hit, 0.0f, 1.0f) * 255.0f + 0.5f);
        Dst[y * (int)ow + x] = pr | (pg << 8) | (pb << 16) | (pa << 24);
    }
}

/// <summary>Upsamples the half-resolution planet buffer (set 1, binding 0) and draws the stars at full resolution where the planet does not cover them.</summary>
public class IcbmBackdropBlit : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(1)] [Binding(0)]
    public uint[] Tex;

    public vec4 Fetch(int x, int y, int ow, int oh)
    {
        uint v = Tex[SClamp(y, 0, oh - 1) * ow + SClamp(x, 0, ow - 1)];
        return vec4((float)(v & 255u), (float)((v >> 8) & 255u), (float)((v >> 16) & 255u), (float)(v >> 24)) * 0.003921569f;
    }

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float owf = Floor((G.Misc.Y + 1.0f) * 0.5f);
        float ohf = Floor((G.Misc.Z + 1.0f) * 0.5f);
        float gx = fc.X / G.Misc.Y * owf - 0.5f;
        float gy = fc.Y / G.Misc.Z * ohf - 0.5f;
        float fx = Floor(gx);
        float fy = Floor(gy);
        float tx = gx - fx;
        float ty = gy - fy;
        int x0 = (int)fx;
        int y0 = (int)fy;
        int ow = (int)owf;
        int oh = (int)ohf;
        vec4 c = FMix(FMix(Fetch(x0, y0, ow, oh), Fetch(x0 + 1, y0, ow, oh), tx), FMix(Fetch(x0, y0 + 1, ow, oh), Fetch(x0 + 1, y0 + 1, ow, oh), tx), ty);

        float nx = fc.X / G.Misc.Y * 2.0f - 1.0f;
        float ny = fc.Y / G.Misc.Z * 2.0f - 1.0f;
        vec3 right = vec3(G.CamRight.X, G.CamRight.Y, G.CamRight.Z);
        vec3 up = vec3(G.CamUp.X, G.CamUp.Y, G.CamUp.Z);
        vec3 fwd = vec3(G.CamFwd.X, G.CamFwd.Y, G.CamFwd.Z);
        vec3 rd = Normalize(fwd + right * (nx * G.Proj.X * G.Proj.Y) + up * (-ny * G.Proj.X));
        vec3 cell = rd * 140.0f;
        vec3 ci = vec3(Floor(cell.X), Floor(cell.Y), Floor(cell.Z));
        float h = Hash3(ci);
        float h2 = Hash3(ci + vec3(3.7f, 9.1f, 1.3f));
        vec3 fr = cell - ci - vec3(0.5f);
        float star = SmoothStep(0.985f, 1.0f, h) * SmoothStep(0.6f, 0.0f, Length(fr));
        star *= 0.6f + 0.4f * Sin(G.Misc.X * (2.0f + h2 * 5.0f) + h * 40.0f);
        vec3 tint = FMix(vec3(0.7f, 0.8f, 1.0f), vec3(1.0f, 0.85f, 0.65f), h2);
        vec3 col = vec3(c.X, c.Y, c.Z) + tint * star * 0.95f * (1.0f - c.W);
        return vec4(col, 1.0f);
    }
}
