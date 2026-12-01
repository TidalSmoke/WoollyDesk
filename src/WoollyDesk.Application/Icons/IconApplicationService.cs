using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Icons;

namespace WoollyDesk.Application.Icons;

/// <summary>一个“文件夹 + 选定分类 + 扫描时身份”的应用目标。</summary>
public sealed record FolderCategoryTarget(string FolderPath, CategoryId Category, FolderIdentity? Identity);

/// <summary>
/// 应用层编排：把主题分类映射解析为图标路径，交给统一安全引擎执行。
/// 本层不直接访问文件系统，也不允许绕过引擎修改图标。
/// </summary>
public sealed class IconApplicationService
{
    private readonly IIconEngine _engine;
    private readonly IThemeRepository _themes;
    private readonly ILogger<IconApplicationService> _logger;

    public IconApplicationService(
        IIconEngine engine,
        IThemeRepository themes,
        ILogger<IconApplicationService> logger)
    {
        _engine = engine;
        _themes = themes;
        _logger = logger;
    }

    public async Task<BatchIconResult> ApplyThemeAsync(
        string themeId,
        IReadOnlyList<FolderCategoryTarget> targets,
        bool rollbackOnFailure = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targets);

        var requests = new List<IconApplyRequest>(targets.Count);
        var skipped = new List<IconOperationResult>();

        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var iconPath = await _themes.GetIconPathAsync(
                themeId,
                CategoryCatalog.ToKey(target.Category),
                cancellationToken);

            if (iconPath is null)
            {
                skipped.Add(new IconOperationResult(
                    IconOperationStatus.Skipped,
                    target.FolderPath,
                    null,
                    null,
                    $"主题 {themeId} 缺少分类 {CategoryCatalog.DisplayNameOf(target.Category)} 的图标，已保持原样。"));
                continue;
            }

            requests.Add(new IconApplyRequest(target.FolderPath, target.Identity, iconPath, 0));
        }

        BatchIconResult result;
        if (requests.Count == 0)
        {
            result = new BatchIconResult(Guid.Empty, []);
        }
        else
        {
            result = await _engine.ApplyManyAsync(
                requests,
                new BatchIconOptions(rollbackOnFailure),
                cancellationToken);
        }

        if (skipped.Count > 0)
        {
            result = new BatchIconResult(result.TransactionId, [.. result.Items, .. skipped]);
        }

        _logger.LogInformation(
            "主题 {ThemeId} 应用完成：成功 {Success} 项，跳过 {Skipped} 项。",
            themeId,
            result.Items.Count(i => i.Succeeded),
            skipped.Count);

        return result;
    }

    public Task<BatchIconResult?> UndoTransactionAsync(Guid transactionId, CancellationToken cancellationToken = default) =>
        _engine.RestoreTransactionAsync(transactionId, cancellationToken);

    public Task<IconOperationResult> RestoreOriginalAsync(string snapshotId, CancellationToken cancellationToken = default) =>
        _engine.RestoreSnapshotAsync(snapshotId, cancellationToken);

    public Task<IconOperationResult> ResetToWindowsDefaultAsync(
        string folderPath,
        FolderIdentity? identity,
        CancellationToken cancellationToken = default) =>
        _engine.ResetToDefaultAsync(new IconResetRequest(folderPath, identity), cancellationToken);
}