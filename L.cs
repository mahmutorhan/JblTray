using System.Reflection;
using System.Text.Json;

namespace JblTray;

/// <summary>
/// Dil dosyalari. Once exe'nin yanindaki Lang\xx.json okunur (derlemeden
/// duzenlemek icin), yoksa exe'ye gomulu olan kullanilir.
/// Bulunamayan anahtar Turkce dosyadan, o da yoksa anahtarin kendisiyle doner.
/// </summary>
static class L
{
    static Dictionary<string, string> _dil = new();
    static Dictionary<string, string> _yedek = new();

    public static string Lang { get; private set; } = "tr";

    public static void Load(string lang)
    {
        Lang = lang == "en" ? "en" : "tr";
        _yedek = Read("tr") ?? new();
        _dil = Lang == "tr" ? _yedek : Read(Lang) ?? new();
    }

    public static string T(string key) =>
        _dil.TryGetValue(key, out var v) ? v :
        _yedek.TryGetValue(key, out var y) ? y : key;

    public static string F(string key, params object[] args)
    {
        try { return string.Format(T(key), args); }
        catch (FormatException) { return T(key); }
    }

    static Dictionary<string, string>? Read(string lang)
    {
        try
        {
            string dosya = Path.Combine(AppContext.BaseDirectory, "Lang", $"{lang}.json");
            if (File.Exists(dosya))
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(dosya));

            using var st = Assembly.GetExecutingAssembly().GetManifestResourceStream($"lang.{lang}.json");
            if (st != null)
                return JsonSerializer.Deserialize<Dictionary<string, string>>(st);
        }
        catch
        {
        }
        return null;
    }
}
