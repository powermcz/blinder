using System.Diagnostics;
using System.Text;

namespace Blinder;

/// <summary>
/// Detects whether the foreground window (game, video, browser in F11...) fills an entire monitor
/// and, if so, which monitor it is on. It does not depend on the game using exclusive fullscreen DirectX:
/// it also recognizes borderless windows, fullscreen video in browsers and UWP apps.
/// Must be used from the UI thread.
/// </summary>
internal sealed class FullscreenWatcher
{
    // The window must stay like that for a moment before it counts (avoids false positives with Alt+Tab,
    // window animations, launchers...) and must stop being fullscreen for a moment before it is released.
    private const long EnterDelayMs = 600;
    private const long ExitDelayMs = 400;

    private const int ExactTolerance = 2;       // pixels of difference allowed against the monitor rectangle
    private const int StreamingTolerance = 8;   // cloud gaming clients: somewhat more permissive

    // QUERY_USER_NOTIFICATION_STATE values that Windows returns when an application is fullscreen.
    private const int QunsBusy = 2;
    private const int QunsRunningD3dFullScreen = 3;

    private enum Verdict { NotFullscreen, Neutral, Fullscreen }

    private readonly record struct Probe(Verdict Verdict, IntPtr Window, IntPtr Monitor, string Description);

    private static readonly Probe ProbeNone = new(Verdict.NotFullscreen, IntPtr.Zero, IntPtr.Zero, "");
    private static readonly Probe ProbeNeutral = new(Verdict.Neutral, IntPtr.Zero, IntPtr.Zero, "");

    // The desktop in the foreground does count as "leaving fullscreen": you clicked outside.
    private static readonly HashSet<string> DesktopClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW"
    };

    // System or Blinder windows that come to the foreground for a moment (taskbar click, Alt+Tab,
    // Start menu, Blinder's own settings window...). They say nothing about fullscreen:
    // the previous state is kept.
    private static readonly HashSet<string> NeutralClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskSwitcherWnd", "ForegroundStaging",
        "Windows.UI.Core.CoreWindow"
    };

    private static readonly HashSet<string> NeutralProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp", "TextInputHost"
    };

    // Clients that show a game streamed from the cloud. A somewhat more permissive rule is applied to them
    // (see Detect) because there is no public documentation on how they create their fullscreen window.
    private static readonly HashSet<string> StreamingClients = new(StringComparer.OrdinalIgnoreCase)
    {
        "GeForceNOW"
    };

    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly StringBuilder _classBuffer = new(256);

    private IntPtr _candidateWindow;
    private IntPtr _candidateMonitor;
    private string _candidateDescription = "";
    private long _candidateSinceMs;
    private long _noneSinceMs = -1;
    private string _lastKey = "";
    private uint _cachedPid;
    private string _cachedName = "";

    /// <summary>Monitor with a fullscreen application (already confirmed), or IntPtr.Zero.</summary>
    public IntPtr MonitorHandle { get; private set; }

    /// <summary>Description of the detected application: process and window class.</summary>
    public string Description { get; private set; } = "";

    /// <summary>Analysis of the last foreground window (for the settings window and diagnostics).</summary>
    public string LastAnalysis { get; private set; } = "";

    public void Reset()
    {
        MonitorHandle = IntPtr.Zero;
        Description = "";
        _candidateWindow = IntPtr.Zero;
        _candidateMonitor = IntPtr.Zero;
        _noneSinceMs = -1;
    }

    public void Update(long nowMs, IReadOnlyList<MonitorSlot> slots)
    {
        var probe = Detect(slots);

        // Neutral window (taskbar, Alt+Tab, the settings window...): nothing changes.
        if (probe.Verdict == Verdict.Neutral)
            return;

        if (probe.Verdict == Verdict.Fullscreen)
        {
            _noneSinceMs = -1;
            if (probe.Window != _candidateWindow || probe.Monitor != _candidateMonitor)
            {
                _candidateWindow = probe.Window;
                _candidateMonitor = probe.Monitor;
                _candidateDescription = probe.Description;
                _candidateSinceMs = nowMs;
            }

            if (nowMs - _candidateSinceMs >= EnterDelayMs && MonitorHandle != probe.Monitor)
            {
                MonitorHandle = probe.Monitor;
                Description = _candidateDescription;
                AppPaths.Log("Fullscreen detected: " + Description);
            }
            return;
        }

        _candidateWindow = IntPtr.Zero;
        _candidateMonitor = IntPtr.Zero;

        if (MonitorHandle != IntPtr.Zero)
        {
            if (_noneSinceMs < 0)
            {
                _noneSinceMs = nowMs;
            }
            else if (nowMs - _noneSinceMs >= ExitDelayMs)
            {
                AppPaths.Log("Fullscreen ended: " + Description);
                MonitorHandle = IntPtr.Zero;
                Description = "";
                _noneSinceMs = -1;
            }
        }
    }

    private Probe Detect(IReadOnlyList<MonitorSlot> slots)
    {
        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return ProbeNeutral;   // Windows spends a moment with no foreground window when switching between windows

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == _ownPid)
            return ProbeNeutral;

        string className = GetClassName(hwnd);
        if (DesktopClasses.Contains(className))
            return ProbeNone;
        if (NeutralClasses.Contains(className))
            return ProbeNeutral;

        string process = GetProcessName(pid);
        if (NeutralProcesses.Contains(process))
            return ProbeNeutral;

        if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
            return ProbeNone;

        // Windows of suspended UWP apps or of other virtual desktops.
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return ProbeNone;

        if (!NativeMethods.GetWindowRect(hwnd, out var rect))
            return ProbeNone;

        IntPtr hMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        int index = -1;
        Rectangle mon = Rectangle.Empty;
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Info.Handle == hMonitor)
            {
                index = i;
                mon = slots[i].Info.Bounds;
                break;
            }
        }
        if (index < 0 || mon.Width <= 0 || mon.Height <= 0)
            return ProbeNone;

        int style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_STYLE);
        bool hasCaption = (style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION;
        bool streaming = StreamingClients.Contains(process);
        double coverage = CoverageOf(rect, mon);

        string? reason = null;

        // 1) Rectangle equal to the monitor's: exclusive fullscreen, borderless, F11 in browsers,
        //    video players and UWP apps. A normal maximized window does NOT match: Windows adds an
        //    invisible frame that makes it stick out ~8 px (or it does not cover the taskbar).
        if (Math.Abs(rect.Left - mon.Left) <= ExactTolerance
            && Math.Abs(rect.Top - mon.Top) <= ExactTolerance
            && Math.Abs(rect.Right - mon.Right) <= ExactTolerance
            && Math.Abs(rect.Bottom - mon.Bottom) <= ExactTolerance)
        {
            reason = "rectangle equals the monitor's";
        }
        // 2) Window without a title bar that covers the monitor and sticks out a little.
        else if (!hasCaption && Covers(rect, mon, 0))
        {
            reason = "no title bar and covers the monitor";
        }
        // 3) Cloud gaming clients: larger tolerance, and a title bar is accepted if the window is not maximized.
        else if (streaming && Covers(rect, mon, StreamingTolerance) && !NativeMethods.IsZoomed(hwnd))
        {
            reason = "cloud gaming client";
        }
        // 4) Fallback: Windows itself (which decides whether to silence notifications) says an
        //    application is fullscreen and the foreground window takes up almost its entire monitor.
        else if (coverage >= 0.8 && WindowsReportsFullscreen())
        {
            reason = "Windows reports fullscreen";
        }

        LogForeground(hwnd, process, className, style, rect, mon, index, coverage, reason);

        return reason == null
            ? ProbeNone
            : new Probe(Verdict.Fullscreen, hwnd, hMonitor, $"{process} ({className})");
    }

    private static bool WindowsReportsFullscreen()
    {
        try
        {
            return NativeMethods.SHQueryUserNotificationState(out int state) == 0
                && (state == QunsBusy || state == QunsRunningD3dFullScreen);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Logs what was decided for each foreground window (one line per change, not per poll).</summary>
    private void LogForeground(IntPtr hwnd, string process, string className, int style,
        NativeMethods.RECT rect, Rectangle mon, int index, double coverage, string? reason)
    {
        int bucket = coverage >= 0.99 ? 2 : coverage >= 0.9 ? 1 : 0;
        string key = $"{hwnd}|{reason != null}|{bucket}";
        if (key == _lastKey)
            return;
        _lastKey = key;

        string verdict = reason != null ? $"fullscreen ({reason})" : "normal window";
        LastAnalysis = $"{process} ({className}) on monitor {index + 1}: {verdict}, covers {coverage:P0}";
        AppPaths.Log($"Foreground: process={process} class={className} style=0x{style:X8} " +
                     $"window=({rect.Left},{rect.Top},{rect.Right},{rect.Bottom}) " +
                     $"monitor{index + 1}=({mon.Left},{mon.Top},{mon.Right},{mon.Bottom}) " +
                     $"coverage={coverage:P0} → {verdict}");
    }

    private static double CoverageOf(NativeMethods.RECT rect, Rectangle mon)
    {
        int ix = Math.Max(0, Math.Min(rect.Right, mon.Right) - Math.Max(rect.Left, mon.Left));
        int iy = Math.Max(0, Math.Min(rect.Bottom, mon.Bottom) - Math.Max(rect.Top, mon.Top));
        return (double)ix * iy / ((double)mon.Width * mon.Height);
    }

    private static bool Covers(NativeMethods.RECT rect, Rectangle mon, int tolerance) =>
        rect.Left <= mon.Left + tolerance
        && rect.Top <= mon.Top + tolerance
        && rect.Right >= mon.Right - tolerance
        && rect.Bottom >= mon.Bottom - tolerance;

    private string GetClassName(IntPtr hwnd)
    {
        _classBuffer.Clear();
        int length = NativeMethods.GetClassName(hwnd, _classBuffer, _classBuffer.Capacity);
        return length > 0 ? _classBuffer.ToString() : "";
    }

    private string GetProcessName(uint pid)
    {
        if (pid == _cachedPid)
            return _cachedName;

        string name;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName;
        }
        catch
        {
            name = "?";
        }

        _cachedPid = pid;
        _cachedName = name;
        return name;
    }
}
