namespace JblTray;

/// <summary>
/// Gunluk penceresi. Her satir renkli bir isaretle (bilgi, basarili, uyari, ayrinti)
/// gosterilir. Ayrintilar (TX/RX baytlari, ic adimlar) "Ayrintilar" isaretlenince gorunur.
/// Temaya ve dile uyar.
/// </summary>
sealed class LogForm : Form
{
    const int EnFazla = 3000;

    readonly ListBox _liste;
    readonly CheckBox _ayrinti;
    readonly Button _kopyala, _temizle, _klasor, _kapat;
    readonly TableLayoutPanel _alt;
    readonly List<LogEntry> _tum;
    readonly string _logYolu;
    readonly Font _monoFont = new("Consolas", 9f);
    Theme _t = Theme.Current();

    public LogForm(IEnumerable<LogEntry> mevcut, string logYolu)
    {
        _logYolu = logYolu;
        _tum = new List<LogEntry>(mevcut);

        Width = 820;
        Height = 520;
        MinimumSize = new Size(480, 300);
        StartPosition = FormStartPosition.CenterScreen;
        Font = Theme.BodyFont;
        KeyPreview = true;
        Icon = AppIcon.Get();   // gorev cubugunda ve baslik cubugunda program ikonu
        ShowInTaskbar = true;

        _liste = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            IntegralHeight = false,
            SelectionMode = SelectionMode.MultiExtended,
        };
        _liste.DrawItem += SatirCiz;

        _ayrinti = new CheckBox { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(4, 0, 0, 0) };
        _ayrinti.CheckedChanged += (_, _) => Doldur();

        _kopyala = Dugme((_, _) => Kopyala());
        _temizle = Dugme((_, _) => { _tum.Clear(); _liste.Items.Clear(); });
        _klasor = Dugme((_, _) =>
        {
            try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{_logYolu}\""); }
            catch { }
        });
        _kapat = Dugme((_, _) => Hide());

        var dugmeler = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,   // dugmeler tek satirda kalsin
            FlowDirection = FlowDirection.RightToLeft,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty,
        };
        // Sagdan sola: Kapat en sagda
        dugmeler.Controls.AddRange([_kapat, _klasor, _temizle, _kopyala]);

        _alt = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(10, 6, 10, 8),
        };
        _alt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _alt.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _alt.Controls.Add(_ayrinti, 0, 0);
        _alt.Controls.Add(dugmeler, 1, 0);

        var kap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 8, 8, 0) };
        kap.Controls.Add(_liste);

        Controls.Add(kap);
        Controls.Add(_alt);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Hide();
            else if (e.Control && e.KeyCode == Keys.C) Kopyala();
        };

        ApplyTexts();
        ApplyTheme();
        Doldur();
    }

    static Button Dugme(EventHandler tik)
    {
        var b = new Button
        {
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Font = Theme.SubFont,
            Padding = new Padding(6, 0, 6, 0),
            Margin = new Padding(6, 0, 0, 0),
            MinimumSize = new Size(0, 26),
            Cursor = Cursors.Hand,
        };
        b.Click += tik;
        return b;
    }

    bool Gorunur(LogEntry k) => _ayrinti.Checked || k.Kind != LogKind.Detail;

    /// <summary>Listeyi filtreye gore bastan doldurur ve sona kaydirir.</summary>
    void Doldur()
    {
        _liste.BeginUpdate();
        _liste.Items.Clear();
        foreach (var k in _tum)
            if (Gorunur(k)) _liste.Items.Add(k);
        _liste.EndUpdate();
        SonaKaydir();
    }

    public void Ekle(LogEntry kayit)
    {
        if (IsDisposed) return;
        _tum.Add(kayit);
        if (_tum.Count > EnFazla) _tum.RemoveRange(0, EnFazla / 3);
        if (!Gorunur(kayit)) return;

        // Kullanici yukarida bir seye bakiyorsa onu kaydirma
        bool sondaydi = _liste.Items.Count == 0 ||
            _liste.TopIndex >= _liste.Items.Count - Math.Max(1, _liste.ClientSize.Height / Math.Max(1, _liste.ItemHeight)) - 1;
        _liste.Items.Add(kayit);
        if (_liste.Items.Count > EnFazla) _liste.Items.RemoveAt(0);
        if (sondaydi) SonaKaydir();
    }

    void SonaKaydir()
    {
        if (_liste.Items.Count > 0) _liste.TopIndex = _liste.Items.Count - 1;
    }

    void Kopyala()
    {
        // Secili satirlar varsa onlari, yoksa gorunen tum satirlari kopyala
        var satirlar = (_liste.SelectedItems.Count > 0 ? _liste.SelectedItems.Cast<LogEntry>() : _liste.Items.Cast<LogEntry>())
            .Select(k => $"{k.Time:HH:mm:ss}  {k.Text}");
        string metin = string.Join(Environment.NewLine, satirlar);
        if (metin.Length > 0) Clipboard.SetText(metin);
    }

    void SatirCiz(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _liste.Items.Count) return;
        var k = (LogEntry)_liste.Items[e.Index];
        var g = e.Graphics;
        float s = DeviceDpi / 96f;

        bool secili = (e.State & DrawItemState.Selected) != 0;
        using (var arka = new SolidBrush(secili ? _t.Hover : _liste.BackColor))
            g.FillRectangle(arka, e.Bounds);

        // Tur isareti
        Color isaret = k.Kind switch
        {
            LogKind.Ok => Theme.Green,
            LogKind.Warn => Theme.Orange,
            LogKind.Detail => _t.Divider,
            _ => _t.Accent,
        };
        float d = 7 * s;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(isaret))
            g.FillEllipse(b, e.Bounds.X + 6 * s, e.Bounds.Y + (e.Bounds.Height - d) / 2, d, d);

        var tf = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        int x = e.Bounds.X + (int)(22 * s);

        // Saat (kesilmesin diye genislik payli olculur, ellipsis yok)
        string saat = k.Time.ToString("HH:mm:ss");
        var saatTf = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        int saatW = TextRenderer.MeasureText(g, "00:00:00", _monoFont, new Size(int.MaxValue, e.Bounds.Height), saatTf).Width + (int)(4 * s);
        TextRenderer.DrawText(g, saat, _monoFont, new Rectangle(x, e.Bounds.Y, saatW, e.Bounds.Height), _t.SubText, saatTf);
        x += saatW + (int)(10 * s);

        // Mesaj: ayrintilar es aralikli yazi ve soluk renkle
        bool ayrinti = k.Kind == LogKind.Detail;
        Color renk = ayrinti ? _t.SubText : k.Kind == LogKind.Warn ? (_t.Dark ? Color.FromArgb(255, 190, 110) : Color.FromArgb(180, 90, 0)) : _t.Text;
        TextRenderer.DrawText(g, k.Text, ayrinti ? _monoFont : _liste.Font,
            new Rectangle(x, e.Bounds.Y, e.Bounds.Right - x - (int)(6 * s), e.Bounds.Height), renk, tf);
    }

    public void ApplyTexts()
    {
        Text = L.T("log.title");
        _ayrinti.Text = L.T("log.details");
        _kopyala.Text = L.T("log.copy");
        _temizle.Text = L.T("log.clear");
        _klasor.Text = L.T("log.folder");
        _kapat.Text = L.T("log.close");
        _liste.Invalidate();
    }

    public void ApplyTheme()
    {
        _t = Theme.Current();
        BackColor = _t.Back;
        ForeColor = _t.Text;

        Color listeArka = _t.Dark ? Color.FromArgb(32, 32, 34) : Color.White;
        _liste.BackColor = listeArka;
        _liste.ForeColor = _t.Text;
        _liste.ItemHeight = (int)(24 * DeviceDpi / 96f);
        if (_liste.Parent != null) _liste.Parent.BackColor = listeArka;

        _alt.BackColor = _t.Back;
        _ayrinti.BackColor = _t.Back;
        _ayrinti.ForeColor = _t.Text;
        Button[] hepsi = [_kopyala, _temizle, _klasor, _kapat];
        foreach (var b in hepsi)
        {
            b.BackColor = _t.Hover;
            b.ForeColor = _t.Text;
            b.FlatAppearance.BorderColor = _t.Divider;
            b.FlatAppearance.MouseOverBackColor = _t.Divider;
        }
        foreach (Control c in _alt.Controls) c.BackColor = _t.Back;

        if (IsHandleCreated) Native.DarkTitleBar(Handle, _t.Dark);
        Invalidate(true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.DarkTitleBar(Handle, Theme.Current().Dark);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SonaKaydir();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Kapatinca gizle, tekrar acildiginda gunluk korunur
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _monoFont.Dispose();
        base.Dispose(disposing);
    }
}
