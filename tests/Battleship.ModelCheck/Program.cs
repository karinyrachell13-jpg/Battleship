// Prints a top-down ASCII silhouette (+Z up = bow) of GLBs as the game loads them, to sanity-check scale/orientation headlessly.
using Battleship.Render;
var tag = args.Length > 0 ? args[0] : "high";
foreach (var name in args.Skip(1))
{
    var kind = name.StartsWith("torpedo") ? 0 : name.StartsWith("missile") ? 1 : 2;
    var o = kind == 0 ? new ModelLoadOptions { TargetLength = 5.5f, NarrowEndForward = false, DraftFraction = 0.5f } : kind == 1 ? new ModelLoadOptions { TargetLength = 4.2f, NarrowEndForward = true, DraftFraction = 0.5f } : new ModelLoadOptions { TargetLength = 9f, NarrowEndForward = true, DraftFraction = 0.5f };
    var m = GlbLoader.Load(Path.Combine("assets/models", tag, name + ".glb"), o);
    Console.WriteLine($"== {name}: size {m.Size.X:F2} x {m.Size.Y:F2} x {m.Size.Z:F2}  tris {m.Indices.Length / 3}");
    int W = 61, H = 25; var g = new char[H, W]; for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) g[y, x] = ' ';
    float ext = Math.Max(m.Size.X, m.Size.Z) * 0.55f;
    for (int i = 0; i < m.VertexCount; i += 3)
    {
        float x = m.Vertices[i * ModelAsset.Stride], z = m.Vertices[i * ModelAsset.Stride + 2];
        int cx = (int)((x / ext * 0.5f + 0.5f) * (W - 1)), cy = (int)((0.5f - z / ext * 0.5f) * (H - 1));
        if (cx >= 0 && cx < W && cy >= 0 && cy < H) g[cy, cx] = '#';
    }
    for (int y = 0; y < H; y++) { var s = new char[W]; for (int x = 0; x < W; x++) s[x] = g[y, x]; Console.WriteLine(new string(s).TrimEnd()); }
}
