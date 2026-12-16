namespace Ticketline.Api.Tests.Sla.Holidays;

/// <summary>
/// A trimmed sample of https://www.gov.uk/bank-holidays.json in the feed's real shape: the 2026 events for
/// England and Wales, and a few for Scotland and Northern Ireland, with dates, titles and notes as published.
/// The "bunting" flags are only there to prove unknown fields are ignored.
/// </summary>
internal static class BankHolidaysFixture
{
    public const string Sample2026 = """
        {
          "england-and-wales": {
            "division": "england-and-wales",
            "events": [
              { "title": "New Year’s Day", "date": "2026-01-01", "notes": "", "bunting": true },
              { "title": "Good Friday", "date": "2026-04-03", "notes": "", "bunting": false },
              { "title": "Easter Monday", "date": "2026-04-06", "notes": "", "bunting": true },
              { "title": "Early May bank holiday", "date": "2026-05-04", "notes": "", "bunting": true },
              { "title": "Spring bank holiday", "date": "2026-05-25", "notes": "", "bunting": true },
              { "title": "Summer bank holiday", "date": "2026-08-31", "notes": "", "bunting": true },
              { "title": "Christmas Day", "date": "2026-12-25", "notes": "", "bunting": true },
              { "title": "Boxing Day", "date": "2026-12-28", "notes": "Substitute day", "bunting": true }
            ]
          },
          "scotland": {
            "division": "scotland",
            "events": [
              { "title": "New Year’s Day", "date": "2026-01-01", "notes": "", "bunting": true },
              { "title": "2nd January", "date": "2026-01-02", "notes": "", "bunting": true },
              { "title": "St Andrew’s Day", "date": "2026-11-30", "notes": "", "bunting": true },
              { "title": "Boxing Day", "date": "2026-12-28", "notes": "Substitute day", "bunting": true }
            ]
          },
          "northern-ireland": {
            "division": "northern-ireland",
            "events": [
              { "title": "St Patrick’s Day", "date": "2026-03-17", "notes": "", "bunting": true },
              { "title": "Battle of the Boyne (Orangemen’s Day)", "date": "2026-07-13", "notes": "Substitute day", "bunting": false }
            ]
          }
        }
        """;
}
