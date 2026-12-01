using System.Security.Cryptography;

namespace WoollyDesk.Testing;

public sealed record ManifestDiff(
    bool Equal,
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> Modified)
{
    public override string ToString() =>
        Equal
            ? "文件清单一致"
            : $"新增 [{string.Join(", ", Added)}] 删除 [{string.Join(", ", Removed)}] 修改 [{string.Join(", ", Modified)}]";
}

/// <summary>
/// 用户原始内容清单：相对路径集合 + 文件 SHA-256。
/// P0 测试用它证明图标操作没有改变任何原始文件。
/// </summary>
public sealed class FileManifest
{
    private FileManifest(
        IReadOnlyDictionary<string, string> files,
        IReadOnlyList<string> directories)
    {
        Files = files;
        Directories = directories;
    }

    public IReadOnlyDictionary<string, string> Files { get; }

    public IReadOnlyList<string> Directories { get; }

    public static FileManifest Capture(string root, bool excludeDesktopIni = true)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            MatchType = MatchType.Simple,
        };

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(root, "*", options))
        {
            var relative = Path.GetRelativePath(root, file);
            if (excludeDesktopIni &&
                string.Equals(Path.GetFileName(file), "desktop.ini", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            files[relative] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
        }

        var directories = Directory
            .EnumerateDirectories(root, "*", options)
            .Select(d => Path.GetRelativePath(root, d))
            .OrderBy(static d => d, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new FileManifest(files, directories);
    }

    public ManifestDiff Compare(FileManifest other)
    {
        var added = other.Files.Keys.Except(Files.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(static x => x).ToList();
        var removed = Files.Keys.Except(other.Files.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(static x => x).ToList();
        var modified = Files.Keys
            .Intersect(other.Files.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(key => !string.Equals(Files[key], other.Files[key], StringComparison.OrdinalIgnoreCase))
            .OrderBy(static x => x)
            .ToList();

        var directoriesEqual = Directories.SequenceEqual(other.Directories, StringComparer.OrdinalIgnoreCase);

        return new ManifestDiff(
            added.Count == 0 && removed.Count == 0 && modified.Count == 0 && directoriesEqual,
            added,
            removed,
            modified);
    }

    public void AssertEqual(FileManifest other)
    {
        var diff = Compare(other);
        if (!diff.Equal)
        {
            throw new InvalidOperationException("用户原始内容发生变化：" + diff);
        }
    }
}