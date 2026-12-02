using System.Numerics;

namespace Battleship.Game;

public enum Team { Player, Ally, Enemy }

public sealed class Ship
{
    public Vector2 Pos;
    public float Heading;          // radians, 0 = +Z (south on screen)
    public float Speed;
    public float Length = 14f, Beam = 3.2f;
    public Team Team;
    public bool Flagship;
    public float Hp = 100f, MaxHp = 100f;
    public float Bob;
    public bool Dead;
    /// <summary>Last blow was a player missile (counts toward the ICBM unlock).</summary>
    public bool KilledByMissile;
    public float Sink;             // 0..1 once dead
    public float Flash;            // hit flash timer
    public float MaxSpeed = 10f;
    public float AiFireTimer, AiSide = 1f;
    public Loadout Loadout = new();
    /// <summary>Equipped munitions (player/allies); enemies use EnemyStyle for the look only.</summary>
    public WeaponDef? Torp, Miss, Air; public int EnemyStyle;
    public float DmgMul = 1f;     // outgoing damage multiplier (enemy level scaling)
    public int Shield;            // anti-missile charges
    public float ArmorTime, ShieldFlash;   // -30% damage window, shield hit flash
    public bool Scored; public int Bounty = 100;
    /// <summary>Damaged ships slow down (down to 55% at 0 HP).</summary>
    public float SpeedFactor => 0.55f + 0.45f * Math.Clamp(Hp / MathF.Max(MaxHp, 1f), 0f, 1f);

    public Vector2 Forward => new(MathF.Sin(Heading), MathF.Cos(Heading));
}

public static class ShipModels
{
    static readonly Vector3 Hull = new(0.30f, 0.34f, 0.40f), Deck = new(0.55f, 0.50f, 0.42f), Super = new(0.78f, 0.80f, 0.84f), Dark = new(0.18f, 0.20f, 0.24f);

    public static Vector3 Accent(Team t) => t switch { Team.Player => new(0.15f, 0.65f, 0.95f), Team.Ally => new(0.25f, 0.85f, 0.55f), _ => new(0.95f, 0.25f, 0.28f) };

    /// <summary>Procedural placeholder warship (replaced by Tripo GLBs later). Ship points toward +Z in local space.</summary>
    public static void Build(MeshBuilder m, Ship s, float time)
    {
        float L = s.Length, B = s.Beam;
        float bob = MathF.Sin(time * 1.3f + s.Bob) * 0.08f;
        float roll = MathF.Sin(time * 0.9f + s.Bob * 2f) * 0.03f;
        m.Tint = new Vector3(0.55f, 0.5f, 0.45f) * MathF.Min(1f, s.Flash * 6f);
        m.Transform = Matrix4x4.CreateRotationX(-s.Sink * 0.35f) * Matrix4x4.CreateRotationZ(roll + s.Sink * 0.7f) * Matrix4x4.CreateRotationY(s.Heading) * Matrix4x4.CreateTranslation(s.Pos.X, bob - s.Sink * 5f, s.Pos.Y);
        float hl = L * 0.5f, hb = B * 0.5f;
        var accent = Accent(s.Team);
        var hullPoly = new List<Vector2>
        {
            new(-hb, -hl), new(hb, -hl), new(hb * 1.05f, hl * 0.25f), new(hb * 0.55f, hl * 0.8f), new(0, hl), new(-hb * 0.55f, hl * 0.8f), new(-hb * 1.05f, hl * 0.25f)
        };
        // Wind to CCW seen from +Y: our polygon is (x,z); reverse so top faces up.
        hullPoly.Reverse();
        m.Prism(hullPoly, -0.5f, 0.9f, Hull, Deck);
        // Team stripe on deck
        m.Box(new(0, 0.93f, -hl * 0.3f), new(B * 0.35f, 0.04f, L * 0.35f), accent);
        float sc = L / 14f;
        // Superstructure
        m.Box(new(0, 1.6f * sc, -hl * 0.1f), new(B * 0.55f, 1.4f * sc, L * 0.22f), Super);
        m.Box(new(0, 2.7f * sc, -hl * 0.1f), new(B * 0.38f, 0.9f * sc, L * 0.12f), Super * 0.92f);
        m.Box(new(0, 3.35f * sc, -hl * 0.1f), new(B * 0.5f, 0.18f * sc, L * 0.14f), accent);
        // Funnel
        m.Cylinder(new(0, 1.9f * sc, -hl * 0.45f), B * 0.16f, 1.3f * sc, Dark);
        // Turrets (fore & aft)
        foreach (float z in new[] { hl * 0.45f, hl * 0.68f, -hl * 0.78f })
        {
            m.Cylinder(new(0, 0.9f, z), B * 0.26f, 0.35f * sc, Dark);
            m.Box(new(0, 1.35f * sc, z + 0.7f * sc), new(0.22f * sc, 0.2f * sc, 1.6f * sc), Dark * 1.4f);
        }
        if (s.Flagship) m.Box(new(0, 3.9f * sc, -hl * 0.1f), new(0.12f, 0.9f * sc, 0.12f), accent);
        m.Transform = Matrix4x4.Identity; m.Tint = Vector3.Zero;
    }

    public static void Wake(MeshBuilder m, Ship s, float time) { }
}
