using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;

namespace Battleship.Shaders.Ultimates;

// ───────────── TORPEDO ULTIMATE: "Abyssal Wake" — ten layers, cold teal / cyan, water themed ─────────────
// Per-frame inputs (SceneGlobals): Ult0 = (progress, intensity, seed, seconds), Ult1 = (focus uv, screen dir), Ult2 = (accent rgb, kind).

/// <summary>1/10 Dark teal vignette that closes in like pressure from the deep.</summary>
public class TorpedoAbyssVignette : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 c = uv - vec2(0.5f, 0.5f);
        float r = Length(c * vec2(G.Misc.Y / G.Misc.Z, 1.0f));
        float env = Window(G.Ult0.X, 0.0f, 1.0f, 0.12f, 0.25f) * G.Ult0.Y;
        float v = SmoothStep(0.25f, 0.95f, r) * env;
        float n = Fbm(uv * 4.0f + vec2(G.Ult0.W * 0.4f, 0.0f));
        vec3 tint = FMix(vec3(0.01f, 0.09f, 0.14f), vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z) * 0.35f, n);
        float a = FClamp(v * 0.85f, 0.0f, 0.9f);
        return vec4(tint * a, a);
    }
}

/// <summary>2/10 Drifting caustic web of light, like sun through surface waves.</summary>
public class TorpedoCausticWeb : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 p = vec2(uv.X * asp, uv.Y) * 7.0f;
        float t = G.Ult0.W;
        float s1 = Sin(p.X * 1.9f + Sin(p.Y * 1.4f + t * 0.9f) * 1.6f + t * 0.8f);
        float s2 = Sin(p.Y * 2.3f + Sin(p.X * 1.1f - t * 0.7f) * 1.9f - t * 0.6f);
        float w = 1.0f - FAbs(s1 + s2) * 0.5f;
        float web = Pow(FClamp(w, 0.0f, 1.0f), 7.0f);
        float env = Window(G.Ult0.X, 0.08f, 0.92f, 0.15f, 0.2f) * G.Ult0.Y;
        vec3 col = FMix(vec3(0.2f, 0.9f, 1.0f), vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z), 0.4f);
        return vec4(col * web * env * 0.55f, 0.0f);
    }
}

/// <summary>3/10 Bubbles rising through the frame: ring + highlight per cell.</summary>
public class TorpedoBubbleStream : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        float t = G.Ult0.W;
        vec2 g = vec2(uv.X * asp * 13.0f, uv.Y * 7.0f + t * 1.6f);
        vec2 cell = vec2(Floor(g.X), Floor(g.Y));
        vec2 f = vec2(Fract(g.X), Fract(g.Y)) - vec2(0.5f, 0.5f);
        vec2 off = vec2(Hash(cell) - 0.5f, Hash(cell + vec2(5.0f, 1.0f)) - 0.5f) * 0.5f;
        float rad = 0.07f + 0.13f * Hash(cell + vec2(9.0f, 4.0f));
        float present = Step(0.55f, Hash(cell + vec2(3.0f, 8.0f)));
        vec2 q = f - off;
        float d = Length(q);
        float ring = SmoothStep(0.035f, 0.0f, FAbs(d - rad));
        float glint = SmoothStep(0.05f, 0.0f, Length(q - vec2(-rad * 0.4f, -rad * 0.4f)));
        float env = Window(G.Ult0.X, 0.05f, 0.95f, 0.2f, 0.2f) * G.Ult0.Y;
        vec3 col = vec3(0.75f, 0.97f, 1.0f);
        return vec4(col * (ring * 0.7f + glint) * present * env, 0.0f);
    }
}

/// <summary>4/10 Sonar pings: concentric rings with compass ticks radiating from the torpedo.</summary>
public class TorpedoSonarPing : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 c = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        float d = Length(c);
        float ang = Atan2(c.Y, c.X);
        float p = G.Ult0.X;
        float ring = 0.0f;
        float r0 = p * 1.5f;
        ring += SmoothStep(0.012f, 0.0f, FAbs(d - r0)) * (1.0f - SmoothStep(0.0f, 1.5f, r0));
        float r1 = p * 1.5f - 0.22f;
        ring += SmoothStep(0.010f, 0.0f, FAbs(d - r1)) * (1.0f - SmoothStep(0.0f, 1.3f, r1)) * Step(0.0f, r1);
        float r2 = p * 1.5f - 0.44f;
        ring += SmoothStep(0.008f, 0.0f, FAbs(d - r2)) * (1.0f - SmoothStep(0.0f, 1.1f, r2)) * Step(0.0f, r2);
        float tick = Step(0.86f, Fract(ang * 24.0f / 6.2831853f)) * SmoothStep(0.02f, 0.0f, FAbs(d - r0 + 0.03f));
        float env = G.Ult0.Y * Window(p, 0.0f, 1.0f, 0.05f, 0.25f);
        vec3 col = FMix(vec3(0.3f, 1.0f, 0.8f), vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z), 0.35f);
        return vec4(col * (ring * 0.8f + tick * 0.9f) * env, 0.0f);
    }
}

/// <summary>5/10 A vertical water column erupting at the focus point, with fbm spray.</summary>
public class TorpedoWaterColumn : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        float p = G.Ult0.X;
        float grow = SmoothStep(0.22f, 0.5f, p);
        float dx = (uv.X - G.Ult1.X) * asp;
        float h = (G.Ult1.Y - uv.Y);          // positive above the focus point (screen y grows downward)
        float width = (0.07f + 0.05f * grow) * SmoothStep(-0.05f, 0.15f, h);
        float body = SmoothStep(width, width * 0.35f, FAbs(dx)) * SmoothStep(-0.02f, 0.05f, h) * (1.0f - SmoothStep(0.15f, 0.2f + 0.7f * grow, h));
        float n = Fbm(vec2(dx * 18.0f, h * 6.0f - G.Ult0.W * 5.0f));
        float spray = SmoothStep(0.35f, 0.75f, n) * body;
        float env = Window(p, 0.2f, 0.9f, 0.08f, 0.2f) * G.Ult0.Y;
        vec3 col = FMix(vec3(0.85f, 0.97f, 1.0f), vec3(0.3f, 0.8f, 1.0f), SmoothStep(0.0f, 0.6f, h));
        float a = FClamp(spray * 0.7f * env, 0.0f, 0.8f);
        return vec4(col * a * 1.2f, a * 0.4f);
    }
}

/// <summary>6/10 Refraction-like shock ripple: a bright rim followed by a dark trough.</summary>
public class TorpedoRippleShock : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        float d = Length((uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f));
        float p = G.Ult0.X;
        float R = (p - 0.2f) * 1.9f;
        float x = d - R;
        float rim = SmoothStep(0.03f, 0.0f, FAbs(x));
        float trough = SmoothStep(0.10f, 0.0f, FAbs(x + 0.07f)) * (1.0f - rim);
        float wob = 0.5f + 0.5f * Sin(d * 90.0f - G.Ult0.W * 18.0f);
        float env = Step(0.2f, p) * (1.0f - SmoothStep(0.65f, 1.0f, p)) * G.Ult0.Y;
        vec3 col = vec3(0.55f, 0.95f, 1.0f);
        float a = trough * 0.35f * env;
        return vec4(col * (rim * 0.9f + wob * rim * 0.4f) * env, a);
    }
}

/// <summary>7/10 Depth-charge flash: a hard cold-white burst that bleaches the frame for a few frames.</summary>
public class TorpedoDepthFlash : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        float d = Length((uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f));
        float p = G.Ult0.X;
        float pulse = Pow(FMax(0.0f, 1.0f - FAbs(p - 0.2f) / 0.06f), 2.0f);
        float falloff = 1.0f - SmoothStep(0.0f, 1.2f, d);
        float core = SmoothStep(0.25f, 0.0f, d) * pulse;
        float k = (pulse * (0.35f + 0.65f * falloff) + core) * G.Ult0.Y;
        vec3 col = FMix(vec3(0.8f, 1.0f, 1.0f), vec3(1.0f, 1.0f, 1.0f), core);
        return vec4(col * k, 0.0f);
    }
}

/// <summary>8/10 Foam streaks racing along the travel direction.</summary>
public class TorpedoFoamStreaks : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 dir = vec2(G.Ult1.Z, G.Ult1.W);
        vec2 perp = vec2(-dir.Y, dir.X);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float across = OpDot(c, perp) * 38.0f;
        float along = OpDot(c, dir) * 3.0f - G.Ult0.W * 4.0f;
        float lane = Floor(across);
        float len = 0.35f + 0.55f * Hash(vec2(lane, 2.0f));
        float streak = SmoothStep(0.0f, 0.15f, Fract(along * (0.5f + Hash(vec2(lane, 7.0f)))) ) * (1.0f - SmoothStep(len * 0.4f, len, Fract(along * (0.5f + Hash(vec2(lane, 7.0f))))));
        float thin = SmoothStep(0.5f, 0.15f, FAbs(Fract(across) - 0.5f));
        float live = Step(0.5f, Hash(vec2(lane, 11.0f)));
        float env = Window(G.Ult0.X, 0.2f, 0.9f, 0.12f, 0.2f) * G.Ult0.Y;
        return vec4(vec3(0.9f, 1.0f, 1.0f) * streak * thin * live * env * 0.8f, 0.0f);
    }
}

/// <summary>9/10 Anime cut-in: a diagonal navy panel with halftone dots and bright edge rails.</summary>
public class TorpedoCutInBand : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        float p = G.Ult0.X;
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        vec2 n = Normalize(vec2(0.28f, 1.0f));
        float across = OpDot(c, n);
        float open = SmoothStep(0.0f, 0.12f, p) * (1.0f - SmoothStep(0.55f, 0.72f, p));
        float half = 0.2f * open;
        float inside = SmoothStep(half, half - 0.008f, FAbs(across));
        float rail = SmoothStep(0.012f, 0.0f, FAbs(FAbs(across) - half));
        vec2 hp = vec2(OpDot(c, vec2(0.866f, 0.5f)), OpDot(c, vec2(-0.5f, 0.866f))) * 60.0f;
        float dots = SmoothStep(0.5f, 0.2f, Length(vec2(Fract(hp.X), Fract(hp.Y)) - vec2(0.5f, 0.5f)));
        dots *= SmoothStep(-0.2f, half, across) * 0.5f;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        vec3 panel = FMix(vec3(0.01f, 0.05f, 0.1f), acc * 0.4f, dots);
        float a = inside * 0.78f * G.Ult0.Y;
        vec3 col = panel * a + acc * rail * open * 1.4f * G.Ult0.Y;
        return vec4(col, a);
    }
}

/// <summary>10/10 Chromatic fringes on the frame edge plus fine scanlines (CRT sonar feel).</summary>
public class TorpedoChromaFringe : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float r = Length(c);
        float edge = SmoothStep(0.35f, 0.9f, r);
        float t = G.Ult0.W;
        float br = 0.5f + 0.5f * Sin(r * 55.0f - t * 9.0f);
        float bb = 0.5f + 0.5f * Sin(r * 55.0f - t * 9.0f + 1.4f);
        float scan = 0.5f + 0.5f * Sin(fc.Y * 1.7f);
        float env = Window(G.Ult0.X, 0.04f, 0.96f, 0.1f, 0.2f) * G.Ult0.Y;
        vec3 col = vec3(1.0f, 0.15f, 0.25f) * br + vec3(0.1f, 0.5f, 1.0f) * bb;
        return vec4(col * edge * env * (0.25f + 0.2f * scan), 0.0f);
    }
}
