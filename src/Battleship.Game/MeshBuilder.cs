using System.Numerics;

namespace Battleship.Game;

/// <summary>Builds flat-shaded triangle soup: 9 floats per vertex (position, normal, colour).</summary>
public sealed class MeshBuilder
{
    public readonly List<float> Data = new();
    public Matrix4x4 Transform = Matrix4x4.Identity;
    public Vector3 Tint;

    void V(Vector3 p, Vector3 n, Vector3 c)
    {
        var tp = Vector3.Transform(p, Transform);
        var tn = Vector3.Normalize(Vector3.TransformNormal(n, Transform));
        Data.Add(tp.X); Data.Add(tp.Y); Data.Add(tp.Z); Data.Add(tn.X); Data.Add(tn.Y); Data.Add(tn.Z); Data.Add(c.X + Tint.X); Data.Add(c.Y + Tint.Y); Data.Add(c.Z + Tint.Z);
    }

    public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 color)
    {
        var n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
        V(a, n, color); V(b, n, color); V(c, n, color);
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 color) { Tri(a, b, c, color); Tri(a, c, d, color); }

    public void Box(Vector3 center, Vector3 size, Vector3 color)
    {
        var h = size * 0.5f;
        Vector3 P(int x, int y, int z) => center + new Vector3(x * h.X, y * h.Y, z * h.Z);
        Quad(P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), color);                       // top
        Quad(P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), P(-1, -1, -1), color * 0.8f);           // -x
        Quad(P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1), color * 0.8f);               // +x
        Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), color * 0.9f);               // +z
        Quad(P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), color * 0.9f);           // -z
    }

    public void Cylinder(Vector3 baseCenter, float radius, float height, Vector3 color, int seg = 10)
    {
        for (int i = 0; i < seg; i++)
        {
            float a0 = i * MathF.Tau / seg, a1 = (i + 1) * MathF.Tau / seg;
            var p0 = new Vector3(MathF.Cos(a0) * radius, 0, MathF.Sin(a0) * radius) + baseCenter;
            var p1 = new Vector3(MathF.Cos(a1) * radius, 0, MathF.Sin(a1) * radius) + baseCenter;
            var up = new Vector3(0, height, 0);
            Quad(p1, p0, p0 + up, p1 + up, color);
            Tri(baseCenter + up, p1 + up, p0 + up, color * 1.1f);
        }
    }

    /// <summary>Extrudes a convex polygon (XZ, counter-clockwise seen from +Y) between y0 and y1.</summary>
    public void Prism(IReadOnlyList<Vector2> poly, float y0, float y1, Vector3 side, Vector3 top)
    {
        int n = poly.Count;
        for (int i = 0; i < n; i++)
        {
            var a = poly[i]; var b = poly[(i + 1) % n];
            Quad(new(b.X, y0, b.Y), new(a.X, y0, a.Y), new(a.X, y1, a.Y), new(b.X, y1, b.Y), side);
        }
        for (int i = 1; i < n - 1; i++)
            Tri(new(poly[0].X, y1, poly[0].Y), new(poly[i + 1].X, y1, poly[i + 1].Y), new(poly[i].X, y1, poly[i].Y), top);
    }

    public void Octa(Vector3 c, float r, Vector3 color)
    {
        Vector3 t = c + new Vector3(0, r, 0), b = c - new Vector3(0, r, 0), px = c + new Vector3(r, 0, 0), nx = c - new Vector3(r, 0, 0), pz = c + new Vector3(0, 0, r), nz = c - new Vector3(0, 0, r);
        Tri(t, pz, px, color); Tri(t, px, nz, color); Tri(t, nz, nx, color); Tri(t, nx, pz, color);
        Tri(b, px, pz, color * 0.8f); Tri(b, nz, px, color * 0.8f); Tri(b, nx, nz, color * 0.8f); Tri(b, pz, nx, color * 0.8f);
    }
}
