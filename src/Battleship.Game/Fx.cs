using System.Numerics;

namespace Battleship.Game;

/// <summary>Placeholder in-world visuals for projectiles and impacts (the full shader-heavy ultimates come in milestone 6).</summary>
public static class Fx
{
    /// <summary>True once the Tripo jet is loaded: the app draws it as a model instead of the boxy placeholder.</summary>
    public static bool PlaneHasModel, TorpedoHasModel, MissileHasModel;

    /// <summary>Projectile / aircraft bodies as placeholder meshes (until their Tripo models arrive) and all particle effects.</summary>
    /// <summary>Always-on identification outline: a pure-colour oval ribbon on the water hugging the hull (the particle sprites wash out to white, so this is real geometry).
    /// k is the thickness/brightness; the player gets a second pulsing ribbon.</summary>
    static void Aura(MeshBuilder m, Ship sh, float time, Vector3 col, float k)
    {
        m.Transform = Matrix4x4.Identity;
        float fx = MathF.Sin(sh.Heading), fz = MathF.Cos(sh.Heading), rx = fz, rz = -fx;
        float a0 = sh.Length * 0.62f, b0 = MathF.Max(sh.Beam * 1.1f, sh.Length * 0.17f);
        void Ribbon(float grow, float width, float y, Vector3 c)
        {
            const int N = 40;
            for (int i = 0; i < N; i++)
            {
                float t0 = i * MathF.Tau / N, t1 = (i + 1) * MathF.Tau / N;
                Vector3 P(float t, float off) { float la = (a0 + grow + off) * MathF.Cos(t), lb = (b0 + grow + off) * MathF.Sin(t); return new(sh.Pos.X + fx * la + rx * lb, y, sh.Pos.Y + fz * la + rz * lb); }
                m.Quad(P(t0, 0), P(t1, 0), P(t1, width), P(t0, width), c);
            }
        }
        float pulse = 0.5f + 0.5f * MathF.Sin(time * 3.2f + sh.Pos.X);
        Ribbon(0f, 1.7f * k, 0.32f, col * 1.35f);
        if (k >= 1f) Ribbon(1.5f + 0.8f * pulse, 0.55f, 0.3f, col * 0.9f);
    }

    public static void Build(MeshBuilder m, World w, float time, ParticleBatch parts)
    {
        foreach (var e in w.Effects) { if (e.Kind == FxKind.Explosion) Emitters.Explosion(parts, e); else if (e.Kind == FxKind.Nuke) IcbmFx.Nuke(parts, e); else Emitters.Splash(parts, e); }
        foreach (var p in w.Projectiles)
            switch (p.Kind) { case ProjKind.Missile: Emitters.MissileTrail(parts, p, time); break; case ProjKind.Torpedo: Emitters.TorpedoWake(parts, p, time); break; case ProjKind.Shell: Emitters.Shell(parts, p, time); break; case ProjKind.Bullet: Emitters.Bullet(parts, p); break; case ProjKind.Bomb: Emitters.Bomb(parts, p); break; }
        foreach (var sh in w.Ships)
        {
            Emitters.ShipWake(parts, sh, time); Emitters.ShipDamage(parts, sh, time);
            if (sh.Dead) continue;
            var at = new Vector3(sh.Pos.X, 1.6f, sh.Pos.Y);
            // identification auras: strong blue for the player's flagship, red for every enemy ship, green for allies
            if (ReferenceEquals(sh, w.Player)) Aura(m, sh, time, new Vector3(0f, 0.35f, 1f), 1f);
            else if (sh.Team == Team.Enemy) Aura(m, sh, time, new Vector3(1f, 0.02f, 0.02f), 0.7f);
            else if (sh.Team == Team.Ally) Aura(m, sh, time, new Vector3(0.05f, 0.9f, 0.2f), 0.7f);
            if (sh.Shield > 0) { parts.Add(PK.Flash, at, sh.Length * (1.3f + 0.05f * MathF.Sin(time * 5f)), new(0.4f, 0.85f, 1f), 0.28f + sh.ShieldFlash, time, 9, 0.3f); parts.Add(PK.Haze, at, sh.Length * 1.1f, new(0.5f, 0.9f, 1f), 0.25f, 0f, 15, 0.3f); }
            if (sh.ArmorTime > 0f) for (int i = 0; i < 4; i++) { float ang = time * 1.6f + i * 1.5708f; parts.Add(PK.Ember, at + new Vector3(MathF.Sin(ang), 0.2f * MathF.Sin(ang * 2f), MathF.Cos(ang)) * sh.Length * 0.55f, 0.35f, new(0.75f, 0.5f, 1f), 1f, 0f, 14, i / 4f); }
        }
        foreach (var cr in w.Crates)
        {
            Emitters.CrateGlow(parts, cr, time);
            float bob = MathF.Sin(time * 2f + cr.Pos.X) * 0.2f; var col = Emitters.CrateColor(cr.Kind); float k = cr.Treasure ? 1.5f : 1f;
            m.Transform = Matrix4x4.CreateRotationY(time * 1.1f + cr.Pos.X) * Matrix4x4.CreateTranslation(cr.Pos.X, 0.6f * k + bob, cr.Pos.Y);
            m.Box(Vector3.Zero, new(1.8f * k, 1.2f * k, 1.8f * k), col * 0.8f);
            m.Box(new(0, 0.62f * k, 0), new(1.9f * k, 0.14f, 0.5f * k), new(1f, 1f, 1f)); m.Box(new(0, 0.62f * k, 0), new(0.5f * k, 0.14f, 1.9f * k), new(1f, 1f, 1f));
        }
        m.Transform = Matrix4x4.Identity;
        if (w.Plane is { } pl0) Emitters.PlaneTrail(parts, pl0);
        foreach (var p in w.Projectiles)
        {
            var d = p.Dir; float yaw = MathF.Atan2(d.X, d.Z);
            m.Transform = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(p.Pos);
            switch (p.Kind)
            {
                case ProjKind.Shell:
                    m.Octa(Vector3.Zero, 0.35f, new(1f, 0.85f, 0.4f));
                    break;
                case ProjKind.Torpedo:
                    if (TorpedoHasModel) break;
                    m.Box(Vector3.Zero, new(0.5f, 0.45f, 2.6f), new(0.85f, 0.95f, 1f));
                    m.Box(new(0, 0, -1.9f), new(0.8f, 0.2f, 0.6f), new(1f, 1f, 1f));
                    break;
                case ProjKind.Bomb:
                    m.Octa(Vector3.Zero, 0.55f, new(0.12f, 0.13f, 0.16f)); m.Box(new(0, 0, 0.9f), new(0.9f, 0.1f, 0.5f), new(0.9f, 0.5f, 0.2f));
                    break;
                case ProjKind.Bullet:
                    m.Box(Vector3.Zero, new(0.12f, 0.12f, 2.4f), new(1f, 0.95f, 0.5f));
                    break;
                case ProjKind.Missile:
                    if (MissileHasModel) break;
                    m.Box(Vector3.Zero, new(0.4f, 0.4f, 2.2f), new(0.9f, 0.9f, 0.95f));
                    m.Box(new(0, 0, 1.2f), new(0.3f, 0.3f, 0.5f), new(0.9f, 0.3f, 0.25f));
                    break;
            }
        }
        if (w.Plane is { } a && !PlaneHasModel)
        {
            m.Transform = Matrix4x4.CreateRotationZ(a.Roll) * Matrix4x4.CreateRotationY(a.Heading) * Matrix4x4.CreateTranslation(a.Pos);
            var acc = ShipModels.Accent(a.Team); var body = new Vector3(0.82f, 0.85f, 0.9f);
            m.Box(Vector3.Zero, new(0.9f, 0.85f, 5.6f), body);
            m.Box(new(0, 0.55f, 0.6f), new(0.55f, 0.35f, 1.4f), new(0.2f, 0.35f, 0.5f));          // canopy
            m.Box(new(0, 0, 0.1f), new(8.4f, 0.16f, 1.7f), body * 0.92f);                          // wings
            m.Box(new(-3.9f, 0.1f, 0.1f), new(0.7f, 0.2f, 1.7f), acc); m.Box(new(3.9f, 0.1f, 0.1f), new(0.7f, 0.2f, 1.7f), acc);   // wing tips
            m.Box(new(0, 0.1f, -2.6f), new(3.2f, 0.12f, 1.0f), body * 0.9f);                       // tailplane
            m.Box(new(0, 0.7f, -2.6f), new(0.14f, 1.3f, 1.0f), acc);                                // fin
            m.Box(new(0, 0, 2.95f), new(0.5f, 0.5f, 0.4f), new(0.2f, 0.2f, 0.24f));               // engine cowl
            float spin = time * 90f; m.Transform = Matrix4x4.CreateRotationZ(spin) * Matrix4x4.CreateTranslation(0, 0, 3.2f) * Matrix4x4.CreateRotationZ(a.Roll) * Matrix4x4.CreateRotationY(a.Heading) * Matrix4x4.CreateTranslation(a.Pos);
            m.Box(Vector3.Zero, new(2.6f, 0.12f, 0.05f), new(0.1f, 0.1f, 0.12f));
        }
        m.Transform = Matrix4x4.Identity;
    }
}
