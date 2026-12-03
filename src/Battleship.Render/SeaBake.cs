using System.Numerics;

namespace Battleship.Render;

/// <summary>
/// Precomputed sea lighting (no ray tracing at runtime). Two seamless wave tiles (long swell, short chop) hold, per texel, the surface slope,
/// height and a baked light term: sun visibility (self-shadowing) and cavity occlusion, found offline by marching rays over the height field.
/// A second-order spherical-harmonics light probe stores the sky's irradiance. The tiles scroll at run time to animate the water.
/// The bake runs once (BATTLESHIP_BAKE=path writes assets/fx/sea_bake.bin); the game loads the file, or bakes at start-up if it is missing.
/// </summary>
public sealed class SeaBake
{
    public const int N = 512;
    public const float PeriodLow = 64f, PeriodHigh = 16f;
    /// <summary>Decode ranges used by the shader: height = (b*2-1)*HMax, slope = (rg*2-1)*SMax.</summary>
    public const float HMaxLow = 1.25f, HMaxHigh = 0.5f, SMaxLow = 0.6f, SMaxHigh = 1.5f;
    public static readonly Vector3 SunDir = Vector3.Normalize(new(-0.45f, 0.75f, -0.5f));

    /// <summary>RGBA8, N*N: R,G = slope x,z; B = height; A = baked sun visibility * cavity.</summary>
    public byte[] Low = new byte[N * N * 4], High = new byte[N * N * 4];
    /// <summary>Irradiance probe: Evaluate with <see cref="Irradiance"/> or the shader's polynomial (basis constants already folded in).</summary>
    public Vector3[] Sh = new Vector3[9];

    // ── periodic value noise ──
    static uint Hash(int x, int z, uint seed)
    {
        uint h = (uint)x * 374761393u + (uint)z * 668265263u + seed * 2246822519u;
        h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16; return h;
    }
    static float Lat(int x, int z, int cells, uint seed) => Hash(((x % cells) + cells) % cells, ((z % cells) + cells) % cells, seed) / (float)uint.MaxValue;
    static float Noise(float u, float v, int cells, uint seed)
    {
        float x = u * cells, z = v * cells; int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z); float fx = x - ix, fz = z - iz;
        fx = fx * fx * (3 - 2 * fx); fz = fz * fz * (3 - 2 * fz);
        float a = Lat(ix, iz, cells, seed), b = Lat(ix + 1, iz, cells, seed), c = Lat(ix, iz + 1, cells, seed), d = Lat(ix + 1, iz + 1, cells, seed);
        return (a + (b - a) * fx) + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fz;
    }

    /// <summary>Height field of one tile over [0,1)^2 (u,v in tile units).</summary>
    static float Height(float u, float v, bool high)
    {
        if (!high)
            return MathF.Sin(MathF.Tau * (2f * u + 1f * v) + 0.7f) * 0.55f
                 + (Noise(u, v, 10, 11) - 0.5f) * 0.7f + (Noise(u, v, 22, 23) - 0.5f) * 0.45f;
        return (Noise(u, v, 11, 31) - 0.5f) * 0.42f + (Noise(u, v, 23, 37) - 0.5f) * 0.2f + (Noise(u, v, 46, 41) - 0.5f) * 0.09f;
    }

    static void BakeTile(byte[] rgba, bool high)
    {
        float period = high ? PeriodHigh : PeriodLow, texel = period / N, hMax = high ? HMaxHigh : HMaxLow, sMax = high ? SMaxHigh : SMaxLow;
        var h = new float[N * N];
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) h[y * N + x] = Height(x / (float)N, y / (float)N, high);
        float H(int x, int y) => h[(((y % N) + N) % N) * N + ((x % N) + N) % N];

        // sun direction on the tile plane and the tangent of its elevation (rays rise tanElev per unit travelled horizontally)
        var sun = SunDir; var hor = new Vector2(sun.X, sun.Z); float horLen = hor.Length(); hor /= horLen; float tanEl = sun.Y / horLen;
        float stepW = texel * 2f; int steps = Math.Min(96, (int)(14f / stepW) + 1); if (steps > 96) steps = 96;
        float HAt(float px, float py) // bilinear, in texel coordinates
        {
            int x0 = (int)MathF.Floor(px), y0 = (int)MathF.Floor(py); float fx = px - x0, fy = py - y0;
            return (H(x0, y0) * (1 - fx) + H(x0 + 1, y0) * fx) * (1 - fy) + (H(x0, y0 + 1) * (1 - fx) + H(x0 + 1, y0 + 1) * fx) * fy;
        }
        Parallel.For(0, N, y =>
        {
            for (int x = 0; x < N; x++)
            {
                float dx = (H(x + 1, y) - H(x - 1, y)) / (2 * texel), dz = (H(x, y + 1) - H(x, y - 1)) / (2 * texel);
                float h0 = H(x, y);
                // sun visibility: march toward the sun over the periodic height field
                float vis = 1f;
                for (int s = 1; s <= steps; s++)
                {
                    float dist = s * stepW; float ph = HAt(x + hor.X * dist / texel, y + hor.Y * dist / texel);
                    if (ph - h0 > dist * tanEl) { vis = 0.25f; break; }
                }
                // cavity occlusion: worst horizon slope over eight directions
                float occ = 0;
                for (int k = 0; k < 8; k++)
                {
                    float a = k * MathF.Tau / 8, cx = MathF.Cos(a), cy = MathF.Sin(a), worst = 0;
                    for (int s = 1; s <= 8; s++) { float dist = s * 0.35f * (high ? 0.25f : 1f); worst = MathF.Max(worst, (HAt(x + cx * dist / texel, y + cy * dist / texel) - h0) / dist); }
                    occ += MathF.Min(1f, worst * 0.9f);
                }
                occ /= 8f;
                int i = (y * N + x) * 4;
                rgba[i] = Enc(dx / sMax); rgba[i + 1] = Enc(dz / sMax); rgba[i + 2] = Enc(h0 / hMax);
                rgba[i + 3] = (byte)Math.Clamp((int)(vis * (1f - 0.55f * occ) * 255f + 0.5f), 0, 255);
            }
        });
    }
    static byte Enc(float v) => (byte)Math.Clamp((int)((v * 0.5f + 0.5f) * 255f + 0.5f), 0, 255);

    /// <summary>The sky the water sees (matches the ocean shader's gradient); below the horizon a dim sea tone.</summary>
    static Vector3 Sky(Vector3 d)
    {
        var horizon = new Vector3(0.62f, 0.76f, 0.88f); var zenith = new Vector3(0.10f, 0.26f, 0.55f);
        if (d.Y < 0) return horizon * 0.30f;
        return Vector3.Lerp(horizon, zenith, MathF.Pow(Math.Clamp(d.Y, 0f, 1f), 0.55f));
    }

    static void BakeProbe(Vector3[] sh)
    {
        var c = new Vector3[9]; const int nu = 256, nv = 512; float wSum = 0;
        for (int i = 0; i < nu; i++)
        {
            float th = (i + 0.5f) / nu * MathF.PI, st = MathF.Sin(th), ct = MathF.Cos(th);
            for (int j = 0; j < nv; j++)
            {
                float ph = (j + 0.5f) / nv * MathF.Tau; var d = new Vector3(st * MathF.Cos(ph), ct, st * MathF.Sin(ph)); float w = st; wSum += w;
                var L = Sky(d) * w; float x = d.X, y = d.Y, z = d.Z;
                c[0] += L * 0.282095f; c[1] += L * (0.488603f * y); c[2] += L * (0.488603f * z); c[3] += L * (0.488603f * x);
                c[4] += L * (1.092548f * x * y); c[5] += L * (1.092548f * y * z); c[6] += L * (0.315392f * (3 * z * z - 1)); c[7] += L * (1.092548f * x * z); c[8] += L * (0.546274f * (x * x - y * y));
            }
        }
        float k = 4f * MathF.PI / wSum;
        // irradiance convolution (A0=pi, A1=2pi/3, A2=pi/4), divided by pi so the result is a radiance-scaled ambient; basis constants folded in for the shader's polynomial
        float[] al = { 1f, 2f / 3f, 2f / 3f, 2f / 3f, 0.25f, 0.25f, 0.25f, 0.25f, 0.25f };
        float[] bc = { 0.282095f, 0.488603f, 0.488603f, 0.488603f, 1.092548f, 1.092548f, 0.315392f, 1.092548f, 0.546274f };
        for (int i = 0; i < 9; i++) sh[i] = c[i] * k * al[i] * bc[i];
    }

    /// <summary>Evaluates the probe at a unit normal (CPU reference of the shader's polynomial).</summary>
    public Vector3 Irradiance(Vector3 n)
    {
        float x = n.X, y = n.Y, z = n.Z;
        return Sh[0] + Sh[1] * y + Sh[2] * z + Sh[3] * x + Sh[4] * (x * y) + Sh[5] * (y * z) + Sh[6] * (3 * z * z - 1) + Sh[7] * (x * z) + Sh[8] * (x * x - y * y);
    }

    public static SeaBake Bake()
    {
        var b = new SeaBake(); BakeTile(b.Low, false); BakeTile(b.High, true); BakeProbe(b.Sh); return b;
    }

    const uint Magic = 0x53454131; // 'SEA1'
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var w = new BinaryWriter(File.Create(path));
        w.Write(Magic); w.Write(N); w.Write(Low); w.Write(High);
        foreach (var v in Sh) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
    }

    public static SeaBake? Load(string path)
    {
        try
        {
            using var r = new BinaryReader(File.OpenRead(path));
            if (r.ReadUInt32() != Magic || r.ReadInt32() != N) return null;
            var b = new SeaBake { Low = r.ReadBytes(N * N * 4), High = r.ReadBytes(N * N * 4) };
            for (int i = 0; i < 9; i++) b.Sh[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            return b;
        }
        catch { return null; }
    }
}
