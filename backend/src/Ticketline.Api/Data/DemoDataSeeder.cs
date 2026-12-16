using Microsoft.AspNetCore.Identity;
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

        foreach (var demo in Users)
        {
            if (await userManager.FindByEmailAsync(demo.Email) is not null)
            {
                continue;
            }

            var user = new AppUser
            {
                UserName = demo.Email,
                Email = demo.Email,
                EmailConfirmed = true,
                DisplayName = demo.DisplayName,
                Department = demo.Department,
            };
            EnsureSucceeded(await userManager.CreateAsync(user, password), demo.Email);
            EnsureSucceeded(await userManager.AddToRoleAsync(user, demo.Role), demo.Email);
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
