using TrigunAeroOS.Desktop.ViewModels;

namespace TrigunAeroOS.Desktop.Views;

/// <summary>Minimal engineering shell window. No logic lives in code-behind.</summary>
public partial class ShellWindow
{
    public ShellWindow(ShellViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
