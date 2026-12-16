using Microsoft.AspNetCore.Identity;
using Ticketline.Api.Auth;
using Ticketline.Api.Users;

namespace Ticketline.Api.Data;

/// <summary>
/// Makes sure one named admin exists, from the "Seed:Admin" settings (for example the environment variables
/// Seed__Admin__Email, Seed__Admin__Password and Seed__Admin__DisplayName). This is how a real deployment gets
/// its first admin without the demo accounts. Safe to leave on: it never changes an existing account's password.
/// </summary>
public static class AdminSeeder
{
    public const string Section = "Seed:Admin";

    public static bool IsConfigured(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration[$"{Section}:Email"]);

    public static async Task EnsureAdminAsync(IServiceProvider services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(Section);
        var email = settings["Email"]?.Trim();
        if (string.IsNullOrEmpty(email))
        {
            return;
        }

        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AdminSeeder));
        var user = await userManager.FindByEmailAsync(email);

        if (user is null)
        {
            var password = settings["Password"];
            if (string.IsNullOrEmpty(password))
            {
                throw new InvalidOperationException(
                    "Seed:Admin:Email is set but Seed:Admin:Password isn't. Set both to create the first admin.");
            }

            user = new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = settings["DisplayName"] is { Length: > 0 } name ? name.Trim() : "Administrator",
            };
            EnsureSucceeded(await userManager.CreateAsync(user, password));
            logger.LogInformation("Created the configured admin account");
        }

        if (!await userManager.IsInRoleAsync(user, Roles.Admin))
        {
            EnsureSucceeded(await userManager.AddToRoleAsync(user, Roles.Admin));
            logger.LogInformation("Gave the configured account the Admin role");
        }
    }

    private static void EnsureSucceeded(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            // Identity's messages describe the rule that failed, never the password itself.
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Couldn't set up the configured admin account: {errors}");
        }
    }
}
