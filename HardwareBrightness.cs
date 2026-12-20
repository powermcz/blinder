using System.Management;

namespace Blinder;

/// <summary>A concrete way to read/write a monitor's physical brightness.</summary>
internal interface IBrightnessBackend : IDisposable
{
    string Name { get; }
    bool TryGet(out int current, out int min, out int max);
    bool TrySet(int value);
}

/// <summary>External monitors: DDC/CI through the Monitor Configuration API (dxva2).</summary>
internal sealed class DdcBackend : IBrightnessBackend
{
    private readonly NativeMethods.PHYSICAL_MONITOR[] _monitors;
    private bool _disposed;

    private DdcBackend(NativeMethods.PHYSICAL_MONITOR[] monitors)
    {
        _monitors = monitors;
    }

    public string Name => "DDC/CI";

    public static DdcBackend? TryCreate(IntPtr hMonitor)
    {
        try
        {
            if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
                return null;

            var array = new NativeMethods.PHYSICAL_MONITOR[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, array))
                return null;

            var backend = new DdcBackend(array);
            if (!backend.TryGet(out _, out _, out _))
            {
                backend.Dispose();
                return null;
            }
            return backend;
        }
        catch (Exception ex)
        {
            AppPaths.Log("DDC/CI not available: " + ex.Message);
            return null;
        }
    }

    public bool TryGet(out int current, out int min, out int max)
    {
        current = min = max = 0;
        foreach (var m in _monitors)
        {
            if (NativeMethods.GetMonitorBrightness(m.hPhysicalMonitor, out uint mn, out uint cur, out uint mx) && mx > mn)
            {
                current = (int)cur;
                min = (int)mn;
                max = (int)mx;
                return true;
            }
        }
        return false;
    }

    public bool TrySet(int value)
    {
        bool any = false;
        foreach (var m in _monitors)
        {
            if (NativeMethods.SetMonitorBrightness(m.hPhysicalMonitor, (uint)Math.Max(0, value)))
                any = true;
        }
        return any;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try
        {
            NativeMethods.DestroyPhysicalMonitors((uint)_monitors.Length, _monitors);
        }
        catch
        {
            // Nothing to do if releasing fails.
        }
    }
}

/// <summary>Laptop built-in panel: WMI classes WmiMonitorBrightness / WmiMonitorBrightnessMethods.</summary>
internal sealed class WmiBackend : IBrightnessBackend
{
    private readonly string _prefix;

    private WmiBackend(string prefix)
    {
        _prefix = prefix;
    }

    public string Name => "WMI (built-in panel)";

    public static WmiBackend? TryCreate(string? prefix)
    {
        if (string.IsNullOrEmpty(prefix))
            return null;

        var backend = new WmiBackend(prefix);
        return backend.TryGet(out _, out _, out _) ? backend : null;
    }

    public bool TryGet(out int current, out int min, out int max)
    {
        current = 0;
        min = 0;
        max = 100;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightness");
            foreach (ManagementObject mo in searcher.Get())
            {
                using (mo)
                {
                    var name = mo["InstanceName"] as string;
                    if (name == null || !name.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
                        continue;

                    current = Convert.ToInt32(mo["CurrentBrightness"]);
                    if (mo["Level"] is byte[] levels && levels.Length > 0)
                    {
                        min = levels.Min();
                        max = levels.Max();
                    }
                    return max > min;
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("WMI (reading brightness): " + ex.Message);
        }
        return false;
    }

    public bool TrySet(int value)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (ManagementObject mo in searcher.Get())
            {
                using (mo)
                {
                    var name = mo["InstanceName"] as string;
                    if (name == null || !name.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
                        continue;

                    mo.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)Math.Clamp(value, 0, 100) });
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("WMI (writing brightness): " + ex.Message);
        }
        return false;
    }

    public void Dispose()
    {
    }
}

/// <summary>
/// Controls the physical brightness of ONE monitor from its own thread, because DDC/CI and WMI are slow
/// (tens or hundreds of milliseconds) and must not block the UI or the mouse tracking.
/// Commands are coalesced: only the last pending one counts.
/// </summary>
internal sealed class HardwareBrightness
{
    private readonly string _key;
    private readonly IntPtr _hMonitor;
    private readonly string? _wmiPrefix;
    private readonly int? _recoverTo;

    private readonly Thread _thread;
    private readonly AutoResetEvent _signal = new(false);
    private readonly ManualResetEventSlim _done = new(false);
    private readonly object _gate = new();

    private (bool Dim, int Percent)? _pending;
    private bool _stop;
    private volatile string _status = "Checking brightness…";

    // Only touched from the worker thread.
    private IBrightnessBackend? _backend;
    private bool _dimmed;
    private int _base;
    private int _min;
    private int _max;

    /// <param name="key">Stable monitor key (for state.json).</param>
    /// <param name="recoverTo">Brightness to restore at startup if the previous session ended with the monitor dimmed.</param>
    public HardwareBrightness(string key, IntPtr hMonitor, string? wmiPrefix, int? recoverTo)
    {
        _key = key;
        _hMonitor = hMonitor;
        _wmiPrefix = wmiPrefix;
        _recoverTo = recoverTo;

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "Blinder.Brightness"
        };
        _thread.Start();
    }

    /// <summary>Descriptive text of the detected brightness control method.</summary>
    public string Status => _status;

    /// <summary>Requests dimming (dim = true, to <paramref name="percent"/> % of normal brightness) or restoring.</summary>
    public void Request(bool dim, int percent)
    {
        lock (_gate)
        {
            if (_stop)
                return;
            _pending = (dim, percent);
        }
        _signal.Set();
    }

    /// <summary>Restores brightness and ends the thread (does not block; use <see cref="WaitShutdown"/>).</summary>
    public void BeginShutdown()
    {
        lock (_gate)
        {
            _stop = true;
            _pending = null;
        }
        _signal.Set();
    }

    public bool WaitShutdown(int timeoutMs) => _done.Wait(timeoutMs);

    // ---------------------------------------------------------------- thread

    private void Run()
    {
        try
        {
            Probe();
            if (_backend == null)
                return;

            while (true)
            {
                _signal.WaitOne();

                (bool Dim, int Percent)? request;
                bool stop;
                lock (_gate)
                {
                    request = _pending;
                    _pending = null;
                    stop = _stop;
                }

                if (stop)
                    break;

                if (request is { } r)
                {
                    try
                    {
                        Execute(r.Dim, r.Percent);
                    }
                    catch (Exception ex)
                    {
                        AppPaths.Log("Error changing brightness: " + ex.Message);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Brightness thread: " + ex);
        }
        finally
        {
            try
            {
                RestoreIfDimmed();
            }
            catch (Exception ex)
            {
                AppPaths.Log("Could not restore brightness: " + ex.Message);
            }

            try
            {
                _backend?.Dispose();
            }
            catch
            {
                // ignored
            }
            _done.Set();
        }
    }

    private void Probe()
    {
        IBrightnessBackend? backend = DdcBackend.TryCreate(_hMonitor);
        backend ??= WmiBackend.TryCreate(_wmiPrefix);
        _backend = backend;

        if (backend == null)
        {
            _status = "no brightness control (overlay only)";
            return;
        }

        _status = "brightness via " + backend.Name;

        // Recovery after an abrupt shutdown, or after plugging back in a monitor that was unplugged while dimmed.
        // Until the restore succeeds the monitor counts as dimmed: its current (low) brightness is never taken
        // as the normal one, the saved value is not overwritten, and the restore is retried
        // (when the monitor is reactivated or on exit).
        if (_recoverTo is int recover)
        {
            _base = recover;
            _dimmed = true;
            RestoreIfDimmed();
            AppPaths.Log(_dimmed
                ? $"Could not restore brightness to {recover}; will retry ({_key})"
                : $"Brightness restored to {recover} ({_key})");
        }
    }

    private void Execute(bool dim, int percent)
    {
        var backend = _backend;
        if (backend == null)
            return;

        if (!dim)
        {
            RestoreIfDimmed();
            return;
        }

        if (!_dimmed || _max <= _min)
        {
            // The current brightness is read right before dimming, so whatever the user has adjusted is respected.
            // If the monitor already counts as dimmed (pending recovery), its normal brightness is _base and only the limits are missing.
            if (!backend.TryGet(out int current, out int min, out int max))
                return;
            _min = min;
            _max = max;
            if (!_dimmed)
            {
                _base = current;
                StateStore.Set(_key, _base);
            }
        }

        double fraction = Math.Clamp(percent, 0, 100) / 100.0;
        int target = _min + (int)Math.Round((_base - _min) * fraction);
        target = Math.Clamp(target, _min, _max);

        if (backend.TrySet(target))
            _dimmed = true;
        else if (!_dimmed)
            StateStore.Remove(_key);
    }

    private void RestoreIfDimmed()
    {
        if (!_dimmed || _backend == null)
            return;

        if (_backend.TrySet(_base) || _backend.TrySet(_base))
        {
            _dimmed = false;
            StateStore.Remove(_key);
        }
    }
}
