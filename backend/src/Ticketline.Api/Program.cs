using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Errors;
using Ticketline.Api.Health;
using Ticketline.Api.Live;
using Ticketline.Api.Mail;
using Ticketline.Api.Sla;
using Ticketline.Api.Sla.Holidays;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;

var builder = WebApplication.CreateBuilder(args);

// Requests are small JSON documents; refuse bodies over 1 MB instead of Kestrel's 30 MB default.
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1024 * 1024);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();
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

builder.Services.AddTicketlineAuth(builder.Environment);
builder.Services.AddTicketlineSecurity();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: [ReadyTag]);

builder.Services.AddHostedService<AutoCloseService>();

// UK bank holidays: stored in PostgreSQL, seeded from a bundled GOV.UK snapshot and refreshed weekly.
builder.Services.AddScoped<IHolidayStore, EfHolidayStore>();
builder.Services.AddHolidayServices();

// SLA clocks: working calendars, SlaService (moves clocks with each ticket change) and the sweep for at-risk and breached tickets.
builder.Services.AddSlaServices();

// Outbound email: an outbox written with each change and a background sender (off until Mail:Enabled is set).
builder.Services.AddMailServices(builder.Configuration);

// Live updates: changes are published after they commit and streamed to open browsers (GET /api/events).
builder.Services.AddLiveEvents(builder.Configuration);

var app = builder.Build();

await app.PrepareDatabaseAsync();

app.UseTicketlineSecurity();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    // OpenAPI document at /openapi/v1.json
    app.MapOpenApi().AllowAnonymous();
}

// Liveness: the process is up and serving requests (no dependencies checked), for restart decisions.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();

// Readiness: the API can reach its database, for load balancers and "is it working?" checks.
// 200 "Healthy" when it can, 503 "Unhealthy" when not. /health stays as the original name for it.
var readiness = new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) };
app.MapHealthChecks("/health/ready", readiness).AllowAnonymous();
app.MapHealthChecks("/health", readiness).AllowAnonymous();

app.MapGet("/api/status", (IHostEnvironment env, TimeProvider time) => new StatusResponse(
        Name: "Ticketline API",
        Version: typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
        // Only Development says which environment it is; elsewhere that's no business of an anonymous caller.
        Environment: env.IsDevelopment() ? env.EnvironmentName : null,
        ServerTimeUtc: time.GetUtcNow()))
    .WithName("GetStatus")
    .AllowAnonymous();

app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapTicketEndpoints();
app.MapCommentEndpoints();
app.MapTeamEndpoints();
app.MapEscalationEndpoints();
app.MapSlaSettingsEndpoints();
app.MapLiveEndpoints();
app.MapMailStatusEndpoints();

app.Run();

public sealed record StatusResponse(
    string Name,
    string Version,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Environment,
    DateTimeOffset ServerTimeUtc);

// Makes Program visible to the test project, which starts the app in memory
// with WebApplicationFactory<Program>.
public partial class Program
{
    /// <summary>Health checks tagged with this decide /health/ready.</summary>
    public const string ReadyTag = "ready";
}
