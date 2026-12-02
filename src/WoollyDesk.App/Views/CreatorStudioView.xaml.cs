using System.IO;
using System.Windows;
using System.Windows.Controls;
using WoollyDesk.App.ViewModels;
using UserControl = System.Windows.Controls.UserControl;
using DragEventArgs = System.Windows.DragEventArgs;
using DragDropEffects = System.Windows.DragDropEffects;
using DataFormats = System.Windows.DataFormats;

namespace WoollyDesk.App.Views;

public partial class CreatorStudioView : UserControl
{
    public CreatorStudioView()
    {
        InitializeComponent();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasSupportedFiles(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!HasSupportedFiles(e) || DataContext is not CreatorStudioViewModel viewModel)
        {
            return;
        }

        var paths = ((string[])e.Data.GetData(DataFormats.FileDrop)!)
            .Where(path => Path.GetExtension(path) is ".png" or ".ico" or ".PNG" or ".ICO")
            .ToList();

        e.Handled = true;
        await viewModel.ImportDroppedAsync(paths);
    }

    private static bool HasSupportedFiles(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return false;
        }

        return e.Data.GetData(DataFormats.FileDrop) is string[] paths &&
               paths.Any(path => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".ico");
    }
}