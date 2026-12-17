namespace Ticketline.Api.Sla.Holidays;

/// <summary>One bank holiday in one part of the UK.</summary>
/// <param name="Division">GOV.UK's division key, e.g. <c>england-and-wales</c> (see <see cref="HolidayDivisions"/>).</param>
/// <param name="Date">The day off (substitute days are listed on the day actually taken).</param>
/// <param name="Title">As published, e.g. "Easter Monday" or "Christmas Day (substitute day)".</param>
public sealed record HolidayRecord(string Division, DateOnly Date, string Title);

/// <summary>The divisions GOV.UK publishes bank holidays for.</summary>
public static class HolidayDivisions
{
    public const string EnglandAndWales = "england-and-wales";
    public const string Scotland = "scotland";
    public const string NorthernIreland = "northern-ireland";

    public static readonly IReadOnlyList<string> All = [EnglandAndWales, Scotland, NorthernIreland];
}

/// <summary>Where bank holidays are kept. The EF Core implementation lives with the data model.</summary>
public interface IHolidayStore
{
    /// <summary>
    /// Adds holidays that aren't stored yet (matched on division and date) and updates the titles of ones that are.
    /// Never deletes: GOV.UK drops old years from its feed, but past SLA calculations still need them.
    /// </summary>
    /// <returns>How many holidays were added.</returns>
    Task<int> UpsertAsync(IReadOnlyCollection<HolidayRecord> holidays, CancellationToken ct);

    /// <summary>Every stored holiday for one division, oldest first.</summary>
    Task<IReadOnlyList<HolidayRecord>> ForDivisionAsync(string division, CancellationToken ct);
}
