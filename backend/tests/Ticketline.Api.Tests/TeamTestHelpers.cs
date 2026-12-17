using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Sla;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;

namespace Ticketline.Api.Tests;

/// <summary>Helpers for tests that set up their own teams, people and categories.</summary>
public static class TeamTestHelpers
{
    /// <summary>Adds a person with one role directly (there's no sign-up endpoint) and returns their ID and email.</summary>
    public static async Task<(Guid Id, string Email)> CreateUserAsync(
        this WebApplicationFactory<Program> factory, string role, string? displayName = null)
    {
        var token = TicketTestHelpers.Token();
        var email = $"{role.ToLowerInvariant()}-{token}@ticketline.test";
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = email, Email = email, DisplayName = displayName ?? $"{role} {token}" };
        var created = await users.CreateAsync(user, TestUsers.Password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        var inRole = await users.AddToRoleAsync(user, role);
        Assert.True(inRole.Succeeded, string.Join("; ", inRole.Errors.Select(e => e.Description)));
        return (user.Id, email);
    }

    public static async Task<Guid> UserIdAsync(this WebApplicationFactory<Program> factory, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        return (await users.FindByEmailAsync(email))!.Id;
    }

    public static async Task<TeamResponse> CreateTeamAsync(this HttpClient admin, string? name = null)
    {
        var response = await admin.PostJsonAsync("/api/teams",
            new CreateTeamRequest(name ?? $"Team {TicketTestHelpers.Token()}", CalendarIds.UkEnglandAndWales));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadJsonAsync<TeamResponse>();
    }

    public static async Task<TeamResponse> AddMemberAsync(this HttpClient admin, int teamId, Guid userId)
    {
        var response = await admin.PutAsync($"/api/teams/{teamId}/members/{userId}", content: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync<TeamResponse>();
    }

    public static async Task RemoveMemberAsync(this HttpClient admin, int teamId, Guid userId)
    {
        var response = await admin.DeleteAsync($"/api/teams/{teamId}/members/{userId}");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public static async Task<TeamResponse> TeamAsync(this HttpClient client, int teamId) =>
        await client.GetJsonAsync<TeamResponse>($"/api/teams/{teamId}");

    /// <summary>
    /// Adds a category routed to <paramref name="teamId"/> straight into the database (categories have no admin
    /// endpoint yet). Only use this on an <see cref="IsolatedApp"/>: the shared database's category list is fixed.
    /// </summary>
    public static async Task<int> CreateCategoryAsync(this WebApplicationFactory<Program> factory, int? teamId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var id = await db.Categories.MaxAsync(c => c.Id) + 1;
        db.Categories.Add(new Category { Id = id, Name = $"Test {TicketTestHelpers.Token()}", DefaultTeamId = teamId });
        await db.SaveChangesAsync();
        return id;
    }

    public static async Task<TicketDetail> RaiseInAsync(this HttpClient client, int categoryId, string? title = null)
    {
        var response = await client.PostJsonAsync("/api/tickets", new CreateTicketRequest(
            title ?? $"Routed {TicketTestHelpers.Token()}", "It stopped working this morning.", categoryId, Urgency.Medium));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadJsonAsync<TicketDetail>();
    }

    public static async Task SetLastAssignedAsync(
        this WebApplicationFactory<Program> factory, int teamId, Guid userId, DateTimeOffset? at)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var updated = await db.TeamMembers
            .Where(m => m.TeamId == teamId && m.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastAssignedAt, at));
        Assert.Equal(1, updated);
    }
}

/// <summary>
/// The API running on its own throwaway database (migrated and seeded with the demo users), for tests that
/// need categories of their own or a predictable round-robin, without disturbing the shared database.
/// </summary>
public sealed class IsolatedApp : IAsyncDisposable
{
    private readonly ScratchDatabase _database;

    private IsolatedApp(ScratchDatabase database, WebApplicationFactory<Program> factory)
    {
        _database = database;
        Factory = factory;
    }

    public WebApplicationFactory<Program> Factory { get; }

    public static async Task<IsolatedApp> StartAsync(PostgresApiFactory shared, bool autoAssign = true)
    {
        var database = await ScratchDatabase.CreateAsync(shared);
        var factory = shared.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Ticketline"] = database.ConnectionString,
                ["Tickets:AutoAssign"] = autoAssign ? "true" : "false",
            })));
        using (var client = factory.CreateClient())
        {
            await client.GetAsync("/api/status"); // starting the app migrates and seeds
        }
        return new IsolatedApp(database, factory);
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _database.DisposeAsync();
    }
}
