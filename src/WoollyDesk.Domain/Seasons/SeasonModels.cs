namespace WoollyDesk.Domain.Seasons;

public enum SeasonId
{
    Spring,
    Summer,
    Autumn,
    Winter,
}

public enum SeasonSwitchMode
{
    Remind,
    Auto,
    Off,
}

public sealed record SeasonRule(
    SeasonId Season,
    int StartMonth,
    int StartDay,
    int EndMonth,
    int EndDay,
    string? ThemeId);

public sealed record HolidayRule(
    string Id,
    string Name,
    int StartMonth,
    int StartDay,
    int EndMonth,
    int EndDay,
    string? ThemeId);

public static class SeasonCalendar
{
    /// <summary>
    /// 默认季节日期：春 3/1–5/31、夏 6/1–8/31、秋 9/1–11/30、冬 12/1–次年 2 月底。
    /// 冬季结束日使用 2/29，以覆盖闰年；非闰年 2/29 不存在，实际到 2/28。
    /// </summary>
    public static IReadOnlyList<SeasonRule> CreateDefaultRules() =>
    [
        new(SeasonId.Spring, 3, 1, 5, 31, null),
        new(SeasonId.Summer, 6, 1, 8, 31, null),
        new(SeasonId.Autumn, 9, 1, 11, 30, null),
        new(SeasonId.Winter, 12, 1, 2, 29, null),
    ];

    public static string DisplayName(SeasonId season) => season switch
    {
        SeasonId.Spring => "春季",
        SeasonId.Summer => "夏季",
        SeasonId.Autumn => "秋季",
        SeasonId.Winter => "冬季",
        _ => season.ToString(),
    };

    public static SeasonRule? ResolveSeason(DateOnly date, IReadOnlyList<SeasonRule> rules) =>
        rules.FirstOrDefault(rule => IsInRange(date, rule.StartMonth, rule.StartDay, rule.EndMonth, rule.EndDay));

    public static HolidayRule? ResolveHoliday(DateOnly date, IReadOnlyList<HolidayRule> holidays) =>
        holidays.FirstOrDefault(rule => IsInRange(date, rule.StartMonth, rule.StartDay, rule.EndMonth, rule.EndDay));

    public static bool IsInRange(DateOnly date, int startMonth, int startDay, int endMonth, int endDay)
    {
        var start = (startMonth * 100) + startDay;
        var end = (endMonth * 100) + endDay;
        var current = (date.Month * 100) + date.Day;

        return start <= end
            ? current >= start && current <= end
            : current >= start || current <= end;
    }

    public static bool IsValidRule(SeasonRule rule) =>
        IsValidMonthDay(rule.StartMonth, rule.StartDay) &&
        IsValidMonthDay(rule.EndMonth, rule.EndDay);

    public static bool IsValidHoliday(HolidayRule rule) =>
        !string.IsNullOrWhiteSpace(rule.Name) &&
        rule.Name.Length <= 40 &&
        IsValidMonthDay(rule.StartMonth, rule.StartDay) &&
        IsValidMonthDay(rule.EndMonth, rule.EndDay);

    public static bool IsValidMonthDay(int month, int day) =>
        month is >= 1 and <= 12 &&
        day >= 1 &&
        day <= DateTime.DaysInMonth(2024, month); // 允许 2/29，覆盖闰年
}