using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Creator;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Creator;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Themes;

namespace WoollyDesk.App.ViewModels;

/// <summary>创作工坊 P0：选择一个或多个素材，生成标准主题并安装到现有主题库。</summary>
public partial class CreatorStudioViewModel : PageViewModel
{
    private static readonly HashSet<string> MetadataPropertyNames =
    [
        nameof(ThemeId), nameof(ThemeName), nameof(ThemeAuthor), nameof(ThemeVersion),
        nameof(ThemeDescription), nameof(SeasonalTagsText), nameof(HolidayTagsText),
    ];

    private readonly CreatorStudioService _studio;
    private readonly PersonalIconLibraryService _library;
    private readonly ICustomCategoryStore _customCategories;
    private readonly IconPreviewService _icons;
    private readonly IDialogService _dialogs;
    private readonly DesktopSession _session;
    private readonly DispatcherTimer _autosave;
    private readonly Stack<CreatorDraft> _undo = [];
    private readonly Stack<CreatorDraft> _redo = [];

    private bool _suppressAutosave;
    private CreatorDraft? _historyBefore;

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

    [ObservableProperty]
    private string _paddingPercentText = "8";

    [ObservableProperty]
    private string _scalePercentText = "100";

    [ObservableProperty]
    private string _offsetXText = "0";

    [ObservableProperty]
    private string _offsetYText = "0";

    [ObservableProperty]
    private string _edgeStrengthText = "25";

    [ObservableProperty]
    private bool _isBatchImporting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BatchSummaryText))]
    private int _batchProgress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BatchSummaryText))]
    private int _batchTotal;

    [ObservableProperty]
    private InstalledTheme? _selectedInstalledTheme;

    [ObservableProperty]
    private bool _isBrushActive;

    [ObservableProperty]
    private ImageSource? _brushBaseImage;

    [ObservableProperty]
    private double _brushSize = 64;

    [ObservableProperty]
    private double _brushSoftness = 60;

    [ObservableProperty]
    private bool _isEraseBrush = true;

    [ObservableProperty]
    private string _brushHint = "选择分类并导入素材后，可启用手动画笔。";

    [ObservableProperty]
    private PersonalIconEntry? _selectedLibraryIcon;

    [ObservableProperty]
    private ImageSource? _libraryPreview;

    [ObservableProperty]
    private string _newCategoryName = string.Empty;

    [ObservableProperty]
    private string _newCategoryKey = string.Empty;

    [ObservableProperty]
    private string _newCategoryKeywords = string.Empty;

    [ObservableProperty]
    private CategoryDefinition? _selectedCustomCategory;

    public byte[]? BrushMaskBytes { get; set; }

    public byte[]? PendingBrushMask { get; set; }

    public CreatorStudioViewModel(
        CreatorStudioService studio,
        PersonalIconLibraryService library,
        ICustomCategoryStore customCategories,
        IconPreviewService icons,
        IDialogService dialogs,
        DesktopSession session)
    {
        _studio = studio;
        _library = library;
        _customCategories = customCategories;
        _icons = icons;
        _dialogs = dialogs;
        _session = session;

        _autosave = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(700),
        };
        _autosave.Tick += OnAutosaveTick;
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is { } name && MetadataPropertyNames.Contains(name))
            {
                ScheduleAutosave();
            }
        };

        RebuildSlots();
        SelectedSlot = Slots[0];
    }

    public override string Key => "creator";

    public override string Title => "创作工坊";

    public override string Subtitle => "导入图片，生成七尺寸 ICO、预览和可安装主题包";

    public override string NavGlyph => "创";

    public ObservableCollection<CreatorSlotViewModel> Slots { get; } = [];

    public ObservableCollection<CreatorDraftSummary> RecentDrafts { get; } = [];

    public ObservableCollection<InstalledTheme> InstalledThemes { get; } = [];

    public ObservableCollection<PersonalIconEntry> LibraryIcons { get; } = [];

    public ObservableCollection<CategoryDefinition> CustomCategories { get; } = [];

    public IReadOnlyList<int> PreviewSizes { get; } = [16, 32, 48, 64, 128, 256];

    public bool IsRestoreBrush => !IsEraseBrush;

    public string BrushModeText => IsEraseBrush ? "擦除" : "恢复";

    public bool CanExport => Draft?.HasAnyCategory == true;

    public string BatchSummaryText => $"{BatchProgress} / {BatchTotal}";

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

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
        RefreshInstalledThemes();
        RefreshCustomCategories();
        await RefreshLibraryAsync();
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

            BeginHistory();
            var success = await ImportPathToCategoryAsync(path, SelectedSlot.Category);
            if (success)
            {
                CommitHistory();
            }
            else
            {
                CancelHistory();
            }
        });

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private Task UndoAsync() => RestoreHistoryAsync(_undo, _redo, "已撤销上一步。");

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private Task RedoAsync() => RestoreHistoryAsync(_redo, _undo, "已重做。");

    [RelayCommand]
    private Task ApplyEditAsync() =>
        RunAsync("正在重新处理素材…", async () =>
        {
            if (Draft is null || SelectedSlot?.Asset is null)
            {
                _dialogs.ShowInfo("重新处理", "请先选择一个已有素材的分类。");
                return;
            }

            if (!TryBuildEditOptions(out var normalization, out var edgeCleanup, out var error))
            {
                _dialogs.ShowError("处理参数", error ?? "参数无效。");
                return;
            }

            BeginHistory();
            var result = await _studio.ReprocessAssetAsync(
                Draft,
                SelectedSlot.Category,
                normalization,
                edgeCleanup);
            if (!result.Success)
            {
                CancelHistory();
                _dialogs.ShowError("重新处理失败", result.Error ?? "素材处理失败。");
                return;
            }

            CommitHistory();
            ExitBrush();
            RefreshSlots();
            LoadEditOptions(result.Asset);
            StatusText = "素材已重新处理，原始文件未被修改。";
        });

    [RelayCommand]
    private Task ResetEditAsync()
    {
        PaddingPercentText = "8";
        ScalePercentText = "100";
        OffsetXText = "0";
        OffsetYText = "0";
        EdgeStrengthText = "25";
        return ApplyEditAsync();
    }

    [RelayCommand]
    private Task EnterBrushAsync() =>
        RunAsync("正在准备手绘画笔…", async () =>
        {
            if (Draft is null || SelectedSlot?.Asset is null)
            {
                _dialogs.ShowInfo("手绘画笔", "请先选择一个已有素材的分类。");
                return;
            }

            var result = await _studio.BeginBrushAsync(Draft, SelectedSlot.Category);
            if (!result.Success || result.BasePngPath is null || result.Mask is null)
            {
                _dialogs.ShowError("手绘画笔", result.Error ?? "无法初始化画笔。");
                return;
            }

            BrushBaseImage = _icons.Load(result.BasePngPath, 512);
            BrushMaskBytes = result.Mask;
            PendingBrushMask = result.Mask;
            IsBrushActive = true;
            BrushHint = "在画布上拖动：擦除模式移出像素，恢复模式从底图取回。只修改草稿。";
            StatusText = "手绘画笔已就绪，松开鼠标后可应用画笔。";
        });

    [RelayCommand]
    private Task ApplyBrushAsync() =>
        RunAsync("正在应用手绘画笔…", async () =>
        {
            if (Draft is null || SelectedSlot?.Asset is null)
            {
                _dialogs.ShowInfo("手绘画笔", "请先选择一个已有素材的分类。");
                return;
            }

            if (!IsBrushActive || PendingBrushMask is null)
            {
                _dialogs.ShowInfo("手绘画笔", "请先点击「启用手绘画笔」并在画布上涂抹。");
                return;
            }

            BeginHistory();
            var result = await _studio.ApplyBrushAsync(
                Draft,
                SelectedSlot.Category,
                PendingBrushMask,
                CreatorStudioService.BrushCanvasSize,
                CreatorStudioService.BrushCanvasSize);
            if (!result.Success || result.Asset is null)
            {
                CancelHistory();
                _dialogs.ShowError("应用画笔失败", result.Error ?? "无法应用画笔。");
                return;
            }

            CommitHistory();
            BrushMaskBytes = PendingBrushMask;
            RefreshSlots();
            BrushHint = "画笔已应用。可继续涂抹并再次应用，或使用撤销恢复上一版。";
            StatusText = "画笔结果已生成，原始素材未被修改。";
        });

    [RelayCommand]
    private void ExitBrush()
    {
        IsBrushActive = false;
        BrushBaseImage = null;
        BrushMaskBytes = null;
        PendingBrushMask = null;
        BrushHint = "手绘画笔已关闭。";
        RefreshSelectedPreview();
    }

    [RelayCommand]
    private Task SaveToLibraryAsync() =>
        RunAsync("正在收藏到个人图标库…", async () =>
        {
            if (Draft is null || SelectedSlot?.Asset is null)
            {
                _dialogs.ShowInfo("个人图标库", "请先选择一个已有素材的分类。");
                return;
            }

            var suggested = $"{Draft.Name} · {SelectedSlot.DisplayName}";
            if (suggested.Length > 40)
            {
                suggested = suggested[..40];
            }

            var result = await _library.SaveCurrentAsync(Draft, SelectedSlot.Category, suggested);
            if (!result.Success)
            {
                _dialogs.ShowError("收藏图标", result.Error ?? "收藏失败。");
                return;
            }

            await RefreshLibraryAsync();
            SelectedLibraryIcon = LibraryIcons.FirstOrDefault(
                entry => string.Equals(entry.IconId, result.Entry?.IconId, StringComparison.OrdinalIgnoreCase));
            StatusText = "已收藏到个人图标库。";
        });

    [RelayCommand]
    private Task UseLibraryIconAsync() =>
        RunAsync("正在从图标库导入…", async () =>
        {
            if (Draft is null || SelectedSlot is null)
            {
                _dialogs.ShowInfo("个人图标库", "请先选择一个分类槽位。");
                return;
            }

            if (SelectedLibraryIcon is null)
            {
                _dialogs.ShowInfo("个人图标库", "请选择一个图标库条目。");
                return;
            }

            var key = CategoryCatalog.ToKey(SelectedSlot.Category);
            if (Draft.Categories.ContainsKey(key) &&
                !_dialogs.Confirm(
                    "替换分类素材",
                    $"「{SelectedSlot.DisplayName}」已有素材，是否用图标库条目替换？原始素材不会被删除。"))
            {
                return;
            }

            BeginHistory();
            var result = await _library.ImportAsync(Draft, SelectedSlot.Category, SelectedLibraryIcon);
            if (!result.Success)
            {
                CancelHistory();
                _dialogs.ShowError("导入图标库", result.Error ?? "导入失败。");
                return;
            }

            CommitHistory();
            RefreshSlots();
            StatusText = $"已从图标库导入「{SelectedLibraryIcon.Name}」。";
        });

    [RelayCommand]
    private Task RemoveLibraryIconAsync() =>
        RunAsync("正在移除图标库条目…", async () =>
        {
            if (SelectedLibraryIcon is null)
            {
                _dialogs.ShowInfo("个人图标库", "请选择一个图标库条目。");
                return;
            }

            if (!_dialogs.Confirm(
                    "移除图标库条目",
                    $"将从个人图标库移除「{SelectedLibraryIcon.Name}」。\n" +
                    "资源会移动到应用归档目录，不删除草稿、主题或原始图片。是否继续？"))
            {
                return;
            }

            var result = await _library.RemoveAsync(SelectedLibraryIcon);
            if (!result.Success)
            {
                _dialogs.ShowError("移除图标库", result.Error ?? "移除失败。");
                return;
            }

            await RefreshLibraryAsync();
            StatusText = "图标库条目已移入应用归档。";
        });

    [RelayCommand]
    private Task AddCustomCategoryAsync() =>
        RunAsync("正在添加自定义分类…", async () =>
        {
            var name = NewCategoryName.Trim();
            if (name.Length == 0 || name.Length > 40)
            {
                _dialogs.ShowError("自定义分类", "分类名称必须为 1–40 个字符。");
                return;
            }

            if (CategoryCatalog.CustomCount >= CategoryCatalog.MaxCustomCount)
            {
                _dialogs.ShowError("自定义分类", $"最多支持 {CategoryCatalog.MaxCustomCount} 个自定义分类。");
                return;
            }

            var key = NewCategoryKey.Trim().ToLowerInvariant();
            if (key.Length == 0)
            {
                key = "custom-" + Guid.NewGuid().ToString("N")[..8];
            }

            if (!CategoryCatalog.IsValidCustomKey(key))
            {
                _dialogs.ShowError("自定义分类", "分类 key 只能使用小写字母、数字、点、下划线和连字符，最多 32 位。");
                return;
            }

            if (CategoryCatalog.All.Any(definition =>
                    string.Equals(definition.Key, key, StringComparison.OrdinalIgnoreCase)))
            {
                _dialogs.ShowError("自定义分类", "该分类 key 已被内置或自定义分类使用。");
                return;
            }

            var keywords = NewCategoryKeywords
                .Split([',', '，', '、'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(32)
                .ToList();

            var definitions = CategoryCatalog.All
                .Where(static definition => !definition.IsBuiltIn)
                .Select(static definition => new CustomCategoryDefinition(
                    definition.Key,
                    definition.DisplayName,
                    definition.Keywords))
                .Append(new CustomCategoryDefinition(key, name, keywords))
                .ToList();

            await SaveCustomCategoriesAsync(definitions);
            RebuildSlots();
            StatusText = $"已添加自定义分类「{name}」。";
        });

    [RelayCommand]
    private Task RemoveCustomCategoryAsync() =>
        RunAsync("正在移除自定义分类…", async () =>
        {
            var selected = SelectedCustomCategory;
            if (selected is null || selected.IsBuiltIn)
            {
                _dialogs.ShowInfo("自定义分类", "请选择要移除的自定义分类。");
                return;
            }

            if (Draft?.Categories.ContainsKey(selected.Key) == true)
            {
                _dialogs.ShowError("自定义分类", "当前草稿仍包含该分类素材，请先移除对应素材。");
                return;
            }

            if (!_dialogs.Confirm(
                    "移除自定义分类",
                    $"将移除分类「{selected.DisplayName}」。\n" +
                    "已有桌面分类映射不会被删除，但会显示为待匹配；已安装主题文件不会被修改。是否继续？"))
            {
                return;
            }

            var definitions = CategoryCatalog.All
                .Where(definition => !definition.IsBuiltIn &&
                                     !string.Equals(definition.Key, selected.Key, StringComparison.OrdinalIgnoreCase))
                .Select(static definition => new CustomCategoryDefinition(
                    definition.Key,
                    definition.DisplayName,
                    definition.Keywords))
                .ToList();

            await SaveCustomCategoriesAsync(definitions);
            RebuildSlots();
            StatusText = $"已移除自定义分类「{selected.DisplayName}」。";
        });

    [RelayCommand]
    private Task EditInstalledThemeAsync() =>
        RunAsync("正在从已安装主题创建草稿…", async () =>
        {
            var theme = SelectedInstalledTheme;
            if (theme is null)
            {
                _dialogs.ShowInfo("编辑已有主题", "请选择要编辑的已安装主题。");
                return;
            }

            if (!_dialogs.Confirm(
                    "编辑已有主题",
                    $"将从「{theme.Name}」复制一份创作草稿，并另存为新主题。\n" +
                    "不会覆盖原主题版本，也不会修改桌面。是否继续？"))
            {
                return;
            }

            Draft = await _studio.CreateDraftFromThemeAsync(theme);
            ClearHistory();
            LoadMetadata(Draft);
            RefreshSlots();
            RefreshInstalledThemes();
            await RefreshDraftsAsync();
            StatusText = $"已从「{theme.Name}」创建创作草稿。";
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

            BeginHistory();
            var result = await _studio.RemoveAssetAsync(Draft, SelectedSlot.Category);
            if (!result.Success)
            {
                CancelHistory();
                _dialogs.ShowError("移除素材", result.Error ?? "移除失败。");
                return;
            }

            CommitHistory();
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
            RefreshInstalledThemes();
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
            ClearHistory();
            LoadMetadata(draft);
            RefreshSlots();
            StatusText = "已载入草稿：" + draft.Name;
        });

    partial void OnDraftChanged(CreatorDraft? value)
    {
        _autosave.Stop();
        IsBrushActive = false;
        BrushBaseImage = null;
        BrushMaskBytes = null;
        PendingBrushMask = null;
        HasDraft = value is not null;
    }

    partial void OnSelectedSlotChanged(CreatorSlotViewModel? value)
    {
        if (IsBrushActive)
        {
            ExitBrush();
        }

        LoadEditOptions(value?.Asset);
        RefreshSelectedPreview();
    }

    partial void OnPreviewSizeChanged(int value)
    {
        RefreshSelectedPreview();
    }

    partial void OnSelectedLibraryIconChanged(PersonalIconEntry? value)
    {
        if (value is null)
        {
            LibraryPreview = null;
            return;
        }

        try
        {
            LibraryPreview = _icons.Load(_library.GetPngPath(value), 64);
        }
        catch (Exception)
        {
            LibraryPreview = null;
        }
    }

    partial void OnIsEraseBrushChanged(bool value)
    {
        OnPropertyChanged(nameof(IsRestoreBrush));
        OnPropertyChanged(nameof(BrushModeText));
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
        ClearHistory();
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
        BeginHistory();
        IsBatchImporting = true;
        BatchTotal = paths.Count;
        BatchProgress = 0;

        try
        {
            foreach (var path in paths)
            {
                var category = recommendCategory
                    ? _studio.RecommendCategory(path).Category
                    : SelectedSlot?.Category;

                if (category is null)
                {
                    errors.Add($"{Path.GetFileName(path)}：无法可靠识别分类，请先选择槽位后使用「导入到所选分类」。");
                    BatchProgress++;
                    continue;
                }

                var success = await ImportPathToCategoryAsync(path, category.Value, errors);
                BatchProgress++;
                if (success)
                {
                    imported++;
                }
            }
        }
        finally
        {
            IsBatchImporting = false;
        }

        if (imported > 0)
        {
            CommitHistory();
        }
        else
        {
            CancelHistory();
        }

        RefreshSlots();
        await RefreshDraftsAsync();
        StatusText = $"已导入 {imported} / {paths.Count} 个素材。";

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

    private void BeginHistory()
    {
        _historyBefore = Draft?.Clone();
    }

    private void CommitHistory()
    {
        if (_historyBefore is null)
        {
            return;
        }

        _undo.Push(_historyBefore);
        _historyBefore = null;
        _redo.Clear();
        UpdateHistoryCommands();
    }

    private void CancelHistory()
    {
        _historyBefore = null;
    }

    private void ClearHistory()
    {
        _undo.Clear();
        _redo.Clear();
        _historyBefore = null;
        UpdateHistoryCommands();
    }

    private async Task RestoreHistoryAsync(
        Stack<CreatorDraft> source,
        Stack<CreatorDraft> destination,
        string message)
    {
        if (Draft is null || source.Count == 0)
        {
            return;
        }

        destination.Push(Draft.Clone());
        Draft = source.Pop().Clone();
        IsBrushActive = false;
        BrushBaseImage = null;
        BrushMaskBytes = null;
        PendingBrushMask = null;
        LoadMetadata(Draft);
        RefreshSlots();
        await _studio.SaveDraftAsync(Draft);
        await RefreshDraftsAsync();
        UpdateHistoryCommands();
        StatusText = message;
    }

    private void UpdateHistoryCommands()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    private void ScheduleAutosave()
    {
        if (_suppressAutosave || Draft is null)
        {
            return;
        }

        _autosave.Stop();
        _autosave.Start();
    }

    private async void OnAutosaveTick(object? sender, EventArgs e)
    {
        _autosave.Stop();
        if (Draft is null || !SyncMetadata(out _))
        {
            return;
        }

        try
        {
            await _studio.SaveDraftAsync(Draft);
            StatusText = "草稿已自动保存。";
            await RefreshDraftsAsync();
        }
        catch (Exception ex)
        {
            StatusText = "自动保存失败：" + ex.Message;
        }
    }

    private void RefreshInstalledThemes()
    {
        var selectedId = SelectedInstalledTheme?.ThemeId;
        InstalledThemes.Clear();
        foreach (var theme in _session.Themes)
        {
            InstalledThemes.Add(theme);
        }

        SelectedInstalledTheme = InstalledThemes.FirstOrDefault(
                                   theme => string.Equals(theme.ThemeId, selectedId, StringComparison.OrdinalIgnoreCase))
                               ?? InstalledThemes.FirstOrDefault();
    }

    private void LoadEditOptions(CreatorDraftAsset? asset)
    {
        var normalization = asset?.Normalization ?? ImageNormalizationOptions.Default;
        var cleanup = asset?.EdgeCleanup ?? EdgeCleanupOptions.Default;

        PaddingPercentText = (normalization.PaddingRatio * 100).ToString("0.#", CultureInfo.InvariantCulture);
        ScalePercentText = (normalization.Scale * 100).ToString("0", CultureInfo.InvariantCulture);
        OffsetXText = (normalization.OffsetX * 100).ToString("0", CultureInfo.InvariantCulture);
        OffsetYText = (normalization.OffsetY * 100).ToString("0", CultureInfo.InvariantCulture);
        EdgeStrengthText = (cleanup.Strength * 100).ToString("0", CultureInfo.InvariantCulture);
    }

    private bool TryBuildEditOptions(
        out ImageNormalizationOptions normalization,
        out EdgeCleanupOptions cleanup,
        out string? error)
    {
        normalization = ImageNormalizationOptions.Default;
        cleanup = EdgeCleanupOptions.Default;
        error = null;

        if (!TryParseNumber(PaddingPercentText, 0, 40, "留白百分比", out var padding, out error) ||
            !TryParseNumber(ScalePercentText, 25, 300, "主体缩放百分比", out var scale, out error) ||
            !TryParseNumber(OffsetXText, -100, 100, "水平偏移", out var offsetX, out error) ||
            !TryParseNumber(OffsetYText, -100, 100, "垂直偏移", out var offsetY, out error) ||
            !TryParseNumber(EdgeStrengthText, 0, 100, "边缘处理强度", out var edgeStrength, out error))
        {
            return false;
        }

        normalization = new ImageNormalizationOptions(
            CanvasSize: 1024,
            PaddingRatio: padding / 100.0,
            Scale: scale / 100.0,
            OffsetX: offsetX / 100.0,
            OffsetY: offsetY / 100.0,
            AlphaThreshold: 4);

        cleanup = new EdgeCleanupOptions(
            Enabled: edgeStrength > 0,
            Strength: edgeStrength / 100.0,
            AlphaCutoff: 96,
            WhiteThreshold: 235,
            BlackThreshold: 20);
        return true;
    }

    private static bool TryParseNumber(
        string text,
        double minimum,
        double maximum,
        string label,
        out double value,
        out string? error)
    {
        error = null;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
            value < minimum ||
            value > maximum)
        {
            error = $"{label}必须在 {minimum}–{maximum} 之间。";
            return false;
        }

        return true;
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
        _suppressAutosave = true;
        try
        {
            ThemeId = draft.ThemeId;
            ThemeName = draft.Name;
            ThemeAuthor = draft.Author ?? string.Empty;
            ThemeVersion = draft.Version;
            ThemeDescription = draft.Description ?? string.Empty;
            SeasonalTagsText = string.Join(", ", draft.SeasonalTags);
            HolidayTagsText = string.Join(", ", draft.HolidayTags);
        }
        finally
        {
            _suppressAutosave = false;
        }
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

    private async Task RefreshLibraryAsync()
    {
        var selectedId = SelectedLibraryIcon?.IconId;
        var icons = await _library.ListAsync();
        LibraryIcons.Clear();
        foreach (var icon in icons)
        {
            LibraryIcons.Add(icon);
        }

        SelectedLibraryIcon = LibraryIcons.FirstOrDefault(
                                   icon => string.Equals(icon.IconId, selectedId, StringComparison.OrdinalIgnoreCase))
                               ?? LibraryIcons.FirstOrDefault();
        OnPropertyChanged(nameof(LibraryCountText));
    }

    public string LibraryCountText => $"{LibraryIcons.Count} 个收藏";

    private void RefreshCustomCategories()
    {
        var selectedKey = SelectedCustomCategory?.Key;
        CustomCategories.Clear();
        foreach (var definition in CategoryCatalog.All.Where(static definition => !definition.IsBuiltIn))
        {
            CustomCategories.Add(definition);
        }

        SelectedCustomCategory = CustomCategories.FirstOrDefault(
                                     definition => string.Equals(definition.Key, selectedKey, StringComparison.OrdinalIgnoreCase))
                                 ?? CustomCategories.FirstOrDefault();
    }

    private async Task SaveCustomCategoriesAsync(IReadOnlyList<CustomCategoryDefinition> definitions)
    {
        await _customCategories.SaveAsync(definitions);
        CategoryCatalog.SetCustomCategories(definitions);
        RefreshCustomCategories();
    }

    private void RebuildSlots()
    {
        var selectedKey = SelectedSlot?.Key;
        Slots.Clear();
        var index = 1;
        foreach (var category in CategoryCatalog.All)
        {
            Slots.Add(new CreatorSlotViewModel(
                category.Id,
                index.ToString("00", CultureInfo.InvariantCulture),
                _icons));
            index++;
        }

        SelectedSlot = Slots.FirstOrDefault(slot =>
                           string.Equals(slot.Key, selectedKey, StringComparison.OrdinalIgnoreCase))
                       ?? Slots.FirstOrDefault();
        RefreshSlots();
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