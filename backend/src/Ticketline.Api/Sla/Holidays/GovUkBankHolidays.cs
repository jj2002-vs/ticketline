using System.Globalization;
using System.Text.Json;

namespace Ticketline.Api.Sla.Holidays;

/// <summary>
/// Reads the GOV.UK bank holidays feed (https://www.gov.uk/bank-holidays.json). Its shape is:
/// <code>
/// { "england-and-wales": { "division": "england-and-wales",
///                          "events": [ { "title": "Boxing Day", "date": "2026-12-28", "notes": "Substitute day", "bunting": true } ] },
///   "scotland": { ... }, "northern-ireland": { ... } }
/// </code>
/// </summary>
public static class GovUkBankHolidays
{
    /// <summary>
    /// More bank holidays than any part of the UK has in a year (a jubilee year brings Northern Ireland to about a
    /// dozen). A feed with more isn't GOV.UK's real list, and since stored holidays are never deleted, accepting it
    /// would take those days out of every working calendar for good.
    /// </summary>
    public const int MaxPerYear = 20;

    /// <summary>
    /// Parses every division in the feed. Unknown fields are ignored, a note such as "Substitute day" is folded
    /// into the title ("Boxing Day (substitute day)"), and a repeated division + date keeps its first entry.
    /// </summary>
    /// <exception cref="FormatException">
    /// The text isn't JSON in the feed's shape, it holds no holidays, or one division has more than <see cref="MaxPerYear"/> in a year.
    /// </exception>
    public static IReadOnlyList<HolidayRecord> Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw Invalid("it isn't valid JSON", ex);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw Invalid("the top level isn't an object of divisions");
            }

            var holidays = new List<HolidayRecord>();
            var seen = new HashSet<(string, DateOnly)>();

            foreach (var divisionProperty in document.RootElement.EnumerateObject())
            {
                // A division is an object with an "events" list. Anything else at the top level is a field
                // this code doesn't know about (e.g. metadata GOV.UK might add) and is skipped.
                var division = divisionProperty.Value;
                if (division.ValueKind != JsonValueKind.Object
                    || !division.TryGetProperty("events", out var events)
                    || events.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var divisionName = division.TryGetProperty("division", out var name) && name.ValueKind == JsonValueKind.String
                    ? name.GetString()!.Trim()
                    : divisionProperty.Name;
                if (divisionName.Length == 0)
                {
                    divisionName = divisionProperty.Name;
                }

                foreach (var holiday in events.EnumerateArray())
                {
                    var record = ReadEvent(divisionName, holiday);
                    if (seen.Add((record.Division, record.Date)))
                    {
                        holidays.Add(record);
                    }
                }
            }

            if (holidays.Count == 0)
            {
                throw Invalid("it lists no holidays");
            }

            if (holidays.GroupBy(h => (h.Division, h.Date.Year)).FirstOrDefault(year => year.Count() > MaxPerYear) is { } crowded)
            {
                throw Invalid($"\"{crowded.Key.Division}\" has {crowded.Count()} holidays in {crowded.Key.Year}, more than any real year");
            }

            return holidays
                .OrderBy(h => h.Division, StringComparer.Ordinal)
                .ThenBy(h => h.Date)
                .ToList();
        }
    }

    private static HolidayRecord ReadEvent(string division, JsonElement holiday)
    {
        if (holiday.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"an event in \"{division}\" isn't an object");
        }

        var title = holiday.TryGetProperty("title", out var titleElement) && titleElement.ValueKind == JsonValueKind.String
            ? titleElement.GetString()!.Trim()
            : "";
        if (title.Length == 0)
        {
            throw Invalid($"an event in \"{division}\" has no title");
        }

        var dateText = holiday.TryGetProperty("date", out var dateElement) && dateElement.ValueKind == JsonValueKind.String
            ? dateElement.GetString()
            : null;
        if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw Invalid($"\"{title}\" in \"{division}\" has no valid yyyy-MM-dd date");
        }

        var notes = holiday.TryGetProperty("notes", out var notesElement) && notesElement.ValueKind == JsonValueKind.String
            ? notesElement.GetString()!.Trim()
            : "";

        return new HolidayRecord(division, date, notes.Length == 0 ? title : $"{title} ({notes.ToLowerInvariant()})");
    }

    private static FormatException Invalid(string reason, Exception? inner = null) =>
        new($"The GOV.UK bank holidays feed couldn't be read: {reason}.", inner);
}
