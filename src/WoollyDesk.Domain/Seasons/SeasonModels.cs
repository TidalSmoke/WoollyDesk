using System.Globalization;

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

public enum LunarHoliday
{
    None,
    SpringFestival,
    DragonBoat,
    MidAutumn,
}

public sealed record HolidayRule(
    string Id,
    string Name,
    int StartMonth,
    int StartDay,
    int EndMonth,
    int EndDay,
    string? ThemeId)
{
    public LunarHoliday LunarHoliday { get; init; }
}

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
        holidays.FirstOrDefault(rule => rule.LunarHoliday == LunarHoliday.None
            ? IsInRange(date, rule.StartMonth, rule.StartDay, rule.EndMonth, rule.EndDay)
            : ResolveLunarHolidayDate(date.Year, rule.LunarHoliday) == date);

    public static DateOnly? ResolveLunarHolidayDate(int year, LunarHoliday holiday)
    {
        var (month, day) = holiday switch
        {
            LunarHoliday.SpringFestival => (1, 1),
            LunarHoliday.DragonBoat => (5, 5),
            LunarHoliday.MidAutumn => (8, 15),
            _ => (0, 0),
        };

        var calendar = new ChineseLunisolarCalendar();
        if (month == 0 || year < calendar.GetYear(calendar.MinSupportedDateTime) ||
            year > calendar.GetYear(calendar.MaxSupportedDateTime))
        {
            return null;
        }

        // .NET 在正常月份之后插入闰月，后续月份的序号随之增加。
        var leapMonth = calendar.GetLeapMonth(year);
        var monthIndex = leapMonth > 0 && month >= leapMonth ? month + 1 : month;
        return DateOnly.FromDateTime(calendar.ToDateTime(year, monthIndex, day, 0, 0, 0, 0));
    }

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
        Enum.IsDefined(rule.LunarHoliday) &&
        (rule.LunarHoliday != LunarHoliday.None ||
            (IsValidMonthDay(rule.StartMonth, rule.StartDay) && IsValidMonthDay(rule.EndMonth, rule.EndDay)));

    public static bool IsValidMonthDay(int month, int day) =>
        month is >= 1 and <= 12 &&
        day >= 1 &&
        day <= DateTime.DaysInMonth(2024, month); // 允许 2/29，覆盖闰年
}