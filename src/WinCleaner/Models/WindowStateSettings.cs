namespace Com.WinCleaner.Models;

public sealed class WindowStateSettings
{
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 1200;
    public double Height { get; set; } = 760;
    public bool IsMaximized { get; set; }
}
