using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Sla;
using Ticketline.Api.Sla.Holidays;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.Sla.SlaTestData;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests.Sla;

/// <summary>
/// Admin settings for SLA targets and working calendars. Policies and the default calendar are shared by every test
/// in the collection, so tests that change a policy put it back afterwards, and calendar edits use calendars made
/// for the test.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SlaSettingsEndpointTests(PostgresApiFactory factory)
{
    private static readonly UpdateSlaPolicyRequest SeededHigh = new(60, 480, true, 75);

    // ---------- Who can do what ----------

    [Fact]
    public async Task Staff_and_signed_out_visitors_cannot_see_the_settings()
    {
        using var anonymous = factory.CreateClient();
        using var staff = await factory.SignInAsync(TestUsers.Staff);

        foreach (var url in new[] { "/api/sla/policies", "/api/calendars", "/api/calendars/1/holidays" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync(url)).StatusCode);
        }
    }

    [Fact]
    public async Task Agents_can_read_the_settings_but_only_admins_change_them()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/sla/policies")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/calendars")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/calendars/1/holidays")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(agent, "/api/sla/policies/High", SeededHigh)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await agent.PostJsonAsync("/api/calendars", NewCalendar($"Sneaky {Token()}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await agent.PatchJsonAsync("/api/calendars/1", new UpdateCalendarRequest(OpensAt: "08:00"))).StatusCode);
    }

    // ---------- SLA policies ----------

    [Fact]
    public async Task Policies_list_every_priority_in_order_with_its_targets()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        var policies = await agent.GetJsonAsync<List<SlaPolicyResponse>>("/api/sla/policies");

        Assert.Equal(
            ["P1 Critical", "P2 High", "P3 Medium", "P4 Low", "P5 Planning"],
            policies.Select(p => p.PriorityLabel));
        Assert.Equal(new SlaPolicyResponse(Priority.Critical, "P1 Critical", 15, 240, true, 75), policies[0]);
        Assert.Equal(new SlaPolicyResponse(Priority.Planning, "P5 Planning", 960, 4800, true, 75), policies[4]);
    }

    [Fact]
    public async Task Changing_a_policy_leaves_running_clocks_alone_and_later_calculations_use_it()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        var t0 = new DateTimeOffset(2026, 3, 11, 9, 0, 0, TimeSpan.Zero);

        var id = await factory.SeedTicketAsync(staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium, // P3
            Running(ClockKind.FirstResponse, 240, t0),
            Running(ClockKind.Resolution, 1440, t0));
        var before = await factory.ClockAsync(id, ClockKind.Resolution);

        try
        {
            // "P2" works as well as "High".
            var response = await PutAsync(admin, "/api/sla/policies/P2", new UpdateSlaPolicyRequest(30, 600, false, 80));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new SlaPolicyResponse(Priority.High, "P2 High", 30, 600, false, 80),
                await response.ReadJsonAsync<SlaPolicyResponse>());
            Assert.Contains(new SlaPolicyResponse(Priority.High, "P2 High", 30, 600, false, 80),
                await admin.GetJsonAsync<List<SlaPolicyResponse>>("/api/sla/policies"));

            // The clock that was already running keeps its target and due time.
            var after = await factory.ClockAsync(id, ClockKind.Resolution);
            Assert.Equal((before.TargetMinutes, before.DueAt, before.AtRiskAt), (after.TargetMinutes, after.DueAt, after.AtRiskAt));

            // A calculation made after the save reads the new target: a first-response breach raises the ticket to
            // P2, and the resolution clock is retargeted to P2's new 600 minutes (keeping the 250 it had counted).
            await factory.SweepAsync(t0.AddMinutes(250), id);
            var retargeted = await factory.ClockAsync(id, ClockKind.Resolution);
            Assert.Equal(Priority.High, (await factory.TicketAsync(id)).Priority);
            Assert.Equal(600, retargeted.TargetMinutes);
            Assert.Equal(t0.AddMinutes(600), retargeted.DueAt);
        }
        finally
        {
            Assert.Equal(HttpStatusCode.OK, (await PutAsync(admin, "/api/sla/policies/High", SeededHigh)).StatusCode);
        }
    }

    public static TheoryData<UpdateSlaPolicyRequest, string> InvalidPolicies => new()
    {
        { new UpdateSlaPolicyRequest(null, 480, true, 75), "firstResponseMinutes" },
        { new UpdateSlaPolicyRequest(60, null, true, 75), "resolutionMinutes" },
        { new UpdateSlaPolicyRequest(60, 480, null, 75), "usesBusinessHours" },
        { new UpdateSlaPolicyRequest(60, 480, true, null), "atRiskPercent" },
        { new UpdateSlaPolicyRequest(4, 480, true, 75), "firstResponseMinutes" },
        { new UpdateSlaPolicyRequest(60, 129_601, true, 75), "resolutionMinutes" },
        { new UpdateSlaPolicyRequest(500, 480, true, 75), "firstResponseMinutes" },
        { new UpdateSlaPolicyRequest(60, 480, true, 49), "atRiskPercent" },
        { new UpdateSlaPolicyRequest(60, 480, true, 96), "atRiskPercent" },
    };

    [Theory]
    [MemberData(nameof(InvalidPolicies))]
    public async Task Invalid_policy_changes_say_which_field_is_wrong_and_save_nothing(UpdateSlaPolicyRequest request, string field)
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);

        var response = await PutAsync(admin, "/api/sla/policies/High", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadJsonAsync<ValidationProblemDetails>();
        Assert.Contains(field, problem.Errors.Keys);
        Assert.Contains(new SlaPolicyResponse(Priority.High, "P2 High", 60, 480, true, 75),
            await admin.GetJsonAsync<List<SlaPolicyResponse>>("/api/sla/policies"));
    }

    [Theory]
    [InlineData("Urgent")]
    [InlineData("P9")]
    [InlineData("7")]
    [InlineData("0")]
    public async Task An_unknown_priority_is_not_found(string priority)
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);

        var response = await PutAsync(admin, $"/api/sla/policies/{priority}", SeededHigh);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- Calendars ----------

    [Fact]
    public async Task Calendars_show_their_hours_and_how_many_teams_use_them()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        var calendars = await agent.GetJsonAsync<List<CalendarResponse>>("/api/calendars");

        var uk = calendars.Single(c => c.Id == CalendarIds.UkEnglandAndWales);
        Assert.Equal("UK – England & Wales", uk.Name);
        Assert.Equal("Europe/London", uk.TimeZoneId);
        Assert.Equal(HolidayDivisions.EnglandAndWales, uk.HolidayDivision);
        Assert.Equal(WorkWeek.Weekdays, uk.WorkDays);
        Assert.Equal(("09:00", "17:00"), (uk.OpensAt, uk.ClosesAt));
        Assert.True(uk.TeamCount >= 3); // the three seeded teams, plus any other tests have made
    }

    [Fact]
    public async Task Work_days_travel_as_names()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);

        var response = await admin.PostJsonAsync("/api/calendars", NewCalendar($"Names {Token()}", workDays: "Weekdays, Saturday"));
        var raw = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Contains("\"workDays\":\"Weekdays, Saturday\"", raw);
        Assert.Contains("\"opensAt\":\"09:00\"", raw);
    }

    [Fact]
    public async Task Admins_add_calendars_with_sensible_defaults()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var name = $"Glasgow {Token()}";

        var response = await admin.PostJsonAsync("/api/calendars",
            new CreateCalendarRequest($"  {name}  ", "Europe/London", HolidayDivisions.Scotland));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.ReadJsonAsync<CalendarResponse>();
        Assert.True(created.Id >= 100);
        Assert.Equal($"/api/calendars/{created.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(
            new CalendarResponse(created.Id, name, "Europe/London", HolidayDivisions.Scotland, WorkWeek.Weekdays, "09:00", "17:00", 0),
            created);

        var custom = await (await admin.PostJsonAsync("/api/calendars",
                new CreateCalendarRequest($"Weekend desk {Token()}", "America/New_York", HolidayDivisions.NorthernIreland,
                    "Saturday, Sunday", "10:30", "16:15")))
            .ReadJsonAsync<CalendarResponse>();
        Assert.Equal(WorkWeek.Saturday | WorkWeek.Sunday, custom.WorkDays);
        Assert.Equal(("10:30", "16:15"), (custom.OpensAt, custom.ClosesAt));
        Assert.Contains(custom, await admin.GetJsonAsync<List<CalendarResponse>>("/api/calendars"));
    }

    [Theory]
    [InlineData("Europe/London")]
    [InlineData("Europe/Dublin")]
    [InlineData("Europe/Paris")]
    [InlineData("America/New_York")]
    [InlineData("UTC")]
    public async Task The_time_zones_offered_on_the_settings_screen_are_accepted(string timeZoneId)
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);

        var response = await admin.PostJsonAsync("/api/calendars",
            new CreateCalendarRequest($"Zone {Token()}", timeZoneId, HolidayDivisions.EnglandAndWales));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(timeZoneId, (await response.ReadJsonAsync<CalendarResponse>()).TimeZoneId);
    }

    [Fact]
    public async Task Calendar_names_are_unique_ignoring_case()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var name = $"Unique {Token()}";
        var first = await (await admin.PostJsonAsync("/api/calendars", NewCalendar(name))).ReadJsonAsync<CalendarResponse>();
        var second = await (await admin.PostJsonAsync("/api/calendars", NewCalendar($"Other {Token()}"))).ReadJsonAsync<CalendarResponse>();

        var duplicate = await admin.PostJsonAsync("/api/calendars", NewCalendar(name.ToUpperInvariant()));
        var renamed = await admin.PatchJsonAsync($"/api/calendars/{second.Id}", new UpdateCalendarRequest(Name: name));
        var sameName = await admin.PatchJsonAsync($"/api/calendars/{first.Id}", new UpdateCalendarRequest(Name: name));

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var problem = await duplicate.ReadJsonAsync<ProblemDetails>();
        Assert.Contains("already working hours called", problem.Detail);
        Assert.Equal(HttpStatusCode.Conflict, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, sameName.StatusCode); // keeping its own name is fine
    }

    public static TheoryData<CreateCalendarRequest, string> InvalidCalendars => new()
    {
        { new CreateCalendarRequest(null, "Europe/London", HolidayDivisions.EnglandAndWales), "name" },
        { new CreateCalendarRequest("   ", "Europe/London", HolidayDivisions.EnglandAndWales), "name" },
        { new CreateCalendarRequest(new string('x', 81), "Europe/London", HolidayDivisions.EnglandAndWales), "name" },
        { new CreateCalendarRequest("Bad\u0007name", "Europe/London", HolidayDivisions.EnglandAndWales), "name" },
        { new CreateCalendarRequest("No zone", null, HolidayDivisions.EnglandAndWales), "timeZoneId" },
        { new CreateCalendarRequest("Mars", "Mars/Olympus_Mons", HolidayDivisions.EnglandAndWales), "timeZoneId" },
        { new CreateCalendarRequest("Windows zone", "GMT Standard Time", HolidayDivisions.EnglandAndWales), "timeZoneId" },
        { new CreateCalendarRequest("No division", "Europe/London", null), "holidayDivision" },
        { new CreateCalendarRequest("Wales", "Europe/London", "wales"), "holidayDivision" },
        { new CreateCalendarRequest("No days", "Europe/London", HolidayDivisions.EnglandAndWales, "None"), "workDays" },
        { new CreateCalendarRequest("Number days", "Europe/London", HolidayDivisions.EnglandAndWales, "31"), "workDays" },
        { new CreateCalendarRequest("Odd days", "Europe/London", HolidayDivisions.EnglandAndWales, "Funday"), "workDays" },
        { new CreateCalendarRequest("Bad time", "Europe/London", HolidayDivisions.EnglandAndWales, OpensAt: "9am"), "opensAt" },
        { new CreateCalendarRequest("Late", "Europe/London", HolidayDivisions.EnglandAndWales, OpensAt: "18:00"), "closesAt" },
        { new CreateCalendarRequest("Same", "Europe/London", HolidayDivisions.EnglandAndWales, null, "12:00", "12:00"), "closesAt" },
    };

    [Theory]
    [MemberData(nameof(InvalidCalendars))]
    public async Task Invalid_calendars_say_which_field_is_wrong(CreateCalendarRequest request, string field)
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);

        var response = await admin.PostJsonAsync("/api/calendars", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadJsonAsync<ValidationProblemDetails>();
        Assert.Contains(field, problem.Errors.Keys);
    }

    [Fact]
    public async Task Editing_a_calendar_changes_only_what_was_sent_and_refreshes_cached_hours()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var calendar = await (await admin.PostJsonAsync("/api/calendars", NewCalendar($"Editable {Token()}")))
            .ReadJsonAsync<CalendarResponse>();

        // Read it once so the provider caches the 09:00–17:00 version.
        var cached = await CalendarAsync(calendar.Id);
        Assert.Equal((new TimeOnly(9, 0), new TimeOnly(17, 0)), (cached.Opens, cached.Closes));

        var response = await admin.PatchJsonAsync($"/api/calendars/{calendar.Id}",
            new UpdateCalendarRequest(OpensAt: "08:00", ClosesAt: "18:30", WorkDays: "Weekdays, Saturday"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            calendar with { WorkDays = WorkWeek.Weekdays | WorkWeek.Saturday, OpensAt = "08:00", ClosesAt = "18:30" },
            await response.ReadJsonAsync<CalendarResponse>());

        var fresh = await CalendarAsync(calendar.Id);
        Assert.Equal((new TimeOnly(8, 0), new TimeOnly(18, 30)), (fresh.Opens, fresh.Closes));
        Assert.Contains(DayOfWeek.Saturday, fresh.WorkDays);
    }

    [Fact]
    public async Task Edits_are_checked_against_the_stored_hours()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var calendar = await (await admin.PostJsonAsync("/api/calendars", NewCalendar($"Checked {Token()}")))
            .ReadJsonAsync<CalendarResponse>();

        // Opening at 17:30 would be after the stored 17:00 close.
        var response = await admin.PatchJsonAsync($"/api/calendars/{calendar.Id}", new UpdateCalendarRequest(OpensAt: "17:30"));
        var unknown = await admin.PatchJsonAsync("/api/calendars/999999", new UpdateCalendarRequest(OpensAt: "08:00"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("closesAt", (await response.ReadJsonAsync<ValidationProblemDetails>()).Errors.Keys);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Team_count_follows_the_teams_using_a_calendar()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var calendar = await (await admin.PostJsonAsync("/api/calendars", NewCalendar($"Counted {Token()}")))
            .ReadJsonAsync<CalendarResponse>();

        var team = await admin.PostJsonAsync("/api/teams", new CreateTeamRequest($"Uses calendar {Token()}", calendar.Id));
        Assert.Equal(HttpStatusCode.Created, team.StatusCode);

        var listed = (await admin.GetJsonAsync<List<CalendarResponse>>("/api/calendars")).Single(c => c.Id == calendar.Id);
        Assert.Equal(1, listed.TeamCount);
    }

    // ---------- Targets have to fit the working hours ----------

    [Fact]
    public async Task Working_hours_too_short_for_the_longest_target_are_refused()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        // P5's seeded resolution target is 80 working hours. Fifteen minutes each Sunday comes to about 25 hours in two
        // years, so a P5 ticket counted on these hours could never be given a due time: before this was checked, moving
        // a ticket into a team using them failed with a server error.
        var created = await admin.PostJsonAsync("/api/calendars", new CreateCalendarRequest(
            $"Sunday quarter hour {Token()}", "Europe/London", HolidayDivisions.EnglandAndWales, "Sunday", "09:00", "09:15"));

        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
        var problem = await created.ReadJsonAsync<ValidationProblemDetails>();
        Assert.Contains("P5 Planning", Assert.Single(problem.Errors["workDays"]));

        // Shrinking existing hours that far is refused in the same way, and nothing is saved.
        var calendar = await (await admin.PostJsonAsync("/api/calendars", NewCalendar($"Shrunk {Token()}")))
            .ReadJsonAsync<CalendarResponse>();
        var shrunk = await admin.PatchJsonAsync($"/api/calendars/{calendar.Id}",
            new UpdateCalendarRequest(WorkDays: "Sunday", OpensAt: "09:00", ClosesAt: "09:15"));

        Assert.Equal(HttpStatusCode.BadRequest, shrunk.StatusCode);
        Assert.Contains("workDays", (await shrunk.ReadJsonAsync<ValidationProblemDetails>()).Errors.Keys);
        Assert.Contains(calendar, await agent.GetJsonAsync<List<CalendarResponse>>("/api/calendars"));

        // Other edits to the same hours still go through.
        Assert.Equal(HttpStatusCode.OK,
            (await admin.PatchJsonAsync($"/api/calendars/{calendar.Id}", new UpdateCalendarRequest(Name: $"Renamed {Token()}"))).StatusCode);
    }

    [Fact]
    public async Task A_business_hours_target_longer_than_some_working_hours_can_fit_is_refused()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var seededPlanning = new UpdateSlaPolicyRequest(960, 4800, true, 75);

        // One hour a weekday is about 480 working hours in two years: plenty for every seeded target, but not for 1,000.
        var shortDays = await (await admin.PostJsonAsync("/api/calendars", new CreateCalendarRequest(
                $"One hour a day {Token()}", "Europe/London", HolidayDivisions.EnglandAndWales, "Weekdays", "09:00", "10:00")))
            .ReadJsonAsync<CalendarResponse>();
        try
        {
            var tooLong = await PutAsync(admin, "/api/sla/policies/Planning", new UpdateSlaPolicyRequest(960, 60_000, true, 75));

            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
            Assert.Contains("resolutionMinutes", (await tooLong.ReadJsonAsync<ValidationProblemDetails>()).Errors.Keys);
            Assert.Contains(new SlaPolicyResponse(Priority.Planning, "P5 Planning", 960, 4800, true, 75),
                await admin.GetJsonAsync<List<SlaPolicyResponse>>("/api/sla/policies"));

            // Counted 24/7, the same target doesn't depend on working hours at all.
            Assert.Equal(HttpStatusCode.OK,
                (await PutAsync(admin, "/api/sla/policies/Planning", new UpdateSlaPolicyRequest(960, 60_000, false, 75))).StatusCode);
        }
        finally
        {
            Assert.Equal(HttpStatusCode.OK, (await PutAsync(admin, "/api/sla/policies/Planning", seededPlanning)).StatusCode);
            // Give the hours a full day back, so they don't limit the targets other tests set.
            Assert.Equal(HttpStatusCode.OK,
                (await admin.PatchJsonAsync($"/api/calendars/{shortDays.Id}", new UpdateCalendarRequest(ClosesAt: "17:00"))).StatusCode);
        }
    }

    [Fact]
    public async Task On_the_standard_UK_hours_the_longest_target_allowed_still_fits()
    {
        // Its own database, so no shorter working hours other tests have added get in the way.
        await using var app = await IsolatedApp.StartAsync(factory);
        using var admin = await app.Factory.SignInAsync(TestUsers.Admin);

        var response = await PutAsync(admin, "/api/sla/policies/Planning",
            new UpdateSlaPolicyRequest(960, SlaSettingsEndpoints.MaxTargetMinutes, true, 75));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---------- Holidays ----------

    [Fact]
    public async Task Holidays_come_from_the_calendars_division_within_the_range()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var scottish = await (await admin.PostJsonAsync("/api/calendars",
                new CreateCalendarRequest($"Edinburgh {Token()}", "Europe/London", HolidayDivisions.Scotland)))
            .ReadJsonAsync<CalendarResponse>();

        var england = await agent.GetJsonAsync<List<HolidayResponse>>("/api/calendars/1/holidays?from=2027-01-01&to=2027-12-31");
        var scotland = await agent.GetJsonAsync<List<HolidayResponse>>(
            $"/api/calendars/{scottish.Id}/holidays?from=2027-11-01&to=2027-12-27");

        Assert.Equal(8, england.Count);
        Assert.Equal(new HolidayResponse(new DateOnly(2027, 1, 1), "New Year’s Day", HolidaySource.GovUk), england[0]);
        Assert.Equal(new DateOnly(2027, 12, 28), england[^1].Date);
        Assert.Equal(england.OrderBy(h => h.Date), england);

        // Inclusive at both ends, and Scotland's own days (St Andrew's Day) rather than England's.
        Assert.Equal([new DateOnly(2027, 11, 30), new DateOnly(2027, 12, 27)], scotland.Select(h => h.Date));
    }

    [Fact]
    public async Task Holidays_default_to_the_next_twelve_months()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var time = factory.Services.GetRequiredService<TimeProvider>();
        var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), london).DateTime);

        var holidays = await agent.GetJsonAsync<List<HolidayResponse>>("/api/calendars/1/holidays");

        Assert.NotEmpty(holidays); // the bundled snapshot runs to the end of 2029
        Assert.All(holidays, h => Assert.InRange(h.Date, today, today.AddMonths(12)));
    }

    [Theory]
    [InlineData("from=2027-06-01&to=2027-05-31", "to")]
    [InlineData("from=2027-01-01&to=2030-01-02", "to")]
    public async Task Holiday_ranges_must_run_forwards_and_stay_within_three_years(string query, string field)
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        var response = await agent.GetAsync($"/api/calendars/1/holidays?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, (await response.ReadJsonAsync<ValidationProblemDetails>()).Errors.Keys);
    }

    [Theory]
    [InlineData("from=9999-06-01")]                // the default twelve months would end after 9999
    [InlineData("from=9998-01-01&to=9999-12-31")]  // and so would the three-year limit it's checked against
    [InlineData("from=9997-01-01&to=9997-02-01")]
    public async Task Holiday_ranges_that_would_run_off_the_end_of_the_calendar_are_refused_not_a_server_error(string query)
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        var response = await agent.GetAsync($"/api/calendars/1/holidays?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("from", (await response.ReadJsonAsync<ValidationProblemDetails>()).Errors.Keys);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/calendars/1/holidays?from=9996-12-31")).StatusCode);
    }

    [Fact]
    public async Task Three_years_exactly_is_allowed_and_unknown_calendars_are_not_found()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        var threeYears = await agent.GetAsync("/api/calendars/1/holidays?from=2027-01-01&to=2030-01-01");
        var unknown = await agent.GetAsync("/api/calendars/999999/holidays");

        Assert.Equal(HttpStatusCode.OK, threeYears.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    // ---------- Helpers ----------

    private static Task<HttpResponseMessage> PutAsync<T>(HttpClient client, string url, T body) =>
        client.PutAsJsonAsync(url, body, TestJson.Options);

    private static CreateCalendarRequest NewCalendar(string name, string? workDays = null) =>
        new(name, "Europe/London", HolidayDivisions.EnglandAndWales, workDays);

    private async Task<WorkingCalendar> CalendarAsync(int calendarId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CalendarProvider>().ForCalendarAsync(calendarId, CancellationToken.None);
    }
}
