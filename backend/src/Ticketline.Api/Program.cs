using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Health;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);

// Enums travel as names ("High", "Resolved") rather than numbers.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// The connection string is read when a DbContext is created rather than at startup,
// so Docker, CI and the integration tests can each supply their own through configuration.
builder.Services.AddDbContext<TicketlineDbContext>((services, options) =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("Ticketline")
        ?? throw new InvalidOperationException("Connection string 'Ticketline' is not configured.");
    options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();
});

builder.Services.AddTicketlineAuth();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

builder.Services.AddHostedService<AutoCloseService>();

var app = builder.Build();

await app.PrepareDatabaseAsync();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    // OpenAPI document at /openapi/v1.json
    app.MapOpenApi().AllowAnonymous();
}

// 200 "Healthy" when every check passes, 503 "Unhealthy" otherwise.
app.MapHealthChecks("/health").AllowAnonymous();

app.MapGet("/api/status", (IHostEnvironment env) => new StatusResponse(
        Name: "Ticketline API",
        Version: typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
        Environment: env.EnvironmentName,
        ServerTimeUtc: DateTimeOffset.UtcNow))
    .WithName("GetStatus")
    .AllowAnonymous();

app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapTicketEndpoints();
app.MapCommentEndpoints();

app.Run();

public sealed record StatusResponse(string Name, string Version, string Environment, DateTimeOffset ServerTimeUtc);

// Makes Program visible to the test project, which starts the app in memory
// with WebApplicationFactory<Program>.
public partial class Program { }
