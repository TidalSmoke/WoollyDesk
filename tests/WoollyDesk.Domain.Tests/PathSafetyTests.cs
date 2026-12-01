using WoollyDesk.Domain.Safety;
using Xunit;

namespace WoollyDesk.Domain.Tests;

public sealed class PathSafetyTests
{
    [Theory]
    [InlineData(@"C:\Users\A\Desktop\Project", @"C:\Users\A\Desktop", true)]
    [InlineData(@"C:\Users\A\Desktop", @"C:\Users\A\Desktop", false)]
    [InlineData(@"C:\Users\A\DesktopEvil\Project", @"C:\Users\A\Desktop", false)]
    [InlineData(@"C:\Users\A\Desktop\项目\子目录", @"C:\Users\A\Desktop", true)]
    public void IsPathWithin_RespectsDirectoryBoundaries(string candidate, string root, bool expected)
    {
        Assert.Equal(expected, PathSafety.IsPathWithin(candidate, root));
    }

    [Theory]
    [InlineData(@"\\server\share\folder")]
    [InlineData(@"\\?\C:\folder")]
    [InlineData(@"relative\folder")]
    [InlineData("")]
    public void IsPathWithin_RejectsUnsupportedPaths(string candidate)
    {
        Assert.False(PathSafety.IsPathWithin(candidate, @"C:\Users\A\Desktop"));
    }

    [Theory]
    [InlineData("folder", true)]
    [InlineData("文件夹", true)]
    [InlineData("a b", true)]
    [InlineData("..", false)]
    [InlineData(".", false)]
    [InlineData("bad:name", false)]
    [InlineData("bad/name", false)]
    [InlineData("bad\\name", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSafeDesktopFolderName_Validates(string? name, bool expected)
    {
        Assert.Equal(expected, PathSafety.IsSafeDesktopFolderName(name));
    }

    [Theory]
    [InlineData("icons/folder_study.ico", true)]
    [InlineData("ICO/学习.ico", true)]
    [InlineData("../evil.ico", false)]
    [InlineData("a/../../evil.ico", false)]
    [InlineData("/absolute/evil.ico", false)]
    [InlineData(@"C:\evil.ico", false)]
    [InlineData("C:/evil.ico", false)]
    [InlineData("file.ico:stream", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSafeZipEntryName_RejectsTraversalAndAbsolutePaths(string? entry, bool expected)
    {
        Assert.Equal(expected, PathSafety.IsSafeZipEntryName(entry));
    }

    [Fact]
    public void ToSafeRelativePath_NormalizesSeparators()
    {
        var path = PathSafety.ToSafeRelativePath("icons/folder_study.ico");
        Assert.Equal(Path.Combine("icons", "folder_study.ico"), path);
        Assert.Null(PathSafety.ToSafeRelativePath("../evil.ico"));
    }

    [Theory]
    [InlineData("woolly-cottage", true)]
    [InlineData("my.theme_2", true)]
    [InlineData("Upper", false)]
    [InlineData("-leading", false)]
    [InlineData("../evil", false)]
    [InlineData("", false)]
    public void IsValidThemeId_Validates(string id, bool expected)
    {
        Assert.Equal(expected, PathSafety.IsValidThemeId(id));
    }

    [Theory]
    [InlineData(@"\\server\share", true)]
    [InlineData(@"C:\local", false)]
    [InlineData(@"\\?\C:\local", false)]
    public void IsUncPath_DetectsNetworkShares(string path, bool expected)
    {
        Assert.Equal(expected, PathSafety.IsUncPath(path));
    }
}