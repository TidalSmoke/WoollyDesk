using WoollyDesk.Testing;
using WoollyDesk.Windows.Icons;
using Xunit;

namespace WoollyDesk.Windows.Tests;

public sealed class AtomicFileWriterTests
{
    [Fact]
    public void WritesNewFileWithRequestedAttributes()
    {
        using var temp = new TemporaryDirectory("atomic");
        var target = Path.Combine(temp.Path, "desktop.ini");

        AtomicFileWriter.WriteAllBytes(
            target,
            IniTestData.Utf16LeBom("[.ShellClassInfo]\r\n"),
            FileAttributes.Hidden | FileAttributes.System);

        Assert.True(File.Exists(target));
        var attributes = File.GetAttributes(target);
        Assert.True(attributes.HasFlag(FileAttributes.Hidden));
        Assert.True(attributes.HasFlag(FileAttributes.System));
    }

    [Fact]
    public void ReplacesReadOnlyTargetAndLeavesNoTempFiles()
    {
        using var temp = new TemporaryDirectory("atomic");
        var target = Path.Combine(temp.Path, "desktop.ini");

        File.WriteAllBytes(target, IniTestData.Utf8NoBom("old"));
        File.SetAttributes(target, FileAttributes.ReadOnly);

        AtomicFileWriter.WriteAllBytes(
            target,
            IniTestData.Utf8NoBom("new"),
            FileAttributes.Hidden | FileAttributes.System);

        Assert.Equal("new", File.ReadAllText(target));
        Assert.True(File.GetAttributes(target).HasFlag(FileAttributes.Hidden));
        Assert.Empty(Directory.EnumerateFiles(temp.Path, ".woollydesk-*.tmp"));
    }
}