using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using YotsubaShader.SpirvSyntax.Resources.Types;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;

namespace Battleship.Shaders.Sprites;

// Particle layout (12 floats): pos xyz, size | colour rgba | rotation, tile(0..15), age01, aux
// The atlas is a 4x4 grid of Kenney "Particle Pack" masks (black background versions, luminance = coverage).
// Every fragment shader returns PREMULTIPLIED colour: a = 0 gives additive light, a > 0 blends over the scene.

public struct SpriteVsOut
{
    [BuiltIn_Position] public vec4 Position;
    [Location(0)] public vec2 Uv;
    [Location(1)] public vec4 Color;
    [Location(2)] public vec4 Params;   // rotation, tile, age01, aux
}

public struct SpriteFsIn
{
    [Location(0)] public vec2 Uv;
    [Location(1)] public vec4 Color;
    [Location(2)] public vec4 Params;
}

/// <summary>Camera-facing billboard per particle (instance), six vertices each.</summary>
public class SpriteVertex
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(0)] [Binding(4)]
    public float[] Parts;

    [ShaderStage(Stage.Vertex)]
    public SpriteVsOut Vertex([BuiltIn_VertexIndex] int id, [BuiltIn_InstanceIndex] int inst)
    {
        int c = id;
        float qx = 0.0f;
        float qy = 0.0f;
        if (c == 1 || c == 4 || c == 5) { qx = 1.0f; }
        if (c == 2 || c == 3 || c == 5) { qy = 1.0f; }
        int b = inst * 12;
        vec3 pos = vec3(Parts[b], Parts[b + 1], Parts[b + 2]);
        float size = Parts[b + 3];
        float rot = Parts[b + 8];
        float stretch = Parts[b + 11];
        float cs = Cos(rot);
        float sn = Sin(rot);
        vec3 right = vec3(G.CamRight.X, G.CamRight.Y, G.CamRight.Z);
        vec3 up = vec3(G.CamUp.X, G.CamUp.Y, G.CamUp.Z);
        vec3 ax = right * cs + up * sn;
        vec3 ay = right * (-sn) + up * cs;
        float sx = FMax(stretch, 1.0f);
        vec3 wp = pos + ax * ((qx * 2.0f - 1.0f) * size * sx) + ay * ((qy * 2.0f - 1.0f) * size);
        vec3 v = wp - vec3(G.CamPos.X, G.CamPos.Y, G.CamPos.Z);
        float x = OpDot(v, right);
        float y = OpDot(v, up);
        float z = OpDot(v, vec3(G.CamFwd.X, G.CamFwd.Y, G.CamFwd.Z));
        vec4 clip;
        clip.X = x / (G.Proj.X * G.Proj.Y);
        clip.Y = -y / G.Proj.X;
        clip.Z = (z * G.Proj.W - G.Proj.Z * G.Proj.W) / (G.Proj.W - G.Proj.Z);
        clip.W = z;
        SpriteVsOut o;
        o.Position = clip;
        o.Uv = vec2(qx, qy);
        o.Color = vec4(Parts[b + 4], Parts[b + 5], Parts[b + 6], Parts[b + 7]);
        o.Params = vec4(rot, Parts[b + 9], Parts[b + 10], stretch);
        return o;
    }
}

public class SpriteBase
{
    public float Hash(vec2 q) { return Fract((Fract(q.X * 0.1031f) + Fract(q.Y * 0.1030f) + 0.5f) * (Fract(q.X * 0.0973f + q.Y * 0.1099f) + 33.33f) * 7.31f + q.X * q.Y * 0.0173f); }

    public float Noise(vec2 q)
    {
        vec2 i = vec2(Floor(q.X), Floor(q.Y));
        vec2 f = q - i;
        f = f * f * (vec2(3.0f) - f * 2.0f);
        return FMix(FMix(Hash(i), Hash(i + vec2(1.0f, 0.0f)), f.X), FMix(Hash(i + vec2(0.0f, 1.0f)), Hash(i + vec2(1.0f, 1.0f)), f.X), f.Y);
    }

    public float Fbm(vec2 p)
    {
        float v = Noise(p) * 0.5f;
        p = p * 2.03f + vec2(17.1f, 3.7f);
        v += Noise(p) * 0.25f;
        p = p * 2.03f + vec2(17.1f, 3.7f);
        v += Noise(p) * 0.125f;
        return v;
    }

    /// <summary>Quad uv (0..1) to atlas uv for a tile index in the 4x4 grid (slightly inset to dodge bleeding).</summary>
    public vec2 AtlasUv(vec2 uv, float tile)
    {
        float row = Floor(tile / 4.0f);
        float col = tile - row * 4.0f;
        return (vec2(col, row) + uv * 0.96f + vec2(0.02f, 0.02f)) * 0.25f;
    }

    public vec3 FireRamp(float h)
    {
        vec3 c = FMix(vec3(0.15f, 0.01f, 0.0f), vec3(1.0f, 0.28f, 0.03f), SmoothStep(0.05f, 0.35f, h));
        c = FMix(c, vec3(1.0f, 0.72f, 0.2f), SmoothStep(0.3f, 0.65f, h));
        return FMix(c, vec3(1.0f, 0.97f, 0.85f), SmoothStep(0.65f, 1.0f, h));
    }
}

/// <summary>1/10 Fireball: gradient-mapped Kenney fire mask, cooling from white-hot to deep red.</summary>
public class SpriteFireball : SpriteBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)] public SceneGlobals G;
    [DescriptorSet(1)] [Binding(1)] public sampler2D Atlas;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(SpriteFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Atlas, AtlasUv(i.Uv, i.Params.Y));
        float age = i.Params.Z;
        float n = Fbm(i.Uv * 5.0f + vec2(i.Params.W * 3.0f, G.Misc.X * 1.5f));
        float heat = FClamp(tex.X * (1.15f - age) * (0.8f + n * 0.7f), 0.0f, 1.0f);
        vec3 col = FireRamp(heat) * (1.0f + (1.0f - age) * 1.2f);
        float k = tex.X * (1.0f - age) * i.Color.W;
        return vec4(col * k * i.Color.X * 1.6f, 0.0f);
    }
}

/// <summary>2/10 Smoke: alpha-blended, fake-lit from the gradient of the mask, underlit by the fireball early on.</summary>
public class SpriteSmoke : SpriteBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)] public SceneGlobals G;
    [DescriptorSet(1)] [Binding(1)] public sampler2D Atlas;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(SpriteFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Atlas, AtlasUv(i.Uv, i.Params.Y));
        float age = i.Params.Z;
        float m = tex.X;
        float gx = OpDPdx(m);
        float gy = OpDPdy(m);
        float lit = FClamp(0.55f - (gx * 0.8f + gy * 0.6f) * 90.0f, 0.15f, 1.0f);
        vec3 tint = vec3(i.Color.X, i.Color.Y, i.Color.Z);
        vec3 col = FMix(vec3(0.05f, 0.05f, 0.055f), vec3(0.55f, 0.53f, 0.5f), age) * tint * lit;
        col += vec3(1.0f, 0.4f, 0.08f) * m * Pow(1.0f - age, 4.0f) * 0.9f;
        float a = m * Pow(1.0f - age, 0.9f) * i.Color.W * 0.85f;
        return vec4(col * a, a);
    }
}

/// <summary>3/10 Spark: stretched additive streak, white to orange.</summary>
public class SpriteSpark : SpriteBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)] public SceneGlobals G;
    [DescriptorSet(1)] [Binding(1)] public sampler2D Atlas;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(SpriteFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Atlas, AtlasUv(i.Uv, i.Params.Y));
        float age = i.Params.Z;
        vec3 col = FMix(vec3(1.0f, 0.95f, 0.8f), vec3(1.0f, 0.4f, 0.08f), age);
        float k = tex.X * (1.0f - age) * i.Color.W;
        return vec4(col * k * 3.0f, 0.0f);
    }
}

/// <summary>4/10 Flash: hard white lens flash with a chromatic star halo.</summary>
public class SpriteFlash : SpriteBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)] public SceneGlobals G;
    [DescriptorSet(1)] [Binding(1)] public sampler2D Atlas;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(SpriteFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Atlas, AtlasUv(i.Uv, i.Params.Y));
        vec4 texB = OpImageSampleImplicitLod(Atlas, AtlasUv((i.Uv - vec2(0.5f, 0.5f)) * 0.93f + vec2(0.5f, 0.5f), i.Params.Y));
        float age = i.Params.Z;
        float fade = Pow(1.0f - age, 2.0f) * i.Color.W;
        vec3 col = vec3(tex.X * 1.0f, texB.X * 0.85f, texB.X * 1.0f) * vec3(i.Color.X, i.Color.Y, i.Color.Z);
        col += vec3(1.0f, 0.95f, 0.85f) * Pow(tex.X, 3.0f) * 2.0f;
        return vec4(col * fade * 1.4f, 0.0f);
    }
}

/// <summary>5/10 Shock ring: procedural expanding ring modulated by a Kenney circle mask.</summary>
public class SpriteShockRing : SpriteBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)] public SceneGlobals G;
    [DescriptorSet(1)] [Binding(1)] public sampler2D Atlas;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(SpriteFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Atlas, AtlasUv(i.Uv, i.Params.Y));
        float age = i.Params.Z;
        float d = Length(i.Uv - vec2(0.5f, 0.5f)) * 2.0f;
        float r = 0.2f + 0.8f * (1.0f - Pow(1.0f - age, 3.0f));
        float w = 0.16f * (1.0f - age) + 0.02f;
        float ring = SmoothStep(w, 0.0f, FAbs(d - r));
        float n = 0.65f + 0.7f * Noise(vec2(Atan2(i.Uv.Y - 0.5f, i.Uv.X - 0.5f) * 3.0f, G.Misc.X * 2.0f));
        float k = ring * (1.0f - age) * n * (0.4f + tex.X * 0.8f) * i.Color.W;
        vec3 col = FMix(vec3(i.Color.X, i.Color.Y, i.Color.Z), vec3(1.0f, 1.0f, 1.0f), ring * 0.5f);
        return vec4(col * k * 1.1f, 0.0f);
    }
}

/// <summary>6/10 Ember: flickering glowing speck drawn from a star mask.</summary>
public class SpriteEmber : SpriteBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)] public SceneGlobals G;
    [DescriptorSet(1)] [Binding(1)] public sampler2D Atlas;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(SpriteFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Atlas, AtlasUv(i.Uv, i.Params.Y));
        float age = i.Params.Z;
        float flick = 0.55f + 0.45f * Sin(G.Misc.X * 38.0f + i.Params.W * 91.0f);
        float k = tex.X * flick * (1.0f - age * age) * i.Color.W;
        vec3 col = FMix(vec3(i.Color.X, i.Color.Y, i.Color.Z), vec3(1.0f, 0.9f, 0.6f), tex.X * tex.X);
        return vec4(col * k * 2.4f, 0.0f);
    }
}

/// <summary>7/10 Heat haze: rippling warm shimmer bands over a soft disc.</summary>
public class SpriteHeatHaze : SpriteBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)] public SceneGlobals G;
    [DescriptorSet(1)] [Binding(1)] public sampler2D Atlas;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(SpriteFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Atlas, AtlasUv(i.Uv, i.Params.Y));
        float age = i.Params.Z;
        float t = G.Misc.X;
        float warp = Fbm(i.Uv * 6.0f + vec2(0.0f, -t * 2.0f));
        float band = Sin(i.Uv.Y * 38.0f + warp * 9.0f - t * 14.0f);
        float k = SmoothStep(0.55f, 1.0f, band) * tex.X * (1.0f - age) * i.Color.W;
        return vec4(vec3(1.0f, 0.78f, 0.5f) * k * 0.9f, 0.0f);
    }
}

/// <summary>8/10 Splash foam: alpha-blended white-teal foam clouds for water impacts.</summary>
public class SpriteSplashFoam : SpriteBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)] public SceneGlobals G;
    [DescriptorSet(1)] [Binding(1)] public sampler2D Atlas;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(SpriteFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Atlas, AtlasUv(i.Uv, i.Params.Y));
        float age = i.Params.Z;
        float m = tex.X;
        float lit = FClamp(0.8f - (OpDPdx(m) * 0.7f + OpDPdy(m) * 0.9f) * 80.0f, 0.5f, 1.15f);
        vec3 col = FMix(vec3(0.95f, 0.99f, 1.0f), vec3(0.55f, 0.82f, 0.9f), age) * vec3(i.Color.X, i.Color.Y, i.Color.Z) * lit;
        float a = m * Pow(1.0f - age, 0.8f) * i.Color.W * 0.8f;
        return vec4(col * a, a);
    }
}

/// <summary>9/10 Water column: vertical streaked spray, bright core to translucent blue.</summary>
public class SpriteWaterColumn : SpriteBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)] public SceneGlobals G;
    [DescriptorSet(1)] [Binding(1)] public sampler2D Atlas;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(SpriteFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Atlas, AtlasUv(i.Uv, i.Params.Y));
        float age = i.Params.Z;
        float streak = Noise(vec2(i.Uv.X * 16.0f, i.Uv.Y * 3.0f - age * 7.0f + i.Params.W * 13.0f));
        float m = tex.X * (0.45f + streak * 0.9f);
        vec3 col = FMix(vec3(0.9f, 0.98f, 1.0f), vec3(0.35f, 0.7f, 0.95f), age + (1.0f - i.Uv.Y) * 0.3f);
        float a = FClamp(m * (1.0f - age) * i.Color.W, 0.0f, 0.9f);
        return vec4(col * a * 1.1f, a * 0.55f);
    }
}

/// <summary>10/10 Scorch: dark char mark with a faint glowing rim, lingering after the blast.</summary>
public class SpriteScorch : SpriteBase
{
    [Uniform] [DescriptorSet(0)] [Binding(0)] public SceneGlobals G;
    [DescriptorSet(1)] [Binding(1)] public sampler2D Atlas;

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(SpriteFsIn i)
    {
        vec4 tex = OpImageSampleImplicitLod(Atlas, AtlasUv(i.Uv, i.Params.Y));
        float age = i.Params.Z;
        float m = tex.X;
        float n = Fbm(i.Uv * 7.0f);
        float cover = SmoothStep(0.05f, 0.5f, m) * (0.6f + n * 0.5f);
        float glow = Pow(m, 3.0f) * Pow(1.0f - age, 5.0f);
        float a = cover * (1.0f - age * age) * 0.75f * i.Color.W;
        vec3 col = vec3(0.01f, 0.012f, 0.014f) + vec3(1.0f, 0.3f, 0.05f) * glow * 0.6f;
        return vec4(col * a, a);
    }
}
