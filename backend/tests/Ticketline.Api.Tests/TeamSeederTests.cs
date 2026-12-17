using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Teams;

namespace Ticketline.Api.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class TeamSeederTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task Demo_agents_are_in_their_teams_and_alex_leads_the_service_desk()
    {
        await using var scope = await StartedScopeAsync();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();

        Assert.Equal([TeamIds.ServiceDesk, TeamIds.DesktopSupport], await TeamsOfAsync(db, TestUsers.Agent));
        Assert.Equal([TeamIds.ServiceDesk, TeamIds.Infrastructure], await TeamsOfAsync(db, TestUsers.Admin));
        Assert.Empty(await TeamsOfAsync(db, TestUsers.Staff));

        var alexId = await UserIdAsync(db, TestUsers.Admin);
        var serviceDesk = await db.Teams.AsNoTracking().SingleAsync(t => t.Id == TeamIds.ServiceDesk);
        Assert.Equal(alexId, serviceDesk.LeadId);
    }

    [Fact]
    public async Task Running_it_again_adds_nothing_and_puts_back_a_missing_membership()
    {
        await using var scope = await StartedScopeAsync();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var tomId = await UserIdAsync(db, TestUsers.Agent);

        Assert.Equal(0, await TeamSeeder.SeedAsync(scope.ServiceProvider));
        var count = await db.TeamMembers.CountAsync();

        await db.TeamMembers.Where(m => m.UserId == tomId && m.TeamId == TeamIds.DesktopSupport).ExecuteDeleteAsync();
        Assert.Equal(1, await TeamSeeder.SeedAsync(scope.ServiceProvider));

        Assert.Equal(count, await db.TeamMembers.CountAsync());
        Assert.Equal([TeamIds.ServiceDesk, TeamIds.DesktopSupport], await TeamsOfAsync(db, TestUsers.Agent));
    }

    [Fact]
    public async Task It_never_replaces_a_lead_someone_chose()
    {
        await using var scope = await StartedScopeAsync();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var tomId = await UserIdAsync(db, TestUsers.Agent);
        var alexId = await UserIdAsync(db, TestUsers.Admin);

        await db.Teams.Where(t => t.Id == TeamIds.ServiceDesk).ExecuteUpdateAsync(s => s.SetProperty(t => t.LeadId, tomId));
        try
        {
            await TeamSeeder.SeedAsync(scope.ServiceProvider);
            Assert.Equal(tomId, await db.Teams.Where(t => t.Id == TeamIds.ServiceDesk).Select(t => t.LeadId).SingleAsync());
        }
        finally
        {
            // Leave the shared database as other tests expect it.
            await db.Teams.Where(t => t.Id == TeamIds.ServiceDesk).ExecuteUpdateAsync(s => s.SetProperty(t => t.LeadId, alexId));
        }
    }

    private async Task<AsyncServiceScope> StartedScopeAsync()
    {
        using var client = factory.CreateClient(); // makes sure the app (and its seeding) has started
        await client.GetAsync("/health/live");
        return factory.Services.CreateAsyncScope();
    }

    private static Task<Guid> UserIdAsync(TicketlineDbContext db, string email) =>
        db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();

    private static async Task<List<int>> TeamsOfAsync(TicketlineDbContext db, string email)
    {
        var userId = await UserIdAsync(db, email);
        return await db.TeamMembers.AsNoTracking()
            .Where(m => m.UserId == userId)
            .OrderBy(m => m.TeamId)
            .Select(m => m.TeamId)
            .ToListAsync();
    }
}
