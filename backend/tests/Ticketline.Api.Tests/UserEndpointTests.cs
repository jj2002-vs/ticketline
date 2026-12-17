using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Sla;
using Ticketline.Api.Users;

namespace Ticketline.Api.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class UserEndpointTests(PostgresApiFactory factory)
{
    [Theory]
    [InlineData(TestUsers.Staff)]
    [InlineData(TestUsers.Agent)]
    public async Task Only_admins_can_list_users(string email)
    {
        using var client = factory.CreateClient();
        await client.LoginAsync(email);

        var response = await client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Signed_out_visitors_cannot_list_users()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Admins_see_every_user_with_their_roles()
    {
        using var client = factory.CreateClient();
        await client.LoginAsync(TestUsers.Admin);

        var users = await client.GetFromJsonAsync<List<UserSummary>>("/api/users");

        Assert.NotNull(users);
        Assert.Contains(users, u => u.Email == TestUsers.Staff && u.Roles.SequenceEqual(["Staff"]));
        Assert.Contains(users, u => u.Email == TestUsers.Agent && u.Roles.SequenceEqual(["Agent"]));
        Assert.Contains(users, u => u.Email == TestUsers.Admin && u.Roles.SequenceEqual(["Admin"]));
    }

    [Fact]
    public async Task The_system_user_behind_SLA_notes_is_not_listed()
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await SystemUserSeeder.EnsureAsync(scope.ServiceProvider);
        }

        using var client = factory.CreateClient();
        await client.LoginAsync(TestUsers.Admin);

        var users = await client.GetFromJsonAsync<List<UserSummary>>("/api/users");

        Assert.DoesNotContain(users!, u => u.Id == SystemUser.Id);
    }
}
