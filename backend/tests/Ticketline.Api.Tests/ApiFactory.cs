using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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

    /// <summary>
    /// The app's clock. It reads the real time until a test sets it (SLA tests need known working hours);
    /// tests that set it put it back with <see cref="TestClock.Reset"/>.
    /// </summary>
    public TestClock Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));
        builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            // Tests call the auto-close logic directly instead of waiting for the hourly background job.
            ["Tickets:AutoClose:Enabled"] = "false",

            // Never call GOV.UK from tests; the refresh logic has its own tests with a fake HTTP handler.
            ["Holidays:Enabled"] = "false",

            // Tests run the SLA sweep themselves with an explicit time instead of waiting for the background one.
            ["Sla:Sweep:Enabled"] = "false",

            // Likewise the outbox: mail tests run the dispatcher themselves against their own SMTP server.
            ["Mail:Outbox:SenderEnabled"] = "false",

            // Tests sign in far more often than any person would; RateLimitTests checks the real limits.
            ["RateLimits:Login:PerIpPermitLimit"] = "100000",
            ["RateLimits:Login:PerEmailPermitLimit"] = "100000",
        }));
    }
}

/// <summary>A clock tests can stop and move. Unset, it's the system clock.</summary>
public sealed class TestClock : TimeProvider
{
    private readonly Lock _gate = new();
    private DateTimeOffset? _now;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now ?? System.GetUtcNow();
        }
    }

    public void Set(DateTimeOffset now)
    {
        lock (_gate)
        {
            _now = now.ToUniversalTime();
        }
    }

    public void Advance(TimeSpan by)
    {
        lock (_gate)
        {
            _now = (_now ?? System.GetUtcNow()) + by;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _now = null;
        }
    }
}
