using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Ticketline.Api.Auth;

namespace Ticketline.Api.Live;

/// <summary>Settings under <c>Live</c>.</summary>
public sealed class LiveOptions
{
    /// <summary>Seconds between heartbeat comments, so proxies and browsers keep an idle stream open.</summary>
    public int HeartbeatSeconds { get; set; } = 20;

    /// <summary>Streams one person may have open at once (one per browser tab).</summary>
    public int MaxConnectionsPerUser { get; set; } = 5;

    /// <summary>Events held for a connection that isn't keeping up before it's told to resync.</summary>
    public int BufferSize { get; set; } = LiveEventBus.DefaultBufferSize;
}

/// <summary>Counts open streams per person, so one account can't hold an unbounded number of connections.</summary>
public sealed class LiveConnectionLimiter(IOptions<LiveOptions> options)
{
    private readonly Dictionary<Guid, int> _open = [];
    private readonly Lock _gate = new();

    public bool TryAcquire(Guid userId)
    {
        lock (_gate)
        {
            var open = _open.GetValueOrDefault(userId);
            if (open >= options.Value.MaxConnectionsPerUser)
            {
                return false;
            }
            _open[userId] = open + 1;
            return true;
        }
    }

    public void Release(Guid userId)
    {
        lock (_gate)
        {
            if (_open.TryGetValue(userId, out var open))
            {
                if (open <= 1) _open.Remove(userId);
                else _open[userId] = open - 1;
            }
        }
    }

    public int OpenFor(Guid userId)
    {
        lock (_gate)
        {
            return _open.GetValueOrDefault(userId);
        }
    }
}

public static class LiveEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static void MapLiveEndpoints(this IEndpointRouteBuilder app)
    {
        // Signed in (the fallback policy); what each connection receives is filtered by who it is.
        app.MapGet("/api/events", Stream).WithTags("Live").ExcludeFromDescription();
    }

    private static IResult Stream(ClaimsPrincipal principal, LiveConnectionLimiter limiter)
    {
        var userId = principal.GetUserId();
        if (!limiter.TryAcquire(userId))
        {
            return TypedResults.Problem(
                title: "Too many live connections",
                detail: "Ticketline is open in too many tabs. Close one and this page will reconnect.",
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        return new LiveStreamResult(new LiveViewer(userId, principal.IsAgentOrAdmin()), userId);
    }

    /// <summary>Writes the event stream until the browser disconnects or the API shuts down.</summary>
    private sealed class LiveStreamResult(LiveViewer viewer, Guid userId) : IResult
    {
        public async Task ExecuteAsync(HttpContext context)
        {
            var services = context.RequestServices;
            var limiter = services.GetRequiredService<LiveConnectionLimiter>();
            try
            {
                var bus = services.GetRequiredService<ILiveEvents>();
                var options = services.GetRequiredService<IOptions<LiveOptions>>().Value;
                var lifetime = services.GetRequiredService<IHostApplicationLifetime>();

                using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
                using var subscription = bus.Subscribe(viewer);

                var response = context.Response;
                response.StatusCode = StatusCodes.Status200OK;
                response.ContentType = "text/event-stream; charset=utf-8";
                response.Headers.CacheControl = "no-store";
                response.Headers["X-Accel-Buffering"] = "no"; // nginx: pass each event straight through
                context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

                await WriteStreamAsync(response, subscription, TimeSpan.FromSeconds(Math.Max(1, options.HeartbeatSeconds)), stop.Token);
            }
            finally
            {
                limiter.Release(userId);
            }
        }

        private static async Task WriteStreamAsync(
            HttpResponse response, LiveSubscription subscription, TimeSpan heartbeat, CancellationToken stop)
        {
            try
            {
                // Ask browsers to wait a few seconds before reconnecting, then confirm the stream is open.
                await WriteAsync(response, "retry: 5000\n: connected\n\n", stop);

                while (true)
                {
                    bool more;
                    using (var wait = CancellationTokenSource.CreateLinkedTokenSource(stop))
                    {
                        wait.CancelAfter(heartbeat);
                        try
                        {
                            more = await subscription.Reader.WaitToReadAsync(wait.Token);
                        }
                        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                        {
                            await WriteAsync(response, ": heartbeat\n\n", stop);
                            continue;
                        }
                    }

                    if (!more)
                    {
                        return;
                    }

                    var text = new StringBuilder();
                    if (subscription.TakeMissedEvents())
                    {
                        AppendEvent(text, new LivePayload(0, LiveEventKinds.Resync, null, null, null, DateTimeOffset.UtcNow, null));
                    }
                    while (subscription.Reader.TryRead(out var liveEvent))
                    {
                        AppendEvent(text, liveEvent.Payload);
                    }
                    await WriteAsync(response, text.ToString(), stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // The browser went away or the API is stopping.
            }
            catch (IOException)
            {
                // The connection broke mid-write.
            }
        }

        private static void AppendEvent(StringBuilder text, LivePayload payload)
        {
            if (payload.Id > 0)
            {
                text.Append("id: ").Append(payload.Id).Append('\n');
            }
            text.Append("data: ").Append(JsonSerializer.Serialize(payload, Json)).Append("\n\n");
        }

        private static async Task WriteAsync(HttpResponse response, string text, CancellationToken stop)
        {
            await response.WriteAsync(text, stop);
            await response.Body.FlushAsync(stop);
        }
    }
}

public static class LiveServiceCollectionExtensions
{
    /// <summary>Registers the live event bus, the per-person connection limit and the notifier ticket code uses.</summary>
    public static IServiceCollection AddLiveEvents(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LiveOptions>(configuration.GetSection("Live"));
        services.AddMemoryCache();
        services.AddSingleton<ILiveEvents>(sp =>
            new LiveEventBus(Math.Max(16, sp.GetRequiredService<IOptions<LiveOptions>>().Value.BufferSize)));
        services.AddSingleton<LiveConnectionLimiter>();
        services.AddScoped<LiveNotifier>();
        return services;
    }
}
