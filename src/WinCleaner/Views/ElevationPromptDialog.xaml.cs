using System.Windows;

namespace Com.WinCleaner.Views;

public partial class ElevationPromptDialog : Window
{
    public ElevationPromptDialog()
    {
        InitializeComponent();
    }

    public bool ShouldElevate { get; private set; }

    public bool DontAskAgain => DontAskAgainCheckBox.IsChecked == true;

    private void OnElevateClick(object sender, RoutedEventArgs e)
    {
        ShouldElevate = true;
        DialogResult = true;
        Close();
    }

    private void OnContinueClick(object sender, RoutedEventArgs e)
    {
        ShouldElevate = false;
        DialogResult = false;
        Close();
    }
}
