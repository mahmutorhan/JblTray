using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace JblTray;

/// <summary>Temayi izleyen, kendi kendini cizen kontrollerin ortak tabani.</summary>
abstract class ThemedControl : Control
{
    Theme _theme = Theme.Current();

    protected ThemedControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = _theme.Back;
        ForeColor = _theme.Text;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Theme Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            BackColor = value.Back;
            ForeColor = value.Text;
            Invalidate();
        }
    }

    /// <summary>96 DPI'ya gore olcek.</summary>
    protected float S => DeviceDpi / 96f;
}

// ---------------------------------------------------------------- baslik + gorsel + pil

sealed class HeadsetView : ThemedControl
{
    string _title = "JBL";
    string _subtitle = "";
    int? _battery;

    public void SetData(string title, string subtitle, int? battery)
    {
        _title = title;
        _subtitle = subtitle;
        _battery = battery;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.HighQuality(g);
        var t = Theme;
        float s = S;
        float y = 14 * s;

        // Baslik ve alt baslik
        var tf = TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        int th = TextRenderer.MeasureText(g, "Ag", Theme.TitleFont).Height;
        TextRenderer.DrawText(g, _title, Theme.TitleFont, new Rectangle(0, (int)y, Width, th), t.Text, tf);
        y += th + 2 * s;
        int sh = TextRenderer.MeasureText(g, "Ag", Theme.SubFont).Height;
        TextRenderer.DrawText(g, _subtitle, Theme.SubFont, new Rectangle(0, (int)y, Width, sh), t.SubText, tf);
        y += sh + 8 * s;

        // Gorsel alani
        float imgH = Math.Max(20 * s, Height - y - 58 * s);
        float imgW = imgH * 1.15f;
        var imgR = new RectangleF((Width - imgW) / 2, y, imgW, imgH);

        // Arkadaki hafif parilti
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse(RectangleF.Inflate(imgR, imgW * 0.35f, imgH * 0.15f));
            using var pg = new PathGradientBrush(gp)
            {
                CenterColor = Color.FromArgb(t.Dark ? 75 : 110, t.Glow),
                SurroundColors = new[] { Color.FromArgb(0, t.Glow) },
            };
            g.FillPath(pg, gp);
        }

        if (Theme.HeadsetImage is Image img)
        {
            float oran = Math.Min(imgR.Width / img.Width, imgR.Height / img.Height);
            float w = img.Width * oran, h = img.Height * oran;
            g.DrawImage(img, imgR.X + (imgR.Width - w) / 2, imgR.Y + (imgR.Height - h) / 2, w, h);
        }
        else
        {
            Theme.DrawHeadset(g, imgR);
        }

        // Pil yazisi: "Pil %80" / "Battery 80%"
        float by = imgR.Bottom + 10 * s;
        string etiket = L.T("app.battery");
        string deger = _battery is int b ? L.F("app.percent", b) : "--";
        var nf = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        var e1 = TextRenderer.MeasureText(g, etiket, Theme.SubFont, Size.Empty, nf);
        var e2 = TextRenderer.MeasureText(g, deger, Theme.NumFont, Size.Empty, nf);
        int bosluk = (int)(6 * s);
        int toplam = e1.Width + bosluk + e2.Width;
        int lx = (Width - toplam) / 2;
        int lh = Math.Max(e1.Height, e2.Height);
        TextRenderer.DrawText(g, etiket, Theme.SubFont, new Rectangle(lx, (int)by + (lh - e1.Height), e1.Width, e1.Height), t.SubText, nf);
        TextRenderer.DrawText(g, deger, Theme.NumFont, new Rectangle(lx + e1.Width + bosluk, (int)by + (lh - e2.Height), e2.Width, e2.Height), t.Text, nf);

        // Pil cubugu
        float barW = 120 * s, barH = 6 * s;
        var track = new RectangleF((Width - barW) / 2, by + lh + 8 * s, barW, barH);
        Theme.FillRound(g, t.Track, track, barH / 2);
        if (_battery is int p && p > 0)
        {
            var fill = new RectangleF(track.X, track.Y, Math.Max(barH, barW * Math.Min(p, 100) / 100f), barH);
            Theme.FillRound(g, Theme.BatteryColor(p), fill, barH / 2);
        }
    }
}

// ---------------------------------------------------------------- mod secici

sealed class SegmentedControl : ThemedControl
{
    string[] _items = Array.Empty<string>();
    int _selected = -1, _busy = -1, _hot = -1;

    public event Action<int>? SegmentClicked;
    /// <summary>DropdownIndex'teki dilimin sagindaki ▾ alanina tiklandi.</summary>
    public event Action<int>? DropdownClicked;

    public SegmentedControl()
    {
        Cursor = Cursors.Hand;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string[] Items { get => _items; set { _items = value; Invalidate(); } }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex { get => _selected; set { if (_selected != value) { _selected = value; Invalidate(); } } }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int BusyIndex { get => _busy; set { if (_busy != value) { _busy = value; Invalidate(); } } }

    /// <summary>Secili dilimin rengi dilime gore farkli olabilir (null: tema vurgu rengi).</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color[]? ItemColors { get; set; }

    /// <summary>Bu dilimin saginda ayri tiklanabilir bir ▾ alani olur (-1: yok).</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int DropdownIndex { get; set; } = -1;

    float OkGenisligi => 22 * S;

    bool OkAlanindaMi(int i, Point p) =>
        i == DropdownIndex && p.X >= Segment(i).Right - OkGenisligi;

    /// <summary>Satir icindeki kucuk secici icin daha kucuk yazi ve koseler.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Compact { get; set; }

    RectangleF Segment(int i)
    {
        float pad = 3 * S;
        float w = (Width - 2 * pad) / Math.Max(1, _items.Length);
        return new RectangleF(pad + i * w, pad, w, Height - 2 * pad);
    }

    int IndexAt(Point p)
    {
        for (int i = 0; i < _items.Length; i++)
            if (Segment(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.HighQuality(g);
        var t = Theme;
        float s = S;

        float dis = (Compact ? 6 : 8) * s, ic = (Compact ? 4 : 6) * s;
        var font = Compact ? Theme.SubFont : Theme.BodyFont;

        var outer = new RectangleF(0.5f * s, 0.5f * s, Width - 1 * s - 1, Height - 1 * s - 1);
        using (var pen = new Pen(t.SegBorder, Math.Max(1, s)))
        using (var path = Theme.Round(outer, dis))
            g.DrawPath(pen, path);

        for (int i = 0; i < _items.Length; i++)
        {
            var r = Segment(i);
            bool secili = i == _selected;
            if (secili)
            {
                Color vurgu = ItemColors != null && i < ItemColors.Length ? ItemColors[i] : t.Accent;
                Theme.FillRound(g, Enabled ? vurgu : Color.FromArgb(120, vurgu), r, ic);
            }
            else if (i == _hot && Enabled)
                Theme.FillRound(g, t.Hover, r, ic);

            Color renk = secili ? Color.White : (Enabled ? t.Text : t.SubText);
            string yazi = _items[i] + (i == _busy ? " …" : "");

            if (i == DropdownIndex)
            {
                // Sagda ince bir cizgiyle ayrilmis ▾ alani
                var ok = new RectangleF(r.Right - OkGenisligi, r.Y, OkGenisligi, r.Height);
                if (i == _hot && _okHot && Enabled && !secili)
                    Theme.FillRound(g, t.Divider, ok, ic);
                using (var pen = new Pen(Color.FromArgb(secili ? 110 : 80, renk), Math.Max(1, s)))
                    g.DrawLine(pen, ok.X, ok.Y + ok.Height * 0.25f, ok.X, ok.Bottom - ok.Height * 0.25f);
                TextRenderer.DrawText(g, Theme.GlyphChevronDown, Theme.IconSmall, Rectangle.Round(ok), renk,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                r = new RectangleF(r.X, r.Y, r.Width - OkGenisligi, r.Height);
            }

            TextRenderer.DrawText(g, yazi, font, Rectangle.Round(r), renk,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    bool _okHot;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = IndexAt(e.Location);
        bool ok = h >= 0 && OkAlanindaMi(h, e.Location);
        if (h != _hot || ok != _okHot) { _hot = h; _okHot = ok; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hot = -1;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (!Enabled || e.Button != MouseButtons.Left) return;
        int i = IndexAt(e.Location);
        if (i < 0) return;
        if (OkAlanindaMi(i, e.Location)) DropdownClicked?.Invoke(i);
        else SegmentClicked?.Invoke(i);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }
}

// ---------------------------------------------------------------- menu satiri

enum RowAccessory { None, Chevron, External, Toggle }

sealed class MenuRow : ThemedControl
{
    bool _hover, _checked;

    public MenuRow(string glyph, string text, RowAccessory accessory = RowAccessory.None)
    {
        Glyph = glyph;
        Text = text;
        Accessory = accessory;
        Cursor = Cursors.Hand;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Glyph { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public RowAccessory Accessory { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked { get => _checked; set { if (_checked != value) { _checked = value; Invalidate(); } } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.HighQuality(g);
        var t = Theme;
        float s = S;

        if (_hover && Enabled)
            Theme.FillRound(g, t.Hover, new RectangleF(6 * s, 2 * s, Width - 12 * s, Height - 4 * s), 6 * s);

        var orta = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, Glyph, Theme.IconFont, new Rectangle((int)(14 * s), 0, (int)(28 * s), Height), t.Text, orta);
        TextRenderer.DrawText(g, Text, Theme.BodyFont, new Rectangle((int)(52 * s), 0, Width - (int)(120 * s), Height), Enabled ? t.Text : t.SubText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

        switch (Accessory)
        {
            case RowAccessory.Chevron:
            case RowAccessory.External:
                string glyph = Accessory == RowAccessory.Chevron ? Theme.GlyphChevron : Theme.GlyphExternal;
                TextRenderer.DrawText(g, glyph, Theme.IconSmall, new Rectangle(Width - (int)(44 * s), 0, (int)(28 * s), Height), t.SubText, orta);
                break;

            case RowAccessory.Toggle:
                float tw = 40 * s, th = 20 * s;
                var pill = new RectangleF(Width - tw - 18 * s, (Height - th) / 2, tw, th);
                float knob = th - 8 * s;
                if (_checked)
                {
                    Theme.FillRound(g, t.Accent, pill, th / 2);
                    using var kb = new SolidBrush(Color.White);
                    g.FillEllipse(kb, pill.Right - knob - 4 * s, pill.Y + 4 * s, knob, knob);
                }
                else
                {
                    using (var pen = new Pen(t.SubText, Math.Max(1, s)))
                    using (var path = Theme.Round(pill, th / 2))
                        g.DrawPath(pen, path);
                    using var kb = new SolidBrush(t.SubText);
                    g.FillEllipse(kb, pill.X + 4 * s, pill.Y + 4 * s, knob, knob);
                }
                break;
        }
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }
}

// ---------------------------------------------------------------- sagda secici olan satir

/// <summary>Solda simge ve yazi, sagda kucuk bir secici (Tema, Dil, Ses cikisi).</summary>
sealed class OptionRow : ThemedControl
{
    public readonly SegmentedControl Seg = new() { Compact = true };

    public OptionRow(string glyph, int segWidth)
    {
        Glyph = glyph;
        SegWidth = segWidth;
        Controls.Add(Seg);
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Glyph { get; set; }

    /// <summary>Secicinin 96 DPI'daki genisligi.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SegWidth { get; set; }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        float s = S;
        int w = (int)(SegWidth * s), h = (int)(30 * s);
        Seg.SetBounds(Width - w - (int)(16 * s), (Height - h) / 2, w, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.HighQuality(g);
        var t = Theme;
        float s = S;
        var orta = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, Glyph, Theme.IconFont, new Rectangle((int)(14 * s), 0, (int)(28 * s), Height), t.Text, orta);
        int yaziW = Math.Max(0, Seg.Left - (int)(60 * s));
        TextRenderer.DrawText(g, Text, Theme.BodyFont, new Rectangle((int)(52 * s), 0, yaziW, Height), t.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }
}

// ---------------------------------------------------------------- ses cubugu

/// <summary>Solda sessiz dugmesi olan simge, ortada surukelenebilir cubuk, sagda yuzde.</summary>
sealed class SliderRow : ThemedControl
{
    float _value;
    bool _muted, _drag;

    public event Action<float>? ValueChanged;
    public event Action? MuteClicked;

    public SliderRow()
    {
        Cursor = Cursors.Hand;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Value
    {
        get => _value;
        set
        {
            if (_drag) return; // surukleme sirasinda disaridan gelen deger cubugu ziplatmasin
            _value = Math.Clamp(value, 0f, 1f);
            Invalidate();
        }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Muted { get => _muted; set { if (_muted != value) { _muted = value; Invalidate(); } } }

    Rectangle GlyphRect => new((int)(10 * S), 0, (int)(36 * S), Height);
    RectangleF Track => new(56 * S, Height / 2f - 2 * S, Math.Max(10, Width - 56 * S - 72 * S), 4 * S);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.HighQuality(g);
        var t = Theme;
        float s = S;

        var orta = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, _muted ? Theme.GlyphMute : Theme.GlyphVolume, Theme.IconFont,
            new Rectangle((int)(14 * s), 0, (int)(28 * s), Height), Enabled ? t.Text : t.SubText, orta);

        var tr = Track;
        Theme.FillRound(g, t.Track, tr, tr.Height / 2);
        float x = tr.X + tr.Width * _value;
        if (_value > 0)
            Theme.FillRound(g, _muted || !Enabled ? t.SubText : t.Accent, new RectangleF(tr.X, tr.Y, x - tr.X, tr.Height), tr.Height / 2);

        float r = 8 * s;
        using (var b = new SolidBrush(Enabled ? (_muted ? t.SubText : t.Accent) : t.Track))
            g.FillEllipse(b, x - r, tr.Y + tr.Height / 2 - r, 2 * r, 2 * r);
        using (var b = new SolidBrush(t.Back))
            g.FillEllipse(b, x - r * 0.45f, tr.Y + tr.Height / 2 - r * 0.45f, r * 0.9f, r * 0.9f);

        string yuzde = L.F("app.percent", (int)Math.Round(_value * 100));
        TextRenderer.DrawText(g, yuzde, Theme.SubFont, new Rectangle(Width - (int)(64 * s), 0, (int)(48 * s), Height),
            t.SubText, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }

    void SetFromX(int x)
    {
        var tr = Track;
        _value = Math.Clamp((x - tr.X) / tr.Width, 0f, 1f);
        Invalidate();
        ValueChanged?.Invoke(_value);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.Button != MouseButtons.Left) return;
        if (GlyphRect.Contains(e.Location))
        {
            MuteClicked?.Invoke();
            return;
        }
        if (e.X >= Track.X - 10 * S)
        {
            _drag = true;
            Capture = true;
            SetFromX(e.X);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag) SetFromX(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _drag = false;
        Capture = false;
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }
}

// ---------------------------------------------------------------- ayrac cizgisi

sealed class Divider : ThemedControl
{
    protected override void OnPaint(PaintEventArgs e)
    {
        float s = S;
        using var pen = new Pen(Theme.Divider, Math.Max(1, s));
        float y = Height / 2f;
        e.Graphics.DrawLine(pen, 16 * s, y, Width - 16 * s, y);
    }
}

// ---------------------------------------------------------------- sag tik menusu renkleri

sealed class MenuRenderer : ToolStripProfessionalRenderer
{
    readonly Theme _t;

    public MenuRenderer(Theme t) : base(new MenuColors(t))
    {
        _t = t;
        RoundedEdges = false;
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? _t.Text : _t.SubText;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = _t.SubText;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        Theme.HighQuality(g);
        var r = e.ImageRectangle;
        Theme.FillRound(g, _t.Accent, r, 3);
        TextRenderer.DrawText(g, Theme.GlyphCheck, Theme.IconSmall, r, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    sealed class MenuColors : ProfessionalColorTable
    {
        readonly Theme _t;
        public MenuColors(Theme t) { _t = t; UseSystemColors = false; }

        public override Color ToolStripDropDownBackground => _t.Back;
        public override Color ImageMarginGradientBegin => _t.Back;
        public override Color ImageMarginGradientMiddle => _t.Back;
        public override Color ImageMarginGradientEnd => _t.Back;
        public override Color MenuBorder => _t.Divider;
        public override Color MenuItemBorder => _t.Hover;
        public override Color MenuItemSelected => _t.Hover;
        public override Color MenuItemSelectedGradientBegin => _t.Hover;
        public override Color MenuItemSelectedGradientEnd => _t.Hover;
        public override Color MenuItemPressedGradientBegin => _t.Hover;
        public override Color MenuItemPressedGradientEnd => _t.Hover;
        public override Color SeparatorDark => _t.Divider;
        public override Color SeparatorLight => _t.Back;
        public override Color CheckBackground => _t.Accent;
        public override Color CheckSelectedBackground => _t.Accent;
        public override Color CheckPressedBackground => _t.Accent;
    }
}
