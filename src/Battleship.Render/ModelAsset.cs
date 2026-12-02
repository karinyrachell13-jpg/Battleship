using System.Numerics;
using SharpGLTF.Schema2;
using StbImageSharp;

namespace Battleship.Render;

/// <summary>RGBA8 image decoded on the CPU.</summary>
public sealed record CpuImage(int Width, int Height, byte[] Rgba)
{
    public static CpuImage Solid(byte r, byte g, byte b, byte a = 255) => new(1, 1, [r, g, b, a]);
}

/// <summary>CPU-side model: 12 floats per vertex (pos3, normal3, uv2, tangent4) + 32-bit indices + three material images.</summary>
public sealed class ModelAsset
{
    public const int Stride = 12;
    public float[] Vertices = [];
    public uint[] Indices = [];
    public CpuImage Albedo = CpuImage.Solid(180, 180, 180);
    public CpuImage Normal = CpuImage.Solid(128, 128, 255);
    public CpuImage MetalRough = CpuImage.Solid(0, 160, 40);
    public Vector3 Min, Max;
    public int VertexCount => Vertices.Length / Stride;
    public Vector3 Size => Max - Min;
}

public sealed record ModelLoadOptions
{
    /// <summary>Longest horizontal extent after normalization (world units).</summary>
    public float TargetLength = 14f;
    /// <summary>Put the narrower end of the hull on +Z (bow). Disable for aircraft, torpedoes etc.</summary>
    public bool NarrowEndForward = true;
    /// <summary>Rotate so the longest horizontal axis lies along Z.</summary>
    public bool AlignLongAxisToZ = true;
    /// <summary>Fraction of the height placed below y = 0 (waterline).</summary>
    public float DraftFraction = 0.08f;
    /// <summary>Extra rotation about Y (radians) applied after alignment.</summary>
    public float ExtraYaw = 0f;
    /// <summary>Texture size caps (albedo / normal+metal-rough). Mobile tiers lower these; the source GLB is never modified.</summary>
    public int MaxAlbedo = 4096, MaxDataMap = 2048;
}

public static class GlbLoader
{
    const uint CacheMagic = 0x42534D31; // 'BSM1'
    public const int MaxAlbedoSize = 4096, MaxDataMapSize = 2048;

    /// <summary>Loads a GLB, using a raw binary cache next to it (assets/cache) so later runs skip glTF parsing and image decoding. Geometry is never reduced.</summary>
    public static ModelAsset LoadCached(string glbPath, ModelLoadOptions? opt = null)
    {
        opt ??= new ModelLoadOptions();
        var modelsDir = Path.GetDirectoryName(glbPath) ?? ".";
        if (Path.GetFileName(modelsDir) is "mobile" or "high") modelsDir = Path.GetDirectoryName(modelsDir) ?? ".";
        var dir = CacheDirOverride ?? Path.Combine(Path.GetDirectoryName(modelsDir) ?? ".", "cache");
        var sub = Path.GetFileName(Path.GetDirectoryName(glbPath)); var tag = sub is "mobile" or "high" ? "." + sub : "";
        var cache = Path.Combine(dir, Path.GetFileNameWithoutExtension(glbPath) + tag + $".{opt.TargetLength:0.##}.{opt.ExtraYaw:0.###}.t{opt.MaxAlbedo}.bsm");
        if (File.Exists(cache) && File.GetLastWriteTimeUtc(cache) > File.GetLastWriteTimeUtc(glbPath))
        {
            try { return ReadCache(cache); } catch (Exception e) when (e is IOException or InvalidDataException or EndOfStreamException) { }
        }
        var asset = Load(glbPath, opt);
        Directory.CreateDirectory(dir);
        WriteCache(cache, asset);
        return asset;
    }

    /// <summary>Writable cache folder for platforms whose asset folder is read-only (the iOS app bundle).</summary>
    public static string? CacheDirOverride;

    static void WriteCache(string path, ModelAsset a)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        using (var w = new BinaryWriter(fs))
        {
            w.Write(CacheMagic);
            w.Write(a.Min.X); w.Write(a.Min.Y); w.Write(a.Min.Z); w.Write(a.Max.X); w.Write(a.Max.Y); w.Write(a.Max.Z);
            w.Write(a.Vertices.Length); w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.Vertices.AsSpan()));
            w.Write(a.Indices.Length); w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.Indices.AsSpan()));
            foreach (var img in new[] { a.Albedo, a.Normal, a.MetalRough }) { w.Write(img.Width); w.Write(img.Height); w.Write(img.Rgba.Length); w.Write(img.Rgba); }
        }
        File.Move(tmp, path, true);
    }

    static ModelAsset ReadCache(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        using var r = new BinaryReader(fs);
        if (r.ReadUInt32() != CacheMagic) throw new InvalidDataException("bad cache");
        var a = new ModelAsset { Min = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), Max = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()) };
        a.Vertices = new float[r.ReadInt32()]; ReadInto(fs, System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.Vertices.AsSpan()));
        a.Indices = new uint[r.ReadInt32()]; ReadInto(fs, System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.Indices.AsSpan()));
        CpuImage Img() { int w = r.ReadInt32(), h = r.ReadInt32(), n = r.ReadInt32(); var d = new byte[n]; ReadInto(fs, d); return new CpuImage(w, h, d); }
        a.Albedo = Img(); a.Normal = Img(); a.MetalRough = Img();
        return a;
    }

    static void ReadInto(Stream s, Span<byte> dst)
    {
        while (dst.Length > 0) { int n = s.Read(dst); if (n <= 0) throw new EndOfStreamException(); dst = dst[n..]; }
    }

    public static CpuImage Downscale(CpuImage src, int max)
    {
        var cur = src;
        while (cur.Width > max || cur.Height > max)
        {
            int nw = Math.Max(1, cur.Width / 2), nh = Math.Max(1, cur.Height / 2);
            var d = new byte[nw * nh * 4];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    int x0 = Math.Min(x * 2, cur.Width - 1), x1 = Math.Min(x * 2 + 1, cur.Width - 1), y0 = Math.Min(y * 2, cur.Height - 1), y1 = Math.Min(y * 2 + 1, cur.Height - 1);
                    for (int c = 0; c < 4; c++)
                    {
                        int s = cur.Rgba[(y0 * cur.Width + x0) * 4 + c] + cur.Rgba[(y0 * cur.Width + x1) * 4 + c] + cur.Rgba[(y1 * cur.Width + x0) * 4 + c] + cur.Rgba[(y1 * cur.Width + x1) * 4 + c];
                        d[(y * nw + x) * 4 + c] = (byte)((s + 2) >> 2);
                    }
                }
            cur = new CpuImage(nw, nh, d);
        }
        return cur;
    }

    public static ModelAsset Load(string path, ModelLoadOptions? opt = null)
    {
        opt ??= new ModelLoadOptions();
        var root = ModelRoot.Load(path);

        var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var tan = new List<Vector4>();
        var idx = new List<uint>();
        Material? firstMat = null;

        foreach (var node in root.LogicalNodes)
        {
            if (node.Mesh == null) continue;
            var wm = node.WorldMatrix;
            Matrix4x4.Invert(wm, out var inv);
            var nm = Matrix4x4.Transpose(inv);
            foreach (var prim in node.Mesh.Primitives)
            {
                if (prim.DrawPrimitiveType != PrimitiveType.TRIANGLES) continue;
                var pa = prim.GetVertexAccessor("POSITION"); if (pa == null) continue;
                var p = pa.AsVector3Array();
                var n = prim.GetVertexAccessor("NORMAL")?.AsVector3Array();
                var t = prim.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();
                var tg = prim.GetVertexAccessor("TANGENT")?.AsVector4Array();
                uint baseIndex = (uint)pos.Count;
                for (int i = 0; i < p.Count; i++)
                {
                    pos.Add(Vector3.Transform(p[i], wm));
                    nrm.Add(n != null ? Vector3.Normalize(Vector3.TransformNormal(n[i], nm)) : Vector3.UnitY);
                    uv.Add(t != null ? t[i] : Vector2.Zero);
                    tan.Add(tg != null ? new Vector4(Vector3.TransformNormal(new Vector3(tg[i].X, tg[i].Y, tg[i].Z), wm), tg[i].W) : Vector4.Zero);
                }
                var ind = prim.GetIndices();
                if (ind != null) foreach (var k in ind) idx.Add(baseIndex + k);
                else for (int i = 0; i < p.Count; i++) idx.Add(baseIndex + (uint)i);
                firstMat ??= prim.Material;
            }
        }
        if (pos.Count == 0) throw new InvalidDataException($"{path}: no triangle meshes");

        // Missing tangents: derive from UV gradients.
        if (tan.All(v => v == Vector4.Zero)) ComputeTangents(pos, nrm, uv, idx, tan);

        // --- normalize orientation / scale / pivot ---
        Vector3 mn = new(float.MaxValue), mx = new(float.MinValue);
        foreach (var v in pos) { mn = Vector3.Min(mn, v); mx = Vector3.Max(mx, v); }
        float yaw = opt.ExtraYaw;
        var ext = mx - mn;
        if (opt.AlignLongAxisToZ && ext.X > ext.Z) yaw += MathF.PI * 0.5f;
        var rot = Matrix4x4.CreateRotationY(yaw);
        if (opt.NarrowEndForward)
        {
            // Compare hull width in the front and back quarters after alignment; the narrower end is the bow.
            var rp = pos.Select(v => Vector3.Transform(v, rot)).ToList();
            float zmin = rp.Min(v => v.Z), zmax = rp.Max(v => v.Z), q = (zmax - zmin) * 0.2f;
            float wFront = Width(rp, zmax - q, zmax), wBack = Width(rp, zmin, zmin + q);
            if (wFront > wBack) rot *= Matrix4x4.CreateRotationY(MathF.PI);
        }
        for (int i = 0; i < pos.Count; i++)
        {
            pos[i] = Vector3.Transform(pos[i], rot);
            nrm[i] = Vector3.TransformNormal(nrm[i], rot);
            var tt = tan[i]; tan[i] = new Vector4(Vector3.TransformNormal(new Vector3(tt.X, tt.Y, tt.Z), rot), tt.W);
        }
        mn = new(float.MaxValue); mx = new(float.MinValue);
        foreach (var v in pos) { mn = Vector3.Min(mn, v); mx = Vector3.Max(mx, v); }
        ext = mx - mn;
        float scale = opt.TargetLength / MathF.Max(ext.Z, MathF.Max(ext.X, 1e-4f) * (opt.AlignLongAxisToZ ? 0f : 1f));
        if (!opt.AlignLongAxisToZ) scale = opt.TargetLength / MathF.Max(ext.X, MathF.Max(ext.Y, ext.Z));
        var center = new Vector3((mn.X + mx.X) * 0.5f, 0, (mn.Z + mx.Z) * 0.5f);
        float yOffset = mn.Y + ext.Y * opt.DraftFraction;

        var asset = new ModelAsset { Vertices = new float[pos.Count * ModelAsset.Stride], Indices = idx.ToArray() };
        Vector3 amn = new(float.MaxValue), amx = new(float.MinValue);
        for (int i = 0; i < pos.Count; i++)
        {
            var p = new Vector3(pos[i].X - center.X, pos[i].Y - yOffset, pos[i].Z - center.Z) * scale;
            amn = Vector3.Min(amn, p); amx = Vector3.Max(amx, p);
            var n = Vector3.Normalize(nrm[i]);
            var t3 = new Vector3(tan[i].X, tan[i].Y, tan[i].Z); t3 = t3.LengthSquared() > 0 ? Vector3.Normalize(t3) : Vector3.UnitX;
            int b = i * ModelAsset.Stride;
            asset.Vertices[b] = p.X; asset.Vertices[b + 1] = p.Y; asset.Vertices[b + 2] = p.Z;
            asset.Vertices[b + 3] = n.X; asset.Vertices[b + 4] = n.Y; asset.Vertices[b + 5] = n.Z;
            asset.Vertices[b + 6] = uv[i].X; asset.Vertices[b + 7] = uv[i].Y;
            asset.Vertices[b + 8] = t3.X; asset.Vertices[b + 9] = t3.Y; asset.Vertices[b + 10] = t3.Z; asset.Vertices[b + 11] = tan[i].W == 0 ? 1f : tan[i].W;
        }
        asset.Min = amn; asset.Max = amx;

        if (firstMat != null)
        {
            // Decode the three maps in parallel; albedo keeps up to 4K, data maps up to 2K.
            var albedoTask = Task.Run(() => Decode(firstMat.FindChannel("BaseColor")));
            var normalTask = Task.Run(() => Decode(firstMat.FindChannel("Normal")));
            var mrTask = Task.Run(() => Decode(firstMat.FindChannel("MetallicRoughness")));
            asset.Albedo = albedoTask.Result is { } al ? Downscale(al, opt.MaxAlbedo) : asset.Albedo;
            asset.Normal = normalTask.Result is { } nm2 ? Downscale(nm2, opt.MaxDataMap) : asset.Normal;
            asset.MetalRough = mrTask.Result is { } mr ? Downscale(mr, opt.MaxDataMap) : asset.MetalRough;
        }
        return asset;
    }

    static float Width(List<Vector3> pts, float z0, float z1)
    {
        float mn = float.MaxValue, mx = float.MinValue;
        foreach (var v in pts) if (v.Z >= z0 && v.Z <= z1) { mn = MathF.Min(mn, v.X); mx = MathF.Max(mx, v.X); }
        return mx > mn ? mx - mn : 0f;
    }

    static CpuImage? Decode(MaterialChannel? ch)
    {
        var img = ch?.Texture?.PrimaryImage;
        if (img == null) return null;
        var bytes = img.Content.Content.ToArray();
        if (bytes.Length == 0) return null;
        var r = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
        return new CpuImage(r.Width, r.Height, r.Data);
    }

    static void ComputeTangents(List<Vector3> pos, List<Vector3> nrm, List<Vector2> uv, List<uint> idx, List<Vector4> tan)
    {
        var tan1 = new Vector3[pos.Count]; var tan2 = new Vector3[pos.Count];
        for (int i = 0; i + 2 < idx.Count; i += 3)
        {
            int a = (int)idx[i], b = (int)idx[i + 1], c = (int)idx[i + 2];
            var e1 = pos[b] - pos[a]; var e2 = pos[c] - pos[a];
            var d1 = uv[b] - uv[a]; var d2 = uv[c] - uv[a];
            float det = d1.X * d2.Y - d2.X * d1.Y;
            if (MathF.Abs(det) < 1e-12f) continue;
            float r = 1f / det;
            var sdir = (e1 * d2.Y - e2 * d1.Y) * r; var tdir = (e2 * d1.X - e1 * d2.X) * r;
            tan1[a] += sdir; tan1[b] += sdir; tan1[c] += sdir; tan2[a] += tdir; tan2[b] += tdir; tan2[c] += tdir;
        }
        for (int i = 0; i < pos.Count; i++)
        {
            var n = nrm[i]; var t = tan1[i];
            var o = t - n * Vector3.Dot(n, t);
            o = o.LengthSquared() > 1e-12f ? Vector3.Normalize(o) : Vector3.UnitX;
            float w = Vector3.Dot(Vector3.Cross(n, o), tan2[i]) < 0f ? -1f : 1f;
            tan[i] = new Vector4(o, w);
        }
    }
}
