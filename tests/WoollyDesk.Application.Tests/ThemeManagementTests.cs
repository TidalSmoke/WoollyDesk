using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Infrastructure.Themes;
using WoollyDesk.Testing;
using Xunit;

namespace WoollyDesk.Application.Tests;

public sealed class ThemeManagementTests
{
    [Fact]
    public async Task Removal_IsBlockedWhileDesktopFolderReferencesThemeIcon()
    {
        using var workspace = new TestWorkspace("theme-ref");
        var themePath = workspace.InstallTestTheme("removable-theme");
        var folder = workspace.CreateFolder("依赖主题的文件夹");

        var harness = SessionHarnessFactory.Create(workspace);
        await harness.Session.InitializeAsync();
        await harness.Session.ScanAsync();
        var state = Assert.Single(harness.Session.Folders);
        await harness.Session.SetCategoryAsync(state.FolderId, CategoryId.Study);

        var apply = await harness.Session.ApplyAsync([state.FolderId], rollbackOnFailure: false);
        Assert.True(apply.AllSucceeded);

        var removal = CreateRemovalService(workspace, harness);
        var blocked = await removal.RemoveAsync("removable-theme");

        Assert.False(blocked.Success);
        Assert.Single(blocked.ReferencingFolders);
        Assert.Equal(folder, blocked.ReferencingFolders[0]);
        Assert.True(Directory.Exists(themePath));

        // 撤销后不再被引用，可以安全归档移除。
        await workspace.Engine.RestoreTransactionAsync(apply.TransactionId);

        var removed = await removal.RemoveAsync("removable-theme");

        Assert.True(removed.Success, removed.Error);
        Assert.False(Directory.Exists(themePath));
        Assert.True(Directory.Exists(Path.Combine(workspace.Paths.Root, "RemovedThemes")));
    }

    [Fact]
    public async Task Removal_RejectsBuiltInThemeAndMissingTheme()
    {
        using var workspace = new TestWorkspace("theme-builtin");
        var builtInPath = workspace.InstallTestTheme("woolly-cottage");
        var harness = SessionHarnessFactory.Create(workspace);
        await harness.Session.InitializeAsync();
        await harness.Session.ScanAsync();

        var removal = CreateRemovalService(workspace, harness);

        var builtIn = await removal.RemoveAsync("woolly-cottage");
        Assert.False(builtIn.Success);
        Assert.Contains("内置", builtIn.Error);
        Assert.True(Directory.Exists(builtInPath));

        var missing = await removal.RemoveAsync("does-not-exist");
        Assert.False(missing.Success);
    }

    private static FileSystemThemeRemovalService CreateRemovalService(
        TestWorkspace workspace,
        SessionHarness harness) =>
        new(
            harness.Themes,
            harness.Scanner,
            workspace.Paths,
            NullLogger<FileSystemThemeRemovalService>.Instance);
}