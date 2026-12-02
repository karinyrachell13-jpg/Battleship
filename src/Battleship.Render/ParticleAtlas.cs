using StbImageSharp;

namespace Battleship.Render;

/// <summary>Packs Kenney sprite masks (black background, luminance = coverage) into a 4x4 RGBA atlas.</summary>
public static class ParticleAtlas
{
    public static CpuImage Build(string dir, IReadOnlyList<string> names, int tile = 256)
    {
        int size = tile * 4;
        var atlas = new byte[size * size * 4];
        for (int n = 0; n < Math.Min(16, names.Count); n++)
        {
            var path = Path.Combine(dir, names[n] + ".png");
            if (!File.Exists(path)) continue;
            using var fs = File.OpenRead(path);
            var img = ImageResult.FromStream(fs, ColorComponents.RedGreenBlueAlpha);
            int ox = (n % 4) * tile, oy = (n / 4) * tile;
            for (int y = 0; y < tile; y++)
                for (int x = 0; x < tile; x++)
                {
                    // box filter from source resolution
                    int sx0 = x * img.Width / tile, sx1 = Math.Max(sx0 + 1, (x + 1) * img.Width / tile);
                    int sy0 = y * img.Height / tile, sy1 = Math.Max(sy0 + 1, (y + 1) * img.Height / tile);
                    int sum = 0, cnt = 0;
                    for (int yy = sy0; yy < sy1; yy++) for (int xx = sx0; xx < sx1; xx++) { int p = (yy * img.Width + xx) * 4; sum += img.Data[p] * img.Data[p + 3] / 255; cnt++; }
                    byte v = (byte)(sum / Math.Max(cnt, 1));
                    int o = ((oy + y) * size + ox + x) * 4;
                    atlas[o] = v; atlas[o + 1] = v; atlas[o + 2] = v; atlas[o + 3] = 255;
                }
        }
        return new CpuImage(size, size, atlas);
    }

    /// <summary>Packs premultiplied RGBA icon PNGs (square, any size) into a 2x2 atlas of 512 px tiles.</summary>
    public static CpuImage BuildIcons(IReadOnlyList<string?> paths, int tile = 512)
    {
        int size = tile * 2; var atlas = new byte[size * size * 4];
        for (int n = 0; n < Math.Min(4, paths.Count); n++)
        {
            if (paths[n] is not { } path || !File.Exists(path)) continue;
            using var fs = File.OpenRead(path);
            var img = ImageResult.FromStream(fs, ColorComponents.RedGreenBlueAlpha);
            int ox = (n % 2) * tile, oy = (n / 2) * tile;
            for (int y = 0; y < tile; y++)
                for (int x = 0; x < tile; x++)
                {
                    int sx = Math.Min(img.Width - 1, x * img.Width / tile), sy = Math.Min(img.Height - 1, y * img.Height / tile);
                    int sp = (sy * img.Width + sx) * 4, dp = ((oy + y) * size + ox + x) * 4;
                    atlas[dp] = img.Data[sp]; atlas[dp + 1] = img.Data[sp + 1]; atlas[dp + 2] = img.Data[sp + 2]; atlas[dp + 3] = img.Data[sp + 3];
                }
        }
        return new CpuImage(size, size, atlas);
    }
}
