using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

namespace Ticketline.Api.Tests;

/// <summary>
/// Runs the API in memory against a throwaway PostgreSQL container, migrated and seeded with the demo users.
/// Needs Docker running (Docker Desktop locally; GitHub Actions runners have it built in).
/// To use an existing PostgreSQL instead, set TICKETLINE_TEST_DATABASE to its connection string.
/// </summary>
public sealed class PostgresApiFactory : ApiFactory, IAsyncLifetime
{
    private static readonly string? ExternalDatabase = Environment.GetEnvironmentVariable("TICKETLINE_TEST_DATABASE");

    // Same official image as docker-compose.yml, pulled from AWS's public mirror
    // because Docker Hub rate-limits anonymous pulls from shared CI runners.
    private readonly PostgreSqlContainer? _container = ExternalDatabase is null
        ? new PostgreSqlBuilder("public.ecr.aws/docker/library/postgres:17-alpine").Build()
        : null;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Ticketline"] = ExternalDatabase ?? _container!.GetConnectionString(),
            ["Database:MigrateOnStartup"] = "true",
            ["Seed:DemoUsers"] = "true",
            ["Seed:DemoPassword"] = TestUsers.Password,
        }));
    }

    async Task IAsyncLifetime.InitializeAsync()
    {
        if (_container is not null)
        {
            await _container.StartAsync();
        }
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        // Stop the app first so it isn't holding connections when the database goes away.
        await base.DisposeAsync();
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}

/// <summary>Test classes in this collection share one migrated database and run one after another.</summary>
[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<PostgresApiFactory>
{
    public const string Name = "Database";
}
