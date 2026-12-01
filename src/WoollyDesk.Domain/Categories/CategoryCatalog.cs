namespace WoollyDesk.Domain.Categories;

/// <summary>
/// 统一分类 ID。主题、AI、规则引擎与界面均只使用这些稳定 ID，
/// 具体图标资产由主题映射解耦。
/// </summary>
public enum CategoryId
{
    Study,
    Project,
    Games,
    Tools,
    Documents,
    Art,
    Music,
    Video,
    Collection,
    Temporary,
}

public sealed record CategoryDefinition(
    CategoryId Id,
    string Key,
    string DisplayName,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Keywords);

/// <summary>
/// 分类目录：稳定 key、中文显示名、兼容别名（含资源包清单中的写法）。
/// </summary>
public static class CategoryCatalog
{
    public const string IconFilePrefix = "folder_";
    public const int Count = 10;

    private static readonly CategoryDefinition[] Definitions =
    [
        new(CategoryId.Study, "study", "学习 / 课程",
            ["学习", "课程", "学习/课程", "学习 / 课程"],
            ["学习", "课程", "作业", "考试", "复习", "网课", "study", "course", "homework", "exam", "lesson"]),
        new(CategoryId.Project, "project", "工作 / 项目",
            ["工作", "项目", "工作/项目", "工作 / 项目"],
            ["工作", "项目", "工程", "方案", "策划", "project", "work", "workspace", "repo"]),
        new(CategoryId.Games, "games", "游戏",
            ["游戏"],
            ["游戏", "整合包", "存档", "启动器", "game", "games", "modpack", "save"]),
        new(CategoryId.Tools, "tools", "软件 / 工具",
            ["软件", "工具", "软件/工具", "软件 / 工具"],
            ["软件", "工具", "安装包", "便携", "tool", "tools", "software", "setup", "portable"]),
        new(CategoryId.Documents, "documents", "文档 / 资料",
            ["文档", "资料", "文档/资料", "文档 / 资料"],
            ["文档", "资料", "表格", "课件", "论文", "报告", "document", "docs", "paper", "report"]),
        new(CategoryId.Art, "art", "图片 / 设计素材",
            ["图片", "设计", "素材", "图片/设计素材", "图片 / 设计素材"],
            ["图片", "照片", "设计", "素材", "壁纸", "art", "image", "design", "photo", "asset"]),
        new(CategoryId.Music, "music", "音乐",
            ["音乐"],
            ["音乐", "歌曲", "专辑", "音频", "music", "song", "album", "audio"]),
        new(CategoryId.Video, "video", "视频",
            ["视频", "影片"],
            ["视频", "影片", "录像", "影视", "video", "movie", "film"]),
        new(CategoryId.Collection, "collection", "下载 / 收藏",
            ["下载", "收藏", "下载/收藏", "下载 / 收藏"],
            ["下载", "收藏", "download", "downloads", "collection", "favorite"]),
        new(CategoryId.Temporary, "temporary", "临时 / 待整理",
            ["临时", "待整理", "临时/待整理", "临时 / 待整理"],
            ["临时", "待整理", "暂存", "新建文件夹", "temp", "tmp", "temporary", "misc"]),
    ];

    public static IReadOnlyList<CategoryDefinition> All => Definitions;

    public static CategoryDefinition? Find(CategoryId id) => Definitions.FirstOrDefault(d => d.Id == id);

    public static string ToKey(CategoryId id) => Find(id)?.Key
        ?? throw new ArgumentOutOfRangeException(nameof(id), id, "未知分类");

    public static string DisplayNameOf(CategoryId id) => Find(id)?.DisplayName
        ?? throw new ArgumentOutOfRangeException(nameof(id), id, "未知分类");

    /// <summary>资源包内图标文件名，例如 folder_study.ico。</summary>
    public static string IconFileName(CategoryId id) => IconFilePrefix + ToKey(id) + ".ico";

    public static bool TryParse(string? value, out CategoryId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = Normalize(value);

        foreach (var definition in Definitions)
        {
            if (string.Equals(Normalize(definition.Key), normalized, StringComparison.Ordinal))
            {
                id = definition.Id;
                return true;
            }

            if (string.Equals(Normalize(definition.DisplayName), normalized, StringComparison.Ordinal))
            {
                id = definition.Id;
                return true;
            }

            foreach (var alias in definition.Aliases)
            {
                if (string.Equals(Normalize(alias), normalized, StringComparison.Ordinal))
                {
                    id = definition.Id;
                    return true;
                }
            }
        }

        // 兼容 enum 名称（Study / study）与资源包文件名（folder_study.ico / folder_study）。
        var enumName = normalized.Replace("_", string.Empty);
        foreach (var definition in Definitions)
        {
            if (string.Equals(definition.Id.ToString(), enumName, StringComparison.OrdinalIgnoreCase))
            {
                id = definition.Id;
                return true;
            }
        }

        if (normalized.StartsWith(IconFilePrefix, StringComparison.Ordinal))
        {
            var tail = normalized[IconFilePrefix.Length..];
            if (tail.EndsWith(".ico", StringComparison.Ordinal))
            {
                tail = tail[..^4];
            }

            return TryParse(tail, out id);
        }

        return false;
    }

    public static CategoryId Parse(string value) =>
        TryParse(value, out var id) ? id : throw new FormatException($"未知分类：{value}");

    private static string Normalize(string value)
    {
        var buffer = new char[value.Length];
        var length = 0;
        foreach (var ch in value.Trim())
        {
            if (char.IsWhiteSpace(ch) || ch is '/' or '\\' or '-' or '。')
            {
                continue;
            }

            buffer[length++] = char.ToLowerInvariant(ch);
        }

        return new string(buffer, 0, length);
    }
}