using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Testing;
using WoollyDesk.Windows.Icons;
using Xunit;

namespace WoollyDesk.Application.Tests;

public sealed class DesktopSessionTests
{
    [Fact]
    public async Task Scan_ShowsUnmatchedFolder_ThenManualCategoryResolvesThemeIcon()
    {
        using var workspace = new TestWorkspace("session-category");
        workspace.InstallTestTheme();
        var folder = workspace.CreateFolder("学习资料");

        var harness = SessionHarnessFactory.Create(workspace);
        await harness.Session.InitializeAsync();

        var scan = await harness.Session.ScanAsync();
        var state = Assert.Single(scan.Folders);

        Assert.Equal(folder, state.FullPath);
        Assert.Null(state.Category);
        Assert.Null(state.ThemeIconPath);
        Assert.Equal(1, scan.PendingCount);

        await harness.Session.SetCategoryAsync(state.FolderId, CategoryId.Study);

        var updated = Assert.Single(harness.Session.Folders);
        Assert.Equal(CategoryId.Study, updated.Category);
        Assert.Equal(CategoryAssignmentSource.Manual, updated.CategorySource);
        Assert.NotNull(updated.ThemeIconPath);
        Assert.EndsWith("folder_study.ico", updated.ThemeIconPath, StringComparison.OrdinalIgnoreCase);

        // 重新扫描后人工分类仍然保留。
        await harness.Session.ScanAsync();
        var rescanned = Assert.Single(harness.Session.Folders);
        Assert.Equal(CategoryId.Study, rescanned.Category);
        Assert.Equal(updated.ThemeIconPath, rescanned.ThemeIconPath);
    }

    [Fact]
    public async Task CategorySelection_PersistsAcrossSessions()
    {
        using var workspace = new TestWorkspace("session-persist");
        workspace.InstallTestTheme();
        workspace.CreateFolder("课程");

        var first = SessionHarnessFactory.Create(workspace);
        await first.Session.InitializeAsync();
        await first.Session.ScanAsync();
        var state = Assert.Single(first.Session.Folders);
        await first.Session.SetCategoryAsync(state.FolderId, CategoryId.Study);

        var second = SessionHarnessFactory.Create(workspace);
        await second.Session.InitializeAsync();
        await second.Session.ScanAsync();

        var restored = Assert.Single(second.Session.Folders);
        Assert.Equal(CategoryId.Study, restored.Category);
        Assert.Equal(CategoryAssignmentSource.Manual, restored.CategorySource);
    }

    [Fact]
    public async Task ClearCategory_PersistsAcrossSessions_AndPreservesAppliedIcon()
    {
        using var workspace = new TestWorkspace("session-clear-category");
        workspace.InstallTestTheme();
        var folder = workspace.CreateFolder("课程");
        var first = SessionHarnessFactory.Create(workspace);
        await first.Session.InitializeAsync();
        await first.Session.ScanAsync();
        var state = Assert.Single(first.Session.Folders);
        await first.Session.SetCategoryAsync(state.FolderId, CategoryId.Study);
        Assert.True((await first.Session.ApplyAsync([state.FolderId], rollbackOnFailure: true)).AllSucceeded);
        var appliedIcon = DesktopIniReader.Read(folder).Icon;
        Assert.NotNull(appliedIcon);

        await first.Session.ClearCategoryAsync(state.FolderId);
        var cleared = Assert.Single(first.Session.Folders);
        Assert.Null(cleared.Category);
        Assert.Null(cleared.CategorySource);
        Assert.Null(cleared.ThemeIconPath);
        Assert.Equal(1, first.Session.Snapshot!.PendingCount);

        var second = SessionHarnessFactory.Create(workspace);
        await second.Session.InitializeAsync();
        await second.Session.ScanAsync();
        Assert.Null(Assert.Single(second.Session.Folders).Category);
        Assert.Equal(appliedIcon, DesktopIniReader.Read(folder).Icon);
    }

    [Fact]
    public async Task ApplyAsync_WritesThemeIcon_AndRescanDetectsIt()
    {
        using var workspace = new TestWorkspace("session-apply");
        workspace.InstallTestTheme();
        var folder = workspace.CreateFolder("项目资料");

        var harness = SessionHarnessFactory.Create(workspace);
        await harness.Session.InitializeAsync();
        await harness.Session.ScanAsync();
        var state = Assert.Single(harness.Session.Folders);
        await harness.Session.SetCategoryAsync(state.FolderId, CategoryId.Study);

        var result = await harness.Session.ApplyAsync([state.FolderId], rollbackOnFailure: true);

        Assert.True(result.AllSucceeded, string.Join("; ", result.Items.Select(i => i.Message)));

        var ini = DesktopIniReader.Read(folder);
        Assert.NotNull(ini.Icon);
        Assert.Equal(harness.Session.ThemeIconPaths[CategoryId.Study], ini.Icon!.IconPath);

        await harness.Session.ScanAsync();
        var rescanned = Assert.Single(harness.Session.Folders);
        Assert.True(rescanned.UsesCurrentThemeIcon);
        Assert.Equal(1, harness.Session.Latest!.AppliedCount);
    }

    [Fact]
    public async Task SetCurrentTheme_PersistsAndRecomputesIconPaths()
    {
        using var workspace = new TestWorkspace("session-theme");
        workspace.InstallTestTheme("theme-a");
        workspace.InstallTestTheme("theme-b");
        workspace.CreateFolder("文件夹");

        var harness = SessionHarnessFactory.Create(workspace);
        await harness.Session.InitializeAsync();
        var initialTheme = harness.Session.CurrentThemeId;

        var other = initialTheme == "theme-a" ? "theme-b" : "theme-a";
        await harness.Session.SetCurrentThemeAsync(other);

        Assert.Equal(other, harness.Session.CurrentThemeId);
        Assert.NotEmpty(harness.Session.ThemeIconPaths);

        var second = SessionHarnessFactory.Create(workspace);
        await second.Session.InitializeAsync();
        Assert.Equal(other, second.Session.CurrentThemeId);
    }
}