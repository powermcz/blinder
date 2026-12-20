using System.Runtime.InteropServices;

namespace Blinder;

/// <summary>Datos de un monitor conectado.</summary>
/// <param name="Handle">HMONITOR (válido hasta el siguiente cambio de configuración).</param>
/// <param name="Bounds">Rectángulo en píxeles físicos dentro del escritorio virtual.</param>
/// <param name="DeviceName">Nombre del adaptador, p. ej. \\.\DISPLAY1.</param>
/// <param name="Key">Identificador estable del monitor (ruta de interfaz de dispositivo).</param>
/// <param name="WmiPrefix">Prefijo para casar con las instancias WMI de brillo (paneles integrados).</param>
internal sealed record MonitorDescriptor(
    IntPtr Handle,
    Rectangle Bounds,
    string DeviceName,
    bool IsPrimary,
    string Key,
    string? WmiPrefix,
    string FriendlyName);

internal static class MonitorEnumerator
{
    public static List<MonitorDescriptor> Enumerate()
    {
        var result = new List<MonitorDescriptor>();

        NativeMethods.MonitorEnumProc callback = (IntPtr hMonitor, IntPtr hdc, ref NativeMethods.RECT rect, IntPtr data) =>
        {
            var info = new NativeMethods.MONITORINFOEX
            {
                cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
            };
            if (!NativeMethods.GetMonitorInfo(hMonitor, ref info))
                return true;

            var bounds = Rectangle.FromLTRB(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom);
            var (key, wmiPrefix, name) = ResolveHardware(info.szDevice);
            bool primary = (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;

            result.Add(new MonitorDescriptor(hMonitor, bounds, info.szDevice, primary, key, wmiPrefix, name));
            return true;
        };

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        return result
            .OrderBy(m => m.Bounds.X)
            .ThenBy(m => m.Bounds.Y)
            .ToList();
    }

    /// <summary>
    /// Busca el monitor físico conectado al adaptador y devuelve su clave estable,
    /// el prefijo WMI correspondiente y un nombre legible.
    /// </summary>
    private static (string Key, string? WmiPrefix, string Name) ResolveHardware(string adapterName)
    {
        string? interfacePath = null;
        string name = adapterName;

        var dd = new NativeMethods.DISPLAY_DEVICE
        {
            cb = Marshal.SizeOf<NativeMethods.DISPLAY_DEVICE>()
        };

        for (uint i = 0; NativeMethods.EnumDisplayDevices(adapterName, i, ref dd, NativeMethods.EDD_GET_DEVICE_INTERFACE_NAME); i++)
        {
            if ((dd.StateFlags & NativeMethods.DISPLAY_DEVICE_ACTIVE) != 0)
            {
                interfacePath = dd.DeviceID;
                if (!string.IsNullOrWhiteSpace(dd.DeviceString))
                    name = dd.DeviceString;
                break;
            }
        }

        string key = string.IsNullOrWhiteSpace(interfacePath)
            ? adapterName.ToLowerInvariant()
            : interfacePath.ToLowerInvariant();

        return (key, ToWmiPrefix(interfacePath), name);
    }

    /// <summary>
    /// Convierte "\\?\DISPLAY#BOE0A1B#4&amp;2d3e0f1c&amp;0&amp;UID8388688#{guid}"
    /// en "DISPLAY\BOE0A1B\4&amp;2d3e0f1c&amp;0&amp;UID8388688", que es el comienzo de
    /// InstanceName en las clases WMI WmiMonitorBrightness*.
    /// </summary>
    private static string? ToWmiPrefix(string? interfacePath)
    {
        if (string.IsNullOrWhiteSpace(interfacePath))
            return null;

        var s = interfacePath.StartsWith(@"\\?\", StringComparison.Ordinal) ? interfacePath[4..] : interfacePath;
        var parts = s.Split('#');
        if (parts.Length < 3)
            return null;

        return parts[0] + @"\" + parts[1] + @"\" + parts[2];
    }
}
