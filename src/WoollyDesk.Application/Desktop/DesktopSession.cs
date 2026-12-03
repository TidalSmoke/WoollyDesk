using Microsoft.Extensions.Logging;
using WoollyDesk.Application.Icons;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Themes;

namespace WoollyDesk.Application.Desktop;

/// <summary>单个桌面文件夹在界面中的完整状态（只读投影 + 已选分类）。</summary>
public sealed record DesktopFolderState(
    string FolderId,
    string Name,
    string FullPath,
    FolderIdentity? Identity,
    FolderAccessState Access,
    string? Issue,
    IconResourceSpec? CurrentIcon,
    bool HasDesktopIni,
    CategoryId? Category,
    CategoryAssignmentSource? CategorySource,
    string? ThemeIconPath,
    bool UsesCurrentThemeIcon)
{
    public bool CanApply => Access == FolderAccessState.Accessible;
}

public sealed record DesktopScanSnapshot(
    string DesktopPath,
    DateTimeOffset ScannedAtUtc,
    IReadOnlyList<DesktopFolderState> Folders,
    IReadOnlyList<ScanIssue> Issues)
{
    public int AppliedCount => Folders.Count(static f => f.CurrentIcon is not null);

    public int MatchedCount => Folders.Count(static f => f.CanApply && f.Category is not null);

    public int PendingCount => Folders.Count(static f => f.CanApply && f.Category is null);

    public int SkippedCount => Folders.Count(static f => !f.CanApply);
}

/// <summary>
/// 本次运行的桌面会话：扫描、分类选择、当前主题与图标解析。
/// 只读扫描 + 通过安全引擎应用；不直接写入文件系统。
/// </summary>
public sealed class DesktopSession
{
    public const string DefaultThemeId = "woolly-cottage";

    private readonly IDesktopScanner _scanner;
    private readonly IFolderMetadataRepository _folders;
    private readonly IAppSettingsRepository _settings;
    private readonly IThemeRepository _themes;
    private readonly IconApplicationService _icons;
    private readonly ILogger<DesktopSession> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private IReadOnlyDictionary<string, FolderCategoryMapping> _categories =
        new Dictionary<string, FolderCategoryMapping>(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyDictionary<CategoryId, string> _themeIconPaths =
        new Dictionary<CategoryId, string>();

    public DesktopSession(
        IDesktopScanner scanner,
        IFolderMetadataRepository folders,
        IAppSettingsRepository settings,
        IThemeRepository themes,
        IconApplicationService icons,
        ILogger<DesktopSession> logger)
    {
        _scanner = scanner;
        _folders = folders;
        _settings = settings;
        _themes = themes;
        _icons = icons;
        _logger = logger;
    }

    public event EventHandler? Changed;

    public string CurrentThemeId { get; private set; } = DefaultThemeId;

    public IReadOnlyList<InstalledTheme> Themes { get; private set; } = [];

    public DesktopScanSnapshot? Snapshot { get; private set; }

    public bool HasScanned => Snapshot is not null;

    public IReadOnlyList<DesktopFolderState> Folders => Snapshot?.Folders ?? [];

    public DesktopScanSnapshot? Latest => Snapshot;

    public InstalledTheme? CurrentTheme =>
        Themes.FirstOrDefault(t => string.Equals(t.ThemeId, CurrentThemeId, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyDictionary<CategoryId, string> ThemeIconPaths => _themeIconPaths;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        Themes = await _themes.ListAsync(cancellationToken);

        var saved = await _settings.GetAsync(AppSettingKeys.CurrentThemeId, cancellationToken);
        CurrentThemeId = ResolveThemeId(saved);
        await LoadThemeIconsAsync(cancellationToken);
    }

    public async Task RefreshThemesAsync(CancellationToken cancellationToken = default)
    {
        Themes = await _themes.ListAsync(cancellationToken);
        CurrentThemeId = ResolveThemeId(CurrentThemeId);
        await LoadThemeIconsAsync(cancellationToken);
        RebuildThemeState();
        RaiseChanged();
    }

    public async Task<DesktopScanSnapshot> ScanAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Themes.Count == 0)
            {
                Themes = await _themes.ListAsync(cancellationToken);
                CurrentThemeId = ResolveThemeId(CurrentThemeId);
                await LoadThemeIconsAsync(cancellationToken);
            }

            var scan = await _scanner.ScanAsync(cancellationToken);
            var mappings = await _folders.GetCategoryMappingsAsync(cancellationToken);

            var states = new List<DesktopFolderState>(scan.Folders.Count);
            foreach (var folder in scan.Folders)
            {
                var folderId = await _folders.UpsertAsync(folder, scan.ScannedAtUtc, cancellationToken);
                mappings.TryGetValue(folderId, out var mapping);

                states.Add(CreateState(
                    folder,
                    folderId,
                    mapping?.Category,
                    mapping?.Source));
            }

            _categories = mappings;
            Snapshot = new DesktopScanSnapshot(scan.DesktopPath, scan.ScannedAtUtc, states, scan.Issues);

            await _settings.SetAsync(
                AppSettingKeys.LastScanUtc,
                scan.ScannedAtUtc.ToString("O"),
                cancellationToken);

            RaiseChanged();
            return Snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetCategoryAsync(
        string folderId,
        CategoryId category,
        CancellationToken cancellationToken = default)
    {
        var state = Folders.FirstOrDefault(f => string.Equals(f.FolderId, folderId, StringComparison.OrdinalIgnoreCase));
        if (state is null)
        {
            return;
        }

        await _folders.SetCategoryAsync(
            folderId,
            category,
            CategoryAssignmentSource.Manual,
            confirmed: true,
            cancellationToken);

        var updated = state with
        {
            Category = category,
            CategorySource = CategoryAssignmentSource.Manual,
            ThemeIconPath = ResolveThemeIcon(category),
            UsesCurrentThemeIcon = IsCurrentThemeIcon(state.CurrentIcon, category),
        };

        ReplaceFolder(updated);
        RaiseChanged();
    }

    public async Task ClearCategoryAsync(string folderId, CancellationToken cancellationToken = default)
    {
        var state = Folders.FirstOrDefault(f => string.Equals(f.FolderId, folderId, StringComparison.OrdinalIgnoreCase));
        if (state is null || state.Category is null)
        {
            return;
        }

        await _folders.ClearCategoryAsync(state.FolderId, cancellationToken);
        ReplaceFolder(state with
        {
            Category = null,
            CategorySource = null,
            ThemeIconPath = null,
            UsesCurrentThemeIcon = false,
        });
        RaiseChanged();
    }

    public async Task SetCurrentThemeAsync(string themeId, CancellationToken cancellationToken = default)
    {
        if (Themes.All(t => !string.Equals(t.ThemeId, themeId, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        CurrentThemeId = themeId;
        await _settings.SetAsync(AppSettingKeys.CurrentThemeId, themeId, cancellationToken);
        await LoadThemeIconsAsync(cancellationToken);
        RebuildThemeState();
        RaiseChanged();
    }

    public async Task<BatchIconResult> ApplyAsync(
        IReadOnlyList<string> folderIds,
        bool rollbackOnFailure,
        CancellationToken cancellationToken = default)
    {
        var targets = new List<FolderCategoryTarget>();

        foreach (var folderId in folderIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var state = Folders.FirstOrDefault(f =>
                string.Equals(f.FolderId, folderId, StringComparison.OrdinalIgnoreCase));

            if (state is null || !state.CanApply || state.Category is null)
            {
                continue;
            }

            var iconPath = state.ThemeIconPath ?? ResolveThemeIcon(state.Category.Value);
            if (iconPath is null)
            {
                continue;
            }

            targets.Add(new FolderCategoryTarget(state.FullPath, state.Category.Value, state.Identity));
        }

        if (targets.Count == 0)
        {
            return new BatchIconResult(Guid.Empty, []);
        }

        _logger.LogInformation(
            "准备应用主题 {ThemeId} 到 {Count} 个文件夹。",
            CurrentThemeId,
            targets.Count);

        return await _icons.ApplyThemeAsync(CurrentThemeId, targets, rollbackOnFailure, cancellationToken);
    }

    public string? ResolveThemeIcon(CategoryId? category)
    {
        if (category is { } value && _themeIconPaths.TryGetValue(value, out var path))
        {
            return path;
        }

        return null;
    }

    private DesktopFolderState CreateState(
        DesktopFolder folder,
        string folderId,
        CategoryId? category,
        CategoryAssignmentSource? source) =>
        new(
            folderId,
            folder.Name,
            folder.FullPath,
            folder.Identity,
            folder.Access,
            folder.Error,
            folder.CurrentIcon,
            folder.HasDesktopIni,
            category,
            source,
            ResolveThemeIcon(category),
            IsCurrentThemeIcon(folder.CurrentIcon, category));

    private void ReplaceFolder(DesktopFolderState updated)
    {
        if (Snapshot is null)
        {
            return;
        }

        Snapshot = Snapshot with
        {
            Folders = Snapshot.Folders
                .Select(f => string.Equals(f.FolderId, updated.FolderId, StringComparison.OrdinalIgnoreCase) ? updated : f)
                .ToList(),
        };
    }

    private void RebuildThemeState()
    {
        if (Snapshot is null)
        {
            return;
        }

        Snapshot = Snapshot with
        {
            Folders = Snapshot.Folders
                .Select(f => f with
                {
                    ThemeIconPath = ResolveThemeIcon(f.Category),
                    UsesCurrentThemeIcon = IsCurrentThemeIcon(f.CurrentIcon, f.Category),
                })
                .ToList(),
        };
    }

    private bool IsCurrentThemeIcon(IconResourceSpec? currentIcon, CategoryId? category)
    {
        if (currentIcon is null || category is null)
        {
            return false;
        }

        var themePath = ResolveThemeIcon(category);
        if (themePath is null)
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(currentIcon.IconPath),
                Path.GetFullPath(themePath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task LoadThemeIconsAsync(CancellationToken cancellationToken)
    {
        var map = new Dictionary<CategoryId, string>();

        foreach (var definition in CategoryCatalog.All)
        {
            var path = await _themes.GetIconPathAsync(CurrentThemeId, definition.Key, cancellationToken);
            if (!string.IsNullOrWhiteSpace(path))
            {
                map[definition.Id] = path;
            }
        }

        _themeIconPaths = map;
    }

    private string ResolveThemeId(string? candidate)
    {
        if (!string.IsNullOrWhiteSpace(candidate) &&
            Themes.Any(t => string.Equals(t.ThemeId, candidate, StringComparison.OrdinalIgnoreCase)))
        {
            return candidate;
        }

        return Themes.FirstOrDefault(static t => string.Equals(t.ThemeId, DefaultThemeId, StringComparison.OrdinalIgnoreCase))?.ThemeId
            ?? Themes.FirstOrDefault(static t => t.IsBuiltIn)?.ThemeId
            ?? Themes.FirstOrDefault()?.ThemeId
            ?? DefaultThemeId;
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}