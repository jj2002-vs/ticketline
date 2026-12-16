namespace Ticketline.Api.Sla.Holidays;

/// <summary>The outcome of one refresh from GOV.UK.</summary>
public sealed record HolidayRefreshResult(bool Succeeded, int Fetched, int Added);

/// <summary>
/// Keeps stored bank holidays current from GOV.UK: once shortly after startup, then every
/// <c>Holidays:RefreshInterval</c> (default 7 days). A failed download is logged and the holidays
/// already stored are kept, so the business calendar never loses data because GOV.UK was unreachable.
/// Turn it off with <c>Holidays:Enabled=false</c>.
/// </summary>
public sealed class HolidayRefreshService(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<HolidayRefreshService> logger) : BackgroundService
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromDays(7);
    public static readonly TimeSpan DefaultStartupDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Holidays:Enabled", defaultValue: true))
        {
            return;
        }

        var interval = configuration.GetValue("Holidays:RefreshInterval", DefaultInterval);
        if (interval < MinimumInterval)
        {
            interval = DefaultInterval;
        }

        try
        {
            // Let the app finish starting (and migrations run) before reaching out to GOV.UK.
            await Task.Delay(configuration.GetValue("Holidays:StartupDelay", DefaultStartupDelay), time, stoppingToken);

            using var timer = new PeriodicTimer(interval, time);
            do
            {
                await RunOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    /// <summary>Downloads the feed once and stores any new holidays. Never throws for a failed download.</summary>
    public async Task<HolidayRefreshResult> RunOnceAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var feed = scope.ServiceProvider.GetRequiredService<HolidayFeedClient>();
            var store = scope.ServiceProvider.GetRequiredService<IHolidayStore>();

            var holidays = await feed.FetchAsync(ct);
            var added = await store.UpsertAsync(holidays, ct);

            logger.LogInformation(
                "Refreshed UK bank holidays from GOV.UK: {Fetched} in the feed, {Added} new", holidays.Count, added);
            return new HolidayRefreshResult(true, holidays.Count, added);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Couldn't refresh UK bank holidays from GOV.UK; keeping the holidays already stored");
            return new HolidayRefreshResult(false, 0, 0);
        }
    }
}
