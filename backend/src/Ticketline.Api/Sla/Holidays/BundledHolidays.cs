namespace Ticketline.Api.Sla.Holidays;

/// <summary>The bank holidays shipped with the app (see <see cref="BundledHolidaySnapshot"/> for source and coverage).</summary>
public static class BundledHolidays
{
    private static readonly Lazy<IReadOnlyList<HolidayRecord>> Snapshot = new(() =>
        BundledHolidaySnapshot.Entries
            .Select(e => new HolidayRecord(e.Division, DateOnly.ParseExact(e.Date, "yyyy-MM-dd"), e.Title))
            .ToList());

    /// <summary>The day the snapshot was taken from GOV.UK.</summary>
    public static DateOnly FetchedOn => BundledHolidaySnapshot.FetchedOn;

    /// <summary>Every bundled holiday, for all divisions, oldest first within each division.</summary>
    public static IReadOnlyList<HolidayRecord> Load() => Snapshot.Value;

    /// <summary>
    /// Fills an empty store from the bundled snapshot so the business calendar works before the first
    /// successful download from GOV.UK (or with no internet at all). Does nothing once England and Wales
    /// has any holidays, so it never overwrites fresher data.
    /// </summary>
    /// <returns>How many holidays were added.</returns>
    public static async Task<int> SeedBundledAsync(IHolidayStore store, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(store);

        var existing = await store.ForDivisionAsync(HolidayDivisions.EnglandAndWales, ct);
        return existing.Count > 0 ? 0 : await store.UpsertAsync(Load().ToList(), ct);
    }
}
