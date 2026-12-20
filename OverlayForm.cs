using System.Diagnostics;
using WinTimer = System.Windows.Forms.Timer;

namespace Blinder;

/// <summary>
/// Ventana negra sin bordes que cubre un monitor entero. Es translúcida (alfa variable),
/// siempre encima y "transparente" al ratón y al foco: los clics y el teclado atraviesan
/// la capa como si no existiera.
/// </summary>
internal sealed class OverlayForm : Form
{
    private readonly WinTimer _anim = new() { Interval = 15 };
    private readonly Stopwatch _clock = new();
    private int _current;   // alfa actual 0-255
    private int _from;
    private int _to;
    private int _duration;

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.Black;
        AutoScaleMode = AutoScaleMode.None;
        _anim.Tick += (_, _) => Step();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                        | NativeMethods.WS_EX_TRANSPARENT
                        | NativeMethods.WS_EX_NOACTIVATE
                        | NativeMethods.WS_EX_TOOLWINDOW
                        | NativeMethods.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyAlpha(_current);
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case NativeMethods.WM_DPICHANGED:
                // No dejar que WinForms reescale la ventana: el tamaño lo fijamos nosotros en píxeles físicos.
                return;
            case NativeMethods.WM_NCHITTEST:
                m.Result = (IntPtr)NativeMethods.HTTRANSPARENT;
                return;
            case NativeMethods.WM_MOUSEACTIVATE:
                m.Result = (IntPtr)NativeMethods.MA_NOACTIVATE;
                return;
        }
        base.WndProc(ref m);
    }

    /// <summary>
    /// Lleva la capa hacia el alfa indicado (0 = invisible, 255 = negro opaco),
    /// cubriendo exactamente <paramref name="bounds"/>.
    /// </summary>
    public void SetTarget(Rectangle bounds, int alpha, int durationMs)
    {
        alpha = Math.Clamp(alpha, 0, 255);

        if (alpha == 0 && !Visible)
        {
            _anim.Stop();
            _current = 0;
            return;
        }

        if (!Visible)
        {
            if (!IsHandleCreated)
                Bounds = bounds;
            Show();
        }
        Place(bounds);

        if (durationMs <= 0)
        {
            _anim.Stop();
            ApplyAlpha(alpha);
            if (alpha == 0)
                Hide();
            return;
        }

        _from = _current;
        _to = alpha;
        _duration = durationMs;
        _clock.Restart();
        _anim.Start();
    }

    /// <summary>Vuelve a poner la capa por encima (p. ej. si la barra de tareas la ha tapado).</summary>
    public void KeepOnTop()
    {
        if (Visible && IsHandleCreated)
        {
            NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    private void Place(Rectangle b)
    {
        if (!IsHandleCreated)
            return;
        NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, b.X, b.Y, b.Width, b.Height,
            NativeMethods.SWP_NOACTIVATE);
    }

    private void ApplyAlpha(int alpha)
    {
        _current = alpha;
        if (IsHandleCreated)
            NativeMethods.SetLayeredWindowAttributes(Handle, 0, (byte)alpha, NativeMethods.LWA_ALPHA);
    }

    private void Step()
    {
        double t = _duration <= 0 ? 1.0 : Math.Min(1.0, _clock.ElapsedMilliseconds / (double)_duration);
        double eased = t * t * (3 - 2 * t);   // smoothstep
        ApplyAlpha((int)Math.Round(_from + (_to - _from) * eased));

        if (t >= 1.0)
        {
            _anim.Stop();
            if (_to == 0)
                Hide();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _anim.Stop();
            _anim.Dispose();
        }
        base.Dispose(disposing);
    }
}
