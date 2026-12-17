using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SampleDataSeederTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task An_empty_database_gets_the_sample_tickets_once()
    {
        await using var database = await ScratchDatabase.CreateAsync(factory, "ticketline_seed");
        await using var app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Ticketline"] = database.ConnectionString,
                ["Seed:SampleTickets"] = "true",
            })));

        // Starting the app migrates, seeds the demo users and then the sample tickets.
        using (var client = app.CreateClient())
        {
            await client.GetAsync("/api/status");
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var tickets = await db.Tickets.AsNoTracking().ToListAsync();
        var comments = await db.TicketComments.AsNoTracking().ToListAsync();
        var now = DateTimeOffset.UtcNow;

        Assert.Equal(SampleDataSeeder.TicketCount, tickets.Count);
        Assert.All(tickets, t => Assert.Equal(PriorityMatrix.Calculate(t.Impact, t.Urgency), t.Priority));
        Assert.All(tickets, t => Assert.False(string.IsNullOrEmpty(t.Department)));
        Assert.All(tickets, t => Assert.True(t.CreatedAt <= now && t.UpdatedAt >= t.CreatedAt));
        Assert.Equal(
            [TicketStatus.New, TicketStatus.Open, TicketStatus.Pending, TicketStatus.Resolved, TicketStatus.Closed],
            tickets.Select(t => t.Status).Distinct().Order());
        Assert.Contains(comments, c => c.IsInternal);
        Assert.Contains(comments, c => !c.IsInternal);
        Assert.All(comments, c => Assert.True(c.CreatedAt <= now));

        // Running it again changes nothing.
        Assert.Equal(0, await SampleDataSeeder.SeedAsync(scope.ServiceProvider));
        Assert.Equal(SampleDataSeeder.TicketCount, await db.Tickets.CountAsync());
    }

    [Fact]
    public async Task A_database_that_already_has_tickets_is_left_alone()
    {
        using var client = factory.CreateClient();
        await client.LoginAsync(TestUsers.Staff);
        var raised = await client.PostAsJsonAsync("/api/tickets",
            new { title = $"Existing ticket {Guid.NewGuid():N}", description = "Already here.", categoryId = 7, urgency = "Low" },
            TestJson.Options);
        raised.EnsureSuccessStatusCode();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var before = await db.Tickets.CountAsync();

        var created = await SampleDataSeeder.SeedAsync(scope.ServiceProvider);

        Assert.Equal(0, created);
        Assert.Equal(before, await db.Tickets.CountAsync());
    }
}
