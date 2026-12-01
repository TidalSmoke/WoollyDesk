namespace WoollyDesk.Testing;

/// <summary>
/// 隔离测试目录：所有 P0 测试都在独立临时目录执行，绝不触碰真实桌面。
/// </summary>
public sealed class TemporaryDirectory : IDisposable
{
    private static readonly string TestBase = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(),
        "WoollyDeskTests");

    public TemporaryDirectory(string? label = null)
    {
        Path = System.IO.Path.Combine(TestBase, (label ?? "temp") + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string CreateDirectory(string relativePath)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(full);
        return full;
    }

    public string CreateFile(string relativePath, byte[] content)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
        return full;
    }

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(Path))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                catch (Exception)
                {
                    // 测试清理尽力而为。
                }
            }

            foreach (var directory in Directory.EnumerateDirectories(Path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    File.SetAttributes(directory, FileAttributes.Directory);
                }
                catch (Exception)
                {
                    // 测试清理尽力而为。
                }
            }

            Directory.Delete(Path, recursive: true);
        }
        catch (Exception)
        {
            // 残留临时目录不应导致测试失败。
        }
    }
}