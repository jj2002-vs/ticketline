using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Ticketline.Api.Tests;

/// <summary>
/// Starts the API in memory in a "Testing" environment, so nothing from
/// appsettings.Development.json (local database, auto-migrate, demo users) is picked up.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    public ApiFactory()
    {
        // Outside Development the session cookie is marked Secure, so test clients use HTTPS like a browser would.
        ClientOptions.BaseAddress = new Uri("https://localhost");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            // Tests call the auto-close logic directly instead of waiting for the hourly background job.
            ["Tickets:AutoClose:Enabled"] = "false",

            // Never call GOV.UK from tests; the refresh logic has its own tests with a fake HTTP handler.
            ["Holidays:Enabled"] = "false",

            // Tests run the SLA sweep themselves with an explicit time instead of waiting for the background one.
            ["Sla:Sweep:Enabled"] = "false",

            // Tests sign in far more often than any person would; RateLimitTests checks the real limits.
            ["RateLimits:Login:PerIpPermitLimit"] = "100000",
            ["RateLimits:Login:PerEmailPermitLimit"] = "100000",
        }));
    }
}
