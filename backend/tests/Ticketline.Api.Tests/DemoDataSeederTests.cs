using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Users;

namespace Ticketline.Api.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class DemoDataSeederTests(PostgresApiFactory factory)
{
    private const string Ruth = "ruth.evans@ticketline.test";

    [Fact]
    public async Task Seeding_gives_a_demo_user_back_a_missing_role()
    {
        // Simulate an earlier run that created the account but crashed before adding its role.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var ruth = await users.FindByEmailAsync(Ruth);
            Assert.NotNull(ruth);
            Assert.True((await users.RemoveFromRoleAsync(ruth, Roles.Staff)).Succeeded);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await DemoDataSeeder.SeedAsync(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<IConfiguration>());
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var ruth = await users.FindByEmailAsync(Ruth);
            Assert.Equal([Roles.Staff], await users.GetRolesAsync(ruth!));
        }
    }

    [Fact]
    public async Task Seeding_again_creates_no_duplicates()
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await DemoDataSeeder.SeedAsync(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<IConfiguration>());
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            foreach (var demo in DemoDataSeeder.Users)
            {
                var user = await users.FindByEmailAsync(demo.Email);
                Assert.NotNull(user);
                Assert.Equal([demo.Role], await users.GetRolesAsync(user));
            }
            var demoEmails = DemoDataSeeder.Users.Select(d => d.Email).ToList();
            Assert.Equal(demoEmails.Count, users.Users.Count(u => demoEmails.Contains(u.Email!)));
        }
    }
}
