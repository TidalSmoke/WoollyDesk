using System.ComponentModel;
using System.Windows;
using WoollyDesk.App.ViewModels;
using WoollyDesk.Domain.Notes;

namespace WoollyDesk.App.Views;

public partial class DesktopNoteWindow : Window
{
    private readonly DesktopNoteViewModel _note;

    public DesktopNoteWindow(IDesktopNoteStore store)
    {
        InitializeComponent();
        _note = new DesktopNoteViewModel(store);
        DataContext = _note;

        var app = System.Windows.Application.Current;
        var main = app.MainWindow;
        main.Closing += OnMainClosing;
        app.SessionEnding += OnSessionEnding;
        Closed += (_, _) =>
        {
            main.Closing -= OnMainClosing;
            app.SessionEnding -= OnSessionEnding;
            _note.Dispose();
        };
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e) => _note.TrySave();

    private void OnMainClosing(object? sender, CancelEventArgs e)
    {
        // 主窗口隐藏到托盘时保留便签。真正退出前先处理未保存的文字。
        if (!e.Cancel)
        {
            Close();
            e.Cancel = IsVisible;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && !_note.TrySave())
        {
            Activate();
            e.Cancel = System.Windows.MessageBox.Show(
                this, _note.Status + "\n\n要放弃未保存的更改并关闭便签吗？",
                "便签尚未保存", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                != MessageBoxResult.Yes;
        }
    }
}
