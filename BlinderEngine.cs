using System.Diagnostics;
using Microsoft.Win32;
using WinTimer = System.Windows.Forms.Timer;

namespace Blinder;

/// <summary>
/// Núcleo de Blinder: decide qué monitor se mantiene brillante y atenúa todos los demás,
/// tanto con una capa oscura como bajando su brillo físico.
/// Hay dos modos independientes que deciden qué monitor se mantiene brillante:
///  - Seguimiento del ratón (ajuste Enabled): el monitor activo es el que tiene el ratón.
///  - Pantalla completa (ajuste DimOnFullscreen): el monitor con un juego o vídeo a pantalla completa es el activo,
///    esté donde esté el ratón y aunque el seguimiento del ratón esté desactivado; al terminar, todo vuelve a como estaba.
/// Debe crearse y usarse desde el hilo de la interfaz.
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
    private MonitorSlot? _active;      // monitor que se mantiene brillante
    private MonitorSlot? _candidate;   // monitor al que ha pasado el ratón, pendiente del retardo
    private long _candidateSinceMs;
    private bool _forceRebuild;
    private bool _disposed;

    public BlinderEngine(BlinderSettings settings)
    {
        _settings = settings;

        // Fuerza la creación del manejador en el hilo de la interfaz para poder hacer BeginInvoke desde otros hilos.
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
        AppPaths.Log($"Blinder iniciado: {_slots.Count} monitores, activado={_settings.Enabled}, " +
                     $"atenuar con pantalla completa={_settings.DimOnFullscreen}");
        _poll.Start();
        _topmost.Start();
        _fullscreenTimer.Start();
    }

    // ------------------------------------------------------------------ API

    /// <summary>Aplica ajustes nuevos (o cambios de activado/pausa) de inmediato.</summary>
    public void ApplySettings(BlinderSettings settings)
    {
        _settings = settings;
        if (!settings.DimOnFullscreen)
            _fullscreen.Reset();
        // Sin seguimiento del ratón solo puede haber monitor activo si hay una pantalla completa fijándolo.
        if (!settings.Enabled && FindSlot(_fullscreen.MonitorHandle) == null)
        {
            _active = null;
            _candidate = null;
        }
        ApplyAll();
    }

    /// <summary>Una línea descriptiva por monitor (y por la pantalla completa detectada), para la ventana de ajustes.</summary>
    public IReadOnlyList<string> Describe()
    {
        var lines = new List<string>();
        int n = 1;
        foreach (var slot in _slots)
        {
            var b = slot.Info.Bounds;
            string marker = ReferenceEquals(slot, _active) ? "● " : "○ ";
            string primary = slot.Info.IsPrimary ? " (principal)" : "";
            lines.Add($"{marker}Monitor {n}: {slot.Info.FriendlyName} {b.Width}×{b.Height}{primary} · {slot.Hardware.Status}");
            n++;
        }

        if (_slots.Count == 0)
        {
            lines.Add("No se detectó ningún monitor.");
        }
        else if (_slots.Count == 1)
        {
            lines.Add("Solo hay un monitor conectado: no hay nada que atenuar.");
        }
        else if (_settings.DimOnFullscreen)
        {
            var pinned = FindSlot(_fullscreen.MonitorHandle);
            lines.Add(pinned == null
                ? "Pantalla completa: ninguna detectada"
                : $"Pantalla completa: {_fullscreen.Description} → monitor {_slots.IndexOf(pinned) + 1}");
            if (_fullscreen.LastAnalysis.Length > 0)
                lines.Add("Última ventana analizada: " + _fullscreen.LastAnalysis);
        }
        return lines;
    }

    // ------------------------------------------------------------ bucle

    private void Tick()
    {
        if (_disposed || _slots.Count < 2)
            return;

        // Un juego o vídeo a pantalla completa fija el monitor activo, esté donde esté el ratón
        // y esté o no activado el seguimiento del ratón.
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
            // Sin seguimiento del ratón y sin pantalla completa: todos los monitores iluminados.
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
        // _active solo está definido si hay seguimiento del ratón o una pantalla completa fijándolo.
        bool canDim = _slots.Count > 1 && _active != null;
        foreach (var slot in _slots)
            slot.Apply(canDim && !ReferenceEquals(slot, _active), _settings);
    }

    // ------------------------------------------------- cambios del sistema

    /// <param name="force">
    /// true: reconstruye siempre (arranque, reanudación, desbloqueo, cuando conviene reponer brillo y capas).
    /// false: solo si la lista de monitores o sus rectángulos han cambiado de verdad.
    /// </param>
    private void Rebuild(bool force)
    {
        if (_disposed)
            return;

        var monitors = MonitorEnumerator.Enumerate();

        // Muchos eventos de pantalla (HDR, tasa de refresco, juegos que tocan el modo de vídeo) no cambian nada
        // que nos afecte: entonces no se toca el brillo ni las capas, para no generar tráfico DDC/CI en mitad de una partida.
        if (!force && _slots.Count == monitors.Count && _slots.Select(s => s.Info).SequenceEqual(monitors))
            return;

        ShutdownSlots();
        _fullscreen.Reset();

        var saved = StateStore.LoadAll();
        StateStore.Prune(monitors.Select(m => m.Key));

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
            // La aplicación se está cerrando.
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

    /// <summary>Cierre de sesión o apagado: restaura el brillo aunque no haya tiempo de cerrar con calma.</summary>
    private void OnSessionEnding(object sender, SessionEndingEventArgs e)
    {
        var slots = _slots.ToArray();
        foreach (var slot in slots)
            slot.Hardware.BeginShutdown();
        foreach (var slot in slots)
            slot.Hardware.WaitShutdown(3000);
    }

    // --------------------------------------------------------- limpieza

    private void ShutdownSlots()
    {
        // Primero se pide a todos que restauren su brillo (en paralelo) y luego se espera.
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
