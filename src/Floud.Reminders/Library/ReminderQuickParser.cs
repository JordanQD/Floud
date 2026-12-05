using System.Globalization;
using System.Text.RegularExpressions;

namespace Floud.Reminders.Library;

public sealed record QuickReminderParseResult(
    string Title,
    DateOnly? Date,
    TimeOnly? Time,
    int Priority,
    long? RepeatFrequency,
    long? RepeatInterval,
    long[]? DaysOfWeek)
{
    public bool Understood => Date.HasValue || Time.HasValue || Priority != 0 || RepeatFrequency.HasValue;
}

public static partial class ReminderQuickParser
{
    private static readonly long[] Weekdays = [2, 3, 4, 5, 6];
    private static readonly long[] Weekends = [1, 7];

    public static QuickReminderParseResult Parse(string input, DateTime? referenceNow = null)
    {
        DateTime now = referenceNow ?? DateTime.Now;
        DateOnly today = DateOnly.FromDateTime(now);
        string raw = input.Trim();
        if (raw.Length == 0)
            return new(string.Empty, null, null, 0, null, null, null);

        string line = raw;
        int priority = 0;

        // 1. Priority: leading or trailing ! / !! / !!! (or full-width ！)
        var bangMatch = BangRegex().Match(line);
        if (bangMatch.Success)
        {
            string marks = bangMatch.Groups[1].Success ? bangMatch.Groups[1].Value : bangMatch.Groups[2].Value;
            priority = Math.Clamp(marks.Length, 1, 3);
            line = (line[..bangMatch.Index] + " " + line[(bangMatch.Index + bangMatch.Length)..]).Trim();
        }

        // 2. Repeat patterns (Chinese + English)
        long? repeatFreq = null;
        long? repeatInterval = null;
        long[]? daysOfWeek = null;

        if (TryConsume(ref line, EveryNEnRegex(), out Match everyEn))
        {
            int n = int.Parse(everyEn.Groups[1].Value, CultureInfo.InvariantCulture);
            string unit = everyEn.Groups[2].Value.ToLowerInvariant();
            repeatInterval = Math.Clamp(n, 1, 1000);
            repeatFreq = unit switch
            {
                "hour" or "hours" => 4,
                "day" or "days" => 0,
                "week" or "weeks" => 1,
                "month" or "months" => 2,
                "year" or "years" => 3,
                _ => null,
            };
        }
        else if (TryConsume(ref line, EveryNZhRegex(), out Match everyZh))
        {
            int n = int.Parse(everyZh.Groups[1].Value, CultureInfo.InvariantCulture);
            string unit = everyZh.Groups[2].Value;
            repeatInterval = Math.Clamp(n, 1, 1000);
            repeatFreq = unit switch
            {
                "小时" => 4,
                "天" or "日" => 0,
                "周" or "星期" => 1,
                "个月" or "月" => 2,
                "年" => 3,
                _ => null,
            };
        }
        else if (TryConsume(ref line, RepeatKeywordRegex(), out Match repKw))
        {
            string kw = repKw.Value.Trim().ToLowerInvariant();
            switch (kw)
            {
                case "每小时":
                case "hourly":
                case "every hour":
                    repeatFreq = 4; repeatInterval = 1; break;
                case "每天":
                case "每日":
                case "daily":
                case "every day":
                    repeatFreq = 0; repeatInterval = 1; break;
                case "每个工作日":
                case "工作日":
                case "weekdays":
                case "every weekday":
                    repeatFreq = 1; repeatInterval = 1; daysOfWeek = Weekdays; break;
                case "每个周末":
                case "每周末":
                case "weekends":
                case "every weekend":
                    repeatFreq = 1; repeatInterval = 1; daysOfWeek = Weekends; break;
                case "每两周":
                case "biweekly":
                case "every 2 weeks":
                    repeatFreq = 1; repeatInterval = 2; break;
                case "每周":
                case "每星期":
                case "weekly":
                case "every week":
                    repeatFreq = 1; repeatInterval = 1; break;
                case "每月":
                case "每个月":
                case "monthly":
                case "every month":
                    repeatFreq = 2; repeatInterval = 1; break;
                case "每年":
                case "yearly":
                case "every year":
                    repeatFreq = 3; repeatInterval = 1; break;
            }
        }

        // 3. Date patterns (Chinese + English + ISO/M月D日)
        DateOnly? date = null;
        if (TryConsume(ref line, IsoDateRegex(), out Match isoDate))
        {
            int y = int.Parse(isoDate.Groups[1].Value, CultureInfo.InvariantCulture);
            int m = int.Parse(isoDate.Groups[2].Value, CultureInfo.InvariantCulture);
            int d = int.Parse(isoDate.Groups[3].Value, CultureInfo.InvariantCulture);
            if (TryCreateDate(y, m, d, out DateOnly parsed))
                date = parsed;
        }
        else if (TryConsume(ref line, ZhMonthDayRegex(), out Match zhMd))
        {
            int m = int.Parse(zhMd.Groups[1].Value, CultureInfo.InvariantCulture);
            int d = int.Parse(zhMd.Groups[2].Value, CultureInfo.InvariantCulture);
            int y = today.Year;
            if (TryCreateDate(y, m, d, out DateOnly parsed))
            {
                if (parsed < today && TryCreateDate(y + 1, m, d, out DateOnly nextYear))
                    parsed = nextYear;
                date = parsed;
            }
        }
        else if (TryConsume(ref line, RelativeDayRegex(), out Match relDay))
        {
            string word = relDay.Value.Trim().ToLowerInvariant();
            date = word switch
            {
                "今天" or "今日" or "today" => today,
                "明天" or "明日" or "tomorrow" or "tmr" => today.AddDays(1),
                "后天" => today.AddDays(2),
                _ => null,
            };
        }
        else if (TryConsume(ref line, ZhWeekdayRegex(), out Match zhWd))
        {
            bool nextWeek = zhWd.Groups[1].Value == "下";
            DayOfWeek target = ParseZhWeekday(zhWd.Groups[2].Value);
            date = NextWeekday(today, target, forceNextWeek: nextWeek);
        }
        else if (TryConsume(ref line, EnWeekdayRegex(), out Match enWd))
        {
            bool nextWeek = enWd.Groups[1].Success;
            DayOfWeek target = ParseEnWeekday(enWd.Groups[2].Value);
            date = NextWeekday(today, target, forceNextWeek: nextWeek);
        }

        // 4. Time patterns (Chinese + 12h am/pm + 24h HH:mm)
        TimeOnly? time = null;
        if (TryConsume(ref line, ZhTimeRegex(), out Match zhTime))
        {
            string period = zhTime.Groups[1].Value;
            int hour = int.Parse(zhTime.Groups[2].Value, CultureInfo.InvariantCulture);
            int minute = zhTime.Groups[3].Success
                ? int.Parse(zhTime.Groups[3].Value, CultureInfo.InvariantCulture)
                : zhTime.Groups[4].Success ? 30 : 0;
            hour = AdjustZhHour(hour, period);
            if (hour is >= 0 and <= 23 && minute is >= 0 and <= 59)
                time = new TimeOnly(hour, minute);
        }
        else if (TryConsume(ref line, En12hTimeRegex(), out Match en12h))
        {
            int hour = int.Parse(en12h.Groups[1].Value, CultureInfo.InvariantCulture);
            int minute = en12h.Groups[2].Success ? int.Parse(en12h.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
            bool isPm = en12h.Groups[3].Value.Equals("pm", StringComparison.OrdinalIgnoreCase);
            if (hour is >= 1 and <= 12 && minute is >= 0 and <= 59)
            {
                if (isPm && hour != 12) hour += 12;
                else if (!isPm && hour == 12) hour = 0;
                time = new TimeOnly(hour, minute);
            }
        }
        else if (TryConsume(ref line, Time24hRegex(), out Match t24))
        {
            int hour = int.Parse(t24.Groups[1].Value, CultureInfo.InvariantCulture);
            int minute = int.Parse(t24.Groups[2].Value, CultureInfo.InvariantCulture);
            if (hour is >= 0 and <= 23 && minute is >= 0 and <= 59)
                time = new TimeOnly(hour, minute);
        }

        // If a time or repeat was recognized without a date, anchor on today (or tomorrow if time already passed).
        if (time.HasValue && !date.HasValue)
            date = time.Value <= TimeOnly.FromDateTime(now) ? today.AddDays(1) : today;
        else if (repeatFreq.HasValue && !date.HasValue)
            date = today;

        string cleanTitle = CollapseWhitespaceRegex().Replace(line, " ").Trim();
        if (cleanTitle.Length == 0)
            cleanTitle = raw;

        return new QuickReminderParseResult(cleanTitle, date, time, priority, repeatFreq, repeatInterval, daysOfWeek);
    }

    private static bool TryConsume(ref string line, Regex regex, out Match match)
    {
        match = regex.Match(line);
        if (!match.Success)
            return false;

        line = (line[..match.Index] + " " + line[(match.Index + match.Length)..]).Trim();
        return true;
    }

    private static bool TryCreateDate(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (year is < 1970 or > 2100 || month is < 1 or > 12)
            return false;
        if (day < 1 || day > DateTime.DaysInMonth(year, month))
            return false;
        date = new DateOnly(year, month, day);
        return true;
    }

    private static int AdjustZhHour(int hour, string period)
    {
        if (period is "下午" or "晚上" or "傍晚" or "今晚" && hour is >= 1 and <= 11)
            return hour + 12;
        if (period is "中午" && hour is >= 1 and <= 5)
            return hour + 12;
        if (period is "凌晨" && hour == 12)
            return 0;
        return hour;
    }

    private static DayOfWeek ParseZhWeekday(string digit) => digit switch
    {
        "一" => DayOfWeek.Monday,
        "二" => DayOfWeek.Tuesday,
        "三" => DayOfWeek.Wednesday,
        "四" => DayOfWeek.Thursday,
        "五" => DayOfWeek.Friday,
        "六" => DayOfWeek.Saturday,
        _ => DayOfWeek.Sunday,
    };

    private static DayOfWeek ParseEnWeekday(string word) => word.ToLowerInvariant()[..3] switch
    {
        "mon" => DayOfWeek.Monday,
        "tue" => DayOfWeek.Tuesday,
        "wed" => DayOfWeek.Wednesday,
        "thu" => DayOfWeek.Thursday,
        "fri" => DayOfWeek.Friday,
        "sat" => DayOfWeek.Saturday,
        _ => DayOfWeek.Sunday,
    };

    private static DateOnly NextWeekday(DateOnly today, DayOfWeek target, bool forceNextWeek)
    {
        int diff = ((int)target - (int)today.DayOfWeek + 7) % 7;
        if (diff == 0)
            diff = 7;
        if (forceNextWeek && diff < 7)
            diff += 7;
        return today.AddDays(diff);
    }

    [GeneratedRegex(@"^([!！]{1,3})\s+|\s+([!！]{1,3})$")]
    private static partial Regex BangRegex();

    [GeneratedRegex(@"\bevery\s+(\d+)\s+(hours?|days?|weeks?|months?|years?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex EveryNEnRegex();

    [GeneratedRegex(@"每\s*(\d+)\s*(小时|天|日|周|星期|个月|月|年)")]
    private static partial Regex EveryNZhRegex();

    [GeneratedRegex(@"(?:每个工作日|每个周末|每周末|每两周|每小时|每天|每日|工作日|每星期|每周|每个月|每月|每年|\b(?:hourly|daily|weekdays|weekends|biweekly|weekly|monthly|yearly|every\s+(?:hour|day|weekday|weekend|2\s+weeks|week|month|year))\b)", RegexOptions.IgnoreCase)]
    private static partial Regex RepeatKeywordRegex();

    [GeneratedRegex(@"\b(\d{4})[-/](\d{1,2})[-/](\d{1,2})\b")]
    private static partial Regex IsoDateRegex();

    [GeneratedRegex(@"(\d{1,2})月(\d{1,2})[日号]")]
    private static partial Regex ZhMonthDayRegex();

    [GeneratedRegex(@"(?:今天|今日|明天|明日|后天|\b(?:today|tomorrow|tmr)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex RelativeDayRegex();

    [GeneratedRegex(@"(下)?(?:周|星期)([一二三四五六日天])")]
    private static partial Regex ZhWeekdayRegex();

    [GeneratedRegex(@"\b(?:(next)\s+)?(monday|mon|tuesday|tues|tue|wednesday|wed|thursday|thur|thu|friday|fri|saturday|sat|sunday|sun)\b", RegexOptions.IgnoreCase)]
    private static partial Regex EnWeekdayRegex();

    [GeneratedRegex(@"(凌晨|早上|上午|中午|下午|傍晚|晚上|今晚)?\s*(\d{1,2})\s*[点时](?:(\d{1,2})分?|(半))?")]
    private static partial Regex ZhTimeRegex();

    [GeneratedRegex(@"\b(\d{1,2})(?::(\d{2}))?\s*(am|pm)\b", RegexOptions.IgnoreCase)]
    private static partial Regex En12hTimeRegex();

    [GeneratedRegex(@"\b(?:at\s+)?(\d{1,2}):(\d{2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex Time24hRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex CollapseWhitespaceRegex();
}
