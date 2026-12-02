using System.Numerics;

namespace Battleship.Game;

/// <summary>Particle shader kinds (index = pipeline). Tiles refer to the 4x4 Kenney atlas.</summary>
public enum PK { Fire, Smoke, Spark, Flash, Ring, Ember, Haze, Foam, Column, Scorch }

/// <summary>CPU-side collector of GPU particles, grouped by shader kind (12 floats each: pos, size, rgba, rot, tile, age01, aux).</summary>
public sealed class ParticleBatch
{
    int thin;
    public static readonly string[] Tiles = ["smoke_01", "smoke_04", "smoke_07", "fire_01", "fire_02", "flame_02", "flame_05", "spark_01", "spark_04", "flare_01", "muzzle_01", "muzzle_03", "scorch_01", "circle_05", "star_04", "light_02"];
    readonly List<float>[] lists = Enumerable.Range(0, 10).Select(_ => new List<float>()).ToArray();
    public Vector3 CamRight = Vector3.UnitX, CamUp = Vector3.UnitY;

    public void Clear() { foreach (var l in lists) l.Clear(); }

    public void Add(PK k, Vector3 pos, float size, Vector3 col, float alpha, float rot, int tile, float age, float aux = 0f)
    {
        if (Quality.ParticleDensity < 0.999f && (k == PK.Foam || k == PK.Smoke || k == PK.Ember || k == PK.Haze) && (++thin % 100) >= (int)(Quality.ParticleDensity * 100f)) return;
        age = Math.Clamp(age, 0f, 1f);
        var l = lists[(int)k];
        l.Add(pos.X); l.Add(pos.Y); l.Add(pos.Z); l.Add(size); l.Add(col.X); l.Add(col.Y); l.Add(col.Z); l.Add(alpha); l.Add(rot); l.Add(tile); l.Add(age); l.Add(aux);
    }

    /// <summary>Screen-space angle of a world direction, so stretched sprites align with motion.</summary>
    public float ScreenAngle(Vector3 d) => MathF.Atan2(Vector3.Dot(d, CamUp), Vector3.Dot(d, CamRight));

    public int Flatten(List<float> data, int[] counts)
    {
        data.Clear(); int total = 0;
        for (int k = 0; k < 10; k++) { data.AddRange(lists[k]); counts[k] = lists[k].Count / 12; total += counts[k]; }
        return total;
    }
}

/// <summary>Stateless emitters: every particle is a pure function of (effect seed, particle index, age), so nothing needs to be stored.</summary>
public static class Emitters
{
    static float R(int seed, int i, int salt)
    {
        uint h = (uint)(seed * 73856093) ^ (uint)(i * 19349663) ^ (uint)(salt * 83492791);
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; h *= 0x27d4eb2d; h ^= h >> 16;
        return (h & 0xFFFFFF) / (float)0x1000000;
    }
    static float Ease(float x) => 1f - MathF.Exp(-4f * Math.Max(x, 0f));
    static Vector3 Dir(int seed, int i, float up)
    {
        float th = R(seed, i, 1) * MathF.Tau;
        return new Vector3(MathF.Cos(th), up, MathF.Sin(th));
    }

    public static void Explosion(ParticleBatch b, Effect e)
    {
        float t = e.Age, L = e.Life, u = t / L, S = e.Size; var c = e.Pos; int sd = e.Seed;
        // 1 flash + star
        if (u < 0.14f) { float a = u / 0.14f; b.Add(PK.Flash, c + new Vector3(0, S * 0.3f, 0), S * 2.8f, new(1f, 0.92f, 0.7f), 1f, 0f, 9, a); b.Add(PK.Flash, c + new Vector3(0, S * 0.3f, 0), S * 3.8f, new(1f, 0.7f, 0.4f), 0.8f, R(sd, 0, 2) * 3f, 14, a); }
        // shock ring
        if (u < 0.42f) b.Add(PK.Ring, c + new Vector3(0, 0.2f, 0), S * 3.6f, new(1f, 0.72f, 0.4f), 1f, 0f, 13, u / 0.42f);
        // fireballs
        for (int i = 0; i < 9; i++)
        {
            float d = 0.05f * R(sd, i, 3), dur = 0.32f + 0.22f * R(sd, i, 4), a = (u - d) / dur;
            if (a < 0f || a >= 1f) continue;
            var dir = Dir(sd, i, 0.25f + 0.8f * R(sd, i, 5));
            var p = c + dir * (S * (0.25f + 0.55f * R(sd, i, 6)) * Ease((u - d) * 7f));
            b.Add(PK.Fire, p, S * (0.7f + 0.8f * R(sd, i, 7)) * (0.55f + 0.7f * a), new(1f, 1f, 1f), 1f, R(sd, i, 8) * MathF.Tau, 3 + i % 4, a, R(sd, i, 9));
        }
        // smoke column
        for (int i = 0; i < 16; i++)
        {
            float d = 0.06f + 0.22f * R(sd, i, 10), dur = 0.72f, a = (u - d) / dur;
            if (a < 0f || a >= 1f) continue;
            var dir = Dir(sd, i + 40, 0f);
            var p = c + dir * (S * 0.8f * R(sd, i, 11) * Ease((u - d) * 4f)) + new Vector3(0, S * (0.3f + 1.6f * a * (0.6f + 0.6f * R(sd, i, 12))), 0);
            b.Add(PK.Smoke, p, S * (0.65f + 1.1f * a) * (0.8f + 0.6f * R(sd, i, 13)), new(1f, 1f, 1f), 1f, R(sd, i, 14) * MathF.Tau + a * 0.6f, i % 3, a, R(sd, i, 15));
        }
        // sparks (ballistic, stretched along their screen-space velocity)
        for (int i = 0; i < 28; i++)
        {
            float dur = 0.28f + 0.42f * R(sd, i, 16), a = u / dur;
            if (a >= 1f) continue;
            var dir = Vector3.Normalize(Dir(sd, i + 80, 0.4f + 1.4f * R(sd, i, 17)));
            var v = dir * (S * (3.5f + 6f * R(sd, i, 18)));
            float ts = t;
            var p = c + v * ts * 0.55f + new Vector3(0, -3.5f * ts * ts, 0);
            var vel = v * 0.55f + new Vector3(0, -7f * ts, 0);
            b.Add(PK.Spark, p, S * 0.16f, new(1f, 1f, 1f), 1f, b.ScreenAngle(vel), 7 + i % 2, a, 0f);
        }
        // embers
        for (int i = 0; i < 20; i++)
        {
            float d = 0.04f, dur = 0.5f + 0.45f * R(sd, i, 19), a = (u - d) / dur;
            if (a < 0f || a >= 1f) continue;
            var dir = Dir(sd, i + 120, 0f);
            var p = c + dir * (S * (0.4f + 1.0f * R(sd, i, 20)) * Ease((u - d) * 4f)) + new Vector3(MathF.Sin(t * 4f + i) * 0.25f, S * (0.3f + 1.4f * R(sd, i, 21)) * a, 0);
            b.Add(PK.Ember, p, S * 0.09f, new(1f, 0.55f, 0.15f), 1f, 0f, 14, a, R(sd, i, 22));
        }
        // heat haze
        for (int i = 0; i < 2; i++) { float a = u / (0.45f + 0.2f * i); if (a < 1f) b.Add(PK.Haze, c + new Vector3(0, S * (0.5f + 0.5f * i) * (0.4f + a), 0), S * (2.2f + 2f * a), new(1f, 1f, 1f), 1f, 0f, 15, a); }
        // scorch mark, lingering
        b.Add(PK.Scorch, new Vector3(c.X, 0.06f, c.Z), S * 2.1f, new(1f, 1f, 1f), 1f, R(sd, 0, 23) * MathF.Tau, 12, u);
    }

    public static void Splash(ParticleBatch b, Effect e)
    {
        float t = e.Age, L = e.Life, u = t / L, S = e.Size; var c = e.Pos; int sd = e.Seed;
        if (u < 0.5f) b.Add(PK.Ring, c + new Vector3(0, 0.1f, 0), S * 2.8f, new(0.55f, 0.88f, 1f), 1f, 0f, 13, u / 0.5f);
        for (int i = 0; i < 10; i++)
        {
            var dir = Dir(sd, i, 0f);
            var p = c + dir * (S * (0.3f + 0.7f * R(sd, i, 1)) * Ease(u * 3.2f)) + new Vector3(0, S * 0.12f * MathF.Sin(MathF.Min(u * 2f, 1f) * MathF.PI), 0);
            b.Add(PK.Foam, p, S * (0.45f + 0.7f * u) * (0.7f + 0.6f * R(sd, i, 2)), new(1f, 1f, 1f), 1f, R(sd, i, 3) * MathF.Tau, i % 3, u, R(sd, i, 4));
        }
        float h = S * 1.7f * MathF.Sin(MathF.Min(u * 1.25f, 1f) * MathF.PI);
        for (int i = 0; i < 6; i++)
        {
            float y = h * (i + 0.5f) / 6f;
            var jit = Dir(sd, i + 30, 0f) * (S * 0.12f * R(sd, i, 5));
            b.Add(PK.Column, c + jit + new Vector3(0, y, 0), S * (0.42f - 0.03f * i) * (0.6f + 0.6f * MathF.Min(u * 3f, 1f)), new(1f, 1f, 1f), 1f, MathF.PI / 2f, 15, u, R(sd, i, 6));
        }
        for (int i = 0; i < 14; i++)
        {
            float dur = 0.45f + 0.4f * R(sd, i, 7), a = u / dur; if (a >= 1f) continue;
            var dir = Dir(sd, i + 60, 1.3f + 1.6f * R(sd, i, 8));
            var p = c + dir * (S * (1.2f + 1.5f * R(sd, i, 9)) * t * 0.9f) + new Vector3(0, -4.5f * t * t, 0);
            if (p.Y < 0f) continue;
            b.Add(PK.Ember, p, S * 0.06f, new(0.75f, 0.92f, 1f), 1f, 0f, 14, a * 0.8f, R(sd, i, 10));
        }
    }

    public static void MissileTrail(ParticleBatch b, Projectile p, float time)
    {
        var d = p.Dir; var tail = p.Pos - d * 1.6f; int sd = p.GetHashCode(); var tc = p.Style > 0 ? Armory.TintFor(1, p.Style) : Vector3.One;
        b.Add(PK.Fire, tail, 1.6f + 0.35f * MathF.Sin(time * 50f), tc, 1f, time * 3f, 5, 0.12f, 0.3f);
        b.Add(PK.Fire, tail - d * 1.2f, 1.1f, tc, 1f, time * 5f, 6, 0.3f, 0.7f);
        b.Add(PK.Flash, tail, 1.9f, p.Style > 0 ? tc : new(1f, 0.8f, 0.5f), 0.8f, time, 9, 0.25f);
        b.Add(PK.Haze, tail - d * 2f, 3.2f, new(1f, 1f, 1f), 0.7f, 0f, 15, 0.3f);
        for (int i = 0; i < 10; i++)
        {
            float a = i / 10f;
            var pos = p.Pos - d * (2.4f + i * 1.15f) + new Vector3(0, 0.06f * i + 0.3f * MathF.Sin(i * 1.7f + sd), 0.0f);
            b.Add(PK.Smoke, pos, 0.3f + 0.09f * i, new(1f, 1f, 1f), 0.4f, i * 0.9f, i % 3, a, 0f);
        }
        for (int i = 0; i < 5; i++) b.Add(PK.Ember, tail - d * (1f + i * 0.9f) + new Vector3(0.2f * MathF.Sin(time * 20f + i), 0.15f * MathF.Cos(time * 17f + i), 0), 0.18f, p.Style > 0 ? tc : new(1f, 0.6f, 0.2f), 1f, 0f, 14, i / 5f, i * 0.37f);
    }

    /// <summary>Soft drop shadow on the water, cast away from the sun (-0.45, -0.5): overlapping dark blobs along the hull.</summary>
    public static void ShipShadow(ParticleBatch b, Ship s)
    {
        float k = 1f - s.Sink; if (s.Dead || k <= 0.05f) return;
        var f = new Vector3(s.Forward.X, 0, s.Forward.Y); int n = Math.Max(4, (int)(s.Length / (s.Beam * 0.9f)) + 2);
        var off = new Vector3(0.9f, 0, 1.0f);
        for (int i = 0; i < n; i++)
        {
            float t = (i / (float)(n - 1) - 0.5f) * s.Length * 0.86f;
            var c = new Vector3(s.Pos.X, 0.05f, s.Pos.Y) + f * t + off;
            float taper = 1f - 0.45f * MathF.Abs(2f * i / (n - 1) - 1f) * MathF.Abs(2f * i / (n - 1) - 1f);
            b.Add(PK.Scorch, c, s.Beam * 2.1f * taper, new(1f, 1f, 1f), 0.55f * k, 0f, 12, 0.5f);
        }
    }

    public static void PlaneShadow(ParticleBatch b, Aircraft a)
    {
        float h = MathF.Max(0.5f, a.Pos.Y); var f = new Vector3(a.Forward.X, 0, a.Forward.Z);
        var c = new Vector3(a.Pos.X + 0.45f * h, 0.05f, a.Pos.Z + 0.5f * h);
        float sz = 6f + h * 0.25f, al = MathF.Max(0.15f, 0.65f - h * 0.012f);
        b.Add(PK.Scorch, c, sz, new(1f, 1f, 1f), al, 0f, 12, 0.5f);
        b.Add(PK.Scorch, c - f * 2.2f, sz * 0.6f, new(1f, 1f, 1f), al * 0.8f, 0f, 12, 0.5f);
        b.Add(PK.Scorch, c + f * 2.0f, sz * 0.5f, new(1f, 1f, 1f), al * 0.8f, 0f, 12, 0.5f);
    }

    /// <summary>Smoke (and fire when badly hurt) rising from damaged ships; stateless, looping with time.</summary>
    public static void ShipDamage(ParticleBatch b, Ship s, float time)
    {
        float hp = s.Hp / MathF.Max(s.MaxHp, 1f); if (s.Dead || hp > 0.55f) return;
        float sev = 1f - hp / 0.55f; var f = new Vector3(s.Forward.X, 0, s.Forward.Y); int sd = s.GetHashCode();
        for (int i = 0; i < 5; i++)
        {
            float a = (time * 0.35f + i / 5f) % 1f; var at = new Vector3(s.Pos.X, 2.5f, s.Pos.Y) + f * s.Length * (0.12f - 0.1f * i % 3 * 0.5f) + new Vector3(0, a * 9f, 0) + new Vector3(a * 3f, 0, a * 2f);
            b.Add(PK.Smoke, at, (1.4f + a * 4.5f) * (0.6f + 0.6f * sev), new(0.8f, 0.8f, 0.82f), (1f - a) * (0.4f + 0.5f * sev), i * 1.9f + sd, i % 3, a, 0f);
        }
        if (hp < 0.3f)
            for (int i = 0; i < 3; i++)
                b.Add(PK.Fire, new Vector3(s.Pos.X, 2.2f, s.Pos.Y) + f * s.Length * (0.2f - 0.2f * i), 1.8f + 0.5f * MathF.Sin(time * 14f + i * 2f), new(1f, 1f, 1f), 1f, time * 3f + i, 3 + i % 2, 0.15f + 0.1f * i, 0.4f);
    }

    /// <summary>Glow and sparkle over a floating supply crate.</summary>
    public static Vector3 CrateColor(int kind) => kind switch { 0 => new(0.3f, 1f, 0.5f), 1 => new(0.4f, 0.85f, 1f), 2 => new(0.75f, 0.5f, 1f), 3 => new(1f, 0.65f, 0.25f), 5 => new(1f, 0.22f, 0.18f), _ => new(1f, 0.85f, 0.3f) };

    public static void CrateGlow(ParticleBatch b, Crate c, float time)
    {
        var col = CrateColor(c.Kind);
        var at = new Vector3(c.Pos.X, 1.2f, c.Pos.Y);
        b.Add(PK.Flash, at, 4.2f + 0.8f * MathF.Sin(time * 4f), col, 0.55f, time, 9, 0.3f);
        for (int i = 0; i < 4; i++) { float a = (time * 0.6f + i / 4f) % 1f; b.Add(PK.Ember, at + new Vector3(MathF.Sin(i * 2f + time) * 1.2f, a * 3.5f, MathF.Cos(i * 2f + time) * 1.2f), 0.22f, col, 1f - a, 0f, 14, a); }
    }

    /// <summary>Kelvin-style wake: bow spray, a widening foam trail and a churned stern, scaled by speed.</summary>
    public static void ShipWake(ParticleBatch b, Ship s, float time)
    {
        float sp = MathF.Abs(s.Speed); if (sp < 0.5f || s.Dead) return;
        float k = MathF.Min(1f, sp / 10f);
        var f = new Vector3(s.Forward.X, 0, s.Forward.Y); var r = new Vector3(-f.Z, 0, f.X);
        var bow = new Vector3(s.Pos.X, 0.1f, s.Pos.Y) + f * s.Length * 0.48f;
        b.Add(PK.Foam, bow, 2.2f * k + 1f, new(1f, 1f, 1f), 0.55f * k, time, 0, 0.3f);
        for (int i = 0; i < 14; i++)
        {
            float a = i / 14f, d = s.Length * (0.35f + i * 0.28f), w = s.Beam * 0.5f + i * 0.34f;
            var c = new Vector3(s.Pos.X, 0.08f, s.Pos.Y) - f * (d - s.Length * 0.5f);
            float fade = (1f - a) * k;
            b.Add(PK.Foam, c, 1.6f + i * 0.35f, new(0.95f, 1f, 1f), 0.5f * fade, i * 0.9f, i % 3, a, 0f);
            b.Add(PK.Foam, c + r * w, 1.2f + i * 0.25f, new(1f, 1f, 1f), 0.38f * fade, i * 1.7f, (i + 1) % 3, a, 0f);
            b.Add(PK.Foam, c - r * w, 1.2f + i * 0.25f, new(1f, 1f, 1f), 0.38f * fade, i * 2.3f, (i + 2) % 3, a, 0f);
        }
    }

    public static void TorpedoWake(ParticleBatch b, Projectile p, float time)
    {
        var d = p.Dir; var tc = p.Style > 0 ? Armory.TintFor(0, p.Style) : new Vector3(0.7f, 0.95f, 1f);
        for (int i = 0; i < 12; i++)
        {
            float a = i / 12f;
            var pos = new Vector3(p.Pos.X - d.X * (2.2f + i * 1.5f), 0.12f, p.Pos.Z - d.Z * (2.2f + i * 1.5f));
            b.Add(PK.Foam, pos, 0.9f + 0.28f * i, new(1f, 1f, 1f), 0.9f, i * 1.3f, i % 3, a, 0f);
        }
        for (int i = 0; i < 8; i++)
        {
            var pos = new Vector3(p.Pos.X - d.X * (1.5f + i * 1.7f) + 0.5f * MathF.Sin(time * 9f + i * 2f), 0.3f + 0.25f * MathF.Sin(time * 6f + i), p.Pos.Z - d.Z * (1.5f + i * 1.7f) + 0.5f * MathF.Cos(time * 8f + i));
            b.Add(PK.Ember, pos, 0.14f, tc, 1f, 0f, 14, i / 8f, i * 0.31f);
        }
        b.Add(PK.Flash, p.Pos + new Vector3(0, 0.3f, 0), 1.0f + p.Style * 0.05f, p.Style > 0 ? tc : new(0.6f, 0.95f, 1f), 0.6f, 0f, 9, 0.35f);
    }

    public static void Shell(ParticleBatch b, Projectile p, float time)
    {
        var d = p.Dir;
        b.Add(PK.Flash, p.Pos, 1.1f, new(1f, 0.85f, 0.5f), 0.8f, time * 2f, 14, 0.3f);
        for (int i = 0; i < 6; i++) b.Add(PK.Smoke, p.Pos - d * (1.2f + i * 1.0f), 0.3f + 0.1f * i, new(1f, 1f, 1f), 0.5f, i * 1.1f, i % 3, i / 6f, 0f);
    }

    public static void Bullet(ParticleBatch b, Projectile p)
    {
        var d = p.Dir;
        b.Add(PK.Spark, p.Pos - d * 1.2f, 0.35f, new(1f, 1f, 1f), 1f, b.ScreenAngle(d), 7, 0.1f, 0f);
    }

    public static void Bomb(ParticleBatch b, Projectile p)
    {
        for (int i = 0; i < 5; i++) b.Add(PK.Smoke, p.Pos + new Vector3(0, 0.8f + i * 0.9f, 0), 0.35f + 0.1f * i, new(1f, 1f, 1f), 0.45f, i * 1.7f, i % 3, i / 5f, 0f);
    }

    public static void PlaneTrail(ParticleBatch b, Aircraft a)
    {
        int n = a.Trail.Count;
        for (int i = 0; i < n; i++) { float u = (i + 1f) / n; b.Add(PK.Smoke, a.Trail[i], 0.35f + 0.5f * (1f - u), new(1f, 1f, 1f), 0.5f * u, i * 0.7f, i % 3, 1f - u, 0f); }
    }
}
