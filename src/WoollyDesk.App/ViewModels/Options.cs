using WoollyDesk.Domain.Categories;

namespace WoollyDesk.App.ViewModels;

public sealed record CategoryOption(CategoryId? Id, string DisplayName)
{
    /// <summary>每次访问都读取当前分类目录，包含运行时新增的自定义分类。</summary>
    public static IReadOnlyList<CategoryOption> All =>
    [
        new(null, "待匹配"),
        .. CategoryCatalog.All.Select(static definition =>
            new CategoryOption(definition.Id, definition.DisplayName)),
    ];

    public static CategoryOption For(CategoryId? id) =>
        All.FirstOrDefault(option => option.Id == id) ?? All[0];

    public override string ToString() => DisplayName;
}

public sealed record ThemeOption(string Id, string Name, string Version)
{
    public override string ToString() => Name;
}

public sealed record AiProviderOption(string Id, string Name, Domain.Ai.AiProviderKind Kind)
{
    public override string ToString() => Name;
}

public sealed record FolderOption(string FolderId, string Name, string Path)
{
    public override string ToString() => Name;
}

public sealed record PreviewModeOption(string Key, string DisplayName)
{
    public static IReadOnlyList<PreviewModeOption> All { get; } =
    [
        new("after", "应用后"),
        new("before", "应用前"),
        new("compare", "对比"),
    ];

    public override string ToString() => DisplayName;
}

public sealed record BackgroundOption(string Key, string DisplayName)
{
    public static IReadOnlyList<BackgroundOption> All { get; } =
    [
        new("light", "暖白背景"),
        new("dark", "深色背景"),
        new("wallpaper", "自定义壁纸"),
    ];

    public override string ToString() => DisplayName;
}