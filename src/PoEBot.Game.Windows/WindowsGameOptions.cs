namespace PoEBot.Game.Windows;

public sealed class WindowsGameOptions
{
    public string ProcessName { get; set; } = "PathOfExileSteam";
    public string WindowTitle { get; set; } = "Path of Exile 2";
    public string WindowClassName { get; set; } = "POEWindowClass";
    public int MinimumClientWidth { get; set; } = 960;
    public int MinimumClientHeight { get; set; } = 540;
    public string TessdataDirectory { get; set; } = "tessdata";
    public bool SaveDiagnostics { get; set; }
    public string DiagnosticsDirectory { get; set; } = string.Empty;
    public int PollIntervalMilliseconds { get; set; } = 500;
    public int ForegroundWaitMilliseconds { get; set; } = 2000;
    public int HoverDelayMilliseconds { get; set; } = 900;
    public int PurpleMinPixelCount { get; set; } = 250;
    public int PurpleMinBlue { get; set; } = 110;
    public int PurpleMinRed { get; set; } = 60;
    public double PurpleBlueOverGreen { get; set; } = 1.35;
    public double PurpleRedOverGreen { get; set; } = 1.05;
}
