using Ticketline.Api.Sla.Holidays;

namespace Ticketline.Api.Tests.Sla.Holidays;

public sealed class GovUkBankHolidaysTests
{
    [Fact]
    public void Reads_every_division_and_event_in_the_feed()
    {
        var holidays = GovUkBankHolidays.Parse(BankHolidaysFixture.Sample2026);

        Assert.Equal(14, holidays.Count);
        Assert.Equal(8, holidays.Count(h => h.Division == HolidayDivisions.EnglandAndWales));
        Assert.Equal(4, holidays.Count(h => h.Division == HolidayDivisions.Scotland));
        Assert.Equal(2, holidays.Count(h => h.Division == HolidayDivisions.NorthernIreland));
        Assert.Contains(new HolidayRecord(HolidayDivisions.EnglandAndWales, new DateOnly(2026, 4, 6), "Easter Monday"), holidays);
        Assert.Contains(new HolidayRecord(HolidayDivisions.Scotland, new DateOnly(2026, 1, 2), "2nd January"), holidays);
    }

    [Fact]
    public void Folds_a_substitute_day_note_into_the_title()
    {
        var holidays = GovUkBankHolidays.Parse(BankHolidaysFixture.Sample2026);

        Assert.Contains(
            new HolidayRecord(HolidayDivisions.EnglandAndWales, new DateOnly(2026, 12, 28), "Boxing Day (substitute day)"),
            holidays);
        Assert.Contains(
            new HolidayRecord(HolidayDivisions.NorthernIreland, new DateOnly(2026, 7, 13), "Battle of the Boyne (Orangemen’s Day) (substitute day)"),
            holidays);
    }

    [Fact]
    public void Returns_holidays_sorted_by_division_then_date()
    {
        var holidays = GovUkBankHolidays.Parse(BankHolidaysFixture.Sample2026);

        var expected = holidays.OrderBy(h => h.Division, StringComparer.Ordinal).ThenBy(h => h.Date).ToList();
        Assert.Equal(expected, holidays);
    }

    [Fact]
    public void Ignores_fields_it_does_not_know()
    {
        const string json = """
            {
              "generated": "2026-12-16",
              "meta": { "source": "somewhere" },
              "england-and-wales": {
                "division": "england-and-wales",
                "colour": "green",
                "events": [ { "title": "Christmas Day", "date": "2026-12-25", "notes": "", "bunting": true, "emoji": "x" } ]
              }
            }
            """;

        var holiday = Assert.Single(GovUkBankHolidays.Parse(json));
        Assert.Equal(new HolidayRecord(HolidayDivisions.EnglandAndWales, new DateOnly(2026, 12, 25), "Christmas Day"), holiday);
    }

    [Fact]
    public void Uses_the_property_name_when_a_division_has_no_division_field()
    {
        const string json = """{ "scotland": { "events": [ { "title": "St Andrew’s Day", "date": "2027-11-30" } ] } }""";

        Assert.Equal(HolidayDivisions.Scotland, Assert.Single(GovUkBankHolidays.Parse(json)).Division);
    }

    [Fact]
    public void Keeps_the_first_of_two_entries_for_the_same_division_and_date()
    {
        const string json = """
            { "england-and-wales": { "division": "england-and-wales", "events": [
                { "title": "Christmas Day", "date": "2026-12-25" },
                { "title": "Duplicate", "date": "2026-12-25" } ] } }
            """;

        Assert.Equal("Christmas Day", Assert.Single(GovUkBankHolidays.Parse(json)).Title);
    }

    [Fact]
    public void Rejects_a_feed_with_more_holidays_in_a_year_than_any_real_one()
    {
        // Every day of January as a holiday: well-formed, but not GOV.UK's list. Stored holidays are never deleted, so
        // taking it would remove these days from every England and Wales calendar for good.
        var events = string.Join(",", Enumerable.Range(1, 31).Select(day => $$"""{ "title": "Day off", "date": "2027-01-{{day:00}}" }"""));
        var json = $$"""{ "england-and-wales": { "division": "england-and-wales", "events": [ {{events}} ] } }""";

        var error = Assert.Throws<FormatException>(() => GovUkBankHolidays.Parse(json));
        Assert.Contains("31 holidays in 2027", error.Message);

        // A busy real year is fine: Northern Ireland had 12 in 2022, the Platinum Jubilee year.
        var busy = string.Join(",", Enumerable.Range(1, 12).Select(month => $$"""{ "title": "Day off", "date": "2022-{{month:00}}-01" }"""));
        Assert.Equal(12, GovUkBankHolidays.Parse($$"""{ "northern-ireland": { "events": [ {{busy}} ] } }""").Count);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("<html><body>Wi-Fi sign-in</body></html>")]
    [InlineData("""{ "england-and-wales": """)]
    public void Rejects_text_that_is_not_json(string text)
    {
        var error = Assert.Throws<FormatException>(() => GovUkBankHolidays.Parse(text));
        Assert.Contains("GOV.UK", error.Message);
    }

    [Theory]
    [InlineData("""[ 1, 2, 3 ]""", "top level")]
    [InlineData("""{}""", "no holidays")]
    [InlineData("""{ "england-and-wales": { "events": [] } }""", "no holidays")]
    [InlineData("""{ "england-and-wales": { "events": [ { "date": "2026-12-25" } ] } }""", "no title")]
    [InlineData("""{ "england-and-wales": { "events": [ { "title": "Christmas Day" } ] } }""", "date")]
    [InlineData("""{ "england-and-wales": { "events": [ { "title": "Christmas Day", "date": "25/12/2026" } ] } }""", "date")]
    [InlineData("""{ "england-and-wales": { "events": [ { "title": "Christmas Day", "date": "2026-13-01" } ] } }""", "date")]
    [InlineData("""{ "england-and-wales": { "events": [ "Christmas Day" ] } }""", "isn't an object")]
    public void Rejects_json_that_is_not_in_the_feeds_shape(string json, string reason)
    {
        var error = Assert.Throws<FormatException>(() => GovUkBankHolidays.Parse(json));
        Assert.Contains(reason, error.Message);
    }
}
