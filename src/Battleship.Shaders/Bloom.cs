using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using YotsubaShader.SpirvSyntax.Resources.Types;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;

namespace Battleship.Shaders;

/// <summary>Half-resolution bright pass fused with a horizontal 9-tap gaussian. Source: the full-resolution scene.</summary>
public class BloomBright
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [DescriptorSet(1)] [Binding(1)]
    public sampler2D Src;

    public vec3 Tap(vec2 uv)
    {
        vec4 c = OpImageSampleImplicitLod(Src, uv);
        float l = FMax(c.X, FMax(c.Y, c.Z));
        float k = SmoothStep(0.86f, 1.02f, l) * 0.9f;
        return vec3(c.X, c.Y, c.Z) * k;
    }

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        vec2 uv = vec2(fc.X / (G.Misc.Y * 0.5f), fc.Y / (G.Misc.Z * 0.5f)) * G.Post.Y;
        float s = 3.0f * G.Post.Y / G.Misc.Y;
        vec3 sum = Tap(uv) * 0.2270f;
        sum += (Tap(uv + vec2(s, 0.0f)) + Tap(uv - vec2(s, 0.0f))) * 0.1945f;
        sum += (Tap(uv + vec2(s * 2.0f, 0.0f)) + Tap(uv - vec2(s * 2.0f, 0.0f))) * 0.1216f;
        sum += (Tap(uv + vec2(s * 3.0f, 0.0f)) + Tap(uv - vec2(s * 3.0f, 0.0f))) * 0.0540f;
        sum += (Tap(uv + vec2(s * 4.0f, 0.0f)) + Tap(uv - vec2(s * 4.0f, 0.0f))) * 0.0162f;
        return vec4(sum, 1.0f);
    }
}

/// <summary>Vertical 9-tap gaussian over the half-resolution horizontal result.</summary>
public class BloomBlurV
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [DescriptorSet(1)] [Binding(1)]
    public sampler2D Src;

    public vec3 Tap(vec2 uv)
    {
        vec4 c = OpImageSampleImplicitLod(Src, uv);
        return vec3(c.X, c.Y, c.Z);
    }

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        vec2 uv = vec2(fc.X / (G.Misc.Y * 0.5f), fc.Y / (G.Misc.Z * 0.5f)) * G.Post.Y;
        float s = 3.0f * G.Post.Y / G.Misc.Z;
        vec3 sum = Tap(uv) * 0.2270f;
        sum += (Tap(uv + vec2(0.0f, s)) + Tap(uv - vec2(0.0f, s))) * 0.1945f;
        sum += (Tap(uv + vec2(0.0f, s * 2.0f)) + Tap(uv - vec2(0.0f, s * 2.0f))) * 0.1216f;
        sum += (Tap(uv + vec2(0.0f, s * 3.0f)) + Tap(uv - vec2(0.0f, s * 3.0f))) * 0.0540f;
        sum += (Tap(uv + vec2(0.0f, s * 4.0f)) + Tap(uv - vec2(0.0f, s * 4.0f))) * 0.0162f;
        return vec4(sum, 1.0f);
    }
}

/// <summary>Final composite: scene screen-blended with the bloom, plus a gentle vignette.</summary>
public class BloomComposite
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [DescriptorSet(1)] [Binding(1)]
    public sampler2D Scene;

    [DescriptorSet(1)] [Binding(2)]
    public sampler2D Bloom;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        vec2 disp = vec2(G.Misc.Y, G.Misc.Z) / G.Post.Y;
        vec2 uvd = vec2(fc.X / disp.X, fc.Y / disp.Y);
        vec2 uv = uvd * G.Post.Y;
        vec4 s = OpImageSampleImplicitLod(Scene, uv);
        vec4 b = OpImageSampleImplicitLod(Bloom, uv);
        vec3 sc = vec3(s.X, s.Y, s.Z);
        vec3 bl = vec3(b.X, b.Y, b.Z) * 0.85f * G.Post.X;
        vec3 col = vec3(1.0f) - (vec3(1.0f) - sc) * (vec3(1.0f) - bl);
        float nx = uvd.X * 2.0f - 1.0f;
        float ny = uvd.Y * 2.0f - 1.0f;
        float vig = 1.0f - 0.18f * FClamp(nx * nx * 0.5f + ny * ny * 0.5f, 0.0f, 1.0f);
        return vec4(col * vig, 1.0f);
    }
}
