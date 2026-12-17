using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketline.Api.Sla.Holidays;

namespace Ticketline.Api.Tests.Sla.Holidays;

public sealed class HolidayRefreshServiceTests
{
    private static readonly HolidayRecord AlreadyStored =
        new(HolidayDivisions.EnglandAndWales, new DateOnly(2026, 12, 25), "Christmas Day");

    [Fact]
    public async Task A_successful_refresh_stores_the_new_holidays()
    {
        var store = new FakeHolidayStore();
        await store.UpsertAsync([AlreadyStored], CancellationToken.None);
        var (service, handler, _) = CreateService(store, StubHttpHandler.Returning(HttpStatusCode.OK, BankHolidaysFixture.Sample2026));

        var result = await service.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new HolidayRefreshResult(true, 14, 13), result);
        Assert.Equal(14, store.All.Count);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "error")]
    [InlineData(HttpStatusCode.OK, "<html>not the feed</html>")]
    public async Task A_failed_refresh_keeps_the_stored_holidays_and_does_not_throw(HttpStatusCode status, string body)
    {
        var store = new FakeHolidayStore();
        await store.UpsertAsync([AlreadyStored], CancellationToken.None);
        var (service, _, _) = CreateService(store, StubHttpHandler.Returning(status, body, "text/plain"));

        var result = await service.RunOnceAsync(CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal([AlreadyStored], store.All);
        Assert.Equal(1, store.UpsertCalls); // only the setup call; the failed refresh wrote nothing
    }

    [Fact]
    public async Task An_unreachable_feed_keeps_the_stored_holidays()
    {
        var store = new FakeHolidayStore();
        await store.UpsertAsync([AlreadyStored], CancellationToken.None);
        var (service, _, _) = CreateService(store, new StubHttpHandler((_, _) => throw new HttpRequestException("No route to host")));

        var result = await service.RunOnceAsync(CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal([AlreadyStored], store.All);
    }

    [Fact]
    public async Task Cancelling_a_refresh_is_not_swallowed()
    {
        var (service, _, _) = CreateService(new FakeHolidayStore(), new StubHttpHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RunOnceAsync(cancellation.Token));
    }

    [Fact]
    public async Task Runs_once_shortly_after_startup()
    {
        var store = new FakeHolidayStore();
        var (service, handler, _) = CreateService(
            store,
            StubHttpHandler.Returning(HttpStatusCode.OK, BankHolidaysFixture.Sample2026),
            new Dictionary<string, string?> { ["Holidays:StartupDelay"] = "00:00:00.050" });

        await service.StartAsync(CancellationToken.None);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (store.All.Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(14, store.All.Count);
        Assert.Single(handler.Requests); // the next run is a week away
    }

    [Fact]
    public async Task Does_nothing_when_turned_off()
    {
        var (service, handler, _) = CreateService(
            new FakeHolidayStore(),
            StubHttpHandler.Returning(HttpStatusCode.OK, BankHolidaysFixture.Sample2026),
            new Dictionary<string, string?> { ["Holidays:Enabled"] = "false", ["Holidays:StartupDelay"] = "00:00:00" });

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Stops_cleanly_while_waiting_for_the_first_run()
    {
        var time = new SignallingTimeProvider();
        var (service, handler, _) = CreateService(
            new FakeHolidayStore(),
            StubHttpHandler.Returning(HttpStatusCode.OK, BankHolidaysFixture.Sample2026),
            time: time);

        await service.StartAsync(CancellationToken.None);
        await time.TimerCreated.WaitAsync(TimeSpan.FromSeconds(5)); // now inside the one-minute startup delay
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(TaskStatus.RanToCompletion, service.ExecuteTask!.Status);
        Assert.Empty(handler.Requests);
    }

    /// <summary>The real clock, plus a signal the first time something starts a timer or delay on it.</summary>
    private sealed class SignallingTimeProvider : TimeProvider
    {
        private readonly TaskCompletionSource _timerCreated = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task TimerCreated => _timerCreated.Task;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = System.CreateTimer(callback, state, dueTime, period);
            _timerCreated.TrySetResult();
            return timer;
        }
    }

    private static (HolidayRefreshService Service, StubHttpHandler Handler, ServiceProvider Provider) CreateService(
        FakeHolidayStore store,
        StubHttpHandler handler,
        Dictionary<string, string?>? settings = null,
        TimeProvider? time = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings ?? []).Build();
        var provider = new ServiceCollection()
            .AddSingleton<IHolidayStore>(store)
            .AddTransient(_ => new HolidayFeedClient(new HttpClient(handler) { BaseAddress = new Uri("https://feed.test/bank-holidays.json") }))
            .BuildServiceProvider();

        var service = new HolidayRefreshService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            configuration,
            time ?? TimeProvider.System,
            NullLogger<HolidayRefreshService>.Instance);

        return (service, handler, provider);
    }
}
