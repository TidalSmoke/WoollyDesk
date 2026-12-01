using System.Text.RegularExpressions;

namespace WoollyDesk.Domain.Safety;

/// <summary>
/// 纯字符串层面的路径安全规则（不访问文件系统）。
/// 所有写入真实桌面的路径必须经过这里与 Windows 层的再次验证。
/// </summary>
public static partial class PathSafety
{
    private static readonly char[] InvalidNameChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*', '\0'];

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ThemeIdPattern { get; }

    /// <summary>
    /// 判断 candidate 是否位于 root 之内（含 root 本身为假，必须为子项）。
    /// 使用规范化绝对路径与目录边界比较，避免 "C:\DesktopEvil" 冒充 "C:\Desktop"。
    /// </summary>
    public static bool IsPathWithin(string candidatePath, string rootPath)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(rootPath))
        {
            return false;
        }

        if (!IsLocalAbsolutePath(candidatePath) || !IsLocalAbsolutePath(rootPath))
        {
            return false;
        }

        string candidate;
        string root;
        try
        {
            candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidatePath));
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var prefix = root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsLocalAbsolutePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 32767)
        {
            return false;
        }

        if (IsUncOrDevicePath(path) || IsUncPath(path))
        {
            return false;
        }

        if (!Path.IsPathFullyQualified(path))
        {
            return false;
        }

        return Path.IsPathRooted(path) && path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':';
    }

    /// <summary>网络共享、UNC 路径默认拒绝写入。</summary>
    public static bool IsUncPath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) &&
        !path.StartsWith(@"\\?\", StringComparison.Ordinal) &&
        !path.StartsWith(@"\\.\", StringComparison.Ordinal);

    /// <summary>设备命名空间路径（\\?\ 与 \\.\）不属于用户桌面常规目录，拒绝。</summary>
    public static bool IsUncOrDevicePath(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
        path.StartsWith(@"\\.\", StringComparison.Ordinal);

    public static bool IsSafeDesktopFolderName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255)
        {
            return false;
        }

        if (name is "." or "..")
        {
            return false;
        }

        if (name.IndexOfAny(InvalidNameChars) >= 0)
        {
            return false;
        }

        return name.Trim().Length == name.Length;
    }

    public static bool IsValidThemeId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && ThemeIdPattern.IsMatch(id);

    public static bool IsValidCategoryKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && ThemeIdPattern.IsMatch(key);

    /// <summary>
    /// ZIP 条目名安全校验：禁止绝对路径、盘符、路径穿越、ADS 与空字符。
    /// </summary>
    public static bool IsSafeZipEntryName(string? entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName) || entryName.Length > 512)
        {
            return false;
        }

        if (entryName.IndexOf('\0') >= 0)
        {
            return false;
        }

        var normalized = entryName.Replace('\\', '/');
        if (normalized.StartsWith('/') || Path.IsPathRooted(entryName))
        {
            return false;
        }

        if (normalized.Length >= 2 && char.IsLetter(normalized[0]) && normalized[1] == ':')
        {
            return false;
        }

        if (normalized.Contains(':'))
        {
            return false;
        }

        foreach (var segment in normalized.Split('/'))
        {
            if (segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 将 ZIP 条目名转换为安全相对路径，失败返回 null。
    /// </summary>
    public static string? ToSafeRelativePath(string? entryName)
    {
        if (!IsSafeZipEntryName(entryName))
        {
            return null;
        }

        var normalized = entryName!.Replace('\\', '/').Trim('/');
        if (normalized.Length == 0)
        {
            return null;
        }

        return normalized.Replace('/', Path.DirectorySeparatorChar);
    }
}