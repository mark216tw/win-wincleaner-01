using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Com.WinCleaner.Services.Interfaces;
using Com.WinCleaner.ViewModels;

namespace Com.WinCleaner.Views;

public partial class MainWindow : Window
{
    private readonly IWindowStateService _windowStateService;
    private readonly MainViewModel _viewModel;

    public MainWindow(
        MainViewModel viewModel,
        IWindowStateService windowStateService)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _windowStateService = windowStateService;
        _windowStateService.Restore(this);
        PreviewKeyDown += MainWindow_PreviewKeyDown;
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5)
        {
            _viewModel.ExecuteRefreshShortcut();
            e.Handled = true;
        }
        else if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            var cleanerView = FindDescendant<CleanerView>(this);
            if (cleanerView is not null)
            {
                cleanerView.FocusSearchBox();
                e.Handled = true;
            }
        }
        else if (e.Key == Key.System && e.SystemKey == Key.Left)
        {
            _viewModel.ExecuteBackShortcut();
            e.Handled = true;
        }
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            var nested = FindDescendant<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _windowStateService.Save(this);
        base.OnClosing(e);
    }
}
