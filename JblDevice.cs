using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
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
/// Boylece Windows Bluetooth ayarlarindan "Baglantiyi kes" calisir.
/// Olaylar thread pool'dan gelir; arayuz tarafi kendi thread'ine tasimalidir.
/// </summary>
public sealed class JblDevice : IDisposable
{
    // Kanal bu kadar sure kullanilmazsa kapatilir. Cok kisa olursa kanal sik kapanip
    // acilir; Windows BLE'yi kapatirken (birkac saniye) yeniden acmak basarisiz oluyor.
    const int BostaKapatMs = 10000;

    public event Action<bool>? ConnectionChanged;
    public event Action<int>? BatteryChanged;
    /// <summary>
    /// ANC anahtarlarinin (0x18/0x19/0x1A) degerleri ogrenildi. Bir mesajdaki
    /// tum anahtarlar birlikte gelir; boylece arada yanlis bir mod gorulmez.
    /// </summary>
    public event Action<IReadOnlyList<(ushort Id, byte Value)>>? StateChanged;
    public event Action<LogKind, string>? Log;

    ulong _adres;
    string _ad = "JBL";
    bool _bagli;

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
    public async Task StartAsync()
    {
        _adres = await FindAddressAsync() ?? 0;
        if (_adres == 0)
        {
            Log?.Invoke(LogKind.Warn, L.T("log.notPaired"));
            return;
        }
        await PollAsync(sessiz: true);
        Log?.Invoke(LogKind.Info, L.F("log.device", _ad, L.T(_bagli ? "app.connected" : "app.disconnected")));
        _bosta = new System.Threading.Timer(_ => _ = BostaKontrolAsync(), null, 1000, 1000);
    }

    /// <summary>
    /// Ses baglantisinin durumunu sorar. Olusturulan nesne hemen birakilir,
    /// boylece baglantiyi tutmaz.
    /// </summary>
    public async Task PollAsync(bool sessiz = false)
    {
        if (_adres == 0) return;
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
        if (!bagli) await CloseAsync();
        if (!sessiz) ConnectionChanged?.Invoke(bagli);
    }

    async Task<ulong?> FindAddressAsync()
    {
        try
        {
            var sel = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
            foreach (var d in await DeviceInformation.FindAllAsync(sel))
            {
                if (!d.Name.Contains("JBL", StringComparison.OrdinalIgnoreCase)) continue;
                using var le = await BluetoothLEDevice.FromIdAsync(d.Id);
                if (le != null) return le.BluetoothAddress;
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke(LogKind.Warn, L.F("log.findError", ex.Message));
        }
        return null;
    }

    // ============================================================ kanal

    /// <summary>Kanali acar (zaten aciksa bir sey yapmaz). _gate tutulurken cagrilmali.</summary>
    /// <summary>
    /// Kanali acar (zaten aciksa bir sey yapmaz). _gate tutulurken cagrilmali.
    /// Ilk deneme basarisiz olursa Bluetooth nesne onbellegini temizleyip bir kez daha dener.
    /// </summary>
    async Task<bool> OpenAsync()
    {
        if (_write != null) return true;
        if (!_bagli) return false;

        // Kanal yeni kapandiysa Windows BLE baglantisini birkac saniye icinde kapatiyor;
        // o arada acmak basarisiz olur. Bu yuzden artan bekleme ile 3 kez dene.
        int[] bekleme = { 0, 1500, 3000 };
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
        try
        {
            _le = await BluetoothLEDevice.FromBluetoothAddressAsync(_adres);
            if (_le == null) return "cihaz bulunamadı";
            _le.ConnectionStatusChanged += OnLeStatusChanged;

            // Kulaklik bizim "Bagla" dugmemizle (ses surucusu uzerinden) baglandiysa
            // sadece ses/mikrofon baglanir, BLE baglanmaz. Windows'tan BLE'yi baglamasini
            // ve kanal acik kaldikca bagli tutmasini iste. Kanal kapaninca geri alinir.
            adim = "BLE oturumu";
            _session = await GattSession.FromDeviceIdAsync(_le.BluetoothDeviceId);
            _session.MaintainConnection = true;

            adim = "BLE bağlantısı";
            for (int i = 0; i < 20 && _le.ConnectionStatus != BluetoothConnectionStatus.Connected; i++)
                await Task.Delay(250);

            // Pil (alinamazsa kanal yine de acilir)
            adim = "pil servisi";
            var bs = await _le.GetGattServicesForUuidAsync(JblProtocol.BatteryService, BluetoothCacheMode.Uncached);
            if (bs.Status == GattCommunicationStatus.Success && bs.Services.Count > 0)
            {
                _batSvc = bs.Services[0];
                adim = "pil karakteristiği";
                var cr = await _batSvc.GetCharacteristicsForUuidAsync(JblProtocol.BatteryLevel, BluetoothCacheMode.Uncached);
                if (cr.Status == GattCommunicationStatus.Success && cr.Characteristics.Count > 0)
                {
                    _battery = cr.Characteristics[0];
                    _battery.ValueChanged += OnBattery;
                    adim = "pil aboneliği";
                    await _battery.WriteClientCharacteristicConfigurationDescriptorAsync(
                        GattClientCharacteristicConfigurationDescriptorValue.Notify);
                    await ReadBatteryCoreAsync();
                }
            }

            adim = "kontrol servisi";
            var cs = await _le.GetGattServicesForUuidAsync(JblProtocol.ControlService, BluetoothCacheMode.Uncached);
            if (cs.Status != GattCommunicationStatus.Success || cs.Services.Count == 0)
                return $"{adim}: {cs.Status}";
            _ctrlSvc = cs.Services[0];

            adim = "kontrol karakteristikleri";
            var all = await _ctrlSvc.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
            if (all.Status != GattCommunicationStatus.Success) return $"{adim}: {all.Status}";
            var notify = all.Characteristics.FirstOrDefault(c => c.Uuid == JblProtocol.NotifyChar);
            var write = all.Characteristics.FirstOrDefault(c => c.Uuid == JblProtocol.WriteChar);
            if (notify == null || write == null) return $"{adim}: eksik";

            adim = "kontrol aboneliği";
            notify.ValueChanged += OnNotify;
            _notify = notify;
            var st = await notify.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.Notify);
            if (st != GattCommunicationStatus.Success) return $"{adim}: {st}";

            _write = write;
            _sonKullanim = DateTime.UtcNow;
            return null;
        }
        catch (Exception ex)
        {
            return $"{adim}: {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message}".TrimEnd();
        }
    }

    /// <summary>
    /// Tum BLE nesnelerini (cihaz nesnesi dahil) birakir ve .NET'in nesne onbellegini
    /// temizler. Boylece Windows baglantiyi kesebilir ve sonraki acilista Windows'tan
    /// taze nesneler gelir (kapatilmis nesne onbellekten geri gelmez).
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

        if (vardi)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }

    /// <summary>Kanali hemen kapatir (ör. baglantiyi kesmeden once).</summary>
    public async Task CloseAsync()
    {
        await _gate.WaitAsync();
        try { Release(); }
        finally { _gate.Release(); }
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
    public async Task<bool> SendAsync(byte[] frame)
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
            var r = await _write!.WriteValueWithResultAsync(
                CryptographicBuffer.CreateFromByteArray(frame), GattWriteOption.WriteWithResponse);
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
    public async Task RefreshAsync()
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
        await SendAsync(JblProtocol.Get(JblProtocol.AncIds));
    }

    async Task ReadBatteryCoreAsync()
    {
        try
        {
            if (_battery == null) return;
            var rr = await _battery.ReadValueAsync(BluetoothCacheMode.Uncached);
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
        return b ?? Array.Empty<byte>();
    }

    public void Dispose()
    {
        _bosta?.Dispose();
        Release();
    }
}
