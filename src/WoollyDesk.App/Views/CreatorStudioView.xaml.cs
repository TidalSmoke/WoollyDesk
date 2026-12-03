using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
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
        DataContextChanged += OnDataContextChanged;
    }

    private CreatorStudioViewModel? _viewModel;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = e.NewValue as CreatorStudioViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CreatorStudioViewModel.BrushBaseImage) || _viewModel is null)
        {
            return;
        }

        var mask = _viewModel.BrushMaskBytes;
        Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded,
            () => BrushPad.LoadMask(mask));
    }

    private void OnBrushMaskChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PendingBrushMask = BrushPad.GetMask();
        }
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