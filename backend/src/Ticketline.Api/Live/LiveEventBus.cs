using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Ticketline.Api.Live;

/// <summary>
/// Fans published events out to every open live connection that may see them. In-process: one API instance.
/// A second instance would need a shared backplane (for example PostgreSQL LISTEN/NOTIFY) behind this interface.
/// </summary>
public interface ILiveEvents
{
    /// <summary>Publishes a change. Call only after the change has committed.</summary>
    void Publish(LiveEvent liveEvent);

    /// <summary>Opens a subscription for one connection; dispose it when the connection ends.</summary>
    LiveSubscription Subscribe(LiveViewer viewer);

    /// <summary>Open subscriptions (for tests and diagnostics).</summary>
    int SubscriberCount { get; }
}

public sealed class LiveEventBus(int bufferSize = LiveEventBus.DefaultBufferSize) : ILiveEvents
{
    /// <summary>Events held for a connection that isn't keeping up, before the oldest are dropped.</summary>
    public const int DefaultBufferSize = 256;

    private readonly ConcurrentDictionary<LiveSubscription, byte> _subscriptions = new();
    private long _lastId;

    public int SubscriberCount => _subscriptions.Count;

    public void Publish(LiveEvent liveEvent)
    {
        var stamped = liveEvent with { Id = Interlocked.Increment(ref _lastId) };
        foreach (var subscription in _subscriptions.Keys)
        {
            if (stamped.IsVisibleTo(subscription.Viewer))
            {
                subscription.Offer(stamped);
            }
        }
    }

    public LiveSubscription Subscribe(LiveViewer viewer)
    {
        var subscription = new LiveSubscription(viewer, bufferSize, s => _subscriptions.TryRemove(s, out _));
        _subscriptions.TryAdd(subscription, 0);
        return subscription;
    }
}

/// <summary>
/// One connection's queue of events. When it's full the oldest event is dropped and the connection is told to
/// resync, so a slow or stalled browser can never hold up publishers or grow memory without limit.
/// </summary>
public sealed class LiveSubscription : IDisposable
{
    private readonly Channel<LiveEvent> _channel;
    private readonly Action<LiveSubscription> _onDispose;
    private int _missedEvents;
    private int _disposed;

    internal LiveSubscription(LiveViewer viewer, int capacity, Action<LiveSubscription> onDispose)
    {
        Viewer = viewer;
        _onDispose = onDispose;
        _channel = Channel.CreateBounded<LiveEvent>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            },
            _ => Interlocked.Exchange(ref _missedEvents, 1));
    }

    public LiveViewer Viewer { get; }

    public ChannelReader<LiveEvent> Reader => _channel.Reader;

    /// <summary>True once if events were dropped since the last call; the connection should then refetch everything.</summary>
    public bool TakeMissedEvents() => Interlocked.Exchange(ref _missedEvents, 0) == 1;

    internal void Offer(LiveEvent liveEvent) => _channel.Writer.TryWrite(liveEvent);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _onDispose(this);
        _channel.Writer.TryComplete();
    }
}
