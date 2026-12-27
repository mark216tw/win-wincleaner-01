namespace Com.WinCleaner.Models;

public sealed class AppSettings
{
    public DisplayMode DisplayMode { get; set; } = DisplayMode.System;
    public ColorTheme ColorTheme { get; set; } = ColorTheme.ClassicBlue;
    public bool StartAsAdministrator { get; set; }
    public DeleteStrategy DefaultDeleteStrategy { get; set; } = DeleteStrategy.RecycleBin;
    public int QuarantineReminderDays { get; set; } = 7;
    public long LargeFileThresholdMb { get; set; } = 500;
    public int StaleFileDays { get; set; } = 90;
    public bool EnableWindowsNotifications { get; set; } = true;
    public WindowStateSettings WindowState { get; set; } = new();
}
