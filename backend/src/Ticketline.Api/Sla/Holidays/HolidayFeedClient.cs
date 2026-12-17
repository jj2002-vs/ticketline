namespace Ticketline.Api.Sla.Holidays;

/// <summary>
/// Downloads the GOV.UK bank holidays feed. Registered as a typed HttpClient by
/// <see cref="HolidayServiceCollectionExtensions.AddHolidayServices"/>, which sets the address
/// (<c>Holidays:FeedUrl</c>), a 10-second timeout and the User-Agent.
/// </summary>
public sealed class HolidayFeedClient(HttpClient http)
{
    public const string DefaultFeedUrl = "https://www.gov.uk/bank-holidays.json";

    /// <exception cref="HttpRequestException">GOV.UK answered with an error status or couldn't be reached.</exception>
    /// <exception cref="TaskCanceledException">The request timed out or was cancelled.</exception>
    /// <exception cref="FormatException">The response wasn't the feed's JSON.</exception>
    public async Task<IReadOnlyList<HolidayRecord>> FetchAsync(CancellationToken ct)
    {
        var address = http.BaseAddress ?? new Uri(DefaultFeedUrl);
        using var response = await http.GetAsync(address, ct);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct);
        return GovUkBankHolidays.Parse(json);
    }
}
