using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;

namespace Ticketline.Api.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SecurityTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task Outside_Development_the_session_cookie_is_only_sent_over_HTTPS()
    {
        using var client = factory.CreateClient();

        var response = await client.LoginAsync(TestUsers.Staff);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("ticketline.auth="));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_locked_account_gets_the_same_answer_as_an_unknown_email()
    {
        var email = $"locked-{Guid.NewGuid():N}@ticketline.test";
        await CreateUserAsync(email);
        using var client = factory.CreateClient();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.LoginAsync(email, "wrong-password");
        }

        var locked = await client.LoginAsync(email);
        var unknown = await client.LoginAsync($"nobody-{Guid.NewGuid():N}@ticketline.test");

        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        var lockedProblem = await locked.Content.ReadFromJsonAsync<ProblemDetails>();
        var unknownProblem = await unknown.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(unknownProblem?.Title, lockedProblem?.Title);
        Assert.Equal(unknownProblem?.Detail, lockedProblem?.Detail);
    }

    [Fact]
    public async Task Signing_in_keeps_its_encryption_keys_in_the_database()
    {
        using var client = factory.CreateClient();
        (await client.LoginAsync(TestUsers.Agent)).EnsureSuccessStatusCode();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();

        // The cookie was encrypted with a key that's now shared by every API instance and survives restarts.
        Assert.True(await db.DataProtectionKeys.AnyAsync());
    }

    [Fact]
    public async Task Forwarded_client_IPs_are_trusted_only_from_proxy_networks()
    {
        // At most two sign-in attempts per client IP, so the third from the same IP is refused.
        await using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimits:Login:PerIpPermitLimit"] = "2",
            }));
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, FakeRemoteIpStartupFilter>());
        });
        using var client = app.CreateClient();

        // Through a trusted proxy (a Docker network address), each forwarded client IP is counted separately.
        var viaTrustedProxy = new List<HttpStatusCode>();
        for (var i = 1; i <= 3; i++)
        {
            viaTrustedProxy.Add((await LoginFromAsync(client, remoteIp: "172.18.0.5", forwardedFor: $"203.0.113.{i}")).StatusCode);
        }

        // From anywhere else the header is ignored, so the three attempts all count against the sender's own IP.
        var viaUntrustedSender = new List<HttpStatusCode>();
        for (var i = 4; i <= 6; i++)
        {
            viaUntrustedSender.Add((await LoginFromAsync(client, remoteIp: "198.51.100.9", forwardedFor: $"203.0.113.{i}")).StatusCode);
        }

        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, viaTrustedProxy);
        Assert.Equal(HttpStatusCode.TooManyRequests, viaUntrustedSender[2]);
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")] // a sibling sub-domain: SameSite=Strict still sends the cookie
    public async Task Changes_the_browser_says_came_from_another_origin_are_refused(string fetchSite)
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var anonymous = factory.CreateClient();
        var title = $"Sent from elsewhere {TicketTestHelpers.Token()}";
        var category = await staff.CategoryIdAsync("Software");

        var raise = await staff.SendAsync(From(fetchSite, HttpMethod.Post, "/api/tickets",
            new CreateTicketRequest(title, "Posted by another site's page.", category, Urgency.Low)));
        var signIn = await anonymous.SendAsync(From(fetchSite, HttpMethod.Post, "/api/auth/login",
            new { email = TestUsers.Staff, password = TestUsers.Password }));
        var read = await staff.SendAsync(From(fetchSite, HttpMethod.Get, "/api/tickets"));

        Assert.Equal(HttpStatusCode.Forbidden, raise.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, signIn.StatusCode);
        Assert.False(signIn.Headers.Contains("Set-Cookie"));
        Assert.DoesNotContain((await staff.ListAsync($"search={title}")).Items, t => t.Title == title);

        // Reads are left alone: another origin can't read the response, and links into the app must keep working.
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        // Ticketline's own pages say "same-origin".
        var own = await staff.SendAsync(From("same-origin", HttpMethod.Post, "/api/tickets",
            new CreateTicketRequest(title, "Posted from Ticketline itself.", category, Urgency.Low)));
        Assert.Equal(HttpStatusCode.Created, own.StatusCode);
    }

    private static HttpRequestMessage From(string fetchSite, HttpMethod method, string url, object? body = null) => new(method, url)
    {
        Content = body is null ? null : JsonContent.Create(body, options: TestJson.Options),
        Headers = { { "Sec-Fetch-Site", fetchSite } },
    };

    private static Task<HttpResponseMessage> LoginFromAsync(HttpClient client, string remoteIp, string forwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = $"nobody-{Guid.NewGuid():N}@ticketline.test", password = "whatever" }),
        };
        request.Headers.Add(FakeRemoteIpStartupFilter.Header, remoteIp);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return client.SendAsync(request);
    }

    private async Task CreateUserAsync(string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var result = await userManager.CreateAsync(
            new AppUser { UserName = email, Email = email, DisplayName = "Security Test" },
            TestUsers.Password);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
    }

    /// <summary>
    /// The in-memory test server has no real network connection, so this sets the caller's IP from a
    /// test-only header before the app's own pipeline (forwarded headers included) runs.
    /// </summary>
    private sealed class FakeRemoteIpStartupFilter : IStartupFilter
    {
        public const string Header = "X-Test-Remote-Ip";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(Header, out var ip))
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
                }
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
