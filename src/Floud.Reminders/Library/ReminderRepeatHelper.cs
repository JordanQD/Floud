using System.Globalization;

namespace Floud.Reminders.Library;

public sealed record ReminderRepeatPreset(
    string Key,
    string ResourceKey,
    long? Frequency,
    long? Interval,
    long[]? DaysOfWeek = null);

public sealed record ReminderEarlyAlertPreset(string Key, string ResourceKey, long? Count, long? Unit);

public static class ReminderRepeatHelper
{
    public static readonly long[] Weekdays = [2, 3, 4, 5, 6];
    public static readonly long[] Weekends = [1, 7];

    public static readonly IReadOnlyList<ReminderRepeatPreset> Presets = new ReminderRepeatPreset[]
    {
        new("never", "RepeatNever", null, null),
        new("4:1", "RepeatHourly", 4, 1),
        new("0:1", "RepeatDaily", 0, 1),
        new("weekdays", "RepeatWeekdays", 1, 1, Weekdays),
        new("weekends", "RepeatWeekends", 1, 1, Weekends),
        new("1:1", "RepeatWeekly", 1, 1),
        new("1:2", "RepeatBiweekly", 1, 2),
        new("2:1", "RepeatMonthly", 2, 1),
        new("2:3", "RepeatEvery3Months", 2, 3),
        new("2:6", "RepeatEvery6Months", 2, 6),
        new("3:1", "RepeatYearly", 3, 1),
        new("custom", "RepeatCustom", null, null),
    };

    public static readonly IReadOnlyList<ReminderEarlyAlertPreset> EarlyAlertPresets = new ReminderEarlyAlertPreset[]
    {
        new("none", "EarlyAlertNone", null, null),
        new("5:0", "EarlyAlert5Min", 5, 0),
        new("15:0", "EarlyAlert15Min", 15, 0),
        new("30:0", "EarlyAlert30Min", 30, 0),
        new("1:1", "EarlyAlert1Hour", 1, 1),
        new("2:1", "EarlyAlert2Hours", 2, 1),
        new("1:2", "EarlyAlert1Day", 1, 2),
        new("2:2", "EarlyAlert2Days", 2, 2),
        new("1:3", "EarlyAlert1Week", 1, 3),
        new("1:4", "EarlyAlert1Month", 1, 4),
    };

    public static string MatchPresetKey(long? frequency, long? interval, IReadOnlyList<long>? daysOfWeek,
        IReadOnlyList<string>? otherFields = null)
    {
        if (!frequency.HasValue)
            return "never";
        if (otherFields is { Count: > 0 })
            return "custom";

        long step = interval ?? 1;
        if (daysOfWeek is { Count: > 0 })
        {
            if (frequency != 1 || step != 1)
                return "custom";
            if (SameDays(daysOfWeek, Weekdays))
                return "weekdays";
            if (SameDays(daysOfWeek, Weekends))
                return "weekends";
            return "custom";
        }

        string candidate = $"{frequency.Value}:{step}";
        foreach (var preset in Presets)
        {
            if (preset.Key == candidate && preset.Frequency.HasValue && preset.DaysOfWeek is null)
                return preset.Key;
        }
        return "custom";
    }

    public static int FindEarlyAlertIndex(long? count, long? unit)
    {
        if (!count.HasValue || !unit.HasValue)
            return 0;
        for (int i = 1; i < EarlyAlertPresets.Count; i++)
        {
            if (EarlyAlertPresets[i].Count == count && EarlyAlertPresets[i].Unit == unit)
                return i;
        }
        return 0;
    }

    public static string FormatRepeatShort(long? frequency, long? interval, IReadOnlyList<long>? daysOfWeek,
        Func<string, string> text)
    {
        if (!frequency.HasValue)
            return string.Empty;

        long step = interval ?? 1;
        if (frequency == 1 && step == 1 && daysOfWeek is { Count: > 0 })
        {
            if (SameDays(daysOfWeek, Weekdays))
                return text("RepeatWeekdays");
            if (SameDays(daysOfWeek, Weekends))
                return text("RepeatWeekends");
            var names = daysOfWeek
                .Where(d => d is >= 1 and <= 7)
                .OrderBy(d => d)
                .Select(d => CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedDayNames[(int)d - 1]);
            return string.Join(", ", names);
        }

        if (step == 1)
        {
            return frequency.Value switch
            {
                0 => text("RepeatDaily"),
                1 => text("RepeatWeekly"),
                2 => text("RepeatMonthly"),
                3 => text("RepeatYearly"),
                4 => text("RepeatHourly"),
                _ => text("RepeatGeneric"),
            };
        }

        if (frequency == 1 && step == 2) return text("RepeatBiweekly");
        if (frequency == 2 && step == 3) return text("RepeatEvery3Months");
        if (frequency == 2 && step == 6) return text("RepeatEvery6Months");

        string key = frequency.Value switch
        {
            0 => "RepeatEveryNDays",
            1 => "RepeatEveryNWeeks",
            2 => "RepeatEveryNMonths",
            3 => "RepeatEveryNYears",
            4 => "RepeatEveryNHours",
            _ => "RepeatGeneric",
        };
        string template = text(key);
        return template.Contains("{0}", StringComparison.Ordinal)
            ? string.Format(CultureInfo.CurrentCulture, template, step)
            : template;
    }

    public static bool SameDays(IReadOnlyList<long> a, IReadOnlyList<long> b)
    {
        if (a.Count != b.Count)
            return false;
        var sa = a.OrderBy(x => x).ToArray();
        var sb = b.OrderBy(x => x).ToArray();
        for (int i = 0; i < sa.Length; i++)
        {
            if (sa[i] != sb[i])
                return false;
        }
        return true;
    }
}
