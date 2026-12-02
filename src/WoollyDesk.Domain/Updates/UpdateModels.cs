using System.Globalization;

namespace WoollyDesk.Domain.Updates;

/// <summary>
/// 可比较的应用程序版本号。接受 <c>v0.6.0</c>、<c>0.6</c>、<c>0.6.0.0</c> 等形式。
/// 预发布后缀（<c>-beta</c>）不参与比较，正式发布流只接受稳定版本。
/// </summary>
public readonly record struct AppVersion(int Major, int Minor, int Build, int Revision)
    : IComparable<AppVersion>, IComparable
{
    public static bool TryParse(string? text, out AppVersion version)
    {
        version = default;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var span = text.Trim();
        if (span.Length > 0 && (span[0] == 'v' || span[0] == 'V'))
        {
            span = span[1..];
        }

        var suffix = span.IndexOfAny(['-', '+']);
        if (suffix >= 0)
        {
            span = span[..suffix];
        }

        var parts = span.Split('.', StringSplitOptions.None);
        if (parts.Length is < 1 or > 4)
        {
            return false;
        }

        Span<int> numbers = stackalloc int[4];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
                number < 0)
            {
                return false;
            }

            numbers[index] = number;
        }

        version = new AppVersion(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    public int CompareTo(AppVersion other)
    {
        var result = Major.CompareTo(other.Major);
        if (result != 0)
        {
            return result;
        }

        result = Minor.CompareTo(other.Minor);
        if (result != 0)
        {
            return result;
        }

        result = Build.CompareTo(other.Build);
        return result != 0 ? result : Revision.CompareTo(other.Revision);
    }

    public int CompareTo(object? obj) =>
        obj is AppVersion other ? CompareTo(other) : 1;

    public static bool operator >(AppVersion left, AppVersion right) => left.CompareTo(right) > 0;

    public static bool operator <(AppVersion left, AppVersion right) => left.CompareTo(right) < 0;

    public static bool operator >=(AppVersion left, AppVersion right) => left.CompareTo(right) >= 0;

    public static bool operator <=(AppVersion left, AppVersion right) => left.CompareTo(right) <= 0;

    public override string ToString() => $"{Major}.{Minor}.{Build}";
}

/// <summary>GitHub Releases 中一个可用的正式版本。</summary>
public sealed record AppRelease(
    string TagName,
    string VersionText,
    string Title,
    string Notes,
    string ReleasePageUrl,
    string? InstallerUrl,
    DateTimeOffset? PublishedAtUtc);

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Failed,
}

/// <summary>一次更新检查的不可变结果；UI 只读取它，不直接访问网络。</summary>
public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string CurrentVersion,
    AppRelease? Release,
    string Message,
    DateTimeOffset CheckedAtUtc)
{
    public bool HasUpdate => Status == UpdateCheckStatus.UpdateAvailable;
}