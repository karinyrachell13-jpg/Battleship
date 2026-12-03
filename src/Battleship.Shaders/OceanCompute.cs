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
/// The ocean as a compute kernel at half the scene resolution: the analytic wave shading is the most expensive per-pixel work in the game,
/// so it is evaluated on a quarter of the pixels into a packed RGBA8 buffer and <see cref="OceanBlit"/> upsamples it with a bilinear read.
/// Set 0: 0 SceneGlobals, 2 destination buffer (the other compute bindings are unused here).
/// </summary>
public class OceanC
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(0)] [Binding(1)]
    public float[] Unused;

    [StorageBuffer] [DescriptorSet(0)] [Binding(2)]
    public uint[] Dst;

    [DescriptorSet(0)] [Binding(3)]
    public sampler2D Scene;

    float Hash(vec2 q)
    {
        return Fract((Fract(q.X * 0.1031f) + Fract(q.Y * 0.1030f) + 0.5f) * (Fract(q.X * 0.0973f + q.Y * 0.1099f) + 33.33f) * 7.31f + q.X * q.Y * 0.0173f);
    }

    float Noise(vec2 q)
    {
        vec2 i = vec2(Floor(q.X), Floor(q.Y));
        vec2 f = q - i;
        f = f * f * (vec2(3.0f) - f * 2.0f);
        float a = Hash(i);
        float b = Hash(i + vec2(1.0f, 0.0f));
        float c = Hash(i + vec2(0.0f, 1.0f));
        float d = Hash(i + vec2(1.0f, 1.0f));
        return FMix(FMix(a, b, f.X), FMix(c, d, f.X), f.Y);
    }

    // Rotated value-noise octaves: no regular lattice, advected in a common wind direction
    float Octave(vec2 p, float ang, float freq, float speed, float t)
    {
        float c = Cos(ang);
        float s = Sin(ang);
        vec2 q = vec2(p.X * c - p.Y * s, p.X * s + p.Y * c) * freq + vec2(t * speed, t * speed * 0.6f);
        return Noise(q) - 0.5f;
    }

    float Height(vec2 p, float t, float lod)
    {
        float h = 0.0f;
        h += Sin(OpDot(p, vec2(0.8f, 0.6f)) * 0.22f + t * 0.7f) * 0.55f;
        h += Octave(p, 0.3f, 0.16f, 0.35f, t) * 0.7f;
        h += Octave(p, 1.1f, 0.34f, 0.55f, t) * 0.45f;
        h += Octave(p, 2.0f, 0.71f, 0.8f, t) * 0.42f * lod;
        h += Octave(p, 2.9f, 1.45f, 1.2f, t) * 0.2f * lod;
        h += Octave(p, 0.7f, 2.9f, 1.7f, t) * 0.09f * lod * lod;
        return h;
    }

    // Value noise with its analytic gradient: (value, d/dx, d/dy). One evaluation yields height AND slope, so the normal needs no extra samples.
    vec3 NoiseD(vec2 q)
    {
        vec2 i = vec2(Floor(q.X), Floor(q.Y));
        vec2 f = q - i;
        vec2 u = f * f * (vec2(3.0f) - f * 2.0f);
        vec2 du = f * (vec2(1.0f) - f) * 6.0f;
        float a = Hash(i);
        float b = Hash(i + vec2(1.0f, 0.0f));
        float c = Hash(i + vec2(0.0f, 1.0f));
        float d = Hash(i + vec2(1.0f, 1.0f));
        float k = a - b - c + d;
        return vec3(a + (b - a) * u.X + (c - a) * u.Y + k * u.X * u.Y, du.X * ((b - a) + k * u.Y), du.Y * ((c - a) + k * u.X));
    }

    // One rotated octave: (height, dh/dx, dh/dz) in world space. o = (cos*freq, sin*freq, wind offset) precomputed per frame on the CPU
    vec3 OctaveD(vec2 p, vec4 o, float freq, float amp)
    {
        vec2 q = vec2(p.X * o.X - p.Y * o.Y, p.X * o.Y + p.Y * o.X) + vec2(o.Z, o.W);
        vec3 n = NoiseD(q);
        return vec3(n.X - 0.5f, o.X * n.Y + o.Y * n.Z, o.X * n.Z - o.Y * n.Y) * amp;
    }

    // Surface height and gradient in a single pass over the six wave layers
    vec3 HeightD(vec2 p, float lod)
    {
        float ph = OpDot(p, vec2(0.8f, 0.6f)) * 0.22f + G.Oc5.W;
        vec3 h = vec3(Sin(ph) * 0.55f, Cos(ph) * 0.22f * 0.55f * 0.8f, Cos(ph) * 0.22f * 0.55f * 0.6f);
        h += OctaveD(p, G.Oc0, 0.16f, 0.7f);
        h += OctaveD(p, G.Oc1, 0.34f, 0.45f);
        h += OctaveD(p, G.Oc2, 0.71f, 0.42f * lod);
        h += OctaveD(p, G.Oc3, 1.45f, 0.2f * lod);
        h += OctaveD(p, G.Oc4, 2.9f, 0.09f * lod * lod);
        return h;
    }

    // ── The strike's effect on the sea (analytic physics, active only during the strike's sea phase) ──
    // Incoming: the compressed air under the warhead presses a shallow dimple into the water along its ground track, ringed by capillary ripples.
    // Impact:   an expanding blast cavity with a raised rim that collapses, three dispersive gravity-wave packets (long waves outrun short ones and
    //           decay with distance), and a thin overpressure crest with a trough behind it racing out ahead of the waves. Returns (height, d/dx, d/dz).
    vec3 Impact(vec2 p)
    {
        float tau = G.Cin2.W;
        vec2 c = vec2(G.Ult2.X, G.Ult2.Y);
        float h = 0.0f;
        float dr = 0.0f;
        if (tau < 0.0f)
        {
            c = vec2(G.Cin2.X, G.Cin2.Z);
            float alt = FMax(G.Cin2.Y, 1.0f);
            float amp = 0.9f * Exp(-alt * 0.022f);
            float sg = 5.0f + alt * 0.07f;
            vec2 d0 = p - c;
            float r0 = Length(d0) + 0.0001f;
            float g0 = Exp(-(r0 * r0) / (sg * sg));
            float ph0 = r0 * 1.7f - G.Misc.X * 14.0f;
            float e0 = Exp(-r0 / (sg * 2.0f));
            h = -amp * g0 + 0.22f * amp * Cos(ph0) * e0;
            dr = amp * 2.0f * r0 / (sg * sg) * g0 + 0.22f * amp * e0 * (-1.7f * Sin(ph0) - Cos(ph0) / (sg * 2.0f));
            return vec3(h, dr * d0.X / r0, dr * d0.Y / r0);
        }
        vec2 d = p - c;
        float r = Length(d) + 0.0001f;
        float rc = 8.0f + 12.0f * (1.0f - Exp(-2.2f * tau));
        float dep = 6.0f * (1.0f - Exp(-7.0f * tau)) * Exp(-0.8f * tau);
        float gc = Exp(-(r / rc) * (r / rc));
        h += -dep * gc;
        dr += dep * 2.0f * r / (rc * rc) * gc;
        float wr = rc * 0.35f;
        float q = (r - rc * 1.3f) / wr;
        float gr = Exp(-q * q);
        h += 0.45f * dep * gr;
        dr += 0.45f * dep * gr * (-2.0f * q / wr);
        float rise = (1.0f - Exp(-4.0f * tau)) * Exp(-0.22f * tau) / Sqrt(1.0f + 0.06f * r);
        float wd = 9.0f + 5.0f * tau;
        float s1 = r - 24.0f * tau;
        float e1 = Exp(-(s1 / wd) * (s1 / wd));
        float k1 = 6.2832f / 16.0f;
        h += 1.9f * rise * Cos(k1 * s1) * e1;
        dr += 1.9f * rise * e1 * (-k1 * Sin(k1 * s1) - 2.0f * s1 / (wd * wd) * Cos(k1 * s1));
        float s2 = r - 15.0f * tau;
        float e2 = Exp(-(s2 / wd) * (s2 / wd));
        float k2 = 6.2832f / 9.0f;
        h += 1.2f * rise * Cos(k2 * s2) * e2;
        dr += 1.2f * rise * e2 * (-k2 * Sin(k2 * s2) - 2.0f * s2 / (wd * wd) * Cos(k2 * s2));
        float s3 = r - 9.0f * tau;
        float e3 = Exp(-(s3 / wd) * (s3 / wd));
        float k3 = 6.2832f / 5.0f;
        h += 0.7f * rise * Cos(k3 * s3) * e3;
        dr += 0.7f * rise * e3 * (-k3 * Sin(k3 * s3) - 2.0f * s3 / (wd * wd) * Cos(k3 * s3));
        float rs = 100.0f * (1.0f - Exp(-1.3f * tau));
        float fade = Exp(-0.7f * tau);
        float u = (r - rs) / 2.4f;
        float sh = Exp(-u * u);
        h += 1.4f * fade * sh;
        dr += 1.4f * fade * sh * (-2.0f * u / 2.4f);
        float u2 = (r - rs + 6.0f) / 5.0f;
        float tr = Exp(-u2 * u2);
        h += -0.5f * fade * tr;
        dr += -0.5f * fade * tr * (-2.0f * u2 / 5.0f);
        return vec3(h, dr * d.X / r, dr * d.Y / r);
    }

    // Whitewater: the overpressure front, the cavity rim and a thin sheet churned behind the front
    float ImpactFoam(vec2 p)
    {
        float tau = G.Cin2.W;
        if (tau < 0.0f) { return 0.0f; }
        float r = Length(p - vec2(G.Ult2.X, G.Ult2.Y));
        float rc = 8.0f + 12.0f * (1.0f - Exp(-2.2f * tau));
        float rs = 100.0f * (1.0f - Exp(-1.3f * tau));
        float a = (r - rs) / 5.0f;
        float b = (r - rc * 1.3f) / (rc * 0.5f);
        float f = Exp(-a * a) * Exp(-0.5f * tau) + 0.9f * Exp(-b * b) * Exp(-0.3f * tau) + 0.2f * SmoothStep(rs + 2.0f, rs - 14.0f, r) * Exp(-0.9f * tau);
        return FClamp(f, 0.0f, 1.0f);
    }

    // The fireball lights the sea around ground zero (reflected as a warm glow)
    float ImpactGlow(vec2 p)
    {
        float tau = G.Cin2.W;
        if (tau < 0.0f) { return 0.0f; }
        float r = Length(p - vec2(G.Ult2.X, G.Ult2.Y));
        return Exp(-0.7f * tau) * (1.0f - Exp(-9.0f * tau)) * 2.2f / (1.0f + (r / 16.0f) * (r / 16.0f));
    }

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
        vec3 cam = vec3(G.CamPos.X, G.CamPos.Y, G.CamPos.Z);
        vec3 dir = Normalize(fwd + right * (nx * G.Proj.X * G.Proj.Y) + up * (-ny * G.Proj.X));
        vec3 sunDir = vec3(G.Oc5.X, G.Oc5.Y, G.Oc5.Z);

        float dist = -cam.Y / FMin(dir.Y, -0.02f);
        vec3 hit = cam + dir * dist;
        vec2 p = vec2(hit.X, hit.Z);
        float lod = 1.0f - SmoothStep(25.0f, 160.0f, dist);

        vec3 hd = HeightD(p, lod);
        float foamImp = 0.0f;
        float glowImp = 0.0f;
        if (G.Cin3.W > 0.5f)
        {
            hd = hd + Impact(p);
            foamImp = ImpactFoam(p);
            glowImp = ImpactGlow(p);
        }
        float h0 = hd.X;
        vec3 n = Normalize(vec3(-hd.Y, 1.0f, -hd.Z));
        n = Normalize(FMix(n, vec3(0.0f, 1.0f, 0.0f), 1.0f - lod * 0.6f));

        vec3 v = Normalize(cam - hit);
        float ndv = FClamp(OpDot(n, v), 0.0f, 1.0f);
        float fres = 0.02f + 0.98f * Pow(1.0f - ndv, 5.0f);

        // refracted body colour: deep teal, lighter and greener toward thin crests (subsurface scatter)
        vec3 deep = vec3(0.003f, 0.06f, 0.10f);
        vec3 shallow = vec3(0.02f, 0.28f, 0.32f);
        float crest = FClamp(h0 * 0.5f + 0.5f, 0.0f, 1.0f);
        float sss = Pow(FClamp(OpDot(dir, sunDir) * 0.5f + 0.5f, 0.0f, 1.0f), 3.0f) * crest;
        vec3 body = FMix(deep, shallow, crest * 0.7f) + vec3(0.03f, 0.22f, 0.16f) * sss * 0.5f;
        float diff = FClamp(OpDot(n, sunDir), 0.0f, 1.0f);
        body *= 0.55f + diff * 0.9f;

        // mirror of the sky; sharper where the surface is calm
        vec3 rd = Reflect(-v, n);
        rd.Y = FMax(rd.Y, 0.02f);
        vec3 skyRefl = Sky(rd, sunDir);
        vec3 col = FMix(body, skyRefl, fres * 0.6f);

        // sun glitter (GGX-like lobe)
        vec3 hv = Normalize(sunDir + v);
        float ndh = FClamp(OpDot(n, hv), 0.0f, 1.0f);
        float a2 = 0.012f;
        float dd = ndh * ndh * (a2 - 1.0f) + 1.0f;
        float ggx = a2 / (3.14159f * dd * dd);
        col += vec3(1.0f, 0.9f, 0.7f) * ggx * 0.035f * FClamp(OpDot(n, sunDir), 0.0f, 1.0f);

        float shadow = FClamp(ShadowAt(p, G.ShA0, G.ShB0) + ShadowAt(p, G.ShA1, G.ShB1) + ShadowAt(p, G.ShA2, G.ShB2) + ShadowAt(p, G.ShA3, G.ShB3) + ShadowAt(p, G.ShA4, G.ShB4) + ShadowAt(p, G.ShA5, G.ShB5) + ShadowAt(p, G.ShA6, G.ShB6) + ShadowAt(p, G.ShA7, G.ShB7), 0.0f, 1.0f);
        col *= 1.0f - 0.55f * shadow;

        // foam: only on the sharpest crests, streaked along the wind, with a thin lacy fringe
        float fn = Noise(vec2(p.X * 1.6f + t * 0.5f, p.Y * 5.0f)) * 0.6f + Noise(p * 6.0f - vec2(t * 0.4f, 0.0f)) * 0.4f;
        float foam = SmoothStep(1.12f, 1.4f, crest + (fn - 0.5f) * 0.45f) * lod;
        col = FMix(col, vec3(0.80f, 0.88f, 0.90f) * (0.55f + diff * 0.5f), foam * 0.6f);
        col = FMix(col, vec3(0.92f, 0.96f, 0.98f) * (0.6f + diff * 0.5f), foamImp * 0.85f);
        col += vec3(1.0f, 0.5f, 0.18f) * glowImp * (0.35f + fres);

        // aerial perspective into a hazy horizon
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

/// <summary>Draws the half-resolution ocean buffer into the scene with a manual bilinear filter (set 1, binding 0).</summary>
public class OceanBlit
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(1)] [Binding(0)]
    public uint[] Tex;

    [ShaderStage(Stage.Vertex)]
    public OceanVsOut Vertex([BuiltIn_VertexIndex] int id)
    {
        vec4 position;
        position.X = ((id << 1) & 2) * 2.0f - 1.0f;
        position.Y = (id & 2) * 2.0f - 1.0f;
        position.Z = 0.0f;
        position.W = 1.0f;
        OceanVsOut output;
        output.Position = position;
        return output;
    }

    public vec3 Fetch(int x, int y, int ow, int oh)
    {
        uint v = Tex[SClamp(y, 0, oh - 1) * ow + SClamp(x, 0, ow - 1)];
        return vec3((float)(v & 255u), (float)((v >> 8) & 255u), (float)((v >> 16) & 255u)) * 0.003921569f;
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
        vec3 c = FMix(FMix(Fetch(x0, y0, ow, oh), Fetch(x0 + 1, y0, ow, oh), tx), FMix(Fetch(x0, y0 + 1, ow, oh), Fetch(x0 + 1, y0 + 1, ow, oh), tx), ty);
        return vec4(c, 1.0f);
    }
}
