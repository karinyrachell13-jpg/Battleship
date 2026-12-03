namespace Battleship.Game;

public enum QualityLevel { High, Medium, Low }

/// <summary>Quality tiers: render scale, bloom and particle density. Settings persist to the user's app-data folder.</summary>
public static class Quality
{
    public static QualityLevel Level = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() ? QualityLevel.Low : QualityLevel.High;
    public static float? ScaleOverride = float.TryParse(Environment.GetEnvironmentVariable("BATTLESHIP_SCALE"), System.Globalization.CultureInfo.InvariantCulture, out var so) ? so : null;
    public static float RenderScale => (ScaleOverride ?? Level switch { QualityLevel.High => 1f, QualityLevel.Medium => 0.8f, _ => 0.62f }) * DynScale;
    public static bool DefaultBloom => Level != QualityLevel.Low;
    public static float ParticleDensity => Level switch { QualityLevel.High => 1f, QualityLevel.Medium => 0.6f, _ => 0.35f };
    public static string Label => Level switch { QualityLevel.High => "ALTA", QualityLevel.Medium => "MEDIA", _ => "BAJA" };
    /// <summary>Dynamic resolution: on phones the render scale falls when frames run long and creeps back up when there is headroom, so 60 fps holds at the highest resolution the GPU can sustain.</summary>
    public static bool Dynamic = Environment.GetEnvironmentVariable("BATTLESHIP_DYNRES") is { } dr ? dr == "1" : OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();
    static float dyn = 1f, ema = 1f / 60f, hold = 3f; static float minDyn = 0.5f;
    public static float DynScale => Dynamic ? dyn : 1f;
    /// <summary>Feed the wall-clock frame time once per frame.</summary>
    public static void Tick(float rawDt)
    {
        if (!Dynamic) return;
        rawDt = Math.Min(rawDt, 0.1f); ema += (rawDt - ema) * 0.18f; hold -= rawDt;
        if (ema > 0.0185f) { dyn = Math.Max(minDyn, dyn - 0.06f * Math.Min(1f, (ema - 0.0167f) / 0.008f)); hold = 2.5f; ema = 1f / 60f; }
        else if (hold <= 0f && ema < 0.0172f && dyn < 1f) { dyn = Math.Min(1f, dyn + 0.03f); hold = 0.8f; }
    }
    public static int Best;
    public static void Cycle() => Level = (QualityLevel)(((int)Level + 1) % 3);

    static string Path_ => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Battleship", "settings.cfg");

    public static void Load(Menu m)
    {
        if (Environment.GetEnvironmentVariable("BATTLESHIP_QUALITY") is { } q && Enum.TryParse<QualityLevel>(q, true, out var ql)) { Level = ql; m.Bloom = Environment.GetEnvironmentVariable("BATTLESHIP_BLOOM") is { } bl ? bl == "1" : DefaultBloom; return; }
        try
        {
            if (!File.Exists(Path_)) { m.Bloom = DefaultBloom; return; }
            foreach (var line in File.ReadAllLines(Path_))
            {
                var kv = line.Split('=', 2); if (kv.Length != 2) continue;
                switch (kv[0]) { case "volume": if (float.TryParse(kv[1], System.Globalization.CultureInfo.InvariantCulture, out var v)) m.Volume = Math.Clamp(v, 0, 1); break;
                                 case "quality": if (Enum.TryParse<QualityLevel>(kv[1], out var l)) Level = l; break;
                                 case "bloom": m.Bloom = kv[1] == "1"; break;
                                 case "lang": if (Enum.TryParse<Lang>(kv[1], out var lg)) Loc.Set(lg, false); Loc.Chosen = true; break;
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
            File.WriteAllLines(Path_, [$"volume={m.Volume.ToString(System.Globalization.CultureInfo.InvariantCulture)}", $"quality={Level}", $"bloom={(m.Bloom ? 1 : 0)}", $"best={Best}", .. Loc.Chosen ? new[] { $"lang={Loc.Current}" } : []]);
        }
        catch { }
    }
}
