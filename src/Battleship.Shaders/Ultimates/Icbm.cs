using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;

namespace Battleship.Shaders.Ultimates;

/// <summary>3D noise, tone-mapping and star-field helpers shared by the intercontinental-missile cinematic.</summary>
public class IcbmBase : UltBase
{
    public float step(float e, float x)
    {
        return SmoothStep(e - 0.0005f, e + 0.0005f, x);
    }

    public float Hash3(vec3 p)
    {
        return Fract((Fract(p.X * 0.1031f) + Fract(p.Y * 0.1030f) + Fract(p.Z * 0.0973f) + 0.5f) * (Fract(p.X * 0.0973f + p.Y * 0.1099f + p.Z * 0.1137f) + 33.33f) * 7.31f + p.X * p.Y * 0.0173f + p.Z * 0.0291f);
    }

    public float Noise3(vec3 q)
    {
        vec3 i = vec3(Floor(q.X), Floor(q.Y), Floor(q.Z));
        vec3 f = q - i;
        f = f * f * (vec3(3.0f) - f * 2.0f);
        float a = Hash3(i);
        float b = Hash3(i + vec3(1.0f, 0.0f, 0.0f));
        float c = Hash3(i + vec3(0.0f, 1.0f, 0.0f));
        float d = Hash3(i + vec3(1.0f, 1.0f, 0.0f));
        float e = Hash3(i + vec3(0.0f, 0.0f, 1.0f));
        float g = Hash3(i + vec3(1.0f, 0.0f, 1.0f));
        float h = Hash3(i + vec3(0.0f, 1.0f, 1.0f));
        float k = Hash3(i + vec3(1.0f, 1.0f, 1.0f));
        float x0 = FMix(FMix(a, b, f.X), FMix(c, d, f.X), f.Y);
        float x1 = FMix(FMix(e, g, f.X), FMix(h, k, f.X), f.Y);
        return FMix(x0, x1, f.Z);
    }

    public float Fbm3(vec3 p)
    {
        float v = 0.0f;
        float a = 0.5f;
        v += Noise3(p) * a; p = p * 2.02f + vec3(11.3f, 5.1f, 7.9f); a *= 0.5f;
        v += Noise3(p) * a; p = p * 2.02f + vec3(11.3f, 5.1f, 7.9f); a *= 0.5f;
        v += Noise3(p) * a; p = p * 2.02f + vec3(11.3f, 5.1f, 7.9f); a *= 0.5f;
        v += Noise3(p) * a; p = p * 2.02f + vec3(11.3f, 5.1f, 7.9f); a *= 0.5f;
        v += Noise3(p) * a;
        return v;
    }

    public vec3 Aces(vec3 x)
    {
        vec3 n = x * (x * 2.51f + vec3(0.03f)) ;
        vec3 d = x * (x * 2.43f + vec3(0.59f)) + vec3(0.14f);
        return vec3(FClamp(n.X / d.X, 0.0f, 1.0f), FClamp(n.Y / d.Y, 0.0f, 1.0f), FClamp(n.Z / d.Z, 0.0f, 1.0f));
    }

    public vec3 Gamma(vec3 c)
    {
        return vec3(Pow(c.X, 0.4545f), Pow(c.Y, 0.4545f), Pow(c.Z, 0.4545f));
    }

    /// <summary>Sparse twinkling stars + faint Milky Way for a view direction.</summary>
    public vec3 Stars(vec3 rd, float t)
    {
        vec3 cell = rd * 140.0f;
        vec3 ci = vec3(Floor(cell.X), Floor(cell.Y), Floor(cell.Z));
        float h = Hash3(ci);
        float h2 = Hash3(ci + vec3(3.7f, 9.1f, 1.3f));
        vec3 fr = cell - ci - vec3(0.5f);
        float star = SmoothStep(0.985f, 1.0f, h) * SmoothStep(0.6f, 0.0f, Length(fr));
        star *= 0.6f + 0.4f * Sin(t * (2.0f + h2 * 5.0f) + h * 40.0f);
        vec3 tint = FMix(vec3(0.7f, 0.8f, 1.0f), vec3(1.0f, 0.85f, 0.65f), h2);
        vec3 nrm = Normalize(vec3(0.35f, 0.8f, 0.5f));
        float band = Exp(-Pow(OpDot(rd, nrm) * 3.2f, 2.0f));
        float dust = Fbm3(rd * 5.0f + vec3(2.0f)) ;
        float mw = band * (0.25f + 0.9f * dust) * SmoothStep(0.25f, 0.8f, Fbm3(rd * 9.0f));
        vec3 milky = FMix(vec3(0.10f, 0.12f, 0.22f), vec3(0.32f, 0.26f, 0.2f), Noise3(rd * 4.0f)) * mw;
        return tint * star * 2.2f + milky * 0.55f;
    }
}

/// <summary>Backdrop 1/1: the whole planet (terrain, ocean glint, clouds + shadows, city lights, terminator, atmosphere, aurora), stars, Milky Way and sun.</summary>
public class IcbmEarthBackdrop : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float t = G.Misc.X;
        float nx = fc.X / G.Misc.Y * 2.0f - 1.0f;
        float ny = fc.Y / G.Misc.Z * 2.0f - 1.0f;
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
        vec3 col = Stars(rd, t);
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

        vec3 ground = surf * day + night + earthshine * (1.0f - day) * (0.6f + detail * 0.8f);
        vec3 cloudCol = vec3(0.9f, 0.93f, 1.0f) * (diff * 0.75f + 0.02f) + vec3(1.0f, 0.5f, 0.25f) * Exp(-Pow(nd * 6.0f, 2.0f)) * 0.5f;
        ground = FMix(ground, cloudCol * day + vec3(0.01f, 0.012f, 0.02f) * (1.0f - day), cl * 0.85f);

        // thin atmosphere rim + twilight band + aurora
        float rim = Pow(1.0f - FClamp(OpDot(n, v), 0.0f, 1.0f), 3.2f);
        ground += atm * rim * (0.1f + 0.6f * SmoothStep(-0.25f, 0.4f, nd)) * 0.7f;
        float aur = SmoothStep(0.76f, 0.9f, FAbs(lat)) * (1.0f - SmoothStep(0.9f, 0.99f, FAbs(lat))) * (1.0f - day);
        float curtain = Pow(Noise3(vec3(q.X * 14.0f + t * 0.4f, q.Y * 14.0f, q.Z * 14.0f - t * 0.3f)), 2.0f);
        ground += vec3(0.1f, 1.0f, 0.5f) * aur * curtain * 0.9f + vec3(0.6f, 0.2f, 0.9f) * aur * curtain * rim * 0.5f;

        col = FMix(col, ground, hit);

        float vig = 1.0f - 0.22f * FClamp(nx * nx * 0.5f + ny * ny * 0.5f, 0.0f, 1.0f);
        col = Aces(col * vig * 0.9f);
        col = Gamma(col);
        return vec4(col, 1.0f);
    }
}

/// <summary>1/12 Cinematic letterbox, vignette and rail glints.</summary>
public class IcbmLetterbox : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        float asp = G.Misc.Y / G.Misc.Z;
        float bar = G.Cin4.X * 0.115f;
        float edge = FMin(uv.Y, 1.0f - uv.Y);
        float inBar = SmoothStep(bar, bar - 0.004f, edge);
        float rail = SmoothStep(0.003f, 0.0f, FAbs(edge - bar)) * SmoothStep(0.001f, 0.01f, bar);
        vec2 c = (uv - vec2(0.5f)) * vec2(asp, 1.0f);
        float vg = SmoothStep(0.45f, 1.15f, Length(c)) * 0.55f;
        float a = FClamp(inBar + vg * G.Cin4.X, 0.0f, 1.0f);
        vec3 glint = vec3(0.4f, 0.75f, 1.0f) * rail * (0.5f + 0.5f * Sin(uv.X * 40.0f - G.Misc.X * 6.0f)) * 0.8f;
        return vec4(glint, a) ;
    }
}

/// <summary>2/12 Engine ignition: anamorphic streak, star burst and white-hot core at the missile tail.</summary>
public class IcbmEngineFlare : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        float th = G.Cin0.Y; float t = G.Misc.X;
        float d = Length(fp);
        float core = Pow(FMax(0.0f, 1.0f - d * 3.0f), 3.0f);
        float streak = Pow(FMax(0.0f, 1.0f - FAbs(fp.Y) * 40.0f), 3.0f) * Exp(-FAbs(fp.X) * 2.4f);
        float vstreak = Pow(FMax(0.0f, 1.0f - FAbs(fp.X) * 55.0f), 3.0f) * Exp(-FAbs(fp.Y) * 5.0f) * 0.5f;
        float ang = Atan2(fp.Y, fp.X);
        float rays = Pow(FAbs(Sin(ang * 7.0f + t * 0.8f)), 12.0f) * Exp(-d * 5.0f) * 0.6f;
        vec3 col = FMix(vec3(1.0f, 0.35f, 0.08f), vec3(1.0f, 0.95f, 0.8f), core);
        float flick = 0.85f + 0.15f * Sin(t * 47.0f) * Sin(t * 31.0f);
        vec3 o = col * (core * 0.8f + streak * 0.5f + vstreak * 0.4f + rays * 0.5f) * th * flick;
        vec3 blue = vec3(0.3f, 0.5f, 1.0f) * streak * th * 0.25f * Exp(-FAbs(fp.X) * 4.0f);
        return vec4(o + blue, 0.0f);
    }
}

/// <summary>3/12 Re-entry plasma sheath streaming around the warhead.</summary>
public class IcbmPlasma : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 dir = vec2(G.Ult1.Z, G.Ult1.W);
        float pl = G.Cin0.Z; float t = G.Misc.X;
        float along = OpDot(fp, dir);
        float across = fp.X * dir.Y - fp.Y * dir.X;
        float tail = FMax(-along, 0.0f);
        float width = 0.03f + 0.22f * Pow(tail, 0.7f) + 0.05f * SmoothStep(0.0f, -0.1f, along) ;
        float n = Fbm(vec2(tail * 7.0f - t * 11.0f, across * 9.0f / (0.06f + width)));
        float core = SmoothStep(width, 0.0f, FAbs(across) + (n - 0.5f) * width * 1.2f) * SmoothStep(-0.15f, 0.02f, along * -1.0f + 0.02f) * Exp(-tail * 1.6f);
        float shock = SmoothStep(0.12f, 0.0f, Length(fp - dir * 0.05f)) * 0.6f;
        float hot = core + shock;
        vec3 col = FMix(vec3(0.9f, 0.2f, 0.03f), vec3(1.0f, 0.85f, 0.45f), FClamp(hot, 0.0f, 1.0f));
        col = FMix(col, vec3(0.5f, 0.75f, 1.0f), SmoothStep(0.8f, 1.6f, hot) * 0.6f);
        float vgn = SmoothStep(0.5f, 1.1f, Length(uv - vec2(0.5f))) * pl;
        vec3 fringe = vec3(1.0f, 0.3f, 0.05f) * vgn * (0.4f + Fbm(uv * 6.0f + vec2(t * 3.0f, 0.0f)));
        return vec4(col * hot * pl * 0.55f + fringe * 0.5f, 0.0f);
    }
}

/// <summary>4/12 Radial hyper-speed streaks that scale with missile speed.</summary>
public class IcbmSpeedStreaks : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        float sp = G.Cin6.Z; float t = G.Misc.X;
        float d = Length(fp);
        float ang = Atan2(fp.Y, fp.X);
        float k = Floor(ang * 60.0f);
        float h = Hash(vec2(k, 3.1f));
        float lane = SmoothStep(0.5f, 0.0f, FAbs(Fract(ang * 60.0f) - 0.5f) * 2.0f - h * 0.6f);
        float flow = Fract(d * 1.5f - t * (1.5f + h * 3.0f) + h * 9.0f);
        float streak = lane * SmoothStep(0.0f, 0.2f, flow) * (1.0f - SmoothStep(0.2f, 0.9f, flow)) * SmoothStep(0.1f, 0.6f, d);
        streak *= step(0.72f, h);
        vec3 col = FMix(vec3(0.7f, 0.85f, 1.0f), vec3(1.0f, 0.8f, 0.55f), h);
        return vec4(col * streak * sp * 0.30f, 0.0f);
    }
}

/// <summary>5/12 Silo-bay alarm: pulsing red emergency light and expanding energy rings at launch.</summary>
public class IcbmBayAlarm : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        float bg = G.Cin1.W; float t = G.Misc.X;
        float d = Length(fp);
        float pulse = 0.5f + 0.5f * Sin(t * 9.0f);
        float edge = SmoothStep(0.25f, 1.0f, Length(uv - vec2(0.5f)));
        vec3 alarm = vec3(1.0f, 0.05f, 0.03f) * edge * pulse * bg * 0.9f;
        float r1 = Fract(t * 0.7f); float r2 = Fract(t * 0.7f + 0.5f);
        float ring = SmoothStep(0.012f, 0.0f, FAbs(d - r1 * 0.6f)) * (1.0f - r1) + SmoothStep(0.012f, 0.0f, FAbs(d - r2 * 0.6f)) * (1.0f - r2);
        vec3 energy = vec3(1.0f, 0.35f, 0.15f) * ring * bg * 1.4f;
        float core = Pow(FMax(0.0f, 1.0f - d * 3.5f), 2.0f) * bg;
        return vec4(alarm + energy + vec3(1.0f, 0.55f, 0.3f) * core * 0.8f, 0.0f);
    }
}

/// <summary>6/12 Impact shock wave: distorted bright ring, dust skirt and pressure ripples.</summary>
public class IcbmShockwave : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Cin6.X, G.Cin6.Y)) * vec2(asp, 1.0f);
        float p = G.Cin4.W;
        float d = Length(fp);
        float R = p * 1.6f;
        float fade = 1.0f - SmoothStep(0.3f, 1.0f, p);
        float ang = Atan2(fp.Y, fp.X);
        float wob = Noise(vec2(ang * 3.0f, p * 6.0f)) * 0.05f;
        float ring = SmoothStep(0.05f, 0.0f, FAbs(d - R - wob)) * fade * step(0.001f, p);
        float skirt = SmoothStep(0.35f, 0.0f, R - d) * SmoothStep(-0.02f, 0.0f, R - d) * fade;
        float dust = Fbm(fp * 6.0f + vec2(p * 3.0f)) * skirt;
        float ripple = Sin((d - R) * 90.0f) * SmoothStep(0.3f, 0.0f, FAbs(d - R)) * fade * 0.25f;
        vec3 hotc = FMix(vec3(1.0f, 0.45f, 0.1f), vec3(1.0f, 0.95f, 0.85f), ring);
        float a = FClamp(dust * 0.5f, 0.0f, 0.5f);
        return vec4(hotc * (ring * 1.2f + FMax(ripple, 0.0f)) + vec3(0.35f, 0.18f, 0.08f) * dust * 0.8f, a * 0.4f);
    }
}

/// <summary>7/12 White flash and the cloud-bank wipe the camera punches through.</summary>
public class IcbmWhiteout : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        float asp = G.Misc.Y / G.Misc.Z;
        float w = G.Cin4.Y; float t = G.Misc.X;
        float n = Fbm(vec2(uv.X * asp * 3.0f + t * 0.5f, uv.Y * 3.0f - t * 2.5f));
        float n2 = Fbm(vec2(uv.X * asp * 7.0f - t, uv.Y * 7.0f - t * 5.0f));
        float cover = SmoothStep(0.0f, 1.0f, w * 1.7f - 0.35f + (n - 0.5f) * 0.9f + (n2 - 0.5f) * 0.3f);
        float dens = FClamp(cover, 0.0f, 1.0f);
        vec3 cloud = FMix(vec3(0.55f, 0.6f, 0.7f), vec3(1.0f, 0.97f, 0.92f), n2);
        float f = G.Cin0.W;
        vec3 flash = FMix(vec3(1.0f, 0.75f, 0.45f), vec3(1.0f), FClamp(f, 0.0f, 1.0f));
        float a = FClamp(dens, 0.0f, 1.0f);
        return vec4(cloud * a + flash * f * 1.6f, a);
    }
}

/// <summary>8/12 Chromatic fringes: red / blue ghost ring toward the frame edge that grows with speed.</summary>
public class IcbmChromaFringe : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 c = (uv - vec2(0.5f)) * vec2(asp, 1.0f);
        float d = Length(c);
        float k = G.Cin6.Z * 0.5f + G.Cin0.Z * 0.5f + G.Cin0.W * 0.3f;
        float r = SmoothStep(0.012f, 0.0f, FAbs(d - 0.62f - 0.02f * k)) * 0.5f + SmoothStep(0.06f, 0.0f, FAbs(d - 0.55f)) * 0.15f;
        float b = SmoothStep(0.012f, 0.0f, FAbs(d - 0.60f + 0.02f * k)) * 0.5f + SmoothStep(0.06f, 0.0f, FAbs(d - 0.66f)) * 0.15f;
        vec3 col = vec3(1.0f, 0.1f, 0.05f) * r + vec3(0.1f, 0.4f, 1.0f) * b;
        return vec4(col * FClamp(k, 0.0f, 1.2f) * SmoothStep(0.2f, 0.6f, d), 0.0f);
    }
}

/// <summary>9/12 Targeting HUD: rotating reticle, corner brackets, scan line and telemetry ticks.</summary>
public class IcbmReticle : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Cin6.X, G.Cin6.Y)) * vec2(asp, 1.0f);
        float k = G.Cin4.Z; float t = G.Misc.X;
        float d = Length(fp);
        float ang = Atan2(fp.Y, fp.X);
        float R = 0.16f + 0.05f * (1.0f - k);
        float ring = SmoothStep(0.004f, 0.0f, FAbs(d - R)) * step(0.35f, Fract(ang * 2.5f + t * 0.5f));
        float ring2 = SmoothStep(0.0025f, 0.0f, FAbs(d - R * 0.62f)) * step(0.6f, Fract(ang * 4.0f - t * 0.9f));
        vec2 a = vec2(FAbs(fp.X), FAbs(fp.Y));
        float box = FMax(a.X, a.Y);
        float br = SmoothStep(0.004f, 0.0f, FAbs(box - 0.26f)) * step(0.17f, FMin(a.X, a.Y));
        float cross = (SmoothStep(0.003f, 0.0f, a.X) * step(0.04f, a.Y) * step(a.Y, 0.11f)) + (SmoothStep(0.003f, 0.0f, a.Y) * step(0.04f, a.X) * step(a.X, 0.11f));
        float scan = SmoothStep(0.004f, 0.0f, FAbs(uv.Y - Fract(t * 0.45f))) * 0.12f;
        float tick = step(0.5f, Fract(uv.Y * 60.0f)) * SmoothStep(0.004f, 0.0f, FAbs(uv.X - 0.04f)) * 0.5f;
        vec3 col = FMix(vec3(1.0f, 0.15f, 0.1f), vec3(1.0f, 0.75f, 0.4f), 0.5f + 0.5f * Sin(t * 8.0f));
        float m = ring + ring2 + br + cross;
        return vec4((col * m + vec3(0.3f, 0.8f, 1.0f) * (scan + tick)) * k, 0.0f);
    }
}

/// <summary>10/12 Sun god rays streaming from the sun's screen position.</summary>
public class IcbmGodRays : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec3 L = Normalize(vec3(G.Cin1.X, G.Cin1.Y, G.Cin1.Z));
        float df = OpDot(L, vec3(G.CamFwd.X, G.CamFwd.Y, G.CamFwd.Z));
        float dx = OpDot(L, vec3(G.CamRight.X, G.CamRight.Y, G.CamRight.Z));
        float dy = OpDot(L, vec3(G.CamUp.X, G.CamUp.Y, G.CamUp.Z));
        float inFront = SmoothStep(0.05f, 0.4f, df);
        float sx = 0.5f + 0.5f * dx / (FMax(df, 0.05f) * G.Proj.X * G.Proj.Y);
        float sy = 0.5f - 0.5f * dy / (FMax(df, 0.05f) * G.Proj.X);
        vec2 fp = (uv - vec2(sx, sy)) * vec2(asp, 1.0f);
        float d = Length(fp);
        float ang = Atan2(fp.Y, fp.X);
        float rays = Noise(vec2(ang * 9.0f, G.Misc.X * 0.15f)) * 0.7f + Noise(vec2(ang * 23.0f, -G.Misc.X * 0.2f)) * 0.5f;
        float k = Pow(rays, 2.2f) * Exp(-d * 1.8f) * 0.55f + Exp(-d * 6.0f) * 0.4f;
        float ghost = SmoothStep(0.05f, 0.0f, FAbs(Length(uv - vec2(0.5f) - (vec2(sx, sy) - vec2(0.5f)) * -0.6f) - 0.08f)) * 0.25f;
        float gate = G.Cin1.W * 0.0f + (1.0f - G.Cin0.Z) * (1.0f - G.Cin4.Y);
        return vec4((vec3(1.0f, 0.88f, 0.65f) * k + vec3(0.4f, 0.7f, 1.0f) * ghost) * inFront * gate * 0.35f, 0.0f);
    }
}

/// <summary>11/12 Film grain, scanlines and teal-orange grade.</summary>
public class IcbmFilmGrade : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        float t = G.Misc.X;
        float g = Hash(vec2(fc.X + Floor(t * 24.0f) * 13.7f, fc.Y * 1.3f));
        float scan = 0.5f + 0.5f * Sin(fc.Y * 1.5f);
        vec3 teal = vec3(0.0f, 0.12f, 0.2f);
        vec3 warm = vec3(0.2f, 0.09f, 0.0f);
        float m = uv.Y;
        vec3 tint = FMix(teal, warm, m) * 0.18f;
        float gr = (g - 0.5f) * 0.06f + scan * 0.012f;
        return vec4(tint + vec3(gr), 0.0f);
    }
}

/// <summary>12/12 Aftermath: scorched warm grade, floating ash and heat shimmer after the strike.</summary>
public class IcbmAftermath : IcbmBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        float asp = G.Misc.Y / G.Misc.Z;
        float p = G.Cin4.W; float t = G.Misc.X;
        float on = SmoothStep(0.0f, 0.15f, p) * (1.0f - SmoothStep(0.85f, 1.0f, p));
        vec2 fp = (uv - vec2(G.Cin6.X, G.Cin6.Y)) * vec2(asp, 1.0f);
        float glowd = Exp(-Length(fp) * 2.2f) * on;
        float ash = SmoothStep(0.62f, 0.9f, Noise(vec2(uv.X * asp * 40.0f, uv.Y * 40.0f + t * 6.0f))) * on * 0.5f;
        float band = SmoothStep(0.5f, 1.0f, uv.Y) * on * (0.6f + 0.4f * Fbm(vec2(uv.X * 6.0f + t, uv.Y * 3.0f)));
        float vg = SmoothStep(0.35f, 1.1f, Length(uv - vec2(0.5f))) * on * 0.5f;
        vec3 col = vec3(1.0f, 0.38f, 0.08f) * (glowd * 0.7f + band * 0.35f) + vec3(1.0f, 0.7f, 0.4f) * ash;
        return vec4(col, 0.0f) + vec4(vec3(0.0f), vg * 0.6f);
    }
}
