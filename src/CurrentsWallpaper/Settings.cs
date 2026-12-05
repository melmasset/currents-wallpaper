using System.Text.Json;

namespace CurrentsWallpaper;

/// <summary>
/// User settings, read from %APPDATA%\CurrentsWallpaper\settings.json (written with defaults on first run).
/// </summary>
internal sealed class Settings
{
    /// <summary>Frames per second. The flow is slow, 24 looks smooth and halves the work of 48.</summary>
    public int Fps { get; set; } = 24;
    /// <summary>Monospace font used for the glyphs.</summary>
    public string FontName { get; set; } = "Consolas";
    /// <summary>Smaller font = more characters = finer image (6 pt ≈ 5×9 px cells at 100 %).</summary>
    public float FontSize { get; set; } = 6f;
    /// <summary>Glyphs from lightest to densest ink coverage.</summary>
    public string Ramp { get; set; } = " .'`^\",:;Il!i><~+_-?][}{1)(|\\/tfjrxnuvczXYUJCLQ0OZmwqpdbkhao*#MW&8%B@$";
    /// <summary>Cell background = source colour × this, so the image stays readable between glyphs.</summary>
    public float BackgroundDim { get; set; } = 0.5f;
    /// <summary>Glyph colour = source colour × this (clamped): small glyphs cover few pixels, so they need a boost.</summary>
    public float GlyphBoost { get; set; } = 1.35f;
    /// <summary>Flow speed multiplier (1 = default).</summary>
    public float FlowSpeed { get; set; } = 1f;
    /// <summary>Stop animating on battery power.</summary>
    public bool PauseOnBattery { get; set; } = true;
    /// <summary>Stop animating a screen while a maximised or full-screen window hides it.</summary>
    public bool PauseWhenCovered { get; set; } = true;

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CurrentsWallpaper");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        string path = Path.Combine(Folder, "settings.json");
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new Settings();
            Directory.CreateDirectory(Folder);
            File.WriteAllText(path, JsonSerializer.Serialize(new Settings(), Json));
        }
        catch (Exception) { /* unreadable settings: keep defaults */ }
        return new Settings();
    }
}
