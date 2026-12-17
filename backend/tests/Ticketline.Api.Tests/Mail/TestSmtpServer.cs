using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using MimeKit;
using SmtpServer;
using SmtpServer.Protocol;
using SmtpServer.Storage;

namespace Ticketline.Api.Tests.Mail;

/// <summary>
/// An SMTP server running inside the test process on a free local port: it keeps what it receives, and can be told
/// to refuse messages with a given reply code or to be slow.
/// </summary>
internal sealed class TestSmtpServer : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop;
    private readonly Store _store;
    private readonly Task _running;

    private TestSmtpServer(int port, Store store, Task running, CancellationTokenSource stop)
    {
        Port = port;
        _store = store;
        _running = running;
        _stop = stop;
    }

    public int Port { get; }

    /// <summary>Messages accepted so far, in the order they arrived.</summary>
    public IReadOnlyList<MimeMessage> Received => [.. _store.Received];

    /// <summary>When set, every message is refused with this reply instead of being accepted.</summary>
    public SmtpReplyCode? RefuseWith
    {
        get => _store.RefuseWith;
        set => _store.RefuseWith = value;
    }

    /// <summary>How long the server takes to accept each message.</summary>
    public TimeSpan Delay
    {
        get => _store.Delay;
        set => _store.Delay = value;
    }

    public static async Task<TestSmtpServer> StartAsync()
    {
        var port = FreePort();
        var store = new Store();
        var options = new SmtpServerOptionsBuilder()
            .ServerName("smtp.ticketline.test")
            .Endpoint(endpoint => endpoint.Endpoint(new IPEndPoint(IPAddress.Loopback, port)))
            .Build();
        var services = new SmtpServer.ComponentModel.ServiceProvider();
        services.Add(store);

        var server = new SmtpServer.SmtpServer(options, services);
        var stop = new CancellationTokenSource();
        var running = server.StartAsync(stop.Token);

        await WaitUntilListeningAsync(port);
        return new TestSmtpServer(port, store, running, stop);
    }

    /// <summary>A local port with nothing listening on it, for "can't reach the server" tests.</summary>
    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try
        {
            await _running.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            // Stopping is all that matters here.
        }

        _stop.Dispose();
    }

    private static async Task WaitUntilListeningAsync(int port)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                using var probe = new TcpClient();
                await probe.ConnectAsync(IPAddress.Loopback, port);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(20);
            }
        }

        throw new InvalidOperationException($"The test SMTP server didn't start listening on port {port}.");
    }

    private sealed class Store : MessageStore
    {
        public ConcurrentQueue<MimeMessage> Received { get; } = new();

        public SmtpReplyCode? RefuseWith { get; set; }

        public TimeSpan Delay { get; set; }

        public override async Task<SmtpResponse> SaveAsync(
            ISessionContext context, IMessageTransaction transaction, ReadOnlySequence<byte> buffer, CancellationToken cancellationToken)
        {
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            if (RefuseWith is { } code)
            {
                // Real servers quote the recipient back, which is why the outbox scrubs addresses from errors.
                var to = transaction.To.FirstOrDefault();
                return new SmtpResponse(code, $"<{to?.User}@{to?.Host}> not accepted right now");
            }

            using var stream = new MemoryStream(buffer.ToArray());
            Received.Enqueue(await MimeMessage.LoadAsync(stream, cancellationToken));
            return SmtpResponse.Ok;
        }
    }
}
