using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Sla;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests.Sla;

/// <summary>Seeds SLA clocks and escalations straight into the database, and runs the sweep as of a chosen time.</summary>
public static class SlaTestData
{
    /// <summary>
    /// Raises a ticket as staff through the API (so staff own it), then sets its team and priority and replaces
    /// any clocks it has with <paramref name="clocks"/>.
    /// </summary>
    public static async Task<int> SeedTicketAsync(
        this PostgresApiFactory factory,
        HttpClient staff,
        int? teamId,
        Impact impact,
        Urgency urgency,
        params SlaClock[] clocks)
    {
        var raised = await staff.RaiseAsync($"SLA sweep {TicketTestHelpers.Token()}");

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var ticket = await db.Tickets.SingleAsync(t => t.Id == raised.Id);
        ticket.SetTeam(teamId);
        ticket.SetPriorityInputs(impact, urgency);

        // Ticket events may already have started clocks; these tests set their own.
        await db.SlaClocks.Where(c => c.TicketId == ticket.Id).ExecuteDeleteAsync();
        foreach (var clock in clocks)
        {
            clock.TicketId = ticket.Id;
            db.SlaClocks.Add(clock);
        }

        await db.SaveChangesAsync();
        return ticket.Id;
    }

    /// <summary>A 24/7 clock that started at <paramref name="since"/> with nothing banked, so due and at-risk are plain sums.</summary>
    public static SlaClock Running(ClockKind kind, int targetMinutes, DateTimeOffset since, int atRiskPercent = 75) => new()
    {
        Kind = kind,
        TargetMinutes = targetMinutes,
        AccumulatedMinutes = 0,
        RunningSince = since,
        DueAt = since.AddMinutes(targetMinutes),
        AtRiskAt = since.AddMinutes(targetMinutes * atRiskPercent / 100.0),
        UsesBusinessHours = false,
    };

    public static async Task<SweepResult> SweepAsync(this PostgresApiFactory factory, DateTimeOffset now, params int[] ticketIds)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SlaSweep>().RunOnceAsync(now, CancellationToken.None, ticketIds);
    }

    public static async Task<T> QueryAsync<T>(this PostgresApiFactory factory, Func<TicketlineDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<TicketlineDbContext>());
    }

    public static Task<Guid> UserIdAsync(this PostgresApiFactory factory, string email) =>
        factory.QueryAsync(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());

    public static Task<List<Escalation>> EscalationsAsync(this PostgresApiFactory factory, int ticketId) =>
        factory.QueryAsync(db => db.Escalations.AsNoTracking()
            .Where(e => e.TicketId == ticketId)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.Id)
            .ToListAsync());

    public static Task<Ticket> TicketAsync(this PostgresApiFactory factory, int ticketId) =>
        factory.QueryAsync(db => db.Tickets.AsNoTracking().SingleAsync(t => t.Id == ticketId));

    public static Task<SlaClock> ClockAsync(this PostgresApiFactory factory, int ticketId, ClockKind kind) =>
        factory.QueryAsync(db => db.SlaClocks.AsNoTracking().SingleAsync(c => c.TicketId == ticketId && c.Kind == kind));

    public static Task<List<TicketComment>> NotesAsync(this PostgresApiFactory factory, int ticketId) =>
        factory.QueryAsync(db => db.TicketComments.AsNoTracking()
            .Where(c => c.TicketId == ticketId && c.AuthorId == SystemUser.Id)
            .ToListAsync());
}
