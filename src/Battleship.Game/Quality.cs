namespace Battleship.Game;

public enum QualityLevel { High, Medium, Low }

/// <summary>Quality tiers: render scale, bloom and particle density. Settings persist to the user's app-data folder.</summary>
public static class Quality
{
    public static QualityLevel Level = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() ? QualityLevel.Low : QualityLevel.High;
    public static float RenderScale => Level switch { QualityLevel.High => 1f, QualityLevel.Medium => 0.8f, _ => 0.62f };
    public static bool DefaultBloom => Level != QualityLevel.Low;
    public static float ParticleDensity => Level switch { QualityLevel.High => 1f, QualityLevel.Medium => 0.6f, _ => 0.35f };
    public static string Label => Level switch { QualityLevel.High => "ALTA", QualityLevel.Medium => "MEDIA", _ => "BAJA" };
    public static int Best;
    public static void Cycle() => Level = (QualityLevel)(((int)Level + 1) % 3);

    static string Path_ => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Battleship", "settings.cfg");

    public static void Load(Menu m)
    {
        if (Environment.GetEnvironmentVariable("BATTLESHIP_QUALITY") is { } q && Enum.TryParse<QualityLevel>(q, true, out var ql)) { Level = ql; m.Bloom = DefaultBloom; return; }
        try
        {
            if (!File.Exists(Path_)) { m.Bloom = DefaultBloom; return; }
            foreach (var line in File.ReadAllLines(Path_))
            {
                var kv = line.Split('=', 2); if (kv.Length != 2) continue;
                switch (kv[0]) { case "volume": if (float.TryParse(kv[1], System.Globalization.CultureInfo.InvariantCulture, out var v)) m.Volume = Math.Clamp(v, 0, 1); break;
                                 case "quality": if (Enum.TryParse<QualityLevel>(kv[1], out var l)) Level = l; break;
                                 case "bloom": m.Bloom = kv[1] == "1"; break;
                                 case "best": int.TryParse(kv[1], out Best); break; }
            }
        }
        catch { }
    }

    public static void Save(Menu m)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path_)!);
            File.WriteAllLines(Path_, [$"volume={m.Volume.ToString(System.Globalization.CultureInfo.InvariantCulture)}", $"quality={Level}", $"bloom={(m.Bloom ? 1 : 0)}", $"best={Best}"]);
        }
        catch { }
    }
}
