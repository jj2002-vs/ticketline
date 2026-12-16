using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Data;

namespace Ticketline.Api.Tickets;

public static class TicketMaintenance
{
    /// <summary>Closes tickets that have sat in Resolved for longer than <see cref="TicketWorkflow.AutoCloseAfter"/>.</summary>
    public static async Task<int> CloseStaleResolvedTicketsAsync(
        TicketlineDbContext db, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var cutoff = now - TicketWorkflow.AutoCloseAfter;
        var stale = await db.Tickets
            .Where(t => t.Status == TicketStatus.Resolved && t.ResolvedAt <= cutoff)
            .ToListAsync(cancellationToken);

        foreach (var ticket in stale)
        {
            ticket.MoveTo(TicketStatus.Closed, resolution: null, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return stale.Count;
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
                var closed = await TicketMaintenance.CloseStaleResolvedTicketsAsync(db, time.GetUtcNow(), stoppingToken);
                if (closed > 0)
                {
                    logger.LogInformation("Auto-closed {Count} resolved tickets", closed);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A failed run (e.g. database briefly down) mustn't take the API down; try again next hour.
                logger.LogWarning(ex, "Auto-closing resolved tickets failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
