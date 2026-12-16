using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;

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
    }

    private static async Task<Ok<List<UserSummary>>> ListUsersAsync(TicketlineDbContext db)
    {
        var users = await db.Users
            .AsNoTracking()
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
}
