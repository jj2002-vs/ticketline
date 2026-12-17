using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Sla;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests.Sla;

/// <summary>
/// SLA clocks moved by ticket events, end to end through the API. The app's clock is set to known working
/// hours: the week of Monday 11 January 2027 (GMT, so London time equals UTC, and no bank holidays).
/// Tickets are raised by staff with urgency High, so impact Low makes them P3 Medium: first response 4 working
/// hours, resolution 24 working hours (3 days of 09:00–17:00).
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SlaHookTests(PostgresApiFactory factory) : IDisposable
{
    public void Dispose() => factory.Clock.Reset();

    /// <summary>A moment in January 2027 (UTC, which is also London time).</summary>
    internal static DateTimeOffset Jan(int day, int hour, int minute = 0) => new(2027, 1, day, hour, minute, 0, TimeSpan.Zero);

    private async Task<(HttpClient Staff, HttpClient Agent)> SignInAtAsync(DateTimeOffset now)
    {
        factory.Clock.Set(now);
        return (await factory.SignInAsync(TestUsers.Staff), await factory.SignInAsync(TestUsers.Agent));
    }

    private static Task<TicketDetail> DetailAsync(HttpClient client, int id) =>
        client.GetJsonAsync<TicketDetail>($"/api/tickets/{id}");

    private static async Task CommentAsync(HttpClient client, int ticketId, string body, bool isInternal = false)
    {
        var response = await client.PostJsonAsync($"/api/tickets/{ticketId}/comments", new CreateCommentRequest(body, isInternal));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<TicketDetail> PatchAsync(HttpClient agent, TicketDetail ticket, UpdateTicketRequest request)
    {
        var response = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}", request with { Version = ticket.Version });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync<TicketDetail>();
    }

    [Fact]
    public async Task Raising_a_ticket_starts_both_clocks_on_working_hours()
    {
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;

        var raised = await staff.RaiseAsync($"SLA start {Token()}", Urgency.High);
        Assert.Equal(Priority.Medium, raised.Priority);

        var sla = (await DetailAsync(agent, raised.Id)).Sla;
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(11, 14), null, null, 240, true), sla.FirstResponse);
        // 24 working hours from Monday 10:00: Monday 7h, Tuesday 8h, Wednesday 8h, Thursday 1h.
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(14, 10), null, null, 1440, true), sla.Resolution);

        // Raised late on a Friday: the weekend doesn't count. (A new day, so new sessions.)
        factory.Clock.Set(Jan(15, 15));
        using var fridayStaff = await factory.SignInAsync(TestUsers.Staff);
        using var fridayAgent = await factory.SignInAsync(TestUsers.Agent);
        var friday = await fridayStaff.RaiseAsync($"SLA Friday {Token()}", Urgency.High);
        Assert.Equal(Jan(18, 11), (await DetailAsync(fridayAgent, friday.Id)).Sla.FirstResponse!.DueAt);
    }

    [Fact]
    public async Task Staff_see_only_when_we_aim_to_fix_it_and_never_a_breach()
    {
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA staff view {Token()}", Urgency.High);

        Assert.Equal(new TicketSla(null, new SlaClockView(SlaState.Running, Jan(14, 10), null, null, null, null)), raised.Sla);
        var listed = Assert.Single((await staff.ListAsync($"search={Uri.EscapeDataString(raised.Title)}")).Items);
        Assert.Equal(raised.Sla, listed.Sla);

        // Past the due time agents see the breach; staff still see the date we aimed for.
        factory.Clock.Set(Jan(15, 10));
        using var lateStaff = await factory.SignInAsync(TestUsers.Staff);
        using var lateAgent = await factory.SignInAsync(TestUsers.Agent);
        Assert.Equal(SlaState.Breached, (await DetailAsync(lateAgent, raised.Id)).Sla.Resolution!.State);
        Assert.Equal(Jan(14, 10), (await DetailAsync(lateAgent, raised.Id)).Sla.Resolution!.BreachedAt);
        Assert.Equal(
            new TicketSla(null, new SlaClockView(SlaState.Running, Jan(14, 10), null, null, null, null)),
            (await DetailAsync(lateStaff, raised.Id)).Sla);

        // While IT waits on them, it's paused, with no date.
        await lateAgent.MoveAsync(await DetailAsync(lateAgent, raised.Id), TicketStatus.Pending);
        Assert.Equal(
            new TicketSla(null, new SlaClockView(SlaState.Paused, null, null, null, null, null)),
            (await DetailAsync(lateStaff, raised.Id)).Sla);
    }

    [Fact]
    public async Task A_public_reply_from_IT_meets_the_first_response_but_notes_and_staff_replies_do_not()
    {
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA reply {Token()}", Urgency.High);

        factory.Clock.Set(Jan(11, 10, 10));
        await CommentAsync(staff, raised.Id, "Any news?");
        factory.Clock.Set(Jan(11, 10, 20));
        await CommentAsync(agent, raised.Id, "Checking the logs first.", isInternal: true);
        Assert.Equal(SlaState.Running, (await DetailAsync(agent, raised.Id)).Sla.FirstResponse!.State);

        factory.Clock.Set(Jan(11, 10, 30));
        await CommentAsync(agent, raised.Id, "On it, I'll update you by lunch.");
        factory.Clock.Set(Jan(11, 11));
        await CommentAsync(agent, raised.Id, "Still on it.");

        var after = await DetailAsync(agent, raised.Id);
        Assert.Equal(new SlaClockView(SlaState.Met, Jan(11, 14), Jan(11, 10, 30), null, 240, true), after.Sla.FirstResponse);
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(14, 10), null, null, 1440, true), after.Sla.Resolution);
        // A reply never changes the ticket's version, so an agent can reply and then set Pending with the version they had.
        Assert.Equal(raised.Version, after.Version);
    }

    [Fact]
    public async Task A_late_first_reply_is_met_late()
    {
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA late reply {Token()}", Urgency.High);

        factory.Clock.Set(Jan(11, 15));
        await CommentAsync(agent, raised.Id, "Sorry for the wait.");

        Assert.Equal(
            new SlaClockView(SlaState.Met, Jan(11, 14), Jan(11, 15), Jan(11, 14), 240, true),
            (await DetailAsync(agent, raised.Id)).Sla.FirstResponse);
    }

    [Fact]
    public async Task Pending_pauses_only_the_resolution_clock_and_the_requesters_reply_resumes_it()
    {
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA pending {Token()}", Urgency.High);

        factory.Clock.Set(Jan(11, 11, 30));
        await agent.MoveAsync(raised, TicketStatus.Pending);
        var waiting = (await DetailAsync(agent, raised.Id)).Sla;
        Assert.Equal(new SlaClockView(SlaState.Paused, null, null, null, 1440, true), waiting.Resolution);
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(11, 14), null, null, 240, true), waiting.FirstResponse);

        // Tuesday 10:00 the requester answers: 90 minutes were used, 1,350 are left from now.
        // Tuesday 7h, Wednesday 8h, then 7h30 on Thursday.
        factory.Clock.Set(Jan(12, 10));
        using var tuesdayStaff = await factory.SignInAsync(TestUsers.Staff);
        using var tuesdayAgent = await factory.SignInAsync(TestUsers.Agent);
        await CommentAsync(tuesdayStaff, raised.Id, "Here's the screenshot.");

        var resumed = await DetailAsync(tuesdayAgent, raised.Id);
        Assert.Equal(TicketStatus.Open, resumed.Status);
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(14, 16, 30), null, null, 1440, true), resumed.Sla.Resolution);
        // The first response kept running through Pending, and nobody from IT replied by 14:00.
        Assert.Equal(new SlaClockView(SlaState.Breached, Jan(11, 14), null, Jan(11, 14), 240, true), resumed.Sla.FirstResponse);

        // An agent taking it back out of Pending resumes it the same way.
        factory.Clock.Set(Jan(12, 11));
        var pendingAgain = await tuesdayAgent.MoveAsync(resumed, TicketStatus.Pending);
        factory.Clock.Set(Jan(12, 12));
        var reopened = await tuesdayAgent.MoveAsync(pendingAgain, TicketStatus.Open);
        // 150 minutes used by now, 1,290 left: Tuesday 12–5, Wednesday, Thursday, then 30 minutes on Friday.
        Assert.Equal(Jan(15, 9, 30), reopened.Sla.Resolution!.DueAt);
    }

    [Fact]
    public async Task Resolving_meets_the_resolution_clock_and_reopening_carries_on_with_the_time_used()
    {
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA resolve {Token()}", Urgency.High);
        factory.Clock.Set(Jan(11, 10, 30));
        await CommentAsync(agent, raised.Id, "Looking now.");

        // Tuesday 12:00: 10 working hours used (Monday 7h, Tuesday 3h).
        factory.Clock.Set(Jan(12, 12));
        using var tuesdayAgent = await factory.SignInAsync(TestUsers.Agent);
        var resolved = await tuesdayAgent.MoveAsync(await DetailAsync(tuesdayAgent, raised.Id), TicketStatus.Resolved, "Reinstalled the driver.");
        Assert.Equal(new SlaClockView(SlaState.Met, Jan(14, 10), Jan(12, 12), null, 1440, true), resolved.Sla.Resolution);

        // Wednesday 10:00 the requester says it's back: 14 hours left from now (Wednesday 7h, Thursday 7h).
        factory.Clock.Set(Jan(13, 10));
        using var wednesdayStaff = await factory.SignInAsync(TestUsers.Staff);
        using var wednesdayAgent = await factory.SignInAsync(TestUsers.Agent);
        await wednesdayStaff.MoveAsync(await DetailAsync(wednesdayStaff, raised.Id), TicketStatus.Open);

        var reopened = (await DetailAsync(wednesdayAgent, raised.Id)).Sla;
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(14, 16), null, null, 1440, true), reopened.Resolution);
        Assert.Equal(SlaState.Met, reopened.FirstResponse!.State); // a met first response stays met
    }

    [Fact]
    public async Task Resolving_before_anyone_replied_stops_the_first_response_clock()
    {
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA quick fix {Token()}", Urgency.High);

        factory.Clock.Set(Jan(11, 11));
        var resolved = await agent.MoveAsync(raised, TicketStatus.Resolved, "Fixed it remotely.");

        Assert.Equal(new SlaClockView(SlaState.Stopped, null, null, null, 240, true), resolved.Sla.FirstResponse);
        Assert.Equal(SlaState.Met, resolved.Sla.Resolution!.State);

        // A week later nothing has breached.
        factory.Clock.Set(Jan(18, 11));
        using var laterAgent = await factory.SignInAsync(TestUsers.Agent);
        Assert.Equal(SlaState.Stopped, (await DetailAsync(laterAgent, raised.Id)).Sla.FirstResponse!.State);
    }

    [Fact]
    public async Task A_priority_change_swaps_the_targets_and_keeps_the_time_used()
    {
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA priority {Token()}", Urgency.High);

        // 10:30, impact Medium makes it P2 High: 1h and 8h targets, 30 minutes already used.
        factory.Clock.Set(Jan(11, 10, 30));
        var high = await PatchAsync(agent, raised, new UpdateTicketRequest(0, Impact: Impact.Medium));
        Assert.Equal(Priority.High, high.Priority);
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(11, 11), null, null, 60, true), high.Sla.FirstResponse);
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(12, 10), null, null, 480, true), high.Sla.Resolution);

        // 10:45, impact High makes it P1: 45 minutes used is already past the 15-minute first response.
        factory.Clock.Set(Jan(11, 10, 45));
        var critical = await PatchAsync(agent, high, new UpdateTicketRequest(0, Impact: Impact.High));
        Assert.Equal(Priority.Critical, critical.Priority);
        Assert.Equal(new SlaClockView(SlaState.Breached, Jan(11, 10, 45), null, Jan(11, 10, 45), 15, true), critical.Sla.FirstResponse);
        // 45 minutes of 4 hours used: 3h15 left from 10:45.
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(11, 14), null, null, 240, true), critical.Sla.Resolution);

        // Editing something else leaves the clocks alone.
        factory.Clock.Set(Jan(11, 11));
        var renamed = await PatchAsync(agent, critical, new UpdateTicketRequest(0, Title: $"{raised.Title} (renamed)"));
        Assert.Equal(critical.Sla, renamed.Sla);
    }

    [Fact]
    public async Task Moving_to_a_team_on_other_hours_replans_the_running_clocks()
    {
        var lateTeam = await CreateTeamOnHoursAsync(new TimeOnly(12, 0), new TimeOnly(20, 0));
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA team move {Token()}", Urgency.High);

        // 11:00: an hour used on 9–5 hours. The late team works 12–8, so counting picks up at 12:00.
        factory.Clock.Set(Jan(11, 11));
        var moved = await PatchAsync(agent, raised, new UpdateTicketRequest(0, TeamId: lateTeam));

        Assert.Equal(lateTeam, moved.Team!.Id);
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(11, 15), null, null, 240, true), moved.Sla.FirstResponse);
        // 23 hours left: Monday 12–8, Tuesday 12–8, then 7 hours on Wednesday.
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(13, 19), null, null, 1440, true), moved.Sla.Resolution);
    }

    [Fact]
    public async Task Moving_to_a_team_on_other_hours_banks_an_overdue_clock_on_the_old_hours_and_leaves_a_paused_one()
    {
        var lateTeam = await CreateTeamOnHoursAsync(new TimeOnly(12, 0), new TimeOnly(20, 0));
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA team move while paused {Token()}", Urgency.High);

        // 11:30: Pending, with 90 minutes of resolution time used. The first response keeps running, due 14:00.
        factory.Clock.Set(Jan(11, 11, 30));
        var pending = await agent.MoveAsync(raised, TicketStatus.Pending);

        // 15:00: moved while the first response is overdue (no sweep yet) and the resolution clock is paused.
        // The overdue clock keeps its 14:00 breach and banks 10:00–15:00 on the old 9–5 hours (300 minutes);
        // the paused clock has nothing to recount.
        factory.Clock.Set(Jan(11, 15));
        var moved = await PatchAsync(agent, pending, new UpdateTicketRequest(0, TeamId: lateTeam));
        Assert.Equal(new SlaClockView(SlaState.Breached, Jan(11, 15), null, Jan(11, 14), 240, true), moved.Sla.FirstResponse);
        Assert.Equal(new SlaClockView(SlaState.Paused, null, null, null, 1440, true), moved.Sla.Resolution);
        Assert.Equal(300, (await factory.ClockAsync(raised.Id, ClockKind.FirstResponse)).AccumulatedMinutes, 6);

        // Tuesday 10:00, back to Open: the 1,350 minutes left count on the late team's 12–8 hours (not 9–5, which
        // would make it Thursday 16:30): Tuesday 12–8, Wednesday 12–8, then 6 h 30 on Thursday.
        factory.Clock.Set(Jan(12, 10));
        using var tuesdayAgent = await factory.SignInAsync(TestUsers.Agent);
        var resumed = await tuesdayAgent.MoveAsync(await DetailAsync(tuesdayAgent, raised.Id), TicketStatus.Open);
        Assert.Equal(new SlaClockView(SlaState.Running, Jan(14, 18, 30), null, null, 1440, true), resumed.Sla.Resolution);
        Assert.Equal(Jan(11, 14), resumed.Sla.FirstResponse!.BreachedAt);

        // Tuesday 13:00, the first reply: 300 minutes on the old hours, then Monday 15–20 and Tuesday 12–13 on the
        // new ones. Counting the whole time on the new hours would give 540.
        factory.Clock.Set(Jan(12, 13));
        await CommentAsync(tuesdayAgent, raised.Id, "Found it: the cable was loose.");
        var firstResponse = await factory.ClockAsync(raised.Id, ClockKind.FirstResponse);
        Assert.Equal(Jan(12, 13), firstResponse.MetAt);
        Assert.Equal(Jan(11, 14), firstResponse.BreachedAt);
        Assert.Equal(660, firstResponse.AccumulatedMinutes, 6);
    }

    [Fact]
    public async Task Lowering_a_ticket_onto_a_round_the_clock_policy_counts_round_the_clock_even_on_short_hours()
    {
        // One working hour a weekday couldn't fit P5's 60,000 minutes as working time (that's 1,000 working days),
        // but this P5 counts round the clock, so the ticket's clocks switch to round the clock at the change.
        var shortTeam = await CreateTeamOnHoursAsync(new TimeOnly(9, 0), new TimeOnly(10, 0));
        await PutPlanningAsync(new UpdateSlaPolicyRequest(960, 60_000, false, 50));
        try
        {
            var (staff, agent) = await SignInAtAsync(Jan(11, 9));
            using var _ = staff;
            using var __ = agent;
            var raised = await staff.RaiseAsync($"SLA onto 24/7 {Token()}", Urgency.Medium);
            Assert.Equal(Priority.Low, raised.Priority);
            var moved = await PatchAsync(agent, raised, new UpdateTicketRequest(0, TeamId: shortTeam));

            // 09:30: urgency Low makes it P5. 30 working minutes used, the rest counted round the clock from now.
            factory.Clock.Set(Jan(11, 9, 30));
            var planning = await PatchAsync(agent, moved, new UpdateTicketRequest(0, Urgency: Urgency.Low));
            Assert.Equal(Priority.Planning, planning.Priority);
            Assert.Equal(new SlaClockView(SlaState.Running, Jan(11, 9, 30).AddMinutes(960 - 30), null, null, 960, false), planning.Sla.FirstResponse);
            Assert.Equal(new SlaClockView(SlaState.Running, Jan(11, 9, 30).AddMinutes(60_000 - 30), null, null, 60_000, false), planning.Sla.Resolution);
            Assert.Equal(50, (await factory.ClockAsync(raised.Id, ClockKind.Resolution)).AtRiskPercent);

            // Tuesday 02:00: the first response (due 01:00) has breached. The sweep raises the ticket to P4 and puts
            // the resolution clock back on P4's working-hours target, keeping the 30 + 990 minutes it has counted.
            var result = await factory.SweepAsync(Jan(12, 2), raised.Id);
            Assert.Equal(new SweepResult(AtRisk: 0, Breached: 1, PriorityRaised: 1, Deferred: 0), result);
            var resolution = await factory.ClockAsync(raised.Id, ClockKind.Resolution);
            Assert.Equal(Priority.Low, (await factory.TicketAsync(raised.Id)).Priority);
            Assert.True(resolution.UsesBusinessHours);
            Assert.Equal(2400, resolution.TargetMinutes);
            Assert.Equal(75, resolution.AtRiskPercent);
            Assert.Equal(1020, resolution.AccumulatedMinutes, 6);
        }
        finally
        {
            factory.Clock.Reset(); // sign the admin in at real time again
            await PutPlanningAsync(new UpdateSlaPolicyRequest(960, 4800, true, 75));
        }
    }

    private async Task PutPlanningAsync(UpdateSlaPolicyRequest policy)
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        using var response = await admin.PutAsync("/api/sla/policies/Planning", JsonContent.Create(policy, options: TestJson.Options));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Closing_stops_whatever_is_still_counting()
    {
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA close {Token()}", Urgency.High);

        factory.Clock.Set(Jan(11, 11));
        var closed = await agent.MoveAsync(raised, TicketStatus.Closed, "Duplicate of another ticket.");
        Assert.Equal(new SlaClockView(SlaState.Stopped, null, null, null, 240, true), closed.Sla.FirstResponse);
        Assert.Equal(new SlaClockView(SlaState.Stopped, null, null, null, 1440, true), closed.Sla.Resolution);

        factory.Clock.Set(Jan(25, 11));
        using var laterAgent = await factory.SignInAsync(TestUsers.Agent);
        Assert.Equal(closed.Sla, (await DetailAsync(laterAgent, raised.Id)).Sla);
    }

    [Fact]
    public async Task Auto_closing_a_resolved_ticket_keeps_its_met_clocks()
    {
        var (staff, agent) = await SignInAtAsync(Jan(11, 10));
        using var _ = staff;
        using var __ = agent;
        var raised = await staff.RaiseAsync($"SLA auto-close {Token()}", Urgency.High);
        factory.Clock.Set(Jan(11, 10, 30));
        await CommentAsync(agent, raised.Id, "Try restarting it.");
        factory.Clock.Set(Jan(11, 11));
        var resolved = await agent.MoveAsync(await DetailAsync(agent, raised.Id), TicketStatus.Resolved, "Restarted.");

        Assert.Equal(1, await factory.CloseStaleResolvedAsync(Jan(19, 11), raised.Id));

        factory.Clock.Set(Jan(19, 12));
        using var laterAgent = await factory.SignInAsync(TestUsers.Agent);
        var closed = await DetailAsync(laterAgent, raised.Id);
        Assert.Equal(TicketStatus.Closed, closed.Status);
        Assert.Equal(resolved.Sla, closed.Sla);
    }

    /// <summary>A team (and its own calendar) working <paramref name="opens"/>–<paramref name="closes"/> on weekdays, London time.</summary>
    private async Task<int> CreateTeamOnHoursAsync(TimeOnly opens, TimeOnly closes)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var calendar = new BusinessCalendar
        {
            Name = $"Hours {Token()}",
            TimeZoneId = "Europe/London",
            HolidayDivision = "england-and-wales",
            WorkDays = WorkWeek.Weekdays,
            OpensAt = opens,
            ClosesAt = closes,
        };
        db.BusinessCalendars.Add(calendar);
        await db.SaveChangesAsync();
        var team = new Team { Name = $"Late shift {Token()}", CalendarId = calendar.Id };
        db.Teams.Add(team);
        await db.SaveChangesAsync();
        return team.Id;
    }
}
