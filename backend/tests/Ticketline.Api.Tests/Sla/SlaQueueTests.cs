using System.Net;
using Ticketline.Api.Sla;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.Sla.SlaHookTests;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests.Sla;

/// <summary>The queue's SLA views: <c>sort=due</c> and the <c>sla</c> filters, on tickets in known states.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SlaQueueTests(PostgresApiFactory factory) : IDisposable
{
    public void Dispose() => factory.Clock.Reset();

    [Fact]
    public async Task Agents_can_sort_by_due_time_and_filter_by_SLA_state()
    {
        var tag = Token();
        var staffId = await factory.UserIdAsync(TestUsers.Staff);

        // Every ticket gets a reply straight away, so only the resolution clocks matter here.
        var breached = await RaiseAsync(Jan(8, 10), Impact.Low, "breached");   // P3 due Wed 13 10:00
        var atRisk = await RaiseAsync(Jan(11, 10), Impact.Low, "at risk");     // P3 due Thu 14 10:00, at risk from Wed 12:00
        var onTrack = await RaiseAsync(Jan(12, 10), Impact.Low, "on track");   // P3 due Fri 15 10:00, at risk from Thu 12:00
        var waiting = await RaiseAsync(Jan(11, 10), Impact.Low, "waiting");
        await MoveAsync(waiting, Jan(11, 11), TicketStatus.Pending);
        var today = await RaiseAsync(Jan(13, 12, 30), Impact.High, "due today"); // P1 due Wed 13 16:30
        var fixedOne = await RaiseAsync(Jan(11, 10), Impact.Low, "fixed");
        await MoveAsync(fixedOne, Jan(11, 11), TicketStatus.Resolved, "Done.");

        factory.Clock.Set(Jan(13, 13));
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        using var staff = await factory.SignInAsync(TestUsers.Staff);

        async Task<List<int>> Ids(string query) =>
            [.. (await agent.ListAsync($"search={tag}&{query}")).Items.Select(t => t.Id)];

        // Breached first, then running clocks soonest due first, then the rest (paused, met).
        var byDue = await Ids("sort=due&pageSize=100");
        Assert.Equal([breached, today, atRisk, onTrack], byDue.Take(4));
        Assert.Equal([waiting, fixedOne], byDue.Skip(4).Order());

        Assert.Equal([breached], await Ids("sla=breached"));
        Assert.Equal([atRisk], await Ids("sla=atRisk"));
        Assert.Equal([today], await Ids("sla=dueToday"));
        Assert.Equal([atRisk], await Ids("status=New&status=Open&status=Pending&sla=atRisk"));

        var rows = (await agent.ListAsync($"search={tag}&sort=due")).Items;
        Assert.Equal(SlaState.Breached, rows.Single(r => r.Id == breached).Sla.Resolution!.State);
        Assert.Equal(Jan(13, 10), rows.Single(r => r.Id == breached).Sla.Resolution!.BreachedAt);
        Assert.Equal(SlaState.AtRisk, rows.Single(r => r.Id == atRisk).Sla.Resolution!.State);
        Assert.Equal(SlaState.Running, rows.Single(r => r.Id == onTrack).Sla.Resolution!.State);
        Assert.Equal(SlaState.Paused, rows.Single(r => r.Id == waiting).Sla.Resolution!.State);
        Assert.Equal(SlaState.Met, rows.Single(r => r.Id == fixedOne).Sla.Resolution!.State);

        // Staff can't filter by SLA, and nobody can use a filter that doesn't exist.
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.GetAsync("/api/tickets?sla=breached")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agent.GetAsync("/api/tickets?sla=late")).StatusCode);

        async Task<int> RaiseAsync(DateTimeOffset at, Impact impact, string name)
        {
            factory.Clock.Set(at);
            using var raiser = await factory.SignInAsync(TestUsers.Agent);
            var category = await raiser.CategoryIdAsync("Software");
            var response = await raiser.PostJsonAsync("/api/tickets", new CreateTicketRequest(
                $"Queue {tag} {name}", "For the SLA queue test.", category, Urgency.High, Impact: impact, RequesterId: staffId));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var ticket = await response.ReadJsonAsync<TicketDetail>();
            var reply = await raiser.PostJsonAsync($"/api/tickets/{ticket.Id}/comments", new CreateCommentRequest("Looking into it."));
            Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
            return ticket.Id;
        }

        async Task MoveAsync(int id, DateTimeOffset at, TicketStatus status, string? resolution = null)
        {
            factory.Clock.Set(at);
            using var mover = await factory.SignInAsync(TestUsers.Agent);
            var ticket = await mover.GetJsonAsync<TicketDetail>($"/api/tickets/{id}");
            await mover.MoveAsync(ticket, status, resolution);
        }
    }
}
