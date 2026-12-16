using Microsoft.EntityFrameworkCore;

namespace Ticketline.Api.Data;

public static class DatabaseStartup
{
    /// <summary>
    /// Applies pending migrations, then seeds demo users and sample tickets, each when configured to
    /// (all three are on in Development, see appsettings.Development.json).
    /// </summary>
    public static async Task PrepareDatabaseAsync(this WebApplication app)
    {
        var migrate = app.Configuration.GetValue<bool>("Database:MigrateOnStartup");
        var seed = app.Configuration.GetValue<bool>("Seed:DemoUsers");
        var sampleTickets = app.Configuration.GetValue<bool>("Seed:SampleTickets");
        if (!migrate && !seed && !sampleTickets)
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();

        if (migrate)
        {
            await scope.ServiceProvider.GetRequiredService<TicketlineDbContext>().Database.MigrateAsync();
        }

        if (seed)
        {
            await DemoDataSeeder.SeedAsync(scope.ServiceProvider, app.Configuration);
        }

        if (sampleTickets)
        {
            await SampleDataSeeder.SeedAsync(scope.ServiceProvider);
        }
    }
}
