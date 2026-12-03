using System.Text.Json;
using System.Text.RegularExpressions;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Creator;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Infrastructure.Persistence;
using WoollyDesk.Infrastructure.Storage;
using WoollyDesk.Infrastructure.Themes;

namespace WoollyDesk.Infrastructure.Creator;

/// <summary>
/// 个人图标库：IconLibrary/&lt;iconId&gt;/icon.{json,png,ico}。
/// 条目是独立副本，删除草稿或主题不会影响库，删除库也不会影响草稿/主题。
/// </summary>
public sealed class FileSystemPersonalIconLibraryStore : IPersonalIconLibraryStore
{
    private const string EntryFileName = "icon.json";
    private const string PngFileName = "icon.png";
    private const string IcoFileName = "icon.ico";

    private static readonly Regex IconIdPattern = new(
        "^[a-z0-9][a-z0-9_-]{0,63}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly AppPaths _paths;

    public FileSystemPersonalIconLibraryStore(AppPaths paths)
    {
        _paths = paths;
    }

    public Task<IReadOnlyList<PersonalIconEntry>> ListAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<PersonalIconEntry>();
        if (!Directory.Exists(_paths.IconLibraryDirectory))
        {
            return Task.FromResult<IReadOnlyList<PersonalIconEntry>>(result);
        }

        foreach (var directory in Directory.EnumerateDirectories(_paths.IconLibraryDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = TryLoad(directory);
            if (entry is not null)
            {
                result.Add(entry);
            }
        }

        return Task.FromResult<IReadOnlyList<PersonalIconEntry>>(
            result.OrderByDescending(static entry => entry.CreatedUtc).ToList());
    }

    public Task<PersonalIconEntry?> GetAsync(string iconId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IconIdPattern.IsMatch(iconId))
        {
            return Task.FromResult<PersonalIconEntry?>(null);
        }

        var directory = Path.Combine(_paths.IconLibraryDirectory, iconId);
        return Task.FromResult(TryLoad(directory));
    }

    public Task<PersonalIconEntry> AddAsync(
        string name,
        string categoryKey,
        string sourcePngPath,
        string sourceIcoPath,
        string sourceFileName,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        name = (name ?? string.Empty).Trim();
        if (name.Length == 0 || name.Length > 40)
        {
            throw new ArgumentException("图标名称必须为 1–40 个字符。", nameof(name));
        }

        if (!CategoryCatalog.IsValidCustomKey(categoryKey))
        {
            throw new ArgumentException("分类 key 无效。", nameof(categoryKey));
        }

        if (!PathSafety.IsLocalAbsolutePath(sourcePngPath) ||
            !PathSafety.IsLocalAbsolutePath(sourceIcoPath) ||
            !File.Exists(sourcePngPath) ||
            !File.Exists(sourceIcoPath))
        {
            throw new InvalidOperationException("图标库源资源不存在。");
        }

        var png = PngValidator.Inspect(sourcePngPath);
        if (!png.IsValid)
        {
            throw new InvalidDataException(png.Error ?? "PNG 无效。");
        }

        var ico = IcoValidator.Inspect(sourceIcoPath);
        if (!ico.IsValid)
        {
            throw new InvalidDataException(ico.Error ?? "ICO 无效。");
        }

        var iconId = Guid.NewGuid().ToString("N");
        var directory = Path.Combine(_paths.IconLibraryDirectory, iconId);
        Directory.CreateDirectory(directory);

        File.Copy(sourcePngPath, Path.Combine(directory, PngFileName), overwrite: false);
        File.Copy(sourceIcoPath, Path.Combine(directory, IcoFileName), overwrite: false);

        var entry = new PersonalIconEntry(
            iconId,
            name,
            categoryKey.Trim().ToLowerInvariant(),
            PngFileName,
            IcoFileName,
            Path.GetFileName(sourceFileName),
            DateTimeOffset.UtcNow);

        AtomicFile.WriteAllText(
            Path.Combine(directory, EntryFileName),
            JsonSerializer.Serialize(entry, WoollyJson.Journal));
        return Task.FromResult(entry);
    }

    public Task<bool> RemoveAsync(string iconId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IconIdPattern.IsMatch(iconId))
        {
            return Task.FromResult(false);
        }

        var directory = Path.GetFullPath(Path.Combine(_paths.IconLibraryDirectory, iconId));
        if (!PathSafety.IsPathWithin(directory, _paths.IconLibraryDirectory) ||
            !Directory.Exists(directory))
        {
            return Task.FromResult(false);
        }

        Directory.CreateDirectory(_paths.RemovedIconLibraryDirectory);
        var archived = Path.Combine(
            _paths.RemovedIconLibraryDirectory,
            iconId + "-" + DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff"));
        Directory.Move(directory, archived);
        return Task.FromResult(true);
    }

    public string GetPngPath(PersonalIconEntry entry) =>
        Resolve(entry.IconId, entry.PngRelativePath);

    public string GetIcoPath(PersonalIconEntry entry) =>
        Resolve(entry.IconId, entry.IcoRelativePath);

    private string Resolve(string iconId, string relativePath)
    {
        if (!IconIdPattern.IsMatch(iconId) || !PathSafety.IsSafeZipEntryName(relativePath))
        {
            throw new InvalidOperationException("图标库路径无效。");
        }

        var directory = Path.GetFullPath(Path.Combine(_paths.IconLibraryDirectory, iconId));
        var full = Path.GetFullPath(
            Path.Combine(directory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!PathSafety.IsPathWithin(full, directory))
        {
            throw new InvalidOperationException("图标库路径越界。");
        }

        return full;
    }

    private PersonalIconEntry? TryLoad(string directory)
    {
        var iconId = Path.GetFileName(directory);
        if (!IconIdPattern.IsMatch(iconId))
        {
            return null;
        }

        var entryPath = Path.Combine(directory, EntryFileName);
        if (!File.Exists(entryPath))
        {
            return null;
        }

        try
        {
            var entry = JsonSerializer.Deserialize<PersonalIconEntry>(
                File.ReadAllBytes(entryPath),
                WoollyJson.Journal);
            if (entry is null ||
                !string.Equals(entry.IconId, iconId, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(GetPngPath(entry)) ||
                !File.Exists(GetIcoPath(entry)))
            {
                return null;
            }

            return entry;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }
}