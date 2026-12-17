using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Sla;
using Ticketline.Api.Sla.Holidays;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.Sla.SlaTestData;

namespace Ticketline.Api.Tests.Sla;

/// <summary>
/// The SLA sweep against a real database. Clocks are seeded directly and run 24/7, so due times are plain sums;
/// each sweep runs as of an explicit time and only over the tickets its test made.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SlaSweepTests(PostgresApiFactory factory) : IAsyncLifetime
{
    // Tue 10 Mar 2026, 09:00 UTC, which is 09:00 in London (GMT). In the past, so these escalations never crowd
    // out newer ones in the escalation lists other tests read.
    private static readonly DateTimeOffset T0 = new(2026, 3, 10, 9, 0, 0, TimeSpan.Zero);

    private HttpClient _staff = null!;
    private Guid _alex; // Service Desk's lead (the demo admin)

    public async Task InitializeAsync()
    {
        _staff = await factory.SignInAsync(TestUsers.Staff);
        _alex = await factory.UserIdAsync(TestUsers.Admin);
    }

    public Task DisposeAsync()
    {
        _staff.Dispose();
        return Task.CompletedTask;
    }

    private static DateTimeOffset At(int minutes) => T0.AddMinutes(minutes);

    // ---------- At risk ----------

    [Fact]
    public async Task A_clock_past_its_at_risk_point_is_escalated_once_to_the_team_lead()
    {
        var id = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
            Running(ClockKind.Resolution, 1440, T0)); // at risk at 75% = 1080 minutes in

        Assert.Equal(0, (await factory.SweepAsync(At(1000), id)).AtRisk);
        Assert.Empty(await factory.EscalationsAsync(id));

        var first = await factory.SweepAsync(At(1100), id);
        var second = await factory.SweepAsync(At(1200), id);

        Assert.Equal(1, first.AtRisk);
        Assert.Equal(0, second.AtRisk);
        var escalation = Assert.Single(await factory.EscalationsAsync(id));
        Assert.Equal(EscalationKind.AtRisk, escalation.Kind);
        Assert.Equal(ClockKind.Resolution, escalation.ClockKind);
        Assert.Equal(At(1080), escalation.OccurredAt); // when it crossed the line, not when the sweep noticed
        Assert.Equal(_alex, escalation.NotifiedUserId);
        Assert.Null(escalation.PriorityBefore);
        Assert.Empty(await factory.NotesAsync(id)); // at risk is a heads-up for the lead, not a note on the ticket
    }

    [Fact]
    public async Task Without_a_team_lead_nobody_is_notified_but_escalations_are_still_recorded()
    {
        var infrastructure = await factory.SeedTicketAsync(_staff, TeamIds.Infrastructure, Impact.Medium, Urgency.Medium,
            Running(ClockKind.FirstResponse, 240, T0),
            Running(ClockKind.Resolution, 1440, T0));
        var noTeam = await factory.SeedTicketAsync(_staff, teamId: null, Impact.Medium, Urgency.Medium,
            Running(ClockKind.FirstResponse, 240, T0));

        await factory.SweepAsync(At(200), infrastructure, noTeam); // first response at risk (180)
        await factory.SweepAsync(At(250), infrastructure, noTeam); // first response breached (240)

        var escalations = (await factory.EscalationsAsync(infrastructure)).Concat(await factory.EscalationsAsync(noTeam)).ToList();
        Assert.Equal(4, escalations.Count);
        Assert.All(escalations, e => Assert.Null(e.NotifiedUserId));
        Assert.Equal(Priority.High, (await factory.TicketAsync(infrastructure)).Priority);
        Assert.Single(await factory.NotesAsync(noTeam));
    }

    // ---------- Breaches ----------

    [Fact]
    public async Task A_late_sweep_stamps_the_breach_at_the_due_time_and_skips_the_stale_at_risk_warning()
    {
        var id = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
            Running(ClockKind.FirstResponse, 240, T0));

        var result = await factory.SweepAsync(At(400), id); // the sweep was down for ages

        Assert.Equal(new SweepResult(AtRisk: 0, Breached: 1, PriorityRaised: 1, Deferred: 0), result);
        var clock = await factory.ClockAsync(id, ClockKind.FirstResponse);
        Assert.Equal(At(240), clock.BreachedAt);
        Assert.Null(clock.MetAt);

        var escalation = Assert.Single(await factory.EscalationsAsync(id));
        Assert.Equal(EscalationKind.Breached, escalation.Kind);
        Assert.Equal(At(240), escalation.OccurredAt);
        Assert.Equal(_alex, escalation.NotifiedUserId);
    }

    [Fact]
    public async Task A_breach_raises_priority_once_and_retargets_the_other_clock_keeping_its_time()
    {
        var id = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium, // P3
            Running(ClockKind.FirstResponse, 240, T0),
            Running(ClockKind.Resolution, 1440, T0));

        var first = await factory.SweepAsync(At(250), id);
        var again = await factory.SweepAsync(At(260), id);

        Assert.Equal(1, first.PriorityRaised);
        Assert.Equal(new SweepResult(0, 0, 0, 0), again);

        // Urgency goes up first: Medium/Medium (P3) becomes Medium/High (P2).
        var ticket = await factory.TicketAsync(id);
        Assert.Equal((Impact.Medium, Urgency.High, Priority.High), (ticket.Impact, ticket.Urgency, ticket.Priority));

        var escalation = Assert.Single(await factory.EscalationsAsync(id));
        Assert.Equal((Priority.Medium, Priority.High), (escalation.PriorityBefore, escalation.PriorityAfter));

        // The resolution clock takes P2's 8-hour target and keeps the 250 minutes it had already counted.
        var resolution = await factory.ClockAsync(id, ClockKind.Resolution);
        Assert.Equal(480, resolution.TargetMinutes);
        Assert.Equal(250, resolution.AccumulatedMinutes, precision: 6);
        Assert.Equal(At(250), resolution.RunningSince);
        Assert.Equal(At(480), resolution.DueAt);
        Assert.Equal(At(360), resolution.AtRiskAt); // 75% of 480
        Assert.Null(resolution.BreachedAt);

        // When that one breaches too, it gets its own single raise: Medium/High becomes High/High (P1).
        await factory.SweepAsync(At(500), id);
        await factory.SweepAsync(At(510), id);

        ticket = await factory.TicketAsync(id);
        Assert.Equal((Impact.High, Urgency.High, Priority.Critical), (ticket.Impact, ticket.Urgency, ticket.Priority));
        var breaches = (await factory.EscalationsAsync(id)).Where(e => e.Kind == EscalationKind.Breached).ToList();
        Assert.Equal([ClockKind.FirstResponse, ClockKind.Resolution], breaches.Select(e => e.ClockKind));
        Assert.Equal((Priority.High, Priority.Critical), (breaches[1].PriorityBefore, breaches[1].PriorityAfter));
        Assert.Equal(At(480), breaches[1].OccurredAt);
        Assert.Equal(2, (await factory.NotesAsync(id)).Count);
    }

    [Fact]
    public async Task Impact_goes_up_once_urgency_is_already_high()
    {
        var lowLow = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Low, Urgency.Low, // P5
            Running(ClockKind.FirstResponse, 960, T0));
        var lowHigh = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Low, Urgency.High, // P3
            Running(ClockKind.FirstResponse, 240, T0));

        await factory.SweepAsync(At(1000), lowLow, lowHigh);

        var first = await factory.TicketAsync(lowLow);
        Assert.Equal((Impact.Low, Urgency.Medium, Priority.Low), (first.Impact, first.Urgency, first.Priority));
        var second = await factory.TicketAsync(lowHigh);
        Assert.Equal((Impact.Medium, Urgency.High, Priority.High), (second.Impact, second.Urgency, second.Priority));
    }

    [Fact]
    public async Task A_P1_ticket_stays_P1_and_its_other_clock_keeps_its_target()
    {
        var id = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.High, Urgency.High,
            Running(ClockKind.FirstResponse, 15, T0),
            Running(ClockKind.Resolution, 240, T0));

        var result = await factory.SweepAsync(At(20), id);

        Assert.Equal(new SweepResult(AtRisk: 0, Breached: 1, PriorityRaised: 0, Deferred: 0), result);
        Assert.Equal(Priority.Critical, (await factory.TicketAsync(id)).Priority);
        var escalation = Assert.Single(await factory.EscalationsAsync(id));
        Assert.Equal((Priority.Critical, Priority.Critical), (escalation.PriorityBefore, escalation.PriorityAfter));
        Assert.Equal(At(240), (await factory.ClockAsync(id, ClockKind.Resolution)).DueAt);

        var note = Assert.Single(await factory.NotesAsync(id));
        Assert.Equal("SLA breached: first response was due 09:15. Priority is already P1 Critical, so it stays there.", note.Body);
    }

    [Fact]
    public async Task The_breach_note_is_an_internal_note_from_Ticketline_that_staff_never_see()
    {
        var id = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
            Running(ClockKind.FirstResponse, 240, T0));

        await factory.SweepAsync(At(250), id);
        await factory.SweepAsync(At(300), id);

        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var note = Assert.Single(await agent.GetJsonAsync<List<CommentResponse>>($"/api/tickets/{id}/comments"));
        Assert.True(note.IsInternal);
        Assert.Equal(SystemUser.Id, note.Author.Id);
        Assert.Equal("Ticketline", note.Author.DisplayName);
        Assert.True(note.FromSupport);
        Assert.Equal("SLA breached: first response was due 13:00. Priority raised from P3 Medium to P2 High.", note.Body);
        Assert.False(note.CanEdit);
        Assert.False(note.CanDelete);

        Assert.Empty(await _staff.GetJsonAsync<List<CommentResponse>>($"/api/tickets/{id}/comments"));
    }

    [Fact]
    public async Task A_note_for_an_earlier_day_says_which_day()
    {
        var id = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
            Running(ClockKind.FirstResponse, 240, T0));

        await factory.SweepAsync(At(24 * 60), id); // noticed the next day

        var note = Assert.Single(await factory.NotesAsync(id));
        Assert.StartsWith("SLA breached: first response was due 13:00 on 10 Mar.", note.Body);
    }

    [Fact]
    public async Task Clocks_on_closed_and_resolved_tickets_are_left_alone()
    {
        var closed = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
            Running(ClockKind.FirstResponse, 240, T0));
        var resolved = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
            Running(ClockKind.FirstResponse, 240, T0));
        await factory.QueryAsync(async db =>
        {
            var tickets = await db.Tickets.Where(t => t.Id == closed || t.Id == resolved).ToListAsync();
            tickets.Single(t => t.Id == closed).MoveTo(TicketStatus.Closed, "Sorted", At(100));
            tickets.Single(t => t.Id == resolved).MoveTo(TicketStatus.Resolved, "Sorted", At(100));
            return await db.SaveChangesAsync();
        });

        var result = await factory.SweepAsync(At(400), closed, resolved);

        Assert.Equal(new SweepResult(0, 0, 0, 0), result);
        Assert.Null((await factory.ClockAsync(closed, ClockKind.FirstResponse)).BreachedAt);
        Assert.Empty(await factory.EscalationsAsync(closed));
        Assert.Empty(await factory.EscalationsAsync(resolved));
        Assert.Equal(Priority.Medium, (await factory.TicketAsync(closed)).Priority);
    }

    [Fact]
    public async Task A_clock_already_stamped_as_breached_is_still_escalated_once()
    {
        // E.g. the ticket went to Pending a moment after its due time: the pause stamps the breach before any sweep.
        var clock = Running(ClockKind.FirstResponse, 240, T0);
        clock.BreachedAt = At(240);
        var id = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium, clock);

        var first = await factory.SweepAsync(At(245), id);
        var second = await factory.SweepAsync(At(250), id);

        Assert.Equal(1, first.Breached);
        Assert.Equal(0, second.Breached);
        Assert.Equal(At(240), Assert.Single(await factory.EscalationsAsync(id)).OccurredAt);
        Assert.Equal(Priority.High, (await factory.TicketAsync(id)).Priority);
    }

    [Fact]
    public async Task A_breach_that_was_already_escalated_is_stamped_but_not_escalated_again()
    {
        var id = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
            Running(ClockKind.FirstResponse, 240, T0));
        await factory.QueryAsync(db =>
        {
            db.Escalations.Add(new Escalation
            {
                TicketId = id, Kind = EscalationKind.Breached, ClockKind = ClockKind.FirstResponse, OccurredAt = At(240),
            });
            return db.SaveChangesAsync();
        });

        var result = await factory.SweepAsync(At(250), id);

        // The duplicate insert fails inside the transaction; the stamp still commits, nothing else does.
        Assert.Equal(new SweepResult(0, 0, 0, 0), result);
        Assert.Equal(At(240), (await factory.ClockAsync(id, ClockKind.FirstResponse)).BreachedAt);
        Assert.Single(await factory.EscalationsAsync(id));
        Assert.Equal(Priority.Medium, (await factory.TicketAsync(id)).Priority);
        Assert.Empty(await factory.NotesAsync(id));
    }

    [Fact]
    public async Task A_ticket_that_fails_to_escalate_does_not_hold_up_the_breaches_after_it()
    {
        // A team on working hours of one minute a week. The settings screens refuse hours like these now, but a
        // database can still hold them (from before that check, or edited by hand), and a ticket on them can't be
        // retargeted: the sweep can't work out a new due time.
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var calendar = await (await admin.PostJsonAsync("/api/calendars", new CreateCalendarRequest(
                $"Squeezed {TicketTestHelpers.Token()}", "Europe/London", HolidayDivisions.EnglandAndWales)))
            .ReadJsonAsync<CalendarResponse>();
        var team = await (await admin.PostJsonAsync("/api/teams", new CreateTeamRequest($"Squeezed {TicketTestHelpers.Token()}", calendar.Id)))
            .ReadJsonAsync<TeamResponse>();
        await SetHoursAsync(calendar.Id, WorkWeek.Sunday, new TimeOnly(9, 1));
        try
        {
            // P3, so a first-response breach raises it to P2 and moves its business-hours resolution clock onto P2's target.
            var stuck = await factory.SeedTicketAsync(_staff, team.Id, Impact.Medium, Urgency.Medium,
                Running(ClockKind.FirstResponse, 60, T0),
                new SlaClock
                {
                    Kind = ClockKind.Resolution, TargetMinutes = 1440, RunningSince = T0,
                    DueAt = T0.AddDays(30), AtRiskAt = T0.AddDays(20), UsesBusinessHours = true,
                });
            var fine = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
                Running(ClockKind.FirstResponse, 90, T0)); // due after the stuck one, so it's reached second

            var result = await factory.SweepAsync(At(120), stuck, fine);

            Assert.Equal(new SweepResult(AtRisk: 0, Breached: 1, PriorityRaised: 1, Deferred: 1), result);
            Assert.Equal(EscalationKind.Breached, Assert.Single(await factory.EscalationsAsync(fine)).Kind);

            // The stuck ticket's breach rolled back as a whole, ready for the next sweep once its hours are fixed.
            Assert.Empty(await factory.EscalationsAsync(stuck));
            Assert.Null((await factory.ClockAsync(stuck, ClockKind.FirstResponse)).BreachedAt);
            Assert.Equal(Priority.Medium, (await factory.TicketAsync(stuck)).Priority);
        }
        finally
        {
            // Back to a full working week, so these hours don't limit the targets other tests set.
            await SetHoursAsync(calendar.Id, WorkWeek.Weekdays, new TimeOnly(17, 0));
        }
    }

    /// <summary>Changes a calendar straight in the database, past the settings endpoint's checks.</summary>
    private async Task SetHoursAsync(int calendarId, WorkWeek days, TimeOnly closes)
    {
        await factory.QueryAsync(db => db.BusinessCalendars.Where(c => c.Id == calendarId).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.WorkDays, days)
            .SetProperty(c => c.OpensAt, new TimeOnly(9, 0))
            .SetProperty(c => c.ClosesAt, closes)));
        factory.Services.GetRequiredService<CalendarCacheSignal>().Invalidate();
    }

    // ---------- Running twice at once ----------

    [Fact]
    public async Task Two_sweeps_at_the_same_time_escalate_each_clock_once()
    {
        var breaching = new List<int>();
        var atRisk = new List<int>();
        for (var i = 0; i < 8; i++)
        {
            breaching.Add(await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
                Running(ClockKind.FirstResponse, 240, T0),
                Running(ClockKind.Resolution, 1440, T0)));
            atRisk.Add(await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
                Running(ClockKind.Resolution, 300, T0))); // at risk at 225, due at 300
        }
        var all = breaching.Concat(atRisk).ToArray();

        var results = await Task.WhenAll(
            Task.Run(() => factory.SweepAsync(At(250), all)),
            Task.Run(() => factory.SweepAsync(At(250), all)));

        Assert.Equal(8, results.Sum(r => r.Breached));
        Assert.Equal(8, results.Sum(r => r.PriorityRaised));
        Assert.Equal(8, results.Sum(r => r.AtRisk));
        foreach (var id in breaching)
        {
            var escalation = Assert.Single(await factory.EscalationsAsync(id));
            Assert.Equal((Priority.Medium, Priority.High), (escalation.PriorityBefore, escalation.PriorityAfter));
            Assert.Equal(Priority.High, (await factory.TicketAsync(id)).Priority); // raised once, not twice
            Assert.Single(await factory.NotesAsync(id));
        }
        foreach (var id in atRisk)
        {
            Assert.Equal(EscalationKind.AtRisk, Assert.Single(await factory.EscalationsAsync(id)).Kind);
        }
    }

    // ---------- The system user ----------

    [Fact]
    public async Task The_system_user_exists_after_a_sweep_and_can_never_sign_in()
    {
        var id = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
            Running(ClockKind.FirstResponse, 240, T0));
        await factory.SweepAsync(At(250), id);

        // Seeding again is harmless.
        await SystemUserSeeder.EnsureAsync(factory.Services);

        var user = await factory.QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == SystemUser.Id));
        Assert.Equal("Ticketline", user.DisplayName);
        Assert.Equal(SystemUser.Email, user.Email);
        Assert.Null(user.PasswordHash);
        Assert.True(user.LockoutEnabled);
        Assert.True(user.LockoutEnd > DateTimeOffset.UtcNow.AddYears(1000));
        Assert.False(await factory.QueryAsync(db => db.UserRoles.AnyAsync(r => r.UserId == SystemUser.Id)));

        using var client = factory.CreateClient();
        var login = await client.LoginAsync(SystemUser.Email, "Anything#1234");
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    // ---------- Working calendars ----------

    [Fact]
    public async Task Calendars_come_from_the_team_with_holidays_and_are_cached_until_holidays_change()
    {
        using var client = factory.CreateClient();
        await client.GetAsync("/health/live"); // the app (and its migrations and holiday seed) have started

        await using var scope = factory.Services.CreateAsyncScope();
        var calendars = scope.ServiceProvider.GetRequiredService<CalendarProvider>();

        var noTeam = await calendars.ForTeamAsync(null, CancellationToken.None);
        var infrastructure = await calendars.ForTeamAsync(TeamIds.Infrastructure, CancellationToken.None);

        Assert.Same(noTeam, infrastructure); // both use calendar 1, built once and cached
        Assert.Equal("Europe/London", noTeam.TimeZone.Id);
        Assert.Equal(new TimeOnly(9, 0), noTeam.Opens);
        Assert.Equal(new TimeOnly(17, 0), noTeam.Closes);
        Assert.Equal(5, noTeam.WorkDays.Count);
        Assert.DoesNotContain(DayOfWeek.Saturday, noTeam.WorkDays);
        Assert.Contains(new DateOnly(2026, 12, 25), noTeam.Holidays); // Christmas Day, England and Wales
        Assert.DoesNotContain(new DateOnly(2026, 11, 30), noTeam.Holidays); // St Andrew's Day is Scotland only

        scope.ServiceProvider.GetRequiredService<CalendarCacheSignal>().Invalidate();
        var rebuilt = await calendars.ForTeamAsync(null, CancellationToken.None);

        Assert.NotSame(noTeam, rebuilt);
        Assert.Equal(noTeam.Holidays.Count, rebuilt.Holidays.Count);
    }
}
