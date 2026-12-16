using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Data;
using Ticketline.Api.Users;

namespace Ticketline.Api.Sla;

/// <summary>
/// The author of automatic notes ("SLA breached: …"). It's a real user row because comments need an author,
/// but it has no password, no roles and a permanent lockout, so nobody can ever sign in as it.
/// </summary>
public static class SystemUser
{
    public static readonly Guid Id = new("5f1c0de0-71c4-4e7a-9b0a-000000000001");
    public const string DisplayName = "Ticketline";

    // .invalid is reserved (RFC 2606), so this can never be a real mailbox or clash with a real account.
    public const string Email = "system@ticketline.invalid";
}

public static class SystemUserSeeder
{
    /// <summary>Creates the system user if it's missing. Safe to call on every start and from several instances at once.</summary>
    public static async Task EnsureAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        // Its own scope, so a caller's half-finished changes are never saved along with the new user.
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        if (await db.Users.AnyAsync(u => u.Id == SystemUser.Id, cancellationToken))
        {
            return;
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser
        {
            Id = SystemUser.Id,
            UserName = SystemUser.Email,
            Email = SystemUser.Email,
            DisplayName = SystemUser.DisplayName,
            LockoutEnabled = true,
            LockoutEnd = DateTimeOffset.MaxValue,
        };

        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user); // no password: there's nothing to sign in with
        }
        catch (DbUpdateException)
        {
            // Another instance created it at the same moment.
            result = IdentityResult.Failed();
        }

        if (!result.Succeeded)
        {
            db.ChangeTracker.Clear();
            if (!await db.Users.AnyAsync(u => u.Id == SystemUser.Id, cancellationToken))
            {
                throw new InvalidOperationException(
                    "Couldn't create the Ticketline system user: " + string.Join(" ", result.Errors.Select(e => e.Description)));
            }
        }
    }
}
