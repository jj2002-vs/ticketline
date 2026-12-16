using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Sla;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Users;

public sealed record UserSummary(
    Guid Id,
    string Email,
    string DisplayName,
    string? Department,
    IReadOnlyList<string> Roles);

public static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/users", ListUsersAsync)
            .RequireAuthorization(Policies.Admin)
            .WithTags("Users");

        app.MapGet("/api/agents", ListAgentsAsync)
            .RequireAuthorization(Policies.AgentOrAdmin)
            .WithTags("Users");
    }

    /// <summary>People tickets can be assigned to: agents and admins.</summary>
    public static IQueryable<AppUser> AssignableUsers(TicketlineDbContext db) =>
        db.Users.Where(u => db.UserRoles.Any(userRole =>
            userRole.UserId == u.Id
            && db.Roles.Any(role => role.Id == userRole.RoleId && (role.Name == Roles.Agent || role.Name == Roles.Admin))));

    private static async Task<Ok<List<UserSummary>>> ListUsersAsync(TicketlineDbContext db)
    {
        var users = await db.Users
            .AsNoTracking()
            .Where(u => u.Id != SystemUser.Id)
            .OrderBy(u => u.DisplayName)
            .ToListAsync();

        var roleNames = await (
                from userRole in db.UserRoles
                join role in db.Roles on userRole.RoleId equals role.Id
                select new { userRole.UserId, role.Name })
            .ToListAsync();

        var rolesByUser = roleNames.ToLookup(r => r.UserId, r => r.Name!);

        return TypedResults.Ok(users
            .Select(u => new UserSummary(u.Id, u.Email!, u.DisplayName, u.Department, [.. rolesByUser[u.Id]]))
            .ToList());
    }

    private static async Task<Ok<List<PersonRef>>> ListAgentsAsync(TicketlineDbContext db) =>
        TypedResults.Ok(await AssignableUsers(db)
            .AsNoTracking()
            .OrderBy(u => u.DisplayName)
            .Select(u => new PersonRef(u.Id, u.DisplayName))
            .ToListAsync());
}
