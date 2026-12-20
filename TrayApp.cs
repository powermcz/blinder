namespace Blinder;

/// <summary>Tray application: icon, menu, global hotkeys and settings window.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly BlinderSettings _settings;
    private readonly BlinderEngine _engine;
    private readonly NotifyIcon _tray;
    private readonly Icon _iconOn;
    private readonly Icon _iconOff;
    private readonly ToolStripMenuItem _miEnabled;
    private readonly ToolStripMenuItem _miFullscreen;
    private readonly ToolStripMenuItem _miAutoStart;
    private readonly HotkeyWindow _hotkey;             // Ctrl+Alt+B: mouse tracking
    private readonly HotkeyWindow _hotkeyFullscreen;   // Ctrl+Alt+G: dim on fullscreen

    private SettingsForm? _form;
    private bool _cleanedUp;

    public TrayApp()
    {
        _settings = BlinderSettings.Load();
        _iconOn = TrayIcons.Create(active: true);
        _iconOff = TrayIcons.Create(active: false);

        _miEnabled = new ToolStripMenuItem("Dim based on the mouse") { ShortcutKeyDisplayString = "Ctrl+Alt+B" };
        _miEnabled.Click += (_, _) => SetEnabled(!_settings.Enabled);

        _miFullscreen = new ToolStripMenuItem("Dim with fullscreen games and video") { ShortcutKeyDisplayString = "Ctrl+Alt+G" };
        _miFullscreen.Click += (_, _) =>
        {
            _settings.DimOnFullscreen = !_settings.DimOnFullscreen;
            OnSettingsChanged();
        };

        var miSettings = new ToolStripMenuItem("Settings…");
        miSettings.Click += (_, _) => ShowSettings();

        _miAutoStart = new ToolStripMenuItem("Start with Windows");
        _miAutoStart.Click += (_, _) =>
        {
            AutoStart.Set(!AutoStart.IsEnabled);
            UpdateUi();
        };

        var miExit = new ToolStripMenuItem("Exit");
        miExit.Click += (_, _) => ExitApp();

        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[]
        {
            _miEnabled,
            _miFullscreen,
            miSettings,
            new ToolStripSeparator(),
            _miAutoStart,
            new ToolStripSeparator(),
            miExit
        });

        _tray = new NotifyIcon
        {
            Icon = _iconOn,
            Text = "Blinder",
            ContextMenuStrip = menu,
            Visible = true
        };
        // A left click on the icon pauses or resumes dimming. Settings are in the context menu.
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                SetEnabled(!_settings.Enabled);
        };

        _engine = new BlinderEngine(_settings);

        _hotkey = new HotkeyWindow(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, (uint)Keys.B);
        _hotkey.Pressed += () => SetEnabled(!_settings.Enabled);

        // The fullscreen hotkey has no other visible feedback, so it confirms the new state with a balloon.
        _hotkeyFullscreen = new HotkeyWindow(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, (uint)Keys.G, id: 0xB11E);
        _hotkeyFullscreen.Pressed += () =>
        {
            _settings.DimOnFullscreen = !_settings.DimOnFullscreen;
            OnSettingsChanged();
            _tray.ShowBalloonTip(1500, "Blinder",
                _settings.DimOnFullscreen
                    ? "Dim on fullscreen: enabled"
                    : "Dim on fullscreen: disabled",
                ToolTipIcon.Info);
        };

        UpdateUi();

        bool launchedByAutostart = Environment.GetCommandLineArgs().Contains("--autostart");
        var failedHotkeys = new List<string>();
        if (!_hotkey.Registered)
            failedHotkeys.Add("Ctrl+Alt+B");
        if (!_hotkeyFullscreen.Registered)
            failedHotkeys.Add("Ctrl+Alt+G");

        if (failedHotkeys.Count > 0)
        {
            _tray.ShowBalloonTip(5000, "Blinder",
                $"Could not register {string.Join(" and ", failedHotkeys)} (another application is using it). Everything else works normally.",
                ToolTipIcon.Warning);
        }
        else if (!launchedByAutostart)
        {
            _tray.ShowBalloonTip(3000, "Blinder",
                "Running in the system tray. Click the icon to pause or resume; right-click for settings.",
                ToolTipIcon.Info);
        }
    }

    private void SetEnabled(bool enabled)
    {
        _settings.Enabled = enabled;
        _settings.Save();
        _engine.ApplySettings(_settings);
        UpdateUi();
    }

    private void OnSettingsChanged()
    {
        _settings.Normalize();
        _settings.Save();
        _engine.ApplySettings(_settings);
        UpdateUi();
    }

    private void UpdateUi()
    {
        _miEnabled.Checked = _settings.Enabled;
        _miFullscreen.Checked = _settings.DimOnFullscreen;
        _miAutoStart.Checked = AutoStart.IsEnabled;
        _tray.Icon = _settings.Enabled ? _iconOn : _iconOff;
        _tray.Text = _settings.Enabled
            ? "Blinder — active (click to pause)"
            : _settings.DimOnFullscreen
                ? "Blinder — fullscreen only (click to enable)"
                : "Blinder — paused (click to enable)";
        _form?.SyncFromSettings();
    }

    private void ShowSettings()
    {
        if (_form is { IsDisposed: false })
        {
            _form.Activate();
            return;
        }

        _form = new SettingsForm(_settings, _engine, OnSettingsChanged);
        _form.FormClosed += (_, _) => _form = null;
        _form.Show();
        _form.Activate();
    }

    private void ExitApp()
    {
        Cleanup();
        ExitThread();
    }

    private void Cleanup()
    {
        if (_cleanedUp)
            return;
        _cleanedUp = true;

        _tray.Visible = false;
        _form?.Close();
        _hotkey.Dispose();
        _hotkeyFullscreen.Dispose();
        _engine.Dispose();   // restores the brightness of all monitors
        _tray.Dispose();
        _iconOn.Dispose();
        _iconOff.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Cleanup();
        base.Dispose(disposing);
    }
}
