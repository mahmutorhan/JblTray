namespace JblTray;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, @"Local\JblTray-tek-ornek", out bool ilk);
        if (!ilk) return; // zaten calisiyor

        ApplicationConfiguration.Initialize();
        L.Load(Settings.Language);
        Application.Run(new TrayContext());
    }
}
