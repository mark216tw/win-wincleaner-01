using System.Windows.Controls;

namespace Com.WinCleaner.Views;

public partial class CleanerView : UserControl
{
    public CleanerView()
    {
        InitializeComponent();
    }

    public void FocusSearchBox()
    {
        SearchTextBox.Focus();
        SearchTextBox.SelectAll();
    }
}
