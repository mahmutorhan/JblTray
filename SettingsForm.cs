using System.Runtime.InteropServices;

namespace JblTray;

/// <summary>Tema, dil ve Windows ile baslat ayarlarinin bulundugu ayri pencere.</summary>
sealed class SettingsForm : Form
{
    static readonly string[] ThemeModes = { "auto", "light", "dark" };
    static readonly string[] Languages = { "tr", "en" };
    static readonly string[] TrayIcons = { "battery", "mode" };

    public event Action<string>? ThemeClicked, LanguageClicked, TrayIconClicked;
    public event Action? StartupClicked, BluetoothSettingsClicked, LogClicked;

    readonly OptionRow _theme = new(Theme.GlyphTheme, 210);
    readonly OptionRow _lang = new(Theme.GlyphLanguage, 170);
    readonly OptionRow _trayIcon = new(Theme.GlyphBattery, 170);
    readonly MenuRow _startup = new(Theme.GlyphPower, "", RowAccessory.Toggle);
    readonly Divider _ayrac = new();
    readonly MenuRow _btAyar = new(Theme.GlyphBluetooth, "", RowAccessory.External);
    readonly MenuRow _gunluk = new(Theme.GlyphHistory, "", RowAccessory.Chevron);

    public SettingsForm()
    {
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        Icon = AppIcon.Get();

        _theme.Seg.SegmentClicked += i => ThemeClicked?.Invoke(ThemeModes[i]);
        _lang.Seg.SegmentClicked += i => LanguageClicked?.Invoke(Languages[i]);
        _lang.Seg.Items = new[] { "Türkçe", "English" };
        _trayIcon.Seg.SegmentClicked += i => TrayIconClicked?.Invoke(TrayIcons[i]);
        _startup.Click += (_, _) => StartupClicked?.Invoke();
        _btAyar.Click += (_, _) => BluetoothSettingsClicked?.Invoke();
        _gunluk.Click += (_, _) => LogClicked?.Invoke();

        Controls.AddRange(new Control[] { _theme, _lang, _trayIcon, _startup, _ayrac, _btAyar, _gunluk });
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Hide(); };

        ApplyTexts();
        ApplyTheme();
        LayoutAll();
    }

    void LayoutAll()
    {
        float s = DeviceDpi / 96f;
        int w = (int)(420 * s);
        int rowH = (int)(52 * s);
        int y = (int)(8 * s);
        _theme.SetBounds(0, y, w, rowH); y += rowH;
        _lang.SetBounds(0, y, w, rowH); y += rowH;
        _trayIcon.SetBounds(0, y, w, rowH); y += rowH;
        _startup.SetBounds(0, y, w, rowH); y += rowH;
        _ayrac.SetBounds(0, y, w, (int)(9 * s)); y += _ayrac.Height;
        _btAyar.SetBounds(0, y, w, rowH); y += rowH;
        _gunluk.SetBounds(0, y, w, rowH); y += rowH + (int)(8 * s);
        ClientSize = new Size(w, y);
        foreach (Control c in Controls) c.PerformLayout();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        LayoutAll();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        TitleBarTheme();
    }

    public void ApplyTexts()
    {
        Text = L.T("settings.title");
        _theme.Text = L.T("menu.theme");
        _theme.Seg.Items = new[] { L.T("theme.auto"), L.T("theme.light"), L.T("theme.dark") };
        _lang.Text = L.T("menu.language");
        _trayIcon.Text = L.T("settings.trayIcon");
        _trayIcon.Seg.Items = new[] { L.T("tray.battery"), L.T("tray.mode") };
        _startup.Text = L.T("menu.startup");
        _btAyar.Text = L.T("menu.bluetooth");
        _gunluk.Text = L.T("menu.log");
    }

    public void ApplyTheme()
    {
        var t = Theme.Current();
        BackColor = t.Back;
        foreach (Control c in Controls)
        {
            if (c is ThemedControl tc) tc.Theme = t;
            if (c is OptionRow row) row.Seg.Theme = t;
        }
        TitleBarTheme();
        Invalidate(true);
    }

    public void SetState(bool startup)
    {
        _theme.Seg.SelectedIndex = Array.IndexOf(ThemeModes, Settings.ThemeMode);
        _lang.Seg.SelectedIndex = Array.IndexOf(Languages, L.Lang);
        _trayIcon.Seg.SelectedIndex = Array.IndexOf(TrayIcons, Settings.TrayIcon);
        _startup.Checked = startup;
    }

    /// <summary>
    /// Pencereyi acar. <paramref name="ortala"/> verilirse (panel) onun ortasina,
    /// verilmezse ekranin ortasina yerlesir.
    /// </summary>
    public void ShowSettings(Rectangle? ortala)
    {
        ApplyTheme();
        var hedef = ortala ?? Screen.PrimaryScreen!.WorkingArea;
        var wa = Screen.FromRectangle(hedef).WorkingArea;
        int x = hedef.Left + (hedef.Width - Width) / 2;
        int y = hedef.Top + (hedef.Height - Height) / 2;
        Location = new Point(
            Math.Clamp(x, wa.Left, Math.Max(wa.Left, wa.Right - Width)),
            Math.Clamp(y, wa.Top, Math.Max(wa.Top, wa.Bottom - Height)));

        // Panel "her zaman ustte"; ustunde gorunmek icin bu pencere de oyle olmali
        TopMost = ortala != null;
        if (!Visible) Show();
        BringToFront();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Native.SetForegroundWindow(Handle);
        Activate();
    }

    /// <summary>Koyu temada baslik cubugunu da koyu yapar (Windows 10 20H1+ / 11).</summary>
    void TitleBarTheme()
    {
        if (!IsHandleCreated) return;
        try
        {
            int koyu = Theme.Current().Dark ? 1 : 0;
            DwmSetWindowAttribute(Handle, 20, ref koyu, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        }
        catch
        {
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Kapatinca gizle; tekrar acildiginda ayni pencere kullanilir
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    private void InitializeComponent()
    {

    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
