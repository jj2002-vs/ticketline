using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Data;
using Ticketline.Api.Live;
using Ticketline.Api.Sla;

namespace Ticketline.Api.Tickets;

public static class TicketMaintenance
{
    /// <summary>
    /// Closes tickets that have sat in Resolved for longer than <see cref="TicketWorkflow.AutoCloseAfter"/>.
    /// Each ticket is closed on its own, so one that changes at the same moment (e.g. the requester reopens it)
    /// is simply left for the next run instead of failing the whole batch. Closing stops any SLA clock still counting
    /// (an unmet clock is frozen; a met one stays met).
    /// </summary>
    /// <param name="onlyTicketIds">Limit the run to these tickets (tests use this to stay clear of each other's data).</param>
    /// <param name="live">Tells open browsers about each ticket closed, once it has committed.</param>
    /// <returns>How many tickets were closed.</returns>
    public static async Task<int> CloseStaleResolvedTicketsAsync(
        TicketlineDbContext db,
        SlaService sla,
        DateTimeOffset now,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<int>? onlyTicketIds = null,
        LiveNotifier? live = null)
    {
        var cutoff = now - TicketWorkflow.AutoCloseAfter;
        var candidates = db.Tickets.Where(t => t.Status == TicketStatus.Resolved && t.ResolvedAt <= cutoff);
        if (onlyTicketIds is not null)
        {
            candidates = candidates.Where(t => onlyTicketIds.Contains(t.Id));
        }

        var staleIds = await candidates.OrderBy(t => t.Id).Select(t => t.Id).ToListAsync(cancellationToken);
        var closed = 0;

        foreach (var id in staleIds)
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var ticket = await db.Tickets.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
            if (ticket is null || ticket.Status != TicketStatus.Resolved || ticket.ResolvedAt > cutoff)
            {
                continue; // changed since the list was read
            }

            await sla.MoveAsync(ticket, TicketStatus.Closed, resolution: null, now, cancellationToken);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                closed++;
                if (live is not null)
                {
                    await live.TicketAsync(
                        LiveEventKinds.TicketClosed, ticket.Id, ticket.RequesterId, SystemUser.Id, [LiveTicketFields.Status], cancellationToken);
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                // Someone changed it between our read and save (xmin moved on): leave it for the next run.
            }
        }

        db.ChangeTracker.Clear();
        return closed;
    }
}

/// <summary>Runs the auto-close once at startup and then every hour.</summary>
public sealed class AutoCloseService(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<AutoCloseService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Tickets:AutoClose:Enabled", defaultValue: true))
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
                var sla = scope.ServiceProvider.GetRequiredService<SlaService>();
                var live = scope.ServiceProvider.GetRequiredService<LiveNotifier>();
                var closed = await TicketMaintenance.CloseStaleResolvedTicketsAsync(
                    db, sla, time.GetUtcNow(), stoppingToken, live: live);
                if (closed > 0)
                {
                    logger.LogInformation("Auto-closed {Count} resolved tickets", closed);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // A failed run (e.g. database briefly down) mustn't take the API down; try again next hour.
                logger.LogWarning(ex, "Auto-closing resolved tickets failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
