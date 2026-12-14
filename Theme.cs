using System.Drawing.Drawing2D;
using System.Reflection;
using Microsoft.Win32;

namespace JblTray;

/// <summary>Renkler, yazi tipleri ve ortak cizim yardimcilari. Windows temasini izler.</summary>
sealed class Theme
{
    public bool Dark { get; private init; }
    public Color Back { get; private init; }
    public Color Hover { get; private init; }
    public Color Text { get; private init; }
    public Color SubText { get; private init; }
    public Color Divider { get; private init; }
    public Color Accent { get; private init; }
    public Color SegBorder { get; private init; }
    public Color Track { get; private init; }
    public Color Glow { get; private init; }

    public static readonly Color Green = Color.FromArgb(52, 199, 89);
    public static readonly Color Orange = Color.FromArgb(255, 159, 10);
    public static readonly Color Red = Color.FromArgb(255, 69, 58);

    static readonly Theme DarkTheme = new()
    {
        Dark = true,
        Back = Color.FromArgb(44, 44, 46),
        Hover = Color.FromArgb(60, 60, 64),
        Text = Color.FromArgb(242, 242, 245),
        SubText = Color.FromArgb(170, 170, 176),
        Divider = Color.FromArgb(66, 66, 70),
        Accent = Color.FromArgb(76, 141, 255),
        SegBorder = Color.FromArgb(112, 112, 118),
        Track = Color.FromArgb(78, 78, 84),
        Glow = Color.FromArgb(80, 110, 175),
    };

    static readonly Theme LightTheme = new()
    {
        Dark = false,
        Back = Color.FromArgb(249, 249, 251),
        Hover = Color.FromArgb(234, 234, 239),
        Text = Color.FromArgb(24, 24, 26),
        SubText = Color.FromArgb(96, 96, 104),
        Divider = Color.FromArgb(222, 222, 228),
        Accent = Color.FromArgb(46, 110, 240),
        SegBorder = Color.FromArgb(188, 188, 196),
        Track = Color.FromArgb(220, 220, 226),
        Glow = Color.FromArgb(170, 195, 240),
    };

    /// <summary>Ayardaki tema; "auto" ise Windows'un uygulama temasi.</summary>
    public static Theme Current() => Settings.ThemeMode switch
    {
        "dark" => DarkTheme,
        "light" => LightTheme,
        _ => IsDarkMode() ? DarkTheme : LightTheme,
    };

    static bool IsDarkMode()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Mod renkleri: panel secicisi ve tepsi simgesi ayni renkleri kullanir.</summary>
    public static Color ModeColor(AncMode m) => m switch
    {
        AncMode.NoiseCancelling => Color.FromArgb(56, 132, 255),
        AncMode.AmbientAware => Color.FromArgb(240, 140, 20),
        AncMode.TalkThru => Color.FromArgb(34, 170, 85),
        _ => Color.FromArgb(120, 130, 145),
    };

    public static Color BatteryColor(int pct) => pct > 30 ? Green : pct > 15 ? Orange : Red;

    // ------------------------------------------------------------ yazi tipleri

    static readonly string UiFamily = FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    public static readonly string IconFamily = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    public static readonly Font TitleFont = new(UiFamily, 14f, FontStyle.Bold);
    public static readonly Font SubFont = new(UiFamily, 10.5f);
    public static readonly Font BodyFont = new(UiFamily, 11f);
    public static readonly Font NumFont = new(UiFamily, 11f, FontStyle.Bold);
    public static readonly Font IconFont = new(IconFamily, 12f);
    public static readonly Font IconSmall = new(IconFamily, 9f);

    static bool FontExists(string name)
    {
        try
        {
            using var f = new Font(name, 10f);
            return f.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    // Segoe Fluent Icons / MDL2 Assets karakterleri
    public const string GlyphSettings = "";
    public const string GlyphHistory = "";
    public const string GlyphBluetooth = "";
    public const string GlyphPower = "";
    public const string GlyphClose = "";
    public const string GlyphChevron = "";
    public const string GlyphExternal = "";
    public const string GlyphCheck = "";
    public const string GlyphVolume = "";
    public const string GlyphMute = "";
    public const string GlyphOutput = "";
    public const string GlyphTheme = "";
    public const string GlyphLanguage = "";
    public const string GlyphLink = "\uE71B";
    public const string GlyphChevronDown = "\uE70D";
    public const string GlyphBattery = "\uE83F";
    public const string GlyphHeadphone = "\uE7F6";

    // ------------------------------------------------------------ cizim

    public static void HighQuality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0)
        {
            p.AddRectangle(r);
            return p;
        }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, Color c, RectangleF r, float radius)
    {
        using var b = new SolidBrush(c);
        using var p = Round(r, radius);
        g.FillPath(b, p);
    }

    /// <summary>
    /// Kulaklik gorseli: once exe'nin yanindaki Assets\kulaklik.png, sonra
    /// projeye gomulu kulaklik.png. Ikisi de yoksa null (vektor cizim kullanilir).
    /// </summary>
    public static Image? HeadsetImage => _image.Value;

    static readonly Lazy<Image?> _image = new(() =>
    {
        try
        {
            string dosya = Path.Combine(AppContext.BaseDirectory, "Assets", "kulaklik.png");
            if (File.Exists(dosya))
            {
                using var tmp = Image.FromFile(dosya);
                return new Bitmap(tmp);
            }
            using var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("kulaklik.png");
            if (st != null)
            {
                using var tmp = Image.FromStream(st);
                return new Bitmap(tmp);
            }
        }
        catch
        {
        }
        return null;
    });

    /// <summary>Gorsel yoksa kullanilan basit, markasiz kulak ustu kulaklik cizimi.</summary>
    public static void DrawHeadset(Graphics g, RectangleF r)
    {
        // En-boy oranini koru
        float w = Math.Min(r.Width, r.Height * 1.05f);
        float h = w / 1.05f;
        r = new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);

        // Kafa bandi
        var arc = new RectangleF(r.X + w * 0.14f, r.Y + h * 0.04f, w * 0.72f, h * 0.92f);
        using (var band = new Pen(Color.FromArgb(58, 58, 63), w * 0.085f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(band, arc, 180, 180);
        using (var hi = new Pen(Color.FromArgb(105, 105, 112), w * 0.022f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(hi, RectangleF.Inflate(arc, -w * 0.02f, -h * 0.02f), 205, 130);

        // Kulakliklar
        foreach (float cx in new[] { 0.165f, 0.835f })
        {
            var cup = new RectangleF(r.X + w * (cx - 0.12f), r.Y + h * 0.42f, w * 0.24f, h * 0.48f);
            using (var gb = new LinearGradientBrush(cup, Color.FromArgb(72, 72, 78), Color.FromArgb(22, 22, 25), 90f))
            using (var path = Round(cup, w * 0.09f))
                g.FillPath(gb, path);

            var pad = RectangleF.Inflate(cup, -w * 0.035f, -h * 0.05f);
            using (var pb = new LinearGradientBrush(pad, Color.FromArgb(40, 40, 44), Color.FromArgb(14, 14, 16), 90f))
            using (var path = Round(pad, w * 0.06f))
                g.FillPath(pb, path);

            var shine = new RectangleF(cup.X + cup.Width * 0.18f, cup.Y + cup.Height * 0.08f, cup.Width * 0.18f, cup.Height * 0.35f);
            using var sb = new SolidBrush(Color.FromArgb(40, 255, 255, 255));
            using var sp = Round(shine, shine.Width / 2);
            g.FillPath(sb, sp);
        }
    }
}
