using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Ai;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.App.ViewModels;

public partial class SettingsViewModel : PageViewModel
{
    private readonly AppPaths _paths;
    private readonly DesktopSession _session;
    private readonly IAiProviderConfigRepository _aiConfigs;
    private readonly ICredentialStore _credentials;
    private readonly IAiProviderClient _aiClient;
    private readonly IAppSettingsRepository _settings;
    private readonly IDialogService _dialogs;
    private readonly SeasonSettingsViewModel _seasonSettings;
    private readonly RuntimeSettingsViewModel _runtimeSettings;
    private readonly UpdateSettingsViewModel _updateSettings;
    private readonly DesktopIconSizeViewModel _desktopIconSize;

    private bool _suppressAiLoad;

    [ObservableProperty]
    private string _dataDirectory = string.Empty;

    [ObservableProperty]
    private string _themesDirectory = string.Empty;

    [ObservableProperty]
    private string _snapshotsDirectory = string.Empty;

    [ObservableProperty]
    private string _logsDirectory = string.Empty;

    [ObservableProperty]
    private string _currentThemeText = string.Empty;

    [ObservableProperty]
    private string _desktopPathText = string.Empty;

    [ObservableProperty]
    private string _versionText = string.Empty;

    [ObservableProperty]
    private AiProviderOption? _selectedAiProvider;

    [ObservableProperty]
    private bool _aiEnabled;

    [ObservableProperty]
    private string _aiBaseUrl = string.Empty;

    [ObservableProperty]
    private string _aiModel = string.Empty;

    [ObservableProperty]
    private string _aiTimeout = "45";

    [ObservableProperty]
    private string _aiConcurrency = "2";

    [ObservableProperty]
    private string _aiApiKey = string.Empty;

    [ObservableProperty]
    private string _aiKeyStatus = string.Empty;

    [ObservableProperty]
    private string _aiStatusText = string.Empty;

    public SettingsViewModel(
        AppPaths paths,
        DesktopSession session,
        IAiProviderConfigRepository aiConfigs,
        ICredentialStore credentials,
        IAiProviderClient aiClient,
        IAppSettingsRepository settings,
        IDialogService dialogs,
        SeasonSettingsViewModel seasonSettings,
        RuntimeSettingsViewModel runtimeSettings,
        UpdateSettingsViewModel updateSettings,
        DesktopIconSizeViewModel desktopIconSize)
    {
        _paths = paths;
        _session = session;
        _aiConfigs = aiConfigs;
        _credentials = credentials;
        _aiClient = aiClient;
        _settings = settings;
        _dialogs = dialogs;
        _seasonSettings = seasonSettings;
        _runtimeSettings = runtimeSettings;
        _updateSettings = updateSettings;
        _desktopIconSize = desktopIconSize;

        foreach (var provider in AiProviderCatalog.Defaults)
        {
            AiProviders.Add(new AiProviderOption(
                provider.ProviderId,
                AiProviderCatalog.DisplayName(provider.ProviderId),
                provider.Kind));
        }
    }

    public override string Key => "settings";

    public override string Title => "设置";

    public override string Subtitle => "桌面外观、AI 服务、运行数据与软件更新";

    public override string NavGlyph => "设";

    public ObservableCollection<AiProviderOption> AiProviders { get; } = [];

    public SeasonSettingsViewModel Season => _seasonSettings;

    public RuntimeSettingsViewModel RuntimeSettings => _runtimeSettings;

    public UpdateSettingsViewModel Update => _updateSettings;

    public DesktopIconSizeViewModel DesktopIconSize => _desktopIconSize;

    public override async Task ActivateAsync()
    {
        DataDirectory = _paths.DataDirectory;
        ThemesDirectory = _paths.ThemesDirectory;
        SnapshotsDirectory = _paths.SnapshotDirectory;
        LogsDirectory = _paths.LogDirectory;
        CurrentThemeText = _session.CurrentTheme is null
            ? "未安装主题"
            : $"{_session.CurrentTheme.Name} v{_session.CurrentTheme.Version}";
        DesktopPathText = _session.Snapshot?.DesktopPath ?? "尚未扫描";
        VersionText = typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.3.0";

        await LoadActiveAiProviderAsync();
        await _seasonSettings.LoadAsync();
        await _runtimeSettings.LoadAsync();
        await _desktopIconSize.LoadAsync();
        await _updateSettings.LoadAsync();
    }

    [RelayCommand]
    private void OpenDataDirectory() => Open(_paths.DataDirectory);

    [RelayCommand]
    private void OpenThemesDirectory() => Open(_paths.ThemesDirectory);

    [RelayCommand]
    private void OpenSnapshotsDirectory() => Open(_paths.SnapshotDirectory);

    [RelayCommand]
    private void OpenLogsDirectory() => Open(_paths.LogDirectory);

    [RelayCommand]
    private async Task SaveAiSettingsAsync()
    {
        if (IsBusy || SelectedAiProvider is null)
        {
            return;
        }

        if (!TryBuildAiConfig(out var config, out var error))
        {
            _dialogs.ShowError("AI 设置", error ?? "配置无效。");
            return;
        }

        if (config.Enabled &&
            config.Kind != AiProviderKind.Ollama &&
            string.IsNullOrWhiteSpace(AiApiKey) &&
            !_credentials.HasSecret(config.ProviderId))
        {
            _dialogs.ShowError("AI 设置", "启用远程 AI 服务需要填写 API Key。");
            return;
        }

        IsBusy = true;
        try
        {
            await _aiConfigs.SaveAsync(config);

            if (!string.IsNullOrWhiteSpace(AiApiKey))
            {
                _credentials.SetSecret(config.ProviderId, AiApiKey.Trim());
                AiApiKey = string.Empty;
            }

            await _settings.SetAsync(AppSettingKeys.ActiveAiProviderId, config.ProviderId);
            UpdateKeyStatus(config);
            AiStatusText = "AI 设置已保存。";
            StatusText = "AI 设置已保存";
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("保存失败", ex.Message);
            AiStatusText = "保存失败。";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task TestAiConnectionAsync()
    {
        if (IsBusy || SelectedAiProvider is null)
        {
            return;
        }

        if (!TryBuildAiConfig(out var config, out var error))
        {
            _dialogs.ShowError("测试连接", error ?? "配置无效。");
            return;
        }

        var apiKey = string.IsNullOrWhiteSpace(AiApiKey)
            ? _credentials.GetSecret(config.ProviderId)
            : AiApiKey.Trim();

        if (config.Kind != AiProviderKind.Ollama && string.IsNullOrWhiteSpace(apiKey))
        {
            _dialogs.ShowError("测试连接", "请先填写 API Key。");
            return;
        }

        IsBusy = true;
        AiStatusText = "正在测试连接…";

        try
        {
            var result = await _aiClient.TestConnectionAsync(config, apiKey);
            AiStatusText = result.Message;

            if (result.Success)
            {
                _dialogs.ShowInfo("测试连接", result.Message);
            }
            else
            {
                _dialogs.ShowError("测试连接", result.Message);
            }
        }
        catch (Exception ex)
        {
            AiStatusText = "测试失败。";
            _dialogs.ShowError("测试连接", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadActiveAiProviderAsync()
    {
        var activeId = await _settings.GetAsync(AppSettingKeys.ActiveAiProviderId)
                       ?? AiProviderCatalog.DeepSeekId;

        var option = AiProviders.FirstOrDefault(provider =>
                         string.Equals(provider.Id, activeId, StringComparison.OrdinalIgnoreCase))
                     ?? AiProviders[0];

        _suppressAiLoad = true;
        SelectedAiProvider = option;
        _suppressAiLoad = false;

        await LoadAiConfigAsync(option);
    }

    private async Task LoadAiConfigAsync(AiProviderOption option)
    {
        var config = await _aiConfigs.GetAsync(option.Id)
                     ?? AiProviderCatalog.DefaultFor(option.Id);

        AiEnabled = config.Enabled;
        AiBaseUrl = config.BaseUrl;
        AiModel = config.Model;
        AiTimeout = config.TimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        AiConcurrency = config.MaxConcurrency.ToString(CultureInfo.InvariantCulture);
        AiApiKey = string.Empty;
        AiStatusText = string.Empty;
        UpdateKeyStatus(config);
    }

    private void UpdateKeyStatus(AiProviderConfig config)
    {
        AiKeyStatus = config.Kind == AiProviderKind.Ollama
            ? "本地 Ollama 无需 API Key"
            : _credentials.HasSecret(config.ProviderId)
                ? "已保存 API Key（留空保持不变）"
                : "尚未保存 API Key";
    }

    private bool TryBuildAiConfig(out AiProviderConfig config, out string? error)
    {
        config = AiProviderCatalog.DefaultFor(AiProviderCatalog.DeepSeekId);
        error = null;

        if (SelectedAiProvider is null)
        {
            error = "请选择 AI 服务商。";
            return false;
        }

        if (!int.TryParse(AiTimeout, NumberStyles.Integer, CultureInfo.InvariantCulture, out var timeout))
        {
            error = "超时时间必须是整数秒。";
            return false;
        }

        if (!int.TryParse(AiConcurrency, NumberStyles.Integer, CultureInfo.InvariantCulture, out var concurrency))
        {
            error = "最大并发必须是整数。";
            return false;
        }

        config = new AiProviderConfig(
            SelectedAiProvider.Id,
            SelectedAiProvider.Kind,
            AiEnabled,
            AiBaseUrl.Trim(),
            AiModel.Trim(),
            timeout,
            concurrency);

        var errors = AiConfigValidator.Validate(config, requiresApiKey: true);
        if (errors.Count > 0)
        {
            error = string.Join(" ", errors);
            return false;
        }

        return true;
    }

    partial void OnSelectedAiProviderChanged(AiProviderOption? value)
    {
        if (_suppressAiLoad || value is null)
        {
            return;
        }

        _ = LoadAiConfigAsync(value);
    }

    private void Open(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var startInfo = new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = true,
            };
            startInfo.ArgumentList.Add(directory);
            Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            StatusText = "无法打开目录：" + ex.Message;
        }
    }
}