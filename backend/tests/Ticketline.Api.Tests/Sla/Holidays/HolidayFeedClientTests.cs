using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ticketline.Api.Sla.Holidays;

namespace Ticketline.Api.Tests.Sla.Holidays;

public sealed class HolidayFeedClientTests
{
    private static readonly Uri FeedUri = new("https://feed.test/bank-holidays.json");

    [Fact]
    public async Task Downloads_and_parses_the_feed()
    {
        var handler = StubHttpHandler.Returning(HttpStatusCode.OK, BankHolidaysFixture.Sample2026);
        var client = new HolidayFeedClient(new HttpClient(handler) { BaseAddress = FeedUri });

        var holidays = await client.FetchAsync(CancellationToken.None);

        Assert.Equal(14, holidays.Count);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(FeedUri, request.RequestUri);
    }

    [Fact]
    public async Task Uses_the_gov_uk_address_when_none_is_configured()
    {
        var handler = StubHttpHandler.Returning(HttpStatusCode.OK, BankHolidaysFixture.Sample2026);
        var client = new HolidayFeedClient(new HttpClient(handler));

        await client.FetchAsync(CancellationToken.None);

        Assert.Equal(new Uri(HolidayFeedClient.DefaultFeedUrl), Assert.Single(handler.Requests).RequestUri);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task An_error_status_is_an_HttpRequestException(HttpStatusCode status)
    {
        var handler = StubHttpHandler.Returning(status, "oops", "text/plain");
        var client = new HolidayFeedClient(new HttpClient(handler) { BaseAddress = FeedUri });

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.FetchAsync(CancellationToken.None));
        Assert.Equal(status, error.StatusCode);
    }

    [Fact]
    public async Task A_slow_feed_times_out()
    {
        var handler = new StubHttpHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var client = new HolidayFeedClient(new HttpClient(handler) { BaseAddress = FeedUri, Timeout = TimeSpan.FromMilliseconds(100) });

        await Assert.ThrowsAnyAsync<TaskCanceledException>(() => client.FetchAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_page_that_is_not_the_feed_is_a_FormatException()
    {
        var handler = StubHttpHandler.Returning(HttpStatusCode.OK, "<html>Please sign in to the Wi-Fi</html>", "text/html");
        var client = new HolidayFeedClient(new HttpClient(handler) { BaseAddress = FeedUri });

        await Assert.ThrowsAsync<FormatException>(() => client.FetchAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AddHolidayServices_configures_the_address_and_headers_and_the_refresh_job()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Holidays:FeedUrl"] = "https://mirror.test/holidays.json" })
            .Build();
        var handler = StubHttpHandler.Returning(HttpStatusCode.OK, BankHolidaysFixture.Sample2026);
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(configuration)
            .AddHolidayServices(configuration);
        services.AddHttpClient<HolidayFeedClient>().ConfigurePrimaryHttpMessageHandler(() => handler);
        await using var provider = services.BuildServiceProvider();

        await provider.GetRequiredService<HolidayFeedClient>().FetchAsync(CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(new Uri("https://mirror.test/holidays.json"), request.RequestUri);
        Assert.Contains(request.Headers.UserAgent, product => product.Product?.Name == "Ticketline");
        Assert.Contains(request.Headers.Accept, accept => accept.MediaType == "application/json");
        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(HolidayRefreshService));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IHolidayStore));
        Assert.NotNull(provider.GetService<TimeProvider>());
    }
}
