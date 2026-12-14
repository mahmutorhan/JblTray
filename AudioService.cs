using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace JblTray;

/// <summary>
/// Bilgisayarin ses cikislari: listeleme, varsayilan cikisi degistirme,
/// ses duzeyi ve sessiz. Listeleme ve ses duzeyi NAudio ile; varsayilan
/// cikisi degistirmek icin Windows'un belgelenmemis ama yaygin kullanilan
/// IPolicyConfig arayuzu kullanilir (Windows 7'den beri ayni).
/// </summary>
sealed class AudioService : IDisposable
{
    public sealed record Output(string Id, string Name);

    readonly MMDeviceEnumerator _en = new();
    MMDevice? _cur;

    /// <summary>Etkin ses cikislari.</summary>
    public List<Output> Outputs()
    {
        var list = new List<Output>();
        try
        {
            foreach (var d in _en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                list.Add(new Output(d.ID, d.FriendlyName));
                d.Dispose();
            }
        }
        catch
        {
        }
        return list;
    }

    /// <summary>Su anki varsayilan cikis.</summary>
    public Output? Default
    {
        get
        {
            var d = Current();
            return d == null ? null : new Output(d.ID, d.FriendlyName);
        }
    }

    MMDevice? Current()
    {
        try
        {
            var d = _en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (_cur != null && _cur.ID == d.ID)
            {
                d.Dispose();
                return _cur;
            }
            _cur?.Dispose();
            _cur = d;
            return _cur;
        }
        catch
        {
            return null;
        }
    }

    public float? Volume
    {
        get
        {
            try { return Current()?.AudioEndpointVolume.MasterVolumeLevelScalar; }
            catch { return null; }
        }
        set
        {
            if (value is not float v) return;
            try
            {
                var d = Current();
                if (d != null) d.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(v, 0f, 1f);
            }
            catch
            {
            }
        }
    }

    public bool Muted
    {
        get
        {
            try { return Current()?.AudioEndpointVolume.Mute ?? false; }
            catch { return false; }
        }
        set
        {
            try
            {
                var d = Current();
                if (d != null) d.AudioEndpointVolume.Mute = value;
            }
            catch
            {
            }
        }
    }

    /// <summary>Verilen cikisi tum roller icin varsayilan yapar.</summary>
    public bool SetDefault(string id)
    {
        object? pc = null;
        try
        {
            pc = ComOlustur(PolicyConfigClsid);
            var cfg = (IPolicyConfig)pc;
            for (int rol = 0; rol < 3; rol++) // Console, Multimedia, Communications
                cfg.SetDefaultEndpoint(id, rol);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (pc != null) Marshal.ReleaseComObject(pc);
        }
    }

    public void Dispose()
    {
        _cur?.Dispose();
        _en.Dispose();
    }

    // ------------------------------------------------------------ Bluetooth baglan / kes

    // bthhfpddi.h: KSPROPSETID_BtAudio, KSPROPERTY_ONESHOT_RECONNECT = 0, KSPROPERTY_ONESHOT_DISCONNECT = 1
    static readonly Guid KsPropSetBtAudio = new("7fa06c40-b8f6-4c7e-8556-e8c33a12e54d");
    const int KsOneShotReconnect = 0;
    const int KsOneShotDisconnect = 1;
    const int KsPropertyTypeGet = 1;
    const int ClsCtxAll = 23;

    /// <summary>
    /// Adi <paramref name="eslesir"/> kosuluna uyan Bluetooth ses aygitini
    /// Windows'un kendi surucusu uzerinden baglar ya da baglantisini keser
    /// (Microsoft'un belgeledigi KSPROPERTY_ONESHOT_RECONNECT / DISCONNECT).
    /// Basarili olan ses ucu sayisini dondurur; her adimi <paramref name="log"/>'a yazar.
    /// Bu COM arayuzleri STA istedigi icin is ayri bir STA is parcaciginda yapilir.
    /// </summary>
    public static Task<int> BluetoothAsync(Func<string, bool> eslesir, bool baglan, Action<string> log) =>
        StaAsync(() => BluetoothCore(eslesir, baglan, log));

    static int BluetoothCore(Func<string, bool> eslesir, bool baglan, Action<string> log)
    {
        // Bagli degilken Bluetooth ses ucu "Unplugged" ya da "NotPresent" olabilir; hepsine bak.
        // Hem cikis (Stereo kulaklik) hem giris (Hands-Free mikrofon) uclari alinir:
        // Hands-Free ayri bir baglantidir, kesilmezse kulaklik bagli kalir.
        var uclar = new List<(string Id, string Ad)>();
        try
        {
            using var en = new MMDeviceEnumerator();
            foreach (var d in en.EnumerateAudioEndPoints(DataFlow.All, DeviceState.All))
            {
                try
                {
                    string ad = d.FriendlyName;
                    if (eslesir(ad))
                    {
                        uclar.Add((d.ID, ad));
                        log($"  Ses ucu: {ad} [{d.State}]");
                    }
                }
                catch (Exception ex)
                {
                    log($"  Ses ucu okunamadi: {ex.GetType().Name}: {ex.Message}");
                }
                d.Dispose();
            }
        }
        catch (Exception ex)
        {
            log($"  Ses uclari listelenemedi: {ex.GetType().Name}: {ex.Message}");
            return 0;
        }

        if (uclar.Count == 0)
        {
            log("  Adi eslesen ses ucu bulunamadi");
            return 0;
        }

        int basarili = 0;
        object? enObj = null;
        try
        {
            // Not: "new MMDeviceEnumeratorComObject()" kullanilamaz; NAudio ayni CLSID'yi
            // tanimladigi icin .NET onun tipini dondurur ve donusum patlar.
            enObj = ComOlustur(MMDeviceEnumeratorClsid);
            var en = (IMMDeviceEnumeratorCom)enObj;
            var gorulenFiltreler = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, ad) in uclar)
            {
                string sonuc = KsOneShot(en, id, baglan ? KsOneShotReconnect : KsOneShotDisconnect, gorulenFiltreler);
                log($"  {ad}: {sonuc}");
                if (sonuc == "OK") basarili++;
            }
        }
        catch (Exception ex)
        {
            log($"  Hata: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (enObj != null) Marshal.ReleaseComObject(enObj);
        }
        return basarili;
    }

    static Task<T> StaAsync<T>(Func<T> is_)
    {
        var tcs = new TaskCompletionSource<T>();
        var t = new Thread(() =>
        {
            try { tcs.SetResult(is_()); }
            catch (Exception ex) { tcs.SetException(ex); }
        })
        { IsBackground = true, Name = "JblTray-Bluetooth" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }

    /// <summary>
    /// Ses ucunun bagli oldugu KS filtresine tek seferlik Bluetooth ozelligini gonderir.
    /// Basariliysa "OK", degilse hangi adimda kaldigini dondurur.
    /// </summary>
    static string KsOneShot(IMMDeviceEnumeratorCom en, string ucId, int ozellik, HashSet<string> gorulenFiltreler)
    {
        IMMDeviceCom? uc = null, filtre = null;
        object? topoObj = null, ksObj = null;
        IConnectorCom? konnektor = null;
        string adim = "GetDevice(uc)";
        try
        {
            int hr = en.GetDevice(ucId, out uc);
            if (hr != 0 || uc == null) return $"{adim} 0x{hr:X8}";

            adim = "Activate(IDeviceTopology)";
            var iidTopo = typeof(IDeviceTopologyCom).GUID;
            hr = uc.Activate(ref iidTopo, ClsCtxAll, IntPtr.Zero, out topoObj);
            if (hr != 0 || topoObj == null) return $"{adim} 0x{hr:X8}";

            adim = "GetConnector(0)";
            hr = ((IDeviceTopologyCom)topoObj).GetConnector(0, out konnektor);
            if (hr != 0 || konnektor == null) return $"{adim} 0x{hr:X8}";

            adim = "GetDeviceIdConnectedTo";
            hr = konnektor.GetDeviceIdConnectedTo(out string filtreId);
            if (hr != 0 || string.IsNullOrEmpty(filtreId)) return $"{adim} 0x{hr:X8}";
            // Ayni surucuye (ayni baglantiya) ikinci kez istek gonderme
            if (!gorulenFiltreler.Add(filtreId)) return "aynı bağlantı, atlandı";

            adim = "GetDevice(filtre)";
            hr = en.GetDevice(filtreId, out filtre);
            if (hr != 0 || filtre == null) return $"{adim} 0x{hr:X8}";

            adim = "Activate(IKsControl)";
            var iidKs = typeof(IKsControlCom).GUID;
            hr = filtre.Activate(ref iidKs, ClsCtxAll, IntPtr.Zero, out ksObj);
            if (hr != 0 || ksObj == null) return $"{adim} 0x{hr:X8}";

            adim = "KsProperty";
            var prop = new KsProp { Set = KsPropSetBtAudio, Id = ozellik, Flags = KsPropertyTypeGet };
            hr = ((IKsControlCom)ksObj).KsProperty(ref prop, Marshal.SizeOf<KsProp>(), IntPtr.Zero, 0, out _);
            return hr >= 0 ? "OK" : $"{adim} 0x{hr:X8}";
        }
        catch (Exception ex)
        {
            return $"{adim}: {ex.GetType().Name}: {ex.Message}";
        }
        finally
        {
            foreach (var o in new object?[] { ksObj, filtre, konnektor, topoObj, uc })
                if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KsProp
    {
        public Guid Set;
        public int Id;
        public int Flags;
    }

    static readonly Guid MMDeviceEnumeratorClsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    static readonly Guid PolicyConfigClsid = new("870af99c-171d-4f9e-af0d-e63df40c2bc9");

    /// <summary>COM nesnesini sinif tanimi kullanmadan, dogrudan CLSID ile olusturur.</summary>
    static object ComOlustur(Guid clsid) =>
        Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, throwOnError: true)!)!;

    // Asagidaki arayuzlerde sadece kullanilan yontemlere kadar olanlar, vtable sirasiyla tanimli.

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumeratorCom
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IntPtr endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDeviceCom device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCom
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceTopologyCom
    {
        [PreserveSig] int GetConnectorCount(out int count);
        [PreserveSig] int GetConnector(int index, out IConnectorCom connector);
    }

    [ComImport, Guid("9c2c4058-23f5-41de-877a-df3af236a09e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IConnectorCom
    {
        [PreserveSig] int GetConnectorType(out int type);
        [PreserveSig] int GetDataFlow(out int flow);
        [PreserveSig] int ConnectTo(IntPtr connectTo);
        [PreserveSig] int Disconnect();
        [PreserveSig] int IsConnected(out int connected);
        [PreserveSig] int GetConnectedTo(out IntPtr connectedTo);
        [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IKsControlCom
    {
        [PreserveSig] int KsProperty(ref KsProp property, int propertyLength, IntPtr data, int dataLength, out int bytesReturned);
    }

    // ------------------------------------------------------------ COM


    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        // Siralama onemli: vtable sirasina gore. Kullanmadiklarimiz da yerinde durmali.
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int def, IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int def, IntPtr defPeriod, IntPtr minPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int fxStore, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int fxStore, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
    }
}
