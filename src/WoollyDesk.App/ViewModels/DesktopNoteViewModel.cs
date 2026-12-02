using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.Domain.Notes;

namespace WoollyDesk.App.ViewModels;

public sealed record PaperOption(NotePaper Paper, string Name, string Background, string Swatch);

public sealed partial class DesktopNoteViewModel : ObservableObject, IDisposable
{
    private readonly IDesktopNoteStore _store;
    private readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private DesktopNote? _saved;

    public IReadOnlyList<PaperOption> Papers { get; } =
    [
        new(NotePaper.Cream, "奶油黄", "#FFF5D8", "#EFC963"),
        new(NotePaper.Mint, "薄荷绿", "#E5F4EA", "#89C6A5"),
        new(NotePaper.Lilac, "丁香紫", "#F1EBFA", "#B9A1DA"),
        new(NotePaper.Peach, "蜜桃粉", "#FCEBEC", "#ECA4AB"),
    ];

    public bool CanEdit { get; }

    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    private NotePaper _paper;

    [ObservableProperty]
    private string _status = "自动保存到本机";

    [ObservableProperty]
    private bool _hasError;

    public DesktopNoteViewModel(IDesktopNoteStore store)
    {
        _store = store;
        try
        {
            _saved = _store.Load();
            if (_saved is not null)
            {
                Text = _saved.Text;
                Paper = _saved.Paper;
                Status = "已保存到本机";
            }
            CanEdit = true;
            _autosave.Tick += OnAutosave;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Error("读取失败，已停止编辑。请检查便签文件后重开。");
        }
    }

    partial void OnTextChanged(string value) => ScheduleSave();
    partial void OnPaperChanged(NotePaper value) => ScheduleSave();

    private void ScheduleSave()
    {
        if (!CanEdit)
        {
            return;
        }

        HasError = false;
        Status = "等待保存…";
        _autosave.Stop();
        _autosave.Start();
    }

    private void OnAutosave(object? sender, EventArgs e) => TrySave();

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Save() => TrySave();

    public bool TrySave()
    {
        _autosave.Stop();
        if (!CanEdit)
        {
            return true; // 加载失败时没有可提交的更改。
        }

        if (Text.Length > DesktopNote.MaxLength)
        {
            return Error($"未保存，请缩短至 {DesktopNote.MaxLength} 个字符以内。");
        }

        var current = new DesktopNote(Text, Paper);
        if (current != (_saved ?? DesktopNote.Empty))
        {
            try
            {
                if (!_store.Save(_saved, current))
                {
                    return Error("文件已有更改。请复制文字，重开便签后再编辑。");
                }
                _saved = current;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return Error("保存失败，请复制文字或重试。");
            }
        }

        HasError = false;
        Status = _saved is null ? "自动保存到本机" : "已保存到本机";
        return true;
    }

    private bool Error(string message)
    {
        HasError = true;
        Status = message;
        return false;
    }

    public void Dispose()
    {
        _autosave.Stop();
        _autosave.Tick -= OnAutosave;
    }
}
