using System.Runtime.InteropServices;
using WinTimer = System.Windows.Forms.Timer;

namespace Blinder;

/// <summary>Ventana de ajustes. Los cambios se aplican en vivo y se guardan automáticamente.</summary>
internal sealed class SettingsForm : Form
{
    private readonly BlinderSettings _settings;
    private readonly BlinderEngine _engine;
    private readonly Action _changed;
    private readonly WinTimer _debounce = new() { Interval = 120 };
    private readonly WinTimer _refresh = new() { Interval = 1000 };

    private bool _loading;
    private int _row;

    private TableLayoutPanel _root = null!;
    private CheckBox _chkEnabled = null!;
    private CheckBox _chkOverlay = null!;
    private CheckBox _chkHardware = null!;
    private CheckBox _chkFullscreen = null!;
    private CheckBox _chkAutoStart = null!;
    private TrackBar _tbOverlay = null!;
    private TrackBar _tbHardware = null!;
    private TrackBar _tbFade = null!;
    private TrackBar _tbDelay = null!;
    private Label _lblOverlay = null!;
    private Label _lblHardware = null!;
    private Label _lblFade = null!;
    private Label _lblDelay = null!;
    private TextBox _txtMonitors = null!;

    public SettingsForm(BlinderSettings settings, BlinderEngine engine, Action changed)
    {
        _settings = settings;
        _engine = engine;
        _changed = changed;

        Text = "Blinder — Ajustes";
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Icon = TrayIcons.Create(true);

        BuildUi();
        SyncFromSettings();
        RefreshMonitors();
        ThemeHelper.Apply(this);

        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            _changed();
        };
        _refresh.Tick += (_, _) => RefreshMonitors();
        _refresh.Start();

        FormClosed += (_, _) =>
        {
            _debounce.Dispose();
            _refresh.Dispose();
        };
    }

    // -------------------------------------------------------------- tema

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemeHelper.Apply(this);   // barra de título oscura: necesita que exista la ventana
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ThemeHelper.Apply(this);   // los controles hijos ya tienen manejador
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        // Windows avisa con WM_SETTINGCHANGE("ImmersiveColorSet") cuando se cambia entre tema claro y oscuro.
        if (m.Msg == NativeMethods.WM_SETTINGCHANGE && m.LParam != IntPtr.Zero)
        {
            string? area = null;
            try
            {
                area = Marshal.PtrToStringUni(m.LParam);
            }
            catch
            {
                // lParam no era una cadena
            }

            if (area == "ImmersiveColorSet")
                BeginInvoke(new Action(() => ThemeHelper.Apply(this)));
        }
    }

    // ------------------------------------------------------------ interfaz

    private void BuildUi()
    {
        _root = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            Dock = DockStyle.Fill,
            Padding = new Padding(14)
        };
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Controls.Add(_root);

        _chkEnabled = MakeCheck("Atenuar los monitores inactivos según el ratón   (atajo global: Ctrl+Alt+B)");
        _chkEnabled.Font = new Font(Font, FontStyle.Bold);
        AddFull(_chkEnabled);

        _chkOverlay = MakeCheck("Capa oscura sobre los monitores inactivos");
        AddFull(_chkOverlay);
        _tbOverlay = MakeSlider(0, 95, 5, 5, 1);
        _lblOverlay = MakeValueLabel();
        AddSlider("Oscuridad de la capa", _tbOverlay, _lblOverlay);

        _chkHardware = MakeCheck("Bajar el brillo del propio monitor (DDC/CI o panel del portátil)");
        _chkHardware.Margin = new Padding(3, 12, 3, 3);
        AddFull(_chkHardware);
        _tbHardware = MakeSlider(0, 100, 10, 10, 1);
        _lblHardware = MakeValueLabel();
        AddSlider("Brillo de monitores inactivos", _tbHardware, _lblHardware);

        _tbFade = MakeSlider(0, 1000, 100, 100, 10);
        _lblFade = MakeValueLabel();
        AddSlider("Duración del fundido", _tbFade, _lblFade);

        _tbDelay = MakeSlider(0, 1000, 100, 100, 10);
        _lblDelay = MakeValueLabel();
        AddSlider("Retardo al cambiar de monitor", _tbDelay, _lblDelay);

        _chkFullscreen = MakeCheck("Atenuar las demás pantallas cuando un juego o vídeo pase a pantalla completa   (atajo global: Ctrl+Alt+G)");
        _chkFullscreen.Margin = new Padding(3, 12, 3, 3);
        AddFull(_chkFullscreen);

        var lblFullscreenHint = new Label
        {
            Text = "Es independiente de la opción de arriba: puedes dejar todos los monitores iluminados y que solo se atenúen " +
                   "cuando empiece un juego o vídeo a pantalla completa. El monitor de la aplicación se mantiene brillante aunque el " +
                   "ratón esté en otro; al hacer clic en otra ventana o al salir de la pantalla completa, todo vuelve a como estaba.",
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(24, 0, 3, 3)
        };
        AddFull(lblFullscreenHint);

        _chkAutoStart = MakeCheck("Iniciar con Windows");
        _chkAutoStart.Margin = new Padding(3, 12, 3, 3);
        AddFull(_chkAutoStart);

        var lblMonitors = new Label
        {
            Text = "Monitores detectados (● = activo, el que tiene el ratón o la pantalla completa)",
            AutoSize = true,
            Margin = new Padding(3, 12, 3, 3)
        };
        AddFull(lblMonitors);

        _txtMonitors = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            Size = new Size(560, 110),
            Margin = new Padding(3)
        };
        AddFull(_txtMonitors);

        var btnClose = new Button
        {
            Text = "Cerrar",
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(3, 12, 3, 3)
        };
        btnClose.Click += (_, _) => Close();
        AddFull(btnClose);
        CancelButton = btnClose;

        _chkEnabled.CheckedChanged += (_, _) => OnUiChanged();
        _chkOverlay.CheckedChanged += (_, _) => OnUiChanged();
        _chkHardware.CheckedChanged += (_, _) => OnUiChanged();
        _chkFullscreen.CheckedChanged += (_, _) => OnUiChanged();
        _tbOverlay.ValueChanged += (_, _) => OnUiChanged();
        _tbHardware.ValueChanged += (_, _) => OnUiChanged();
        _tbFade.ValueChanged += (_, _) => OnUiChanged();
        _tbDelay.ValueChanged += (_, _) => OnUiChanged();
        _chkAutoStart.CheckedChanged += (_, _) =>
        {
            if (_loading)
                return;
            AutoStart.Set(_chkAutoStart.Checked);
            _changed();
        };
    }

    private static CheckBox MakeCheck(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(3)
    };

    private static TrackBar MakeSlider(int min, int max, int tick, int large, int small) => new()
    {
        Minimum = min,
        Maximum = max,
        TickFrequency = tick,
        LargeChange = large,
        SmallChange = small,
        AutoSize = false,
        Size = new Size(260, 45),
        Margin = new Padding(3)
    };

    private static Label MakeValueLabel() => new()
    {
        AutoSize = false,
        Size = new Size(120, 23),
        TextAlign = ContentAlignment.MiddleLeft,
        Anchor = AnchorStyles.Left
    };

    private void AddFull(Control control)
    {
        _root.Controls.Add(control, 0, _row);
        _root.SetColumnSpan(control, 3);
        _row++;
    }

    private void AddSlider(string text, TrackBar slider, Label value)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(24, 3, 12, 3)
        };
        _root.Controls.Add(label, 0, _row);
        _root.Controls.Add(slider, 1, _row);
        _root.Controls.Add(value, 2, _row);
        _row++;
    }

    // ------------------------------------------------------------- lógica

    /// <summary>Vuelca los ajustes actuales en los controles (sin disparar cambios).</summary>
    public void SyncFromSettings()
    {
        _loading = true;
        try
        {
            _chkEnabled.Checked = _settings.Enabled;
            _chkOverlay.Checked = _settings.UseOverlay;
            _chkHardware.Checked = _settings.UseHardwareBrightness;
            _chkFullscreen.Checked = _settings.DimOnFullscreen;
            _tbOverlay.Value = Math.Clamp(_settings.OverlayDarkness, _tbOverlay.Minimum, _tbOverlay.Maximum);
            _tbHardware.Value = Math.Clamp(_settings.HardwareBrightnessPercent, _tbHardware.Minimum, _tbHardware.Maximum);
            _tbFade.Value = Math.Clamp(_settings.FadeMs, _tbFade.Minimum, _tbFade.Maximum);
            _tbDelay.Value = Math.Clamp(_settings.SwitchDelayMs, _tbDelay.Minimum, _tbDelay.Maximum);
            _chkAutoStart.Checked = AutoStart.IsEnabled;
        }
        finally
        {
            _loading = false;
        }
        UpdateLabels();
    }

    private void OnUiChanged()
    {
        if (_loading)
            return;

        _settings.Enabled = _chkEnabled.Checked;
        _settings.UseOverlay = _chkOverlay.Checked;
        _settings.UseHardwareBrightness = _chkHardware.Checked;
        _settings.DimOnFullscreen = _chkFullscreen.Checked;
        _settings.OverlayDarkness = _tbOverlay.Value;
        _settings.HardwareBrightnessPercent = _tbHardware.Value;
        _settings.FadeMs = _tbFade.Value;
        _settings.SwitchDelayMs = _tbDelay.Value;

        UpdateLabels();

        // Agrupa los cambios mientras se arrastra un deslizador.
        _debounce.Stop();
        _debounce.Start();
    }

    private void UpdateLabels()
    {
        _lblOverlay.Text = $"{_tbOverlay.Value} %";
        _lblHardware.Text = $"{_tbHardware.Value} % del normal";
        _lblFade.Text = $"{_tbFade.Value} ms";
        _lblDelay.Text = $"{_tbDelay.Value} ms";
        _tbOverlay.Enabled = _chkOverlay.Checked;
        _tbHardware.Enabled = _chkHardware.Checked;
    }

    private void RefreshMonitors()
    {
        var text = string.Join(Environment.NewLine, _engine.Describe());
        if (_txtMonitors.Text != text)
            _txtMonitors.Text = text;
    }
}
