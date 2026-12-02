using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Icons;

namespace WoollyDesk.App.ViewModels;

public sealed record DesktopIconSizeOption(int Pixels, string Name)
{
    public override string ToString() => Name;
}

/// <summary>设置页的全局桌面图标大小卡片。</summary>
public partial class DesktopIconSizeViewModel : ObservableObject
{
    private readonly DesktopIconSizeManager _manager;
    private readonly IDialogService _dialogs;

    [ObservableProperty]
    private DesktopIconSizeOption? _selectedOption;

    [ObservableProperty]
    private string _currentSizeText = "尚未读取";

    [ObservableProperty]
    private string _backupSizeText = "未记录";

    [ObservableProperty]
    private string _statusText = "首次应用会记录当前大小，之后可恢复。";

    [ObservableProperty]
    private bool _canRestore;

    [ObservableProperty]
    private bool _isBusy;

    public DesktopIconSizeViewModel(DesktopIconSizeManager manager, IDialogService dialogs)
    {
        _manager = manager;
        _dialogs = dialogs;
        EnsureOptions();
    }

    public ObservableCollection<DesktopIconSizeOption> Options { get; } = [];

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var state = await _manager.GetStateAsync(cancellationToken);
            ApplyState(state);
            StatusText = state.CanRestore
                ? $"可恢复到应用前的 {state.BackupSize}px。"
                : "首次应用会记录当前大小，之后可恢复。";
        }
        catch (Exception ex)
        {
            CurrentSizeText = "不可用";
            BackupSizeText = "未记录";
            CanRestore = false;
            StatusText = "当前系统无法读取桌面图标大小：" + ex.Message;
        }
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        if (IsBusy || SelectedOption is null)
        {
            return;
        }

        var size = SelectedOption.Pixels;
        var confirmed = _dialogs.Confirm(
            "调整桌面图标大小",
            $"将把整个 Windows 桌面的图标大小调整为 {size}px。\n\n" +
            "这是全局桌面视图设置，所有桌面图标会一起变化；" +
            "不会移动、删除或重命名文件夹，也不会修改 desktop.ini 或用户文件。\n\n" +
            "是否继续？");

        if (!confirmed)
        {
            return;
        }

        await RunAsync(
            "正在调整桌面图标大小…",
            () => _manager.ApplyAsync(size));
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        if (IsBusy || !CanRestore)
        {
            return;
        }

        var confirmed = _dialogs.Confirm(
            "恢复桌面图标大小",
            $"将把桌面图标大小恢复为应用前的 {BackupSizeText}。\n\n是否继续？");

        if (!confirmed)
        {
            return;
        }

        await RunAsync(
            "正在恢复桌面图标大小…",
            () => _manager.RestoreAsync());
    }

    private async Task RunAsync(string workingText, Func<Task<DesktopIconSizeResult>> action)
    {
        IsBusy = true;
        StatusText = workingText;

        try
        {
            var result = await action();
            StatusText = result.Message;

            if (result.CurrentSize is { } current)
            {
                CurrentSizeText = $"{current}px";
                SelectOption(current);
            }

            if (result.BackupSize is { } backup)
            {
                BackupSizeText = $"{backup}px";
                CanRestore = true;
            }
            else if (result.Succeeded)
            {
                BackupSizeText = "未记录";
                CanRestore = false;
            }

            if (!result.Succeeded)
            {
                _dialogs.ShowError("桌面图标大小", result.Message);
            }
        }
        catch (Exception ex)
        {
            StatusText = "操作失败：" + ex.Message;
            _dialogs.ShowError("桌面图标大小", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyState(DesktopIconSizeState state)
    {
        CurrentSizeText = $"{state.CurrentSize}px";
        BackupSizeText = state.BackupSize is { } backup ? $"{backup}px" : "未记录";
        CanRestore = state.CanRestore;
        SelectOption(state.CurrentSize);
    }

    private void SelectOption(int current)
    {
        var existing = Options.FirstOrDefault(option => option.Pixels == current);
        if (existing is null)
        {
            existing = new DesktopIconSizeOption(current, $"当前 {current}px");
            Options.Add(existing);
        }

        SelectedOption = existing;
    }

    public void EnsureOptions()
    {
        if (Options.Count > 0)
        {
            return;
        }

        foreach (var (pixels, name) in new[]
                 {
                     (32, "小 32px"),
                     (40, "较小 40px"),
                     (48, "中 48px"),
                     (56, "较大 56px"),
                     (64, "大 64px"),
                     (80, "大 80px"),
                     (96, "特大 96px"),
                     (128, "超大 128px"),
                     (160, "巨大 160px"),
                     (192, "巨大 192px"),
                     (256, "最大 256px"),
                 })
        {
            Options.Add(new DesktopIconSizeOption(pixels, name));
        }
    }
}