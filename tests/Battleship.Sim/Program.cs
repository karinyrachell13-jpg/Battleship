// Headless balance simulation: a simple bot plays campaign levels; prints win rates and income.
// Usage: dotnet run --project tests/Battleship.Sim -c Release -- <games> <skill 0..1> <level|0=progression sweep> [tier]
using System.Numerics;
using Battleship.Game;

int games = args.Length > 0 ? int.Parse(args[0]) : 40; float skill = args.Length > 1 ? float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 1f;
int levelArg = args.Length > 2 ? int.Parse(args[2]) : 1; int tierArg = args.Length > 3 ? int.Parse(args[3]) : 0; Profile.Persist = false;
static float Wrap(float a) { while (a > MathF.PI) a -= MathF.Tau; while (a < -MathF.PI) a += MathF.Tau; return a; }

(float winRate, float money, float time, string detail) Run(int level, int[] tiers, bool verbose)
{
    int wins = 0; float totalMoney = 0, totalTime = 0; var deathWave = new int[30]; var reached = new int[30]; var hpEnd = new float[30]; var tClear = new float[30]; var wStart = 0f;
    for (int g = 0; g < games; g++)
    {
        var w = World.CreateDefault(g + 1, level, Armory.Get(WeaponKind.Torpedo, tiers[0]), Armory.Get(WeaponKind.Missile, tiers[1]), Armory.Get(WeaponKind.Aircraft, tiers[2]));
        var p = w.Player; float dt = 1f / 60f; int lastWave = 1; reached[1]++; var rng = new Random(g + 1000);
        for (int step = 0; step < 60 * 60 * 40 && !w.Victory && !w.Defeat; step++)
        {
            var e = w.EnemyFlagship;
            if (e != null && !e.Dead && !p.Dead)
            {
                var d = e.Pos - p.Pos; float dist = d.Length(), toE = MathF.Atan2(d.X, d.Y);
                float desired = dist > 70 ? toE : dist < 40 ? toE + MathF.PI * 0.8f : toE + MathF.PI * 0.5f;
                // treasures (repair when hurt, shield, armour) and drops within reach
                Crate? best = null; float bd = 70;
                foreach (var c in w.Crates) { float cd = Vector2.Distance(c.Pos, p.Pos); bool want = c.Kind != 0 || p.Hp < p.MaxHp * 0.7f; if (want && cd < bd) { bd = cd; best = c; } }
                if (best != null && skill > 0.5f) { var cd = best.Pos - p.Pos; desired = MathF.Atan2(cd.X, cd.Y); }
                if (skill > 0.5f)
                    foreach (var pr in w.Projectiles)
                    {
                        if (pr.Kind != ProjKind.Torpedo || pr.Dead || pr.Team == p.Team) continue;
                        var rel = p.Pos - new Vector2(pr.Pos.X, pr.Pos.Z); float rd = rel.Length(); if (rd > 65f || rd < 1f) continue;
                        var pd = Vector2.Normalize(new Vector2(pr.Vel.X, pr.Vel.Z)); if (Vector2.Dot(pd, rel / rd) < 0.9f) continue;
                        float cr = pd.X * rel.Y - pd.Y * rel.X; desired = MathF.Atan2(pd.X, pd.Y) + (cr >= 0 ? -1f : 1f) * MathF.PI * 0.5f; break;
                    }
                float diff = Wrap(desired - p.Heading); p.Heading += Math.Clamp(diff, -0.9f * dt, 0.9f * dt);
                float target = p.MaxSpeed * p.SpeedFactor * Math.Clamp(MathF.Cos(diff) * 0.7f + 0.5f, 0.25f, 1f);
                p.Speed += Math.Clamp(target - p.Speed, -6f * dt, 4f * dt);
                if (rng.NextDouble() < 0.02 * skill)
                    foreach (var k in new[] { AbilityKind.Torpedo, AbilityKind.Missile, AbilityKind.Cannon })
                        if (p.Loadout[k].Ready && (k != AbilityKind.Torpedo || dist < 90)) { p.Loadout[k].TryFire(); w.Fire(p, k); break; }
            }
            p.Pos += p.Forward * p.Speed * dt;
            float hpBefore = p.Hp; w.Update(dt);
            if (w.Wave != lastWave) { hpEnd[lastWave] += hpBefore / p.MaxHp; tClear[lastWave] += w.Time - wStart; wStart = w.Time; lastWave = w.Wave; reached[lastWave]++; }
        }
        if (w.Victory) wins++; else deathWave[lastWave]++;
        totalMoney += w.MoneyEarned; totalTime += w.Time;
    }
    string detail = "";
    if (verbose) for (int i = 1; i <= level + 1; i++) { int cleared = reached[i] - deathWave[i]; detail += $"  wave {i}: reached {reached[i]}, deaths {deathWave[i]}, avg HP at clear {(cleared > 0 ? hpEnd[i] / cleared * 100 : 0):0}%, avg clear {(cleared > 0 ? tClear[i] / cleared : 0):0}s\n"; }
    return (100f * wins / games, totalMoney / games, totalTime / games, detail);
}

if (levelArg > 0)
{
    var r = Run(levelArg, [tierArg, tierArg, tierArg], true);
    Console.WriteLine($"level {levelArg} tier {tierArg}: wins {r.winRate:0}%  money/game {r.money:0}  length {r.time:0}s\n{r.detail}");
    return;
}

// Progression sweep: the player replays each level until won (income each attempt) and spends all money evenly on the three categories.
Console.WriteLine("level | tiers (torp/miss/air) | win% | money/attempt | attempts to clear | wallet after");
int[] tiers = [0, 0, 0]; float wallet = 0;
for (int level = 1; level <= Profile.Levels; level++)
{
    // earn: expected attempts until a win = 1/p; each failed attempt still pays its kills
    var r = Run(level, tiers, false);
    float p = Math.Max(r.winRate / 100f, 0.05f); float attempts = MathF.Min(1f / p, 12f);
    wallet += r.money * attempts;
    Console.WriteLine($"{level,5} | {tiers[0],2}/{tiers[1],2}/{tiers[2],2}             | {r.winRate,4:0} | {r.money,8:0}      | {attempts,5:0.0}  | {wallet:0}");
    // spend: always buy the cheapest next tier across categories
    while (true)
    {
        int k = 0; for (int j = 1; j < 3; j++) if (tiers[j] < tiers[k]) k = j;
        if (tiers[k] >= Armory.PerKind - 1) break;
        var next = Armory.Get((WeaponKind)k, tiers[k] + 1);
        if (wallet < next.Price) break; wallet -= next.Price; tiers[k]++;
    }
}
