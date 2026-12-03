namespace WoollyDesk.Infrastructure.Storage;

/// <summary>
/// 持久化目录布局。图标资源、快照、事务日志与数据库均为长期数据，
/// 不与可清理缓存混放。
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }

    public string Root { get; }

    public string DataDirectory => Path.Combine(Root, "Data");

    public string DatabasePath => Path.Combine(DataDirectory, "woollydesk.db");

    /// <summary>原始状态快照（含原始 desktop.ini 字节），独立于数据库。</summary>
    public string SnapshotDirectory => Path.Combine(Root, "Snapshots");

    /// <summary>事务日志，数据库损坏时仍可用于恢复。</summary>
    public string JournalDirectory => Path.Combine(Root, "Journal");

    /// <summary>不可变、版本化的主题图标资源。</summary>
    public string ThemesDirectory => Path.Combine(Root, "Themes");

    /// <summary>导入解压暂存目录，导入完成后清理。</summary>
    public string StagingDirectory => Path.Combine(Root, "Staging");

    /// <summary>创作工坊草稿；与正式主题资源隔离，不得被桌面引用。</summary>
    public string CreatorDraftsDirectory => Path.Combine(Root, "CreatorDrafts");

    public string LogDirectory => Path.Combine(Root, "Logs");

    public static AppPaths CreateDefault() =>
        new(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WoollyDesk"));

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(SnapshotDirectory);
        Directory.CreateDirectory(JournalDirectory);
        Directory.CreateDirectory(ThemesDirectory);
        Directory.CreateDirectory(StagingDirectory);
        Directory.CreateDirectory(CreatorDraftsDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}