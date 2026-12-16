using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Auth;
using Ticketline.Api.Users;

namespace Ticketline.Api.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class AuthTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task Signing_in_returns_the_user_and_their_roles()
    {
        using var client = factory.CreateClient();

        var response = await client.LoginAsync(TestUsers.Agent);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = await response.Content.ReadFromJsonAsync<CurrentUserResponse>();
        Assert.NotNull(user);
        Assert.Equal(TestUsers.Agent, user.Email);
        Assert.Equal([Roles.Agent], user.Roles);
    }

    [Fact]
    public async Task The_session_cookie_identifies_the_user_on_later_requests()
    {
        using var client = factory.CreateClient();
        await client.LoginAsync(TestUsers.Staff);

        var me = await client.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me");

        Assert.NotNull(me);
        Assert.Equal(TestUsers.Staff, me.Email);
        Assert.Equal("Finance", me.Department);
    }

    [Fact]
    public async Task The_session_cookie_is_http_only_and_same_site_strict()
    {
        using var client = factory.CreateClient();

        var response = await client.LoginAsync(TestUsers.Staff);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("ticketline.auth="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_wrong_password_is_rejected()
    {
        using var client = factory.CreateClient();

        var response = await client.LoginAsync(TestUsers.Staff, "not-the-password");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_email_gets_the_same_answer_as_a_wrong_password()
    {
        using var client = factory.CreateClient();

        var unknown = await client.LoginAsync("nobody@ticketline.test");
        var wrongPassword = await client.LoginAsync(TestUsers.Staff, "not-the-password");

        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        var unknownProblem = await unknown.Content.ReadFromJsonAsync<ProblemDetails>();
        var wrongPasswordProblem = await wrongPassword.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(wrongPasswordProblem?.Title, unknownProblem?.Title);
        Assert.Equal(wrongPasswordProblem?.Detail, unknownProblem?.Detail);
    }

    [Fact]
    public async Task Missing_credentials_are_a_validation_error()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = "", password = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Without_signing_in_the_api_answers_401_rather_than_redirecting()
    {
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false });

        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        using var client = factory.CreateClient();
        await client.LoginAsync(TestUsers.Staff);

        var logout = await client.PostAsync("/api/auth/logout", content: null);
        var me = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task An_account_locks_after_five_failed_attempts()
    {
        var email = $"lockout-{Guid.NewGuid():N}@ticketline.test";
        await CreateUserAsync(email);
        using var client = factory.CreateClient();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.LoginAsync(email, "wrong-password");
        }
        var withCorrectPassword = await client.LoginAsync(email);

        Assert.Equal(HttpStatusCode.Unauthorized, withCorrectPassword.StatusCode);
    }

    private async Task CreateUserAsync(string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var result = await userManager.CreateAsync(
            new AppUser { UserName = email, Email = email, DisplayName = "Lockout Test" },
            TestUsers.Password);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
