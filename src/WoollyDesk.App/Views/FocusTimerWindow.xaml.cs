using System.Windows;
using WoollyDesk.App.ViewModels;

namespace WoollyDesk.App.Views;

public partial class FocusTimerWindow : Window
{
    public FocusTimerWindow()
    {
        InitializeComponent();
        var viewModel = new FocusTimerViewModel();
        DataContext = viewModel;
        Closed += (_, _) => viewModel.Dispose();
    }
}
