using WoollyDesk.Domain.Categories;

namespace WoollyDesk.Domain.Folders;

/// <summary>持久化的桌面文件夹记录。FolderId 在路径不变时保持稳定。</summary>
public sealed record FolderRecord(
    string FolderId,
    string Path,
    string Name,
    FolderIdentity? Identity,
    DateTimeOffset LastScanUtc);

public enum CategoryAssignmentSource
{
    Manual,
    Rule,
    Ai,
}

/// <summary>用户或规则为文件夹选择的分类。人工选择优先于自动推荐。</summary>
public sealed record FolderCategoryMapping(
    string FolderId,
    CategoryId Category,
    CategoryAssignmentSource Source,
    bool Confirmed,
    DateTimeOffset UpdatedUtc);

public static class AppSettingKeys
{
    public const string CurrentThemeId = "current_theme_id";
    public const string LastScanUtc = "last_scan_utc";
    public const string ActiveAiProviderId = "ai.active_provider";
    public const string AiConsentGranted = "ai.consent_granted";
    public const string SeasonMode = "season.mode";
    public const string SeasonPaused = "season.paused";
    public const string SeasonRulesJson = "season.rules";
    public const string SeasonManualThemeId = "season.manual_theme";
    public const string SeasonHolidaysJson = "season.holidays";
    public const string SeasonLastAppliedThemeId = "season.last_applied_theme";
    public const string SeasonLastPromptDate = "season.last_prompt_date";
    public const string TrayEnabled = "runtime.tray_enabled";
    public const string LaunchAtStartup = "runtime.launch_at_startup";
    public const string UpdateCheckOnStartup = "update.check_on_startup";
    public const string UpdateLastNotifiedVersion = "update.last_notified_version";
    public const string DesktopIconSizeBackup = "desktop.icon_size.backup";
    public const string DesktopIconSizeApplied = "desktop.icon_size.applied";
}