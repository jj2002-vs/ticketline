using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Auth;
using Ticketline.Api.Users;

namespace Ticketline.Api.Data;

/// <summary>Creates a sign-in for each role (plus extra staff) so the app can be tried straight away.</summary>
public static class DemoDataSeeder
{
    public sealed record DemoUser(string Email, string DisplayName, string Department, string Role);

    public static readonly IReadOnlyList<DemoUser> Users =
    [
        new("staff@ticketline.test", "Priya Shah", "Finance", Roles.Staff),
        new("agent@ticketline.test", "Tom Reid", "IT Service Desk", Roles.Agent),
        new("admin@ticketline.test", "Alex Morgan", "IT Service Desk", Roles.Admin),

        // More staff, so the sample tickets come from a realistic mix of people and departments.
        new("daniel.okafor@ticketline.test", "Daniel Okafor", "Estates", Roles.Staff),
        new("sarah.collins@ticketline.test", "Sarah Collins", "HR", Roles.Staff),
        new("mei.lin@ticketline.test", "Mei Lin", "Pharmacy", Roles.Staff),
        new("james.patel@ticketline.test", "James Patel", "Operations", Roles.Staff),
        new("grace.wilson@ticketline.test", "Grace Wilson", "Finance", Roles.Staff),
        new("ruth.evans@ticketline.test", "Ruth Evans", "Reception", Roles.Staff),
    ];

    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration)
    {
        var password = configuration["Seed:DemoPassword"]
            ?? throw new InvalidOperationException("Set Seed:DemoPassword to seed the demo users.");
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var db = services.GetRequiredService<TicketlineDbContext>(); // the same scoped context UserManager saves through

        foreach (var demo in Users)
        {
            // One transaction per person, so a crash can't leave an account without its role.
            await using var transaction = await db.Database.BeginTransactionAsync();

            var user = await userManager.FindByEmailAsync(demo.Email);
            if (user is null)
            {
                user = new AppUser
                {
                    UserName = demo.Email,
                    Email = demo.Email,
                    EmailConfirmed = true,
                    DisplayName = demo.DisplayName,
                    Department = demo.Department,
                };
                EnsureSucceeded(await userManager.CreateAsync(user, password), demo.Email);
            }

            // Also repairs a demo account left without its role by an earlier, interrupted run.
            if (!await userManager.IsInRoleAsync(user, demo.Role))
            {
                EnsureSucceeded(await userManager.AddToRoleAsync(user, demo.Role), demo.Email);
            }

            await transaction.CommitAsync();
        }
    }

    private static void EnsureSucceeded(IdentityResult result, string email)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Couldn't seed demo user {email}: {errors}");
        }
    }
}
