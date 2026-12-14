# JblTray

[![build](https://github.com/mahmutorhan/JblTray/actions/workflows/build.yml/badge.svg)](https://github.com/mahmutorhan/JblTray/actions/workflows/build.yml) [![release](https://img.shields.io/github/v/release/mahmutorhan/JblTray)](https://github.com/mahmutorhan/JblTray/releases/latest)

**JBL Tune 680NC** kulaklık için Windows tepsisinden pil, gürültü kontrolü ve ses çıkışı.

[English](README.md)

<p align="center">
  <img src="docs/images/panel-dark.png" width="300" alt="Koyu temada panel">
  &nbsp;&nbsp;
  <img src="docs/images/panel-light.png" width="300" alt="Açık temada panel">
</p>

<p align="center">
  <img src="docs/images/settings.png" width="380" alt="Ayarlar penceresi">
  &nbsp;&nbsp;
  <img src="docs/images/log.png" width="380" alt="Günlük penceresi">
</p>

## Neler yapıyor

- **Gürültü kontrolü:** Noise Cancelling, Ambient Aware, TalkThru ve Kapalı; JBL Headphones telefon uygulamasındaki modların aynısı.
- **Pil:** panelde yüzde, tepsi simgesinde pil göstergesi, %15'in altında uyarı.
- Panelden kulaklığı **bağlama / bağlantıyı kesme** ve **Bluetooth'u açıp kapatma**.
- **Ses çıkışı:** tek tıkla kulaklık ile hoparlör arasında geçiş; ▾ oku tüm çıkışları listeler. Sessize alma düğmeli ses düzeyi çubuğu.
- **Bağlanma kartı:** kulaklık bağlanınca ekranın altında çıkan, odağı çalmayan küçük kart.
- **Tepsi simgesi:** Windows'unki gibi bir pil, seviyeye göre dolu (yeşil, turuncu, kırmızı); fareyle üzerine gelince yüzde görünür. İstenirse pil yerine mod.
- **Açık, koyu ya da otomatik** tema, **Türkçe ve İngilizce**, Windows ile başlatma.
- Kulaklıkla gidip gelen her mesajı gösteren **günlük penceresi**.

## Durum

Kişisel bir proje, tek bir düzende denendi:

| | |
|---|---|
| Kulaklık | JBL Tune 680NC |
| Bilgisayar | Windows 11 |

Diğer JBL modelleri aynı protokolü kullanıyor olabilir ama denenmedi. Program, adında "JBL" geçen eşleşmiş Bluetooth cihazını arar.

## Kurulum

1. Kulaklığı Windows Bluetooth ayarlarından eşleştir.
2. [Son sürümden](https://github.com/mahmutorhan/JblTray/releases/latest) `JblTray.exe` dosyasını indirip çalıştır. Tek dosyadır, .NET kurulumu gerekmez.
3. Dosya imzalı olmadığı için Windows ilk seferde uyarabilir ("Windows bilgisayarınızı korudu"): **Ek bilgi**, sonra **Yine de çalıştır**.

Kaldırmak için: Ayarlar'dan "Windows ile başlat"ı kapat, programdan çık, exe'yi, `%LOCALAPPDATA%\JblTray` klasörünü ve `HKCU\Software\JblTray` kayıt defteri anahtarını sil.

## Kullanım

| Nerede | Ne |
|---|---|
| Tepsi simgesine sol tık | Panel: pil, mod seçici, ses çıkışı, ses düzeyi, Bluetooth aç/kapa, bağlan/kes, ayarlar |
| Tepsi simgesine sağ tık | Aynı seçenekler standart menü olarak |
| Panel → Ayarlar | Tema, dil, tepsi simgesi, Windows ile başlat, Bluetooth ayarları, günlük |

## Nasıl çalışıyor

Kulaklık üreticiye özel bir BLE GATT servisi sunuyor. Program bu servisle resmi telefon uygulamasının yaptığı gibi konuşuyor. Mesajlar Android Bluetooth HCI snoop kayıtlarından ve kulaklığın verdiği cevaplardan çıkarıldı. Ayrıntılar: [docs/PROTOCOL.md](docs/PROTOCOL.md).

- Kontrol kanalı **sadece gerektiğinde** açılır (mod değiştirme, durum okuma) ve 10 saniye kullanılmazsa kapanır. Böylece Windows kulaklığın bağlantısını normal şekilde kesebilir.
- Kulaklığa giden her mesaj bir izin listesinden geçer (`JblProtocol.MaySend`): sadece üç gürültü kontrolü anahtarını okumaya ve birini açıp kapatmaya izin var. Başka hiçbir şey (yazılım güncelleme, sıfırlama, eşleştirme…) gönderilemez.
- Bağlan / bağlantıyı kes, Windows'un kendi Bluetooth ses sürücüsüne Microsoft'un belgelediği istekle yapılır (`KSPROPERTY_ONESHOT_RECONNECT` / `DISCONNECT`).
- Varsayılan ses çıkışı Windows'un `IPolicyConfig` arayüzüyle değiştirilir; ses düzeyi [NAudio](https://github.com/naudio/NAudio) ile.

## Bilinen sınırlar

- Panel kapalıyken kulaklığın tuşuyla yapılan mod değişikliği tepsi simgesine yaklaşık bir dakika içinde yansır (kanal sürekli açık tutulmaz).
- Panel kapandıktan sonraki 10 saniye içinde Windows ayarlarından bağlantıyı kesmek başarısız olabilir, çünkü kanal hâlâ açıktır. Paneldeki **Bağlantıyı kes** düğmesi her zaman çalışır.
- Ambient Aware ya da TalkThru'dan **Kapalı**'ya geçerken kısa bir an Noise Cancelling'e uğranabilir; kulaklık yalnızca ANC'nin kapatılmasını kabul ediyor.

## Derleme

.NET 8 SDK gerekir (ya da ".NET masaüstü geliştirme" iş yükü olan Visual Studio 2022).

```powershell
dotnet build
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

İsteğe bağlı: derlemeden önce kare, şeffaf bir `Assets\kulaklik.png` koyarsan kulaklık görseli olarak exe'ye gömülür; yoksa basit bir çizim kullanılır. Çeviriler `Lang\*.json` dosyalarında; exe'nin yanındaki `Lang\xx.json` gömülü olanın yerine geçer.

Her push GitHub Actions'ta derlenir; `v1.0.0` gibi bir etiket gönderilince exe ile birlikte sürüm yayımlanır.

## Gizlilik

Ağ kodu yok. Günlük yerel bir metin dosyasıdır: `%LOCALAPPDATA%\JblTray\jbltray.log`. Ayarlar `HKCU\Software\JblTray` altında tutulur.

## Sorumluluk reddi

JBL ve Harman, sahiplerinin ticari markalarıdır. Bu proje JBL ya da Harman ile bağlantılı değildir ve onlar tarafından onaylanmamıştır. Kulaklıkla üreticinin desteklemediği yollarla konuşur; kullanım sorumluluğu size aittir.

## Lisans

[MIT](LICENSE) © 2026 Mahmut Orhan
