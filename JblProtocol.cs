namespace JblTray;

public enum AncMode
{
    Unknown,
    Off,
    NoiseCancelling,
    AmbientAware,
    TalkThru,
}

/// <summary>Kulakliktan gelen, cozulmus bir mesaj.</summary>
public sealed record Frame(ushort Type, ushort Status, IReadOnlyList<(ushort Id, byte[] Value)> Items, byte[] Raw);

/// <summary>
/// JBL Tune 680NC kontrol protokolu. Telefon uygulamasinin HCI snoop kaydindan
/// ve PC'deki denemelerden cikarildi; resmi belge yok.
///
/// Kanal: BLE servisi 65786365-...0000 ("excelpoint.com")
///   ...0002  Write (Write Request)  -> kulakliga giden istekler   (handle 0xB003)
///   ...0001  Notify                 -> kulakliktan gelen mesajlar (handle 0xB005)
///
/// Ortak baslik (little-endian):  00 DD | tip(2) | 01 00 | uzunluk(2) | govde
///   uzunluk = govdenin bayt sayisi
///   tip: 01 okuma, 02 yazma, 03 olay
///
/// GIDEN istek govdeleri (durum kodu YOK):
///   okuma: id(2) id(2) ...                     ornek: 00 DD 01 00 01 00 06 00 18 00 19 00 1A 00
///   yazma: id(2) deger_uzunlugu(2) deger       ornek: 00 DD 02 00 01 00 05 00 18 00 01 00 FF
///
/// GELEN mesaj govdeleri: durum(2) ve ardindan TLV'ler: id(2) uzunluk(2) deger
///   okuma cevabi (01), olay (03), yazma onayi (02, sadece "00 00")
///
/// ANC anahtarlari (FF = acik, 7F = kapali; kulaklik digerlerini kendisi kapatir):
///   0x18 Noise Cancelling,  0x19 Ambient Aware,  0x1A TalkThru;  hepsi 7F = Kapali
///
/// Not: Eskiden gonderilen istekler govdenin basina "00 00" ekliyordu. Kulaklik
/// bunu "id 0x0000, uzunluk 0x18" diye okuyup takiliyordu.
/// </summary>
public static class JblProtocol
{
    public static readonly Guid BatteryService = new("0000180f-0000-1000-8000-00805f9b34fb");
    public static readonly Guid BatteryLevel = new("00002a19-0000-1000-8000-00805f9b34fb");

    public static readonly Guid ControlService = new("65786365-6c70-6f69-6e74-2e636f6d0000");
    public static readonly Guid NotifyChar = new("65786365-6c70-6f69-6e74-2e636f6d0001");
    public static readonly Guid WriteChar = new("65786365-6c70-6f69-6e74-2e636f6d0002");

    public const ushort TypeGet = 1;
    public const ushort TypeSet = 2;
    public const ushort TypeEvent = 3;

    public const ushort IdAnc = 0x18;
    public const ushort IdAmbient = 0x19;
    public const ushort IdTalkThru = 0x1A;
    public static readonly ushort[] AncIds = { IdAnc, IdAmbient, IdTalkThru };

    public const byte On = 0xFF;
    public const byte Off = 0x7F;

    // ------------------------------------------------------------ giden

    static byte[] Request(ushort type, byte[] body)
    {
        var b = new byte[8 + body.Length];
        b[0] = 0x00;
        b[1] = 0xDD;
        W16(b, 2, type);
        W16(b, 4, 1);
        W16(b, 6, (ushort)body.Length);
        body.CopyTo(b, 8);
        return b;
    }

    public static byte[] Get(params ushort[] ids)
    {
        var body = new byte[ids.Length * 2];
        for (int i = 0; i < ids.Length; i++) W16(body, i * 2, ids[i]);
        return Request(TypeGet, body);
    }

    public static byte[] Set(ushort id, byte value)
    {
        var body = new byte[5];
        W16(body, 0, id);
        W16(body, 2, 1);
        body[4] = value;
        return Request(TypeSet, body);
    }

    /// <summary>
    /// Kulakliga gidebilecek her istek buradan gecer. Sadece ANC anahtarlarini
    /// okumaya ve tek bir anahtari 7F/FF yapmaya izin verilir.
    /// </summary>
    public static bool MaySend(byte[] b, out string reason)
    {
        reason = "";
        if (b.Length < 8 || b[0] != 0x00 || b[1] != 0xDD) { reason = "00 DD ile baslamiyor"; return false; }
        ushort type = U16(b, 2);
        if (U16(b, 4) != 1) { reason = "4-5. baytlar 01 00 olmali"; return false; }
        int len = U16(b, 6);
        if (len != b.Length - 8) { reason = $"uzunluk alani ({len}) govdeyle ({b.Length - 8}) tutmuyor"; return false; }

        if (type == TypeGet)
        {
            if (len == 0 || len % 2 != 0) { reason = "okuma govdesi 2 baytlik id'lerden olusmali"; return false; }
            for (int i = 8; i < b.Length; i += 2)
                if (!AncIds.Contains(U16(b, i))) { reason = $"id 0x{U16(b, i):X4} okumaya izinli degil"; return false; }
            return true;
        }

        if (type == TypeSet)
        {
            if (len != 5) { reason = "yazma govdesi tam 5 bayt olmali: id(2) 01 00 deger"; return false; }
            ushort id = U16(b, 8);
            if (!AncIds.Contains(id)) { reason = $"id 0x{id:X4} yazmaya izinli degil"; return false; }
            if (U16(b, 10) != 1) { reason = "deger uzunlugu 1 olmali"; return false; }
            if (b[12] != On && b[12] != Off) { reason = "deger sadece 7F ya da FF olabilir"; return false; }
            return true;
        }

        reason = $"tip 0x{type:X2} izinli degil";
        return false;
    }

    // ------------------------------------------------------------ gelen

    public static Frame? Parse(byte[] b)
    {
        if (b.Length < 10 || b[0] != 0x00 || b[1] != 0xDD) return null;
        ushort type = U16(b, 2);
        int len = U16(b, 6);
        if (len != b.Length - 8) return null;

        ushort status = U16(b, 8);
        var items = new List<(ushort, byte[])>();
        int i = 10;
        while (i + 4 <= b.Length)
        {
            ushort id = U16(b, i);
            int vlen = U16(b, i + 2);
            if (i + 4 + vlen > b.Length) break;
            items.Add((id, b.AsSpan(i + 4, vlen).ToArray()));
            i += 4 + vlen;
        }
        return new Frame(type, status, items, b);
    }

    /// <summary>Acik olan anahtar modu belirler; hicbiri acik degilse Kapali.</summary>
    public static AncMode ModeFromState(byte anc, byte ambient, byte talkThru)
    {
        if ((anc & 0x80) != 0) return AncMode.NoiseCancelling;
        if ((ambient & 0x80) != 0) return AncMode.AmbientAware;
        if ((talkThru & 0x80) != 0) return AncMode.TalkThru;
        return AncMode.Off;
    }

    public static ushort? IdFor(AncMode m) => m switch
    {
        AncMode.NoiseCancelling => IdAnc,
        AncMode.AmbientAware => IdAmbient,
        AncMode.TalkThru => IdTalkThru,
        _ => null,
    };

    // ------------------------------------------------------------ yardimci

    public static string Hex(byte[] b) => string.Join(" ", b.Select(x => x.ToString("X2")));

    public static string Name(AncMode m) => L.T(m switch
    {
        AncMode.Off => "mode.off",
        AncMode.NoiseCancelling => "mode.nc",
        AncMode.AmbientAware => "mode.ambient",
        AncMode.TalkThru => "mode.talkthru",
        _ => "mode.unknown",
    });

    /// <summary>Mod seçicideki dar düğmeler için kısa ad.</summary>
    public static string ShortName(AncMode m) => m switch
    {
        AncMode.Off => L.T("short.off"),
        AncMode.NoiseCancelling => L.T("short.nc"),
        AncMode.AmbientAware => L.T("short.ambient"),
        AncMode.TalkThru => L.T("short.talkthru"),
        _ => "?",
    };

    static ushort U16(byte[] b, int i) => (ushort)(b[i] | (b[i + 1] << 8));

    static void W16(byte[] b, int i, ushort v)
    {
        b[i] = (byte)(v & 0xFF);
        b[i + 1] = (byte)(v >> 8);
    }
}
