using System.Windows;
using WoollyDesk.App.Views;
using WoollyDesk.Domain.Ai;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace WoollyDesk.App.Services;

public interface IDialogService
{
    bool Confirm(string title, string message);

    void ShowInfo(string title, string message);

    void ShowError(string title, string message);

    IReadOnlySet<string> SelectAiFolders(string provider, IReadOnlyList<AiFolderInput> folders);

    string? PickZipFile(string title);

    string? PickImageFile(string title);

    IReadOnlyList<string> PickImageFiles(string title);

    string? PickSaveFile(string title, string filter, string defaultFileName);
}

public sealed class WpfDialogService : IDialogService
{
    public bool Confirm(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public void ShowInfo(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowError(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public IReadOnlySet<string> SelectAiFolders(string provider, IReadOnlyList<AiFolderInput> folders)
    {
        var dialog = new AiFolderConsentWindow(provider, folders)
        {
            Owner = System.Windows.Application.Current.MainWindow,
        };
        return dialog.ShowDialog() == true ? dialog.SelectedIds : new HashSet<string>(StringComparer.Ordinal);
    }

    public string? PickZipFile(string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "主题包 (*.zip)|*.zip",
            CheckFileExists = true,
            Multiselect = false,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickImageFile(string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public IReadOnlyList<string> PickImageFiles(string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "图标素材 (*.png;*.ico)|*.png;*.ico|PNG (*.png)|*.png|ICO (*.ico)|*.ico",
            CheckFileExists = true,
            Multiselect = true,
        };

        return dialog.ShowDialog() == true ? dialog.FileNames : [];
    }

    public string? PickSaveFile(string title, string filter, string defaultFileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = filter,
            FileName = defaultFileName,
            AddExtension = true,
            OverwritePrompt = true,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}