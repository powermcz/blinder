namespace Blinder;

/// <summary>A managed monitor: its dark overlay and its physical brightness control.</summary>
internal sealed class MonitorSlot
{
    private int _lastOverlayAlpha;
    private bool _lastHardwareDim;
    private int _lastHardwarePercent = -1;

    public MonitorSlot(MonitorDescriptor info, int? recoverBrightnessTo)
    {
        Info = info;
        Overlay = new OverlayForm();
        Hardware = new HardwareBrightness(info.Key, info.Handle, info.WmiPrefix, recoverBrightnessTo);
    }

    public MonitorDescriptor Info { get; }
    public OverlayForm Overlay { get; }
    public HardwareBrightness Hardware { get; }

    /// <summary>Dims or restores this monitor according to the settings. Only acts if something has changed.</summary>
    public void Apply(bool dim, BlinderSettings settings)
    {
        int alpha = dim && settings.UseOverlay
            ? (int)Math.Round(settings.OverlayDarkness / 100.0 * 255)
            : 0;

        if (alpha != _lastOverlayAlpha)
        {
            _lastOverlayAlpha = alpha;
            Overlay.SetTarget(Info.Bounds, alpha, settings.FadeMs);
        }

        bool hardwareDim = dim && settings.UseHardwareBrightness;
        int percent = settings.HardwareBrightnessPercent;
        if (hardwareDim != _lastHardwareDim || (hardwareDim && percent != _lastHardwarePercent))
        {
            _lastHardwareDim = hardwareDim;
            _lastHardwarePercent = percent;
            Hardware.Request(hardwareDim, percent);
        }
    }

    public void KeepOnTop() => Overlay.KeepOnTop();
}
