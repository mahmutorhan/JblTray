using System.Globalization;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;

namespace JblTray;

/// <summary>
/// Kulaklikla konusur. Hicbir Bluetooth nesnesini surekli acik TUTMAZ:
///
/// - Baglanti durumu PollAsync ile kisa sorgularla ogrenilir (nesne hemen birakilir).
/// - BLE kontrol kanali sadece bir istek gonderilirken acilir ve bir sure
///   kullanilmazsa tamamen kapatilir.
///
/// Tum Bluetooth isleri arka plan is parcaciginda (Task.Run) calisir; arayuz
/// hicbir zaman bu sinifin icinde beklemez, bu yuzden program donmaz.
/// Olaylar thread pool'dan gelir; arayuz tarafi kendi thread'ine tasimalidir.
/// </summary>
public sealed class JblDevice : IDisposable
{
    // Kanal bu kadar sure kullanilmazsa kapatilir. Cok kisa olursa kanal sik kapanip
    // acilir; Windows BLE'yi kapatirken (birkac saniye) yeniden acmak basarisiz oluyor.
    const int BostaKapatMs = 10000;

    // LE ilan taramasi ve eslestirme icin ust sinirlar
    const int TaramaMs = 10000;
    const int EslestirmeMs = 8000;
    // Tek bir Bluetooth isteginin en fazla bekleyecegi sure
    const int IstekMs = 6000;

    public event Action<bool>? ConnectionChanged;
    public event Action<int>? BatteryChanged;
    /// <summary>
    /// ANC anahtarlarinin (0x18/0x19/0x1A) degerleri ogrenildi. Bir mesajdaki
    /// tum anahtarlar birlikte gelir; boylece arada yanlis bir mod gorulmez.
    /// </summary>
    public event Action<IReadOnlyList<(ushort Id, byte Value)>>? StateChanged;
    public event Action<LogKind, string>? Log;

    ulong _adres;              // klasik (ses) adresi
    ulong _leAdres;            // LE adresi (taramayla bulunduysa)
    BluetoothAddressType _leTip = BluetoothAddressType.Unspecified;
    string _ad = "JBL";
    bool _bagli;
    DateTime _sonArama;

    BluetoothLEDevice? _le;
    GattSession? _session; // sadece kanal acikken: Windows'a BLE'yi bagla/bagli tut der
    GattDeviceService? _batSvc, _ctrlSvc;
    GattCharacteristic? _battery, _notify, _write;
    readonly SemaphoreSlim _gate = new(1, 1);
    System.Threading.Timer? _bosta;
    DateTime _sonKullanim;
    string? _sonHata; // ayni hata art arda tekrar yazilmasin

    public string Name => _ad;

    /// <summary>"Bagli" = Windows'ta ses (klasik Bluetooth) baglantisi acik.</summary>
    public bool IsConnected => _bagli;

    /// <summary>BLE kontrol kanali su an acik mi.</summary>
    public bool IsChannelOpen => _write != null;

    // ============================================================ baglanti

    /// <summary>Kulakligi bulur ve ilk durumu yoklar. Baglanti KURMAZ.</summary>
    public Task StartAsync() => Task.Run(async () =>
    {
        _sonArama = DateTime.UtcNow;
        _adres = await FindAddressAsync() ?? 0;
        if (_adres == 0)
        {
            // Bulunamazsa PollAsync birkac saniyede bir sessizce tekrar arar
            Log?.Invoke(LogKind.Warn, L.T("log.notPaired"));
            return;
        }
        await PollCoreAsync(sessiz: true);
        Log?.Invoke(LogKind.Info, L.F("log.device", _ad, L.T(_bagli ? "app.connected" : "app.disconnected")));
        ZamanlayiciKur();
    });

    void ZamanlayiciKur()
    {
        _bosta ??= new System.Threading.Timer(_ => _ = BostaKontrolAsync(), null, 1000, 1000);
    }

    /// <summary>
    /// Ses baglantisinin durumunu sorar. Olusturulan nesne hemen birakilir,
    /// boylece baglantiyi tutmaz.
    /// </summary>
    public Task PollAsync(bool sessiz = false) => Task.Run(() => PollCoreAsync(sessiz));

    async Task PollCoreAsync(bool sessiz)
    {
        if (_adres == 0)
        {
            // En fazla 3 sn'de bir, sessizce tekrar ara
            if ((DateTime.UtcNow - _sonArama).TotalSeconds < 3) return;
            _sonArama = DateTime.UtcNow;
            _adres = await FindAddressAsync(sessiz: true) ?? 0;
            if (_adres == 0) return;
            Log?.Invoke(LogKind.Info, L.F("log.device", _ad, L.T("app.disconnected")));
            ZamanlayiciKur();
        }

        bool bagli = false;
        try
        {
            using var d = await BluetoothDevice.FromBluetoothAddressAsync(_adres);
            if (d != null)
            {
                _ad = d.Name;
                bagli = d.ConnectionStatus == BluetoothConnectionStatus.Connected;
            }
        }
        catch
        {
        }

        if (bagli == _bagli) return;
        _bagli = bagli;
        if (!sessiz) Log?.Invoke(bagli ? LogKind.Ok : LogKind.Info, L.T(bagli ? "log.connected" : "log.disconnected"));
        if (!bagli) await CloseCoreAsync();
        if (!sessiz) ConnectionChanged?.Invoke(bagli);
    }

    /// <summary>Eslesmis JBL kulakligin klasik adresini bulur.</summary>
    async Task<ulong?> FindAddressAsync(bool sessiz = false)
    {
        string[] secici =
        [
            BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
            BluetoothDevice.GetDeviceSelectorFromPairingState(true),
        ];
        string[] tur = ["BLE", "Klasik"];

        for (int i = 0; i < secici.Length; i++)
        {
            try
            {
                var liste = await DeviceInformation.FindAllAsync(secici[i]);
                if (!sessiz) Log?.Invoke(LogKind.Detail, $"{tur[i]} eşleşmiş: {string.Join(", ", liste.Select(d => d.Name))}");
                foreach (var d in liste)
                {
                    if (!d.Name.Contains("JBL", StringComparison.OrdinalIgnoreCase)) continue;
                    ulong a = 0;
                    if (i == 0)
                    {
                        using var le = await BluetoothLEDevice.FromIdAsync(d.Id);
                        if (le != null) a = le.BluetoothAddress;
                    }
                    else
                    {
                        using var bt = await BluetoothDevice.FromIdAsync(d.Id);
                        if (bt != null) a = bt.BluetoothAddress;
                    }
                    if (a != 0) return a;
                    if (!sessiz) Log?.Invoke(LogKind.Warn, $"{d.Name}: {tur[i]} nesnesi alınamadı");
                }
            }
            catch (Exception ex)
            {
                if (!sessiz) Log?.Invoke(LogKind.Warn, $"{tur[i]} arama hatası: {ex.Message}");
            }
        }

        // Son çare: Ayarlar'daki Bluetooth listesiyle aynı kaynak
        try
        {
            const string adresAnahtari = "System.Devices.Aep.DeviceAddress";
            var aep = await DeviceInformation.FindAllAsync(
                "System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" AND " +
                "System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True",
                [adresAnahtari],
                DeviceInformationKind.AssociationEndpoint);
            foreach (var d in aep)
            {
                if (!d.Name.Contains("JBL", StringComparison.OrdinalIgnoreCase)) continue;
                if (d.Properties.TryGetValue(adresAnahtari, out var v) && v is string s &&
                    ulong.TryParse(s.Replace(":", ""), NumberStyles.HexNumber, null, out var a))
                {
                    if (!sessiz) Log?.Invoke(LogKind.Detail, $"Uç noktadan bulundu: {d.Name} ({a:X12})");
                    return a;
                }
            }
        }
        catch (Exception ex)
        {
            if (!sessiz) Log?.Invoke(LogKind.Warn, $"Uç nokta arama hatası: {ex.Message}");
        }
        return null;
    }

    /// <summary>
    /// Kulakligin LE tarafini bulur: once bilinen adresle, olmazsa LE ilanlarini
    /// tarayarak. Gerekirse LE tarafini eslestirir (zaman asimli, sonsuza kadar beklemez).
    /// </summary>
    async Task<BluetoothLEDevice?> LeBulAsync(ulong adres)
    {
        // Daha önce bulunduysa doğrudan onu kullan
        if (_leAdres != 0)
        {
            var onceki = await BluetoothLEDevice.FromBluetoothAddressAsync(_leAdres, _leTip);
            if (onceki != null) return onceki;
        }

        var le = await BluetoothLEDevice.FromBluetoothAddressAsync(adres);
        if (le != null) return le;

        Log?.Invoke(LogKind.Detail, "LE cihazı taranıyor");
        var tcs = new TaskCompletionSource<(ulong Adres, BluetoothAddressType Tip)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        w.Received += (_, e) =>
        {
            string ad = e.Advertisement.LocalName ?? "";
            if (e.BluetoothAddress == adres || ad.Contains("JBL", StringComparison.OrdinalIgnoreCase))
                tcs.TrySetResult((e.BluetoothAddress, e.BluetoothAddressType));
        };
        try
        {
            w.Start();
            var bitti = await Task.WhenAny(tcs.Task, Task.Delay(TaramaMs));
            if (bitti != tcs.Task)
            {
                Log?.Invoke(LogKind.Warn, "LE ilanı görülmedi");
                return null;
            }
        }
        finally
        {
            try { w.Stop(); } catch { }
        }

        var (a, tip) = await tcs.Task;
        Log?.Invoke(LogKind.Detail, $"LE ilanı: {a:X12}, {tip}");
        le = await BluetoothLEDevice.FromBluetoothAddressAsync(a, tip);
        if (le == null) return null;

        _leAdres = a;
        _leTip = tip;

        return le;
    }

    /// <summary>
    /// Bir Bluetooth istegini en fazla ms kadar bekler. Windows bazen cevap
    /// vermiyor; o zaman sonsuza kadar beklemek yerine hata verir.
    /// </summary>
    static async Task<T> Sure<T>(IAsyncOperation<T> op, string ne, int ms = IstekMs)
    {
        var t = op.AsTask();
        if (await Task.WhenAny(t, Task.Delay(ms)) == t) return await t;
        try { op.Cancel(); } catch { }
        throw new TimeoutException($"{ne}: {ms / 1000} sn içinde cevap gelmedi");
    }

    /// <summary>
    /// LE tarafi eslesmemisse arka planda (pencere acmadan) eslestirir.
    /// Pil ve kontrol karakteristikleri sifreli baglanti isteyebiliyor;
    /// eslesme yoksa Windows bu istekleri cevapsiz birakiyor.
    /// </summary>
    async Task LeEslestirAsync(BluetoothLEDevice le)
    {
        var p = le.DeviceInformation.Pairing;
        if (p.IsPaired || !p.CanPair) return;
        Log?.Invoke(LogKind.Info, "Kulaklığın kontrol (LE) tarafı eşleştiriliyor");

        var ozel = p.Custom;
        static void Kabul(DeviceInformationCustomPairing s, DevicePairingRequestedEventArgs e) => e.Accept();
        ozel.PairingRequested += Kabul;
        try
        {
            var r = await Sure(
                ozel.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ConfirmPinMatch),
                "LE eşleştirme", EslestirmeMs);
            Log?.Invoke(r.Status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired
                ? LogKind.Ok : LogKind.Warn, $"LE eşleştirme: {r.Status}");
        }
        catch (Exception ex)
        {
            Log?.Invoke(LogKind.Warn, $"LE eşleştirme: {ex.Message}");
        }
        finally
        {
            ozel.PairingRequested -= Kabul;
        }
    }

    // ============================================================ kanal

    /// <summary>
    /// Kanali acar (zaten aciksa bir sey yapmaz). _gate tutulurken cagrilmali.
    /// Basarisiz olursa artan bekleme ile 3 kez dener.
    /// </summary>
    async Task<bool> OpenAsync()
    {
        if (_write != null) return true;
        if (!_bagli) return false;

        // Kanal yeni kapandiysa Windows BLE baglantisini birkac saniye icinde kapatiyor;
        // o arada acmak basarisiz olur. Bu yuzden artan bekleme ile 3 kez dene.
        int[] bekleme = [0, 1500, 3000];
        string? hata = null;
        for (int deneme = 0; deneme < bekleme.Length; deneme++)
        {
            if (bekleme[deneme] > 0)
            {
                await Task.Delay(bekleme[deneme]);
                if (!_bagli) break;
            }

            hata = await OpenCoreAsync();
            if (hata == null)
            {
                if (deneme > 0) Log?.Invoke(LogKind.Detail, L.F("log.channelRetry", deneme + 1));
                _sonHata = null;
                return true;
            }
            Release();
        }

        if (hata != null && hata != _sonHata) Log?.Invoke(LogKind.Warn, L.F("log.channelFailed", hata));
        _sonHata = hata;
        return false;
    }

    /// <summary>Basariliysa null, degilse hangi adimda neden kaldigini dondurur.</summary>
    async Task<string?> OpenCoreAsync()
    {
        string adim = "cihaz";
        void Adim(string x) => adim = x; // hata olursa hangi adimda kaldigi yazilir
        try
        {
            Adim("LE cihazı");
            _le = await LeBulAsync(_adres);
            if (_le == null) return "cihaz bulunamadı";
            _le.ConnectionStatusChanged += OnLeStatusChanged;

            Adim("LE eşleşmesi");
            await LeEslestirAsync(_le);

            // Kulaklik bizim "Bagla" dugmemizle (ses surucusu uzerinden) baglandiysa
            // sadece ses/mikrofon baglanir, BLE baglanmaz. Windows'tan BLE'yi baglamasini
            // ve kanal acik kaldikca bagli tutmasini iste. Kanal kapaninca geri alinir.
            Adim("BLE oturumu");
            _session = await Sure(GattSession.FromDeviceIdAsync(_le.BluetoothDeviceId), "BLE oturumu");
            _session.MaintainConnection = true;

            Adim("BLE bağlantısı");
            for (int i = 0; i < 20 && _le.ConnectionStatus != BluetoothConnectionStatus.Connected; i++)
                await Task.Delay(250);

            // Pil: takilirsa ya da alinamazsa kanal yine de acilir
            try
            {
                Adim("pil servisi");
                var bs = await Sure(_le.GetGattServicesForUuidAsync(JblProtocol.BatteryService, BluetoothCacheMode.Cached), "pil servisi");
                if (bs.Status == GattCommunicationStatus.Success && bs.Services.Count > 0)
                {
                    _batSvc = bs.Services[0];
                    Adim("pil karakteristiği");
                    var cr = await Sure(_batSvc.GetCharacteristicsForUuidAsync(JblProtocol.BatteryLevel, BluetoothCacheMode.Cached), "pil karakteristiği");
                    if (cr.Status == GattCommunicationStatus.Success && cr.Characteristics.Count > 0)
                    {
                        _battery = cr.Characteristics[0];
                        _battery.ValueChanged += OnBattery;
                        Adim("pil aboneliği");
                        await Sure(_battery.WriteClientCharacteristicConfigurationDescriptorAsync(
                            GattClientCharacteristicConfigurationDescriptorValue.Notify), "pil aboneliği");
                        await ReadBatteryCoreAsync();
                    }
                    else Log?.Invoke(LogKind.Warn, $"Pil karakteristiği: {cr.Status}");
                }
                else Log?.Invoke(LogKind.Warn, $"Pil servisi: {bs.Status}");
            }
            catch (Exception ex)
            {
                Log?.Invoke(LogKind.Warn, $"Pil atlandı: {ex.Message}");
            }

            Adim("kontrol servisi");
            var cs = await Sure(_le.GetGattServicesForUuidAsync(JblProtocol.ControlService, BluetoothCacheMode.Cached), "kontrol servisi");
            if (cs.Status != GattCommunicationStatus.Success || cs.Services.Count == 0)
                return $"{adim}: {cs.Status}";
            _ctrlSvc = cs.Services[0];

            Adim("kontrol karakteristikleri");
            var all = await Sure(_ctrlSvc.GetCharacteristicsAsync(BluetoothCacheMode.Cached), "kontrol karakteristikleri");
            if (all.Status != GattCommunicationStatus.Success) return $"{adim}: {all.Status}";
            var notify = all.Characteristics.FirstOrDefault(c => c.Uuid == JblProtocol.NotifyChar);
            var write = all.Characteristics.FirstOrDefault(c => c.Uuid == JblProtocol.WriteChar);
            if (notify == null || write == null) return $"{adim}: eksik";

            Adim("kontrol aboneliği");
            notify.ValueChanged += OnNotify;
            _notify = notify;
            var st = await Sure(notify.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.Notify), "kontrol aboneliği");
            if (st != GattCommunicationStatus.Success) return $"{adim}: {st}";

            _write = write;
            _sonKullanim = DateTime.UtcNow;
            Log?.Invoke(LogKind.Detail, "Kontrol kanalı açıldı");
            return null;
        }
        catch (Exception ex)
        {
            return $"{adim}: {ex.GetType().Name} {ex.Message}".TrimEnd();
        }
    }

    /// <summary>
    /// Tum BLE nesnelerini (cihaz nesnesi dahil) birakir. Boylece Windows baglantiyi
    /// kesebilir ve sonraki acilista Windows'tan taze nesneler gelir.
    /// Not: GC.WaitForPendingFinalizers KULLANILMAZ; Bluetooth nesnelerinin
    /// sonlandiricilariyla birbirini bekleyip programi dondurabiliyordu.
    /// </summary>
    void Release()
    {
        bool vardi = _le != null || _batSvc != null || _ctrlSvc != null || _session != null;
        try { if (_notify != null) _notify.ValueChanged -= OnNotify; } catch { }
        try { if (_battery != null) _battery.ValueChanged -= OnBattery; } catch { }
        try { if (_le != null) _le.ConnectionStatusChanged -= OnLeStatusChanged; } catch { }
        _battery = _notify = _write = null;
        try { _batSvc?.Dispose(); } catch { }
        try { _ctrlSvc?.Dispose(); } catch { }
        try
        {
            if (_session != null)
            {
                _session.MaintainConnection = false;
                _session.Dispose();
            }
        }
        catch
        {
        }
        _session = null;
        try { _le?.Dispose(); } catch { }
        _batSvc = _ctrlSvc = null;
        _le = null;

        if (vardi) GC.Collect();
    }

    /// <summary>Kanali hemen kapatir (ör. baglantiyi kesmeden once).</summary>
    public Task CloseAsync() => Task.Run(CloseCoreAsync);

    async Task CloseCoreAsync()
    {
        // Kanal acilirken takildiysa baglantiyi kesmeyi sonsuza kadar bekletme
        bool aldi = await _gate.WaitAsync(2000);
        try { Release(); }
        finally { if (aldi) _gate.Release(); }
    }

    async Task BostaKontrolAsync()
    {
        if (_le == null) return;
        if ((DateTime.UtcNow - _sonKullanim).TotalMilliseconds < BostaKapatMs) return;
        if (!await _gate.WaitAsync(0)) return;
        try { Release(); }
        finally { _gate.Release(); }
    }

    void OnLeStatusChanged(BluetoothLEDevice sender, object args)
    {
        if (sender.ConnectionStatus != BluetoothConnectionStatus.Connected)
            _ = CloseAsync();
    }

    // ============================================================ istekler

    /// <summary>Telefon uygulamasi gibi Write Request (yanitli yazma) kullanir.</summary>
    public Task<bool> SendAsync(byte[] frame) => Task.Run(() => SendCoreAsync(frame));

    async Task<bool> SendCoreAsync(byte[] frame)
    {
        if (!JblProtocol.MaySend(frame, out var neden))
        {
            Log?.Invoke(LogKind.Warn, L.F("log.blocked", neden));
            return false;
        }

        await _gate.WaitAsync();
        try
        {
            if (!await OpenAsync())
            {
                // Yazma istegi kaybolmasin; okuma istekleri sik oldugu icin onlari yazma
                if (frame.Length > 3 && frame[2] == JblProtocol.TypeSet)
                    Log?.Invoke(LogKind.Warn, L.T("log.sendFailed"));
                return false;
            }
            _sonKullanim = DateTime.UtcNow;

            Log?.Invoke(LogKind.Detail, $"TX {JblProtocol.Hex(frame)}");
            var r = await Sure(_write!.WriteValueWithResultAsync(
                CryptographicBuffer.CreateFromByteArray(frame), GattWriteOption.WriteWithResponse), "yazma");
            if (r.Status != GattCommunicationStatus.Success)
                Log?.Invoke(LogKind.Warn, L.F("log.writeResult", $"{r.Status}{(r.ProtocolError is byte pe ? $" (ATT 0x{pe:X2})" : "")}"));
            return r.Status == GattCommunicationStatus.Success;
        }
        catch (Exception ex)
        {
            Log?.Invoke(LogKind.Warn, L.F("log.writeError", ex.Message));
            Release();
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ReadStateAsync()
    {
        await Task.Delay(300);
        await SendAsync(JblProtocol.Get(JblProtocol.AncIds));
    }

    /// <summary>Pil ve ANC durumunu okur (kanal gerekirse acilir, sonra kendiliginden kapanir).</summary>
    public Task RefreshAsync() => Task.Run(async () =>
    {
        if (!_bagli) return;
        await _gate.WaitAsync();
        try
        {
            bool zatenAcik = _write != null;
            if (!await OpenAsync()) return;
            if (zatenAcik) await ReadBatteryCoreAsync(); // yeni acildiysa pil zaten okundu
        }
        finally
        {
            _gate.Release();
        }
        await SendCoreAsync(JblProtocol.Get(JblProtocol.AncIds));
    });

    async Task ReadBatteryCoreAsync()
    {
        try
        {
            if (_battery == null) return;
            var rr = await Sure(_battery.ReadValueAsync(BluetoothCacheMode.Uncached), "pil okuma");
            if (rr.Status != GattCommunicationStatus.Success) return;
            var v = Bytes(rr.Value);
            if (v.Length > 0) BatteryChanged?.Invoke(v[0]);
        }
        catch
        {
        }
    }

    // ============================================================ gelenler

    void OnBattery(GattCharacteristic sender, GattValueChangedEventArgs e)
    {
        var v = Bytes(e.CharacteristicValue);
        if (v.Length > 0) BatteryChanged?.Invoke(v[0]);
    }

    void OnNotify(GattCharacteristic sender, GattValueChangedEventArgs e)
    {
        _sonKullanim = DateTime.UtcNow;
        var b = Bytes(e.CharacteristicValue);
        var f = JblProtocol.Parse(b);
        string ek = f == null ? "" :
            $"   (tip {f.Type:X2}, durum {f.Status:X4}"
            + string.Concat(f.Items.Select(x => $", 0x{x.Id:X4}={JblProtocol.Hex(x.Value)}")) + ")";
        Log?.Invoke(LogKind.Detail, $"RX {JblProtocol.Hex(b)}{ek}");

        if (f == null) return;

        // Okuma cevaplari (01) ve olaylar (03) ANC anahtarlarinin degerlerini tasir.
        var degerler = new List<(ushort Id, byte Value)>();
        if (f.Type == JblProtocol.TypeGet || f.Type == JblProtocol.TypeEvent)
        {
            foreach (var (id, val) in f.Items)
                if (JblProtocol.AncIds.Contains(id) && val.Length == 1)
                    degerler.Add((id, val[0]));
        }
        bool ancGeldi = degerler.Count > 0;
        if (ancGeldi) StateChanged?.Invoke(degerler);

        // Tus olaylari tek anahtar bildirir; tam durumu gormek icin uc anahtari da oku.
        if (f.Type == JblProtocol.TypeEvent && ancGeldi && f.Items.Count < 3)
            _ = ReadStateAsync();
    }

    static byte[] Bytes(IBuffer buf)
    {
        CryptographicBuffer.CopyToByteArray(buf, out byte[]? b);
        return b ?? [];
    }

    public void Dispose()
    {
        _bosta?.Dispose();
        Release();
    }
}