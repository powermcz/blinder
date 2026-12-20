namespace Blinder;

/// <summary>Application data paths and a minimal error log.</summary>
internal static class AppPaths
{
    public static string DataDir
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Blinder");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static void Log(string message)
    {
        try
        {
            var file = Path.Combine(DataDir, "blinder.log");
            if (File.Exists(file) && new FileInfo(file).Length > 256 * 1024)
                File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never break the application.
        }
    }
}
