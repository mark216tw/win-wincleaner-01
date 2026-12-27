using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Com.WinCleaner.Services;

public sealed class ThemeService : IThemeService, IDisposable
{
    private readonly ISettingsService _settingsService;
    private readonly ILogger<ThemeService> _logger;
    private bool _disposed;

    public ThemeService(ISettingsService settingsService, ILogger<ThemeService> logger)
    {
        _settingsService = settingsService;
        _logger = logger;
    }

    public DisplayMode CurrentMode { get; private set; } = DisplayMode.System;
    public ColorTheme CurrentColorTheme { get; private set; } = ColorTheme.ClassicBlue;
    public bool IsEffectiveDark { get; private set; }

    public void Initialize()
    {
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        // 之後開啟的視窗（含對話框）也套用對應的標題列深淺色
        EventManager.RegisterClassHandler(
            typeof(Window),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => ApplyTitleBar((Window)sender)));
        ApplyTheme(_settingsService.Current.DisplayMode, _settingsService.Current.ColorTheme);
    }

    public void ApplyTheme(DisplayMode mode, ColorTheme colorTheme)
    {
        CurrentMode = mode;
        CurrentColorTheme = colorTheme;
        IsEffectiveDark = mode switch
        {
            DisplayMode.Dark => true,
            DisplayMode.Light => false,
            _ => IsSystemDarkMode()
        };

        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var palette = BuildPalette(colorTheme, IsEffectiveDark);
        foreach (var (key, hex) in palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            app.Resources[key] = brush;
        }

        foreach (Window window in app.Windows)
        {
            ApplyTitleBar(window);
        }

        _logger.LogInformation("已套用主題：Mode={Mode}, Theme={Theme}, IsDark={IsDark}",
            mode, colorTheme, IsEffectiveDark);
    }

    private void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var useDark = IsEffectiveDark ? 1 : 0;
        // 失敗時標題列維持系統預設，不影響功能
        _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));
    }

    private const int DwmwaUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (CurrentMode != DisplayMode.System || e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        Application.Current?.Dispatcher.Invoke(() => ApplyTheme(CurrentMode, CurrentColorTheme));
    }

    private static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int intValue && intValue == 0;
        }
        catch
        {
            return false;
        }
    }

    private static Dictionary<string, string> BuildPalette(ColorTheme theme, bool isDark)
    {
        var baseColors = isDark
            ? new Dictionary<string, string>
            {
                ["AppBackgroundBrush"] = "#16191F",
                ["SidebarBackgroundBrush"] = "#111419",
                ["CardBackgroundBrush"] = "#1F242D",
                ["CardBorderBrush"] = "#2E3542",
                ["DividerBrush"] = "#2A313D",
                ["TextPrimaryBrush"] = "#F1F5F9",
                ["TextSecondaryBrush"] = "#CBD5E1",
                ["TextMutedBrush"] = "#94A3B8",
                ["SuccessBrush"] = "#34D399",
                ["WarningBrush"] = "#FBBF24",
                ["DangerBrush"] = "#F87171",
                ["ProgressTrackBrush"] = "#2D3542",
                ["InputBackgroundBrush"] = "#181C23",
                ["InputBorderBrush"] = "#3A4352",
                ["HoverBackgroundBrush"] = "#272E3A"
            }
            : new Dictionary<string, string>
            {
                ["AppBackgroundBrush"] = "#F5F7FA",
                ["SidebarBackgroundBrush"] = "#EEF1F6",
                ["CardBackgroundBrush"] = "#FFFFFF",
                ["CardBorderBrush"] = "#E0E5EC",
                ["DividerBrush"] = "#E3E8EE",
                ["TextPrimaryBrush"] = "#1A202C",
                ["TextSecondaryBrush"] = "#526071",
                ["TextMutedBrush"] = "#7B8794",
                ["SuccessBrush"] = "#1E8E5A",
                ["WarningBrush"] = "#C27D0E",
                ["DangerBrush"] = "#C93B3B",
                ["ProgressTrackBrush"] = "#E3E8EE",
                ["InputBackgroundBrush"] = "#FFFFFF",
                ["InputBorderBrush"] = "#CBD2D9",
                ["HoverBackgroundBrush"] = "#E7ECF2"
            };

        if (theme == ColorTheme.WarmEyeCare)
        {
            if (isDark)
            {
                baseColors["AppBackgroundBrush"] = "#1E1B14";
                baseColors["SidebarBackgroundBrush"] = "#18150F";
                baseColors["CardBackgroundBrush"] = "#27231A";
                baseColors["CardBorderBrush"] = "#3B3426";
                baseColors["HoverBackgroundBrush"] = "#332D21";
                baseColors["ProgressTrackBrush"] = "#383225";
                baseColors["AccentBrush"] = "#D4A017";
                baseColors["AccentHoverBrush"] = "#E0AF2B";
                baseColors["AccentSubtleBrush"] = "#382F16";
                baseColors["AccentTextBrush"] = "#1A160B";
            }
            else
            {
                baseColors["AppBackgroundBrush"] = "#FAF6E9";
                baseColors["SidebarBackgroundBrush"] = "#F3EEDB";
                baseColors["CardBackgroundBrush"] = "#FFFDF5";
                baseColors["CardBorderBrush"] = "#E6DEC3";
                baseColors["HoverBackgroundBrush"] = "#ECE5CE";
                baseColors["ProgressTrackBrush"] = "#E8E0C5";
                baseColors["AccentBrush"] = "#B47B09";
                baseColors["AccentHoverBrush"] = "#966506";
                baseColors["AccentSubtleBrush"] = "#F5E9C4";
                baseColors["AccentTextBrush"] = "#FFFFFF";
            }
            return baseColors;
        }

        var (accent, hover, subtleLight, subtleDark) = theme switch
        {
            ColorTheme.ForestGreen => (isDark ? "#3BB273" : "#1E7F4F", isDark ? "#2F9960" : "#17663F", "#E1F3EA", "#163325"),
            ColorTheme.DuskPurple => (isDark ? "#A78BFA" : "#6D4AFF", isDark ? "#8F6FF5" : "#5938D9", "#EDE9FE", "#271E45"),
            ColorTheme.NeutralGray => (isDark ? "#94A3B8" : "#4B5563", isDark ? "#CBD5E1" : "#374151", "#E5E7EB", "#2A303A"),
            ColorTheme.CoralRed => (isDark ? "#F87171" : "#D13438", isDark ? "#EF4444" : "#B42A2E", "#FDE8E8", "#3B1A1C"),
            ColorTheme.SunsetOrange => (isDark ? "#FB923C" : "#D95F02", isDark ? "#F97316" : "#B84F00", "#FFEDD5", "#3A2312"),
            ColorTheme.OceanTeal => (isDark ? "#2DD4BF" : "#0F766E", isDark ? "#14B8A6" : "#0D625B", "#CCFBF1", "#133532"),
            ColorTheme.SakuraPink => (isDark ? "#F472B6" : "#C23B75", isDark ? "#EC4899" : "#A32F61", "#FCE7F3", "#3B192B"),
            ColorTheme.MidnightIndigo => (isDark ? "#818CF8" : "#3730A3", isDark ? "#6366F1" : "#2D268A", "#E0E7FF", "#1E1F45"),
            _ => (isDark ? "#4C9AFF" : "#1D6FD6", isDark ? "#3584E8" : "#185EB6", "#E4EFFC", "#162C47")
        };

        baseColors["AccentBrush"] = accent;
        baseColors["AccentHoverBrush"] = hover;
        baseColors["AccentSubtleBrush"] = isDark ? subtleDark : subtleLight;
        baseColors["AccentTextBrush"] = isDark && theme is ColorTheme.NeutralGray or ColorTheme.OceanTeal ? "#111827" : "#FFFFFF";
        return baseColors;
    }
}
