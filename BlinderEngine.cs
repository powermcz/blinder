using System.Diagnostics;
using Microsoft.Win32;
using WinTimer = System.Windows.Forms.Timer;

namespace Blinder;

/// <summary>
/// Blinder's core: decides which monitor stays bright and dims all the others,
/// both with a dark overlay and by lowering their physical brightness.
/// Two independent modes decide which monitor stays bright:
///  - Mouse tracking (Enabled setting): the active monitor is the one with the mouse.
///  - Fullscreen (DimOnFullscreen setting): the monitor with a fullscreen game or video is the active one,
///    wherever the mouse is and even if mouse tracking is off; when it ends, everything goes back to how it was.
/// Must be created and used from the UI thread.
/// </summary>
internal sealed class BlinderEngine : IDisposable
{
    private readonly Control _marshal = new();
    private readonly WinTimer _poll = new() { Interval = 40 };
    private readonly WinTimer _topmost = new() { Interval = 1000 };
    private readonly WinTimer _rebuildTimer = new() { Interval = 700 };
    private readonly WinTimer _fullscreenTimer = new() { Interval = 250 };
    private readonly FullscreenWatcher _fullscreen = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<MonitorSlot> _slots = new();

    private BlinderSettings _settings;
    private MonitorSlot? _active;      // monitor that stays bright
    private MonitorSlot? _candidate;   // monitor the mouse has moved to, waiting for the delay
    private long _candidateSinceMs;
    private bool _forceRebuild;
    private bool _disposed;

    public BlinderEngine(BlinderSettings settings)
    {
        _settings = settings;

        // Forces the handle to be created on the UI thread so BeginInvoke can be called from other threads.
        _ = _marshal.Handle;

        _poll.Tick += (_, _) => Tick();
        _topmost.Tick += (_, _) =>
        {
            foreach (var slot in _slots)
                slot.KeepOnTop();
        };
        _rebuildTimer.Tick += (_, _) =>
        {
            _rebuildTimer.Stop();
            bool force = _forceRebuild;
            _forceRebuild = false;
            Rebuild(force);
        };
        _fullscreenTimer.Tick += (_, _) => UpdateFullscreen();

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.SessionEnding += OnSessionEnding;

        Rebuild(force: true);
        AppPaths.Log($"Blinder started: {_slots.Count} monitors, enabled={_settings.Enabled}, " +
                     $"dim on fullscreen={_settings.DimOnFullscreen}");
        _poll.Start();
        _topmost.Start();
        _fullscreenTimer.Start();
    }

    // ------------------------------------------------------------------ API

    /// <summary>Applies new settings (or enabled/paused changes) immediately.</summary>
    public void ApplySettings(BlinderSettings settings)
    {
        _settings = settings;
        if (!settings.DimOnFullscreen)
            _fullscreen.Reset();
        // Without mouse tracking there can only be an active monitor if a fullscreen app is pinning it.
        if (!settings.Enabled && FindSlot(_fullscreen.MonitorHandle) == null)
        {
            _active = null;
            _candidate = null;
        }
        ApplyAll();
    }

    /// <summary>One descriptive line per monitor (and one for the detected fullscreen app), for the settings window.</summary>
    public IReadOnlyList<string> Describe()
    {
        var lines = new List<string>();
        int n = 1;
        foreach (var slot in _slots)
        {
            var b = slot.Info.Bounds;
            string marker = ReferenceEquals(slot, _active) ? "● " : "○ ";
            string primary = slot.Info.IsPrimary ? " (primary)" : "";
            lines.Add($"{marker}Monitor {n}: {slot.Info.FriendlyName} {b.Width}×{b.Height}{primary} · {slot.Hardware.Status}");
            n++;
        }

        if (_slots.Count == 0)
        {
            lines.Add("No monitor detected.");
        }
        else if (_slots.Count == 1)
        {
            lines.Add("Only one monitor is connected: there is nothing to dim.");
        }
        else if (_settings.DimOnFullscreen)
        {
            var pinned = FindSlot(_fullscreen.MonitorHandle);
            lines.Add(pinned == null
                ? "Fullscreen: none detected"
                : $"Fullscreen: {_fullscreen.Description} → monitor {_slots.IndexOf(pinned) + 1}");
            if (_fullscreen.LastAnalysis.Length > 0)
                lines.Add("Last window analyzed: " + _fullscreen.LastAnalysis);
        }
        return lines;
    }

    // ------------------------------------------------------------ loop

    private void Tick()
    {
        if (_disposed || _slots.Count < 2)
            return;

        // A fullscreen game or video pins the active monitor, wherever the mouse is
        // and whether or not mouse tracking is on.
        var pinned = FindSlot(_fullscreen.MonitorHandle);
        if (pinned != null)
        {
            _candidate = null;
            if (!ReferenceEquals(pinned, _active))
                Activate(pinned);
            return;
        }

        if (!_settings.Enabled)
        {
            // No mouse tracking and no fullscreen app: all monitors lit.
            if (_active != null)
            {
                _active = null;
                _candidate = null;
                ApplyAll();
            }
            return;
        }

        if (!NativeMethods.GetCursorPos(out var point))
            return;

        IntPtr hMonitor = NativeMethods.MonitorFromPoint(point, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var under = FindSlot(hMonitor);
        if (under == null)
            return;

        if (ReferenceEquals(under, _active))
        {
            _candidate = null;
            return;
        }

        if (_active == null || _settings.SwitchDelayMs <= 0)
        {
            Activate(under);
            return;
        }

        long now = _clock.ElapsedMilliseconds;
        if (!ReferenceEquals(_candidate, under))
        {
            _candidate = under;
            _candidateSinceMs = now;
            return;
        }

        if (now - _candidateSinceMs >= _settings.SwitchDelayMs)
            Activate(under);
    }

    private MonitorSlot? FindSlot(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero)
            return null;
        foreach (var slot in _slots)
        {
            if (slot.Info.Handle == hMonitor)
                return slot;
        }
        return null;
    }

    private void UpdateFullscreen()
    {
        if (_disposed)
            return;

        if (!_settings.DimOnFullscreen || _slots.Count < 2)
        {
            _fullscreen.Reset();
            return;
        }

        _fullscreen.Update(_clock.ElapsedMilliseconds, _slots);
    }

    private void Activate(MonitorSlot slot)
    {
        _active = slot;
        _candidate = null;
        ApplyAll();
    }

    private void ApplyAll()
    {
        // _active is only set if there is mouse tracking or a fullscreen app pinning it.
        bool canDim = _slots.Count > 1 && _active != null;
        foreach (var slot in _slots)
            slot.Apply(canDim && !ReferenceEquals(slot, _active), _settings);
    }

    // ------------------------------------------------- system changes

    /// <param name="force">
    /// true: always rebuild (startup, resume, unlock, whenever brightness and overlays need to be restored).
    /// false: only if the monitor list or their rectangles have really changed.
    /// </param>
    private void Rebuild(bool force)
    {
        if (_disposed)
            return;

        var monitors = MonitorEnumerator.Enumerate();

        // Many display events (HDR, refresh rate, games touching the video mode) change nothing that affects us:
        // in that case brightness and overlays are left alone, to avoid DDC/CI traffic in the middle of a game.
        if (!force && _slots.Count == monitors.Count && _slots.Select(s => s.Info).SequenceEqual(monitors))
            return;

        ShutdownSlots();
        _fullscreen.Reset();

        // Entries for disconnected monitors are kept on purpose: if one was unplugged while dimmed, its brightness
        // could not be restored (it no longer responds) and its normal value is needed when it is plugged back in.
        var saved = StateStore.LoadAll();

        foreach (var info in monitors)
        {
            int? recover = saved.TryGetValue(info.Key, out int value) ? value : null;
            _slots.Add(new MonitorSlot(info, recover));
        }

        _active = null;
        _candidate = null;
        ApplyAll();
        Tick();
    }

    private void ScheduleRebuild(bool force)
    {
        if (_disposed)
            return;
        _forceRebuild |= force;
        _rebuildTimer.Stop();
        _rebuildTimer.Start();
    }

    private void PostToUi(Action action)
    {
        try
        {
            if (!_disposed && _marshal.IsHandleCreated)
                _marshal.BeginInvoke(action);
        }
        catch
        {
            // The application is shutting down.
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => PostToUi(() => ScheduleRebuild(false));

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            PostToUi(() => ScheduleRebuild(true));
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock)
            PostToUi(() => ScheduleRebuild(true));
    }

    /// <summary>Logoff or shutdown: restores brightness even if there is no time to close calmly.</summary>
    private void OnSessionEnding(object sender, SessionEndingEventArgs e)
    {
        var slots = _slots.ToArray();
        foreach (var slot in slots)
            slot.Hardware.BeginShutdown();
        foreach (var slot in slots)
            slot.Hardware.WaitShutdown(3000);
    }

    // --------------------------------------------------------- cleanup

    private void ShutdownSlots()
    {
        // First everyone is asked to restore their brightness (in parallel), then we wait.
        foreach (var slot in _slots)
            slot.Hardware.BeginShutdown();
        foreach (var slot in _slots)
            slot.Hardware.WaitShutdown(5000);
        foreach (var slot in _slots)
            slot.Overlay.Dispose();
        _slots.Clear();
        _active = null;
        _candidate = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.SessionEnding -= OnSessionEnding;

        _poll.Stop();
        _topmost.Stop();
        _rebuildTimer.Stop();
        _fullscreenTimer.Stop();

        ShutdownSlots();
        _disposed = true;

        _poll.Dispose();
        _topmost.Dispose();
        _rebuildTimer.Dispose();
        _fullscreenTimer.Dispose();
        _marshal.Dispose();
    }
}
