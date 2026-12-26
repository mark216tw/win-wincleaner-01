using System.Windows;
using Com.WinCleaner.Services.Interfaces;

namespace Com.WinCleaner.Services;

public sealed class WindowStateService : IWindowStateService
{
    private readonly ISettingsService _settingsService;

    public WindowStateService(ISettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    public void Restore(Window window)
    {
        var state = _settingsService.Current.WindowState;

        var width = Math.Max(window.MinWidth, double.IsFinite(state.Width) ? state.Width : 1200);
        var height = Math.Max(window.MinHeight, double.IsFinite(state.Height) ? state.Height : 760);

        window.Width = Math.Min(width, SystemParameters.VirtualScreenWidth);
        window.Height = Math.Min(height, SystemParameters.VirtualScreenHeight);

        if (double.IsFinite(state.Left) && double.IsFinite(state.Top) && IsVisibleOnScreen(state.Left, state.Top, window.Width, window.Height))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = state.Left;
            window.Top = state.Top;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (state.IsMaximized)
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    public void Save(Window window)
    {
        var state = _settingsService.Current.WindowState;
        state.IsMaximized = window.WindowState == WindowState.Maximized;

        var bounds = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top, window.Width, window.Height)
            : window.RestoreBounds;

        if (double.IsFinite(bounds.Left) && double.IsFinite(bounds.Top))
        {
            state.Left = bounds.Left;
            state.Top = bounds.Top;
        }

        if (double.IsFinite(bounds.Width) && bounds.Width > 0)
        {
            state.Width = bounds.Width;
        }

        if (double.IsFinite(bounds.Height) && bounds.Height > 0)
        {
            state.Height = bounds.Height;
        }
    }

    private static bool IsVisibleOnScreen(double left, double top, double width, double height)
    {
        var virtualRect = new Rect(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);

        var windowRect = new Rect(left, top, width, height);
        windowRect.Intersect(virtualRect);
        return !windowRect.IsEmpty && windowRect.Width >= 100 && windowRect.Height >= 100;
    }
}
