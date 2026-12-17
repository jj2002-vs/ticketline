using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;

namespace Ticketline.Api.Tests;

/// <summary>
/// The indexes that keep the queue, search and history fast as tickets pile up (see "Performance" in docs/sla.md).
/// Nothing fails functionally without them, so this is what notices if one goes missing.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class PerformanceIndexTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task Migrations_create_the_trigram_extension_and_the_performance_indexes()
    {
        using (var client = factory.CreateClient())
        {
            await client.GetAsync("/health/live"); // starting the app applies the migrations
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();

        var extensions = await db.Database
            .SqlQueryRaw<string>("SELECT extname AS \"Value\" FROM pg_extension")
            .ToListAsync();
        var indexes = await db.Database
            .SqlQueryRaw<string>("SELECT indexdef AS \"Value\" FROM pg_indexes WHERE schemaname = current_schema()")
            .ToListAsync();

        Assert.Contains("pg_trgm", extensions);
        Assert.Contains(indexes, d => d.Contains("ix_tickets_title_trgm") && d.Contains("USING gin (title gin_trgm_ops)"));
        Assert.Contains(indexes, d => d.Contains("ix_tickets_created_at_id") && d.Contains("(created_at, id)"));
        Assert.Contains(indexes, d => d.Contains("ix_sla_clocks_ticket_id_unmet") && d.Contains("WHERE (met_at IS NULL)"));
    }
}
