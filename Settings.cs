using System.Globalization;
using Microsoft.Win32;

namespace JblTray;

/// <summary>Kullanici ayarlari: HKCU\Software\JblTray</summary>
static class Settings
{
    const string Key = @"Software\JblTray";

    /// <summary>"auto", "light" ya da "dark"</summary>
    public static string ThemeMode
    {
        get => Get("Theme") is "light" or "dark" ? Get("Theme")! : "auto";
        set => Set("Theme", value);
    }

    /// <summary>"tr" ya da "en". Ilk acilista Windows diline gore secilir.</summary>
    public static string Language
    {
        get => Get("Language") is "tr" or "en"
            ? Get("Language")!
            : (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en");
        set => Set("Language", value);
    }

    /// <summary>Tepsi simgesi: "battery" (pil yuzdesi) ya da "mode" (mod harfi).</summary>
    public static string TrayIcon
    {
        get => Get("TrayIcon") == "mode" ? "mode" : "battery";
        set => Set("TrayIcon", value);
    }

    /// <summary>En son kullanilan, kulaklik olmayan ses cikisi (hoparlor).</summary>
    public static string? SpeakerId
    {
        get => Get("SpeakerId");
        set => Set("SpeakerId", value);
    }

    static string? Get(string name)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue(name) as string;
        }
        catch
        {
            return null;
        }
    }

    static void Set(string name, string? value)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (value == null) k.DeleteValue(name, false);
            else k.SetValue(name, value);
        }
        catch
        {
        }
    }
}
