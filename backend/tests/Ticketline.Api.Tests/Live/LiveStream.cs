using System.Net;
using System.Text.Json;
using System.Threading.Channels;

namespace Ticketline.Api.Tests.Live;

/// <summary>
/// Reads GET /api/events the way a browser's EventSource would, so tests can wait for events and check
/// which ones a connection did or didn't receive.
/// </summary>
public sealed class LiveStream : IAsyncDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly HttpResponseMessage _response;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    private readonly Task _pump;

    private LiveStream(HttpResponseMessage response, Stream body)
    {
        _response = response;
        _pump = PumpAsync(body);
    }

    public HttpResponseMessage Response => _response;

    /// <summary>Opens a stream and waits until the server has subscribed it, so nothing published after this is missed.</summary>
    public static async Task<LiveStream> OpenAsync(HttpClient client)
    {
        var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/events"), HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stream = new LiveStream(response, await response.Content.ReadAsStreamAsync());
        await stream.NextLineAsync(line => line == ": connected");
        return stream;
    }

    /// <summary>The next event matching <paramref name="match"/>, skipping others.</summary>
    public async Task<JsonElement> NextAsync(Func<JsonElement, bool> match, TimeSpan? timeout = null)
    {
        while (true)
        {
            var line = await NextLineAsync(l => l.StartsWith("data: ", StringComparison.Ordinal), timeout);
            var payload = JsonDocument.Parse(line["data: ".Length..]).RootElement.Clone();
            if (match(payload))
            {
                return payload;
            }
        }
    }

    /// <summary>Every event up to and including the first that matches <paramref name="marker"/>.</summary>
    public async Task<List<JsonElement>> UntilAsync(Func<JsonElement, bool> marker, TimeSpan? timeout = null)
    {
        var seen = new List<JsonElement>();
        while (true)
        {
            var line = await NextLineAsync(l => l.StartsWith("data: ", StringComparison.Ordinal), timeout);
            var payload = JsonDocument.Parse(line["data: ".Length..]).RootElement.Clone();
            seen.Add(payload);
            if (marker(payload))
            {
                return seen;
            }
        }
    }

    public async Task<string> NextLineAsync(Func<string, bool> match, TimeSpan? timeout = null)
    {
        using var wait = new CancellationTokenSource(timeout ?? DefaultTimeout);
        while (true)
        {
            string line;
            try
            {
                line = await _lines.Reader.ReadAsync(wait.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException("No matching line arrived on the live stream in time.");
            }
            catch (ChannelClosedException)
            {
                throw new InvalidOperationException("The live stream ended.");
            }

            if (match(line))
            {
                return line;
            }
        }
    }

    private async Task PumpAsync(Stream body)
    {
        try
        {
            using var reader = new StreamReader(body);
            while (await reader.ReadLineAsync(_stop.Token) is { } line)
            {
                await _lines.Writer.WriteAsync(line);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException or HttpRequestException)
        {
            // Closed by the test, or the server ended it.
        }
        finally
        {
            _lines.Writer.TryComplete();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _response.Dispose();
        try
        {
            await _pump;
        }
        catch (OperationCanceledException)
        {
        }
        _stop.Dispose();
    }
}

public static class LiveEventJson
{
    public static string Kind(this JsonElement payload) => payload.GetProperty("kind").GetString()!;

    public static int? TicketId(this JsonElement payload) =>
        payload.TryGetProperty("ticketId", out var id) ? id.GetInt32() : null;

    public static bool Is(this JsonElement payload, string kind, int ticketId) =>
        payload.Kind() == kind && payload.TicketId() == ticketId;

    public static bool IsAbout(this JsonElement payload, int ticketId) => payload.TicketId() == ticketId;
}
