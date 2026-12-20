using System.Diagnostics;
using System.Text;

namespace Blinder;

/// <summary>
/// Detecta si la ventana en primer plano (juego, vídeo, navegador en F11...) ocupa un monitor entero
/// y, en ese caso, en qué monitor está. No depende de que el juego use DirectX en pantalla completa
/// exclusiva: también reconoce ventanas sin bordes, vídeo a pantalla completa en navegadores y apps UWP.
/// Debe usarse desde el hilo de la interfaz.
/// </summary>
internal sealed class FullscreenWatcher
{
    // La ventana debe mantenerse así un rato antes de contar (evita falsos positivos con Alt+Tab,
    // animaciones de ventana, lanzadores...) y dejar de estarlo un rato antes de soltarse.
    private const long EnterDelayMs = 600;
    private const long ExitDelayMs = 400;

    private const int ExactTolerance = 2;       // píxeles de diferencia admitidos con el rectángulo del monitor
    private const int StreamingTolerance = 8;   // clientes de juego en la nube: algo más permisivo

    // Valores de QUERY_USER_NOTIFICATION_STATE que Windows devuelve con una aplicación a pantalla completa.
    private const int QunsBusy = 2;
    private const int QunsRunningD3dFullScreen = 3;

    private enum Verdict { NotFullscreen, Neutral, Fullscreen }

    private readonly record struct Probe(Verdict Verdict, IntPtr Window, IntPtr Monitor, string Description);

    private static readonly Probe ProbeNone = new(Verdict.NotFullscreen, IntPtr.Zero, IntPtr.Zero, "");
    private static readonly Probe ProbeNeutral = new(Verdict.Neutral, IntPtr.Zero, IntPtr.Zero, "");

    // El escritorio en primer plano sí cuenta como «salir de la pantalla completa»: has hecho clic fuera.
    private static readonly HashSet<string> DesktopClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW"
    };

    // Ventanas del sistema o de Blinder que se pasan al primer plano un momento (clic en la barra de tareas,
    // Alt+Tab, menú Inicio, la propia ventana de ajustes...). No dicen nada sobre la pantalla completa:
    // se mantiene el estado anterior.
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

    // Clientes que muestran una partida transmitida desde la nube. Se les aplica una regla algo más
    // permisiva (ver Detect) porque no hay documentación pública de cómo crean su ventana a pantalla completa.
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

    /// <summary>Monitor con una aplicación a pantalla completa (ya confirmada), o IntPtr.Zero.</summary>
    public IntPtr MonitorHandle { get; private set; }

    /// <summary>Descripción de la aplicación detectada: proceso y clase de ventana.</summary>
    public string Description { get; private set; } = "";

    /// <summary>Análisis de la última ventana en primer plano (para la ventana de ajustes y el diagnóstico).</summary>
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

        // Ventana neutra (barra de tareas, Alt+Tab, la ventana de ajustes...): no cambia nada.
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
                AppPaths.Log("Pantalla completa detectada: " + Description);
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
                AppPaths.Log("Pantalla completa terminada: " + Description);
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
            return ProbeNeutral;   // Windows pasa un instante sin ventana en primer plano al cambiar entre ventanas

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

        // Ventanas de aplicaciones UWP suspendidas o de otros escritorios virtuales.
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

        // 1) Rectángulo igual al del monitor: pantalla completa exclusiva, sin bordes, F11 en navegadores,
        //    reproductores de vídeo y apps UWP. Una ventana maximizada normal NO coincide: Windows le
        //    añade un marco invisible que la hace sobresalir ~8 px (o no cubre la barra de tareas).
        if (Math.Abs(rect.Left - mon.Left) <= ExactTolerance
            && Math.Abs(rect.Top - mon.Top) <= ExactTolerance
            && Math.Abs(rect.Right - mon.Right) <= ExactTolerance
            && Math.Abs(rect.Bottom - mon.Bottom) <= ExactTolerance)
        {
            reason = "rectángulo igual al del monitor";
        }
        // 2) Ventana sin barra de título que cubre el monitor y sobresale un poco.
        else if (!hasCaption && Covers(rect, mon, 0))
        {
            reason = "sin barra de título y cubre el monitor";
        }
        // 3) Clientes de juego en la nube: tolerancia mayor y se admite barra de título si no está maximizada.
        else if (streaming && Covers(rect, mon, StreamingTolerance) && !NativeMethods.IsZoomed(hwnd))
        {
            reason = "cliente de juegos en la nube";
        }
        // 4) Respaldo: la propia Windows (la que decide si silenciar notificaciones) dice que hay una
        //    aplicación a pantalla completa y la ventana en primer plano ocupa casi todo su monitor.
        else if (coverage >= 0.8 && WindowsReportsFullscreen())
        {
            reason = "Windows indica pantalla completa";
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

    /// <summary>Registra qué se ha decidido para cada ventana en primer plano (una línea por cambio, no por sondeo).</summary>
    private void LogForeground(IntPtr hwnd, string process, string className, int style,
        NativeMethods.RECT rect, Rectangle mon, int index, double coverage, string? reason)
    {
        int bucket = coverage >= 0.99 ? 2 : coverage >= 0.9 ? 1 : 0;
        string key = $"{hwnd}|{reason != null}|{bucket}";
        if (key == _lastKey)
            return;
        _lastKey = key;

        string verdict = reason != null ? $"pantalla completa ({reason})" : "ventana normal";
        LastAnalysis = $"{process} ({className}) en el monitor {index + 1}: {verdict}, cubre el {coverage:P0}";
        AppPaths.Log($"Primer plano: proceso={process} clase={className} estilo=0x{style:X8} " +
                     $"ventana=({rect.Left},{rect.Top},{rect.Right},{rect.Bottom}) " +
                     $"monitor{index + 1}=({mon.Left},{mon.Top},{mon.Right},{mon.Bottom}) " +
                     $"cobertura={coverage:P0} → {verdict}");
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
