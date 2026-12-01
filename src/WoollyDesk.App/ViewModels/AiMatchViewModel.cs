using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Application.Matching;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;

namespace WoollyDesk.App.ViewModels;

public partial class AiMatchViewModel : PageViewModel
{
    private readonly DesktopSession _session;
    private readonly AiMatchingService _matching;
    private readonly IAppSettingsRepository _settings;
    private readonly IDialogService _dialogs;
    private readonly NavigationService _navigation;

    [ObservableProperty]
    private string _providerStatus = "正在检查 AI 配置…";

    [ObservableProperty]
    private bool _isAiReady;

    [ObservableProperty]
    private string? _aiMessage;

    [ObservableProperty]
    private bool _hasAiMessage;

    [ObservableProperty]
    private bool _hasSuggestions;

    [ObservableProperty]
    private int _pendingCount;

    [ObservableProperty]
    private int _acceptedCount;

    [ObservableProperty]
    private bool _hasFolders;

    public AiMatchViewModel(
        DesktopSession session,
        AiMatchingService matching,
        IAppSettingsRepository settings,
        IDialogService dialogs,
        NavigationService navigation)
    {
        _session = session;
        _matching = matching;
        _settings = settings;
        _dialogs = dialogs;
        _navigation = navigation;
    }

    public override string Key => "ai";

    public override string Title => "AI 匹配";

    public override string Subtitle => "本地规则优先，AI 补充，最终由你确认";

    public override string NavGlyph => "智";

    public ObservableCollection<AiSuggestionRow> Suggestions { get; } = [];

    public IReadOnlyList<CategoryOption> Categories => CategoryOption.All;

    public override async Task ActivateAsync()
    {
        if (!_session.HasScanned)
        {
            await _session.ScanAsync();
        }

        HasFolders = _session.Folders.Any(static folder => folder.CanApply);
        await RefreshProviderAsync();
    }

    [RelayCommand]
    private async Task AnalyzeAsync()
    {
        if (!HasFolders && !_session.Folders.Any(static folder => folder.CanApply))
        {
            _dialogs.ShowInfo("AI 匹配", "当前没有可分析的文件夹。请先在桌面管理页扫描桌面。");
            return;
        }

        var availability = await _matching.GetAvailabilityAsync();
        if (availability.Enabled)
        {
            var consent = await _settings.GetAsync(AppSettingKeys.AiConsentGranted);
            if (!string.Equals(consent, "1", StringComparison.Ordinal))
            {
                var confirmed = _dialogs.Confirm(
                    "AI 隐私确认",
                    $"将向「{availability.ProviderName}」发送以下内容：\n" +
                    "  · 文件夹名称\n  · 10 个分类名称\n\n" +
                    "不会发送：绝对路径、文件内容、图片或任何用户文件。\n" +
                    "返回结果只作为建议，不会自动修改桌面。\n\n是否继续？");

                if (!confirmed)
                {
                    StatusText = "已取消智能匹配";
                    return;
                }

                await _settings.SetAsync(AppSettingKeys.AiConsentGranted, "1");
            }
        }

        await RunAsync("正在分析文件夹（本地规则 + AI）…", async () =>
        {
            var result = await Task.Run(() => _matching.AnalyzeAsync(_session.Folders));
            BuildRows(result);

            StatusText = result.AiAttempted
                ? "分析完成：本地规则 + AI 建议"
                : "分析完成：仅使用本地规则";

            await RefreshProviderAsync();
        });
    }

    [RelayCommand]
    private async Task AcceptAsync(AiSuggestionRow? row)
    {
        if (row?.SelectedCategory?.Id is not { } category)
        {
            _dialogs.ShowInfo("接受建议", "请先为该文件夹选择分类。");
            return;
        }

        await _session.SetCategoryAsync(row.FolderId, category);
        row.MarkAccepted();
        UpdateCounts();
        StatusText = $"已接受「{row.FolderName}」的分类建议";
    }

    [RelayCommand]
    private void Reject(AiSuggestionRow? row)
    {
        if (row is null)
        {
            return;
        }

        row.MarkRejected();
        UpdateCounts();
        StatusText = $"已忽略「{row.FolderName}」的建议";
    }

    [RelayCommand]
    private async Task AcceptAllAsync()
    {
        var rows = Suggestions
            .Where(static row => row.CanAccept && row.SelectedCategory?.Id is not null)
            .ToList();

        if (rows.Count == 0)
        {
            _dialogs.ShowInfo("全部接受", "没有待接受的建议。");
            return;
        }

        var confirmed = _dialogs.Confirm(
            "全部接受建议",
            $"将把 {rows.Count} 个文件夹的分类保存下来（不会立即修改桌面）。\n\n" +
            "之后可在桌面管理页应用图标。是否继续？");

        if (!confirmed)
        {
            return;
        }

        foreach (var row in rows)
        {
            await _session.SetCategoryAsync(row.FolderId, row.SelectedCategory!.Id!.Value);
            row.MarkAccepted();
        }

        UpdateCounts();
        StatusText = $"已接受 {rows.Count} 条建议，尚未应用到桌面";
    }

    [RelayCommand]
    private void GoSettings() => _navigation.Navigate("settings");

    [RelayCommand]
    private void GoDesktop() => _navigation.Navigate("desktop");

    private void BuildRows(MatchingResult result)
    {
        Suggestions.Clear();
        foreach (var suggestion in result.Suggestions
                     .OrderBy(static suggestion => suggestion.Category is null ? 1 : 0)
                     .ThenBy(static suggestion => suggestion.FolderName, StringComparer.CurrentCultureIgnoreCase))
        {
            Suggestions.Add(new AiSuggestionRow(suggestion));
        }

        AiMessage = result.AiMessage;
        HasAiMessage = !string.IsNullOrWhiteSpace(result.AiMessage);
        HasSuggestions = Suggestions.Count > 0;
        UpdateCounts();
    }

    private void UpdateCounts()
    {
        PendingCount = Suggestions.Count(static row => row.IsPending);
        AcceptedCount = Suggestions.Count(static row => row.IsAccepted);
        HasSuggestions = Suggestions.Count > 0;
    }

    private async Task RefreshProviderAsync()
    {
        var availability = await _matching.GetAvailabilityAsync();
        IsAiReady = availability.Ready;
        ProviderStatus = availability.Ready
            ? $"{availability.ProviderName} · 已启用"
            : availability.Message ?? "AI 未启用，仅使用本地规则。";
    }
}