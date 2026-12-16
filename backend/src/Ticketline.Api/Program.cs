using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Data;
using Ticketline.Api.Health;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

// The connection string is read when a DbContext is created rather than at startup,
// so Docker, CI and the integration tests can each supply their own through configuration.
builder.Services.AddDbContext<TicketlineDbContext>((services, options) =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("Ticketline")
        ?? throw new InvalidOperationException("Connection string 'Ticketline' is not configured.");
    options.UseNpgsql(connectionString);
});

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // OpenAPI document at /openapi/v1.json
    app.MapOpenApi();
}

// 200 "Healthy" when every check passes, 503 "Unhealthy" otherwise.
app.MapHealthChecks("/health");

app.MapGet("/api/status", (IHostEnvironment env) => new StatusResponse(
        Name: "Ticketline API",
        Version: typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
        Environment: env.EnvironmentName,
        ServerTimeUtc: DateTimeOffset.UtcNow))
    .WithName("GetStatus");

app.Run();

public sealed record StatusResponse(string Name, string Version, string Environment, DateTimeOffset ServerTimeUtc);

// Makes Program visible to the test project, which starts the app in memory
// with WebApplicationFactory<Program>.
public partial class Program { }
