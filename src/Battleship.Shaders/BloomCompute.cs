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
/// Compute bloom. The scene is thresholded and reduced to a quarter-resolution RGBA float buffer (4x4 footprint per texel),
/// then blurred horizontally and vertically with a 13-tap gaussian. Replaces three fullscreen render passes: no render-pass
/// load/store round trips, and a sixteenth of the fragment work.
/// Layout (set 0): 0 SceneGlobals, 1 source buffer, 2 destination buffer, 3 scene sampler. Post.Z/W = quarter-res width/height.
/// </summary>
public class BloomDownC
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(0)] [Binding(1)]
    public float[] Src;

    [StorageBuffer] [DescriptorSet(0)] [Binding(2)]
    public float[] Dst;

    [DescriptorSet(0)] [Binding(3)]
    public sampler2D Scene;

    public vec3 Tap(vec2 uv)
    {
        vec4 c = OpImageSampleExplicitLod(Scene, uv, 0.0f);
        float l = FMax(c.X, FMax(c.Y, c.Z));
        float k = SmoothStep(0.86f, 1.02f, l) * 0.9f;
        return vec3(c.X, c.Y, c.Z) * k;
    }

    [ShaderStage(Stage.Compute)]
    [numthreads(8, 8, 1)]
    public void Main([BuiltIn_GlobalInvocationId] uvec3 gid)
    {
        int qw = (int)G.Post.Z;
        int qh = (int)G.Post.W;
        int x = (int)gid.X;
        int y = (int)gid.Y;
        if (x >= qw || y >= qh) { return; }
        vec2 uv = vec2(((float)x + 0.5f) / G.Post.Z, ((float)y + 0.5f) / G.Post.W) * G.Post.Y;
        vec2 o = vec2(1.0f / G.Misc.Y, 1.0f / G.Misc.Z) * G.Post.Y * 1.0f;
        vec3 s = (Tap(uv + vec2(-o.X, -o.Y)) + Tap(uv + vec2(o.X, -o.Y)) + Tap(uv + vec2(-o.X, o.Y)) + Tap(uv + vec2(o.X, o.Y))) * 0.25f;
        int i = (y * qw + x) * 4;
        Dst[i] = s.X; Dst[i + 1] = s.Y; Dst[i + 2] = s.Z; Dst[i + 3] = 1.0f;
    }
}

/// <summary>Horizontal 13-tap gaussian over the quarter-resolution buffer.</summary>
public class BloomBlurHC
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(0)] [Binding(1)]
    public float[] Src;

    [StorageBuffer] [DescriptorSet(0)] [Binding(2)]
    public float[] Dst;

    [DescriptorSet(0)] [Binding(3)]
    public sampler2D Scene;

    [ShaderStage(Stage.Compute)]
    [numthreads(8, 8, 1)]
    public void Main([BuiltIn_GlobalInvocationId] uvec3 gid)
    {
        int qw = (int)G.Post.Z;
        int qh = (int)G.Post.W;
        int x = (int)gid.X;
        int y = (int)gid.Y;
        if (x >= qw || y >= qh) { return; }
        float r = 0.0f; float g = 0.0f; float b = 0.0f;
        for (int k = -6; k <= 6; k++)
        {
            int xx = SClamp(x + k, 0, qw - 1);
            float fk = (float)k;
            float w = Exp(-fk * fk * 0.0625f);
            int i = (y * qw + xx) * 4;
            r += Src[i] * w; g += Src[i + 1] * w; b += Src[i + 2] * w;
        }
        float inv = 0.1486f;
        int o = (y * qw + x) * 4;
        Dst[o] = r * inv; Dst[o + 1] = g * inv; Dst[o + 2] = b * inv; Dst[o + 3] = 1.0f;
    }
}

/// <summary>Vertical 13-tap gaussian.</summary>
public class BloomBlurVC
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(0)] [Binding(1)]
    public float[] Src;

    [StorageBuffer] [DescriptorSet(0)] [Binding(2)]
    public float[] Dst;

    [DescriptorSet(0)] [Binding(3)]
    public sampler2D Scene;

    [ShaderStage(Stage.Compute)]
    [numthreads(8, 8, 1)]
    public void Main([BuiltIn_GlobalInvocationId] uvec3 gid)
    {
        int qw = (int)G.Post.Z;
        int qh = (int)G.Post.W;
        int x = (int)gid.X;
        int y = (int)gid.Y;
        if (x >= qw || y >= qh) { return; }
        float r = 0.0f; float g = 0.0f; float b = 0.0f;
        for (int k = -6; k <= 6; k++)
        {
            int yy = SClamp(y + k, 0, qh - 1);
            float fk = (float)k;
            float w = Exp(-fk * fk * 0.0625f);
            int i = (yy * qw + x) * 4;
            r += Src[i] * w; g += Src[i + 1] * w; b += Src[i + 2] * w;
        }
        float inv = 0.1486f;
        int o = (y * qw + x) * 4;
        Dst[o] = r * inv; Dst[o + 1] = g * inv; Dst[o + 2] = b * inv; Dst[o + 3] = 1.0f;
    }
}

/// <summary>Composite for the compute bloom: scene screen-blended with a manual bilinear read of the quarter-res bloom buffer (set 1, binding 0).</summary>
public class BloomCompositeC
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(1)] [Binding(0)]
    public float[] Bloom;

    [DescriptorSet(1)] [Binding(1)]
    public sampler2D Scene;

    public vec3 Fetch(int x, int y)
    {
        int qw = (int)G.Post.Z;
        int qh = (int)G.Post.W;
        int i = (SClamp(y, 0, qh - 1) * qw + SClamp(x, 0, qw - 1)) * 4;
        return vec3(Bloom[i], Bloom[i + 1], Bloom[i + 2]);
    }

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment([BuiltIn_FragCoord] vec4 fc)
    {
        vec2 disp = vec2(G.Misc.Y, G.Misc.Z) / G.Post.Y;
        vec2 uvd = vec2(fc.X / disp.X, fc.Y / disp.Y);
        vec2 uv = uvd * G.Post.Y;
        vec4 s = OpImageSampleImplicitLod(Scene, uv);
        float gx = uvd.X * G.Post.Z - 0.5f;
        float gy = uvd.Y * G.Post.W - 0.5f;
        float fx = Floor(gx);
        float fy = Floor(gy);
        float tx = gx - fx;
        float ty = gy - fy;
        int x0 = (int)fx;
        int y0 = (int)fy;
        vec3 b = FMix(FMix(Fetch(x0, y0), Fetch(x0 + 1, y0), tx), FMix(Fetch(x0, y0 + 1), Fetch(x0 + 1, y0 + 1), tx), ty);
        vec3 sc = vec3(s.X, s.Y, s.Z);
        vec3 bl = b * 0.85f * G.Post.X;
        vec3 col = vec3(1.0f) - (vec3(1.0f) - sc) * (vec3(1.0f) - bl);
        float nx = uvd.X * 2.0f - 1.0f;
        float ny = uvd.Y * 2.0f - 1.0f;
        float vig = 1.0f - 0.18f * FClamp(nx * nx * 0.5f + ny * ny * 0.5f, 0.0f, 1.0f);
        return vec4(col * vig, 1.0f);
    }
}
