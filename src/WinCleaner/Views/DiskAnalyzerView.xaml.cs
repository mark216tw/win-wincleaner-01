using System.Windows.Controls;
using System.Windows.Input;
using Com.WinCleaner.Models;
using Com.WinCleaner.ViewModels;

namespace Com.WinCleaner.Views;

public partial class DiskAnalyzerView : UserControl
{
    public DiskAnalyzerView()
    {
        InitializeComponent();
    }

    private void ChildrenGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is DiskAnalyzerViewModel vm &&
            ChildrenGrid.SelectedItem is DiskTreeNode node &&
            node.IsDirectory)
        {
            vm.DrillDownCommand.Execute(node);
        }
    }
}
