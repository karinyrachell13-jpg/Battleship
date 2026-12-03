using System.Runtime.InteropServices.JavaScript;

namespace Battleship.Web;

/// <summary>JavaScript side of the renderer (wwwroot/gpu.js): every WebGPU object lives there, C# only sends data.</summary>
static partial class Gpu
{
    [JSImport("init", "gpu")] public static partial Task<bool> Init(string canvasId);
    [JSImport("registerShaders", "gpu")] public static partial void RegisterShaders(string[] names, string[] texts);
    [JSImport("configure", "gpu")] public static partial void Configure(int uboSize, int maxVerts, int maxUi, int maxInst, int instFloats, int maxParts, int partFloats, string ocean, string ship, string ui, string pbr);
    [JSImport("fitCanvas", "gpu")] public static partial int FitCanvas();
    [JSImport("addUltimate", "gpu")] public static partial int AddUltimate(string vertex, string[] layers);
    [JSImport("uploadModel", "gpu")] public static partial int UploadModel([JSMarshalAs<JSType.MemoryView>] Span<byte> verts, [JSMarshalAs<JSType.MemoryView>] Span<byte> indices, int aw, int ah, [JSMarshalAs<JSType.MemoryView>] Span<byte> albedo, int nw, int nh, [JSMarshalAs<JSType.MemoryView>] Span<byte> normal, int mw, int mh, [JSMarshalAs<JSType.MemoryView>] Span<byte> mr);
    [JSImport("initBloom", "gpu")] public static partial void InitBloom(string vertex, string bright, string blur, string comp);
    [JSImport("initParticles", "gpu")] public static partial void InitParticles(string vertex, string[] frags, int w, int h, [JSMarshalAs<JSType.MemoryView>] Span<byte> rgba);
    [JSImport("initUiAtlas", "gpu")] public static partial void InitUiAtlas(int w, int h, [JSMarshalAs<JSType.MemoryView>] Span<byte> rgba);
    [JSImport("setParticles", "gpu")] public static partial void SetParticles([JSMarshalAs<JSType.MemoryView>] Span<byte> data, [JSMarshalAs<JSType.MemoryView>] Span<int> counts);
    [JSImport("draw", "gpu")] public static partial void Draw([JSMarshalAs<JSType.MemoryView>] Span<byte> globals, [JSMarshalAs<JSType.MemoryView>] Span<byte> verts, [JSMarshalAs<JSType.MemoryView>] Span<byte> ui, [JSMarshalAs<JSType.MemoryView>] Span<int> batches, [JSMarshalAs<JSType.MemoryView>] Span<byte> instances, int activeUlt, int activeBackdrop, int maskLo, int maskHi, bool bloomOn, double scale, bool iconMode);

    [JSImport("audioOpen", "audio")] public static partial bool AudioOpen();
    [JSImport("audioPut", "audio")] public static partial void AudioPut([JSMarshalAs<JSType.MemoryView>] Span<byte> stereoF32);
    [JSImport("audioQueued", "audio")] public static partial int AudioQueued();
}
