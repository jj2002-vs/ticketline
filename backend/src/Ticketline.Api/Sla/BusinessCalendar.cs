namespace Ticketline.Api.Sla;

/// <summary>Which days of the week a calendar works. Stored as one number (a bitmask).</summary>
[Flags]
public enum WorkWeek
{
    None = 0,
    Monday = 1,
    Tuesday = 2,
    Wednesday = 4,
    Thursday = 8,
    Friday = 16,
    Saturday = 32,
    Sunday = 64,
    Weekdays = Monday | Tuesday | Wednesday | Thursday | Friday,
}

public static class WorkWeekExtensions
{
    public static bool Includes(this WorkWeek week, DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => week.HasFlag(WorkWeek.Monday),
        DayOfWeek.Tuesday => week.HasFlag(WorkWeek.Tuesday),
        DayOfWeek.Wednesday => week.HasFlag(WorkWeek.Wednesday),
        DayOfWeek.Thursday => week.HasFlag(WorkWeek.Thursday),
        DayOfWeek.Friday => week.HasFlag(WorkWeek.Friday),
        DayOfWeek.Saturday => week.HasFlag(WorkWeek.Saturday),
        DayOfWeek.Sunday => week.HasFlag(WorkWeek.Sunday),
        _ => false,
    };
}

/// <summary>
/// Working hours for SLA clocks: which days, what time the desk opens and closes (local time in
/// <see cref="TimeZoneId"/>), and which bank-holiday list applies.
/// </summary>
public sealed class BusinessCalendar
{
    public int Id { get; set; }

    public required string Name { get; set; }

    /// <summary>An IANA time zone such as "Europe/London" (works on Windows and Linux since .NET 6).</summary>
    public required string TimeZoneId { get; set; }

    /// <summary>The GOV.UK bank-holiday division, e.g. "england-and-wales", "scotland" or "northern-ireland".</summary>
    public required string HolidayDivision { get; set; }

    public WorkWeek WorkDays { get; set; } = WorkWeek.Weekdays;

    public TimeOnly OpensAt { get; set; }
    public TimeOnly ClosesAt { get; set; }
}

public static class CalendarIds
{
    public const int UkEnglandAndWales = 1;
}
