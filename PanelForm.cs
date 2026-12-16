using System.Runtime.InteropServices;

namespace JblTray;

/// <summary>Panelin gosterecegi anlik durum.</summary>
sealed record PanelState(
    string Name,
    bool Connected,
    int? Battery,
    AncMode Mode,
    AncMode? Busy,
    int OutputIndex,      // 0 kulaklik, 1 hoparlor, -1 ikisi de degil / bilinmiyor
    bool HeadsetOutput,   // kulaklik ses cikisi olarak mevcut mu
    bool SpeakerOutput,   // hoparlor mevcut mu
    float? Volume,
    bool Muted,
    bool ConnBusy,        // baglan / baglantiyi kes islemi suruyor
    bool? BluetoothOn);   // null: bilgisayarda kontrol edilebilir Bluetooth radyosu yok

/// <summary>Tepsi ikonuna sol tiklayinca acilan panel (BudsSwitch tarzi).</summary>
sealed class PanelForm : Form
{
    // Mod seciciye soldan saga dizilis
    static readonly AncMode[] SegModes = { AncMode.Off, AncMode.AmbientAware, AncMode.TalkThru, AncMode.NoiseCancelling };

    public event Action<AncMode>? ModeClicked;
    public event Action<int>? OutputClicked;
    public event Action? SpeakerListClicked;
    public event Action? BluetoothToggleClicked;
    public event Action<float>? VolumeChanged;
    public event Action? MuteClicked;
    public event Action? ConnectClicked, SettingsClicked, ExitClicked;

    readonly HeadsetView _head = new();
    readonly SegmentedControl _seg = new();
    readonly OptionRow _output = new(Theme.GlyphOutput, 190);
    readonly SliderRow _volume = new();
    readonly MenuRow _radio = new(Theme.GlyphBluetooth, "Bluetooth", RowAccessory.Toggle);
    readonly MenuRow _conn = new(Theme.GlyphLink, "");
    readonly MenuRow _settings = new(Theme.GlyphSettings, "", RowAccessory.Chevron);
    readonly MenuRow _exit = new(Theme.GlyphClose, "");
    readonly Divider _d1 = new(), _d2 = new();

    bool _listeAcik; // hoparlor secme listesi acikken panel kapanmasin
    bool _radioVar = true; // Bluetooth radyosu kontrol edilebiliyorsa satir gosterilir

    /// <summary>Panel en son ne zaman gizlendi (tepsi tiklamasiyla tekrar acilmasin diye).</summary>
    public DateTime HiddenAt { get; private set; }

    public PanelForm()
    {
        Text = "JblTray";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;

        _seg.SegmentClicked += i => ModeClicked?.Invoke(SegModes[i]);
        _seg.ItemColors = SegModes.Select(Theme.ModeColor).ToArray(); // tepsi simgesiyle ayni renkler
        _output.Seg.SegmentClicked += i => OutputClicked?.Invoke(i);
        _output.Seg.DropdownIndex = 1; // "Hoparlor" diliminin saginda liste oku
        _output.Seg.DropdownClicked += _ => SpeakerListClicked?.Invoke();
        _radio.Click += (_, _) => { if (_radio.Enabled) BluetoothToggleClicked?.Invoke(); };
        _conn.Click += (_, _) => { if (_conn.Enabled) ConnectClicked?.Invoke(); };
        _volume.ValueChanged += v => VolumeChanged?.Invoke(v);
        _volume.MuteClicked += () => MuteClicked?.Invoke();

        _settings.Click += (_, _) => SettingsClicked?.Invoke(); // panel arkada acik kalir
        _exit.Click += (_, _) => { HidePanel(); ExitClicked?.Invoke(); };

        Controls.AddRange(new Control[] { _head, _seg, _output, _volume, _d1, _radio, _conn, _settings, _d2, _exit });

        // Odak panelin kendi penceresine (Ayarlar) gectiyse panel acik kalir;
        // baska bir yere gectiyse kapanir.
        Deactivate += (_, _) => BeginInvoke(() =>
        {
            if (_listeAcik) return;
            var aktif = Form.ActiveForm;
            if (aktif != null && aktif.Owner == this) return;
            HidePanel();
        });
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) HidePanel(); };

        ApplyTexts();
        ApplyTheme(Theme.Current());
        LayoutAll();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.RoundCorners(Handle);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        LayoutAll();
    }

    void LayoutAll()
    {
        float s = DeviceDpi / 96f;
        int w = (int)(360 * s);
        int pad = (int)(16 * s);
        int rowH = (int)(44 * s);
        int divH = (int)(9 * s);
        int y = 0;

        _head.SetBounds(0, y, w, (int)(240 * s)); y += _head.Height;
        _seg.SetBounds(pad, y, w - 2 * pad, (int)(40 * s)); y += _seg.Height + (int)(8 * s);
        _output.SetBounds(0, y, w, rowH); y += rowH;
        _volume.SetBounds(0, y, w, rowH); y += rowH;
        _d1.SetBounds(0, y, w, divH); y += divH;
        _radio.Visible = _radioVar;
        if (_radioVar) { _radio.SetBounds(0, y, w, rowH); y += rowH; }
        _conn.SetBounds(0, y, w, rowH); y += rowH;
        _settings.SetBounds(0, y, w, rowH); y += rowH;
        _d2.SetBounds(0, y, w, divH); y += divH;
        _exit.SetBounds(0, y, w, rowH); y += rowH + (int)(8 * s);

        ClientSize = new Size(w, y);
        foreach (Control c in Controls) c.PerformLayout();
    }

    /// <summary>Tum alt kontrollere (ic ice olanlar dahil) temayi uygular.</summary>
    void ApplyTheme(Theme t)
    {
        BackColor = t.Back;
        Uygula(Controls);

        void Uygula(Control.ControlCollection cc)
        {
            foreach (Control c in cc)
            {
                if (c is ThemedControl tc) tc.Theme = t;
                if (c.HasChildren) Uygula(c.Controls);
            }
        }
    }

    /// <summary>Dil degisince yazilari yeniler.</summary>
    public void ApplyTexts()
    {
        _seg.Items = SegModes.Select(JblProtocol.ShortName).ToArray();
        _output.Text = L.T("audio.output");
        _output.Seg.Items = new[] { L.T("audio.headset"), L.T("audio.speaker") };
        _settings.Text = L.T("menu.settings");

        _exit.Text = L.T("menu.exit");
        _volume.Invalidate();
        _head.Invalidate();
    }

    public void SetState(PanelState st)
    {
        string alt = st.Connected
            ? $"{L.T("app.connected")} · {JblProtocol.Name(st.Mode)}"
            : $"{L.T("app.disconnected")} · {L.T("app.connectHint")}";
        _head.SetData(st.Name, alt, st.Connected ? st.Battery : null);

        _seg.SelectedIndex = Array.IndexOf(SegModes, st.Mode);
        _seg.BusyIndex = st.Busy is AncMode b ? Array.IndexOf(SegModes, b) : -1;
        _seg.Enabled = st.Connected && st.Busy == null && st.Mode != AncMode.Unknown;

        _output.Seg.SelectedIndex = st.OutputIndex;
        _output.Seg.Enabled = st.HeadsetOutput || st.SpeakerOutput;

        bool radioVar = st.BluetoothOn != null;
        if (radioVar != _radioVar)
        {
            _radioVar = radioVar;
            LayoutAll();
        }
        _radio.Checked = st.BluetoothOn == true;
        _radio.Enabled = !st.ConnBusy;

        _conn.Text = st.ConnBusy ? "…" : L.T(st.Connected ? "conn.disconnect" : "conn.connect");
        _conn.Enabled = !st.ConnBusy;

        _volume.Enabled = st.Volume != null;
        _volume.Value = st.Volume ?? 0f;
        _volume.Muted = st.Muted;
    }

    /// <summary>Tema degistiginde panel acikken yeniden boyanir.</summary>
    public void RefreshTheme()
    {
        ApplyTheme(Theme.Current());
        Invalidate(true);
    }

    /// <summary>
    /// "Hoparlor" secicisinin altinda bir liste acar. Panel bu sirada acik kalir.
    /// </summary>
    public void ShowOutputPicker(IEnumerable<(string Text, bool Checked, Action Pick)> items)
    {
        var liste = new ContextMenuStrip
        {
            Font = Theme.BodyFont,
            Renderer = new MenuRenderer(Theme.Current()),
            ShowImageMargin = true,
        };
        foreach (var (yazi, secili, sec) in items)
            liste.Items.Add(new ToolStripMenuItem(yazi, null, (_, _) => sec()) { Checked = secili });
        if (liste.Items.Count == 0)
        {
            liste.Dispose();
            return;
        }

        _listeAcik = true;
        liste.Closed += (_, _) =>
        {
            _listeAcik = false;
            BeginInvoke(() =>
            {
                liste.Dispose();
                if (Visible) Activate();
            });
        };

        var seg = _output.Seg;
        liste.Show(seg, new Point(seg.Width / 2, seg.Height + 2));
    }

    /// <summary>Paneli imlecin yakinina, gorev cubugunun ustune yerlestirip acar.</summary>
    public void ShowNearCursor()
    {
        ApplyTheme(Theme.Current());
        LayoutAll();

        var cur = Cursor.Position;
        var wa = Screen.FromPoint(cur).WorkingArea;
        int m = (int)(12 * DeviceDpi / 96f);

        int x = Math.Clamp(cur.X - Width / 2, wa.Left + m, Math.Max(wa.Left + m, wa.Right - Width - m));
        int y = cur.Y < wa.Top ? wa.Top + m : Math.Max(wa.Top, wa.Bottom - Height - m); // gorev cubugu ustteyse uste
        Location = new Point(x, y);

        Show();
        // Tepsiden acilan pencereler bazen one gelmez; gelmezse disari
        // tiklayinca kapanmaz. One getirmeyi zorla.
        Native.SetForegroundWindow(Handle);
        Activate();
    }

    public void HidePanel()
    {
        if (!Visible) return;
        Hide();
        HiddenAt = DateTime.UtcNow;
    }

    private void InitializeComponent()
    {

    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HidePanel();
            return;
        }
        base.OnFormClosing(e);
    }
}

static class Native
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>Koyu temada pencerenin baslik cubugunu da koyu yapar (Windows 10 20H1+ / 11).</summary>
    public static void DarkTitleBar(IntPtr hwnd, bool koyu)
    {
        try
        {
            int v = koyu ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref v, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        }
        catch
        {
        }
    }

    /// <summary>Windows 11'de pencere koselerini yuvarlatir; Windows 10'da etkisizdir.</summary>
    public static void RoundCorners(IntPtr hwnd)
    {
        try
        {
            int round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
        }
        catch
        {
        }
    }
}
