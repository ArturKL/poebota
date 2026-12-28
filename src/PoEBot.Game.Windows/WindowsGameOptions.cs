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
    public double TitleCropLeft { get; set; } = 0.25;
    public double TitleCropTop { get; set; } = 0.09;
    public double TitleCropRight { get; set; } = 0.44;
    public double TitleCropBottom { get; set; } = 0.19;
    public int TitleTargetWidth { get; set; } = 1050;
    public double TooltipHorizontalHalfWidth { get; set; } = 0.18;
    public double TooltipVerticalSpan { get; set; } = 0.58;
    public double TooltipScaleAt1920 { get; set; } = 2.0;
    public int PurpleMinPixelCount { get; set; } = 250;
    public int PurpleMinBlue { get; set; } = 170;
    public int PurpleMinRed { get; set; } = 125;
    public int PurpleMinGreen { get; set; } = 80;
    public int PurpleMaxRed { get; set; } = 225;
    public int PurpleMaxGreen { get; set; } = 185;
    public double PurpleBlueOverGreen { get; set; } = 1.45;
    public double PurpleRedOverGreen { get; set; } = 1.15;
    public double PurpleMaxBlueOverGreen { get; set; } = 1.9;
    public double PurpleMaxRedOverGreen { get; set; } = 1.55;
    public int PurpleMinBlueMinusRed { get; set; } = 25;
}
