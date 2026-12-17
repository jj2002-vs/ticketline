using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Live;
using Ticketline.Api.Sla;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.Sla.SlaTestData;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests.Live;

/// <summary>
/// The live stream end to end: who receives which events, that nothing is sent for a change that didn't
/// commit, and that connections are limited, kept alive and cleaned up.
/// </summary>
/// <remarks>
/// To prove a connection did NOT receive something, each test then makes a change that connection can see
/// (a "marker") and reads up to it: events reach a connection in the order they were published.
/// </remarks>
[Collection(DatabaseCollection.Name)]
public sealed class LiveEventTests(PostgresApiFactory factory)
{
    private const string OtherStaff = "daniel.okafor@ticketline.test";

    private static readonly string[] AllowedPayloadFields = ["id", "kind", "ticketId", "actorId", "actorName", "at", "fields"];

    [Fact]
    public async Task Agents_hear_about_new_tickets_with_who_raised_them_and_nothing_else()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        await using var live = await LiveStream.OpenAsync(agent);

        var ticket = await staff.RaiseAsync($"Live: new ticket {Token()}", description: "Secret description text");

        var created = await live.NextAsync(e => e.Is(LiveEventKinds.TicketCreated, ticket.Id));
        Assert.Equal("Priya Shah", created.GetProperty("actorName").GetString());
        Assert.True(created.GetProperty("id").GetInt64() > 0);
        // Hints only: no title, description, email or other ticket content travels over the stream.
        Assert.All(created.EnumerateObject(), property => Assert.Contains(property.Name, AllowedPayloadFields));
        Assert.DoesNotContain("Secret", created.GetRawText());
    }

    [Fact]
    public async Task Ticket_changes_say_which_fields_changed_and_who_changed_them()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        var ticket = await staff.RaiseAsync($"Live: changes {Token()}");
        await using var live = await LiveStream.OpenAsync(staff);

        var response = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}",
            new UpdateTicketRequest(ticket.Version, Impact: Impact.High, Location: "Floor 4"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = await live.NextAsync(e => e.Is(LiveEventKinds.TicketUpdated, ticket.Id));
        Assert.Equal("Tom Reid", updated.GetProperty("actorName").GetString());
        Assert.Equal(["priority", "details"], updated.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
    }

    [Fact]
    public async Task Staff_only_hear_about_their_own_tickets_and_never_internal_notes()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        var mine = await staff.RaiseAsync($"Live: mine {Token()}");
        var other = await factory.UserIdAsync(OtherStaff);
        await using var live = await LiveStream.OpenAsync(staff);

        // Someone else's ticket, raised for them by an agent, and an internal note on mine.
        var category = await agent.CategoryIdAsync("Software");
        var theirs = await (await agent.PostJsonAsync("/api/tickets",
            new CreateTicketRequest($"Live: theirs {Token()}", "Not Priya's business.", category, Urgency.Low, RequesterId: other)))
            .ReadJsonAsync<TicketDetail>();
        await agent.PostJsonAsync($"/api/tickets/{mine.Id}/comments", new CreateCommentRequest("Internal only", IsInternal: true));
        // A public reply on mine is for Priya.
        await agent.PostJsonAsync($"/api/tickets/{mine.Id}/comments", new CreateCommentRequest("We're on it."));

        var marker = await staff.RaiseAsync($"Live: marker {Token()}");
        var seen = await live.UntilAsync(e => e.Is(LiveEventKinds.TicketCreated, marker.Id));

        Assert.DoesNotContain(seen, e => e.IsAbout(theirs.Id));
        var onMine = seen.Where(e => e.IsAbout(mine.Id)).ToList();
        var reply = Assert.Single(onMine);
        Assert.Equal(LiveEventKinds.CommentAdded, reply.Kind());
        Assert.Equal("Tom Reid", reply.GetProperty("actorName").GetString());
    }

    [Fact]
    public async Task Agents_hear_about_internal_notes_and_a_staff_reply_that_reopens_a_ticket()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        var ticket = await staff.RaiseAsync($"Live: reopen {Token()}");
        var open = await agent.MoveAsync(ticket, TicketStatus.Open);
        await agent.MoveAsync(open, TicketStatus.Pending);
        await using var live = await LiveStream.OpenAsync(agent);

        await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/comments", new CreateCommentRequest("Note to self", IsInternal: true));
        await staff.PostJsonAsync($"/api/tickets/{ticket.Id}/comments", new CreateCommentRequest("Here's the screenshot."));

        var seen = await live.UntilAsync(e => e.Is(LiveEventKinds.TicketUpdated, ticket.Id));
        Assert.Equal(
            [LiveEventKinds.CommentAdded, LiveEventKinds.CommentAdded, LiveEventKinds.TicketUpdated],
            seen.Where(e => e.IsAbout(ticket.Id)).Select(e => e.Kind()));
        Assert.Equal(["status"], seen[^1].GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        Assert.Equal("Priya Shah", seen[^1].GetProperty("actorName").GetString());
    }

    [Fact]
    public async Task A_change_that_is_refused_or_rolled_back_sends_nothing()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        var ticket = await staff.RaiseAsync($"Live: refused {Token()}");
        var current = await agent.MoveAsync(ticket, TicketStatus.Open);
        await using var live = await LiveStream.OpenAsync(agent);

        // A stale version is a 409: the save fails inside its transaction and nothing commits.
        var stale = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}", new UpdateTicketRequest(ticket.Version, Impact: Impact.High));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        // An invalid move is refused before anything is saved.
        var invalid = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/status", new ChangeStatusRequest(current.Version, TicketStatus.Closed));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var marker = await staff.RaiseAsync($"Live: marker {Token()}");
        var seen = await live.UntilAsync(e => e.Is(LiveEventKinds.TicketCreated, marker.Id));
        Assert.DoesNotContain(seen, e => e.IsAbout(ticket.Id));
    }

    [Fact]
    public async Task At_risk_and_escalations_reach_agents_and_only_the_notified_lead_never_staff()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var tom = await factory.SignInAsync(TestUsers.Agent);
        using var alex = await factory.SignInAsync(TestUsers.Admin);
        var tomId = await factory.UserIdAsync(TestUsers.Agent);
        var start = new DateTimeOffset(2026, 3, 10, 9, 0, 0, TimeSpan.Zero);

        var previousLead = await SetLeadAsync(TeamIds.DesktopSupport, tomId);
        try
        {
            var id = await factory.SeedTicketAsync(staff, TeamIds.DesktopSupport, Impact.Medium, Urgency.Medium,
                Running(ClockKind.Resolution, 1440, start)); // at risk from 1080 minutes in
            await using var tomLive = await LiveStream.OpenAsync(tom);
            await using var alexLive = await LiveStream.OpenAsync(alex);
            await using var staffLive = await LiveStream.OpenAsync(staff);

            Assert.Equal(1, (await factory.SweepAsync(start.AddMinutes(1100), id)).AtRisk);

            await tomLive.NextAsync(e => e.Is(LiveEventKinds.SlaChanged, id));
            var escalation = await tomLive.NextAsync(e => e.Is(LiveEventKinds.EscalationCreated, id));
            Assert.Equal("Ticketline", escalation.GetProperty("actorName").GetString());

            var marker = await staff.RaiseAsync($"Live: marker {Token()}");
            var alexSaw = await alexLive.UntilAsync(e => e.Is(LiveEventKinds.TicketCreated, marker.Id));
            Assert.Contains(alexSaw, e => e.Is(LiveEventKinds.SlaChanged, id));
            Assert.DoesNotContain(alexSaw, e => e.Kind() == LiveEventKinds.EscalationCreated);

            var staffSaw = await staffLive.UntilAsync(e => e.Is(LiveEventKinds.TicketCreated, marker.Id));
            Assert.DoesNotContain(staffSaw, e => e.IsAbout(id));
        }
        finally
        {
            await SetLeadAsync(TeamIds.DesktopSupport, previousLead);
        }
    }

    [Fact]
    public async Task A_breach_tells_staff_only_that_the_priority_changed()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var start = new DateTimeOffset(2026, 3, 10, 9, 0, 0, TimeSpan.Zero);
        var id = await factory.SeedTicketAsync(staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
            Running(ClockKind.FirstResponse, 240, start));
        await using var staffLive = await LiveStream.OpenAsync(staff);
        await using var agentLive = await LiveStream.OpenAsync(agent);

        Assert.Equal(1, (await factory.SweepAsync(start.AddMinutes(250), id)).Breached);

        var agentSaw = await agentLive.UntilAsync(e => e.Is(LiveEventKinds.TicketUpdated, id));
        Assert.Equal(
            [LiveEventKinds.SlaChanged, LiveEventKinds.CommentAdded, LiveEventKinds.TicketUpdated],
            agentSaw.Where(e => e.IsAbout(id)).Select(e => e.Kind()));

        var marker = await staff.RaiseAsync($"Live: marker {Token()}");
        var staffSaw = await staffLive.UntilAsync(e => e.Is(LiveEventKinds.TicketCreated, marker.Id));
        var change = Assert.Single(staffSaw, e => e.IsAbout(id));
        Assert.Equal(LiveEventKinds.TicketUpdated, change.Kind());
        Assert.Equal(["priority"], change.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
    }

    [Fact]
    public async Task Auto_close_tells_the_requester()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var ticket = await staff.RaiseAsync($"Live: auto-close {Token()}");
        var open = await agent.MoveAsync(ticket, TicketStatus.Open);
        await agent.MoveAsync(open, TicketStatus.Resolved, "Replaced the cable.");
        await using var live = await LiveStream.OpenAsync(staff);

        Assert.Equal(1, await factory.CloseStaleResolvedAsync(DateTimeOffset.UtcNow.AddDays(8), ticket.Id));

        var closed = await live.NextAsync(e => e.Is(LiveEventKinds.TicketClosed, ticket.Id));
        Assert.Equal("Ticketline", closed.GetProperty("actorName").GetString());
    }

    [Fact]
    public async Task Each_person_can_have_five_streams_and_closed_ones_are_cleaned_up()
    {
        const string email = "james.patel@ticketline.test";
        using var client = await factory.SignInAsync(email);
        var userId = await factory.UserIdAsync(email);
        var bus = factory.Services.GetRequiredService<ILiveEvents>();
        var limiter = factory.Services.GetRequiredService<LiveConnectionLimiter>();
        var before = bus.SubscriberCount;

        var streams = new List<LiveStream>();
        try
        {
            for (var i = 0; i < 5; i++)
            {
                streams.Add(await LiveStream.OpenAsync(client));
            }
            Assert.Equal(before + 5, bus.SubscriberCount);

            using var sixth = await client.GetAsync("/api/events", HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
            Assert.Equal("application/problem+json", sixth.Content.Headers.ContentType?.MediaType);

            // Closing a tab frees its place.
            await streams[0].DisposeAsync();
            streams.RemoveAt(0);
            await WaitUntilAsync(() => limiter.OpenFor(userId) == 4);
            streams.Add(await LiveStream.OpenAsync(client));
        }
        finally
        {
            foreach (var stream in streams)
            {
                await stream.DisposeAsync();
            }
        }

        await WaitUntilAsync(() => limiter.OpenFor(userId) == 0 && bus.SubscriberCount == before);
    }

    [Fact]
    public async Task The_stream_has_the_right_headers_and_a_heartbeat_keeps_it_alive()
    {
        await using var quickHeartbeat = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Live:HeartbeatSeconds"] = "1",
            })));
        using var agent = await quickHeartbeat.SignInAsync(TestUsers.Agent);
        await using var live = await LiveStream.OpenAsync(agent);

        Assert.Equal("text/event-stream", live.Response.Content.Headers.ContentType?.MediaType);
        Assert.True(live.Response.Headers.CacheControl?.NoStore);
        Assert.Equal("no", live.Response.Headers.GetValues("X-Accel-Buffering").Single());
        await live.NextLineAsync(line => line == ": heartbeat", TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Signed_out_visitors_cannot_open_the_stream()
    {
        using var anonymous = factory.CreateClient();

        using var response = await anonymous.GetAsync("/api/events", HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void A_connection_that_falls_behind_drops_the_oldest_events_and_is_told_to_resync()
    {
        var bus = new LiveEventBus(bufferSize: 2);
        var viewer = new LiveViewer(Guid.NewGuid(), IsAgent: true);
        using var subscription = bus.Subscribe(viewer);

        for (var ticketId = 1; ticketId <= 3; ticketId++)
        {
            bus.Publish(new LiveEvent(LiveEventKinds.TicketUpdated, LiveAudience.Agents, DateTimeOffset.UtcNow) { TicketId = ticketId });
        }

        Assert.True(subscription.TakeMissedEvents());
        Assert.False(subscription.TakeMissedEvents()); // only once per overflow
        var kept = new List<int?>();
        while (subscription.Reader.TryRead(out var liveEvent))
        {
            kept.Add(liveEvent.TicketId);
        }
        Assert.Equal([2, 3], kept);
    }

    [Fact]
    public void Events_are_delivered_only_to_the_people_allowed_to_see_them()
    {
        var requester = Guid.NewGuid();
        var lead = Guid.NewGuid();
        var staff = new LiveViewer(requester, IsAgent: false);
        var otherStaff = new LiveViewer(Guid.NewGuid(), IsAgent: false);
        var agent = new LiveViewer(Guid.NewGuid(), IsAgent: true);
        var leadAgent = new LiveViewer(lead, IsAgent: true);
        var at = DateTimeOffset.UtcNow;

        var ticketEvent = new LiveEvent(LiveEventKinds.TicketUpdated, LiveAudience.TicketParticipants, at) { RequesterId = requester };
        var agentsOnly = new LiveEvent(LiveEventKinds.SlaChanged, LiveAudience.Agents, at) { RequesterId = requester };
        var escalation = new LiveEvent(LiveEventKinds.EscalationCreated, LiveAudience.Recipient, at) { RecipientId = lead };

        Assert.Equal([true, false, true, true], new[] { staff, otherStaff, agent, leadAgent }.Select(ticketEvent.IsVisibleTo));
        Assert.Equal([false, false, true, true], new[] { staff, otherStaff, agent, leadAgent }.Select(agentsOnly.IsVisibleTo));
        Assert.Equal([false, false, false, true], new[] { staff, otherStaff, agent, leadAgent }.Select(escalation.IsVisibleTo));
    }

    private async Task<Guid?> SetLeadAsync(int teamId, Guid? leadId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var team = await db.Teams.SingleAsync(t => t.Id == teamId);
        var previous = team.LeadId;
        team.LeadId = leadId;
        await db.SaveChangesAsync();
        return previous;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition not met in time.");
            }
            await Task.Delay(25);
        }
    }
}
