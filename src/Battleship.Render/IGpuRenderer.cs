using System.Runtime.CompilerServices;
[assembly: InternalsVisibleTo("Battleship.Web")]

namespace Battleship.Render;

/// <summary>What the game loop needs from a graphics backend: Vulkan (<see cref="Renderer"/>) on desktop and mobile, WebGPU in the browser.
/// Shaders come in as SPIR-V (the Vulkan form); the web backend maps each module to its WGSL twin.</summary>
public interface IGpuRenderer : IDisposable
{
    float RenderScale { get; set; }
    System.Numerics.Vector4[] Shadows { get; }
    int ActiveUltimate { get; set; }
    int ActiveBackdrop { get; set; }
    ulong LayerMask { get; set; }
    string? SnapshotPath { get; set; }
    bool IconMode { get; set; }
    bool BloomEnabled { get; set; }
    bool BakedSea { get; set; }
    bool ComputeBloom { get; set; }
    bool ComputeOcean { get; set; }
    bool ComputeBackdrop { get; set; }
    int MaxTextureSize { get; set; }

    int AddUltimate(byte[] vertexSpirv, IReadOnlyList<byte[]> layers);
    int UltimateLayerCount(int id);
    GpuModel UploadModel(ModelAsset a);
    void InitBloom(byte[] vertex, byte[] bright, byte[] blurV, byte[] composite);
    void InitBloomCompute(byte[] down, byte[] blurH, byte[] blurV, byte[] composite);
    void InitOceanCompute(byte[] oceanC, byte[] blitModuleSpirv);
    void InitBackdropCompute(byte[] backdropC, byte[] blit);
    void InitBakedSea(SeaBake b, byte[] oceanBakedSpirv);
    void InitParticles(byte[] vertexSpirv, IReadOnlyList<byte[]> fragments, CpuImage atlas);
    void InitUiAtlas(CpuImage atlas);
    void SetParticles(ReadOnlySpan<float> data, ReadOnlySpan<int> counts);
    void Draw(in SceneGlobals g, ReadOnlySpan<float> verts, ReadOnlySpan<float> ui, ReadOnlySpan<ModelBatch> batches, ReadOnlySpan<float> instances);
}
