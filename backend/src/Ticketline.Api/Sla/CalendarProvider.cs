using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using Ticketline.Api.Data;
using Ticketline.Api.Sla.Holidays;

namespace Ticketline.Api.Sla;

/// <summary>
/// Builds the <see cref="WorkingCalendar"/> an SLA clock counts against: a team's business calendar plus the bank
/// holidays for its division. Calendars are cached for <see cref="CacheFor"/>; anything that changes holidays or
/// calendars calls <see cref="CalendarCacheSignal.Invalidate"/> so the next read rebuilds them.
/// </summary>
public sealed class CalendarProvider(
    TicketlineDbContext db,
    IHolidayStore holidays,
    IMemoryCache cache,
    CalendarCacheSignal signal) : ISlaCalendars
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromHours(1);

    /// <summary>The calendar for a team's tickets. Tickets with no team (or an unknown one) use the default UK calendar.</summary>
    public async Task<WorkingCalendar> ForTeamAsync(int? teamId, CancellationToken ct)
    {
        var calendarId = teamId is null
            ? null
            : await db.Teams.AsNoTracking().Where(t => t.Id == teamId).Select(t => (int?)t.CalendarId).SingleOrDefaultAsync(ct);
        return await ForCalendarAsync(calendarId ?? CalendarIds.UkEnglandAndWales, ct);
    }

    /// <summary>The calendar for a ticket, from the team whose queue it sits in.</summary>
    public async Task<WorkingCalendar> ForTicketAsync(int ticketId, CancellationToken ct)
    {
        var teamId = await db.Tickets.AsNoTracking().Where(t => t.Id == ticketId).Select(t => t.TeamId).SingleOrDefaultAsync(ct);
        return await ForTeamAsync(teamId, ct);
    }

    public async Task<WorkingCalendar> ForCalendarAsync(int calendarId, CancellationToken ct)
    {
        if (cache.TryGetValue(CacheKey(calendarId), out WorkingCalendar? cached) && cached is not null)
        {
            return cached;
        }

        // Take the token before reading, so a refresh that lands mid-build still evicts what this builds.
        var changed = signal.Token;
        var calendar = await BuildAsync(calendarId, ct);

        using (var entry = cache.CreateEntry(CacheKey(calendarId)))
        {
            entry.Value = calendar;
            entry.AbsoluteExpirationRelativeToNow = CacheFor;
            entry.AddExpirationToken(changed);
        }

        return calendar;
    }

    private async Task<WorkingCalendar> BuildAsync(int calendarId, CancellationToken ct)
    {
        var row = await db.BusinessCalendars.AsNoTracking().SingleOrDefaultAsync(c => c.Id == calendarId, ct);
        if (row is null && calendarId != CalendarIds.UkEnglandAndWales)
        {
            row = await db.BusinessCalendars.AsNoTracking().SingleOrDefaultAsync(c => c.Id == CalendarIds.UkEnglandAndWales, ct);
        }

        if (row is null)
        {
            throw new InvalidOperationException($"Business calendar {calendarId} doesn't exist, and neither does the default one.");
        }

        return Build(row, await holidays.ForDivisionAsync(row.HolidayDivision, ct));
    }

    /// <summary>The working calendar for a stored (or about to be stored) set of working hours and its division's holidays.</summary>
    public static WorkingCalendar Build(BusinessCalendar row, IEnumerable<HolidayRecord> holidays)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(holidays);
        return new WorkingCalendar(
            TimeZoneInfo.FindSystemTimeZoneById(row.TimeZoneId),
            Enum.GetValues<DayOfWeek>().Where(day => row.WorkDays.Includes(day)).ToHashSet(),
            row.OpensAt,
            row.ClosesAt,
            holidays.Select(h => h.Date).ToHashSet());
    }

    private static string CacheKey(int calendarId) => $"sla:calendar:{calendarId}";
}

/// <summary>Evicts every cached <see cref="WorkingCalendar"/> at once, e.g. after the bank holidays are refreshed.</summary>
public sealed class CalendarCacheSignal
{
    private CancellationTokenSource _source = new();

    public IChangeToken Token => new CancellationChangeToken(Volatile.Read(ref _source).Token);

    public void Invalidate() => Interlocked.Exchange(ref _source, new CancellationTokenSource()).Cancel();
}
