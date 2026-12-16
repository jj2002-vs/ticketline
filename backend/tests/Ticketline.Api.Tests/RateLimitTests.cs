using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Ticketline.Api.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class RateLimitTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task Too_many_attempts_for_one_email_are_refused_with_a_wait_time()
    {
        await using var app = WithLoginLimits(perIp: 1000, perEmail: 2);
        using var client = app.CreateClient();
        var email = $"target-{Guid.NewGuid():N}@ticketline.test";

        await client.LoginAsync(email, "guess-1");
        await client.LoginAsync(email, "guess-2");
        var third = await client.LoginAsync(email, "guess-3");
        var otherEmail = await client.LoginAsync($"other-{Guid.NewGuid():N}@ticketline.test", "guess");

        await AssertTooManyAttemptsAsync(third);
        Assert.Equal(HttpStatusCode.Unauthorized, otherEmail.StatusCode);
    }

    [Fact]
    public async Task The_email_limit_ignores_letter_case_and_spaces()
    {
        await using var app = WithLoginLimits(perIp: 1000, perEmail: 1);
        using var client = app.CreateClient();
        var email = $"case-{Guid.NewGuid():N}@ticketline.test";

        await client.LoginAsync(email, "guess-1");
        var shouted = await client.LoginAsync($"  {email.ToUpperInvariant()} ", "guess-2");

        Assert.Equal(HttpStatusCode.TooManyRequests, shouted.StatusCode);
    }

    [Fact]
    public async Task Too_many_attempts_from_one_IP_are_refused_with_a_wait_time()
    {
        await using var app = WithLoginLimits(perIp: 3, perEmail: 1000);
        using var client = app.CreateClient();

        var responses = new List<HttpResponseMessage>();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            // A different account each time: password spraying.
            responses.Add(await client.LoginAsync($"spray-{Guid.NewGuid():N}@ticketline.test", "Summer2026!"));
        }

        Assert.All(responses.Take(3), r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
        await AssertTooManyAttemptsAsync(responses[3]);
    }

    [Fact]
    public async Task Other_endpoints_are_not_limited()
    {
        await using var app = WithLoginLimits(perIp: 1, perEmail: 1);
        using var client = app.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/status")).StatusCode);
        }
    }

    private WebApplicationFactory<Program> WithLoginLimits(int perIp, int perEmail) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimits:Login:PerIpPermitLimit"] = perIp.ToString(),
                ["RateLimits:Login:PerEmailPermitLimit"] = perEmail.ToString(),
                ["RateLimits:Login:WindowSeconds"] = "60",
            })));

    private static async Task AssertTooManyAttemptsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero, "Expected a Retry-After header.");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("Too many sign-in attempts", problem?.Title);
    }
}
