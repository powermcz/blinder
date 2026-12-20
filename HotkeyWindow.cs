namespace Blinder;

/// <summary>Hidden window that receives a global hotkey. Each hotkey uses its own instance.</summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private readonly int _id;
    private bool _disposed;

    public HotkeyWindow(uint modifiers, uint virtualKey, int id = 0xB11D)
    {
        _id = id;
        CreateHandle(new CreateParams());
        Registered = NativeMethods.RegisterHotKey(Handle, _id, modifiers | NativeMethods.MOD_NOREPEAT, virtualKey);
    }

    /// <summary>false if another application had already registered this hotkey.</summary>
    public bool Registered { get; }

    public event Action? Pressed;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == _id)
            Pressed?.Invoke();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (Handle != IntPtr.Zero)
        {
            NativeMethods.UnregisterHotKey(Handle, _id);
            DestroyHandle();
        }
    }
}
