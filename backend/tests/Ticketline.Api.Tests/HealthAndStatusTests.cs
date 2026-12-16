using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Ticketline.Api.Tests;

/// <summary>Liveness and readiness against a real database.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ReadinessTests(PostgresApiFactory factory)
{
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    [InlineData("/health")]
    public async Task Every_health_endpoint_is_healthy_when_the_database_is_reachable(string path)
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}

/// <summary>Without a database (runs without Docker).</summary>
public sealed class LivenessWithoutDatabaseTests
{
    [Fact]
    public async Task Live_stays_healthy_while_ready_reports_the_missing_database()
    {
        await using var baseFactory = new ApiFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Ticketline"] =
                    "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=3",
            })));
        using var client = factory.CreateClient();

        var live = await client.GetAsync("/health/live");
        var ready = await client.GetAsync("/health/ready");

        // A restart wouldn't fix a missing database, so liveness stays green; readiness tells the load balancer.
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", await ready.Content.ReadAsStringAsync());
    }
}

public sealed class StatusPrivacyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Status_doesnt_reveal_the_environment_outside_Development()
    {
        using var client = factory.CreateClient();

        using var json = JsonDocument.Parse(await client.GetStringAsync("/api/status"));

        Assert.False(json.RootElement.TryGetProperty("environment", out _));
        Assert.Equal("Ticketline API", json.RootElement.GetProperty("name").GetString());
        Assert.True(json.RootElement.TryGetProperty("serverTimeUtc", out _));
    }
}
