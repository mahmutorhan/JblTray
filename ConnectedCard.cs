namespace JblTray;

/// <summary>
/// Kulaklik baglaninca ekranin altinda beliren kart. Odagi calmaz,
/// birkac saniye sonra solarak kaybolur; tiklaninca paneli acar.
/// </summary>
sealed class ConnectedCard : Form
{
    readonly HeadsetView _head = new();
    readonly System.Windows.Forms.Timer _bekle = new() { Interval = 4000 };
    readonly System.Windows.Forms.Timer _sol = new() { Interval = 30 };

    public event Action? Clicked;

    public ConnectedCard()
    {
        Text = "JblTray";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;

        _head.Dock = DockStyle.Fill;
        _head.Cursor = Cursors.Hand;
        _head.Click += (_, _) => { Kapat(); Clicked?.Invoke(); };
        Controls.Add(_head);

        _bekle.Tick += (_, _) => { _bekle.Stop(); _sol.Start(); };
        _sol.Tick += (_, _) =>
        {
            Opacity -= 0.08;
            if (Opacity <= 0.05) Kapat();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80 | 0x8; // NOACTIVATE | TOOLWINDOW | TOPMOST
            cp.ClassStyle |= 0x20000;              // CS_DROPSHADOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.RoundCorners(Handle);
    }

    public void Popup(string name, string subtitle, int? battery)
    {
        var t = Theme.Current();
        BackColor = t.Back;
        _head.Theme = t;
        _head.SetData(name, subtitle, battery);

        var screen = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        float s = DeviceDpi / 96f;
        Size = new Size((int)(340 * s), (int)(230 * s));
        var wa = screen.WorkingArea;
        Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Bottom - Height - (int)(16 * s));

        _sol.Stop();
        Opacity = 1;
        if (!Visible) Show();
        _bekle.Stop();
        _bekle.Start();
    }

    /// <summary>Kart acikken pil degisirse guncelle.</summary>
    public void UpdateBattery(string name, string subtitle, int? battery)
    {
        if (Visible) _head.SetData(name, subtitle, battery);
    }

    void Kapat()
    {
        _bekle.Stop();
        _sol.Stop();
        Hide();
        Opacity = 1;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _bekle.Dispose();
            _sol.Dispose();
        }
        base.Dispose(disposing);
    }
}
