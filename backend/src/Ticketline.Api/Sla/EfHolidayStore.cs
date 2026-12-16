using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Data;
using Ticketline.Api.Sla.Holidays;

namespace Ticketline.Api.Sla;

/// <summary>
/// Keeps bank holidays in the <c>holidays</c> table. When new holidays arrive, cached working calendars are
/// dropped so SLA clocks pick up the new holidays (the signal is optional, for hosts without the SLA services).
/// </summary>
public sealed class EfHolidayStore(TicketlineDbContext db, CalendarCacheSignal? calendarCache = null) : IHolidayStore
{
    public async Task<int> UpsertAsync(IReadOnlyCollection<HolidayRecord> holidays, CancellationToken ct)
    {
        if (holidays.Count == 0)
        {
            return 0;
        }

        var divisions = holidays.Select(h => h.Division).Distinct().ToList();
        var existing = await db.Holidays
            .Where(h => divisions.Contains(h.Division))
            .ToDictionaryAsync(h => (h.Division, h.Date), ct);

        var added = 0;
        foreach (var record in holidays.DistinctBy(h => (h.Division, h.Date)))
        {
            if (existing.TryGetValue((record.Division, record.Date), out var holiday))
            {
                // Only GOV.UK's own rows follow the feed; an admin's manual entry keeps its wording.
                if (holiday.Source == HolidaySource.GovUk && holiday.Title != record.Title)
                {
                    holiday.Title = record.Title;
                }
                continue;
            }

            db.Holidays.Add(new Holiday
            {
                Division = record.Division,
                Date = record.Date,
                Title = record.Title,
                Source = HolidaySource.GovUk,
            });
            added++;
        }

        await db.SaveChangesAsync(ct);
        if (added > 0)
        {
            calendarCache?.Invalidate();
        }
        return added;
    }

    public async Task<IReadOnlyList<HolidayRecord>> ForDivisionAsync(string division, CancellationToken ct) =>
        await db.Holidays
            .AsNoTracking()
            .Where(h => h.Division == division)
            .OrderBy(h => h.Date)
            .Select(h => new HolidayRecord(h.Division, h.Date, h.Title))
            .ToListAsync(ct);
}
