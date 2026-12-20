using System.Runtime.InteropServices;

namespace Blinder;

/// <summary>Data about a connected monitor.</summary>
/// <param name="Handle">HMONITOR (valid until the next configuration change).</param>
/// <param name="Bounds">Rectangle in physical pixels within the virtual desktop.</param>
/// <param name="DeviceName">Adapter name, e.g. \\.\DISPLAY1.</param>
/// <param name="Key">Stable monitor identifier (device interface path).</param>
/// <param name="WmiPrefix">Prefix used to match the WMI brightness instances (built-in panels).</param>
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
    /// Finds the physical monitor connected to the adapter and returns its stable key,
    /// the matching WMI prefix and a readable name.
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
    /// Converts "\\?\DISPLAY#BOE0A1B#4&amp;2d3e0f1c&amp;0&amp;UID8388688#{guid}"
    /// into "DISPLAY\BOE0A1B\4&amp;2d3e0f1c&amp;0&amp;UID8388688", which is the start of
    /// InstanceName in the WmiMonitorBrightness* WMI classes.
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
