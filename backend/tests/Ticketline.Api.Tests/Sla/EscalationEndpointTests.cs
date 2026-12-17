using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Sla;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests.Sla;

/// <summary>The escalations API: each lead sees their own notifications and marks them seen.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class EscalationEndpointTests(PostgresApiFactory factory) : IAsyncLifetime
{
    private const string Url = "/api/escalations";

    private HttpClient _staff = null!;
    private Guid _tom;  // the demo agent
    private Guid _alex; // the demo admin

    public async Task InitializeAsync()
    {
        _staff = await factory.SignInAsync(TestUsers.Staff);
        _tom = await factory.UserIdAsync(TestUsers.Agent);
        _alex = await factory.UserIdAsync(TestUsers.Admin);
    }

    public Task DisposeAsync()
    {
        _staff.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Each_user_lists_only_their_own_escalations_newest_first()
    {
        var ticket = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.High);
        var now = DateTimeOffset.UtcNow;
        var tomOlder = await AddAsync(ticket, EscalationKind.AtRisk, ClockKind.FirstResponse, _tom, now.AddMinutes(-10));
        var tomNewer = await AddAsync(ticket, EscalationKind.Breached, ClockKind.FirstResponse, _tom, now.AddMinutes(-5),
            acknowledgedAt: now.AddMinutes(-1));
        var alexs = await AddAsync(ticket, EscalationKind.AtRisk, ClockKind.Resolution, _alex, now.AddMinutes(-7));
        var nobodys = await AddAsync(ticket, EscalationKind.Breached, ClockKind.Resolution, notified: null, now.AddMinutes(-6));

        using var tom = await factory.SignInAsync(TestUsers.Agent);
        var all = await tom.GetJsonAsync<List<EscalationResponse>>(Url);
        var unread = await tom.GetJsonAsync<List<EscalationResponse>>($"{Url}?unacknowledged=true");

        var mine = all.Where(e => e.Ticket.Id == ticket).Select(e => e.Id).ToList();
        Assert.Equal([tomNewer, tomOlder], mine);
        Assert.DoesNotContain(all, e => e.Id == alexs || e.Id == nobodys);
        Assert.Contains(unread, e => e.Id == tomOlder);
        Assert.DoesNotContain(unread, e => e.Id == tomNewer);

        var shown = all.Single(e => e.Id == tomNewer);
        Assert.Equal($"TL-{ticket}", shown.Ticket.Reference);
        Assert.StartsWith("SLA sweep", shown.Ticket.Title);
        Assert.Equal(Priority.High, shown.Ticket.Priority);
        Assert.Equal(EscalationKind.Breached, shown.Kind);
        Assert.Equal(ClockKind.FirstResponse, shown.ClockKind);
        Assert.NotNull(shown.AcknowledgedAt);

        using var alex = await factory.SignInAsync(TestUsers.Admin);
        var alexList = await alex.GetJsonAsync<List<EscalationResponse>>(Url);
        Assert.Contains(alexList, e => e.Id == alexs);
        Assert.DoesNotContain(alexList, e => e.Id == tomOlder || e.Id == nobodys);
    }

    [Fact]
    public async Task The_notified_user_can_acknowledge_and_doing_it_twice_keeps_the_first_time()
    {
        var ticket = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium);
        var id = await AddAsync(ticket, EscalationKind.Breached, ClockKind.FirstResponse, _tom, DateTimeOffset.UtcNow);
        using var tom = await factory.SignInAsync(TestUsers.Agent);

        var first = await tom.PostAsync($"{Url}/{id}/acknowledge", content: null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var acknowledged = (await first.ReadJsonAsync<EscalationResponse>()).AcknowledgedAt;
        Assert.NotNull(acknowledged);

        var second = await tom.PostAsync($"{Url}/{id}/acknowledge", content: null);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(acknowledged, (await second.ReadJsonAsync<EscalationResponse>()).AcknowledgedAt);

        var unread = await tom.GetJsonAsync<List<EscalationResponse>>($"{Url}?unacknowledged=true");
        Assert.DoesNotContain(unread, e => e.Id == id);
    }

    [Fact]
    public async Task Only_the_notified_user_or_an_admin_can_acknowledge()
    {
        var ticket = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium);
        var alexs = await AddAsync(ticket, EscalationKind.AtRisk, ClockKind.FirstResponse, _alex, DateTimeOffset.UtcNow);
        var toms = await AddAsync(ticket, EscalationKind.Breached, ClockKind.FirstResponse, _tom, DateTimeOffset.UtcNow);
        var nobodys = await AddAsync(ticket, EscalationKind.AtRisk, ClockKind.Resolution, notified: null, DateTimeOffset.UtcNow);

        using var tom = await factory.SignInAsync(TestUsers.Agent);
        Assert.Equal(HttpStatusCode.Forbidden, (await tom.PostAsync($"{Url}/{alexs}/acknowledge", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tom.PostAsync($"{Url}/{nobodys}/acknowledge", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tom.PostAsync($"{Url}/{long.MaxValue}/acknowledge", null)).StatusCode);

        using var alex = await factory.SignInAsync(TestUsers.Admin);
        Assert.Equal(HttpStatusCode.OK, (await alex.PostAsync($"{Url}/{toms}/acknowledge", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alex.PostAsync($"{Url}/{nobodys}/acknowledge", null)).StatusCode);

        // Alex's own is still unread: an admin acknowledging Tom's didn't touch it.
        Assert.Contains(await alex.GetJsonAsync<List<EscalationResponse>>($"{Url}?unacknowledged=true"), e => e.Id == alexs);
    }

    [Fact]
    public async Task A_page_on_a_sibling_sub_domain_cannot_acknowledge_for_the_lead()
    {
        // Acknowledging takes no body, so a plain HTML form can send it. SameSite=Strict doesn't stop a form on
        // intranet.example.com posting to helpdesk.example.com with the cookie, because both are the same "site".
        var ticket = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium);
        var id = await AddAsync(ticket, EscalationKind.Breached, ClockKind.FirstResponse, _tom, DateTimeOffset.UtcNow);
        using var tom = await factory.SignInAsync(TestUsers.Agent);

        var forged = await tom.SendAsync(FormPost($"{Url}/{id}/acknowledge", fetchSite: "same-site"));

        Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        Assert.Contains(await tom.GetJsonAsync<List<EscalationResponse>>($"{Url}?unacknowledged=true"), e => e.Id == id);

        // The app's own pages say "same-origin", and still work.
        var own = await tom.SendAsync(FormPost($"{Url}/{id}/acknowledge", fetchSite: "same-origin"));
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
    }

    private static HttpRequestMessage FormPost(string url, string fetchSite) => new(HttpMethod.Post, url)
    {
        Content = new FormUrlEncodedContent([]),
        Headers = { { "Sec-Fetch-Site", fetchSite }, { "Sec-Fetch-Mode", "navigate" } },
    };

    [Fact]
    public async Task The_json_matches_what_the_notifications_bell_reads()
    {
        var ticket = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.High);
        var id = await AddAsync(ticket, EscalationKind.Breached, ClockKind.Resolution, _tom, DateTimeOffset.UtcNow);

        using var tom = await factory.SignInAsync(TestUsers.Agent);
        using var json = JsonDocument.Parse(await tom.GetStringAsync($"{Url}?unacknowledged=true"));
        var item = json.RootElement.EnumerateArray().Single(e => e.GetProperty("id").GetInt64() == id);

        Assert.Equal("Breached", item.GetProperty("kind").GetString());
        Assert.Equal("Resolution", item.GetProperty("clockKind").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("acknowledgedAt").ValueKind);
        var shownTicket = item.GetProperty("ticket");
        Assert.Equal(ticket, shownTicket.GetProperty("id").GetInt32());
        Assert.Equal($"TL-{ticket}", shownTicket.GetProperty("reference").GetString());
        Assert.False(string.IsNullOrEmpty(shownTicket.GetProperty("title").GetString()));
        Assert.Equal("High", shownTicket.GetProperty("priority").GetString());
    }

    [Fact]
    public async Task Staff_and_anonymous_callers_are_turned_away()
    {
        var ticket = await factory.SeedTicketAsync(_staff, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium);
        var id = await AddAsync(ticket, EscalationKind.AtRisk, ClockKind.FirstResponse, _tom, DateTimeOffset.UtcNow);

        Assert.Equal(HttpStatusCode.Forbidden, (await _staff.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _staff.PostAsync($"{Url}/{id}/acknowledge", null)).StatusCode);

        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"{Url}/{id}/acknowledge", null)).StatusCode);
    }

    private async Task<long> AddAsync(
        int ticketId, EscalationKind kind, ClockKind clock, Guid? notified, DateTimeOffset occurredAt,
        DateTimeOffset? acknowledgedAt = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var escalation = new Escalation
        {
            TicketId = ticketId,
            Kind = kind,
            ClockKind = clock,
            OccurredAt = occurredAt,
            NotifiedUserId = notified,
            AcknowledgedAt = acknowledgedAt,
        };
        db.Escalations.Add(escalation);
        await db.SaveChangesAsync();
        return escalation.Id;
    }
}
