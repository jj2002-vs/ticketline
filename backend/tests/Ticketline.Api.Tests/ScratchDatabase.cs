using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Ticketline.Api.Data;

namespace Ticketline.Api.Tests;

/// <summary>
/// A brand-new database on the same server as the shared test database, for tests that need to start
/// from empty or run the API on data of their own. Dropped again when disposed.
/// </summary>
internal sealed class ScratchDatabase : IAsyncDisposable
{
    private readonly string _serverConnectionString;

    private ScratchDatabase(string serverConnectionString, string name, string connectionString)
    {
        _serverConnectionString = serverConnectionString;
        Name = name;
        ConnectionString = connectionString;
    }

    public string Name { get; }

    public string ConnectionString { get; }

    public static async Task<ScratchDatabase> CreateAsync(PostgresApiFactory factory, string prefix = "ticketline_scratch")
    {
        var testDatabase = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Ticketline")!;
        var name = $"{prefix}_{Guid.NewGuid():N}";
        await using (var connection = await OpenAsync(testDatabase))
        {
            await ExecuteAsync(connection, $"CREATE DATABASE \"{name}\"");
        }
        var connectionString = new NpgsqlConnectionStringBuilder(testDatabase) { Database = name }.ConnectionString;
        return new ScratchDatabase(testDatabase, name, connectionString);
    }

    public TicketlineDbContext Context() => new(new DbContextOptionsBuilder<TicketlineDbContext>()
        .UseNpgsql(ConnectionString)
        .UseSnakeCaseNamingConvention()
        .Options);

    /// <summary>
    /// Ends the test role's own sessions in the database, then drops it with a plain <c>DROP DATABASE</c>.
    /// </summary>
    /// <remarks>
    /// Not <c>WITH (FORCE)</c>: FORCE also tries to end every other process in the database, and a test role that
    /// isn't a superuser may not end an autovacuum worker, so the drop failed whenever autovacuum happened to be
    /// analysing a freshly seeded scratch database ("permission denied to terminate process"). A plain drop
    /// tells autovacuum workers to stop and waits for them, which needs no extra privilege. The only other
    /// sessions are the API's own pooled connections, which run as the test role, so it may end them itself.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        // Return this database's idle pooled connections to the server; the app using it has already stopped.
        using (var pooled = new NpgsqlConnection(ConnectionString))
        {
            NpgsqlConnection.ClearPool(pooled);
        }

        await using var connection = await OpenAsync(_serverConnectionString);
        await using (var terminate = new NpgsqlCommand(
            """
            SELECT pg_terminate_backend(pid)
            FROM pg_stat_activity
            WHERE datname = @name AND usename = current_user AND pid <> pg_backend_pid()
            """, connection))
        {
            terminate.Parameters.AddWithValue("name", Name);
            await terminate.ExecuteNonQueryAsync();
        }

        await ExecuteAsync(connection, $"DROP DATABASE IF EXISTS \"{Name}\"");
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
