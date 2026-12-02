using YotsubaShader.Language;
using YotsubaShader.SpirvSyntax;
using YotsubaShader.SpirvSyntax.Types;
using YotsubaShader.SpirvSyntax.Resources;
using static YotsubaShader.SpirvSyntax.Methods.Math;
using static YotsubaShader.SpirvSyntax.Methods.Intrinsic;
using static YotsubaShader.SpirvSyntax.Methods.Constructors;

namespace Battleship.Shaders;

public struct ShipVsOut
{
    [BuiltIn_Position]
    public vec4 Position;
    [Location(0)] public vec3 WorldPos;
    [Location(1)] public vec3 Normal;
    [Location(2)] public vec3 Color;
}

public struct ShipFsIn
{
    [Location(0)] public vec3 WorldPos;
    [Location(1)] public vec3 Normal;
    [Location(2)] public vec3 Color;
}

/// <summary>Cel-shaded geometry. Vertices (pos, normal, color = 9 floats) are pulled from a storage buffer by vertex index.</summary>
public class ShipToon
{
    [Uniform] [DescriptorSet(0)] [Binding(0)]
    public SceneGlobals G;

    [StorageBuffer] [DescriptorSet(0)] [Binding(1)]
    public float[] Verts;

    [ShaderStage(Stage.Vertex)]
    public ShipVsOut Vertex([BuiltIn_VertexIndex] int id)
    {
        int b = id * 9;
        vec3 pos = vec3(Verts[b], Verts[b + 1], Verts[b + 2]);
        vec3 nrm = vec3(Verts[b + 3], Verts[b + 4], Verts[b + 5]);
        vec3 col = vec3(Verts[b + 6], Verts[b + 7], Verts[b + 8]);

        vec3 v = pos - vec3(G.CamPos.X, G.CamPos.Y, G.CamPos.Z);
        float x = OpDot(v, vec3(G.CamRight.X, G.CamRight.Y, G.CamRight.Z));
        float y = OpDot(v, vec3(G.CamUp.X, G.CamUp.Y, G.CamUp.Z));
        float z = OpDot(v, vec3(G.CamFwd.X, G.CamFwd.Y, G.CamFwd.Z));

        vec4 clip;
        clip.X = x / (G.Proj.X * G.Proj.Y);
        clip.Y = -y / G.Proj.X;
        clip.Z = (z * G.Proj.W - G.Proj.Z * G.Proj.W) / (G.Proj.W - G.Proj.Z);
        clip.W = z;

        ShipVsOut o;
        o.Position = clip;
        o.WorldPos = pos;
        o.Normal = nrm;
        o.Color = col;
        return o;
    }

    [ShaderStage(Stage.Fragment)]
    public vec4 Fragment(ShipFsIn i)
    {
        vec3 n = Normalize(i.Normal);
        vec3 sunDir = Normalize(vec3(-0.45f, 0.75f, -0.5f));
        float d = FClamp(OpDot(n, sunDir), 0.0f, 1.0f);
        float band = Floor(d * 3.0f + 0.5f) / 3.0f;
        vec3 view = Normalize(vec3(G.CamPos.X, G.CamPos.Y, G.CamPos.Z) - i.WorldPos);
        float rim = 1.0f - FClamp(OpDot(n, view), 0.0f, 1.0f);
        rim = SmoothStep(0.55f, 0.8f, rim);
        vec3 shade = FMix(vec3(0.35f, 0.42f, 0.62f), vec3(1.0f, 0.97f, 0.9f), band);
        vec3 col = i.Color * shade + vec3(0.5f, 0.75f, 1.0f) * rim * 0.35f;
        return vec4(col, 1.0f);
    }
}
