using Ticketline.Api.Sla;

namespace Ticketline.Api.Tests.Sla.Rules;

/// <summary>
/// Shared calendar and time helpers for the SLA rules tests. All dates are in 2027:
/// Mon 14 – Fri 18 June, Mon 21 – Wed 23 June, the Early May bank holiday (Mon 3 May),
/// Christmas (bank holidays Mon 27 and Tue 28 Dec) and the spring clock change (Sun 28 March).
/// </summary>
internal static class RulesTestTime
{
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public static readonly WorkingCalendar Calendar = WorkingCalendar.UkEnglandAndWales(new HashSet<DateOnly>
    {
        new(2027, 5, 3),
        new(2027, 12, 27),
        new(2027, 12, 28),
    });

    /// <summary>An instant given as UK wall-clock time (GMT or BST as appropriate for the date).</summary>
    public static DateTimeOffset Uk(int month, int day, int hour, int minute = 0, int second = 0)
    {
        var local = new DateTime(2027, month, day, hour, minute, second, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, London.GetUtcOffset(local));
    }

    public static DateTimeOffset Utc(int month, int day, int hour, int minute = 0) =>
        new(2027, month, day, hour, minute, 0, TimeSpan.Zero);

    public static void Near(DateTimeOffset expected, DateTimeOffset? actual)
    {
        Assert.NotNull(actual);
        Assert.InRange((actual.Value - expected).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));
    }
}
