using System.Text.Json;

namespace Blinder;

/// <summary>User settings, saved in %APPDATA%\Blinder\settings.json.</summary>
internal sealed class BlinderSettings
{
    /// <summary>Mouse tracking. If false, only fullscreen dimming applies (see DimOnFullscreen).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Put a translucent black overlay over the inactive monitors.</summary>
    public bool UseOverlay { get; set; } = true;

    /// <summary>Lower the physical brightness (DDC/CI or laptop panel) of the inactive monitors.</summary>
    public bool UseHardwareBrightness { get; set; } = true;

    /// <summary>Opacity of the black overlay, 0-95 %.</summary>
    public int OverlayDarkness { get; set; } = 60;

    /// <summary>Brightness of the inactive monitors as a % of their normal brightness, 0-100 %.</summary>
    public int HardwareBrightnessPercent { get; set; } = 30;

    /// <summary>Duration of the overlay fade, in milliseconds.</summary>
    public int FadeMs { get; set; } = 200;

    /// <summary>How long the mouse must stay on another monitor before the active one changes.</summary>
    public int SwitchDelayMs { get; set; } = 100;

    /// <summary>
    /// If an application (game, video) is fullscreen, its monitor stays bright
    /// and the others are dimmed, wherever the mouse is.
    /// </summary>
    public bool DimOnFullscreen { get; set; } = true;

    public BlinderSettings Clone() => (BlinderSettings)MemberwiseClone();

    public void Normalize()
    {
        OverlayDarkness = Math.Clamp(OverlayDarkness, 0, 95);
        HardwareBrightnessPercent = Math.Clamp(HardwareBrightnessPercent, 0, 100);
        FadeMs = Math.Clamp(FadeMs, 0, 1000);
        SwitchDelayMs = Math.Clamp(SwitchDelayMs, 0, 1000);
    }

    private static string FilePath => Path.Combine(AppPaths.DataDir, "settings.json");

    public static BlinderSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<BlinderSettings>(File.ReadAllText(FilePath));
                if (loaded != null)
                {
                    loaded.Normalize();
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Could not read settings: " + ex.Message);
        }
        return new BlinderSettings();
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Could not save settings: " + ex.Message);
        }
    }
}
