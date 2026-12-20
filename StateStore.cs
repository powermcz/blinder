using System.Text.Json;

namespace Blinder;

/// <summary>
/// Saves, per monitor, the "normal" brightness while that monitor is dimmed by hardware.
/// If Blinder is closed abruptly, the next startup restores that brightness
/// instead of taking the already-dimmed value as the original.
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

    /// <summary>Removes entries for monitors that are no longer connected.</summary>
    public static void Prune(IEnumerable<string> keysToKeep)
    {
        lock (Gate)
        {
            var data = Read();
            var keep = new HashSet<string>(keysToKeep);
            var stale = data.Keys.Where(k => !keep.Contains(k)).ToList();
            if (stale.Count == 0)
                return;
            foreach (var key in stale)
                data.Remove(key);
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
