using System.Text.RegularExpressions;

namespace WoollyDesk.Domain.Categories;

public sealed record CategoryDefinition(
    CategoryId Id,
    string Key,
    string DisplayName,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Keywords,
    bool IsBuiltIn = true)
{
    public override string ToString() => DisplayName;
}

/// <summary>用户自定义分类的持久化模型；key 小写且不可与内置分类重名。</summary>
public sealed record CustomCategoryDefinition(
    string Key,
    string DisplayName,
    IReadOnlyList<string> Keywords);

/// <summary>
/// 分类目录：稳定 key、中文显示名、兼容别名（含资源包清单中的写法）。
/// 自定义分类在启动时从应用私有 JSON 载入，与内置分类使用同一套解析规则。
/// </summary>
public static class CategoryCatalog
{
    public const string IconFilePrefix = "folder_";
    public const int BuiltInCount = 10;
    public const int MaxCustomCount = 32;

    private static readonly Regex CustomKeyPattern = new(
        "^[a-z0-9][a-z0-9._-]{0,31}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly object Gate = new();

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

    private static CategoryDefinition[] _custom = [];

    public static IReadOnlyList<CategoryDefinition> All
    {
        get
        {
            lock (Gate)
            {
                return _custom.Length == 0
                    ? Definitions
                    : [.. Definitions, .. _custom];
            }
        }
    }

    public static int Count => All.Count;

    public static int CustomCount
    {
        get
        {
            lock (Gate)
            {
                return _custom.Length;
            }
        }
    }

    /// <summary>替换用户自定义分类集合；只接受经过校验的 key 与显示名。</summary>
    public static void SetCustomCategories(IEnumerable<CustomCategoryDefinition>? definitions)
    {
        var builtInKeys = new HashSet<string>(
            Definitions.Select(static d => d.Key),
            StringComparer.OrdinalIgnoreCase);
        var result = new List<CategoryDefinition>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var definition in definitions ?? [])
        {
            if (definition is null ||
                !IsValidCustomKey(definition.Key) ||
                string.IsNullOrWhiteSpace(definition.DisplayName) ||
                definition.DisplayName.Trim().Length > 40 ||
                builtInKeys.Contains(definition.Key) ||
                !seen.Add(definition.Key))
            {
                continue;
            }

            var key = definition.Key.Trim().ToLowerInvariant();
            var name = definition.DisplayName.Trim();
            var aliases = new List<string> { name, key };
            aliases.AddRange(name
                .Split(['/', '／'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(part => part.Length > 0));
            result.Add(new CategoryDefinition(
                new CategoryId(key),
                key,
                name,
                aliases.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                (definition.Keywords ?? [])
                    .Where(static keyword => !string.IsNullOrWhiteSpace(keyword))
                    .Select(static keyword => keyword.Trim())
                    .Where(static keyword => keyword.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(32)
                    .ToList(),
                IsBuiltIn: false));

            if (result.Count >= MaxCustomCount)
            {
                break;
            }
        }

        lock (Gate)
        {
            _custom = [.. result];
        }
    }

    public static bool IsValidCustomKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) &&
        CustomKeyPattern.IsMatch(key.Trim().ToLowerInvariant());

    public static CategoryDefinition? Find(CategoryId id)
    {
        if (id.IsEmpty)
        {
            return null;
        }

        return All.FirstOrDefault(
            definition => string.Equals(definition.Key, id.Key, StringComparison.OrdinalIgnoreCase));
    }

    public static string ToKey(CategoryId id)
    {
        if (id.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(nameof(id), id, "未知分类");
        }

        return Find(id)?.Key ?? id.Key;
    }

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
        var all = All;

        foreach (var definition in all)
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

        // 兼容旧枚举名称与资源包文件名（folder_study.ico / folder_study）。
        var enumName = normalized.Replace("_", string.Empty);
        foreach (var definition in all)
        {
            if (string.Equals(definition.Id.Key.Replace("_", string.Empty), enumName, StringComparison.OrdinalIgnoreCase))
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