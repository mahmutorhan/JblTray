using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace JblTray;

/// <summary>
/// Uygulamanin merkezi: tepsi ikonu, sol tik paneli, sag tik menusu,
/// baglaninca cikan kart, ses cikislari ve kulaklikla konusan JblDevice.
/// </summary>
sealed class TrayContext : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "JblTray";
    const int DusukPil = 15;

    readonly NotifyIcon _tray;
    readonly ContextMenuStrip _menu;
    readonly ToolStripMenuItem _baslik, _pil, _nc, _amb, _thru, _kapali;
    readonly ToolStripMenuItem _bluetooth, _baglanti, _cikisMenu, _ayarlar, _yeniden, _gunluk, _cikis;
    readonly PanelForm _panel = new();
    readonly ConnectedCard _kart = new();
    readonly Control _ui;
    readonly JblDevice _jbl = new();
    readonly AudioService _ses = new();
    readonly RadioService _radyo = new();
    // Ses baglantisini kisa sorgularla yoklar (hicbir nesneyi acik tutmadan)
    readonly System.Windows.Forms.Timer _yoklama = new() { Interval = 2000 };
    // Pil ve ANC durumunu tazeler: panel aciksa 3 sn'de, degilse 60 sn'de bir
    readonly System.Windows.Forms.Timer _tazele = new() { Interval = 60000 };
    readonly System.Windows.Forms.Timer _sesTakip = new() { Interval = 1000 };
    readonly string _logYolu;
    readonly List<LogEntry> _kayitlar = new();

    LogForm? _logForm;
    SettingsForm? _ayarForm;

    // kulaklik durumu
    byte? _s18, _s19, _s1A;
    bool _baglantiIslemi; // baglan / baglantiyi kes suruyor
    bool _bagli;
    bool _kartBekliyor;
    int? _yuzde;
    bool _dusukPilUyarildi;
    AncMode _mod = AncMode.Unknown;
    AncMode? _beklenen;
    IntPtr _ikonHandle;

    // ses durumu
    AudioService.Output? _kulaklikCikis, _hoparlorCikis;
    int _cikisIndex = -1;
    float? _hacim;
    bool _sessiz;

    public TrayContext()
    {
        // Arka plan olaylarini arayuz thread'ine tasimak icin gizli bir kontrol
        _ui = new Control();
        _ui.CreateControl();

        string klasor = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JblTray");
        Directory.CreateDirectory(klasor);
        _logYolu = Path.Combine(klasor, "jbltray.log");

        // ---------------------------------------------------- sag tik menusu
        _baslik = new ToolStripMenuItem("JBL") { Enabled = false };
        _baslik.Font = new Font(Theme.BodyFont, FontStyle.Bold);
        _pil = new ToolStripMenuItem("") { Enabled = false };
        _nc = new ToolStripMenuItem("", null, (_, _) => ModSec(AncMode.NoiseCancelling));
        _amb = new ToolStripMenuItem("", null, (_, _) => ModSec(AncMode.AmbientAware));
        _thru = new ToolStripMenuItem("", null, (_, _) => ModSec(AncMode.TalkThru));
        _kapali = new ToolStripMenuItem("", null, (_, _) => ModSec(AncMode.Off));

        _cikisMenu = new ToolStripMenuItem("");
        _cikisMenu.DropDownItems.Add(new ToolStripMenuItem("-") { Enabled = false }); // ok gorunsun diye yer tutucu

        _ayarlar = new ToolStripMenuItem("", null, (_, _) => AyarlariAc());
        _bluetooth = new ToolStripMenuItem("Bluetooth", null, (_, _) => BluetoothDegistir());
        _baglanti = new ToolStripMenuItem("", null, (_, _) => BaglantiDegistir());
        _yeniden = new ToolStripMenuItem("", null, async (_, _) => await _jbl.RefreshAsync());
        _gunluk = new ToolStripMenuItem("", null, (_, _) => GunlukAc());
        _cikis = new ToolStripMenuItem("", null, (_, _) => Cik());

        _menu = new ContextMenuStrip { Font = Theme.BodyFont };
        _menu.Items.AddRange(new ToolStripItem[]
        {
            _baslik, _pil, new ToolStripSeparator(),
            _nc, _amb, _thru, _kapali, new ToolStripSeparator(),
            _cikisMenu, new ToolStripSeparator(),
            _bluetooth, _baglanti, new ToolStripSeparator(),
            _ayarlar, _gunluk, _yeniden, new ToolStripSeparator(),
            _cikis,
        });
        _menu.Opening += (_, _) =>
        {
            SesYenile();
            CikisMenusuDoldur();
            Guncelle();
            _menu.Renderer = new MenuRenderer(Theme.Current());
            _cikisMenu.DropDown.Renderer = _menu.Renderer;
        };

        // ---------------------------------------------------- tepsi ikonu
        _tray = new NotifyIcon { ContextMenuStrip = _menu, Visible = true };
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            // Panel acikken ikona tiklanirsa panel once odagi kaybedip kapanir;
            // ayni tiklamayla hemen yeniden acilmasin.
            if ((DateTime.UtcNow - _panel.HiddenAt).TotalMilliseconds < 400) return;
            if (_panel.Visible) _panel.HidePanel();
            else PaneliAc();
        };

        // ---------------------------------------------------- panel ve kart
        _panel.ModeClicked += ModSec;
        _panel.OutputClicked += CikisSec;
        _panel.VolumeChanged += v => { _ses.Volume = v; _hacim = v; };
        _panel.MuteClicked += () => { _ses.Muted = !_ses.Muted; SesYenile(); Guncelle(); };
        _panel.SettingsClicked += AyarlariAc;
        _panel.ConnectClicked += BaglantiDegistir;
        _panel.SpeakerListClicked += HoparlorListesi;
        _panel.BluetoothToggleClicked += BluetoothDegistir;
        _radyo.Changed += () => UI(() =>
        {
            Guncelle();
            _ = _jbl.PollAsync();
        });
        _panel.ExitClicked += Cik;
        _panel.VisibleChanged += (_, _) =>
        {
            if (_panel.Visible) _sesTakip.Start();
            else _sesTakip.Stop();
            // Panel acikken durumu sik tazele (tusla yapilan mod degisikligi gorunsun)
            _tazele.Interval = _panel.Visible ? 3000 : 60000;
            if (_panel.Visible && _bagli && !_baglantiIslemi) _ = _jbl.RefreshAsync();
        };
        _kart.Clicked += PaneliAc;

        // Panel acikken ses duzeyi baska yerden (klavye vb.) degisirse cubugu guncelle
        _sesTakip.Tick += (_, _) =>
        {
            float? h = _ses.Volume;
            bool m = _ses.Muted;
            if (h != _hacim || m != _sessiz)
            {
                _hacim = h;
                _sessiz = m;
                Guncelle();
            }
        };

        // ---------------------------------------------------- kulaklik olaylari
        _jbl.Log += (k, m) => UI(() => Yaz(k, m));
        _jbl.ConnectionChanged += c => UI(() =>
        {
            _bagli = c;
            if (c)
            {
                _kartBekliyor = true;
                // Ses baglantisi yeni kurulunca BLE tarafinin hazir olmasi biraz surebilir
                _ = Task.Delay(1500).ContinueWith(_ => UI(() => { _ = _jbl.RefreshAsync(); }));
            }
            else
            {
                _mod = AncMode.Unknown;
                _s18 = _s19 = _s1A = null;
                _yuzde = null;
                _dusukPilUyarildi = false;
                _kartBekliyor = false;
            }
            Guncelle();

            // Windows ses aygitini baglantidan biraz sonra olusturuyor/kaldiriyor
            _ = Task.Delay(2500).ContinueWith(_ => UI(() => { SesYenile(); Guncelle(); }));
        });
        _jbl.BatteryChanged += p => UI(() =>
        {
            _yuzde = p;
            if (p < DusukPil && !_dusukPilUyarildi)
            {
                _dusukPilUyarildi = true;
                _tray.ShowBalloonTip(5000, _jbl.Name, L.F("app.batteryLow", p), ToolTipIcon.Warning);
            }
            Guncelle();
        });
        _jbl.StateChanged += degerler => UI(() =>
        {
            foreach (var (id, v) in degerler)
            {
                if (id == JblProtocol.IdAnc) _s18 = v;
                else if (id == JblProtocol.IdAmbient) _s19 = v;
                else if (id == JblProtocol.IdTalkThru) _s1A = v;
            }
            if (_s18 is byte a && _s19 is byte b && _s1A is byte c)
            {
                var yeni = JblProtocol.ModeFromState(a, b, c);
                if (yeni != _mod)
                {
                    Yaz(LogKind.Info, L.F("log.mode", JblProtocol.Name(yeni)));
                    Yaz(LogKind.Detail, DurumMetni());
                }
                _mod = yeni;

                // Baglaninca kart, mod ogrenildikten sonra bir kez gosterilir
                if (_kartBekliyor)
                {
                    _kartBekliyor = false;
                    _kart.Popup(_jbl.Name, KartAltBaslik(), _yuzde);
                }
            }
            Guncelle();
        });

        _yoklama.Tick += async (_, _) =>
        {
            if (!_baglantiIslemi) await _jbl.PollAsync();
        };
        _tazele.Tick += async (_, _) =>
        {
            if (_bagli && !_baglantiIslemi && _beklenen == null) await _jbl.RefreshAsync();
        };

        MetinleriYenile();
        SesYenile();
        Guncelle();
        _ = BaslatAsync();
    }

    // ============================================================ kulaklik

    static string Hx(byte? b) => b is byte x ? x.ToString("X2") : "??";

    string DurumMetni() => $"0x18={Hx(_s18)} 0x19={Hx(_s19)} 0x1A={Hx(_s1A)}";

    string KartAltBaslik() => $"{L.T("app.justConnected")} · {JblProtocol.Name(_mod)}";

    async Task BaslatAsync()
    {
        Yaz(LogKind.Info, L.F("log.started", Application.ProductVersion));
        await _radyo.InitAsync();
        await _jbl.StartAsync();
        _bagli = _jbl.IsConnected;
        Guncelle();
        _yoklama.Start();
        _tazele.Start();
        if (!_bagli) return;

        _kartBekliyor = true;
        await _jbl.RefreshAsync();
    }

    /// <summary>Bilgisayarin Bluetooth radyosunu acar ya da kapatir.</summary>
    async void BluetoothDegistir()
    {
        if (!_radyo.Available || _baglantiIslemi) return;
        bool ac = !_radyo.IsOn;
        if (!ac) await _jbl.CloseAsync(); // kapatmadan once kanali birak
        Yaz(LogKind.Info, L.T(ac ? "log.btOn" : "log.btOff"));
        if (!await _radyo.SetAsync(ac)) Yaz(LogKind.Warn, L.T("bt.failed"));
        Guncelle();
    }

    /// <summary>Kulaklik bagliysa baglantisini keser, degilse baglar (Windows'un ses surucusu uzerinden).</summary>
    async void BaglantiDegistir()
    {
        if (_baglantiIslemi) return;
        _baglantiIslemi = true;
        bool baglan = !_bagli;
        Guncelle();
        try
        {
            // Bluetooth kapaliysa once ac; kulaklik genelde kendiliginden baglanir
            if (baglan && _radyo.Available && !_radyo.IsOn)
            {
                Yaz(LogKind.Info, L.T("log.btOffConnecting"));
                if (!await _radyo.SetAsync(true))
                {
                    Yaz(LogKind.Warn, L.T("log.btOnFailed"));
                    return;
                }
                for (int i = 0; i < 16 && !_jbl.IsConnected; i++)
                {
                    await Task.Delay(500);
                    await _jbl.PollAsync();
                }
                if (_jbl.IsConnected) return;
            }

            // Kendi BLE kanalimizi once kapat ki Windows baglantiyi kesebilsin
            if (!baglan) await _jbl.CloseAsync();

            string ad = _jbl.Name;
            Yaz(LogKind.Info, L.T(baglan ? "log.connecting" : "log.disconnecting"));
            int n = await AudioService.BluetoothAsync(
                o => o.Contains(ad, StringComparison.OrdinalIgnoreCase) || o.Contains("JBL", StringComparison.OrdinalIgnoreCase),
                baglan,
                m => UI(() => Yaz(LogKind.Detail, m.Trim())));
            Yaz(LogKind.Detail, L.F("log.requestSent", n));
            if (n == 0)
            {
                Yaz(LogKind.Warn, L.T("conn.failed"));
                return;
            }

            // Sonucu bekle: en fazla ~10 sn, yarim saniyede bir yokla
            for (int i = 0; i < 20 && _jbl.IsConnected != baglan; i++)
            {
                await Task.Delay(500);
                await _jbl.PollAsync();
            }

            // Olmadiysa istegi bir kez daha gonder ve tekrar bekle
            if (_jbl.IsConnected != baglan)
            {
                Yaz(LogKind.Warn, L.T("log.retrying"));
                if (!baglan) await _jbl.CloseAsync();
                await AudioService.BluetoothAsync(
                    o => o.Contains(ad, StringComparison.OrdinalIgnoreCase) || o.Contains("JBL", StringComparison.OrdinalIgnoreCase),
                    baglan,
                    m => UI(() => Yaz(LogKind.Detail, m.Trim())));
                for (int i = 0; i < 20 && _jbl.IsConnected != baglan; i++)
                {
                    await Task.Delay(500);
                    await _jbl.PollAsync();
                }
            }

            if (_jbl.IsConnected != baglan)
                Yaz(LogKind.Warn, L.T(baglan ? "log.connectFailed" : "log.disconnectFailed"));
        }
        finally
        {
            _baglantiIslemi = false;
            Guncelle();
        }
    }

    async void ModSec(AncMode hedef)
    {
        if (_beklenen != null) return;
        if (hedef == _mod) return;
        if (!_bagli) return;

        if (_mod == AncMode.Unknown)
        {
            Yaz(LogKind.Warn, L.T("log.stateUnknown"));
            await _jbl.ReadStateAsync();
            return;
        }

        // Hedef modun anahtarini ac; kulaklik digerlerini kendisi kapatiyor.
        // "Kapali" icin kulaklik sadece ANC'nin (0x18) kapatilmasini kabul ediyor:
        // Ambient (0x19) ya da TalkThru (0x1A) 7F yapilinca onaylayip yok sayiyor.
        ushort anahtar = hedef == AncMode.Off ? JblProtocol.IdAnc : JblProtocol.IdFor(hedef)!.Value;
        byte deger = hedef == AncMode.Off ? JblProtocol.Off : JblProtocol.On;

        _beklenen = hedef;
        Guncelle();
        Yaz(LogKind.Info, L.F("log.modeRequest", JblProtocol.Name(hedef)));
        Yaz(LogKind.Detail, $"0x{anahtar:X2} = {deger:X2}");

        try
        {
            if (hedef == AncMode.Off && _mod != AncMode.NoiseCancelling)
            {
                // 1. deneme: dogrudan "ANC kapat" (v0.7.1'de dogrudan gectigi goruldu)
                if (!await _jbl.SendAsync(JblProtocol.Set(JblProtocol.IdAnc, JblProtocol.Off))) return;
                await Task.Delay(800);
                if (_mod != AncMode.Off)
                {
                    await _jbl.ReadStateAsync();
                    await Task.Delay(500);
                }
                if (_mod == AncMode.Off)
                {
                    Yaz(LogKind.Ok, L.F("log.modeOk", JblProtocol.Name(hedef)));
                    return;
                }

                // 2. deneme: once NC'ye gec, sonra kapat
                Yaz(LogKind.Detail, L.T("log.offViaNc"));
                if (!await _jbl.SendAsync(JblProtocol.Set(JblProtocol.IdAnc, JblProtocol.On))) return;
                await Task.Delay(800);
                if (_mod != AncMode.NoiseCancelling)
                {
                    await _jbl.ReadStateAsync();
                    await Task.Delay(500);
                }
                if (_mod != AncMode.NoiseCancelling)
                {
                    Yaz(LogKind.Warn, L.F("log.modeFailed", JblProtocol.Name(hedef)));
                    Yaz(LogKind.Detail, DurumMetni());
                    return;
                }
            }

            if (!await _jbl.SendAsync(JblProtocol.Set(anahtar, deger))) return;
            await Task.Delay(800);
            if (_mod != hedef)
            {
                await _jbl.ReadStateAsync();
                await Task.Delay(500);
            }

            if (_mod == hedef)
            {
                Yaz(LogKind.Ok, L.F("log.modeOk", JblProtocol.Name(hedef)));
            }
            else
            {
                Yaz(LogKind.Warn, L.F("log.modeFailed", JblProtocol.Name(hedef)));
                Yaz(LogKind.Detail, DurumMetni());
            }
        }
        finally
        {
            _beklenen = null;
            Guncelle();
        }
    }

    // ============================================================ ses

    void SesYenile()
    {
        var liste = _ses.Outputs();
        var varsayilan = _ses.Default;

        _kulaklikCikis = KulaklikBul(liste);

        // Kulaklik olmayan bir cikis varsayilansa onu "hoparlor" olarak hatirla
        if (varsayilan != null && varsayilan.Id != _kulaklikCikis?.Id)
            Settings.SpeakerId = varsayilan.Id;

        _hoparlorCikis =
            liste.FirstOrDefault(o => o.Id == Settings.SpeakerId && o.Id != _kulaklikCikis?.Id)
            ?? liste.FirstOrDefault(o => o.Id != _kulaklikCikis?.Id && !ElSerbest(o.Name));

        _cikisIndex = varsayilan == null ? -1
            : varsayilan.Id == _kulaklikCikis?.Id ? 0
            : varsayilan.Id == _hoparlorCikis?.Id ? 1
            : -1;

        _hacim = _ses.Volume;
        _sessiz = _ses.Muted;
    }

    AudioService.Output? KulaklikBul(List<AudioService.Output> liste)
    {
        string ad = _jbl.Name;
        var adaylar = liste.Where(o =>
            o.Name.Contains(ad, StringComparison.OrdinalIgnoreCase) ||
            o.Name.Contains("JBL", StringComparison.OrdinalIgnoreCase)).ToList();
        // "Hands-Free" cikisi telefon gorusmesi kalitesinde; muzik icin stereo olani sec
        return adaylar.FirstOrDefault(o => !ElSerbest(o.Name)) ?? adaylar.FirstOrDefault();
    }

    static bool ElSerbest(string ad) =>
        ad.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase) ||
        ad.Contains("Eller Serbest", StringComparison.OrdinalIgnoreCase);

    void CikisSec(int index)
    {
        if (index == 0)
        {
            if (_kulaklikCikis != null) CikisAyarla(_kulaklikCikis);
            return;
        }

        // Hoparlor: en son secilen hoparlore dogrudan gec. Liste icin ▾ oku (HoparlorListesi).
        if (_hoparlorCikis != null) CikisAyarla(_hoparlorCikis);
        else HoparlorListesi();
    }

    /// <summary>Kulaklik disindaki tum ses cikislarini listeler; secilen hatirlanir.</summary>
    void HoparlorListesi()
    {
        var hoparlorler = _ses.Outputs().Where(o => o.Id != _kulaklikCikis?.Id && !ElSerbest(o.Name)).ToList();
        if (hoparlorler.Count == 0) return;

        string? varsayilan = _ses.Default?.Id;
        string? hatirlanan = Settings.SpeakerId;
        _panel.ShowOutputPicker(hoparlorler.Select(o => (
            o.Name,
            o.Id == varsayilan || (varsayilan == _kulaklikCikis?.Id && o.Id == hatirlanan),
            (Action)(() => CikisAyarla(o)))));
    }

    void CikisAyarla(AudioService.Output hedef)
    {
        if (_ses.SetDefault(hedef.Id))
            Yaz(LogKind.Ok, L.F("log.output", hedef.Name));
        else
            Yaz(LogKind.Warn, L.F("log.outputFailed", hedef.Name));
        SesYenile();
        Guncelle();
    }

    void CikisMenusuDoldur()
    {
        _cikisMenu.DropDownItems.Clear();
        string? varsayilan = _ses.Default?.Id;
        foreach (var o in _ses.Outputs())
        {
            var item = new ToolStripMenuItem(o.Name, null, (_, _) => CikisAyarla(o)) { Checked = o.Id == varsayilan };
            _cikisMenu.DropDownItems.Add(item);
        }
        if (_cikisMenu.DropDownItems.Count == 0)
            _cikisMenu.DropDownItems.Add(new ToolStripMenuItem("-") { Enabled = false });
    }

    // ============================================================ tema ve dil

    void AyarlariAc()
    {
        if (_ayarForm == null || _ayarForm.IsDisposed)
        {
            _ayarForm = new SettingsForm();
            _ayarForm.ThemeClicked += TemaSec;
            _ayarForm.LanguageClicked += DilSec;
            _ayarForm.StartupClicked += BaslangicDegistir;
            _ayarForm.TrayIconClicked += m => { Settings.TrayIcon = m; Guncelle(); };
            _ayarForm.BluetoothSettingsClicked += () =>
            {
                _ayarForm?.Hide();
                _panel.HidePanel();
                Ac("ms-settings:bluetooth");
            };
            _ayarForm.LogClicked += () =>
            {
                _ayarForm?.Hide();
                _panel.HidePanel();
                GunlukAc();
            };

            // Ayarlar kapaninca panel aciksa odagi panele geri ver
            _ayarForm.VisibleChanged += (_, _) =>
            {
                if (_ayarForm is { Visible: false } && _panel.Visible) _panel.Activate();
            };

            // Ayarlar disina tiklaninca kapanir. Panele tiklandiysa panel acik kalir;
            // baska bir yere tiklandiysa panel de kapanir.
            _ayarForm.Deactivate += (_, _) => _ui.BeginInvoke(() =>
            {
                if (_ayarForm == null || !_ayarForm.Visible) return; // carpiyla zaten kapandi
                var aktif = Form.ActiveForm;
                if (aktif == _ayarForm) return;
                _ayarForm.Hide();
                if (aktif != _panel && _panel.Visible) _panel.HidePanel();
            });
        }

        // Panel aciksa onun ustunde ve ortasinda, degilse ekranin ortasinda ac
        bool panelde = _panel.Visible;
        _ayarForm.Owner = panelde ? _panel : null;
        _ayarForm.SetState(BaslangictaMi());
        _ayarForm.ShowSettings(panelde ? _panel.Bounds : null);
    }

    void TemaSec(string mod)
    {
        Settings.ThemeMode = mod;
        _panel.RefreshTheme();
        _ayarForm?.ApplyTheme();
        _logForm?.ApplyTheme();
        Guncelle();
    }

    void DilSec(string dil)
    {
        Settings.Language = dil;
        L.Load(dil);
        _panel.ApplyTexts();
        _ayarForm?.ApplyTexts();
        _logForm?.ApplyTexts();
        MetinleriYenile();
        Guncelle();
    }

    /// <summary>Menu yazilarini secili dile gore ayarlar.</summary>
    void MetinleriYenile()
    {
        _cikisMenu.Text = L.T("audio.output");
        _ayarlar.Text = L.T("menu.settings");
        _yeniden.Text = L.T("menu.refresh");
        _gunluk.Text = L.T("menu.log");
        _cikis.Text = L.T("menu.exit");
    }

    // ============================================================ arayuz

    void PaneliAc()
    {
        SesYenile();
        Guncelle();
        _panel.ShowNearCursor();
    }

    void Guncelle()
    {
        string durum = _bagli ? L.T("app.connected") : L.T("app.disconnected");
        bool modBilinir = _bagli && _mod != AncMode.Unknown;

        // Sag tik menusu
        _baslik.Text = $"{_jbl.Name} · {durum}";
        _pil.Text = _bagli && _yuzde is int p ? L.F("app.batteryMenu", p) : L.T("app.batteryUnknown");
        foreach (var (item, mod) in new[] { (_nc, AncMode.NoiseCancelling), (_amb, AncMode.AmbientAware), (_thru, AncMode.TalkThru), (_kapali, AncMode.Off) })
        {
            item.Checked = _mod == mod;
            item.Enabled = modBilinir && _beklenen == null;
            item.Text = JblProtocol.Name(mod) + (_beklenen == mod ? "  …" : "");
        }
        _yeniden.Enabled = _bagli;
        _baglanti.Text = _baglantiIslemi ? "…" : L.T(_bagli ? "conn.disconnect" : "conn.connect");
        _baglanti.Enabled = !_baglantiIslemi;
        _bluetooth.Visible = _radyo.Available;
        _bluetooth.Checked = _radyo.IsOn;
        _bluetooth.Enabled = !_baglantiIslemi;
        _ayarForm?.SetState(BaslangictaMi());

        // Panel
        _panel.SetState(new PanelState(
            _jbl.Name, _bagli, _yuzde, _mod, _beklenen,
            _cikisIndex, _kulaklikCikis != null, _hoparlorCikis != null, _hacim, _sessiz, _baglantiIslemi,
            _radyo.Available ? _radyo.IsOn : null));

        // Acik kart varsa pili guncelle
        if (_bagli) _kart.UpdateBattery(_jbl.Name, KartAltBaslik(), _yuzde);

        // Ipucu ve ikon
        string ipucu = $"{_jbl.Name}\n{durum}";
        if (_bagli) ipucu += $" · {(_yuzde is int y ? L.F("app.percent", y) : "?")} · {JblProtocol.Name(_mod)}";
        _tray.Text = ipucu.Length > 127 ? ipucu[..127] : ipucu;

        IkonCiz();
    }

    /// <summary>
    /// Tepsi simgesini Windows'un tepsi icin istedigi gercek boyutta cizer (ekran
    /// olcegine gore 16, 20, 24... piksel), boylece bulanik olmaz.
    /// "battery": dizustu pil simgesi gibi yatay pil, icinde yuzde.
    /// "mode": renkli rozet uzerinde mod harfi.
    /// </summary>
    void IkonCiz()
    {
        // Tepsi simgesi boyutu = 16 piksel x ekran olcegi (100% -> 16, 125% -> 20, 150% -> 24)
        int dpi = 96;
        try { dpi = (int)GetDpiForSystem(); } catch { }
        int n = Math.Max(16, (int)Math.Round(16 * dpi / 96.0));

        // 4 kat buyuk ciz, sonra yuksek kaliteyle kucult: kenarlar puruzsuz olur
        const int Kat = 4;
        int N = n * Kat;
        using var buyuk = new Bitmap(N, N);
        using (var g = Graphics.FromImage(buyuk))
        {
            g.Clear(Color.Transparent);
            if (Settings.TrayIcon == "mode") ModIkonu(g, N);
            else PilIkonu(g, N);
        }
        using var bmp = new Bitmap(n, n);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawImage(buyuk, new Rectangle(0, 0, n, n), 0, 0, N, N, GraphicsUnit.Pixel);
        }

        IntPtr yeni = bmp.GetHicon();
        _tray.Icon = Icon.FromHandle(yeni);
        if (_ikonHandle != IntPtr.Zero) DestroyIcon(_ikonHandle);
        _ikonHandle = yeni;
    }

    static bool GorevCubuguAcikMi()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Metni (rakam ya da simge karakteri) verilen alana sigacak en buyuk boyutta, ortalanmis
    /// cizer. Yazi tipiyle dogrudan cizilir; kucuk boyutta piksel izgarasina oturur (keskin olur).
    /// </summary>
    static void Sigdir(Graphics g, string metin, string aile, FontStyle stil, RectangleF alan, Color renk)
    {
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var bicim = StringFormat.GenericTypographic;
        float boyut = alan.Height * 1.4f;
        SizeF olcu = default;
        for (int i = 0; i < 40 && boyut > 3; i++)
        {
            using var f = new Font(aile, boyut, stil, GraphicsUnit.Pixel);
            olcu = g.MeasureString(metin, f, PointF.Empty, bicim);
            // Yazi tipinin ust/alt bosluklari yuzunden yukseklik olcusu buyuk cikar; payli karsilastir
            if (olcu.Width <= alan.Width && olcu.Height * 0.78f <= alan.Height) break;
            boyut *= 0.92f;
        }
        using var font = new Font(aile, boyut, stil, GraphicsUnit.Pixel);
        using var b = new SolidBrush(renk);
        olcu = g.MeasureString(metin, font, PointF.Empty, bicim);
        float x = alan.X + (alan.Width - olcu.Width) / 2;
        float y = alan.Y + (alan.Height - olcu.Height) / 2;
        g.DrawString(metin, font, b, MathF.Round(x), MathF.Round(y), bicim);
    }

    /// <summary>Gorev cubugundaki diger simgelerle ayni renk: koyu cubukta beyaz, acikta siyah.</summary>
    static Color OnPlanRengi(bool bagli)
    {
        bool acik = GorevCubuguAcikMi();
        if (!bagli) return acik ? Color.FromArgb(140, 0, 0, 0) : Color.FromArgb(140, 255, 255, 255);
        return acik ? Color.FromArgb(28, 28, 28) : Color.White;
    }

    /// <summary>
    /// Pil simgesi: Windows'un pil simgesi gibi yatay, yuvarlak koseli pil.
    /// Dolgu kalan pil kadar ve seviyeye gore renkli; yuzde ipucunda yazar.
    /// Bagli degilken soluk ve bos.
    /// </summary>
    void PilIkonu(Graphics g, int n)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        Color on = OnPlanRengi(_bagli);

        float kutupW = n * 0.09f;
        float govdeH = n * 0.56f;
        float y0 = (n - govdeH) / 2;
        float kalin = n * 0.075f;
        var govde = new RectangleF(kalin / 2, y0, n - kutupW - n * 0.03f - kalin, govdeH);

        // Cerceve
        using (var kalem = new Pen(on, kalin))
        using (var yol = Theme.Round(govde, n * 0.12f))
            g.DrawPath(kalem, yol);

        // Kutup
        Theme.FillRound(g, on, new RectangleF(n - kutupW, y0 + govdeH * 0.3f, kutupW, govdeH * 0.4f), n * 0.03f);

        // Dolgu
        if (_bagli && _yuzde is int yuzde)
        {
            float bosluk = kalin / 2 + n * 0.055f;
            var ic = RectangleF.Inflate(govde, -bosluk, -bosluk);
            float w = Math.Max(n * 0.04f, ic.Width * Math.Clamp(yuzde, 0, 100) / 100f);
            Theme.FillRound(g, Theme.BatteryColor(yuzde), new RectangleF(ic.X, ic.Y, w, ic.Height), n * 0.05f);
        }
    }

    /// <summary>Mod simgesi: kulaklik, sag alt kosede mod harfli renkli rozet.</summary>
    void ModIkonu(Graphics g, int n)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        Color on = OnPlanRengi(_bagli);

        if (!_bagli)
        {
            Sigdir(g, Theme.GlyphHeadphone, Theme.IconFamily, FontStyle.Regular, new RectangleF(n * 0.08f, n * 0.08f, n * 0.84f, n * 0.84f), on);
            return;
        }

        // Kulaklik sol ustte
        Sigdir(g, Theme.GlyphHeadphone, Theme.IconFamily, FontStyle.Regular, new RectangleF(0, 0, n * 0.82f, n * 0.82f), on);

        Color renk = Theme.ModeColor(_mod);
        string harf = _mod switch
        {
            AncMode.NoiseCancelling => "N",
            AncMode.AmbientAware => "A",
            AncMode.TalkThru => "T",
            AncMode.Off => L.Lang == "en" ? "O" : "K",
            _ => "?",
        };
        if (_yuzde is int p && p < DusukPil) renk = Theme.Red;

        // Sag altta rozet; gorev cubugu renginde ince halka ile kulakliktan ayrilir
        float d = n * 0.58f;
        var rozet = new RectangleF(n - d, n - d, d, d);
        Color halka = GorevCubuguAcikMi() ? Color.FromArgb(243, 243, 243) : Color.FromArgb(32, 32, 32);
        using (var b = new SolidBrush(halka))
            g.FillEllipse(b, RectangleF.Inflate(rozet, Math.Max(1f, n / 16f), Math.Max(1f, n / 16f)));
        using (var b = new SolidBrush(renk))
            g.FillEllipse(b, rozet);
        Sigdir(g, harf, "Segoe UI", FontStyle.Bold, RectangleF.Inflate(rozet, -d * 0.24f, -d * 0.24f), Color.White);
    }

    // ============================================================ diger

    void Yaz(LogKind tur, string mesaj)
    {
        var kayit = new LogEntry(DateTime.Now, tur, mesaj);
        _kayitlar.Add(kayit);
        if (_kayitlar.Count > 3000) _kayitlar.RemoveRange(0, 1000);

        // Dosyaya her sey yazilir (ayrintilar dahil); pencere ayrintilari istege bagli gosterir
        string tip = tur switch { LogKind.Ok => "OK  ", LogKind.Warn => "WARN", LogKind.Detail => "    ", _ => "INFO" };
        try { File.AppendAllText(_logYolu, $"{kayit.Time:yyyy-MM-dd HH:mm:ss.fff} {tip} {mesaj}{Environment.NewLine}"); } catch { }

        _logForm?.Ekle(kayit);
    }

    void GunlukAc()
    {
        if (_logForm == null || _logForm.IsDisposed)
        {
            _logForm = new LogForm(_kayitlar, _logYolu);
        }
        _logForm.ApplyTheme();
        _logForm.Show();
        _logForm.Activate();
    }

    static void Ac(string hedef)
    {
        try { Process.Start(new ProcessStartInfo(hedef) { UseShellExecute = true }); }
        catch { }
    }

    static bool BaslangictaMi()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(RunName) != null;
    }

    void BaslangicDegistir()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (BaslangictaMi())
            k.DeleteValue(RunName, false);
        else
            k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
        Guncelle();
    }

    void UI(Action a)
    {
        if (_ui.IsDisposed) return;
        if (_ui.InvokeRequired) _ui.BeginInvoke(a);
        else a();
    }

    void Cik()
    {
        _tray.Visible = false;
        _jbl.Dispose();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Dispose();
            _menu.Dispose();
            _panel.Dispose();
            _ayarForm?.Dispose();
            _kart.Dispose();
            _yoklama.Dispose();
            _tazele.Dispose();
            _sesTakip.Dispose();
            _ses.Dispose();
            _ui.Dispose();
            if (_ikonHandle != IntPtr.Zero) DestroyIcon(_ikonHandle);
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);

    [DllImport("user32.dll")]
    static extern uint GetDpiForSystem();
}
