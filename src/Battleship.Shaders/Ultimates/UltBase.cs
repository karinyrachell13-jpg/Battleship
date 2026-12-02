using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;

namespace Battleship.Shaders.Ultimates;

public struct UltVsOut
{
    [BuiltIn_Position]
    public vec4 Position;
}

/// <summary>
/// Shared plumbing for the ultimate-skill layers: a fullscreen triangle plus noise / SDF helpers.
/// Each concrete layer is its own shader module and outputs PREMULTIPLIED alpha
/// (rgb already scaled by coverage, a = how much of the scene it hides); a = 0 gives pure additive light.
/// </summary>
public class UltBase
{
    [ShaderStage(Stage.Vertex)]
    public UltVsOut Vertex([BuiltIn_VertexIndex] int id)
    {
        vec4 position;
        position.X = ((id << 1) & 2) * 2.0f - 1.0f;
        position.Y = (id & 2) * 2.0f - 1.0f;
        position.Z = 0.0f;
        position.W = 1.0f;
        UltVsOut output;
        output.Position = position;
        return output;
    }

    public float Hash(vec2 q)
    {
        return Fract((Fract(q.X * 0.1031f) + Fract(q.Y * 0.1030f) + 0.5f) * (Fract(q.X * 0.0973f + q.Y * 0.1099f) + 33.33f) * 7.31f + q.X * q.Y * 0.0173f);
    }

    public float Noise(vec2 q)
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

    public float Fbm(vec2 p)
    {
        float v = 0.0f;
        float a = 0.5f;
        v += Noise(p) * a; p = p * 2.03f + vec2(17.1f, 3.7f); a *= 0.5f;
        v += Noise(p) * a; p = p * 2.03f + vec2(17.1f, 3.7f); a *= 0.5f;
        v += Noise(p) * a; p = p * 2.03f + vec2(17.1f, 3.7f); a *= 0.5f;
        v += Noise(p) * a;
        return v;
    }

    /// <summary>Smooth 0 -> 1 -> 0 window over [t0, t1] with fade in/out fractions.</summary>
    public float Window(float t, float t0, float t1, float fin, float fout)
    {
        float a = SmoothStep(t0, t0 + fin, t);
        float b = 1.0f - SmoothStep(t1 - fout, t1, t);
        return a * b;
    }
}

/// <summary>Shared fullscreen-triangle vertex module for every ultimate layer (Yotsuba derived classes only inherit helpers, not entry points).</summary>
public class UltVertexShader
{
    [ShaderStage(Stage.Vertex)]
    public UltVsOut Vertex([BuiltIn_VertexIndex] int id)
    {
        vec4 position;
        position.X = ((id << 1) & 2) * 2.0f - 1.0f;
        position.Y = (id & 2) * 2.0f - 1.0f;
        position.Z = 0.0f;
        position.W = 1.0f;
        UltVsOut output;
        output.Position = position;
        return output;
    }
}
