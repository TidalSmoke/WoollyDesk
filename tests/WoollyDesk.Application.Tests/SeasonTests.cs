using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Application.Seasons;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Seasons;
using WoollyDesk.Testing;
using WoollyDesk.Windows.Icons;
using Xunit;

namespace WoollyDesk.Application.Tests;

public sealed class SeasonTests
{
    [Theory]
    [InlineData(2026, 3, 1, SeasonId.Spring)]
    [InlineData(2026, 5, 31, SeasonId.Spring)]
    [InlineData(2026, 6, 1, SeasonId.Summer)]
    [InlineData(2026, 9, 1, SeasonId.Autumn)]
    [InlineData(2026, 11, 30, SeasonId.Autumn)]
    [InlineData(2026, 12, 1, SeasonId.Winter)]
    [InlineData(2026, 12, 31, SeasonId.Winter)]
    [InlineData(2027, 2, 28, SeasonId.Winter)]
    [InlineData(2028, 2, 29, SeasonId.Winter)]
    public void DefaultRules_HandleSeasonsAcrossYearBoundary(int year, int month, int day, SeasonId expected)
    {
        var rule = SeasonCalendar.ResolveSeason(
            new DateOnly(year, month, day),
            SeasonCalendar.CreateDefaultRules());

        Assert.NotNull(rule);
        Assert.Equal(expected, rule!.Season);
    }

    [Theory]
    [InlineData(2025, 1, 29, LunarHoliday.SpringFestival)]
    [InlineData(2025, 5, 31, LunarHoliday.DragonBoat)]
    [InlineData(2025, 10, 6, LunarHoliday.MidAutumn)]
    [InlineData(2026, 2, 17, LunarHoliday.SpringFestival)]
    [InlineData(2026, 6, 19, LunarHoliday.DragonBoat)]
    [InlineData(2026, 9, 25, LunarHoliday.MidAutumn)]
    public void LunarHoliday_UsesTheCorrectGregorianDate(int year, int month, int day, LunarHoliday holiday)
    {
        var date = new DateOnly(year, month, day);
        var rule = new HolidayRule("lunar", "农历节日", 1, 1, 1, 1, "holiday-theme") { LunarHoliday = holiday };

        Assert.Equal(date, SeasonCalendar.ResolveLunarHolidayDate(year, holiday));
        Assert.Equal(rule, SeasonCalendar.ResolveHoliday(date, [rule]));
        Assert.Null(SeasonCalendar.ResolveHoliday(date.AddDays(-1), [rule]));
        Assert.Null(SeasonCalendar.ResolveHoliday(date.AddDays(1), [rule]));
    }

    [Fact]
    public void DragonBoat_MatchesTheRegularFifthMonthOnly()
    {
        var calendar = new System.Globalization.ChineseLunisolarCalendar();
        const int year = 2009;
        var leapMonth = calendar.GetLeapMonth(year);
        Assert.Equal(6, leapMonth);

        var leapDay = DateOnly.FromDateTime(calendar.ToDateTime(year, leapMonth, 5, 0, 0, 0, 0));
        var rule = new HolidayRule("dragon-boat", "端午", 1, 1, 1, 1, "holiday-theme")
        {
            LunarHoliday = LunarHoliday.DragonBoat,
        };
        Assert.Null(SeasonCalendar.ResolveHoliday(leapDay, [rule]));
        Assert.Null(SeasonCalendar.ResolveLunarHolidayDate(2200, LunarHoliday.DragonBoat));
    }

    [Fact]
    public async Task LunarHoliday_PersistsAlongsideFixedGregorianRules()
    {
        using var workspace = new TestWorkspace("lunar-holiday");
        workspace.InstallTestTheme("lunar-theme");
        workspace.InstallTestTheme("fixed-theme");
        var harness = SessionHarnessFactory.Create(workspace);
        var service = CreateService(workspace, harness);
        var lunar = new HolidayRule("lunar", "春节", 1, 1, 1, 1, "lunar-theme")
        {
            LunarHoliday = LunarHoliday.SpringFestival,
        };
        var fixedRule = new HolidayRule("fixed", "元旦", 1, 1, 1, 1, "fixed-theme");
        await service.SaveHolidaysAsync([lunar, fixedRule]);

        Assert.Equal(new[] { lunar, fixedRule }, await service.GetHolidaysAsync());
        Assert.Equal("lunar-theme", (await service.EvaluateAsync(new DateOnly(2026, 2, 17))).TargetThemeId);
        Assert.Equal("fixed-theme", (await service.EvaluateAsync(new DateOnly(2026, 1, 1))).TargetThemeId);
    }

    [Fact]
    public void CustomRule_SupportsCrossYearRange()
    {
        var rule = new SeasonRule(SeasonId.Winter, 11, 20, 1, 10, null);

        Assert.True(SeasonCalendar.IsInRange(new DateOnly(2026, 12, 25), 11, 20, 1, 10));
        Assert.True(SeasonCalendar.IsInRange(new DateOnly(2027, 1, 5), 11, 20, 1, 10));
        Assert.False(SeasonCalendar.IsInRange(new DateOnly(2027, 1, 11), 11, 20, 1, 10));
        Assert.False(SeasonCalendar.IsInRange(new DateOnly(2026, 11, 19), 11, 20, 1, 10));
        Assert.True(SeasonCalendar.IsValidRule(rule));
    }

    [Fact]
    public void MonthDayValidation_AllowsLeapDayOnlyWhereValid()
    {
        Assert.True(SeasonCalendar.IsValidMonthDay(2, 29));
        Assert.False(SeasonCalendar.IsValidMonthDay(2, 30));
        Assert.False(SeasonCalendar.IsValidMonthDay(4, 31));
        Assert.False(SeasonCalendar.IsValidMonthDay(13, 1));
        Assert.False(SeasonCalendar.IsValidMonthDay(0, 1));
    }

    [Fact]
    public async Task Evaluation_AppliesSeasonThemeAndDetectsUpToDate()
    {
        using var workspace = new TestWorkspace("season-apply");
        workspace.InstallTestTheme("winter-theme");
        workspace.InstallTestTheme("holiday-theme");
        var folder = workspace.CreateFolder("冬季课程");

        var harness = SessionHarnessFactory.Create(workspace);
        await harness.Session.InitializeAsync();
        await harness.Session.ScanAsync();
        var state = Assert.Single(harness.Session.Folders);
        await harness.Session.SetCategoryAsync(state.FolderId, CategoryId.Study);

        var service = CreateService(workspace, harness);
        await service.SaveRulesAsync(
        [
            new SeasonRule(SeasonId.Winter, 12, 1, 2, 29, "winter-theme"),
        ]);

        var evaluation = await service.EvaluateAsync(new DateOnly(2026, 12, 15));

        Assert.Equal("winter-theme", evaluation.TargetThemeId);
        Assert.Contains("冬季", evaluation.Reason);
        Assert.False(evaluation.TargetMissing);

        var result = await service.ApplyAsync(evaluation, applyToDesktop: true);

        Assert.True(result.Applied);
        Assert.True(result.ThemeSwitched);
        Assert.Equal(1, result.FoldersApplied);
        Assert.Equal("winter-theme", harness.Session.CurrentThemeId);

        var ini = DesktopIniReader.Read(folder);
        Assert.Equal(harness.Session.ThemeIconPaths[CategoryId.Study], ini.Icon!.IconPath);

        var check = await service.CheckStartupAsync(new DateOnly(2026, 12, 15));
        Assert.True(check.UpToDate);
    }

    [Fact]
    public async Task HolidayRule_OverridesSeason_AndManualOverrideWins()
    {
        using var workspace = new TestWorkspace("season-priority");
        workspace.InstallTestTheme("winter-theme");
        workspace.InstallTestTheme("holiday-theme");
        workspace.CreateFolder("课程");

        var harness = SessionHarnessFactory.Create(workspace);
        await harness.Session.InitializeAsync();
        await harness.Session.ScanAsync();

        var service = CreateService(workspace, harness);
        await service.SaveRulesAsync([new SeasonRule(SeasonId.Winter, 12, 1, 2, 29, "winter-theme")]);
        await service.SaveHolidaysAsync(
        [
            new HolidayRule("h1", "测试节", 12, 25, 12, 25, "holiday-theme"),
        ]);

        var holidayEvaluation = await service.EvaluateAsync(new DateOnly(2026, 12, 25));
        Assert.Equal("holiday-theme", holidayEvaluation.TargetThemeId);
        Assert.Contains("测试节", holidayEvaluation.Reason);

        await service.SetManualThemeAsync("winter-theme");
        var manualEvaluation = await service.EvaluateAsync(new DateOnly(2026, 12, 25));
        Assert.Equal("winter-theme", manualEvaluation.TargetThemeId);
        Assert.True(manualEvaluation.ManualOverride);
        Assert.Contains("手动锁定", manualEvaluation.Reason);
    }

    [Fact]
    public async Task MissingTheme_KeepsCurrentState()
    {
        using var workspace = new TestWorkspace("season-missing");
        workspace.InstallTestTheme("winter-theme");
        workspace.CreateFolder("课程");

        var harness = SessionHarnessFactory.Create(workspace);
        await harness.Session.InitializeAsync();
        await harness.Session.ScanAsync();

        var service = CreateService(workspace, harness);
        await service.SaveRulesAsync([new SeasonRule(SeasonId.Winter, 12, 1, 2, 29, "missing-theme")]);

        var evaluation = await service.EvaluateAsync(new DateOnly(2026, 12, 15));

        Assert.Null(evaluation.TargetThemeId);
        Assert.True(evaluation.TargetMissing);
        Assert.Contains("未安装", evaluation.Reason);
    }

    [Fact]
    public async Task StartupCheck_RespectsModePauseAndDailyPrompt()
    {
        using var workspace = new TestWorkspace("season-mode");
        workspace.InstallTestTheme("winter-theme");
        workspace.InstallTestTheme("holiday-theme");
        var folder = workspace.CreateFolder("课程");

        var harness = SessionHarnessFactory.Create(workspace);
        await harness.Session.InitializeAsync();
        await harness.Session.ScanAsync();
        var state = Assert.Single(harness.Session.Folders);
        await harness.Session.SetCategoryAsync(state.FolderId, CategoryId.Study);

        var service = CreateService(workspace, harness);
        await service.SaveRulesAsync([new SeasonRule(SeasonId.Winter, 12, 1, 2, 29, "winter-theme")]);
        var date = new DateOnly(2026, 12, 15);

        await service.SetModeAsync(SeasonSwitchMode.Auto);
        var auto = await service.CheckStartupAsync(date);
        Assert.True(auto.ShouldAutoApply);

        await service.SetPausedAsync(true);
        var paused = await service.CheckStartupAsync(date);
        Assert.False(paused.ShouldAutoApply);
        Assert.False(paused.ShouldPrompt);

        await service.SetPausedAsync(false);
        await service.SetModeAsync(SeasonSwitchMode.Remind);
        var remind = await service.CheckStartupAsync(date);
        Assert.True(remind.ShouldPrompt);

        await service.MarkPromptedAsync(date);
        var reminded = await service.CheckStartupAsync(date);
        Assert.False(reminded.ShouldPrompt);

        await service.SetModeAsync(SeasonSwitchMode.Off);
        var off = await service.CheckStartupAsync(date);
        Assert.False(off.ShouldAutoApply);
        Assert.False(off.ShouldPrompt);

        _ = folder;
    }

    private static SeasonThemeService CreateService(TestWorkspace workspace, SessionHarness harness) =>
        new(
            harness.Settings,
            harness.Themes,
            harness.Session,
            new SystemClock(),
            NullLogger<SeasonThemeService>.Instance);
}