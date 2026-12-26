using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services.Interfaces;

public interface IThemeService
{
    DisplayMode CurrentMode { get; }
    ColorTheme CurrentColorTheme { get; }
    bool IsEffectiveDark { get; }
    void Initialize();
    void ApplyTheme(DisplayMode mode, ColorTheme colorTheme);
}
