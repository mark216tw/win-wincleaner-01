using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Com.WinCleaner.Strings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.WinCleaner.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly IThemeService _themeService;
    private bool _isInitializing = true;

    [ObservableProperty]
    private DisplayMode _selectedDisplayMode;

    [ObservableProperty]
    private ColorTheme _selectedColorTheme;

    [ObservableProperty]
    private bool _startAsAdministrator;

    [ObservableProperty]
    private DeleteStrategy _selectedDeleteStrategy;

    [ObservableProperty]
    private int _quarantineReminderDays;

    [ObservableProperty]
    private long _largeFileThresholdMb;

    [ObservableProperty]
    private int _staleFileDays;

    [ObservableProperty]
    private bool _enableWindowsNotifications;

    public SettingsViewModel(ISettingsService settingsService, IThemeService themeService)
    {
        _settingsService = settingsService;
        _themeService = themeService;

        DisplayModes =
        [
            new(DisplayMode.System, Resources.ThemeModeSystem),
            new(DisplayMode.Light, Resources.ThemeModeLight),
            new(DisplayMode.Dark, Resources.ThemeModeDark)
        ];

        ColorThemes =
        [
            new(ColorTheme.WarmEyeCare, Resources.AccentWarmEyeCare, "#B47B09"),
            new(ColorTheme.ClassicBlue, Resources.AccentClassicBlue, "#1D6FD6"),
            new(ColorTheme.ForestGreen, Resources.AccentForestGreen, "#1E7F4F"),
            new(ColorTheme.DuskPurple, Resources.AccentDuskPurple, "#6D4AFF"),
            new(ColorTheme.NeutralGray, Resources.AccentNeutralGray, "#4B5563"),
            new(ColorTheme.CoralRed, Resources.AccentCoralRed, "#D13438"),
            new(ColorTheme.SunsetOrange, Resources.AccentSunsetOrange, "#D95F02"),
            new(ColorTheme.OceanTeal, Resources.AccentOceanTeal, "#0F766E"),
            new(ColorTheme.SakuraPink, Resources.AccentSakuraPink, "#C23B75"),
            new(ColorTheme.MidnightIndigo, Resources.AccentMidnightIndigo, "#3730A3")
        ];

        DeleteStrategies =
        [
            new(DeleteStrategy.RecycleBin, Resources.DeleteRecycleBin),
            new(DeleteStrategy.Quarantine, Resources.DeleteQuarantine),
            new(DeleteStrategy.Permanent, Resources.DeletePermanent)
        ];

        var s = _settingsService.Current;
        _selectedDisplayMode = s.DisplayMode;
        _selectedColorTheme = s.ColorTheme;
        _startAsAdministrator = s.StartAsAdministrator;
        _selectedDeleteStrategy = s.DefaultDeleteStrategy;
        _quarantineReminderDays = s.QuarantineReminderDays;
        _largeFileThresholdMb = s.LargeFileThresholdMb;
        _staleFileDays = s.StaleFileDays;
        _enableWindowsNotifications = s.EnableWindowsNotifications;
        _isInitializing = false;
    }

    public IReadOnlyList<OptionItem<DisplayMode>> DisplayModes { get; }
    public IReadOnlyList<OptionItem<ColorTheme>> ColorThemes { get; }
    public IReadOnlyList<OptionItem<DeleteStrategy>> DeleteStrategies { get; }

    partial void OnSelectedDisplayModeChanged(DisplayMode value)
    {
        if (_isInitializing)
        {
            return;
        }

        _settingsService.Current.DisplayMode = value;
        _themeService.ApplyTheme(value, SelectedColorTheme);
        _ = _settingsService.SaveAsync();
    }

    partial void OnSelectedColorThemeChanged(ColorTheme value)
    {
        if (_isInitializing)
        {
            return;
        }

        _settingsService.Current.ColorTheme = value;
        _themeService.ApplyTheme(SelectedDisplayMode, value);
        _ = _settingsService.SaveAsync();
    }

    partial void OnStartAsAdministratorChanged(bool value)
    {
        if (_isInitializing)
        {
            return;
        }

        _settingsService.Current.StartAsAdministrator = value;
        _ = _settingsService.SaveAsync();
    }

    partial void OnSelectedDeleteStrategyChanged(DeleteStrategy value)
    {
        if (_isInitializing)
        {
            return;
        }

        _settingsService.Current.DefaultDeleteStrategy = value;
        _ = _settingsService.SaveAsync();
    }

    partial void OnQuarantineReminderDaysChanged(int value)
    {
        if (_isInitializing)
        {
            return;
        }

        _settingsService.Current.QuarantineReminderDays = Math.Clamp(value, 1, 90);
        _ = _settingsService.SaveAsync();
    }

    partial void OnLargeFileThresholdMbChanged(long value)
    {
        if (_isInitializing)
        {
            return;
        }

        _settingsService.Current.LargeFileThresholdMb = Math.Clamp(value, 10, 102400);
        _ = _settingsService.SaveAsync();
    }

    partial void OnStaleFileDaysChanged(int value)
    {
        if (_isInitializing)
        {
            return;
        }

        _settingsService.Current.StaleFileDays = Math.Clamp(value, 7, 3650);
        _ = _settingsService.SaveAsync();
    }

    partial void OnEnableWindowsNotificationsChanged(bool value)
    {
        if (_isInitializing)
        {
            return;
        }

        _settingsService.Current.EnableWindowsNotifications = value;
        _ = _settingsService.SaveAsync();
    }
}
