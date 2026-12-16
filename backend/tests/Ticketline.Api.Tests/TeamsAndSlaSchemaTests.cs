using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Ticketline.Api.Data;
using Ticketline.Api.Sla;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests;

/// <summary>The M2 schema: teams, calendars, holidays, SLA policies, clocks and escalations.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TeamsAndSlaSchemaTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task The_migration_seeds_the_calendar_teams_and_sla_policies()
    {
        await using var scope = await StartedScopeAsync();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();

        var calendar = await db.BusinessCalendars.AsNoTracking().SingleAsync(c => c.Id == CalendarIds.UkEnglandAndWales);
        Assert.Equal("UK – England & Wales", calendar.Name);
        Assert.Equal("Europe/London", calendar.TimeZoneId);
        Assert.Equal("england-and-wales", calendar.HolidayDivision);
        Assert.Equal(WorkWeek.Weekdays, calendar.WorkDays);
        Assert.Equal(new TimeOnly(9, 0), calendar.OpensAt);
        Assert.Equal(new TimeOnly(17, 0), calendar.ClosesAt);

        var teams = await db.Teams.AsNoTracking().OrderBy(t => t.Id).Where(t => t.Id <= 3).ToListAsync();
        Assert.Equal(["Service Desk", "Desktop Support", "Infrastructure"], teams.Select(t => t.Name));
        Assert.All(teams, t => Assert.Equal(CalendarIds.UkEnglandAndWales, t.CalendarId));
        Assert.All(teams, t => Assert.True(t.IsActive));

        var policies = await db.SlaPolicies.AsNoTracking().ToDictionaryAsync(p => p.Priority);
        Assert.Equal(5, policies.Count);
        Assert.Equal((15, 240), Targets(policies[Priority.Critical]));
        Assert.Equal((60, 480), Targets(policies[Priority.High]));
        Assert.Equal((240, 1440), Targets(policies[Priority.Medium]));
        Assert.Equal((480, 2400), Targets(policies[Priority.Low]));
        Assert.Equal((960, 4800), Targets(policies[Priority.Planning]));
        Assert.All(policies.Values, p => Assert.True(p.UsesBusinessHours));
        Assert.All(policies.Values, p => Assert.Equal(75, p.AtRiskPercent));

        var defaultTeams = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Name, c => c.DefaultTeamId);
        Assert.Equal(TeamIds.DesktopSupport, defaultTeams["Hardware"]);
        Assert.Equal(TeamIds.DesktopSupport, defaultTeams["Printing"]);
        Assert.Equal(TeamIds.Infrastructure, defaultTeams["Network"]);
        Assert.Equal(TeamIds.ServiceDesk, defaultTeams["Software"]);
        Assert.Equal(TeamIds.ServiceDesk, defaultTeams["Accounts & access"]);
        Assert.Equal(TeamIds.ServiceDesk, defaultTeams["Email"]);
        Assert.Equal(TeamIds.ServiceDesk, defaultTeams["Other"]);

        static (int, int) Targets(SlaPolicy p) => (p.FirstResponseMinutes, p.ResolutionMinutes);
    }

    [Fact]
    public async Task Tickets_that_existed_before_the_migration_join_their_categorys_team()
    {
        await using var database = await ScratchDatabase.CreateAsync(factory);
        await using var db = database.Context();
        var migrator = db.GetService<IMigrator>();
        var migrations = db.Database.GetMigrations().ToList();
        var teamsMigration = migrations.Single(m => m.EndsWith("_TeamsAndSla", StringComparison.Ordinal));
        var before = migrations[migrations.IndexOf(teamsMigration) - 1];

        // The schema as it was before M2, with one printer ticket in it.
        await migrator.MigrateAsync(before);
        var userId = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO users (id, display_name, email_confirmed, phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count)
            VALUES ({userId}, 'Old Requester', true, false, false, false, 0)
            """);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO tickets (title, description, status, impact, urgency, priority, category_id, requester_id, created_at, updated_at)
            VALUES ('Printer jams', 'Raised before teams existed.', 'New', 'Low', 'Low', 5, 6, {userId}, now(), now())
            """);

        await migrator.MigrateAsync();

        var teamId = await db.Tickets.AsNoTracking().Select(t => t.TeamId).SingleAsync();
        Assert.Equal(TeamIds.DesktopSupport, teamId); // Printing → Desktop Support
    }

    [Fact]
    public async Task Sample_tickets_are_put_in_their_categorys_team()
    {
        await using var database = await ScratchDatabase.CreateAsync(factory);
        await using var app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Ticketline"] = database.ConnectionString,
                ["Seed:SampleTickets"] = "true",
            })));
        using (var client = app.CreateClient())
        {
            await client.GetAsync("/api/status"); // starting the app migrates and seeds
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var defaultTeams = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.DefaultTeamId);
        var tickets = await db.Tickets.AsNoTracking().Select(t => new { t.CategoryId, t.TeamId }).ToListAsync();

        Assert.NotEmpty(tickets);
        Assert.All(tickets, t => Assert.Equal(defaultTeams[t.CategoryId], t.TeamId));
    }

    [Fact]
    public async Task A_division_cannot_have_the_same_holiday_twice()
    {
        await using var scope = await StartedScopeAsync();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var division = $"test-{Guid.NewGuid():N}"[..30];
        var day = new DateOnly(2027, 12, 27);

        db.Holidays.Add(new Holiday { Division = division, Date = day, Title = "Christmas Day (substitute day)" });
        await db.SaveChangesAsync();
        db.Holidays.Add(new Holiday { Division = division, Date = day, Title = "Duplicate", Source = HolidaySource.Manual });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_ticket_has_one_clock_of_each_kind_and_escalates_once_per_clock_and_kind()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        var ticket = await staff.RaiseAsync($"Escalation uniqueness {TicketTestHelpers.Token()}");
        var now = DateTimeOffset.UtcNow;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
            // Raising the ticket started both clocks.
            Assert.Equal(
                [ClockKind.FirstResponse, ClockKind.Resolution],
                await db.SlaClocks.Where(c => c.TicketId == ticket.Id).Select(c => c.Kind).OrderBy(k => k).ToListAsync());
            db.Escalations.AddRange(
                new Escalation { TicketId = ticket.Id, ClockKind = ClockKind.Resolution, Kind = EscalationKind.AtRisk, OccurredAt = now },
                new Escalation
                {
                    TicketId = ticket.Id,
                    ClockKind = ClockKind.Resolution,
                    Kind = EscalationKind.Breached,
                    OccurredAt = now,
                    PriorityBefore = Priority.Medium,
                    PriorityAfter = Priority.High,
                });
            await db.SaveChangesAsync();
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
            db.Escalations.Add(new Escalation
            {
                TicketId = ticket.Id, ClockKind = ClockKind.Resolution, Kind = EscalationKind.Breached, OccurredAt = now,
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // A second Resolution clock for the same ticket breaks the (ticket, kind) key.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
            db.SlaClocks.Add(new SlaClock { TicketId = ticket.Id, Kind = ClockKind.Resolution, TargetMinutes = 1 });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
            Assert.Equal(2, await db.SlaClocks.CountAsync(c => c.TicketId == ticket.Id));
            var breach = await db.Escalations.AsNoTracking()
                .SingleAsync(e => e.TicketId == ticket.Id && e.Kind == EscalationKind.Breached);
            Assert.Equal(Priority.Medium, breach.PriorityBefore);
            Assert.Equal(Priority.High, breach.PriorityAfter);
        }
    }

    private async Task<AsyncServiceScope> StartedScopeAsync()
    {
        using var client = factory.CreateClient(); // makes sure the app (and its migrations) have started
        await client.GetAsync("/health/live");
        return factory.Services.CreateAsyncScope();
    }
}

public sealed class TicketTeamAndFirstResponseTests
{
    [Fact]
    public void First_response_is_recorded_once()
    {
        var ticket = new Ticket { Title = "t", Description = "d" };
        var first = new DateTimeOffset(2027, 3, 26, 9, 30, 0, TimeSpan.Zero);

        ticket.MarkFirstResponse(first);
        ticket.MarkFirstResponse(first.AddHours(2));

        Assert.Equal(first, ticket.FirstRespondedAt);
    }

    [Fact]
    public void A_ticket_can_be_moved_between_teams_or_out_of_one()
    {
        var ticket = new Ticket { Title = "t", Description = "d" };

        ticket.SetTeam(TeamIds.DesktopSupport);
        Assert.Equal(TeamIds.DesktopSupport, ticket.TeamId);

        ticket.SetTeam(null);
        Assert.Null(ticket.TeamId);
    }

    [Theory]
    [InlineData(DayOfWeek.Monday, true)]
    [InlineData(DayOfWeek.Friday, true)]
    [InlineData(DayOfWeek.Saturday, false)]
    [InlineData(DayOfWeek.Sunday, false)]
    public void The_standard_work_week_is_monday_to_friday(DayOfWeek day, bool works) =>
        Assert.Equal(works, WorkWeek.Weekdays.Includes(day));
}

/// <summary>A database of its own for tests that need to start from empty (dropped afterwards).</summary>
internal sealed class ScratchDatabase : IAsyncDisposable
{
    private readonly string _serverConnectionString;
    private readonly string _name;

    private ScratchDatabase(string serverConnectionString, string name, string connectionString)
    {
        _serverConnectionString = serverConnectionString;
        _name = name;
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public static async Task<ScratchDatabase> CreateAsync(PostgresApiFactory factory)
    {
        var testDatabase = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Ticketline")!;
        var name = $"ticketline_scratch_{Guid.NewGuid():N}";
        await ExecuteAsync(testDatabase, $"CREATE DATABASE \"{name}\"");
        var connectionString = new NpgsqlConnectionStringBuilder(testDatabase) { Database = name }.ConnectionString;
        return new ScratchDatabase(testDatabase, name, connectionString);
    }

    public TicketlineDbContext Context() => new(new DbContextOptionsBuilder<TicketlineDbContext>()
        .UseNpgsql(ConnectionString)
        .UseSnakeCaseNamingConvention()
        .Options);

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await ExecuteAsync(_serverConnectionString, $"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)");
                return;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege && attempt < 10)
            {
                // A test role that isn't a superuser can't end an autovacuum worker that's busy in the new
                // database (after a bulk seed, say). It finishes within moments; then the drop goes through.
                await Task.Delay(500);
            }
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
