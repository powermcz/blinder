using System.Text.Json;

namespace Blinder;

/// <summary>
/// Guarda, por monitor, el brillo "normal" mientras ese monitor está atenuado por hardware.
/// Si Blinder se cierra de forma abrupta, en el siguiente arranque se restaura ese brillo
/// en lugar de tomar como original el valor ya atenuado.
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

    /// <summary>Elimina entradas de monitores que ya no están conectados.</summary>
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
            AppPaths.Log("No se pudo leer state.json: " + ex.Message);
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
            AppPaths.Log("No se pudo escribir state.json: " + ex.Message);
        }
    }
}
