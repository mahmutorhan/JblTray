using Windows.Devices.Radios;

namespace JblTray;

/// <summary>Bilgisayarin Bluetooth radyosunu acip kapatir ve durumunu izler.</summary>
sealed class RadioService
{
    Radio? _radyo;

    /// <summary>Radyonun durumu degisti (ac/kapa, baska yerden degistirilse bile).</summary>
    public event Action? Changed;

    /// <summary>Bilgisayarda kontrol edilebilir bir Bluetooth radyosu var mi.</summary>
    public bool Available => _radyo != null;

    public bool IsOn => _radyo?.State == RadioState.On;

    public async Task InitAsync()
    {
        try
        {
            await Radio.RequestAccessAsync();
            var radyolar = await Radio.GetRadiosAsync();
            _radyo = radyolar.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            if (_radyo != null)
                _radyo.StateChanged += (_, _) => Changed?.Invoke();
        }
        catch
        {
            _radyo = null;
        }
    }

    public async Task<bool> SetAsync(bool ac)
    {
        if (_radyo == null) return false;
        try
        {
            var sonuc = await _radyo.SetStateAsync(ac ? RadioState.On : RadioState.Off);
            return sonuc == RadioAccessStatus.Allowed;
        }
        catch
        {
            return false;
        }
    }
}
