using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Icons;
using Xunit;

namespace WoollyDesk.Application.Tests;

public sealed class DesktopIconSizeTests
{
    [Fact]
    public async Task Apply_RecordsOriginalSizeAndAppliesRequestedSize()
    {
        var service = new FakeIconSizeService { Current = 48 };
        var settings = new MemorySettings();
        var manager = CreateManager(service, settings);

        var result = await manager.ApplyAsync(64);

        Assert.True(result.Succeeded);
        Assert.Equal(64, service.Current);
        Assert.Equal(48, result.BackupSize);
        Assert.Equal("48", await settings.GetAsync(AppSettingKeys.DesktopIconSizeBackup));
        Assert.Equal("64", await settings.GetAsync(AppSettingKeys.DesktopIconSizeApplied));
    }

    [Fact]
    public async Task Apply_KeepsFirstBackupAcrossMultipleChanges()
    {
        var service = new FakeIconSizeService { Current = 48 };
        var settings = new MemorySettings();
        var manager = CreateManager(service, settings);

        await manager.ApplyAsync(64);
        var result = await manager.ApplyAsync(96);

        Assert.True(result.Succeeded);
        Assert.Equal(96, service.Current);
        Assert.Equal(48, result.BackupSize);
    }

    [Fact]
    public async Task Apply_RebaselinesWhenUserChangedSizeExternally()
    {
        var service = new FakeIconSizeService { Current = 48 };
        var settings = new MemorySettings();
        var manager = CreateManager(service, settings);

        await manager.ApplyAsync(64);
        service.Current = 72;
        var result = await manager.ApplyAsync(96);

        Assert.True(result.Succeeded);
        Assert.Equal(72, result.BackupSize);
        Assert.Equal("72", await settings.GetAsync(AppSettingKeys.DesktopIconSizeBackup));
    }

    [Fact]
    public async Task Restore_ReturnsToBackupAndClearsState()
    {
        var service = new FakeIconSizeService { Current = 48 };
        var settings = new MemorySettings();
        var manager = CreateManager(service, settings);

        await manager.ApplyAsync(64);
        var result = await manager.RestoreAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(48, service.Current);
        Assert.Null(result.BackupSize);
        Assert.Equal(string.Empty, await settings.GetAsync(AppSettingKeys.DesktopIconSizeBackup));
    }

    [Fact]
    public async Task Restore_StopsWhenDesktopSizeWasChangedExternally()
    {
        var service = new FakeIconSizeService { Current = 48 };
        var settings = new MemorySettings();
        var manager = CreateManager(service, settings);

        await manager.ApplyAsync(64);
        service.Current = 72;
        var result = await manager.RestoreAsync();

        Assert.Equal(DesktopIconSizeStatus.Conflict, result.Status);
        Assert.Equal(72, service.Current);
        Assert.Equal("48", await settings.GetAsync(AppSettingKeys.DesktopIconSizeBackup));
    }

    [Fact]
    public async Task Restore_WithoutBackupReturnsNoBackup()
    {
        var service = new FakeIconSizeService { Current = 48 };
        var manager = CreateManager(service, new MemorySettings());

        var result = await manager.RestoreAsync();

        Assert.Equal(DesktopIconSizeStatus.NoBackup, result.Status);
        Assert.Equal(48, service.Current);
    }

    [Theory]
    [InlineData(31)]
    [InlineData(257)]
    public async Task Apply_RejectsOutOfRangeSize(int pixels)
    {
        var service = new FakeIconSizeService { Current = 48 };
        var manager = CreateManager(service, new MemorySettings());

        var result = await manager.ApplyAsync(pixels);

        Assert.Equal(DesktopIconSizeStatus.InvalidSize, result.Status);
        Assert.Equal(48, service.Current);
    }

    [Fact]
    public async Task Apply_ReturnsFailureWithoutChangingDesktop()
    {
        var service = new FakeIconSizeService { Current = 48, ThrowOnSet = true };
        var settings = new MemorySettings();
        var manager = CreateManager(service, settings);

        var result = await manager.ApplyAsync(64);

        Assert.Equal(DesktopIconSizeStatus.Failed, result.Status);
        Assert.Equal(48, service.Current);
        Assert.Null(await settings.GetAsync(AppSettingKeys.DesktopIconSizeBackup));
    }

    [Fact]
    public async Task State_ExposesCurrentBackupAndRestoreCapability()
    {
        var service = new FakeIconSizeService { Current = 48 };
        var settings = new MemorySettings();
        var manager = CreateManager(service, settings);

        await manager.ApplyAsync(64);
        var state = await manager.GetStateAsync();

        Assert.Equal(64, state.CurrentSize);
        Assert.Equal(48, state.BackupSize);
        Assert.Equal(64, state.AppliedSize);
        Assert.True(state.CanRestore);
    }

    private static DesktopIconSizeManager CreateManager(
        IDesktopIconSizeService service,
        IAppSettingsRepository settings) =>
        new(service, settings, NullLogger<DesktopIconSizeManager>.Instance);

    private sealed class FakeIconSizeService : IDesktopIconSizeService
    {
        public int Current { get; set; } = 48;

        public bool ThrowOnSet { get; init; }

        public int GetCurrentSize() => Current;

        public void SetSize(int pixels)
        {
            if (ThrowOnSet)
            {
                throw new InvalidOperationException("COM unavailable");
            }

            Current = pixels;
        }
    }

    private sealed class MemorySettings : IAppSettingsRepository
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
        {
            _values[key] = value;
            return Task.CompletedTask;
        }
    }
}