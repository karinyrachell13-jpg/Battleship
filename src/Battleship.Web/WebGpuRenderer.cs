using System.Numerics;
using System.Runtime.InteropServices;
using Battleship.Render;
using Battleship.Shaders;
using YotsubaShader;

namespace Battleship.Web;

/// <summary>WebGPU backend: the same data the Vulkan renderer receives, forwarded to gpu.js.</summary>
public sealed unsafe class WebGpuRenderer : IGpuRenderer
{
    const int MaxVerts = 120000, MaxUi = 16384, MaxInst = 512, MaxParts = 6000;
    public float RenderScale { get; set; } = 1f;
    public Vector4[] Shadows { get; } = new Vector4[16];
    public int ActiveUltimate { get; set; } = -1;
    public int ActiveBackdrop { get; set; } = -1;
    public ulong LayerMask { get; set; } = ulong.MaxValue;
    public string? SnapshotPath { get; set; }
    public bool IconMode { get; set; }
    public bool BloomEnabled { get; set; } = true;
    public bool BakedSea { get; set; } = true;
    public bool ComputeBloom { get; set; }
    public bool ComputeOcean { get; set; }
    public bool ComputeBackdrop { get; set; }
    public int MaxTextureSize { get; set; } = 2048;

    readonly List<int> ultLayers = new(); bool haveBloom;
    readonly int[] counts = new int[10];

    public WebGpuRenderer()
    {
        Gpu.Configure(Marshal.SizeOf<Render.SceneGlobals>(), MaxVerts, MaxUi, MaxInst, Render.Renderer.InstanceFloats, MaxParts, Render.Renderer.ParticleFloats,
            ShaderTable.NameOf(new Ocean().ToSpirV()), ShaderTable.NameOf(new ShipToon().ToSpirV()), ShaderTable.NameOf(new UiSdf().ToSpirV()), ShaderTable.NameOf(new ShipPbr().ToSpirV()));
    }

    public int AddUltimate(byte[] vertexSpirv, IReadOnlyList<byte[]> layers)
    {
        int id = Gpu.AddUltimate(ShaderTable.NameOf(vertexSpirv), layers.Select(ShaderTable.NameOf).ToArray());
        while (ultLayers.Count <= id) ultLayers.Add(0); ultLayers[id] = layers.Count; return id;
    }
    public int UltimateLayerCount(int id) => id >= 0 && id < ultLayers.Count ? ultLayers[id] : 0;

    public GpuModel UploadModel(ModelAsset a)
    {
        var albedo = GlbLoader.Downscale(a.Albedo, MaxTextureSize); var normal = GlbLoader.Downscale(a.Normal, MaxTextureSize); var mr = GlbLoader.Downscale(a.MetalRough, MaxTextureSize);
        int id = Gpu.UploadModel(MemoryMarshal.AsBytes(a.Vertices.AsSpan()), MemoryMarshal.AsBytes(a.Indices.AsSpan()),
            albedo.Width, albedo.Height, albedo.Rgba, normal.Width, normal.Height, normal.Rgba, mr.Width, mr.Height, mr.Rgba);
        return new GpuModel { Id = id, Source = a };
    }

    public void InitBloom(byte[] vertex, byte[] bright, byte[] blurV, byte[] composite)
    { Gpu.InitBloom(ShaderTable.NameOf(vertex), ShaderTable.NameOf(bright), ShaderTable.NameOf(blurV), ShaderTable.NameOf(composite)); haveBloom = true; }
    // The compute variants exist for phones; in the browser the graphics path is used.
    public void InitBloomCompute(byte[] down, byte[] blurH, byte[] blurV, byte[] composite) { }
    public void InitOceanCompute(byte[] oceanC, byte[] blitModuleSpirv) { }
    public void InitBackdropCompute(byte[] backdropC, byte[] blit) { }
    public void InitBakedSea(SeaBake b, byte[] oceanBakedSpirv) { }

    public void InitParticles(byte[] vertexSpirv, IReadOnlyList<byte[]> fragments, CpuImage atlas)
        => Gpu.InitParticles(ShaderTable.NameOf(vertexSpirv), fragments.Select(ShaderTable.NameOf).ToArray(), atlas.Width, atlas.Height, atlas.Rgba);
    public void InitUiAtlas(CpuImage atlas) => Gpu.InitUiAtlas(atlas.Width, atlas.Height, atlas.Rgba);

    public void SetParticles(ReadOnlySpan<float> data, ReadOnlySpan<int> c)
    {
        int n = Math.Min(data.Length / Render.Renderer.ParticleFloats, MaxParts), left = n;
        for (int k = 0; k < 10; k++) { counts[k] = k < c.Length ? Math.Min(c[k], left) : 0; left -= counts[k]; }
        Gpu.SetParticles(MemoryMarshal.AsBytes(data.Slice(0, n * Render.Renderer.ParticleFloats)).ToArray(), counts);
    }

    static void SetOceanConstants(ref Render.SceneGlobals g, float t)
    {
        static Vector4 Oct(float ang, float freq, float speed, float t) => new(MathF.Cos(ang) * freq, MathF.Sin(ang) * freq, t * speed, t * speed * 0.6f);
        g.Oc0 = Oct(0.3f, 0.16f, 0.35f, t); g.Oc1 = Oct(1.1f, 0.34f, 0.55f, t); g.Oc2 = Oct(2.0f, 0.71f, 0.8f, t); g.Oc3 = Oct(2.9f, 1.45f, 1.2f, t); g.Oc4 = Oct(0.7f, 2.9f, 1.7f, t);
        var sun = Vector3.Normalize(new(-0.45f, 0.75f, -0.5f));
        g.Oc5 = new(sun.X, sun.Y, sun.Z, t * 0.7f);
    }

    public void Draw(in Render.SceneGlobals g, ReadOnlySpan<float> verts, ReadOnlySpan<float> ui, ReadOnlySpan<ModelBatch> batches, ReadOnlySpan<float> instances)
    {
        int packed = Gpu.FitCanvas(); int w = packed >> 16, h = packed & 0xFFFF;
        if (w == 0 || h == 0) return;
        float scale = Math.Clamp(RenderScale, 0.4f, 1f);
        bool bloom = haveBloom && !IconMode && (BloomEnabled || scale < 0.999f);
        if (!bloom) scale = 1f;
        uint sw = Math.Max(1u, (uint)(w * scale)), sh = Math.Max(1u, (uint)(h * scale));
        var gg = g; gg.Misc = new Vector4(g.Misc.X, sw, sh, 0);
        gg.Post = new Vector4(BloomEnabled ? 1f : 0f, scale, MathF.Max(1f, MathF.Floor(sw / 4f)), MathF.Max(1f, MathF.Floor(sh / 4f)));
        SetOceanConstants(ref gg, g.Misc.X);
        var shp = (Vector4*)((byte*)&gg + 9 * 16); for (int i = 0; i < 16; i++) shp[i] = Shadows[i];
        var gb = new Span<byte>(&gg, sizeof(Render.SceneGlobals));
        var bt = new int[batches.Length * 3]; for (int i = 0; i < batches.Length; i++) { bt[i * 3] = batches[i].Model.Id; bt[i * 3 + 1] = batches[i].FirstInstance; bt[i * 3 + 2] = batches[i].InstanceCount; }
        Gpu.Draw(gb.ToArray(), MemoryMarshal.AsBytes(verts).ToArray(), MemoryMarshal.AsBytes(ui).ToArray(), bt, MemoryMarshal.AsBytes(instances).ToArray(),
            ActiveUltimate, ActiveBackdrop, (int)(uint)LayerMask, (int)(uint)(LayerMask >> 32), bloom, scale, IconMode);
    }

    public void Dispose() { }
}
