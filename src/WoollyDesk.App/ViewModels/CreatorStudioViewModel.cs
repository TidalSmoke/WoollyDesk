using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Creator;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Creator;
using WoollyDesk.Domain.Folders;

namespace WoollyDesk.App.ViewModels;

/// <summary>创作工坊 P0：选择一个或多个素材，生成标准主题并安装到现有主题库。</summary>
public partial class CreatorStudioViewModel : PageViewModel
{
    private readonly CreatorStudioService _studio;
    private readonly IconPreviewService _icons;
    private readonly IDialogService _dialogs;
    private readonly DesktopSession _session;

    [ObservableProperty]
    private CreatorDraft? _draft;

    [ObservableProperty]
    private CreatorSlotViewModel? _selectedSlot;

    [ObservableProperty]
    private ImageSource? _originalPreview;

    [ObservableProperty]
    private ImageSource? _processedPreview;

    [ObservableProperty]
    private string _qualityHeader = "未选择分类";

    [ObservableProperty]
    private string _qualityIssuesText = "从左侧选择一个分类槽位查看质量报告。";

    [ObservableProperty]
    private bool _hasAsset;

    [ObservableProperty]
    private bool _hasDraft;

    [ObservableProperty]
    private int _previewSize = 128;

    [ObservableProperty]
    private string _themeId = "my-theme";

    [ObservableProperty]
    private string _themeName = "我的主题";

    [ObservableProperty]
    private string _themeAuthor = string.Empty;

    [ObservableProperty]
    private string _themeVersion = "1.0.0";

    [ObservableProperty]
    private string _themeDescription = string.Empty;

    [ObservableProperty]
    private string _seasonalTagsText = string.Empty;

    [ObservableProperty]
    private string _holidayTagsText = string.Empty;

    [ObservableProperty]
    private string _lastPackagePath = string.Empty;

    public CreatorStudioViewModel(
        CreatorStudioService studio,
        IconPreviewService icons,
        IDialogService dialogs,
        DesktopSession session)
    {
        _studio = studio;
        _icons = icons;
        _dialogs = dialogs;
        _session = session;

        var index = 1;
        foreach (var category in CategoryCatalog.All)
        {
            Slots.Add(new CreatorSlotViewModel(category.Id, index.ToString("00", CultureInfo.InvariantCulture), icons));
            index++;
        }

        SelectedSlot = Slots[0];
    }

    public override string Key => "creator";

    public override string Title => "创作工坊";

    public override string Subtitle => "导入图片，生成七尺寸 ICO、预览和可安装主题包";

    public override string NavGlyph => "创";

    public ObservableCollection<CreatorSlotViewModel> Slots { get; } = [];

    public ObservableCollection<CreatorDraftSummary> RecentDrafts { get; } = [];

    public IReadOnlyList<int> PreviewSizes { get; } = [16, 32, 48, 64, 128, 256];

    public bool CanExport => Draft?.HasAnyCategory == true;

    public override async Task ActivateAsync()
    {
        if (Draft is null)
        {
            var recent = await _studio.ListDraftsAsync();
            if (recent.Count > 0)
            {
                Draft = await _studio.LoadDraftAsync(recent[0].DraftId);
                if (Draft is not null)
                {
                    LoadMetadata(Draft);
                }
            }

            if (Draft is null)
            {
                await NewDraftCoreAsync();
            }
        }

        await RefreshDraftsAsync();
        RefreshSlots();
    }

    [RelayCommand]
    private Task NewDraftAsync() =>
        RunAsync("正在创建草稿…", NewDraftCoreAsync);

    [RelayCommand]
    private Task ImportFilesAsync() =>
        RunAsync("正在导入素材…", async () =>
        {
            var paths = _dialogs.PickImageFiles("选择 PNG 或 ICO 素材");
            if (paths.Count == 0)
            {
                return;
            }

            await ImportPathsCoreAsync(paths, recommendCategory: true);
        });

    [RelayCommand]
    private Task ImportToSelectedAsync() =>
        RunAsync("正在导入素材…", async () =>
        {
            if (SelectedSlot is null)
            {
                _dialogs.ShowError("导入素材", "请先选择一个分类槽位。");
                return;
            }

            var path = _dialogs.PickImageFile("选择 PNG 或 ICO 素材");
            if (path is null)
            {
                return;
            }

            await ImportPathToCategoryAsync(path, SelectedSlot.Category);
        });

    [RelayCommand]
    private Task RemoveSelectedAsync() =>
        RunAsync("正在移除分类素材…", async () =>
        {
            if (Draft is null || SelectedSlot?.Asset is null)
            {
                return;
            }

            if (!_dialogs.Confirm(
                    "移除分类素材",
                    $"将从草稿中移除「{SelectedSlot.DisplayName}」的素材；不会删除原始图片或已安装主题。是否继续？"))
            {
                return;
            }

            var result = await _studio.RemoveAssetAsync(Draft, SelectedSlot.Category);
            if (!result.Success)
            {
                _dialogs.ShowError("移除素材", result.Error ?? "移除失败。");
                return;
            }

            LastPackagePath = string.Empty;
            RefreshSlots();
            StatusText = "已移除分类素材。";
        });

    [RelayCommand]
    private Task SaveDraftAsync() =>
        RunAsync("正在保存草稿…", async () =>
        {
            if (!SyncMetadata(out var error))
            {
                _dialogs.ShowError("保存草稿", error ?? "主题信息无效。");
                return;
            }

            await _studio.SaveDraftAsync(Draft!);
            await RefreshDraftsAsync();
            StatusText = "草稿已保存。";
        });

    [RelayCommand]
    private Task ExportAsync() =>
        RunAsync("正在生成主题包…", async () =>
        {
            if (!SyncMetadata(out var error))
            {
                _dialogs.ShowError("导出主题", error ?? "主题信息无效。");
                return;
            }

            if (Draft?.HasAnyCategory != true)
            {
                _dialogs.ShowError("导出主题", "请至少导入一个分类素材。");
                return;
            }

            var path = _dialogs.PickSaveFile(
                "导出主题包",
                "主题包 (*.zip)|*.zip",
                SafeFileName(Draft.Name) + ".zip");
            if (path is null)
            {
                return;
            }

            await _studio.SaveDraftAsync(Draft!);
            var result = await _studio.ExportAsync(Draft!, path);
            if (!result.Success)
            {
                _dialogs.ShowError("导出失败", result.Error ?? "主题包生成失败。");
                return;
            }

            LastPackagePath = result.ZipPath ?? path;
            StatusText = "主题包已导出：" + Path.GetFileName(LastPackagePath);
            var warning = result.Warnings.Count > 0
                ? "\n\n提示：\n" + string.Join(Environment.NewLine, result.Warnings)
                : string.Empty;
            _dialogs.ShowInfo("导出成功", "主题包已生成，可通过主题中心导入。" + warning);
        });

    [RelayCommand]
    private Task InstallAsync() =>
        RunAsync("正在安装主题…", async () =>
        {
            if (string.IsNullOrWhiteSpace(LastPackagePath) || !File.Exists(LastPackagePath))
            {
                _dialogs.ShowInfo("安装主题", "请先导出主题 ZIP，再安装到主题库。");
                return;
            }

            if (!_dialogs.Confirm(
                    "安装到主题库",
                    "将把导出的主题包安装到 WoollyDesk 主题库。\n\n" +
                    "安装只复制主题资源，不会修改桌面或已应用图标。是否继续？"))
            {
                return;
            }

            var result = await _studio.InstallAsync(LastPackagePath);
            if (!result.Success || result.Theme is null)
            {
                _dialogs.ShowError("安装失败", result.Error ?? "主题包未通过安全校验。");
                return;
            }

            await _session.RefreshThemesAsync();
            await RefreshDraftsAsync();
            StatusText = $"已安装主题「{result.Theme.Name}」v{result.Theme.Version}";
            _dialogs.ShowInfo(
                "安装成功",
                $"主题「{result.Theme.Name}」v{result.Theme.Version} 已进入主题库。\n" +
                "可到主题中心切换，再到桌面管理页应用图标。");
        });

    [RelayCommand]
    private Task ExportSelectedIconAsync()
    {
        if (SelectedSlot?.IcoPath is null || !File.Exists(SelectedSlot.IcoPath))
        {
            _dialogs.ShowInfo("导出 ICO", "当前分类还没有生成图标。");
            return Task.CompletedTask;
        }

        var path = _dialogs.PickSaveFile(
            "导出单图标",
            "图标文件 (*.ico)|*.ico",
            SelectedSlot.IconFileName);
        if (path is null)
        {
            return Task.CompletedTask;
        }

        try
        {
            File.Copy(SelectedSlot.IcoPath, path, overwrite: true);
            StatusText = "单图标已导出：" + Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("导出 ICO", ex.Message);
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task LoadDraftAsync(CreatorDraftSummary? summary) =>
        RunAsync("正在载入草稿…", async () =>
        {
            if (summary is null)
            {
                return;
            }

            var draft = await _studio.LoadDraftAsync(summary.DraftId);
            if (draft is null)
            {
                _dialogs.ShowError("载入草稿", "草稿不存在或已损坏。");
                return;
            }

            Draft = draft;
            LoadMetadata(draft);
            RefreshSlots();
            StatusText = "已载入草稿：" + draft.Name;
        });

    partial void OnDraftChanged(CreatorDraft? value)
    {
        HasDraft = value is not null;
    }

    partial void OnSelectedSlotChanged(CreatorSlotViewModel? value)
    {
        RefreshSelectedPreview();
    }

    partial void OnPreviewSizeChanged(int value)
    {
        RefreshSelectedPreview();
    }

    public async Task ImportDroppedAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        await RunAsync("正在导入拖入的素材…", () => ImportPathsCoreAsync(paths, recommendCategory: true));
    }

    private async Task NewDraftCoreAsync()
    {
        Draft = await _studio.CreateDraftAsync("我的主题");
        LastPackagePath = string.Empty;
        LoadMetadata(Draft);
        RefreshSlots();
        await RefreshDraftsAsync();
        StatusText = "已创建新草稿。";
    }

    private async Task ImportPathsCoreAsync(IReadOnlyList<string> paths, bool recommendCategory)
    {
        if (Draft is null)
        {
            return;
        }

        var imported = 0;
        var errors = new List<string>();

        foreach (var path in paths)
        {
            var category = recommendCategory
                ? _studio.RecommendCategory(path).Category
                : SelectedSlot?.Category;

            if (category is null)
            {
                errors.Add($"{Path.GetFileName(path)}：无法可靠识别分类，请先选择槽位后使用「导入到所选分类」。");
                continue;
            }

            var success = await ImportPathToCategoryAsync(path, category.Value, errors);
            if (success)
            {
                imported++;
            }
        }

        RefreshSlots();
        await RefreshDraftsAsync();
        StatusText = $"已导入 {imported} 个素材。";

        if (errors.Count > 0)
        {
            _dialogs.ShowError("部分素材未导入", string.Join(Environment.NewLine, errors.Take(8)));
        }
    }

    private async Task<bool> ImportPathToCategoryAsync(
        string path,
        CategoryId category,
        List<string>? errors = null)
    {
        if (Draft is null)
        {
            return false;
        }

        var key = CategoryCatalog.ToKey(category);
        if (Draft.Categories.ContainsKey(key) &&
            !_dialogs.Confirm(
                "替换分类素材",
                $"「{CategoryCatalog.DisplayNameOf(category)}」已有素材，是否替换？原始素材不会被删除。"))
        {
            return false;
        }

        var result = await _studio.ImportAssetAsync(Draft, category, path);
        if (!result.Success)
        {
            if (errors is null)
            {
                _dialogs.ShowError("导入失败", result.Error ?? "素材未通过检查。");
            }
            else
            {
                errors.Add($"{Path.GetFileName(path)}：{result.Error}");
            }

            return false;
        }

        LastPackagePath = string.Empty;
        RefreshSlots();
        SelectedSlot = Slots.First(slot => slot.Category == category);
        StatusText = $"已导入「{CategoryCatalog.DisplayNameOf(category)}」素材。";
        return true;
    }

    private void RefreshSlots()
    {
        if (Draft is null)
        {
            return;
        }

        foreach (var slot in Slots)
        {
            if (!Draft.Categories.TryGetValue(slot.Key, out var asset))
            {
                slot.Apply(null, null, null);
                continue;
            }

            string? icoPath = null;
            string? pngPath = null;
            try
            {
                icoPath = _studio.ResolveDraftPath(Draft, asset.IcoRelativePath);
                pngPath = _studio.ResolveDraftPath(Draft, asset.ProcessedPngRelativePath);
            }
            catch (Exception)
            {
                // 草稿损坏时槽位显示为空，不影响其他分类。
            }

            slot.Apply(asset, icoPath, pngPath);
        }

        OnPropertyChanged(nameof(CanExport));
        RefreshSelectedPreview();
    }

    private void RefreshSelectedPreview()
    {
        if (SelectedSlot is null || Draft is null || SelectedSlot.Asset is null)
        {
            OriginalPreview = null;
            ProcessedPreview = null;
            HasAsset = false;
            QualityHeader = "未选择分类";
            QualityIssuesText = "从左侧选择一个分类槽位查看质量报告。";
            return;
        }

        var asset = SelectedSlot.Asset;
        HasAsset = true;

        try
        {
            var source = _studio.ResolveDraftPath(Draft, asset.SourceRelativePath);
            OriginalPreview = _icons.Load(source, PreviewSize);
            ProcessedPreview = _icons.Load(SelectedSlot.IcoPath, PreviewSize);
        }
        catch (Exception)
        {
            OriginalPreview = null;
            ProcessedPreview = null;
        }

        var issues = asset.Quality.Issues;
        QualityHeader = issues.Count == 0
            ? "质量良好"
            : $"{issues.Count} 项检测提示";
        QualityIssuesText = issues.Count == 0
            ? "未发现明显问题。标准化仍会使用保守策略。"
            : string.Join(
                Environment.NewLine,
                issues.Select(issue => $"[{issue.Severity}] {issue.Message}"));
    }

    private bool SyncMetadata(out string? error)
    {
        error = null;
        if (Draft is null)
        {
            error = "草稿未创建。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(ThemeName))
        {
            error = "主题名称不能为空。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(ThemeId))
        {
            error = "主题 ID 不能为空。";
            return false;
        }

        Draft.ThemeId = ThemeId.Trim();
        Draft.Name = ThemeName.Trim();
        Draft.Author = ThemeAuthor.Trim();
        Draft.Version = ThemeVersion.Trim();
        Draft.Description = ThemeDescription.Trim();
        Draft.SeasonalTags = SplitTags(SeasonalTagsText);
        Draft.HolidayTags = SplitTags(HolidayTagsText);
        return true;
    }

    private void LoadMetadata(CreatorDraft draft)
    {
        ThemeId = draft.ThemeId;
        ThemeName = draft.Name;
        ThemeAuthor = draft.Author ?? string.Empty;
        ThemeVersion = draft.Version;
        ThemeDescription = draft.Description ?? string.Empty;
        SeasonalTagsText = string.Join(", ", draft.SeasonalTags);
        HolidayTagsText = string.Join(", ", draft.HolidayTags);
    }

    private async Task RefreshDraftsAsync()
    {
        var drafts = await _studio.ListDraftsAsync();
        RecentDrafts.Clear();
        foreach (var draft in drafts.Take(8))
        {
            RecentDrafts.Add(draft);
        }
    }

    private static List<string> SplitTags(string value) =>
        value.Split([',', '，', '、'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static tag => tag.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(16)
            .ToList();

    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(value.Select(ch => invalid.Contains(ch) ? '-' : ch).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "theme" : safe;
    }
}