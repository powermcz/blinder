using System.Text.Json;

namespace Blinder;

/// <summary>
/// Saves, per monitor, the "normal" brightness while that monitor is dimmed by hardware.
/// If Blinder is closed abruptly, or the monitor is unplugged while dimmed, the entry is kept
/// (also across restarts) and restored as soon as the monitor is available again,
/// instead of taking the already-dimmed value as the original. An entry is deleted only once it has been restored.
/// </summary>
internal static class StateStore
{
    private static readonly object Gate = new();

    private static string FilePath => Path.Combine(AppPaths.DataDir, "state.json");

    public static Dictionary<string, int> LoadAll()
    {
        lock (Gate)
        {
            return Read();
        }
    }

    public static void Set(string key, int value)
    {
        lock (Gate)
        {
            var data = Read();
            data[key] = value;
            Write(data);
        }
    }

    public static void Remove(string key)
    {
        lock (Gate)
        {
            var data = Read();
            if (data.Remove(key))
                Write(data);
        }
    }

    private static Dictionary<string, int> Read()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var data = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(FilePath));
                if (data != null)
                    return data;
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Could not read state.json: " + ex.Message);
        }
        return new Dictionary<string, int>();
    }

    private static void Write(Dictionary<string, int> data)
    {
        try
        {
            if (data.Count == 0)
            {
                if (File.Exists(FilePath))
                    File.Delete(FilePath);
            }
            else
            {
                File.WriteAllText(FilePath, JsonSerializer.Serialize(data));
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Could not write state.json: " + ex.Message);
        }
    }
}
