using System.Text.Json;

namespace Blinder;

/// <summary>Ajustes del usuario, guardados en %APPDATA%\Blinder\settings.json.</summary>
internal sealed class BlinderSettings
{
    /// <summary>Seguimiento del ratón. Si es false, solo se atenúa por pantalla completa (ver DimOnFullscreen).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Colocar una capa negra translúcida sobre los monitores inactivos.</summary>
    public bool UseOverlay { get; set; } = true;

    /// <summary>Bajar el brillo físico (DDC/CI o panel del portátil) de los monitores inactivos.</summary>
    public bool UseHardwareBrightness { get; set; } = true;

    /// <summary>Opacidad de la capa negra, 0-95 %.</summary>
    public int OverlayDarkness { get; set; } = 60;

    /// <summary>Brillo de los monitores inactivos como % de su brillo normal, 0-100 %.</summary>
    public int HardwareBrightnessPercent { get; set; } = 30;

    /// <summary>Duración del fundido de la capa, en milisegundos.</summary>
    public int FadeMs { get; set; } = 200;

    /// <summary>Tiempo que el ratón debe permanecer en otro monitor antes de cambiar el activo.</summary>
    public int SwitchDelayMs { get; set; } = 100;

    /// <summary>
    /// Si una aplicación (juego, vídeo) está a pantalla completa, su monitor se mantiene brillante
    /// y los demás se atenúan, esté donde esté el ratón.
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
            AppPaths.Log("No se pudieron leer los ajustes: " + ex.Message);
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
            AppPaths.Log("No se pudieron guardar los ajustes: " + ex.Message);
        }
    }
}
