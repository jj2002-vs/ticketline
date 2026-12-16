using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

namespace Ticketline.Api.Tests;

/// <summary>
/// Runs the API in memory against a throwaway PostgreSQL container.
/// Needs Docker running (Docker Desktop locally; GitHub Actions runners have it built in).
/// </summary>
public sealed class PostgresApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Same official image as docker-compose.yml, pulled from AWS's public mirror
    // because Docker Hub rate-limits anonymous pulls from shared CI runners.
    private readonly PostgreSqlContainer _database =
        new PostgreSqlBuilder("public.ecr.aws/docker/library/postgres:17-alpine").Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Ticketline"] = _database.GetConnectionString(),
        }));
    }

    Task IAsyncLifetime.InitializeAsync() => _database.StartAsync();

    async Task IAsyncLifetime.DisposeAsync()
    {
        // Stop the app first so it isn't holding connections when the database goes away.
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }
}
