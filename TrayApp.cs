namespace Blinder;

/// <summary>Aplicación de bandeja: icono, menú, atajo global y ventana de ajustes.</summary>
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
    private readonly HotkeyWindow _hotkey;             // Ctrl+Alt+B: seguimiento del ratón
    private readonly HotkeyWindow _hotkeyFullscreen;   // Ctrl+Alt+G: atenuar con pantalla completa

    private SettingsForm? _form;
    private bool _cleanedUp;

    public TrayApp()
    {
        _settings = BlinderSettings.Load();
        _iconOn = TrayIcons.Create(active: true);
        _iconOff = TrayIcons.Create(active: false);

        _miEnabled = new ToolStripMenuItem("Atenuar según el ratón") { ShortcutKeyDisplayString = "Ctrl+Alt+B" };
        _miEnabled.Click += (_, _) => SetEnabled(!_settings.Enabled);

        _miFullscreen = new ToolStripMenuItem("Atenuar con juegos y vídeo a pantalla completa") { ShortcutKeyDisplayString = "Ctrl+Alt+G" };
        _miFullscreen.Click += (_, _) =>
        {
            _settings.DimOnFullscreen = !_settings.DimOnFullscreen;
            OnSettingsChanged();
        };

        var miSettings = new ToolStripMenuItem("Ajustes…");
        miSettings.Click += (_, _) => ShowSettings();

        _miAutoStart = new ToolStripMenuItem("Iniciar con Windows");
        _miAutoStart.Click += (_, _) =>
        {
            AutoStart.Set(!AutoStart.IsEnabled);
            UpdateUi();
        };

        var miExit = new ToolStripMenuItem("Salir");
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
        // Un clic izquierdo en el icono pausa o reanuda el atenuado. Los ajustes están en el menú contextual.
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                SetEnabled(!_settings.Enabled);
        };

        _engine = new BlinderEngine(_settings);

        _hotkey = new HotkeyWindow(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, (uint)Keys.B);
        _hotkey.Pressed += () => SetEnabled(!_settings.Enabled);

        // El atajo de la pantalla completa no tiene otro aviso visible, así que confirma el nuevo estado con un globo.
        _hotkeyFullscreen = new HotkeyWindow(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, (uint)Keys.G, id: 0xB11E);
        _hotkeyFullscreen.Pressed += () =>
        {
            _settings.DimOnFullscreen = !_settings.DimOnFullscreen;
            OnSettingsChanged();
            _tray.ShowBalloonTip(1500, "Blinder",
                _settings.DimOnFullscreen
                    ? "Atenuar con pantalla completa: activado"
                    : "Atenuar con pantalla completa: desactivado",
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
                $"No se pudo registrar el atajo {string.Join(" ni ", failedHotkeys)} (otra aplicación lo usa). El resto funciona con normalidad.",
                ToolTipIcon.Warning);
        }
        else if (!launchedByAutostart)
        {
            _tray.ShowBalloonTip(3000, "Blinder",
                "Activo en la bandeja del sistema. Clic en el icono para pausar o reanudar; clic derecho para los ajustes.",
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
            ? "Blinder — activo (clic para pausar)"
            : _settings.DimOnFullscreen
                ? "Blinder — solo con pantalla completa (clic para activar)"
                : "Blinder — en pausa (clic para activar)";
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
        _engine.Dispose();   // restaura el brillo de todos los monitores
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
