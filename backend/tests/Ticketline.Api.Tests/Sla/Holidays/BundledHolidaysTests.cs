using Ticketline.Api.Sla.Holidays;

namespace Ticketline.Api.Tests.Sla.Holidays;

public sealed class BundledHolidaysTests
{
    private static readonly IReadOnlyList<HolidayRecord> Snapshot = BundledHolidays.Load();

    [Fact]
    public void Covers_all_three_divisions_from_2021_to_2029()
    {
        Assert.Equal(75, Snapshot.Count(h => h.Division == HolidayDivisions.EnglandAndWales));
        Assert.Equal(85, Snapshot.Count(h => h.Division == HolidayDivisions.Scotland));
        Assert.Equal(93, Snapshot.Count(h => h.Division == HolidayDivisions.NorthernIreland));
        Assert.Equal(HolidayDivisions.All.Order(), Snapshot.Select(h => h.Division).Distinct().Order());
        Assert.Equal(new DateOnly(2021, 1, 1), Snapshot.Min(h => h.Date));
        Assert.Equal(2029, Snapshot.Max(h => h.Date).Year);
        Assert.Equal(new DateOnly(2026, 12, 16), BundledHolidays.FetchedOn);
    }

    [Fact]
    public void Has_no_duplicates_and_every_holiday_has_a_title()
    {
        Assert.Equal(Snapshot.Count, Snapshot.Select(h => (h.Division, h.Date)).Distinct().Count());
        Assert.All(Snapshot, h => Assert.False(string.IsNullOrWhiteSpace(h.Title)));
    }

    [Fact]
    public void Lists_each_division_in_date_order()
    {
        foreach (var division in HolidayDivisions.All)
        {
            var dates = Snapshot.Where(h => h.Division == division).Select(h => h.Date).ToList();
            Assert.Equal(dates.Order(), dates);
        }
    }

    [Theory]
    [InlineData(2021)]
    [InlineData(2022)]
    [InlineData(2023)]
    [InlineData(2024)]
    [InlineData(2025)]
    [InlineData(2026)]
    [InlineData(2027)]
    [InlineData(2028)]
    [InlineData(2029)]
    public void England_and_Wales_has_the_rule_based_holidays_every_year(int year)
    {
        var dates = Snapshot.Where(h => h.Division == HolidayDivisions.EnglandAndWales && h.Date.Year == year)
            .Select(h => h.Date)
            .ToHashSet();
        var easter = EasterSunday(year);

        Assert.True(dates.Count >= 8, $"Only {dates.Count} holidays in {year}");
        Assert.Contains(easter.AddDays(-2), dates); // Good Friday
        Assert.Contains(easter.AddDays(1), dates); // Easter Monday
        Assert.Contains(FirstMonday(year, 5), dates); // Early May bank holiday
        Assert.Contains(LastMonday(year, 8), dates); // Summer bank holiday
        Assert.Contains(dates, d => d.Month == 12 && d.Day >= 25); // Christmas, or its substitute
    }

    [Theory]
    [InlineData("england-and-wales", "2026-04-06", "Easter Monday")]
    [InlineData("england-and-wales", "2027-03-26", "Good Friday")]
    [InlineData("england-and-wales", "2027-12-27", "Christmas Day (substitute day)")]
    [InlineData("england-and-wales", "2027-12-28", "Boxing Day (substitute day)")]
    [InlineData("england-and-wales", "2026-12-28", "Boxing Day (substitute day)")]
    [InlineData("scotland", "2026-01-02", "2nd January")]
    [InlineData("scotland", "2025-12-01", "St Andrew’s Day (substitute day)")]
    [InlineData("northern-ireland", "2026-03-17", "St Patrick’s Day")]
    [InlineData("northern-ireland", "2026-07-13", "Battle of the Boyne (Orangemen’s Day) (substitute day)")]
    public void Contains_known_holidays(string division, string date, string title)
    {
        Assert.Contains(new HolidayRecord(division, DateOnly.Parse(date), title), Snapshot);
    }

    [Fact]
    public void Scotland_has_no_Easter_Monday()
    {
        Assert.DoesNotContain(Snapshot, h => h.Division == HolidayDivisions.Scotland && h.Title.StartsWith("Easter Monday"));
    }

    [Fact]
    public async Task Seeding_fills_an_empty_store()
    {
        var store = new FakeHolidayStore();

        var added = await BundledHolidays.SeedBundledAsync(store, CancellationToken.None);

        Assert.Equal(Snapshot.Count, added);
        Assert.Equal(Snapshot.Count, store.All.Count);
    }

    [Fact]
    public async Task Seeding_leaves_a_store_that_already_has_holidays_alone()
    {
        var store = new FakeHolidayStore();
        await store.UpsertAsync([new HolidayRecord(HolidayDivisions.EnglandAndWales, new DateOnly(2030, 1, 1), "New Year’s Day")], CancellationToken.None);

        var added = await BundledHolidays.SeedBundledAsync(store, CancellationToken.None);

        Assert.Equal(0, added);
        Assert.Equal(1, store.UpsertCalls);
        Assert.Single(store.All);
    }

    // Anonymous Gregorian algorithm.
    private static DateOnly EasterSunday(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = ((h + l - 7 * m + 114) % 31) + 1;
        return new DateOnly(year, month, day);
    }

    private static DateOnly FirstMonday(int year, int month)
    {
        var first = new DateOnly(year, month, 1);
        return first.AddDays(((int)DayOfWeek.Monday - (int)first.DayOfWeek + 7) % 7);
    }

    private static DateOnly LastMonday(int year, int month)
    {
        var last = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        return last.AddDays(-(((int)last.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7));
    }
}
