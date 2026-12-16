using System.Net;
using System.Text;
using Ticketline.Api.Sla.Holidays;

namespace Ticketline.Api.Tests.Sla.Holidays;

/// <summary>An in-memory <see cref="IHolidayStore"/> with the same upsert rules as the real one.</summary>
internal sealed class FakeHolidayStore : IHolidayStore
{
    private readonly SortedDictionary<(string Division, DateOnly Date), string> _holidays = [];

    public int UpsertCalls { get; private set; }

    public IReadOnlyCollection<HolidayRecord> All =>
        _holidays.Select(h => new HolidayRecord(h.Key.Division, h.Key.Date, h.Value)).ToList();

    public Task<int> UpsertAsync(IReadOnlyCollection<HolidayRecord> holidays, CancellationToken ct)
    {
        UpsertCalls++;
        var added = 0;
        foreach (var holiday in holidays)
        {
            if (!_holidays.ContainsKey((holiday.Division, holiday.Date)))
            {
                added++;
            }
            _holidays[(holiday.Division, holiday.Date)] = holiday.Title;
        }
        return Task.FromResult(added);
    }

    public Task<IReadOnlyList<HolidayRecord>> ForDivisionAsync(string division, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<HolidayRecord>>(All.Where(h => h.Division == division).OrderBy(h => h.Date).ToList());
}

/// <summary>Answers HTTP requests from a function instead of the network, and remembers what was asked.</summary>
internal sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    public static StubHttpHandler Returning(HttpStatusCode status, string body, string mediaType = "application/json") =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, mediaType),
        }));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return respond(request, cancellationToken);
    }
}
