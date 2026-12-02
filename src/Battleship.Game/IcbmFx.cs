using System.Numerics;

namespace Battleship.Game;

/// <summary>Particles for the ICBM cinematic and the nuclear detonation; stateless like every other emitter.</summary>
public static class IcbmFx
{
    static float R(int seed, int i, int salt)
    {
        uint h = (uint)(seed * 73856093) ^ (uint)(i * 19349663) ^ (uint)(salt * 83492791);
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; h *= 0x27d4eb2d; h ^= h >> 16;
        return (h & 0xFFFFFF) / (float)0x1000000;
    }
    static float Ease(float x) => 1f - MathF.Exp(-4f * Math.Max(x, 0f));
    static Vector3 Ring(int sd, int i, float up, int salt = 1) { float th = R(sd, i, salt) * MathF.Tau; return new Vector3(MathF.Cos(th), up, MathF.Sin(th)); }

    // ───────────────────────── the detonation ─────────────────────────
    public static void Nuke(ParticleBatch b, Effect e)
    {
        float t = e.Age; var c = e.Pos; int sd = e.Seed;
        // blinding flash + star
        if (t < 0.9f) { float a = t / 0.9f; b.Add(PK.Flash, c + new Vector3(0, 20f, 0), 110f, new(1f, 0.95f, 0.8f), 0.8f, 0f, 9, a); b.Add(PK.Flash, c + new Vector3(0, 20f, 0), 150f, new(1f, 0.7f, 0.4f), 0.5f, 0.6f, 14, a); }
        // water shock rings racing outwards
        if (t < 4.2f) b.Add(PK.Ring, c + new Vector3(0, 0.3f, 0), 420f, new(1f, 0.85f, 0.65f), 1f, 0f, 13, t / 4.2f);
        if (t > 0.3f && t < 4.8f) b.Add(PK.Ring, c + new Vector3(0, 0.3f, 0), 300f, new(0.75f, 0.9f, 1f), 0.85f, 0f, 13, (t - 0.3f) / 4.5f);
        if (t > 0.7f && t < 5.2f) b.Add(PK.Ring, c + new Vector3(0, 0.3f, 0), 200f, new(1f, 1f, 1f), 0.6f, 0f, 13, (t - 0.7f) / 4.5f);
        // fireball
        float fb = Math.Clamp(t / 3.2f, 0f, 1f);
        for (int i = 0; i < 10; i++)
        {
            float a = (t - 0.05f * R(sd, i, 2)) / (2.2f + 1.2f * R(sd, i, 3)); if (a < 0f || a >= 1f) continue;
            var dir = Ring(sd, i, 0.4f + 0.9f * R(sd, i, 4));
            var p = c + new Vector3(0, 16f, 0) + dir * (34f * Ease(t * 1.6f) * (0.4f + 0.7f * R(sd, i, 5)));
            b.Add(PK.Fire, p, 26f * (0.7f + 0.7f * R(sd, i, 6)) * (0.6f + 0.6f * a), Vector3.One, 0.5f, R(sd, i, 7) * MathF.Tau, 3 + i % 4, a, R(sd, i, 8));
        }
        // stem: rising column that darkens into smoke
        float h = 150f * (1f - MathF.Exp(-t * 0.55f));
        for (int i = 0; i < 26; i++)
        {
            float k = i / 25f; float a = Math.Clamp((t - k * 0.8f * 0.5f) / 4f, 0f, 1f); if (t < 0.4f + k * 0.5f) continue;
            var p = c + new Vector3(8f * MathF.Sin(i * 2.1f + t * 0.8f), h * k * k * 0.3f + h * k * 0.7f, 8f * MathF.Cos(i * 1.7f + t * 0.7f));
            float w = 9f + 5f * MathF.Sin(k * 3f) + 5f * a;
            b.Add(PK.Smoke, p, w, new(0.85f, 0.7f, 0.6f), 0.95f, i * 1.3f + t * 0.3f, i % 3, a * 0.7f, R(sd, i, 9));
            if (t < 4f) b.Add(PK.Fire, p, w * 0.85f, Vector3.One, 0.7f * MathF.Max(0f, 1f - t / 4f), i, 3 + i % 4, Math.Clamp(t / 4f + k * 0.15f, 0f, 1f), R(sd, i, 10));
        }
        // mushroom cap: a rolling torus of sprites on top of the stem
        float cr = 70f * Ease(t * 0.55f), top = h + 18f;
        for (int i = 0; i < 28; i++)
        {
            float th = i / 28f * MathF.Tau + 0.2f * t, roll = t * 0.8f + i * 0.4f;
            var p = c + new Vector3(MathF.Cos(th) * (cr + 14f * MathF.Cos(roll)), top + 14f * MathF.Sin(roll) + 6f, MathF.Sin(th) * (cr + 14f * MathF.Cos(roll)));
            float a = Math.Clamp(t / 7.5f, 0f, 1f);
            b.Add(PK.Smoke, p, 18f + 6f * R(sd, i, 11), FlameTint(a), 0.9f, i * 0.7f, i % 3, a * 0.6f, R(sd, i, 12));
            if (t < 3.6f) b.Add(PK.Fire, p, 15f, Vector3.One, 0.7f * (1f - t / 3.6f), i, 3 + i % 4, Math.Clamp(t / 3.6f, 0f, 1f) * 0.8f, R(sd, i, 13));
        }
        b.Add(PK.Haze, c + new Vector3(0, top, 0), 160f, Vector3.One, 0.3f, 0f, 15, Math.Clamp(t / 4f, 0f, 1f));
        // base surge / Wilson cloud hugging the water
        for (int i = 0; i < 30; i++)
        {
            float rr = 175f * Ease(t * 0.7f) * (0.5f + 0.5f * R(sd, i, 14)); float a = Math.Clamp(t / 6f, 0f, 1f);
            b.Add(PK.Foam, c + Ring(sd, i, 0f, 15) * rr + new Vector3(0, 3f, 0), 12f + 6f * R(sd, i, 16), new(1f, 0.95f, 0.9f), 0.7f * (1f - a * 0.8f), R(sd, i, 17) * MathF.Tau, i % 3, a, R(sd, i, 18));
        }
        // water columns thrown up by the shock
        if (t < 5f)
            for (int i = 0; i < 10; i++)
            {
                float rr = 100f * Ease(t * 0.5f) * (0.3f + 0.8f * R(sd, i, 19)); var cp = c + Ring(sd, i, 0f, 20) * rr;
                float hh = (22f + 24f * R(sd, i, 21)) * MathF.Sin(Math.Clamp(t / 5f * 1.1f, 0f, 1f) * MathF.PI);
                for (int j = 0; j < 4; j++) b.Add(PK.Column, cp + new Vector3(0, hh * (j + 0.5f) / 4f, 0), 8f - j, Vector3.One, 1f, MathF.PI / 2f, 15, t / 5f, R(sd, i + j, 22));
            }
        // debris, sparks and embers
        for (int i = 0; i < 60; i++)
        {
            float dur = 1.6f + 3f * R(sd, i, 23), a = t / dur; if (a >= 1f) continue;
            var d = Vector3.Normalize(Ring(sd, i, 0.5f + 1.8f * R(sd, i, 24), 25)); var v = d * (25f + 90f * R(sd, i, 26));
            var p = c + new Vector3(0, 8f, 0) + v * t * 0.6f + new Vector3(0, -9f * t * t, 0);
            if (p.Y < 0f) continue;
            var vel = v * 0.6f + new Vector3(0, -18f * t, 0);
            if (i % 3 == 0) b.Add(PK.Spark, p, 3.4f, Vector3.One, 1f, b.ScreenAngle(vel), 7 + i % 2, a, 0f);
            else b.Add(PK.Ember, p, 1.6f, new(1f, 0.55f, 0.15f), 1f, 0f, 14, a, R(sd, i, 27));
        }
        b.Add(PK.Scorch, new Vector3(c.X, 0.06f, c.Z), 130f * Ease(t * 1.2f), Vector3.One, 0.7f, 0f, 12, Math.Clamp(t / e.Life, 0f, 1f));
    }

    static Vector3 FlameTint(float a) => Vector3.Lerp(new Vector3(1f, 0.55f, 0.3f), new Vector3(0.7f, 0.62f, 0.6f), Math.Clamp(a * 1.6f, 0f, 1f));

    // ───────────────────────── the cinematic ─────────────────────────
    static void MissileAt(IcbmRun run, float t, out Vector3 pos, out Vector3 dir, out float scale)
    {
        if (t < IcbmRun.Cut) { IcbmRun.SpaceMissile(t, out pos, out dir); scale = 1f; }
        else { run.DiveMissile(t, out pos, out dir); scale = 6f; }
    }

    public static void Cinematic(ParticleBatch b, IcbmRun run, in IcbmFrame f, float time)
    {
        float T = run.T; int sd = run.Seed;
        // ── silo bay: venting gas, sparks and a hot glow while the hatch opens ──
        if (T > 5.2f && T < 10.5f)
        {
            float k = f.BayGlow;
            var bay = new Vector3(0, -3.5f, 0);
            b.Add(PK.Flash, bay, 11f + 2f * MathF.Sin(time * 14f), new(1f, 0.18f, 0.08f), 0.8f * k, time, 9, 0.3f);
            b.Add(PK.Flash, bay, 7f, new(1f, 0.6f, 0.3f), 0.7f * k, -time, 14, 0.2f);
            for (int i = 0; i < 18; i++)
            {
                float a = ((T - 5.4f) * 0.55f + i / 18f) % 1f; if (T < 5.4f) continue;
                var d = Ring(sd, i, -0.2f - 0.5f * R(sd, i, 30), 31);
                b.Add(PK.Smoke, bay + d * (2f + 14f * a * (0.5f + R(sd, i, 32))), 1.6f + 6f * a, new(0.95f, 0.9f, 0.9f), 0.5f * (1f - a) * Math.Clamp((T - 6.2f) * 1.5f, 0f, 1f), R(sd, i, 33) * 6f, i % 3, a, 0f);
            }
            for (int i = 0; i < 24; i++)
            {
                float a = ((T - 5.6f) * 0.9f + i / 24f) % 1f; if (T < 5.6f) continue;
                var d = Vector3.Normalize(Ring(sd, i, -0.9f - R(sd, i, 34), 35));
                var p = bay + d * (3f + 24f * a * (0.4f + R(sd, i, 36)));
                b.Add(PK.Spark, p, 0.5f, new(1f, 0.8f, 0.5f), 1f - a, b.ScreenAngle(d), 7 + i % 2, a, 0f);
            }
        }
        // ── exhaust trail, drawn along the missile's own history ──
        if (T >= IcbmRun.Ignition)
        {
            int n = 44; float span = T < IcbmRun.Cut ? 2.4f : 3.2f;
            for (int k = 0; k < n; k++)
            {
                float a = k / (float)n, ta = T - a * span; if (ta < IcbmRun.Ignition) continue;
                MissileAt(run, ta, out var mp, out var md, out var sc);
                var tail = mp - md * 5.5f * sc;
                float big = (1f - a) * 1f;
                var jit = Ring(sd, k, 0f, 40) * (0.6f * sc * a);
                bool dive = ta >= IcbmRun.Cut;
                b.Add(PK.Fire, tail + jit, (1.6f + 2.2f * a) * sc * (dive ? 1.6f : 1f), new Vector3(1f, 0.7f, 0.45f), big * 0.6f, time * 2f + k, 3 + k % 4, Math.Clamp(a * 0.9f, 0f, 1f), R(sd, k, 41));
                if (k % 4 == 0) b.Add(PK.Haze, tail + jit, (4f + 6f * a) * sc, Vector3.One, 0.25f * big, 0f, 15, a);
                if (k % 3 == 0 && (ta > IcbmRun.Boost || dive)) b.Add(PK.Smoke, tail + jit * 2f, (4f + 9f * a) * sc, new(0.9f, 0.85f, 0.8f), 0.55f * big, k, k % 3, a, 0f);
            }
        }
        // ── engine core ──
        if (f.MissileVisible && f.Thrust > 0.01f)
        {
            var tail = f.MissilePos - f.MissileDir * 5.6f * f.MissileScale;
            float fl = 0.85f + 0.15f * MathF.Sin(time * 53f);
            b.Add(PK.Flash, tail, 6f * f.Thrust * fl * f.MissileScale * 0.6f, new(1f, 0.75f, 0.4f), 0.7f, time, 9, 0.2f);
            b.Add(PK.Flash, tail - f.MissileDir * 4f, 10f * f.Thrust * fl * f.MissileScale * 0.6f, new(1f, 0.4f, 0.15f), 0.4f, -time, 14, 0.2f);
            b.Add(PK.Fire, tail, 3f * f.Thrust * f.MissileScale, Vector3.One, 0.8f, time * 4f, 5, 0.08f, 0.2f);
            b.Add(PK.Fire, tail - f.MissileDir * 4f * f.MissileScale, 2.5f * f.Thrust * f.MissileScale, Vector3.One, 0.6f, time * 6f, 6, 0.2f, 0.6f);
        }
        // ── reentry plasma wrapped around the nose ──
        if (f.Plasma > 0.02f && f.MissileVisible)
        {
            for (int i = 0; i < 14; i++)
            {
                float a = ((time * 3.5f) + i / 14f) % 1f; var d = Ring(sd, i, 0f, 50);
                var side = Vector3.Normalize(Vector3.Cross(f.MissileDir, Vector3.UnitY) + new Vector3(0.001f)); var up = Vector3.Cross(side, f.MissileDir);
                var p = f.MissilePos + f.MissileDir * (4f * f.MissileScale) + (side * d.X + up * d.Z) * (2.2f * f.MissileScale) - f.MissileDir * (a * 14f * f.MissileScale);
                b.Add(PK.Fire, p, 2.5f * f.MissileScale * f.Plasma, new(1f, 0.55f, 0.35f), 0.7f * f.Plasma * (1f - a), i + time, 3 + i % 4, a * 0.6f, R(sd, i, 51));
            }
            b.Add(PK.Flash, f.MissilePos + f.MissileDir * 5f * f.MissileScale, 8f * f.Plasma * f.MissileScale * 0.5f, new(1f, 0.9f, 0.7f), 0.5f * f.Plasma, time, 9, 0.2f);
        }
        // ── dust motes / debris streaming past the camera during the boost, selling the speed ──
        if (f.Space && T >= IcbmRun.Ignition && T < IcbmRun.Cut)
            for (int i = 0; i < 40; i++)
            {
                float a = (time * (0.8f + R(sd, i, 60)) + R(sd, i, 61)) % 1f;
                var d = Ring(sd, i, (R(sd, i, 62) - 0.5f) * 1.6f, 63) * (6f + 28f * R(sd, i, 64));
                var p = f.MissilePos + d - f.MissileDir * (a * 90f - 30f);
                b.Add(PK.Spark, p, 0.45f + 0.5f * R(sd, i, 65), new(0.8f, 0.9f, 1f), 0.9f * MathF.Sin(a * MathF.PI), b.ScreenAngle(f.MissileDir), 7, a, 0f);
            }
        // ── terminal dive: pressure wave pushed ahead of the warhead over the sea ──
        if (!f.Space && f.MissileVisible)
        {
            var tg = new Vector3(run.Target.X, 0f, run.Target.Y);
            float u = Math.Clamp((T - IcbmRun.Cut) / (IcbmRun.ImpactT - IcbmRun.Cut), 0f, 1f);
            b.Add(PK.Ring, tg + new Vector3(0, 0.3f, 0), 18f + 60f * (1f - u), new(1f, 0.25f, 0.15f), 0.8f, 0f, 13, 1f - u);
        }
    }
}
