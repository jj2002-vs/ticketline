using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Auth;
using Ticketline.Api.Users;

namespace Ticketline.Api.Tests;

/// <summary>How a real deployment gets its first admin: Seed:Admin settings (e.g. Seed__Admin__Email env vars).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class AdminSeedTests(PostgresApiFactory factory)
{
    private const string AdminPassword = "Owner#Password1";

    [Fact]
    public async Task The_configured_admin_is_created_once_and_can_sign_in()
    {
        var email = $"owner-{Guid.NewGuid():N}@ticketline.test";

        await using (var app = WithAdmin(email, AdminPassword, "Olivia Owner"))
        {
            using var client = app.CreateClient();
            var response = await client.LoginAsync(email, AdminPassword);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var me = await response.Content.ReadFromJsonAsync<CurrentUserResponse>();
            Assert.Equal("Olivia Owner", me?.DisplayName);
            Assert.Equal([Roles.Admin], me?.Roles);
        }

        // Starting again with the same settings changes nothing.
        await using (var again = WithAdmin(email, AdminPassword, "Olivia Owner"))
        {
            again.CreateClient().Dispose();
            await using var scope = again.Services.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().Users;
            Assert.Equal(1, await users.CountAsync(u => u.NormalizedEmail == email.ToUpperInvariant()));
        }
    }

    [Fact]
    public async Task An_existing_account_gets_the_Admin_role_but_keeps_its_password()
    {
        var email = $"promoted-{Guid.NewGuid():N}@ticketline.test";
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser { UserName = email, Email = email, DisplayName = "Promoted Person" };
            Assert.True((await userManager.CreateAsync(user, TestUsers.Password)).Succeeded);
            Assert.True((await userManager.AddToRoleAsync(user, Roles.Staff)).Succeeded);
        }

        await using var app = WithAdmin(email, "A-different#Password1", displayName: null);
        using var client = app.CreateClient();

        var withOldPassword = await client.LoginAsync(email, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, withOldPassword.StatusCode);
        var me = await withOldPassword.Content.ReadFromJsonAsync<CurrentUserResponse>();
        Assert.Contains(Roles.Admin, me!.Roles);
        Assert.Contains(Roles.Staff, me.Roles);
    }

    [Fact]
    public async Task An_admin_email_without_a_password_stops_startup_with_a_clear_error()
    {
        await using var app = WithAdmin($"half-set-{Guid.NewGuid():N}@ticketline.test", password: null, displayName: null);

        var error = Assert.ThrowsAny<Exception>(() => app.CreateClient());

        Assert.Contains("Seed:Admin:Password", error.ToString());
    }

    private WebApplicationFactory<Program> WithAdmin(string email, string? password, string? displayName) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Seed:Admin:Email"] = email,
                ["Seed:Admin:Password"] = password,
                ["Seed:Admin:DisplayName"] = displayName,
            })));
}
