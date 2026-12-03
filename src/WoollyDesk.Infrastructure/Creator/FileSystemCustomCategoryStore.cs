using System.Text.Json;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Infrastructure.Persistence;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Creator;

/// <summary>
/// 自定义分类配置：Data/custom-categories.json。启动时载入内存分类目录，
/// 修改只写应用私有配置，不修改主题、桌面或用户文件。
/// </summary>
public sealed class FileSystemCustomCategoryStore : ICustomCategoryStore
{
    private const int MaxDefinitions = 32;

    private readonly AppPaths _paths;

    public FileSystemCustomCategoryStore(AppPaths paths)
    {
        _paths = paths;
    }

    public Task<IReadOnlyList<CustomCategoryDefinition>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = _paths.CustomCategoriesPath;
        if (!File.Exists(path))
        {
            return Task.FromResult<IReadOnlyList<CustomCategoryDefinition>>([]);
        }

        try
        {
            var definitions = JsonSerializer.Deserialize<List<CustomCategoryDefinition>>(
                File.ReadAllBytes(path),
                WoollyJson.Journal);
            return Task.FromResult<IReadOnlyList<CustomCategoryDefinition>>(
                Sanitize(definitions));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return Task.FromResult<IReadOnlyList<CustomCategoryDefinition>>([]);
        }
    }

    public Task SaveAsync(
        IReadOnlyList<CustomCategoryDefinition> definitions,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sanitized = Sanitize(definitions);
        Directory.CreateDirectory(_paths.DataDirectory);
        AtomicFile.WriteAllText(
            _paths.CustomCategoriesPath,
            JsonSerializer.Serialize(sanitized, WoollyJson.Journal));
        return Task.CompletedTask;
    }

    private static List<CustomCategoryDefinition> Sanitize(
        IEnumerable<CustomCategoryDefinition>? definitions)
    {
        var result = new List<CustomCategoryDefinition>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var definition in definitions ?? [])
        {
            if (definition is null ||
                !CategoryCatalog.IsValidCustomKey(definition.Key) ||
                string.IsNullOrWhiteSpace(definition.DisplayName) ||
                definition.DisplayName.Trim().Length > 40)
            {
                continue;
            }

            var key = definition.Key.Trim().ToLowerInvariant();
            if (CategoryCatalog.Find(new CategoryId(key)) is { IsBuiltIn: true } ||
                !seen.Add(key))
            {
                continue;
            }

            result.Add(new CustomCategoryDefinition(
                key,
                definition.DisplayName.Trim(),
                (definition.Keywords ?? [])
                    .Where(static keyword => !string.IsNullOrWhiteSpace(keyword))
                    .Select(static keyword => keyword.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(32)
                    .ToList()));

            if (result.Count >= MaxDefinitions)
            {
                break;
            }
        }

        return result;
    }
}