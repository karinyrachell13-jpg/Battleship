using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;

namespace Battleship.Shaders.Ultimates;

/// <summary>1/10 Ember-red vignette with turbulent smoke.</summary>
public class MissileHeatVignette : UltBase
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
        float v = SmoothStep(0.3f, 1.0f, Length(c)) * Window(p, 0.0f, 1.0f, 0.1f, 0.25f) * I;
        float n = Fbm(uv * 5.0f + vec2(0.0f, -t * 0.6f));
        vec3 col = FMix(vec3(0.25f, 0.03f, 0.0f), acc * 0.5f, n);
        float a = FClamp(v * 0.8f, 0.0f, 0.85f);
        return vec4(col * a, a);
    }
}

/// <summary>2/10 Hot white-orange core flare that blooms at the warhead.</summary>
public class MissileCoreFlare : UltBase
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
        float k = Pow(FMax(0.0f, 1.0f - d * 2.2f), 3.0f);
        float pulse = 0.6f + 0.4f * Sin(t * 30.0f);
        float env = Window(p, 0.0f, 1.0f, 0.05f, 0.2f) * I;
        vec3 col = FMix(acc, vec3(1.0f, 0.95f, 0.8f), k);
        return vec4(col * k * pulse * env * 1.4f, 0.0f);
    }
}

/// <summary>3/10 Expanding double shock ring with bright leading edge.</summary>
public class MissileShockRing : UltBase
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
        float R = FMax(0.0f, p - 0.35f) * 2.2f;
        float ring = SmoothStep(0.02f, 0.0f, FAbs(d - R)) + 0.5f * SmoothStep(0.03f, 0.0f, FAbs(d - R * 0.8f));
        float env = Step(0.35f, p) * (1.0f - SmoothStep(0.7f, 1.0f, p)) * I;
        return vec4(FMix(acc, vec3(1.0f, 1.0f, 0.9f), 0.4f) * ring * env, 0.0f);
    }
}

/// <summary>4/10 Diagonal blade slashes radiating from the focus.</summary>
public class MissileRadialSlash : UltBase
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
        float ang = Atan2(fp.Y, fp.X);
        float d = Length(fp);
        float blade = Pow(FMax(0.0f, Cos(ang * 7.0f + 0.8f * Sin(t * 3.0f))), 24.0f);
        float reach = SmoothStep(0.0f, 0.05f, d) * (1.0f - SmoothStep(0.2f, 0.2f + p * 1.2f, d));
        float env = Window(p, 0.3f, 0.75f, 0.05f, 0.2f) * I;
        return vec4(vec3(1.0f, 0.85f, 0.6f) * blade * reach * env * 1.2f, 0.0f);
    }
}

/// <summary>5/10 Streaking speed lines converging on the target.</summary>
public class MissileSpeedLines : UltBase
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
        float ang = Atan2(fp.Y, fp.X);
        float lane = Floor(ang * 40.0f);
        float live = Step(0.6f, Hash(vec2(lane, 3.0f)));
        float run = Fract(d * 2.0f - t * (2.0f + 3.0f * Hash(vec2(lane, 5.0f))));
        float line = SmoothStep(0.0f, 0.1f, run) * (1.0f - SmoothStep(0.1f, 0.5f, run));
        float thin = SmoothStep(0.5f, 0.1f, FAbs(Fract(ang * 40.0f) - 0.5f));
        float env = Window(p, 0.05f, 0.9f, 0.1f, 0.2f) * I * SmoothStep(0.2f, 0.6f, d);
        return vec4(vec3(1.0f, 0.9f, 0.75f) * line * thin * live * env * 0.9f, 0.0f);
    }
}

/// <summary>6/10 Rising ember sparks with flicker.</summary>
public class MissileEmberSparks : UltBase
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
        vec2 g = vec2(uv.X * asp * 22.0f, uv.Y * 12.0f + t * 3.0f);
        vec2 cell = vec2(Floor(g.X), Floor(g.Y));
        vec2 f = vec2(Fract(g.X), Fract(g.Y)) - vec2(0.5f, 0.5f);
        vec2 off = vec2(Hash(cell) - 0.5f, Hash(cell + vec2(2.0f, 7.0f)) - 0.5f) * 0.6f;
        float d = Length(f - off);
        float live = Step(0.7f, Hash(cell + vec2(8.0f, 1.0f)));
        float flick = 0.5f + 0.5f * Sin(t * 20.0f + Hash(cell) * 6.28f);
        float s = SmoothStep(0.08f, 0.0f, d) * live * flick;
        float env = Window(p, 0.2f, 1.0f, 0.15f, 0.2f) * I;
        return vec4(FMix(acc, vec3(1.0f, 0.8f, 0.3f), 0.5f) * s * env * 1.5f, 0.0f);
    }
}

/// <summary>7/10 Horizontal heat-haze bands that shimmer across the frame.</summary>
public class MissileHeatBands : UltBase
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
        float band = Sin(uv.Y * 60.0f + Sin(uv.X * 8.0f + t * 3.0f) * 2.0f - t * 12.0f);
        float k = SmoothStep(0.85f, 1.0f, band) * (1.0f - SmoothStep(0.0f, 0.9f, Length(fp)));
        float env = Window(p, 0.1f, 0.95f, 0.15f, 0.2f) * I;
        return vec4(vec3(1.0f, 0.55f, 0.2f) * k * env * 0.5f, 0.0f);
    }
}

/// <summary>8/10 Red/cyan fringing on the frame border.</summary>
public class MissileChromaSplit : UltBase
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
        float r = Length(c);
        float e = SmoothStep(0.4f, 0.95f, r);
        float a = 0.5f + 0.5f * Sin(r * 70.0f - t * 14.0f);
        float b = 0.5f + 0.5f * Sin(r * 70.0f - t * 14.0f + 1.8f);
        float env = Window(p, 0.1f, 0.9f, 0.1f, 0.2f) * I;
        return vec4((vec3(1.0f, 0.1f, 0.05f) * a + vec3(0.0f, 0.6f, 1.0f) * b) * e * env * 0.35f, 0.0f);
    }
}

/// <summary>9/10 Cut-in panel: steep diagonal band with halftone and bright rails.</summary>
public class MissileCutInBand : UltBase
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
        vec2 n = Normalize(vec2(-0.35f, 1.0f));
        float across = OpDot(c, n);
        float open = SmoothStep(0.0f, 0.1f, p) * (1.0f - SmoothStep(0.5f, 0.65f, p));
        float hw = 0.17f * open;
        float inside = SmoothStep(hw, hw - 0.008f, FAbs(across));
        float rail = SmoothStep(0.012f, 0.0f, FAbs(FAbs(across) - hw));
        vec2 hp = vec2(OpDot(c, vec2(0.7f, 0.7f)), OpDot(c, vec2(-0.7f, 0.7f))) * 55.0f;
        float dots = SmoothStep(0.5f, 0.15f, Length(vec2(Fract(hp.X), Fract(hp.Y)) - vec2(0.5f, 0.5f))) * 0.5f;
        vec3 panel = FMix(vec3(0.08f, 0.01f, 0.0f), acc * 0.5f, dots);
        float a = inside * 0.8f * I;
        return vec4(panel * a + acc * rail * open * 1.5f * I, a);
    }
}

/// <summary>10/10 Impact flash then warm scorch colour grade.</summary>
public class MissileScorchGrade : UltBase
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
        float flash = Pow(FMax(0.0f, 1.0f - FAbs(p - 0.4f) / 0.05f), 2.0f);
        float grade = SmoothStep(0.4f, 0.55f, p) * (1.0f - SmoothStep(0.7f, 1.0f, p)) * 0.22f;
        vec3 col = vec3(1.0f, 0.95f, 0.85f) * flash + vec3(0.9f, 0.35f, 0.1f) * grade;
        return vec4(col * I, 0.0f);
    }
}
