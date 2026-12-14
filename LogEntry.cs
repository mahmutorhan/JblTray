namespace JblTray;

/// <summary>Gunluk satirinin turu. Ayrinti (TX/RX, ic adimlar) varsayilan olarak gosterilmez.</summary>
public enum LogKind
{
    Info,
    Ok,
    Warn,
    Detail,
}

public sealed record LogEntry(DateTime Time, LogKind Kind, string Text);
