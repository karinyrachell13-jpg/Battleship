using System.Numerics;

namespace Battleship.Game;

/// <summary>One evaluated instant of the intercontinental-missile cinematic (camera, models, shader parameters).</summary>
public struct IcbmFrame
{
    /// <summary>True while the camera is in orbit (space scene); false once it is back over the sea.</summary>
    public bool Space;
    public Vector3 CamPos, CamLook; public float Fov, Roll, Shake;
    public bool MissileVisible; public Vector3 MissilePos, MissileDir; public float MissileScale, Heat;
    public Vector3 SatPos; public float SatYaw;
    public float Thrust, Plasma, Flash, BayGlow, Letterbox, Wipe, Reticle, Shock, Speed;
    public float AltitudeKm, Mach; public string Phase;
}

/// <summary>
/// Director of the ICBM strike: orbit establishing shot, silo-bay cold launch, boost, re-entry, a cut to the sea and the terminal dive.
/// Everything is a pure function of the run time, so the camera and every particle can be re-evaluated at any past instant.
/// </summary>
public sealed class IcbmRun
{
    public const float Ignition = 8.2f, Boost = 13.5f, Cut = 15f, ImpactT = 17f, Total = 21.5f;
    public const float SpaceR = 1000f;
    public static readonly Vector3 EarthC = new(0, -1060f, 0);
    public static readonly Vector3 Sun = Vector3.Normalize(new(-0.5f, 0.55f, 0.45f));
    static readonly Vector3 P0 = new(0, -19f, 0), P1 = new(14f, -52f, 4f), P2 = new(130f, -64f, 80f), P3 = new(215f, -82.6f, 136.9f);

    public float T; public bool Impacted, Done;
    /// <summary>Where the warhead lands (sea plane x,z); tracks the enemy flagship until the strike.</summary>
    public Vector2 Target;
    public readonly int Seed = Random.Shared.Next(1, int.MaxValue);
    /// <summary>Debug / test speed multiplier.</summary>
    public float Speed = 1f;

    static float S(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }
    static Vector3 Bez(float u) { float v = 1 - u; return v * v * v * P0 + 3 * v * v * u * P1 + 3 * v * u * u * P2 + u * u * u * P3; }
    static Vector3 BezD(float u) { float v = 1 - u; return 3 * v * v * (P1 - P0) + 6 * v * u * (P2 - P1) + 3 * u * u * (P3 - P2); }

    /// <summary>Missile centre and direction (space coordinates) at time t, ignoring the sea-level stage.</summary>
    public static void SpaceMissile(float t, out Vector3 pos, out Vector3 dir)
    {
        if (t < Ignition)
        {
            float k = Math.Clamp((t - 6.4f) / 1.8f, 0f, 1f);
            pos = new Vector3(0, -1f - 18f * k * k, 0); dir = -Vector3.UnitY; return;
        }
        if (t < Boost)
        {
            float tau = (t - Ignition) / (Boost - Ignition), u = MathF.Pow(tau, 1.7f);
            pos = Bez(u); dir = Vector3.Normalize(BezD(u)); return;
        }
        var d = Vector3.Normalize(BezD(1f)); float dt = t - Boost;
        d = Vector3.Normalize(d + new Vector3(0.03f, -0.22f, 0.03f) * dt);
        pos = P3 + d * (78f * dt + 20f * dt * dt) * 0.3f + new Vector3(0, -2.5f * dt, 0); dir = d;
    }

    /// <summary>Missile during the terminal dive over the sea (game coordinates).</summary>
    public void DiveMissile(float t, out Vector3 pos, out Vector3 dir)
    {
        float u = Math.Clamp((t - Cut) / (ImpactT - Cut), 0f, 1f);
        var tg = new Vector3(Target.X, 0f, Target.Y);
        Vector3 At(float x) => tg + new Vector3(55f, 330f, 40f) * (1f - x * x) * 1f;
        pos = At(u); dir = Vector3.Normalize(At(Math.Min(u + 0.01f, 1.02f)) - pos);
        if (u >= 1f) dir = Vector3.Normalize(new Vector3(-55f, -40f, -40f));
    }

    public IcbmFrame Frame(float t)
    {
        var f = new IcbmFrame { MissileScale = 1f, SatPos = Vector3.Zero, SatYaw = 0.35f + 0.012f * t, Phase = "" };
        if (t < Cut) FrameSpace(t, ref f); else FrameSea(t, ref f);
        float k = (t < Ignition ? 0f : t < Boost ? 1f : 0.8f);
        f.Letterbox = S(0.3f, 1.2f, t) * (1f - S(Total - 1.2f, Total, t));
        f.Speed = t >= Ignition && t < Cut ? S(Ignition, 11f, t) * (1f - S(14f, Cut, t) * 0.5f) : 0f;
        f.Mach = t < Ignition ? 0f : 4f + 24f * S(Ignition, Boost, t);
        if (t >= Cut) f.Mach = 28f;
        _ = k;
        return f;
    }

    void FrameSpace(float t, ref IcbmFrame f)
    {
        f.Space = true;
        SpaceMissile(t, out var mp, out var md);
        f.MissilePos = mp; f.MissileDir = md; f.MissileVisible = t >= 6.2f; f.MissileScale = 1f;
        float heat = t >= Boost ? S(Boost, Cut - 0.3f, t) * 0.9f : t >= Ignition ? 0.04f * S(Ignition, 9f, t) : 0f;
        f.Heat = heat;
        f.Thrust = t < Ignition ? 0f : (0.8f + 0.4f * S(Ignition, 9.5f, t)) * (t > Boost ? 1f - S(Boost, Cut - 0.4f, t) * 0.4f : 1f);
        f.Plasma = S(Boost - 0.3f, Boost + 0.9f, t) * (1f - S(Cut - 0.1f, Cut, t) * 0.0f);
        f.BayGlow = S(5.2f, 6.2f, t) * (1f - S(8.6f, 9.8f, t));
        f.Flash = MathF.Max(0f, 1f - MathF.Abs(t - Ignition) * 3.2f) * 0.9f;
        f.AltitudeKm = t < Ignition ? 408f : MathF.Max(0f, 408f - 396f * S(Ignition, Boost, t));
        f.Phase = t < 5.5f ? Loc.T("ORBITA  ENLACE SATELITAL") : t < Ignition ? Loc.T("COMPUERTA ABIERTA  LANZAMIENTO EN FRIO") : t < Boost ? Loc.T("IGNICION  ASCENSO BALISTICO") : Loc.T("REENTRADA");
        f.Reticle = S(Boost - 1f, Boost + 0.2f, t) * (1f - S(Cut - 0.6f, Cut, t));
        f.Wipe = S(14.15f, 14.9f, t);

        Vector3 Cam(Vector3 a, Vector3 b, float u) => Vector3.Lerp(a, b, u);
        if (t < Ignition)
        {
            // A+B: slow push-in on the satellite with Earth in the background, then settle under the bay
            float a = S(0f, 5.5f, t), b = S(5.5f, Ignition, t);
            var c0 = new Vector3(-118f, 20f, -165f); var c1 = new Vector3(-34f, 4f, -50f); var c2 = new Vector3(-22f, -14f, -26f);
            f.CamPos = Cam(Cam(c0, c1, a * a * (3 - 2 * a)), c2, b * b * (3 - 2 * b));
            f.CamLook = Vector3.Lerp(new Vector3(0, -6f, 0), new Vector3(0, -12f, 0), b);
            f.Fov = 42f - 8f * a - 4f * b; f.Roll = 0.05f * MathF.Sin(t * 0.5f) + 0.1f * (1f - a);
            f.Shake = 0.02f * S(6.2f, Ignition, t);
        }
        else if (t < Boost)
        {
            float tau = (t - Ignition) / (Boost - Ignition);
            SpaceMissile(t - 0.02f, out var mp2, out _);
            var dir = md; var side = Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitY) + new Vector3(0.001f));
            var up = Vector3.Cross(side, dir);
            float dist = 9f + 10f * S(0f, 0.7f, tau) - 4f * S(0.7f, 1f, tau), off = 15f * (1f - S(0f, 0.55f, tau)) + 8f + 2f * MathF.Sin(tau * 5f);
            f.CamPos = mp - dir * dist + side * off + up * (4f + 3f * tau);
            f.CamLook = mp + dir * (3f + 6f * tau);
            f.Fov = 30f + 44f * S(0.05f, 0.85f, tau); f.Roll = 0.35f * MathF.Sin(tau * 6.3f) * (1f - tau * 0.5f);
            f.Shake = 0.12f * (1f - S(0f, 0.4f, tau)) + 0.03f;
        }
        else
        {
            // re-entry: wide flyby that the clouds swallow
            float u = (t - Boost) / (Cut - Boost);
            SpaceMissile(Boost, out var anchor, out var ad);
            var side = Vector3.Normalize(Vector3.Cross(ad, Vector3.UnitY));
            f.CamPos = anchor + side * (-26f + 20f * u) + new Vector3(0, 22f - 12f * u, 0) - ad * (14f - 40f * u);
            f.CamLook = mp + md * 4f;
            f.Fov = 62f - 20f * u; f.Roll = -0.2f * (1f - u) + 0.15f * u; f.Shake = 0.08f + 0.2f * u;
            f.Flash = MathF.Max(f.Flash, S(14.7f, 15f, t) * 0.6f);
        }
    }

    void FrameSea(float t, ref IcbmFrame f)
    {
        f.Space = false;
        DiveMissile(t, out var mp, out var md);
        var tg = new Vector3(Target.X, 0f, Target.Y);
        f.MissilePos = mp; f.MissileDir = md; f.MissileVisible = !Impacted && t < ImpactT; f.MissileScale = 6f;
        f.Heat = 0.95f; f.Plasma = 0.7f * (1f - S(15f, 15.6f, t)); f.Thrust = 0.0f;
        f.AltitudeKm = MathF.Max(0f, 11f * (1f - (t - Cut) / (ImpactT - Cut))); f.Phase = t < ImpactT ? Loc.T("FASE TERMINAL  OBJETIVO FIJADO") : Loc.T("IMPACTO CONFIRMADO");
        f.Mach = t < ImpactT ? 28f : 0f;
        var camBase = tg + new Vector3(70f, 34f, 56f);
        if (t < ImpactT)
        {
            float u = (t - Cut) / (ImpactT - Cut);
            f.CamPos = camBase;
            f.CamLook = tg + new Vector3(0, 4f + 52f * (1f - S(0.25f, 0.97f, u)), 0);
            f.Fov = 62f - 24f * S(0.2f, 1f, u); f.Roll = 0.1f * (1f - u);
            f.Reticle = S(0.0f, 0.2f, u); f.Wipe = 1f - S(15f, 15.7f, t);
            f.Flash = S(0.93f, 1f, u) * 0.8f; f.Shake = 0.02f + 0.04f * S(0.5f, 1f, u);
        }
        else
        {
            float u = (t - ImpactT) / (Total - ImpactT);
            float pull = S(0f, 0.38f, u);
            f.CamPos = tg + new Vector3(38f, 7f, 30f) * (1f + 2.4f * pull) + new Vector3(0, 80f * pull, 0);
            f.CamLook = tg + new Vector3(0, 12f + 40f * pull, 0);
            f.Fov = 40f + 14f * pull; f.Roll = -0.04f * pull;
            f.Shake = 0.55f * MathF.Exp(-(t - ImpactT) * 2.4f);
            f.Flash = MathF.Max(0f, 1f - (t - ImpactT) * 3.5f) * 0.8f; f.Shock = Math.Clamp((t - ImpactT) / 3.2f, 0f, 1f);
            f.Reticle = 0f;
        }
    }
}
