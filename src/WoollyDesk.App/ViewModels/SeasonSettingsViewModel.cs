using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Application.Seasons;
using WoollyDesk.Domain.Seasons;

namespace WoollyDesk.App.ViewModels;

public sealed record SeasonThemeOption(string? Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record SeasonModeOption(SeasonSwitchMode Mode, string Name)
{
    public override string ToString() => Name;
}

public sealed partial class SeasonRuleEditViewModel : ObservableObject
{
    public SeasonRuleEditViewModel(SeasonRule rule, IReadOnlyList<SeasonThemeOption> themes)
    {
        Season = rule.Season;
        SeasonName = SeasonCalendar.DisplayName(rule.Season);
        Themes = themes;
        StartMonth = rule.StartMonth.ToString(CultureInfo.InvariantCulture);
        StartDay = rule.StartDay.ToString(CultureInfo.InvariantCulture);
        EndMonth = rule.EndMonth.ToString(CultureInfo.InvariantCulture);
        EndDay = rule.EndDay.ToString(CultureInfo.InvariantCulture);
        _selectedTheme = themes.FirstOrDefault(theme => theme.Id == rule.ThemeId) ?? themes[0];
    }

    public SeasonId Season { get; }

    public string SeasonName { get; }

    public IReadOnlyList<SeasonThemeOption> Themes { get; }

    [ObservableProperty]
    private string _startMonth = "1";

    [ObservableProperty]
    private string _startDay = "1";

    [ObservableProperty]
    private string _endMonth = "1";

    [ObservableProperty]
    private string _endDay = "1";

    [ObservableProperty]
    private SeasonThemeOption? _selectedTheme;

    public void Apply(SeasonRule rule)
    {
        StartMonth = rule.StartMonth.ToString(CultureInfo.InvariantCulture);
        StartDay = rule.StartDay.ToString(CultureInfo.InvariantCulture);
        EndMonth = rule.EndMonth.ToString(CultureInfo.InvariantCulture);
        EndDay = rule.EndDay.ToString(CultureInfo.InvariantCulture);
        SelectedTheme = Themes.FirstOrDefault(theme => theme.Id == rule.ThemeId) ?? Themes[0];
    }
}

public sealed record HolidayCalendarOption(LunarHoliday Holiday, string Name)
{
    public string Label => Holiday == LunarHoliday.None ? Name : $"农历 · {Name}";
}

public sealed partial class HolidayEditViewModel : ObservableObject
{
    public HolidayEditViewModel(HolidayRule rule, IReadOnlyList<SeasonThemeOption> themes)
    {
        Id = rule.Id;
        Themes = themes;
        Name = rule.Name;
        _calendarOption = CalendarOptions.FirstOrDefault(option => option.Holiday == rule.LunarHoliday) ?? CalendarOptions[0];
        StartMonth = rule.StartMonth.ToString(CultureInfo.InvariantCulture);
        StartDay = rule.StartDay.ToString(CultureInfo.InvariantCulture);
        EndMonth = rule.EndMonth.ToString(CultureInfo.InvariantCulture);
        EndDay = rule.EndDay.ToString(CultureInfo.InvariantCulture);
        _selectedTheme = themes.FirstOrDefault(theme => theme.Id == rule.ThemeId) ?? themes[0];
    }

    public string Id { get; }

    public IReadOnlyList<SeasonThemeOption> Themes { get; }

    public IReadOnlyList<HolidayCalendarOption> CalendarOptions { get; } =
    [
        new(LunarHoliday.None, "固定公历日期"),
        new(LunarHoliday.SpringFestival, "春节"),
        new(LunarHoliday.DragonBoat, "端午"),
        new(LunarHoliday.MidAutumn, "中秋"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFixedDate), nameof(LunarDateLabel))]
    private HolidayCalendarOption? _calendarOption;

    public bool IsFixedDate => CalendarOption is null or { Holiday: LunarHoliday.None };

    public string LunarDateLabel
    {
        get
        {
            var year = DateTime.Today.Year;
            var date = SeasonCalendar.ResolveLunarHolidayDate(year, CalendarOption?.Holiday ?? LunarHoliday.None);
            return date is { } value
                ? value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : $"无法计算 {year} 年的农历日期";
        }
    }

    [ObservableProperty]
    private string _name = "节日";

    [ObservableProperty]
    private string _startMonth = "1";

    [ObservableProperty]
    private string _startDay = "1";

    [ObservableProperty]
    private string _endMonth = "1";

    [ObservableProperty]
    private string _endDay = "1";

    [ObservableProperty]
    private SeasonThemeOption? _selectedTheme;
}

public partial class SeasonSettingsViewModel : ObservableObject
{
    private readonly SeasonThemeService _season;
    private readonly DesktopSession _session;
    private readonly IDialogService _dialogs;

    [ObservableProperty]
    private SeasonModeOption? _selectedMode;

    [ObservableProperty]
    private SeasonThemeOption? _manualTheme;

    [ObservableProperty]
    private bool _paused;

    [ObservableProperty]
    private string _statusText = string.Empty;

    public SeasonSettingsViewModel(
        SeasonThemeService season,
        DesktopSession session,
        IDialogService dialogs)
    {
        _season = season;
        _session = session;
        _dialogs = dialogs;
    }

    public ObservableCollection<SeasonRuleEditViewModel> Rules { get; } = [];

    public ObservableCollection<HolidayEditViewModel> Holidays { get; } = [];

    public ObservableCollection<SeasonThemeOption> Themes { get; } = [];

    public IReadOnlyList<SeasonModeOption> Modes { get; } =
    [
        new(SeasonSwitchMode.Remind, "仅提醒（默认）"),
        new(SeasonSwitchMode.Auto, "自动切换"),
        new(SeasonSwitchMode.Off, "关闭季节主题"),
    ];

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        Themes.Clear();
        Themes.Add(new SeasonThemeOption(null, "不指定主题"));
        foreach (var theme in _session.Themes)
        {
            Themes.Add(new SeasonThemeOption(theme.ThemeId, $"{theme.Name} v{theme.Version}"));
        }

        var storedRules = await _season.GetRulesAsync(cancellationToken);
        var defaults = SeasonCalendar.CreateDefaultRules();

        Rules.Clear();
        foreach (var season in new[] { SeasonId.Spring, SeasonId.Summer, SeasonId.Autumn, SeasonId.Winter })
        {
            var rule = storedRules.FirstOrDefault(item => item.Season == season)
                       ?? defaults.First(item => item.Season == season);
            Rules.Add(new SeasonRuleEditViewModel(rule, Themes));
        }

        var holidays = await _season.GetHolidaysAsync(cancellationToken);
        Holidays.Clear();
        foreach (var holiday in holidays)
        {
            Holidays.Add(new HolidayEditViewModel(holiday, Themes));
        }

        var mode = await _season.GetModeAsync(cancellationToken);
        SelectedMode = Modes.First(option => option.Mode == mode);

        Paused = await _season.IsPausedAsync(cancellationToken);

        var manual = await _season.GetManualThemeAsync(cancellationToken);
        ManualTheme = Themes.FirstOrDefault(option => option.Id == manual) ?? Themes[0];

        await UpdateStatusAsync(cancellationToken);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var rules = new List<SeasonRule>();

        foreach (var row in Rules)
        {
            if (!TryParseRow(row, out var rule, out var error))
            {
                _dialogs.ShowError("季节设置", $"{row.SeasonName}：{error}");
                return;
            }

            rules.Add(rule);
        }

        var holidays = new List<HolidayRule>();
        foreach (var row in Holidays)
        {
            if (!TryParseHoliday(row, out var holiday, out var error))
            {
                _dialogs.ShowError("节日覆盖", $"{row.Name}：{error}");
                return;
            }

            holidays.Add(holiday);
        }

        try
        {
            await _season.SaveRulesAsync(rules);
            await _season.SaveHolidaysAsync(holidays);
            await _season.SetModeAsync(SelectedMode?.Mode ?? SeasonSwitchMode.Remind);
            await _season.SetPausedAsync(Paused);
            await _season.SetManualThemeAsync(ManualTheme?.Id);
            await UpdateStatusAsync();
            _dialogs.ShowInfo("季节主题", "季节与节日设置已保存。");
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("保存失败", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ResetDefaultsAsync()
    {
        var confirmed = _dialogs.Confirm(
            "恢复默认日期",
            "将把四季日期恢复为默认值（春 3/1–5/31、夏 6/1–8/31、秋 9/1–11/30、冬 12/1–2/29），并清空节日覆盖。\n主题选择保持不变。是否继续？");

        if (!confirmed)
        {
            return;
        }

        var defaults = SeasonCalendar.CreateDefaultRules();
        foreach (var row in Rules)
        {
            var rule = defaults.FirstOrDefault(item => item.Season == row.Season);
            if (rule is not null)
            {
                row.Apply(rule);
            }
        }

        Holidays.Clear();
        await UpdateStatusAsync();
    }

    [RelayCommand]
    private void AddHoliday()
    {
        Holidays.Add(new HolidayEditViewModel(
            new HolidayRule(Guid.NewGuid().ToString("N"), "节日", 1, 1, 1, 1, null),
            Themes));
    }

    [RelayCommand]
    private void RemoveHoliday(HolidayEditViewModel? row)
    {
        if (row is not null)
        {
            Holidays.Remove(row);
        }
    }

    private async Task UpdateStatusAsync(CancellationToken cancellationToken = default)
    {
        var evaluation = await _season.EvaluateAsync(null, cancellationToken);
        var seasonName = evaluation.Season is { } season
            ? SeasonCalendar.DisplayName(season.Season)
            : "不属于季节规则";

        StatusText = evaluation.TargetThemeId is null
            ? $"今天：{seasonName} · {evaluation.Reason}"
            : $"今天：{seasonName} · {evaluation.Reason} → {evaluation.TargetThemeName}";
    }

    private static bool TryParseRow(
        SeasonRuleEditViewModel row,
        out SeasonRule rule,
        out string? error)
    {
        rule = new SeasonRule(row.Season, 1, 1, 1, 1, null);
        error = null;

        if (!TryParseInt(row.StartMonth, out var startMonth) ||
            !TryParseInt(row.StartDay, out var startDay) ||
            !TryParseInt(row.EndMonth, out var endMonth) ||
            !TryParseInt(row.EndDay, out var endDay))
        {
            error = "开始/结束日期必须是数字。";
            return false;
        }

        rule = new SeasonRule(
            row.Season,
            startMonth,
            startDay,
            endMonth,
            endDay,
            row.SelectedTheme?.Id);

        if (!SeasonCalendar.IsValidRule(rule))
        {
            error = "日期无效（月份 1–12，日期需符合该月天数）。";
            return false;
        }

        return true;
    }

    private static bool TryParseHoliday(
        HolidayEditViewModel row,
        out HolidayRule rule,
        out string? error)
    {
        rule = new HolidayRule(row.Id, "节日", 1, 1, 1, 1, null);
        error = null;

        if (row.CalendarOption is { Holiday: not LunarHoliday.None } preset)
        {
            rule = new HolidayRule(row.Id, preset.Name, 1, 1, 1, 1, row.SelectedTheme?.Id)
            {
                LunarHoliday = preset.Holiday,
            };
            return true;
        }

        if (!TryParseInt(row.StartMonth, out var startMonth) ||
            !TryParseInt(row.StartDay, out var startDay) ||
            !TryParseInt(row.EndMonth, out var endMonth) ||
            !TryParseInt(row.EndDay, out var endDay))
        {
            error = "开始/结束日期必须是数字。";
            return false;
        }

        rule = new HolidayRule(
            row.Id,
            row.Name.Trim(),
            startMonth,
            startDay,
            endMonth,
            endDay,
            row.SelectedTheme?.Id);

        if (!SeasonCalendar.IsValidHoliday(rule))
        {
            error = "名称不能为空（≤40 字），日期必须有效。";
            return false;
        }

        return true;
    }

    private static bool TryParseInt(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
}

public partial class RuntimeSettingsViewModel : ObservableObject
{
    private readonly RuntimeController _runtime;
    private readonly IDialogService _dialogs;

    [ObservableProperty]
    private bool _trayEnabled;

    [ObservableProperty]
    private bool _launchAtStartup;

    [ObservableProperty]
    private string _statusText = string.Empty;

    public RuntimeSettingsViewModel(RuntimeController runtime, IDialogService dialogs)
    {
        _runtime = runtime;
        _dialogs = dialogs;
    }

    public Task LoadAsync()
    {
        TrayEnabled = _runtime.TrayEnabled;
        LaunchAtStartup = _runtime.AutoStartEnabled;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        try
        {
            await _runtime.SetTrayEnabledAsync(TrayEnabled);
            var autoStartOk = await _runtime.SetLaunchAtStartupAsync(LaunchAtStartup);

            if (!autoStartOk)
            {
                _dialogs.ShowError("运行设置", "写入开机启动项失败，请检查当前用户权限。");
                LaunchAtStartup = false;
                StatusText = "托盘设置已保存；开机启动失败。";
                return;
            }

            StatusText = "运行设置已保存。";
            _dialogs.ShowInfo("运行设置", "运行方式已更新。关闭主窗口的行为会立即生效。");
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("运行设置", ex.Message);
        }
    }
}