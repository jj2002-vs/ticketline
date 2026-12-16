using Microsoft.EntityFrameworkCore;

namespace Ticketline.Api.Data;

public static class DatabaseStartup
{
    /// <summary>
    /// Applies pending migrations and seeds demo users when configured to
    /// (both are on in Development, see appsettings.Development.json).
    /// </summary>
    public static async Task PrepareDatabaseAsync(this WebApplication app)
    {
        var migrate = app.Configuration.GetValue<bool>("Database:MigrateOnStartup");
        var seed = app.Configuration.GetValue<bool>("Seed:DemoUsers");
        if (!migrate && !seed)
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
    }
}
