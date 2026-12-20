using System.Runtime.InteropServices;
using WinTimer = System.Windows.Forms.Timer;

namespace Blinder;

/// <summary>Settings window. Changes are applied live and saved automatically.</summary>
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

        Text = "Blinder — Settings";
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

    // -------------------------------------------------------------- theme

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemeHelper.Apply(this);   // dark title bar: needs the window to exist
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ThemeHelper.Apply(this);   // the child controls now have handles
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        // Windows sends WM_SETTINGCHANGE("ImmersiveColorSet") when switching between light and dark theme.
        if (m.Msg == NativeMethods.WM_SETTINGCHANGE && m.LParam != IntPtr.Zero)
        {
            string? area = null;
            try
            {
                area = Marshal.PtrToStringUni(m.LParam);
            }
            catch
            {
                // lParam was not a string
            }

            if (area == "ImmersiveColorSet")
                BeginInvoke(new Action(() => ThemeHelper.Apply(this)));
        }
    }

    // ------------------------------------------------------------ interface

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

        _chkEnabled = MakeCheck("Dim inactive monitors based on the mouse   (global hotkey: Ctrl+Alt+B)");
        _chkEnabled.Font = new Font(Font, FontStyle.Bold);
        AddFull(_chkEnabled);

        _chkOverlay = MakeCheck("Dark overlay on inactive monitors");
        AddFull(_chkOverlay);
        _tbOverlay = MakeSlider(0, 95, 5, 5, 1);
        _lblOverlay = MakeValueLabel();
        AddSlider("Overlay darkness", _tbOverlay, _lblOverlay);

        _chkHardware = MakeCheck("Lower the monitor's own brightness (DDC/CI or laptop panel)");
        _chkHardware.Margin = new Padding(3, 12, 3, 3);
        AddFull(_chkHardware);
        _tbHardware = MakeSlider(0, 100, 10, 10, 1);
        _lblHardware = MakeValueLabel();
        AddSlider("Inactive monitor brightness", _tbHardware, _lblHardware);

        _tbFade = MakeSlider(0, 1000, 100, 100, 10);
        _lblFade = MakeValueLabel();
        AddSlider("Fade duration", _tbFade, _lblFade);

        _tbDelay = MakeSlider(0, 1000, 100, 100, 10);
        _lblDelay = MakeValueLabel();
        AddSlider("Delay before switching monitors", _tbDelay, _lblDelay);

        _chkFullscreen = MakeCheck("Dim the other screens when a game or video goes fullscreen   (global hotkey: Ctrl+Alt+G)");
        _chkFullscreen.Margin = new Padding(3, 12, 3, 3);
        AddFull(_chkFullscreen);

        var lblFullscreenHint = new Label
        {
            Text = "This is independent of the option above: you can leave all monitors lit and have them dim only " +
                   "when a game or video goes fullscreen. The application's monitor stays bright even if the " +
                   "mouse is on another one; when you click another window or leave fullscreen, everything goes back to how it was.",
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(24, 0, 3, 3)
        };
        AddFull(lblFullscreenHint);

        _chkAutoStart = MakeCheck("Start with Windows");
        _chkAutoStart.Margin = new Padding(3, 12, 3, 3);
        AddFull(_chkAutoStart);

        var lblMonitors = new Label
        {
            Text = "Detected monitors (● = active: the one with the mouse or the fullscreen app)",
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
            Text = "Close",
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

    // ------------------------------------------------------------- logic

    /// <summary>Copies the current settings into the controls (without triggering changes).</summary>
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

        // Coalesces changes while a slider is being dragged.
        _debounce.Stop();
        _debounce.Start();
    }

    private void UpdateLabels()
    {
        _lblOverlay.Text = $"{_tbOverlay.Value} %";
        _lblHardware.Text = $"{_tbHardware.Value} % of normal";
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
