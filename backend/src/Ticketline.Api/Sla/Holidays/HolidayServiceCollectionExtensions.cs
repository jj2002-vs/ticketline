using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Ticketline.Api.Sla.Holidays;

public static class HolidayServiceCollectionExtensions
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Registers the GOV.UK feed client and the weekly refresh. The <see cref="IHolidayStore"/> isn't registered
    /// here: the EF Core store comes with the data model.
    /// </summary>
    public static IServiceCollection AddHolidayServices(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);

        // The address is read when the client is created, so tests and deployments can override Holidays:FeedUrl.
        services.AddHttpClient<HolidayFeedClient>((provider, client) =>
        {
            var feedUrl = provider.GetRequiredService<IConfiguration>()["Holidays:FeedUrl"];
            client.BaseAddress = new Uri(string.IsNullOrWhiteSpace(feedUrl) ? HolidayFeedClient.DefaultFeedUrl : feedUrl);
            client.Timeout = RequestTimeout;
            client.MaxResponseContentBufferSize = 1_000_000; // the real feed is ~20 KB
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Ticketline");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        });

        services.AddHostedService<HolidayRefreshService>();
        return services;
    }
}
