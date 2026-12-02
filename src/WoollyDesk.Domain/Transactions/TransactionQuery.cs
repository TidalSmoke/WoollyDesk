namespace WoollyDesk.Domain.Transactions;

/// <summary>
/// 历史事务查询条件：类型 / 状态筛选 + 关键词 + 偏移分页。
/// 关键词对文件夹路径与事务备注做大小写不敏感的包含匹配。
/// </summary>
public sealed record TransactionQuery(
    TransactionKind? Kind = null,
    TransactionState? State = null,
    string? SearchText = null,
    int Offset = 0,
    int Limit = 30);

/// <summary>一页事务与筛选后的总数（用于分页控件）。</summary>
public sealed record TransactionPage(
    IReadOnlyList<IconTransaction> Transactions,
    int TotalCount);