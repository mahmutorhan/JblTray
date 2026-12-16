namespace JblTray;

/// <summary>
/// Programin ikonu (csproj'daki ApplicationIcon, yani exe'ye gomulu app.ico).
/// Pencereler gorev cubugunda bu ikonla gorunur. Bulunamazsa Windows'un
/// varsayilan uygulama ikonu kullanilir.
/// </summary>
static class AppIcon
{
    static Icon? _icon;

    public static Icon Get()
    {
        if (_icon != null) return _icon;
        try
        {
            string yol = Environment.ProcessPath ?? Application.ExecutablePath;
            _icon = Icon.ExtractAssociatedIcon(yol);
        }
        catch
        {
        }
        return _icon ??= SystemIcons.Application;
    }
}
