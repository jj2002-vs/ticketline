using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Sla;
using Ticketline.Api.Sla.Holidays;
using Ticketline.Api.Teams;

namespace Ticketline.Api.Data;

public static class DatabaseStartup
{
    /// <summary>
    /// Prepares the database at startup, each step only when configured:
    /// <list type="bullet">
    /// <item><c>Database:MigrateOnStartup</c> applies pending migrations, loads the bundled UK bank holidays into an empty table
    /// and gives SLA clocks to open tickets that don't have them yet.</item>
    /// <item><c>Seed:Admin:*</c> makes sure the configured admin exists (how a real deployment gets its first admin).</item>
    /// <item><c>Seed:DemoUsers</c> and <c>Seed:SampleTickets</c> add demo accounts (with their teams) and sample tickets (Development).</item>
    /// </list>
    /// </summary>
    public static async Task PrepareDatabaseAsync(this WebApplication app)
    {
        var migrate = app.Configuration.GetValue<bool>("Database:MigrateOnStartup");
        var seed = app.Configuration.GetValue<bool>("Seed:DemoUsers");
        var sampleTickets = app.Configuration.GetValue<bool>("Seed:SampleTickets");
        var admin = AdminSeeder.IsConfigured(app.Configuration);
        if (!migrate && !seed && !sampleTickets && !admin)
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();

        if (migrate)
        {
            await scope.ServiceProvider.GetRequiredService<TicketlineDbContext>().Database.MigrateAsync();
            await BundledHolidays.SeedBundledAsync(scope.ServiceProvider.GetRequiredService<IHolidayStore>(), CancellationToken.None);
            await SystemUserSeeder.EnsureAsync(scope.ServiceProvider);
            // Tickets from before SLAs get their clocks (needs the holidays above). Does nothing once they all have them.
            await SlaBackfill.RunAsync(scope.ServiceProvider);
        }

        if (admin)
        {
            await AdminSeeder.EnsureAdminAsync(scope.ServiceProvider, app.Configuration);
        }

        if (seed)
        {
            await DemoDataSeeder.SeedAsync(scope.ServiceProvider, app.Configuration);
            await TeamSeeder.SeedAsync(scope.ServiceProvider);
        }

        if (sampleTickets)
        {
            await SampleDataSeeder.SeedAsync(scope.ServiceProvider);
        }
    }
}
