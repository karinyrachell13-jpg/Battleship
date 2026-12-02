using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using YotsubaShader.SpirvSyntax.Resources.Types;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;

namespace Battleship.Shaders;

public struct UiVsOut
{
    [BuiltIn_Position]
    public vec4 Position;
    [Location(0)] public vec2 Local;
    [Location(1)] public vec4 Color;
    [Location(2)] public vec4 Params;   // halfW, halfH, type, fill
    [Location(3)] public float Extra;
}

public struct UiFsIn
{
    [Location(0)] public vec2 Local;
    [Location(1)] public vec4 Color;
    [Location(2)] public vec4 Params;
    [Location(3)] public float Extra;
}

/// <summary>Screen-space HUD: each element is a quad (12 floats in a storage buffer) shaded as an SDF.
/// Types: 0 disc, 1 ring, 2 rounded rect, 3 radial cooldown sweep, 4 bar (fill = fraction).</summary>
public class UiSdf
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(0)] [Binding(2)]
    public float[] Items;

    /// <summary>2x2 atlas of ability icons (cannon, torpedo, missile, aircraft).</summary>
    [DescriptorSet(1)] [Binding(1)]
    public sampler2D Icons;

    [ShaderStage(Stage.Vertex)]
    public UiVsOut Vertex([BuiltIn_VertexIndex] int id)
    {
        int item = id / 6;
        int c = id - item * 6;
        float qx = 0.0f;
        float qy = 0.0f;
        if (c == 1 || c == 4 || c == 5) { qx = 1.0f; }
        if (c == 2 || c == 3 || c == 5) { qy = 1.0f; }
        int b = item * 12;
        float hw = Items[b + 2] + 2.0f;
        float hh = Items[b + 3] + 2.0f;
        float lx = (qx * 2.0f - 1.0f) * hw;
        float ly = (qy * 2.0f - 1.0f) * hh;
        float px = Items[b] + lx;
        float py = Items[b + 1] + ly;

        UiVsOut o;
        o.Position = vec4(px * G.Post.Y / G.Misc.Y * 2.0f - 1.0f, py * G.Post.Y / G.Misc.Z * 2.0f - 1.0f, 0.0f, 1.0f);
        o.Local = vec2(lx, ly);
        o.Color = vec4(Items[b + 6], Items[b + 7], Items[b + 8], Items[b + 9]);
        o.Params = vec4(Items[b + 2], Items[b + 3], Items[b + 4], Items[b + 5]);
        o.Extra = Items[b + 10];
        return o;
    }

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(UiFsIn i)
    {
        float hw = i.Params.X;
        float hh = i.Params.Y;
        float type = i.Params.Z;
        float fill = i.Params.W;
        float d = 0.0f;
        float a = 0.0f;
        vec3 col = vec3(i.Color.X, i.Color.Y, i.Color.Z);
        float tile = FMax(fill, 0.0f);
        float trow = Floor(tile / 2.0f);
        float tcol = tile - trow * 2.0f;
        vec2 iuv = vec2(FClamp(i.Local.X / hw * 0.5f + 0.5f, 0.0f, 1.0f), FClamp(i.Local.Y / hh * 0.5f + 0.5f, 0.0f, 1.0f));
        vec4 tex = OpImageSampleImplicitLod(Icons, (vec2(tcol, trow) + iuv * 0.96f + vec2(0.02f, 0.02f)) * 0.5f);

        if (type < 0.5f)
        {
            d = Length(i.Local) - hw;
            a = 1.0f - SmoothStep(-1.0f, 1.0f, d);
            // soft inner highlight for a glassy button feel
            float g = FClamp(1.0f - Length(i.Local - vec2(0.0f, -hw * 0.35f)) / hw, 0.0f, 1.0f);
            col = col + vec3(0.18f, 0.18f, 0.18f) * g;
        }
        else if (type < 1.5f)
        {
            d = FAbs(Length(i.Local) - hw + i.Extra * 0.5f) - i.Extra * 0.5f;
            a = 1.0f - SmoothStep(-1.0f, 1.0f, d);
        }
        else if (type < 2.5f)
        {
            vec2 q = vec2(FAbs(i.Local.X) - hw + i.Extra, FAbs(i.Local.Y) - hh + i.Extra);
            d = Length(vec2(FMax(q.X, 0.0f), FMax(q.Y, 0.0f))) + FMin(FMax(q.X, q.Y), 0.0f) - i.Extra;
            a = 1.0f - SmoothStep(-1.0f, 1.0f, d);
        }
        else if (type < 3.5f)
        {
            d = Length(i.Local) - hw;
            a = 1.0f - SmoothStep(-1.0f, 1.0f, d);
            float ang = Atan2(i.Local.X, -i.Local.Y);          // 0 at top, clockwise positive
            float frac = ang / 6.2831853f;
            if (frac < 0.0f) { frac = frac + 1.0f; }
            a = a * (1.0f - SmoothStep(fill - 0.004f, fill + 0.004f, frac));
        }
        else if (type > 4.5f)
        {
            // textured icon: the render is premultiplied, so undo that, then tint a little towards the ability colour
            vec3 ic = vec3(tex.X, tex.Y, tex.Z) / FMax(tex.W, 0.001f);
            col = FMix(ic, ic * col * 1.6f, 0.45f);
            a = tex.W;
        }
        else
        {
            vec2 q = vec2(FAbs(i.Local.X) - hw + i.Extra, FAbs(i.Local.Y) - hh + i.Extra);
            d = Length(vec2(FMax(q.X, 0.0f), FMax(q.Y, 0.0f))) + FMin(FMax(q.X, q.Y), 0.0f) - i.Extra;
            a = 1.0f - SmoothStep(-1.0f, 1.0f, d);
            float u = (i.Local.X + hw) / (hw * 2.0f);
            a = a * (1.0f - SmoothStep(fill - 0.003f, fill + 0.003f, u));
        }
        return vec4(col, a * i.Color.W);
    }
}
