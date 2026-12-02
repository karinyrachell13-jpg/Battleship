using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;

namespace Battleship.Shaders.Ultimates;

/// <summary>1/10 Pale-blue sky vignette with high-altitude haze.</summary>
public class AircraftSkyVignette : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float p = G.Ult0.X; float t = G.Ult0.W; float I = G.Ult0.Y;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        float v = SmoothStep(0.35f, 1.0f, Length(c)) * Window(p, 0.0f, 1.0f, 0.1f, 0.25f) * I;
        float n = Fbm(uv * 3.0f + vec2(t * 0.2f, 0.0f));
        vec3 col = FMix(vec3(0.15f, 0.35f, 0.6f), vec3(0.85f, 0.95f, 1.0f), n);
        float a = FClamp(v * 0.6f, 0.0f, 0.7f);
        return vec4(col * a, a);
    }
}

/// <summary>2/10 Twin contrail ribbons that sweep across the frame.</summary>
public class AircraftContrails : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float p = G.Ult0.X; float t = G.Ult0.W; float I = G.Ult0.Y;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        float x = uv.X * asp;
        float y1 = 0.35f + 0.1f * Sin(x * 3.0f - t * 2.0f);
        float y2 = 0.65f + 0.1f * Sin(x * 3.0f - t * 2.0f + 2.0f);
        float a1 = SmoothStep(0.012f, 0.0f, FAbs(uv.Y - y1));
        float a2 = SmoothStep(0.012f, 0.0f, FAbs(uv.Y - y2));
        float sweep = SmoothStep(p * 1.6f - 0.3f, p * 1.6f - 0.6f, uv.X);
        float env = Window(p, 0.05f, 0.95f, 0.1f, 0.2f) * I;
        return vec4(vec3(1.0f, 1.0f, 1.0f) * (a1 + a2) * sweep * env * 0.7f, 0.0f);
    }
}

/// <summary>3/10 Streaming cloud wisps rushing past.</summary>
public class AircraftCloudWisps : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float p = G.Ult0.X; float t = G.Ult0.W; float I = G.Ult0.Y;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        float n = Fbm(vec2(uv.X * asp * 3.0f - t * 2.5f, uv.Y * 9.0f));
        float w = SmoothStep(0.55f, 0.8f, n);
        float env = Window(p, 0.05f, 0.95f, 0.15f, 0.2f) * I * SmoothStep(0.15f, 0.7f, Length(c));
        return vec4(vec3(0.95f, 0.98f, 1.0f) * w * env * 0.5f, 0.0f);
    }
}

/// <summary>4/10 Chevron wing sweep wipes that point at the target.</summary>
public class AircraftWingChevron : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float p = G.Ult0.X; float t = G.Ult0.W; float I = G.Ult0.Y;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        float d = FAbs(fp.X) * 0.9f + fp.Y;
        float front = p * 2.5f - 0.5f;
        float k = SmoothStep(0.015f, 0.0f, FAbs(d - front)) + 0.5f * SmoothStep(0.015f, 0.0f, FAbs(d - front + 0.12f));
        float env = Window(p, 0.0f, 0.8f, 0.05f, 0.25f) * I;
        return vec4(FMix(vec3(0.8f, 0.95f, 1.0f), acc, 0.4f) * k * env, 0.0f);
    }
}

/// <summary>5/10 Tactical radar grid with rotating sweep line.</summary>
public class AircraftRadarGrid : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float p = G.Ult0.X; float t = G.Ult0.W; float I = G.Ult0.Y;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        vec2 g = vec2(Fract(uv.X * asp * 14.0f), Fract(uv.Y * 14.0f));
        float grid = SmoothStep(0.03f, 0.0f, FMin(FAbs(g.X - 0.5f) * 0.0f + g.X, FMin(g.Y, FMin(1.0f - g.X, 1.0f - g.Y))));
        float ang = Atan2(fp.Y, fp.X);
        float sweep = Pow(FMax(0.0f, Cos(ang - t * 3.0f)), 40.0f);
        float env = Window(p, 0.05f, 0.9f, 0.12f, 0.2f) * I;
        return vec4(vec3(0.3f, 1.0f, 0.7f) * (grid * 0.25f + sweep * 0.5f) * env, 0.0f);
    }
}

/// <summary>6/10 Anamorphic horizontal lens streak with rainbow tint.</summary>
public class AircraftLensStreak : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float p = G.Ult0.X; float t = G.Ult0.W; float I = G.Ult0.Y;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        float h = SmoothStep(0.015f, 0.0f, FAbs(uv.Y - G.Ult1.Y));
        float fall = 1.0f - SmoothStep(0.0f, 1.0f, FAbs(uv.X - G.Ult1.X));
        float tint = 0.5f + 0.5f * Sin((uv.X - G.Ult1.X) * 12.0f);
        vec3 col = FMix(vec3(0.5f, 0.8f, 1.0f), vec3(1.0f, 0.7f, 0.9f), tint);
        float env = Window(p, 0.2f, 0.8f, 0.1f, 0.2f) * I;
        return vec4(col * h * fall * env * 1.3f, 0.0f);
    }
}

/// <summary>7/10 Four-point star glint over the bomb release point.</summary>
public class AircraftStarBurst : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float p = G.Ult0.X; float t = G.Ult0.W; float I = G.Ult0.Y;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        float d = Length(fp);
        float s = Pow(FMax(0.0f, 1.0f - FAbs(fp.X) * 18.0f), 4.0f) * Pow(FMax(0.0f, 1.0f - FAbs(fp.Y) * 2.5f), 2.0f) + Pow(FMax(0.0f, 1.0f - FAbs(fp.Y) * 18.0f), 4.0f) * Pow(FMax(0.0f, 1.0f - FAbs(fp.X) * 2.5f), 2.0f);
        float core = SmoothStep(0.12f, 0.0f, d);
        float env = Window(p, 0.25f, 0.7f, 0.05f, 0.2f) * I;
        return vec4(vec3(1.0f, 0.97f, 0.85f) * (s * 0.8f + core) * env, 0.0f);
    }
}

/// <summary>8/10 Ground-level blast ring flattened into an ellipse.</summary>
public class AircraftBlastRing : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float p = G.Ult0.X; float t = G.Ult0.W; float I = G.Ult0.Y;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        vec2 e = vec2(fp.X, fp.Y * 2.2f);
        float d = Length(e);
        float R = FMax(0.0f, p - 0.4f) * 1.8f;
        float ring = SmoothStep(0.025f, 0.0f, FAbs(d - R));
        float dust = Fbm(e * 9.0f + vec2(t, 0.0f)) * SmoothStep(R + 0.05f, R - 0.2f, d) * Step(0.4f, p);
        float env = (1.0f - SmoothStep(0.75f, 1.0f, p)) * I;
        vec3 col = FMix(vec3(1.0f, 0.85f, 0.5f), vec3(1.0f, 1.0f, 1.0f), ring);
        return vec4(col * (ring + dust * 0.25f) * env, 0.0f);
    }
}

/// <summary>9/10 Cut-in panel: shallow band with chevrons.</summary>
public class AircraftCutInBand : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float p = G.Ult0.X; float t = G.Ult0.W; float I = G.Ult0.Y;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        vec2 n = Normalize(vec2(0.12f, 1.0f));
        float across = OpDot(c, n);
        float open = SmoothStep(0.0f, 0.1f, p) * (1.0f - SmoothStep(0.5f, 0.65f, p));
        float hw = 0.15f * open;
        float inside = SmoothStep(hw, hw - 0.008f, FAbs(across));
        float rail = SmoothStep(0.012f, 0.0f, FAbs(FAbs(across) - hw));
        float chev = SmoothStep(0.02f, 0.0f, FAbs(Fract(c.X * 6.0f - FAbs(across) * 3.0f + t * 2.0f) - 0.5f) - 0.15f) * 0.3f;
        vec3 panel = FMix(vec3(0.02f, 0.08f, 0.16f), acc * 0.6f, chev);
        float a = inside * 0.78f * I;
        return vec4(panel * a + acc * rail * open * 1.4f * I, a);
    }
}

/// <summary>10/10 Golden-hour grade with floating dust motes.</summary>
public class AircraftGoldGrade : UltBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        float asp = G.Misc.Y / G.Misc.Z;
        vec2 uv = vec2(fc.X / G.Misc.Y, fc.Y / G.Misc.Z);
        vec2 fp = (uv - vec2(G.Ult1.X, G.Ult1.Y)) * vec2(asp, 1.0f);
        vec2 c = (uv - vec2(0.5f, 0.5f)) * vec2(asp, 1.0f);
        float p = G.Ult0.X; float t = G.Ult0.W; float I = G.Ult0.Y;
        vec3 acc = vec3(G.Ult2.X, G.Ult2.Y, G.Ult2.Z);
        vec2 g = vec2(uv.X * asp * 18.0f + t * 0.5f, uv.Y * 10.0f - t * 0.8f);
        vec2 cell = vec2(Floor(g.X), Floor(g.Y));
        vec2 f = vec2(Fract(g.X), Fract(g.Y)) - vec2(0.5f, 0.5f);
        float d = Length(f - (vec2(Hash(cell), Hash(cell + vec2(4.0f, 2.0f))) - vec2(0.5f, 0.5f)) * 0.6f);
        float mote = SmoothStep(0.07f, 0.0f, d) * Step(0.75f, Hash(cell + vec2(1.0f, 9.0f)));
        float grade = Window(p, 0.1f, 1.0f, 0.2f, 0.2f) * 0.1f;
        float env = Window(p, 0.1f, 1.0f, 0.2f, 0.2f) * I;
        return vec4(vec3(1.0f, 0.8f, 0.45f) * (grade + mote * 0.9f * env), 0.0f);
    }
}
