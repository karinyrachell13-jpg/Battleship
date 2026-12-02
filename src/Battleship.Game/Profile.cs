namespace Battleship.Game;

/// <summary>Persistent player progress: money, owned/equipped munitions and the highest unlocked level.</summary>
public static class Profile
{
    public const int Levels = 20;
    public static int Money;
    public static int Unlocked = 1;
    public static readonly bool[][] Owned = { new bool[Armory.PerKind], new bool[Armory.PerKind], new bool[Armory.PerKind] };
    public static readonly int[] Equipped = new int[3];
    public static readonly int[] BestScore = new int[Levels + 1];
    public static bool Persist = true;

    static Profile() { for (int k = 0; k < 3; k++) Owned[k][0] = true; }

    static string Path_ => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Battleship", "profile.cfg");

    /// <summary>Banks money earned in a world (call every frame) and, once the level is over, applies unlock + best score and saves.</summary>
    public static void Bank(World w) { int g = w.TakeMoney(); if (g != 0) Money += g; }
    public static void CompleteLevel(World w)
    {
        if (w.Victory) { Unlocked = Math.Max(Unlocked, Math.Min(Levels, w.Level + 1)); BestScore[w.Level] = Math.Max(BestScore[w.Level], w.Score); }
        Save();
    }

    public static WeaponDef Weapon(WeaponKind k) => Armory.Get(k, Equipped[(int)k]);

    public static bool Buy(WeaponDef d)
    {
        if (Owned[(int)d.Kind][d.Index] || Money < d.Price) return false;
        Money -= d.Price; Owned[(int)d.Kind][d.Index] = true; Equipped[(int)d.Kind] = d.Index; Save(); return true;
    }

    public static void Equip(WeaponDef d) { if (Owned[(int)d.Kind][d.Index]) { Equipped[(int)d.Kind] = d.Index; Save(); } }

    public static void Load()
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("BATTLESHIP_TIER"), out var tier)) { for (int k = 0; k < 3; k++) { Owned[k][Math.Clamp(tier, 0, 19)] = true; Equipped[k] = Math.Clamp(tier, 0, 19); } Persist = false; return; }   // preview a munition tier without touching the save
        try
        {
            if (!File.Exists(Path_)) { if (Environment.GetEnvironmentVariable("BATTLESHIP_MONEY") is { } m && int.TryParse(m, out var mm)) Money = mm; return; }
            foreach (var line in File.ReadAllLines(Path_))
            {
                var kv = line.Split('=', 2); if (kv.Length != 2) continue;
                switch (kv[0])
                {
                    case "money": int.TryParse(kv[1], out Money); break;
                    case "unlocked": if (int.TryParse(kv[1], out var u)) Unlocked = Math.Clamp(u, 1, Levels); break;
                    case "equipped": { var p = kv[1].Split(','); for (int k = 0; k < 3 && k < p.Length; k++) if (int.TryParse(p[k], out var e)) Equipped[k] = Math.Clamp(e, 0, Armory.PerKind - 1); break; }
                    case "owned0": case "owned1": case "owned2": { int k = kv[0][5] - '0'; foreach (var s in kv[1].Split(',', StringSplitOptions.RemoveEmptyEntries)) if (int.TryParse(s, out var i) && i >= 0 && i < Armory.PerKind) Owned[k][i] = true; break; }
                    case "best": { var p = kv[1].Split(','); for (int i = 0; i < p.Length && i <= Levels; i++) int.TryParse(p[i], out BestScore[i]); break; }
                }
            }
            for (int k = 0; k < 3; k++) { Owned[k][0] = true; if (!Owned[k][Equipped[k]]) Equipped[k] = 0; }
        }
        catch { }
    }

    public static void Save()
    {
        if (!Persist) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path_)!);
            var lines = new List<string> { $"money={Money}", $"unlocked={Unlocked}", $"equipped={string.Join(',', Equipped)}", $"best={string.Join(',', BestScore)}" };
            for (int k = 0; k < 3; k++) lines.Add($"owned{k}=" + string.Join(',', Enumerable.Range(0, Armory.PerKind).Where(i => Owned[k][i])));
            File.WriteAllLines(Path_, lines);
        }
        catch { }
    }
}
