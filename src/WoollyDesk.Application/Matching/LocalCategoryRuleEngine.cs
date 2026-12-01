using System.Text;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Categories;

namespace WoollyDesk.Application.Matching;

public sealed record RuleSuggestion(
    string FolderId,
    string FolderName,
    CategoryId? Category,
    double Confidence,
    string? Reason,
    bool NeedsAi,
    bool FromHistory = false);

/// <summary>
/// 本地规则：中英文关键词 + 已确认的同名文件夹映射。
/// 无法可靠判断时返回 NeedsAi=true，交由 AI 或人工处理。
/// </summary>
public sealed class LocalCategoryRuleEngine
{
    public IReadOnlyList<RuleSuggestion> Suggest(
        IReadOnlyList<DesktopFolderState> folders,
        IReadOnlyDictionary<string, CategoryId> confirmedByName)
    {
        var confirmed = new Dictionary<string, CategoryId>(StringComparer.Ordinal);
        foreach (var (name, category) in confirmedByName)
        {
            var normalized = Normalize(name);
            if (normalized.Length > 0)
            {
                confirmed.TryAdd(normalized, category);
            }
        }

        var results = new List<RuleSuggestion>(folders.Count);

        foreach (var folder in folders)
        {
            var normalizedName = Normalize(folder.Name);

            if (normalizedName.Length > 0 && confirmed.TryGetValue(normalizedName, out var known))
            {
                results.Add(new RuleSuggestion(
                    folder.FolderId,
                    folder.Name,
                    known,
                    0.97,
                    "与已确认文件夹同名",
                    false,
                    FromHistory: true));
                continue;
            }

            var (category, confidence, reason) = MatchKeywords(folder.Name);
            results.Add(new RuleSuggestion(
                folder.FolderId,
                folder.Name,
                category,
                confidence,
                reason,
                category is null));
        }

        return results;
    }

    private static (CategoryId? Category, double Confidence, string? Reason) MatchKeywords(string name)
    {
        var normalized = Normalize(name);
        if (normalized.Length == 0)
        {
            return (null, 0, null);
        }

        var tokens = Tokenize(name);
        var scores = new List<(CategoryId Category, int Score, string Keyword)>();

        foreach (var definition in CategoryCatalog.All)
        {
            var score = 0;
            string? matched = null;

            foreach (var alias in definition.Aliases.Concat(definition.Keywords).Concat([definition.DisplayName]))
            {
                var normalizedKeyword = Normalize(alias);
                if (normalizedKeyword.Length == 0)
                {
                    continue;
                }

                if (string.Equals(normalizedKeyword, normalized, StringComparison.Ordinal))
                {
                    score += 8;
                    matched = alias;
                    continue;
                }

                if (IsAscii(normalizedKeyword))
                {
                    if (tokens.Any(token =>
                            string.Equals(token, normalizedKeyword, StringComparison.Ordinal) ||
                            (normalizedKeyword.Length >= 3 &&
                             token.StartsWith(normalizedKeyword, StringComparison.Ordinal))))
                    {
                        score += 3;
                        matched ??= alias;
                    }
                }
                else if (normalized.Contains(normalizedKeyword, StringComparison.Ordinal))
                {
                    score += 3;
                    matched ??= alias;
                }
            }

            if (score > 0)
            {
                scores.Add((definition.Id, score, matched ?? definition.DisplayName));
            }
        }

        if (scores.Count == 0)
        {
            return (null, 0, null);
        }

        scores.Sort(static (a, b) => b.Score.CompareTo(a.Score));
        var best = scores[0];

        if (scores.Count > 1 && scores[1].Score == best.Score)
        {
            return (null, 0, "多个分类关键词同时命中，规则无法可靠判断");
        }

        var confidence = Math.Min(0.92, 0.5 + (best.Score * 0.06));
        return (best.Category, confidence, $"名称匹配「{best.Keyword}」");
    }

    private static HashSet<string> Tokenize(string name)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        var buffer = new StringBuilder();

        foreach (var ch in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                buffer.Append(ch);
            }
            else if (buffer.Length > 0)
            {
                tokens.Add(buffer.ToString());
                buffer.Clear();
            }
        }

        if (buffer.Length > 0)
        {
            tokens.Add(buffer.ToString());
        }

        return tokens;
    }

    private static string Normalize(string value)
    {
        var builder = new StringBuilder(value.Length);

        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static bool IsAscii(string value) => value.All(static ch => ch <= 0x7F);
}