using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Domain.Transactions;
using WoollyDesk.Windows.Support;

namespace WoollyDesk.Windows.Icons;

/// <summary>
/// Windows 文件夹图标替换引擎。所有真实修改都在此集中执行：
/// 1. 只读捕获完整快照；
/// 2. 先持久化事务与快照，再触碰真实文件；
/// 3. 同目录临时文件 + 原子替换写入 desktop.ini；
/// 4. 外部变化时安全终止；
/// 5. 失败自动回滚，回滚失败标记 RecoveryRequired。
/// 本类不移动、删除、重命名任何用户文件夹或其中文件。
/// </summary>
public sealed class WindowsIconEngine : IIconEngine
{
    private static readonly FileAttributes DesktopIniAttributes =
        FileAttributes.Hidden | FileAttributes.System;

    private readonly IIconSnapshotStore _snapshots;
    private readonly IIconTransactionRepository _transactions;
    private readonly IOperationScope _scope;
    private readonly IShellNotifier _shell;
    private readonly IClock _clock;
    private readonly ILogger<WindowsIconEngine> _logger;

    public WindowsIconEngine(
        IIconSnapshotStore snapshots,
        IIconTransactionRepository transactions,
        IOperationScope scope,
        IShellNotifier shell,
        IClock clock,
        ILogger<WindowsIconEngine> logger)
    {
        _snapshots = snapshots;
        _transactions = transactions;
        _scope = scope;
        _shell = shell;
        _clock = clock;
        _logger = logger;
    }

    public async Task<IconOperationResult> ApplyAsync(
        IconApplyRequest request,
        CancellationToken cancellationToken = default)
    {
        var batch = await ApplyManyAsync([request], new BatchIconOptions(), cancellationToken);
        return batch.Items.Count > 0
            ? batch.Items[0]
            : new IconOperationResult(IconOperationStatus.Failed, request.FolderPath, batch.TransactionId, null, "操作未执行。");
    }

    public Task<BatchIconResult> ApplyManyAsync(
        IReadOnlyList<IconApplyRequest> requests,
        BatchIconOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(options);
        return ExecuteApplyBatchAsync(TransactionKind.Apply, requests, removeIcon: false, options, cancellationToken);
    }

    public async Task<IconOperationResult> ResetToDefaultAsync(
        IconResetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var batch = await ExecuteApplyBatchAsync(
            TransactionKind.ResetToDefault,
            [new IconApplyRequest(request.FolderPath, request.ExpectedIdentity, string.Empty)],
            removeIcon: true,
            new BatchIconOptions(),
            cancellationToken);

        return batch.Items.Count > 0
            ? batch.Items[0]
            : new IconOperationResult(IconOperationStatus.Failed, request.FolderPath, batch.TransactionId, null, "操作未执行。");
    }

    public async Task<IconOperationResult> RestoreSnapshotAsync(
        string snapshotId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(snapshotId))
        {
            return new IconOperationResult(IconOperationStatus.Failed, string.Empty, null, null, "快照 ID 为空。");
        }

        var snapshot = await _snapshots.GetAsync(snapshotId, cancellationToken);
        if (snapshot is null)
        {
            return new IconOperationResult(IconOperationStatus.Failed, string.Empty, null, null, "找不到原始状态快照。");
        }

        var batch = await RestoreSnapshotsAsync([snapshot], cancellationToken);
        return batch.Items.Count > 0
            ? batch.Items[0]
            : new IconOperationResult(IconOperationStatus.Failed, snapshot.FolderPath, batch.TransactionId, null, "恢复未执行。");
    }

    public async Task<BatchIconResult?> RestoreTransactionAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default)
    {
        var transaction = await _transactions.GetAsync(transactionId, cancellationToken);
        if (transaction is null)
        {
            return null;
        }

        var targets = new List<IconSnapshot>();
        var missing = new List<IconOperationResult>();

        foreach (var item in transaction.Items)
        {
            if (string.IsNullOrWhiteSpace(item.SnapshotId))
            {
                missing.Add(new IconOperationResult(
                    IconOperationStatus.Skipped,
                    item.FolderPath,
                    null,
                    null,
                    "该条目没有可恢复的原始状态快照。"));
                continue;
            }

            var snapshot = await _snapshots.GetAsync(item.SnapshotId, cancellationToken);
            if (snapshot is null)
            {
                missing.Add(new IconOperationResult(
                    IconOperationStatus.Failed,
                    item.FolderPath,
                    null,
                    item.SnapshotId,
                    "原始状态快照缺失，拒绝恢复。"));
                continue;
            }

            targets.Add(snapshot);
        }

        var batch = await RestoreSnapshotsAsync(targets, cancellationToken);
        if (missing.Count == 0)
        {
            return batch;
        }

        return new BatchIconResult(
            batch.TransactionId,
            [.. batch.Items, .. missing.Select(r => r.TransactionId is null ? r with { TransactionId = batch.TransactionId == Guid.Empty ? null : batch.TransactionId } : r)]);
    }

    // ---------------------------------------------------------------- apply

    private sealed record WritePlan(
        string FolderPath,
        TransactionItem Item,
        IconSnapshot Snapshot,
        byte[] PlannedBytes,
        string DesktopIniPath,
        FolderIdentity Identity);

    private sealed record PreparedWrite(TransactionItem Item, WritePlan? Plan, IconOperationResult? Failure);

    private async Task<BatchIconResult> ExecuteApplyBatchAsync(
        TransactionKind kind,
        IReadOnlyList<IconApplyRequest> requests,
        bool removeIcon,
        BatchIconOptions options,
        CancellationToken cancellationToken)
    {
        var transaction = NewTransaction(kind);
        var plans = new List<WritePlan>();
        var results = new List<IconOperationResult>();

        foreach (var request in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var prepared = PrepareWrite(request, removeIcon, transaction.Id);
            transaction.Items.Add(prepared.Item);

            if (prepared.Plan is not null)
            {
                plans.Add(prepared.Plan);
            }
            else
            {
                results.Add(prepared.Failure!);
            }
        }

        if (plans.Count == 0)
        {
            _logger.LogInformation("没有可应用的目标，未写入任何文件。");
            return new BatchIconResult(Guid.Empty, results);
        }

        var writablePlans = new List<WritePlan>();
        foreach (var plan in plans)
        {
            try
            {
                await _snapshots.SaveAsync(plan.Snapshot, cancellationToken);
                writablePlans.Add(plan);
            }
            catch (Exception ex)
            {
                plan.Item.State = TransactionItemState.Failed;
                plan.Item.Error = "无法保存原始状态快照：" + ex.Message;
                results.Add(new IconOperationResult(
                    IconOperationStatus.Failed, plan.FolderPath, null, null, plan.Item.Error));
                _logger.LogError(ex, "保存快照失败：{Path}", plan.FolderPath);
            }
        }

        if (writablePlans.Count == 0)
        {
            return new BatchIconResult(Guid.Empty, results);
        }

        try
        {
            // 事务记录必须先于任何真实修改落盘。
            await _transactions.CreateAsync(transaction, cancellationToken);
        }
        catch (Exception ex)
        {
            foreach (var plan in writablePlans)
            {
                plan.Item.State = TransactionItemState.Failed;
                plan.Item.Error = "无法写入事务记录，已安全终止：" + ex.Message;
                results.Add(new IconOperationResult(
                    IconOperationStatus.Failed, plan.FolderPath, null, null, plan.Item.Error));
            }

            _logger.LogError(ex, "事务记录写入失败，未修改任何图标配置。");
            return new BatchIconResult(Guid.Empty, results);
        }

        await TransitionAsync(transaction, TransactionState.Applying, cancellationToken);

        var appliedPlans = new List<WritePlan>();
        var needsRecovery = false;

        foreach (var plan in writablePlans)
        {
            IconOperationResult result;
            try
            {
                result = await ExecuteWriteAsync(plan, transaction, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                transaction.Note = "操作被用户取消。";
                transaction.State = appliedPlans.Count > 0
                    ? TransactionState.Applied
                    : TransactionState.Failed;
                await TryUpdateTransactionAsync(transaction);
                throw;
            }

            results.Add(result);
            if (result.Succeeded)
            {
                appliedPlans.Add(plan);
            }

            if (plan.Item.State == TransactionItemState.RecoveryRequired)
            {
                needsRecovery = true;
            }
        }

        if (options.RollbackOnFailure && appliedPlans.Count > 0 && results.Any(r => !r.Succeeded))
        {
            await TransitionAsync(transaction, TransactionState.RollingBack, cancellationToken);
            var rolledBackFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var plan in Enumerable.Reverse(appliedPlans))
            {
                if (await TryRestoreSnapshotAsync(plan.Snapshot, CancellationToken.None))
                {
                    plan.Item.State = TransactionItemState.RolledBack;
                    rolledBackFolders.Add(plan.FolderPath);
                }
                else
                {
                    plan.Item.State = TransactionItemState.RecoveryRequired;
                    needsRecovery = true;
                }

                await SafeUpdateItemAsync(plan.Item);
            }

            results = results
                .Select(r => r.Succeeded && rolledBackFolders.Contains(r.FolderPath)
                    ? r with { Status = IconOperationStatus.RolledBack, Message = "批量操作失败，已回滚。" }
                    : r)
                .ToList();
        }

        transaction.State = needsRecovery
            ? TransactionState.RecoveryRequired
            : results.Any(r => r.Succeeded)
                ? TransactionState.Applied
                : writablePlans.Any(p => p.Item.State == TransactionItemState.RolledBack)
                    ? TransactionState.RolledBack
                    : TransactionState.Failed;

        await TryUpdateTransactionAsync(transaction);

        _logger.LogInformation(
            "图标事务 {TransactionId} 结束，状态 {State}，成功 {Success} 项，失败 {Failed} 项。",
            transaction.Id,
            transaction.State,
            results.Count(r => r.Succeeded),
            results.Count(r => !r.Succeeded));

        return new BatchIconResult(
            transaction.Id,
            results.Select(r => r.TransactionId is null ? r with { TransactionId = transaction.Id } : r).ToList());
    }

    private PreparedWrite PrepareWrite(IconApplyRequest request, bool removeIcon, Guid transactionId)
    {
        var item = new TransactionItem
        {
            TransactionId = transactionId,
            FolderPath = request.FolderPath ?? string.Empty,
            ExpectedIdentity = request.ExpectedIdentity,
            TargetIconPath = removeIcon ? null : request.IconFilePath,
            TargetIconIndex = request.IconIndex,
            State = TransactionItemState.Pending,
        };

        if (!PathSafety.IsLocalAbsolutePath(request.FolderPath) || string.IsNullOrWhiteSpace(request.FolderPath))
        {
            return Failure(item, IconOperationStatus.UnsafeTarget, "目标不是受支持的本地绝对路径。");
        }

        if (!_scope.IsAllowed(request.FolderPath))
        {
            return Failure(item, IconOperationStatus.NotAllowed, "目标不在允许操作的桌面范围内。");
        }

        var probe = WindowsFolderInspector.Probe(request.FolderPath);
        if (!probe.Exists)
        {
            return Failure(item, IconOperationStatus.Failed, probe.Error ?? "目标文件夹不存在。");
        }

        if (!probe.IsDirectory)
        {
            return Failure(item, IconOperationStatus.UnsafeTarget, "目标不是文件夹。");
        }

        if (probe.IsReparsePoint)
        {
            return Failure(item, IconOperationStatus.UnsafeTarget, "目标是重解析点/目录联接/符号链接，默认跳过。");
        }

        if (probe.AccessDenied || probe.Identity is null)
        {
            return Failure(item, IconOperationStatus.Failed, "没有访问目标的权限或无法读取稳定身份。");
        }

        if (request.ExpectedIdentity is { } expected && expected != probe.Identity.Value)
        {
            return Failure(item, IconOperationStatus.Conflict, "文件夹身份与扫描结果不一致，已安全终止。");
        }

        if (!removeIcon && !IconFileValidator.TryValidate(request.IconFilePath, out var iconError))
        {
            return Failure(item, IconOperationStatus.UnsafeTarget, iconError ?? "图标文件无效。");
        }

        DesktopIniState current;
        try
        {
            current = DesktopIniReader.Read(request.FolderPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnsupportedIniEncodingException)
        {
            return Failure(item, IconOperationStatus.Failed, "无法安全读取 desktop.ini：" + ex.Message);
        }

        IniDocument document;
        try
        {
            document = current.Exists
                ? IniDocument.Parse(current.Bytes!)
                : IniDocument.CreateEmpty();
        }
        catch (Exception ex)
        {
            return Failure(item, IconOperationStatus.Failed, "desktop.ini 无法安全解析：" + ex.Message);
        }

        if (removeIcon)
        {
            if (!current.Exists || current.Icon is null)
            {
                return Failure(item, IconOperationStatus.Skipped, "没有可移除的自定义图标配置。");
            }

            DesktopIniIconCodec.RemoveIcon(document);
        }
        else
        {
            DesktopIniIconCodec.SetIcon(document, request.IconFilePath, request.IconIndex);
        }

        byte[] planned;
        try
        {
            planned = document.ToBytes();
        }
        catch (Exception ex)
        {
            return Failure(item, IconOperationStatus.Failed, "desktop.ini 原编码无法表示新的图标路径：" + ex.Message);
        }

        if (planned.Length > DesktopIniReader.MaxDesktopIniBytes)
        {
            return Failure(item, IconOperationStatus.Failed, "生成的 desktop.ini 体积异常，已安全终止。");
        }

        var snapshot = new IconSnapshot
        {
            SnapshotId = Guid.NewGuid().ToString("N"),
            FolderPath = request.FolderPath,
            Identity = probe.Identity.Value,
            DesktopIniExisted = current.Exists,
            OriginalDesktopIniBytes = current.Bytes,
            OriginalDesktopIniHash = current.Hash,
            DesktopIniAttributes = current.Attributes,
            FolderAttributes = probe.Attributes,
            OriginalIconPath = current.Icon?.IconPath,
            OriginalIconIndex = current.Icon?.IconIndex,
            PlannedDesktopIniHash = HashUtil.Sha256Hex(planned),
            PlannedRemoveDesktopIni = false,
            CapturedAtUtc = _clock.UtcNow,
        };

        item.SnapshotId = snapshot.SnapshotId;

        return new PreparedWrite(
            item,
            new WritePlan(
                request.FolderPath,
                item,
                snapshot,
                planned,
                DesktopIniReader.GetDesktopIniPath(request.FolderPath),
                probe.Identity.Value),
            null);
    }

    private async Task<IconOperationResult> ExecuteWriteAsync(
        WritePlan plan,
        IconTransaction transaction,
        CancellationToken cancellationToken)
    {
        var item = plan.Item;
        var wrote = false;

        try
        {
            VerifyWritePreconditions(plan, cancellationToken);

            AtomicFileWriter.WriteAllBytes(plan.DesktopIniPath, plan.PlannedBytes, DesktopIniAttributes);
            wrote = true;

            var folderAttributes = File.GetAttributes(plan.FolderPath);
            if ((folderAttributes & FileAttributes.ReadOnly) == 0)
            {
                File.SetAttributes(plan.FolderPath, folderAttributes | FileAttributes.ReadOnly);
            }

            _shell.NotifyFolderChanged(plan.FolderPath);

            item.State = TransactionItemState.Applied;
            item.Error = null;
            await SafeUpdateItemAsync(item);

            return new IconOperationResult(
                IconOperationStatus.Succeeded,
                plan.FolderPath,
                transaction.Id,
                plan.Snapshot.SnapshotId,
                null);
        }
        catch (ConflictException ex)
        {
            item.State = TransactionItemState.Failed;
            item.Error = ex.Message;
            await SafeUpdateItemAsync(item);
            _logger.LogWarning("目标冲突，已安全终止：{Path} {Reason}", plan.FolderPath, ex.Message);
            return new IconOperationResult(IconOperationStatus.Conflict, plan.FolderPath, transaction.Id, null, ex.Message);
        }
        catch (OperationCanceledException)
        {
            if (wrote)
            {
                await RollbackItemAsync(plan, CancellationToken.None);
            }

            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "写入图标配置失败：{Path}", plan.FolderPath);

            var rolledBack = !wrote || await TryRestoreSnapshotAsync(plan.Snapshot, CancellationToken.None);
            item.State = rolledBack
                ? (wrote ? TransactionItemState.RolledBack : TransactionItemState.Failed)
                : TransactionItemState.RecoveryRequired;
            item.Error = ex.Message;
            await SafeUpdateItemAsync(item);

            return new IconOperationResult(
                rolledBack ? IconOperationStatus.Failed : IconOperationStatus.Conflict,
                plan.FolderPath,
                transaction.Id,
                plan.Snapshot.SnapshotId,
                rolledBack ? ex.Message : "写入失败且自动回滚未完成，已标记为待恢复。");
        }
    }

    private async Task RollbackItemAsync(WritePlan plan, CancellationToken cancellationToken)
    {
        if (await TryRestoreSnapshotAsync(plan.Snapshot, cancellationToken))
        {
            plan.Item.State = TransactionItemState.RolledBack;
        }
        else
        {
            plan.Item.State = TransactionItemState.RecoveryRequired;
        }

        await SafeUpdateItemAsync(plan.Item);
    }

    private void VerifyWritePreconditions(WritePlan plan, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var probe = WindowsFolderInspector.Probe(plan.FolderPath);
        if (!probe.Exists || !probe.IsDirectory)
        {
            throw new ConflictException("目标文件夹已不存在。");
        }

        if (probe.IsReparsePoint)
        {
            throw new ConflictException("目标已变为重解析点，已安全终止。");
        }

        if (probe.Identity is null || probe.Identity.Value != plan.Identity)
        {
            throw new ConflictException("文件夹身份已变化，已安全终止。");
        }

        var current = DesktopIniReader.Read(plan.FolderPath);
        if (current.Exists != plan.Snapshot.DesktopIniExisted ||
            !string.Equals(current.Hash, plan.Snapshot.OriginalDesktopIniHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("desktop.ini 已被外部修改，已安全终止。");
        }
    }

    // -------------------------------------------------------------- restore

    private sealed record RestorePlan(
        IconSnapshot Target,
        IconSnapshot PreState,
        TransactionItem Item,
        byte[]? TargetBytes,
        FileAttributes TargetDesktopIniAttributes,
        FileAttributes TargetFolderAttributes);

    private sealed record PreparedRestore(TransactionItem Item, RestorePlan? Plan, IconOperationResult? Failure);

    private async Task<BatchIconResult> RestoreSnapshotsAsync(
        IReadOnlyList<IconSnapshot> targets,
        CancellationToken cancellationToken)
    {
        var transaction = NewTransaction(TransactionKind.Restore);
        var plans = new List<RestorePlan>();
        var results = new List<IconOperationResult>();

        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var prepared = PrepareRestore(target, transaction.Id);
            transaction.Items.Add(prepared.Item);

            if (prepared.Plan is not null)
            {
                plans.Add(prepared.Plan);
            }
            else
            {
                results.Add(prepared.Failure!);
            }
        }

        if (plans.Count == 0)
        {
            return new BatchIconResult(Guid.Empty, results);
        }

        var writablePlans = new List<RestorePlan>();
        foreach (var plan in plans)
        {
            try
            {
                await _snapshots.SaveAsync(plan.PreState, cancellationToken);
                writablePlans.Add(plan);
            }
            catch (Exception ex)
            {
                plan.Item.State = TransactionItemState.Failed;
                plan.Item.Error = "无法保存恢复前快照：" + ex.Message;
                results.Add(new IconOperationResult(
                    IconOperationStatus.Failed, plan.Item.FolderPath, null, null, plan.Item.Error));
                _logger.LogError(ex, "保存恢复前快照失败：{Path}", plan.Item.FolderPath);
            }
        }

        if (writablePlans.Count == 0)
        {
            return new BatchIconResult(Guid.Empty, results);
        }

        try
        {
            await _transactions.CreateAsync(transaction, cancellationToken);
        }
        catch (Exception ex)
        {
            foreach (var plan in writablePlans)
            {
                plan.Item.State = TransactionItemState.Failed;
                plan.Item.Error = "无法写入事务记录，已安全终止：" + ex.Message;
                results.Add(new IconOperationResult(
                    IconOperationStatus.Failed, plan.Item.FolderPath, null, null, plan.Item.Error));
            }

            _logger.LogError(ex, "恢复事务写入失败，未修改任何图标配置。");
            return new BatchIconResult(Guid.Empty, results);
        }

        await TransitionAsync(transaction, TransactionState.Applying, cancellationToken);

        var needsRecovery = false;
        foreach (var plan in writablePlans)
        {
            IconOperationResult result;
            try
            {
                result = await ExecuteRestoreAsync(plan, transaction, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                transaction.Note = "恢复操作被用户取消。";
                transaction.State = results.Any(r => r.Succeeded)
                    ? TransactionState.Applied
                    : TransactionState.Failed;
                await TryUpdateTransactionAsync(transaction);
                throw;
            }

            results.Add(result);
            if (plan.Item.State == TransactionItemState.RecoveryRequired)
            {
                needsRecovery = true;
            }
        }

        transaction.State = needsRecovery
            ? TransactionState.RecoveryRequired
            : results.Any(r => r.Succeeded)
                ? TransactionState.Applied
                : writablePlans.Any(p => p.Item.State == TransactionItemState.RolledBack)
                    ? TransactionState.RolledBack
                    : TransactionState.Failed;

        await TryUpdateTransactionAsync(transaction);

        return new BatchIconResult(
            transaction.Id,
            results.Select(r => r.TransactionId is null ? r with { TransactionId = transaction.Id } : r).ToList());
    }

    private PreparedRestore PrepareRestore(IconSnapshot target, Guid transactionId)
    {
        if (string.IsNullOrWhiteSpace(target.FolderPath))
        {
            var emptyItem = new TransactionItem { TransactionId = transactionId, FolderPath = string.Empty };
            return FailureRestore(emptyItem, IconOperationStatus.Failed, "快照缺少文件夹路径。");
        }

        var item = new TransactionItem
        {
            TransactionId = transactionId,
            FolderPath = target.FolderPath,
            ExpectedIdentity = target.Identity,
            TargetSnapshotId = target.SnapshotId,
            State = TransactionItemState.Pending,
        };

        if (!PathSafety.IsLocalAbsolutePath(target.FolderPath) || !_scope.IsAllowed(target.FolderPath))
        {
            return FailureRestore(item, IconOperationStatus.NotAllowed, "目标不在允许操作的桌面范围内。");
        }

        var probe = WindowsFolderInspector.Probe(target.FolderPath);
        if (!probe.Exists || !probe.IsDirectory)
        {
            return FailureRestore(item, IconOperationStatus.Failed, "目标文件夹不存在。");
        }

        if (probe.IsReparsePoint)
        {
            return FailureRestore(item, IconOperationStatus.UnsafeTarget, "目标是重解析点，拒绝恢复。");
        }

        if (probe.Identity is null || probe.Identity.Value != target.Identity)
        {
            return FailureRestore(item, IconOperationStatus.Conflict, "文件夹身份已变化，拒绝恢复。");
        }

        if (target.DesktopIniExisted && target.OriginalDesktopIniBytes is null)
        {
            return FailureRestore(item, IconOperationStatus.Failed, "快照缺少原始 desktop.ini 字节，拒绝恢复。");
        }

        DesktopIniState current;
        try
        {
            current = DesktopIniReader.Read(target.FolderPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnsupportedIniEncodingException)
        {
            return FailureRestore(item, IconOperationStatus.Failed, "无法读取当前 desktop.ini：" + ex.Message);
        }

        var atTarget = current.Exists == target.DesktopIniExisted &&
                       (!current.Exists ||
                        string.Equals(current.Hash, target.OriginalDesktopIniHash, StringComparison.OrdinalIgnoreCase));

        if (atTarget)
        {
            return FailureRestore(item, IconOperationStatus.Skipped, "该文件夹已处于原始状态。");
        }

        if (!MatchesProducedState(current, target))
        {
            return FailureRestore(item, IconOperationStatus.Conflict, "当前配置与程序记录不一致，可能已被外部修改，未自动恢复。");
        }

        var targetBytes = target.DesktopIniExisted ? target.OriginalDesktopIniBytes : null;

        var preState = new IconSnapshot
        {
            SnapshotId = Guid.NewGuid().ToString("N"),
            FolderPath = target.FolderPath,
            Identity = probe.Identity.Value,
            DesktopIniExisted = current.Exists,
            OriginalDesktopIniBytes = current.Bytes,
            OriginalDesktopIniHash = current.Hash,
            DesktopIniAttributes = current.Attributes,
            FolderAttributes = probe.Attributes,
            OriginalIconPath = current.Icon?.IconPath,
            OriginalIconIndex = current.Icon?.IconIndex,
            PlannedDesktopIniHash = targetBytes is null ? null : HashUtil.Sha256Hex(targetBytes),
            PlannedRemoveDesktopIni = targetBytes is null,
            CapturedAtUtc = _clock.UtcNow,
        };

        item.SnapshotId = preState.SnapshotId;

        return new PreparedRestore(
            item,
            new RestorePlan(
                target,
                preState,
                item,
                targetBytes,
                target.DesktopIniExisted ? target.DesktopIniAttributes : FileAttributes.Normal,
                target.FolderAttributes),
            null);
    }

    private async Task<IconOperationResult> ExecuteRestoreAsync(
        RestorePlan plan,
        IconTransaction transaction,
        CancellationToken cancellationToken)
    {
        var item = plan.Item;
        var changed = false;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            VerifyRestorePreconditions(plan);

            var iniPath = DesktopIniReader.GetDesktopIniPath(plan.PreState.FolderPath);
            if (plan.TargetBytes is null)
            {
                File.SetAttributes(iniPath, FileAttributes.Normal);
                File.Delete(iniPath);
            }
            else
            {
                AtomicFileWriter.WriteAllBytes(iniPath, plan.TargetBytes, plan.TargetDesktopIniAttributes);
            }

            changed = true;
            File.SetAttributes(plan.PreState.FolderPath, plan.TargetFolderAttributes);
            _shell.NotifyFolderChanged(plan.PreState.FolderPath);

            item.State = TransactionItemState.Applied;
            item.Error = null;
            await SafeUpdateItemAsync(item);

            return new IconOperationResult(
                IconOperationStatus.Succeeded,
                plan.PreState.FolderPath,
                transaction.Id,
                plan.PreState.SnapshotId,
                null);
        }
        catch (ConflictException ex)
        {
            item.State = TransactionItemState.Failed;
            item.Error = ex.Message;
            await SafeUpdateItemAsync(item);
            return new IconOperationResult(IconOperationStatus.Conflict, plan.PreState.FolderPath, transaction.Id, null, ex.Message);
        }
        catch (OperationCanceledException)
        {
            if (changed)
            {
                await TryRestoreSnapshotAsync(plan.PreState, CancellationToken.None);
            }

            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "恢复图标配置失败：{Path}", plan.PreState.FolderPath);

            var rolledBack = !changed || await TryRestoreSnapshotAsync(plan.PreState, CancellationToken.None);
            item.State = rolledBack
                ? (changed ? TransactionItemState.RolledBack : TransactionItemState.Failed)
                : TransactionItemState.RecoveryRequired;
            item.Error = ex.Message;
            await SafeUpdateItemAsync(item);

            return new IconOperationResult(
                rolledBack ? IconOperationStatus.Failed : IconOperationStatus.Conflict,
                plan.PreState.FolderPath,
                transaction.Id,
                plan.PreState.SnapshotId,
                rolledBack ? ex.Message : "恢复失败且自动回滚未完成，已标记为待恢复。");
        }
    }

    private void VerifyRestorePreconditions(RestorePlan plan)
    {
        var probe = WindowsFolderInspector.Probe(plan.PreState.FolderPath);
        if (!probe.Exists || !probe.IsDirectory)
        {
            throw new ConflictException("目标文件夹已不存在。");
        }

        if (probe.IsReparsePoint)
        {
            throw new ConflictException("目标已变为重解析点，已安全终止。");
        }

        if (probe.Identity is null || probe.Identity.Value != plan.PreState.Identity)
        {
            throw new ConflictException("文件夹身份已变化，已安全终止。");
        }

        var current = DesktopIniReader.Read(plan.PreState.FolderPath);
        if (current.Exists != plan.PreState.DesktopIniExisted ||
            !string.Equals(current.Hash, plan.PreState.OriginalDesktopIniHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("配置在恢复前被外部修改，已安全终止。");
        }
    }

    /// <summary>
    /// 幂等地把文件夹恢复到快照记录的原始状态。用于失败回滚、崩溃恢复与撤销。
    /// 外部修改时抛出 ConflictException，绝不覆盖。
    /// </summary>
    private async Task RestoreToSnapshotCoreAsync(IconSnapshot target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!PathSafety.IsLocalAbsolutePath(target.FolderPath) || !_scope.IsAllowed(target.FolderPath))
        {
            throw new ConflictException("目标不在允许操作的桌面范围内。");
        }

        if (target.DesktopIniExisted && target.OriginalDesktopIniBytes is null)
        {
            throw new ConflictException("快照缺少原始 desktop.ini 字节，拒绝恢复。");
        }

        var probe = WindowsFolderInspector.Probe(target.FolderPath);
        if (!probe.Exists || !probe.IsDirectory)
        {
            throw new ConflictException("目标文件夹不存在。");
        }

        if (probe.IsReparsePoint)
        {
            throw new ConflictException("目标是重解析点，拒绝恢复。");
        }

        if (probe.Identity is null || probe.Identity.Value != target.Identity)
        {
            throw new ConflictException("文件夹身份已变化，拒绝恢复。");
        }

        var current = DesktopIniReader.Read(target.FolderPath);
        var atTarget = current.Exists == target.DesktopIniExisted &&
                       (!current.Exists ||
                        string.Equals(current.Hash, target.OriginalDesktopIniHash, StringComparison.OrdinalIgnoreCase));

        if (!atTarget)
        {
            if (!MatchesProducedState(current, target))
            {
                throw new ConflictException("desktop.ini 与预期状态不一致，可能已被外部修改，拒绝恢复。");
            }

            var iniPath = DesktopIniReader.GetDesktopIniPath(target.FolderPath);
            if (target.DesktopIniExisted)
            {
                AtomicFileWriter.WriteAllBytes(iniPath, target.OriginalDesktopIniBytes!, target.DesktopIniAttributes);
            }
            else
            {
                if (!current.Exists)
                {
                    throw new ConflictException("desktop.ini 状态异常，拒绝恢复。");
                }

                File.SetAttributes(iniPath, FileAttributes.Normal);
                File.Delete(iniPath);
            }

            try
            {
                File.SetAttributes(target.FolderPath, target.FolderAttributes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException("恢复文件夹属性失败：" + ex.Message, ex);
            }

            _shell.NotifyFolderChanged(target.FolderPath);
        }

        await Task.CompletedTask;
    }

    private static bool MatchesProducedState(DesktopIniState current, IconSnapshot snapshot)
    {
        if (snapshot.PlannedRemoveDesktopIni)
        {
            return !current.Exists;
        }

        return current.Exists &&
               snapshot.PlannedDesktopIniHash is not null &&
               string.Equals(current.Hash, snapshot.PlannedDesktopIniHash, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> TryRestoreSnapshotAsync(IconSnapshot snapshot, CancellationToken cancellationToken)
    {
        try
        {
            await RestoreToSnapshotCoreAsync(snapshot, cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "自动恢复未完成：{Path}", snapshot.FolderPath);
            return false;
        }
    }

    // ---------------------------------------------------------------- infra

    private IconTransaction NewTransaction(TransactionKind kind) => new()
    {
        Kind = kind,
        State = TransactionState.Prepared,
        CreatedUtc = _clock.UtcNow,
        UpdatedUtc = _clock.UtcNow,
    };

    private async Task TransitionAsync(
        IconTransaction transaction,
        TransactionState state,
        CancellationToken cancellationToken)
    {
        transaction.State = state;
        transaction.UpdatedUtc = _clock.UtcNow;

        try
        {
            await _transactions.UpdateAsync(transaction, cancellationToken);
        }
        catch (Exception ex)
        {
            // Journal 已在创建时落盘；这里失败不应阻止安全流程，恢复仍可读取旧状态。
            _logger.LogWarning(ex, "更新事务状态 {State} 失败。", state);
        }
    }

    private async Task TryUpdateTransactionAsync(IconTransaction transaction)
    {
        try
        {
            await _transactions.UpdateAsync(transaction, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "事务 {TransactionId} 最终状态写入失败。", transaction.Id);
        }
    }

    private async Task SafeUpdateItemAsync(TransactionItem item)
    {
        try
        {
            await _transactions.UpdateItemAsync(item, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "事务条目状态写入失败：{Path}", item.FolderPath);
        }
    }

    private static PreparedWrite Failure(TransactionItem item, IconOperationStatus status, string message)
    {
        item.State = status == IconOperationStatus.Skipped
            ? TransactionItemState.Skipped
            : TransactionItemState.Failed;
        item.Error = message;
        return new PreparedWrite(
            item,
            null,
            new IconOperationResult(status, item.FolderPath, null, null, message));
    }

    private static PreparedRestore FailureRestore(TransactionItem item, IconOperationStatus status, string message)
    {
        item.State = status == IconOperationStatus.Skipped
            ? TransactionItemState.Skipped
            : TransactionItemState.Failed;
        item.Error = message;
        return new PreparedRestore(
            item,
            null,
            new IconOperationResult(status, item.FolderPath, null, null, message));
    }

    private sealed class ConflictException(string message) : Exception(message);
}