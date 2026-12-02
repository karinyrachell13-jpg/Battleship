// Headless balance simulation: a simple bot plays the campaign; prints per-wave stats over many seeds.
// Usage: dotnet run --project tests/Battleship.Sim -c Release -- [games] [skill 0..1]
using System.Numerics;
using Battleship.Game;

int games = args.Length > 0 ? int.Parse(args[0]) : 40; float skill = args.Length > 1 ? float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 1f;
static float Wrap(float a) { while (a > MathF.PI) a -= MathF.Tau; while (a < -MathF.PI) a += MathF.Tau; return a; }
int wins = 0; var clear = new List<float>[4]; var hpLeft = new List<float>[4]; var reached = new int[4];
for (int i = 0; i < 4; i++) { clear[i] = new(); hpLeft[i] = new(); }
var dmg = new Dictionary<string, float>(); var deathWave = new int[4]; float totalTime = 0;
for (int g = 0; g < games; g++)
{
    var w = World.CreateDefault(g + 1); var p = w.Player; float dt = 1f / 60f, waveStart = 0; int lastWave = 1; reached[1]++;
    var rng = new Random(g + 1000);
    for (int step = 0; step < 60 * 60 * 15 && !w.Victory && !w.Defeat; step++)
    {
        var e = w.EnemyFlagship;
        if (e != null && !e.Dead && !p.Dead)
        {
            var d = e.Pos - p.Pos; float dist = d.Length(), toE = MathF.Atan2(d.X, d.Y);
            // stay at medium range, circle; grab nearby crates when hurt
            float desired = dist > 70 ? toE : dist < 40 ? toE + MathF.PI * 0.8f : toE + MathF.PI * 0.5f;
            foreach (var c in w.Crates) if (Vector2.Distance(c.Pos, p.Pos) < 60 && (c.Kind == 1 || p.Hp < p.MaxHp * 0.6f)) { var cd = c.Pos - p.Pos; desired = MathF.Atan2(cd.X, cd.Y); break; }
            if (skill > 0.5f)   // dodge incoming torpedoes the way a player would: turn broadside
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
            // a human reacts with a delay and does not fire constantly: skill scales the chance per tick
            if (rng.NextDouble() < 0.02 * skill)
            {
                foreach (var k in new[] { AbilityKind.Torpedo, AbilityKind.Missile, AbilityKind.Cannon })
                    if (p.Loadout[k].Ready && (k != AbilityKind.Torpedo || dist < 90)) { p.Loadout[k].TryFire(); w.Fire(p, k); break; }
            }
        }
        p.Pos += p.Forward * p.Speed * dt;
        float hp0 = p.Hp; w.Update(dt); float lost = hp0 - p.Hp; if (lost > 0.5f) { string k = Math.Abs(lost - 55) < 1 ? "torp" : Math.Abs(lost - 12) < 1 ? "missile" : Math.Abs(lost - 16) < 1 ? "shell" : "other"; dmg[k] = dmg.GetValueOrDefault(k) + lost; }
        if (w.Wave != lastWave) { clear[lastWave].Add(w.Time - waveStart); hpLeft[lastWave].Add(p.Hp / p.MaxHp); waveStart = w.Time; lastWave = w.Wave; reached[lastWave]++; }
    }
    if (w.Victory) { wins++; clear[lastWave].Add(w.Time - waveStart); hpLeft[lastWave].Add(p.Hp / p.MaxHp); }
    else deathWave[lastWave]++;
    totalTime += w.Time;
}
Console.WriteLine($"games {games} skill {skill}: wins {wins} ({100f * wins / games:0}%), avg length {totalTime / games:0}s");
for (int i = 1; i <= 3; i++)
    Console.WriteLine($"wave {i}: reached {reached[i]}, deaths {deathWave[i]}, avg clear {(clear[i].Count > 0 ? clear[i].Average() : 0):0}s, avg HP after {(hpLeft[i].Count > 0 ? hpLeft[i].Average() * 100 : 0):0}%");
Console.WriteLine("damage taken: " + string.Join(", ", dmg.Select(kv => $"{kv.Key} {kv.Value / games:0}")));
