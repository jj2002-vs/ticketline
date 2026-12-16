using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Sla;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.Sla.SlaHookTests;

namespace Ticketline.Api.Tests.Sla;

/// <summary>
/// Tickets raised before SLAs existed get clocks replayed from their history at startup. These tests insert such
/// tickets straight into their own database (no clocks), then run the backfill as startup would.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SlaBackfillTests(PostgresApiFactory factory) : IDisposable
{
    public void Dispose() => factory.Clock.Reset();

    [Fact]
    public async Task Older_tickets_get_clocks_replayed_from_their_history_once()
    {
        await using var app = await IsolatedApp.StartAsync(factory);
        var staffId = await app.Factory.UserIdAsync(TestUsers.Staff);
        var agentId = await app.Factory.UserIdAsync(TestUsers.Agent);

        // All P3 (first response 4h, resolution 24h), raised Monday 11 January at 10:00.
        int unanswered, answered, waiting, resolved, closed, half;
        await using (var scope = app.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
            unanswered = await AddAsync(db, "unanswered");
            answered = await AddAsync(db, "answered", t =>
            {
                db.TicketComments.Add(TicketComment.Create(t.Id, agentId, "Checking.", isInternal: true, Jan(11, 10, 10)));
                db.TicketComments.Add(TicketComment.Create(t.Id, staffId, "Any news?", isInternal: false, Jan(11, 10, 20)));
                db.TicketComments.Add(TicketComment.Create(t.Id, agentId, "On it.", isInternal: false, Jan(11, 10, 30)));
            });
            waiting = await AddAsync(db, "waiting", t => t.MoveTo(TicketStatus.Pending, null, Jan(11, 11, 30)));
            resolved = await AddAsync(db, "resolved", t => t.MoveTo(TicketStatus.Resolved, "Fixed.", Jan(12, 12)));
            closed = await AddAsync(db, "closed", t =>
            {
                t.MoveTo(TicketStatus.Resolved, "Fixed.", Jan(11, 12));
                t.MoveTo(TicketStatus.Closed, null, Jan(11, 13));
            });
            half = await AddAsync(db, "half done");
            var firstResponse = new SlaClock { TicketId = half, Kind = ClockKind.FirstResponse, TargetMinutes = 240, MetAt = Jan(11, 11) };
            db.SlaClocks.Add(firstResponse);
            await db.SaveChangesAsync();
        }

        factory.Clock.Set(Jan(13, 13));
        await using (var scope = app.Factory.Services.CreateAsyncScope())
        {
            // Five open tickets × two clocks, minus the one clock "half done" already had; the closed one gets none.
            Assert.Equal(9, await SlaBackfill.RunAsync(scope.ServiceProvider));
            Assert.Equal(0, await SlaBackfill.RunAsync(scope.ServiceProvider));
        }

        using var agent = await app.Factory.SignInAsync(TestUsers.Agent);
        async Task<TicketSla> SlaOf(int id) => (await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{id}")).Sla;

        // Nobody answered by Monday 14:00; resolution is still on course for Thursday 10:00.
        Assert.Equal(new TicketSla(
                new SlaClockView(SlaState.Breached, Jan(11, 14), null, Jan(11, 14), 240, true),
                new SlaClockView(SlaState.AtRisk, Jan(14, 10), null, null, 1440, true)),
            await SlaOf(unanswered));

        // Only the public reply from IT counts: not the internal note, not the requester's message.
        Assert.Equal(new SlaClockView(SlaState.Met, Jan(11, 14), Jan(11, 10, 30), null, 240, true), (await SlaOf(answered)).FirstResponse);

        // Pending: paused at its last update (90 minutes used).
        Assert.Equal(new SlaClockView(SlaState.Paused, null, null, null, 1440, true), (await SlaOf(waiting)).Resolution);

        // Resolved before anyone replied: resolution met when it was resolved, first response stopped (late).
        var fixedSla = await SlaOf(resolved);
        Assert.Equal(new SlaClockView(SlaState.Met, Jan(14, 10), Jan(12, 12), null, 1440, true), fixedSla.Resolution);
        Assert.Equal(new SlaClockView(SlaState.Stopped, null, null, Jan(11, 14), 240, true), fixedSla.FirstResponse);

        Assert.Equal(TicketSla.None, await SlaOf(closed));
        Assert.Equal(SlaState.Met, (await SlaOf(half)).FirstResponse!.State); // the existing clock was left alone
        Assert.Equal(SlaState.AtRisk, (await SlaOf(half)).Resolution!.State);

        async Task<int> AddAsync(TicketlineDbContext db, string name, Action<Ticket>? history = null)
        {
            var ticket = new Ticket
            {
                Title = $"Before SLAs: {name}",
                Description = "Raised before SLA clocks existed.",
                CategoryId = 2,
                Department = "Finance",
                RequesterId = staffId,
                CreatedAt = Jan(11, 10),
                UpdatedAt = Jan(11, 10),
            };
            ticket.SetPriorityInputs(Impact.Low, Urgency.High);
            ticket.SetTeam(TeamIds.ServiceDesk);
            db.Tickets.Add(ticket);
            await db.SaveChangesAsync();
            history?.Invoke(ticket);
            await db.SaveChangesAsync();
            return ticket.Id;
        }
    }

    [Fact]
    public async Task Sample_tickets_get_real_clocks()
    {
        await using var app = await IsolatedApp.StartAsync(factory);
        await using var scope = app.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        Assert.Equal(SampleDataSeeder.TicketCount, await SampleDataSeeder.SeedAsync(scope.ServiceProvider));

        var tickets = await db.Tickets.AsNoTracking().ToListAsync();
        var clocks = (await db.SlaClocks.AsNoTracking().ToListAsync()).ToLookup(c => c.TicketId);

        Assert.All(tickets, t => Assert.Equal(2, clocks[t.Id].Count()));
        Assert.All(tickets.Where(t => t.Status == TicketStatus.Resolved), t =>
            Assert.NotNull(clocks[t.Id].Single(c => c.Kind == ClockKind.Resolution).MetAt));
        Assert.All(tickets.Where(t => t.Status == TicketStatus.Closed), t =>
            Assert.All(clocks[t.Id], c => Assert.Null(c.RunningSince)));
        Assert.All(tickets.Where(t => t.Status == TicketStatus.Pending), t =>
            Assert.Null(clocks[t.Id].Single(c => c.Kind == ClockKind.Resolution).RunningSince));
        Assert.All(tickets.Where(t => t.Status is TicketStatus.New or TicketStatus.Open), t =>
            Assert.NotNull(clocks[t.Id].Single(c => c.Kind == ClockKind.Resolution).RunningSince));
        Assert.Contains(clocks.SelectMany(g => g), c => c.Kind == ClockKind.FirstResponse && c.MetAt is not null);
    }
}
