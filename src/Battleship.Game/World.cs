using System.Numerics;

namespace Battleship.Game;

public enum ProjKind { Shell, Torpedo, Missile, Bomb, Bullet }
public enum FxKind { Explosion, Splash, Nuke }

public sealed class Projectile
{
    public ProjKind Kind; public Vector3 Pos, Vel, Start, Land; public Team Team; public Ship Owner = null!; public Ship? Target;
    public float Age, Life, Flight, Damage; public bool Dead; public int Style;
    public Vector3 Dir => Vel.LengthSquared() > 1e-4f ? Vector3.Normalize(Vel) : Vector3.UnitZ;
}

/// <summary>Pickup. Kinds: 0 repair (full HP + fleet restored), 1 anti-missile shield, 2 armour (-30% damage), 3 ammo, 4 cash. Treasures are scattered over the map and never expire.</summary>
public sealed class Crate { public Vector2 Pos; public int Kind; public float Age; public bool Treasure; }
public sealed class Effect { public FxKind Kind; public Vector3 Pos; public float Age, Life, Size; public int Seed = Random.Shared.Next(1, int.MaxValue); }

/// <summary>Combat simulation: fixed 60 Hz step, deterministic given the seed.</summary>
public sealed class World
{
    public readonly List<Ship> Ships = new();
    public readonly List<Projectile> Projectiles = new();
    public readonly List<Effect> Effects = new();
    public Ship Player = null!;
    public Ship? EnemyFlagship;
    public Aircraft? Plane;
    public Vector2 PlaneStick; public bool PlaneGun;
    public bool Victory, Defeat;
    public int Level = 1;
    public int MaxWaves => Level + 1;
    public int MoneyEarned, PendingMoney;
    public const float ArmorFactor = 0.7f, ArmorSeconds = 25f;
    /// <summary>Enemy missiles home and cannot be dodged, so they hit softer than the player's (balance sim: they were ~60% of all damage taken).</summary>
    public const float EnemyMissileDamage = 12f;
    public int Wave = 1, Score, Kills, PickupCount;
    public float WaveTimer, BannerTime; public bool WaveClearing; public string Banner = "";
    public readonly List<Crate> Crates = new();
    // ---- intercontinental missile ----
    public const int AuthNeeded = 5, KillsNeeded = 10;
    public const float IcbmRadius = 170f;
    public int Auths, MissileKills, IcbmLaunches;
    public IcbmRun? Icbm;
    public bool IcbmActive => Icbm != null && !Icbm.Done;
    public bool IcbmReady => Auths >= AuthNeeded || MissileKills >= KillsNeeded;
    /// <summary>0..1 charge of the launch button (best of the two unlock routes).</summary>
    public float IcbmCharge => MathF.Min(1f, MathF.Max(Auths / (float)AuthNeeded, MissileKills / (float)KillsNeeded));
    /// <summary>Starts the strike. <paramref name="force"/> is the test button: no authorisations needed or spent.</summary>
    public bool LaunchIcbm(bool force)
    {
        if (IcbmActive || Player.Dead || Victory || Defeat) return false;
        if (!force) { if (!IcbmReady) return false; if (Auths >= AuthNeeded) Auths -= AuthNeeded; else MissileKills -= KillsNeeded; }
        var tg = EnemyFlagship is { Dead: false } ? EnemyFlagship.Pos : Nearest(Player, 400f)?.Pos ?? Player.Pos + new Vector2(0, 90f);
        Icbm = new IcbmRun { Target = tg }; IcbmLaunches++;
        Banner = Loc.T("MISIL INTERCONTINENTAL"); BannerTime = 2f;
        return true;
    }
    public float Time;
    public readonly Random Rng;
    const float Step = 1f / 60f; float acc;

    public World(int seed = 1) { Rng = new Random(seed); }

    /// <summary>Money earned since the last call (the app banks it into the profile).</summary>
    public int TakeMoney() { int m = PendingMoney; PendingMoney = 0; return m; }
    void Earn(int m) { MoneyEarned += m; PendingMoney += m; }

    public static World CreateDefault(int seed = 1, int level = 1, WeaponDef? torp = null, WeaponDef? missile = null, WeaponDef? air = null)
    {
        var w = new World(seed) { Level = Math.Clamp(level, 1, Profile.Levels) };
        var p = new Ship { Pos = new(0, 0), Team = Team.Player, Flagship = true, Length = 18f, Beam = 4f, Hp = 300, MaxHp = 300, MaxSpeed = 12f };
        p.Hp = p.MaxHp = 300f + 40f * (w.Level - 1);
        p.Torp = torp ?? Profile.Weapon(WeaponKind.Torpedo); p.Miss = missile ?? Profile.Weapon(WeaponKind.Missile); p.Air = air ?? Profile.Weapon(WeaponKind.Aircraft);
        p.Loadout.Apply(p.Torp, p.Miss, p.Air);
        w.Player = p; w.Ships.Add(p);
        w.SpawnAlly(new(-18, -8), 0.2f, 1.1f); w.SpawnAlly(new(19, -12), -0.1f, 2.3f);
        w.Wave = 0; w.SpawnWave();
        return w;
    }

    void SpawnAlly(Vector2 pos, float heading, float bob)
    {
        var a = new Ship { Pos = pos, Heading = heading, Team = Team.Ally, Bob = bob, Hp = 120, MaxHp = 120 };
        a.Loadout.Scale(2.0f); a.AiFireTimer = 2f + (float)Rng.NextDouble() * 3f; Ships.Add(a);
    }

    /// <summary>Treasure: repairs the flagship fully, heals the allies and replaces any that were sunk.</summary>
    void RestoreFleet()
    {
        Player.Hp = Player.MaxHp;
        int alive = 0;
        foreach (var s in Ships) if (s.Team == Team.Ally) { if (!s.Dead) { s.Hp = s.MaxHp; alive++; } }
        for (int k = alive; k < 2; k++) SpawnAlly(Player.Pos + new Vector2(k == 0 ? -22f : 22f, -14f), Player.Heading, k * 1.3f);
    }

    public static bool Hostile(Team a, Team b) => (a == Team.Enemy) != (b == Team.Enemy);

    public static bool HitTest(Ship s, Vector3 p, float margin)
    {
        var d = new Vector2(p.X - s.Pos.X, p.Z - s.Pos.Y);
        var f = s.Forward; var r = new Vector2(f.Y, -f.X);
        return MathF.Abs(Vector2.Dot(d, f)) < s.Length * 0.5f + margin && MathF.Abs(Vector2.Dot(d, r)) < s.Beam * 0.5f + margin;
    }

    public Ship? Nearest(Ship from, float maxRange)
    {
        Ship? best = null; float bd = maxRange;
        foreach (var s in Ships)
        {
            if (s.Dead || !Hostile(from.Team, s.Team)) continue;
            float d = Vector2.Distance(s.Pos, from.Pos) - (s.Flagship ? 12f : 0f);
            if (d < bd) { bd = d; best = s; }
        }
        return best;
    }

    public Ship? NearestTo(Vector2 pos, Team team, float maxRange)
    {
        Ship? best = null; float bd = maxRange;
        foreach (var s in Ships)
        {
            if (s.Dead || !Hostile(team, s.Team)) continue;
            float d = Vector2.Distance(s.Pos, pos);
            if (d < bd) { bd = d; best = s; }
        }
        return best;
    }

    // ---- aircraft -------------------------------------------------------------------------------------------
    public Aircraft? LaunchAircraft(Ship s)
    {
        if (Plane != null || s.Dead) return null;
        var f = s.Forward;
        var ad = s.Air; Plane = new Aircraft { Team = s.Team, Owner = s, Heading = s.Heading, Style = ad?.Style ?? 0, DmgMul = ad?.DamageMul ?? 1f, Bombs = ad?.Count ?? 6, Missiles = 4 + (ad?.Index ?? 0) / 4, Hp = 40f + 2f * (ad?.Index ?? 0), MaxHp = 40f + 2f * (ad?.Index ?? 0), Pos = new Vector3(s.Pos.X + f.X * s.Length * 0.1f, 2.4f, s.Pos.Y + f.Y * s.Length * 0.1f) };
        return Plane;
    }

    public void PlaneBomb()
    {
        var a = Plane; if (a == null || a.Dead || a.Bombs <= 0 || a.BombCd > 0) return;
        a.Bombs--; a.BombCd = 0.7f;
        Projectiles.Add(new Projectile { Kind = ProjKind.Bomb, Team = a.Team, Owner = a.Owner, Pos = a.Pos - new Vector3(0, 0.6f, 0), Vel = a.Forward * a.Speed * 0.9f, Damage = 42f * a.DmgMul, Life = 6f, Style = a.Style });
    }

    public void PlaneMissile()
    {
        var a = Plane; if (a == null || a.Dead || a.Missiles <= 0 || a.MissileCd > 0) return;
        a.Missiles--; a.MissileCd = 1.6f;
        var target = NearestTo(new Vector2(a.Pos.X, a.Pos.Z) + new Vector2(a.Forward.X, a.Forward.Z) * 25f, a.Team, 120f);
        var side = new Vector3(a.Forward.Z, 0, -a.Forward.X) * (a.Missiles % 2 == 0 ? 1.6f : -1.6f);
        Projectiles.Add(new Projectile { Kind = ProjKind.Missile, Team = a.Team, Owner = a.Owner, Target = target, Pos = a.Pos + side - new Vector3(0, 0.3f, 0), Vel = a.Forward * (a.Speed + 6f), Life = 6f, Damage = 34f * a.DmgMul, Age = 0.45f, Style = a.Style });
    }

    void TickPlane(float dt)
    {
        var a = Plane!;
        a.Age += dt; a.BombCd = MathF.Max(0, a.BombCd - dt); a.MissileCd = MathF.Max(0, a.MissileCd - dt); a.GunCd = MathF.Max(0, a.GunCd - dt);
        if (a.Dead)
        {
            a.DeadTimer += dt; a.Pos.Y -= (6f + a.DeadTimer * 20f) * dt; a.Roll += 6f * dt; a.Pos += a.Forward * a.Speed * 0.6f * dt;
            if (a.Pos.Y <= 0f) { Boom(a.Pos with { Y = 1f }, 5f); Effects.Add(new Effect { Kind = FxKind.Splash, Pos = a.Pos with { Y = 0 }, Life = 2.2f, Size = 5f }); Plane = null; }
            return;
        }
        a.TimeLeft -= dt;
        float mag = PlaneStick.Length(), bank = 0f;
        if (mag > 0.12f)
        {
            float diff = WrapPi(MathF.Atan2(PlaneStick.X, -PlaneStick.Y) - a.Heading);
            a.Heading += Math.Clamp(diff, -1.9f * dt, 1.9f * dt);
            bank = Math.Clamp(diff * 1.1f, -0.9f, 0.9f);
        }
        a.Roll += (bank - a.Roll) * MathF.Min(1f, 6f * dt);
        a.Pos += a.Forward * a.Speed * dt;
        a.Pos.Y += (14f - a.Pos.Y) * MathF.Min(1f, 1.6f * dt);
        a.AddTrail(a.Pos - a.Forward * 2f, dt);
        if (PlaneGun && a.GunCd <= 0)
        {
            a.GunCd = 0.07f;
            var side = new Vector3(a.Forward.Z, 0, -a.Forward.X);
            foreach (float o in new[] { -1.3f, 1.3f })
            {
                var spread = new Vector3((float)(Rng.NextDouble() - 0.5), (float)(Rng.NextDouble() - 0.5) * 0.4f - 0.14f, (float)(Rng.NextDouble() - 0.5)) * 0.06f;
                Projectiles.Add(new Projectile { Kind = ProjKind.Bullet, Team = a.Team, Owner = a.Owner, Pos = a.Pos + side * o + a.Forward * 2f, Vel = (a.Forward + spread) * 110f, Life = 0.9f, Damage = 2.4f });
            }
        }
        foreach (var s in Ships)
        {
            if (s.Dead || !Hostile(a.Team, s.Team)) continue;
            if (Vector2.Distance(s.Pos, new Vector2(a.Pos.X, a.Pos.Z)) < 85f && Rng.NextDouble() < 0.5 * dt)
            {
                var off = new Vector3((float)(Rng.NextDouble() - 0.5), (float)(Rng.NextDouble() - 0.5), (float)(Rng.NextDouble() - 0.5)) * 7f;
                Effects.Add(new Effect { Kind = FxKind.Explosion, Pos = a.Pos + off, Life = 1.1f, Size = 1.8f });
                if (Rng.NextDouble() < 0.3) { a.Hp -= 3f; }
            }
        }
        if (a.Hp <= 0f) { a.Hp = 0; a.Dead = true; Boom(a.Pos, 3f); }
        else if (a.TimeLeft <= 0f) { Plane = null; Effects.Add(new Effect { Kind = FxKind.Explosion, Pos = a.Pos, Life = 0.9f, Size = 1.2f }); }
    }

    // ---- firing -------------------------------------------------------------------------------------------------
    /// <summary>Fires an ability. Returns the lead projectile (used by the player's chase camera) or null.</summary>
    public Projectile? Fire(Ship s, AbilityKind k)
    {
        var fwd = s.Forward; var muzzle = new Vector3(s.Pos.X + fwd.X * s.Length * 0.3f, 1.8f, s.Pos.Y + fwd.Y * s.Length * 0.3f);
        var target = Nearest(s, k == AbilityKind.Missile ? 140f : k == AbilityKind.Torpedo ? 120f : 95f);
        Projectile? lead = null;
        switch (k)
        {
            case AbilityKind.Cannon:
                for (int i = -1; i <= 1; i += 2)
                {
                    var side = new Vector3(fwd.Y, 0, -fwd.X) * (i * 1.1f);
                    var start = muzzle + side;
                    Vector3 aim = target != null ? new Vector3(target.Pos.X + target.Forward.X * target.Speed * 1.2f, 0, target.Pos.Y + target.Forward.Y * target.Speed * 1.2f)
                                                 : new Vector3(s.Pos.X + fwd.X * 60f, 0, s.Pos.Y + fwd.Y * 60f);
                    float dist = Vector2.Distance(new(aim.X, aim.Z), s.Pos);
                    aim += new Vector3((float)(Rng.NextDouble() - 0.5), 0, (float)(Rng.NextDouble() - 0.5)) * (2f + dist * 0.06f);
                    var pr = new Projectile { Kind = ProjKind.Shell, Team = s.Team, Owner = s, Start = start, Land = aim, Pos = start, Flight = Math.Clamp(dist / 55f, 0.6f, 2.6f), Damage = 16f };
                    Projectiles.Add(pr); lead ??= pr;
                }
                break;
            case AbilityKind.Torpedo:
                float baseAng = target != null ? MathF.Atan2(target.Pos.X - s.Pos.X, target.Pos.Y - s.Pos.Y) : s.Heading;
                int tn = s.Torp?.Count ?? 3;
                for (int i = 0; i < tn; i++)
                {
                    float a = baseAng + (i - (tn - 1) * 0.5f) * 0.14f;
                    var dir = new Vector3(MathF.Sin(a), 0, MathF.Cos(a));
                    var pr = new Projectile { Kind = ProjKind.Torpedo, Team = s.Team, Owner = s, Pos = new Vector3(s.Pos.X, -0.35f, s.Pos.Y) + dir * (s.Length * 0.4f), Vel = dir * 22f, Life = 8f, Damage = (s.Team == Team.Enemy ? 40f : 55f) * (s.Torp?.DamageMul ?? 1f) * s.DmgMul, Style = s.Torp?.Style ?? s.EnemyStyle };
                    Projectiles.Add(pr); if (i == tn / 2) lead = pr;
                }
                break;
            case AbilityKind.Missile:
                int mn = s.Miss?.Count ?? 2;
                for (int i = 0; i < mn; i++)
                {
                    var side = new Vector3(fwd.Y, 0, -fwd.X) * ((i - (mn - 1) * 0.5f) * 1.8f);
                    var dir = Vector3.Normalize(new Vector3(fwd.X, 1.4f, fwd.Y) + side * 0.4f);
                    var pr = new Projectile { Kind = ProjKind.Missile, Team = s.Team, Owner = s, Target = target, Pos = muzzle + side, Vel = dir * 12f, Life = 6.5f, Damage = (s.Team == Team.Enemy ? EnemyMissileDamage : 34f) * (s.Miss?.DamageMul ?? 1f) * s.DmgMul, Style = s.Miss?.Style ?? s.EnemyStyle };
                    Projectiles.Add(pr); lead ??= pr;
                }
                break;
        }
        return lead;
    }

    // ---- simulation ---------------------------------------------------------------------------------------------
    public void Update(float dt)
    {
        acc += dt; int n = 0;
        while (acc >= Step && n++ < 5) { acc -= Step; Tick(Step); }
    }

    void Tick(float dt)
    {
        Time += dt;
        foreach (var s in Ships) { s.Flash = MathF.Max(0, s.Flash - dt); s.ArmorTime = MathF.Max(0, s.ArmorTime - dt); s.ShieldFlash = MathF.Max(0, s.ShieldFlash - dt); s.Loadout.Tick(dt); if (s.Dead) s.Sink = MathF.Min(1f, s.Sink + dt / 4f); }
        foreach (var s in Ships) if (!s.Dead && s != Player) Ai(s, dt);
        foreach (var s in Ships) if (!s.Dead && s != Player) s.Pos += s.Forward * s.Speed * dt;
        Separate();
        if (Plane != null) TickPlane(dt);
        foreach (var p in Projectiles) TickProjectile(p, dt);
        if (Icbm != null) TickIcbm(dt);
        Projectiles.RemoveAll(p => p.Dead);
        foreach (var e in Effects) e.Age += dt;
        Effects.RemoveAll(e => e.Age >= e.Life);
        Ships.RemoveAll(s => s.Dead && s.Sink >= 1f && s != Player);
        TickCampaign(dt);
        if (!Defeat && !Victory)
        {
            if (Player.Dead) Defeat = true;
            else if (EnemyFlagship != null && EnemyFlagship.Dead)
            {
                if (Wave >= MaxWaves) { Victory = true; Score += 1000; Earn(400 * Level); Banner = Loc.T("VICTORIA"); BannerTime = 3f; }
                else if (!WaveClearing) { WaveClearing = true; WaveTimer = 4f; Banner = Loc.T("OLEADA SUPERADA"); BannerTime = 3f; }
            }
        }
    }

    // ---- campaign: scoring, crates, waves ----------------------------------------------------------------------
    void TickCampaign(float dt)
    {
        BannerTime = MathF.Max(0f, BannerTime - dt);
        foreach (var s in Ships)
        {
            if (!s.Dead || s.Scored) continue;
            s.Scored = true;
            if (s.Team != Team.Enemy) continue;
            Score += s.Bounty * Wave; Kills++; if (s.KilledByMissile) MissileKills++; Earn((int)(s.Bounty * (1f + 0.1f * (Level - 1))));
            if (s.Flagship || Rng.NextDouble() < 0.5) Crates.Add(new Crate { Pos = s.Pos, Kind = Rng.Next(3, 5) });
        }
        for (int i = Crates.Count - 1; i >= 0; i--)
        {
            var c = Crates[i]; c.Age += dt;
            if (!c.Treasure && c.Age > 30f) { Crates.RemoveAt(i); continue; }
            if (!Player.Dead && Vector2.Distance(c.Pos, Player.Pos) < 7f)
            {
                switch (c.Kind)
                {
                    case 0: RestoreFleet(); Banner = Loc.T("FLOTA REPARADA"); break;
                    case 1: Player.Shield++; Banner = Loc.T("ANTIMISILES"); break;
                    case 2: Player.ArmorTime = ArmorSeconds; Banner = Loc.T("BLINDAJE -30% DANO"); break;
                    case 3: Player.Loadout.ReadyAll(); Banner = Loc.T("MUNICION LISTA"); break;
                    case 5: Auths++; Banner = Auths >= AuthNeeded ? Loc.T("ICBM AUTORIZADO") : Loc.T("AUTORIZACION DE MISIL {0}/{1}", Auths, AuthNeeded); break;
                    default: Earn(120 * Level); Banner = $"+{120 * Level} $"; break;
                }
                BannerTime = 1.6f; PickupCount++; Score += 25; Crates.RemoveAt(i);
            }
        }
        if (WaveClearing && !Defeat) { WaveTimer -= dt; if (WaveTimer <= 0f) { WaveClearing = false; SpawnWave(); } }
    }

    void SpawnWave()
    {
        Wave++;
        Player.Hp = MathF.Min(Player.MaxHp, Player.Hp + 1.0f * Player.MaxHp); Player.Loadout.ReadyAll();
        float a = (float)Rng.NextDouble() * MathF.Tau, hard = 1f + 0.12f * (Wave - 1) + 0.15f * (Level - 1);
        float dmg = 1f + 0.035f * (Level - 1); int style = Math.Min(Armory.PerKind - 1, Level - 1);
        var dir = new Vector2(MathF.Sin(a), MathF.Cos(a)); var c = Player.Pos + dir * 115f;
        float face = MathF.Atan2(-dir.X, -dir.Y);
        var ef = new Ship { Pos = c, Heading = face, Team = Team.Enemy, Length = 28f, Beam = 6f, Flagship = true, Bob = 0.4f, Hp = 300 * hard, MaxHp = 300 * hard, MaxSpeed = 9f + MathF.Min(Wave + Level, 14) * 0.5f, Bounty = 500, DmgMul = dmg, EnemyStyle = style };
        EnemyFlagship = ef; Ships.Add(ef);
        int escorts = Math.Min(2 + (Wave + Level - 2) / 4, 4); var side = new Vector2(-dir.Y, dir.X);
        float eh = 120f * (1f + 0.07f * (Wave - 1) + 0.12f * (Level - 1));
        var group = new List<Ship> { ef };
        for (int i = 0; i < escorts; i++)
        {
            float off = (i - (escorts - 1) * 0.5f) * 26f;
            var e = new Ship { Pos = c + side * off - dir * 14f, Heading = face, Team = Team.Enemy, Bob = i * 1.3f, Hp = eh, MaxHp = eh, AiSide = i % 2 == 0 ? 1 : -1, Bounty = 100, DmgMul = dmg, EnemyStyle = style };
            Ships.Add(e); group.Add(e);
        }
        foreach (var s in group) { s.Loadout.Scale(2.0f / (1f + 0.08f * (Wave - 1) + 0.02f * (Level - 1))); s.AiFireTimer = 2f + (float)Rng.NextDouble() * 3f; }
        ScatterTreasures();
        Banner = Loc.T("OLEADA {0}", Wave); BannerTime = 3f;
    }

    /// <summary>Three treasures per wave (repair, anti-missile, armour) hidden across the map, plus a cash chest from level 3.</summary>
    void ScatterTreasures()
    {
        Crates.RemoveAll(c => c.Treasure && Vector2.Distance(c.Pos, Player.Pos) > 400f);
        int n = Level >= 3 ? 4 : 3;
        for (int k = 0; k < 2; k++) Crates.Add(new Crate { Treasure = true, Kind = 5, Pos = Player.Pos + new Vector2(MathF.Sin(k * 3.1f + Wave), MathF.Cos(k * 3.1f + Wave)) * (45f + 40f * (float)Rng.NextDouble()) });
        for (int k = 0; k < n; k++)
        {
            float ang = (float)Rng.NextDouble() * MathF.Tau, r = 25f + (float)Rng.NextDouble() * 85f;
            Crates.Add(new Crate { Treasure = true, Kind = k < 3 ? k : 4, Pos = Player.Pos + new Vector2(MathF.Sin(ang), MathF.Cos(ang)) * r });
        }
    }

    void Separate()
    {
        for (int i = 0; i < Ships.Count; i++)
            for (int j = i + 1; j < Ships.Count; j++)
            {
                var a = Ships[i]; var b = Ships[j]; if (a.Dead || b.Dead) continue;
                var d = b.Pos - a.Pos; float dist = d.Length(), min = (a.Length + b.Length) * 0.4f;
                if (dist < min && dist > 1e-3f) { var push = d / dist * (min - dist) * 0.5f; if (a != Player) a.Pos -= push; if (b != Player) b.Pos += push; }
            }
    }

    void Ai(Ship s, float dt)
    {
        // torpedo evasion: turn broadside to the nearest incoming torpedo
        bool evade = false; float evadeHeading = 0f;
        foreach (var pr in Projectiles)
        {
            if (pr.Kind != ProjKind.Torpedo || pr.Dead || !Hostile(pr.Team, s.Team)) continue;
            var rel = s.Pos - new Vector2(pr.Pos.X, pr.Pos.Z); float d = rel.Length();
            if (d > 65f || d < 1f) continue;
            var pd = new Vector2(pr.Vel.X, pr.Vel.Z); pd = Vector2.Normalize(pd);
            if (Vector2.Dot(pd, rel / d) < 0.9f) continue;
            float cross = pd.X * rel.Y - pd.Y * rel.X;
            evadeHeading = MathF.Atan2(pd.X, pd.Y) + (cross >= 0 ? -1f : 1f) * MathF.PI * 0.5f; evade = true; break;
        }
        var t = Nearest(s, 400f);
        float desired = s.Heading;
        float want = 0.7f * s.MaxSpeed;
        if (t != null)
        {
            var d = t.Pos - s.Pos; float dist = d.Length(); float toT = MathF.Atan2(d.X, d.Y);
            if (dist > 75f) { desired = toT; want = s.MaxSpeed; }
            else if (dist < 38f) { desired = toT + MathF.PI * 0.85f * s.AiSide; want = s.MaxSpeed; }
            else { desired = toT + MathF.PI * 0.5f * s.AiSide; want = 0.8f * s.MaxSpeed; }
            s.AiFireTimer -= dt;
            if (s.AiFireTimer <= 0f)
            {
                s.AiFireTimer = 0.8f + (float)Rng.NextDouble() * 1.6f;
                float bearing = MathF.Abs(WrapPi(toT - s.Heading));
                AbilityKind[] order = dist < 85f && bearing < 1.0f ? new[] { AbilityKind.Torpedo, AbilityKind.Missile, AbilityKind.Cannon }
                                    : new[] { AbilityKind.Missile, AbilityKind.Cannon };
                foreach (var k in order) if (s.Loadout[k].TryFire()) { Fire(s, k); break; }
            }
        }
        if (evade) { desired = evadeHeading; want = s.MaxSpeed; }
        want *= s.SpeedFactor;
        float turn = evade ? 1.1f : 0.7f;
        float diff = WrapPi(desired - s.Heading);
        s.Heading += Math.Clamp(diff, -turn * dt, turn * dt);
        s.Speed += Math.Clamp(want - s.Speed, -4f * dt, 3f * dt);
    }

    static float WrapPi(float a) { while (a > MathF.PI) a -= MathF.Tau; while (a < -MathF.PI) a += MathF.Tau; return a; }

    void TickProjectile(Projectile p, float dt)
    {
        p.Age += dt;
        switch (p.Kind)
        {
            case ProjKind.Shell:
            {
                float u = p.Age / p.Flight;
                var prev = p.Pos;
                p.Pos = Vector3.Lerp(p.Start, p.Land, MathF.Min(u, 1f)); p.Pos.Y += 4f * 11f * MathF.Min(u, 1f) * (1f - MathF.Min(u, 1f)) + (p.Start.Y * (1 - MathF.Min(u, 1f)));
                p.Vel = (p.Pos - prev) / dt;
                if (u >= 1f) { Impact(p, p.Land); p.Dead = true; }
                break;
            }
            case ProjKind.Torpedo:
                p.Pos += p.Vel * dt;
                foreach (var s in Ships)
                    if (!s.Dead && Hostile(p.Team, s.Team) && HitTest(s, p.Pos, 0.6f)) { Hit(s, p.Damage); Boom(p.Pos with { Y = 0.5f }, 7f); Effects.Add(new Effect { Kind = FxKind.Splash, Pos = p.Pos with { Y = 0 }, Life = 2.2f, Size = 5f }); p.Dead = true; return; }
                if (p.Age > p.Life) p.Dead = true;
                break;
            case ProjKind.Bomb:
                p.Vel.Y -= 32f * dt; p.Pos += p.Vel * dt;
                if (p.Pos.Y <= 0f)
                {
                    bool any = false;
                    foreach (var s in Ships) if (!s.Dead && Hostile(p.Team, s.Team) && HitTest(s, p.Pos with { Y = 0 }, 3.2f)) { Hit(s, p.Damage); any = true; }
                    if (any) Boom(p.Pos with { Y = 1.5f }, 6f); else Effects.Add(new Effect { Kind = FxKind.Splash, Pos = p.Pos with { Y = 0 }, Life = 1.2f, Size = 4f });
                    p.Dead = true;
                }
                break;
            case ProjKind.Bullet:
                p.Pos += p.Vel * dt;
                foreach (var s in Ships)
                    if (!s.Dead && Hostile(p.Team, s.Team) && p.Pos.Y < 4f && HitTest(s, p.Pos, 0.3f)) { Hit(s, p.Damage); Effects.Add(new Effect { Kind = FxKind.Explosion, Pos = p.Pos, Life = 0.55f, Size = 0.7f }); p.Dead = true; return; }
                if (p.Pos.Y <= 0f) { Effects.Add(new Effect { Kind = FxKind.Splash, Pos = p.Pos with { Y = 0 }, Life = 0.4f, Size = 0.8f }); p.Dead = true; }
                else if (p.Age > p.Life) p.Dead = true;
                break;
            case ProjKind.Missile:
            {
                if (p.Target != null && p.Target.Dead) p.Target = Nearest(p.Owner, 200f);
                float speed = MathF.Min(p.Vel.Length() + 26f * dt, 34f);
                var dir = p.Dir;
                if (p.Age > 0.45f && p.Target != null)
                {
                    var want = Vector3.Normalize(new Vector3(p.Target.Pos.X, 1.2f, p.Target.Pos.Y) - p.Pos);
                    float ang = MathF.Acos(Math.Clamp(Vector3.Dot(dir, want), -1f, 1f));
                    float k = ang < 1e-3f ? 1f : MathF.Min(1f, 2.6f * dt / ang);
                    dir = Vector3.Normalize(Vector3.Lerp(dir, want, k));
                }
                p.Vel = dir * speed; p.Pos += p.Vel * dt;
                foreach (var s in Ships)
                    if (!s.Dead && Hostile(p.Team, s.Team) && p.Pos.Y < 3.5f && HitTest(s, p.Pos, 0.8f))
                    {
                        if (s.Shield > 0) { s.Shield--; s.ShieldFlash = 0.6f; Effects.Add(new Effect { Kind = FxKind.Explosion, Pos = p.Pos, Life = 1.0f, Size = 3f }); p.Dead = true; return; }
                        Hit(s, p.Damage, p.Team == Team.Player); Boom(p.Pos, 6f); p.Dead = true; return;
                    }
                if (p.Pos.Y <= 0f || p.Age > p.Life) { Effects.Add(new Effect { Kind = FxKind.Splash, Pos = p.Pos with { Y = 0 }, Life = 1.0f, Size = 3f }); p.Dead = true; }
                break;
            }
        }
    }

    void Impact(Projectile p, Vector3 at)
    {
        foreach (var s in Ships)
            if (!s.Dead && Hostile(p.Team, s.Team) && HitTest(s, at, 1.4f)) { Hit(s, p.Damage); Boom(at with { Y = 1.2f }, 4f); return; }
        Effects.Add(new Effect { Kind = FxKind.Splash, Pos = at with { Y = 0 }, Life = 1.1f, Size = 3.2f });
    }

    /// <summary>Single damage entry. The flagship is immune from the moment the ICBM launches until it lands.</summary>
    void Hit(Ship s, float dmg, bool byMissile = false)
    {
        if (s == Player && IcbmActive && !Icbm!.Impacted) return;
        if (s.ArmorTime > 0f) dmg *= ArmorFactor;
        s.Hp -= dmg; s.Flash = 0.18f;
        if (s.Hp <= 0 && !s.Dead) { s.Hp = 0; s.Dead = true; s.KilledByMissile = byMissile; Boom(new Vector3(s.Pos.X, 1.5f, s.Pos.Y), s.Length * 0.7f); }
    }

    void TickIcbm(float dt)
    {
        var ic = Icbm!;
        ic.T += dt * ic.Speed;
        if (!ic.Impacted)
        {
            if (EnemyFlagship is { Dead: false } ef) ic.Target = ef.Pos;
            // enemy fire keeps coming, but it all lands on the immune flagship: drop it so nothing is left hanging after the blast
            if (ic.T >= IcbmRun.ImpactT)
            {
                ic.Impacted = true;
                var at = new Vector3(ic.Target.X, 0f, ic.Target.Y);
                Effects.Add(new Effect { Kind = FxKind.Nuke, Pos = at, Life = 9f, Size = 1f });
                foreach (var s in Ships)
                {
                    if (s.Dead || s.Team != Team.Enemy) continue;
                    float d = Vector2.Distance(s.Pos, ic.Target);
                    if (d < IcbmRadius) Hit(s, s.MaxHp * (2.0f - 1.65f * d / IcbmRadius), false);
                }
                Projectiles.RemoveAll(p => p.Team == Team.Enemy);
            }
        }
        if (ic.T >= IcbmRun.Total) { ic.Done = true; Icbm = null; }
    }

    void Boom(Vector3 at, float size) => Effects.Add(new Effect { Kind = FxKind.Explosion, Pos = at, Life = 2.4f, Size = size });
}
