using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Mail;
using Ticketline.Api.Sla;

namespace Ticketline.Api.Tests.Contracts;

/// <summary>
/// Keeps contracts/*.json, real responses from the API, in step with the API. The frontend type-checks and renders
/// the same files (frontend/src/test/contracts.test.tsx), so a field renamed, moved or retyped on one side fails a
/// test instead of a screen.
/// <para>
/// Normally this checks every response's structure against its sample. When an API change is intended, run the
/// backend tests with UPDATE_CONTRACTS=1 to rewrite the samples, then fix whatever the frontend's checks report.
/// </para>
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ContractSampleTests(PostgresApiFactory factory)
{
    // Wednesday 13 January 2027, 09:12 in London (GMT, so the same in UTC): a normal working morning.
    private static readonly DateTimeOffset Start = new(2027, 1, 13, 9, 12, 0, TimeSpan.Zero);

    private static readonly string[] People =
        [TestUsers.Staff, TestUsers.Agent, TestUsers.Admin];

    [Fact]
    public async Task Api_responses_match_the_committed_contract_samples()
    {
        var samples = await CaptureAsync();
        var folder = ContractFiles.Directory();

        if (ContractFiles.Updating)
        {
            folder.Create();
            foreach (var stale in folder.GetFiles("*.json").Where(f => !samples.ContainsKey(Path.GetFileNameWithoutExtension(f.Name))))
            {
                stale.Delete();
            }

            foreach (var (name, json) in samples)
            {
                await File.WriteAllTextAsync(Path.Combine(folder.FullName, $"{name}.json"), ContractFiles.Serialize(json));
            }

            return;
        }

        var problems = new List<string>();
        foreach (var (name, live) in samples)
        {
            var file = new FileInfo(Path.Combine(folder.FullName, $"{name}.json"));
            if (!file.Exists)
            {
                problems.Add($"contracts/{name}.json is missing.");
                continue;
            }

            var sample = JsonNode.Parse(await File.ReadAllTextAsync(file.FullName));
            problems.AddRange(ContractShape.Compare(sample, live).Select(p => $"contracts/{name}.json {p}"));
        }

        if (folder.Exists)
        {
            problems.AddRange(folder.GetFiles("*.json")
                .Where(f => !samples.ContainsKey(Path.GetFileNameWithoutExtension(f.Name)))
                .Select(f => $"contracts/{f.Name} isn't produced by this test any more."));
        }

        Assert.True(problems.Count == 0,
            "The API's responses no longer match the contract samples:\n  " + string.Join("\n  ", problems) +
            "\nIf the change is intended, run the backend tests with UPDATE_CONTRACTS=1 to rewrite contracts/, " +
            "then update frontend/src/api/types.ts until the frontend's contract tests pass.");
    }

    /// <summary>
    /// Plays a short, realistic morning on a fresh database (so IDs come out the same every time) with the clock
    /// stopped, then fetches every response shape the frontend reads.
    /// </summary>
    private async Task<SortedDictionary<string, JsonNode>> CaptureAsync()
    {
        await using var database = await ScratchDatabase.CreateAsync(factory);
        await using var app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Ticketline"] = database.ConnectionString,

                // Mail on (sender off), so the morning's changes queue real notification emails for the status sample.
                ["Mail:Enabled"] = "true",
                ["Mail:From"] = "Ticketline <support@ticketline.test>",
                ["Mail:Domain"] = "ticketline.test",
                ["Mail:ReplyTokenKey"] = "contract-samples-reply-token-key-0123456789",
                ["Mail:Smtp:Host"] = "smtp.ticketline.test",
                ["Mail:Smtp:Port"] = "587",
                ["App:PublicBaseUrl"] = "https://helpdesk.ticketline.test",
            })));

        try
        {
            factory.Clock.Set(Start);
            using var priya = await app.SignInAsync(TestUsers.Staff);
            using var tom = await app.SignInAsync(TestUsers.Agent);
            var tomId = await app.UserIdAsync(TestUsers.Agent);

            // 09:12–09:17: Priya raises three tickets; each is routed to the Service Desk and handed out in turn.
            var password = await RaiseAsync(priya, "Software", "Outlook keeps asking for my password",
                "Since this morning Outlook asks for my password every few minutes, even after I type it in.",
                "High", device: "LT-0423", location: "Leeds office, 2nd floor");
            factory.Clock.Advance(TimeSpan.FromMinutes(3));
            var mailbox = await RaiseAsync(priya, "Email", "Shared finance mailbox missing from Outlook",
                "The finance@ shared mailbox disappeared from my folder list overnight.", "Medium");
            factory.Clock.Advance(TimeSpan.FromMinutes(2));
            var access = await RaiseAsync(priya, "Accounts & access", "New starter needs the finance share",
                "Grace Wilson starts on Monday and needs access to the Finance shared drive.", "Low");

            // 09:52: Tom takes the password ticket, replies to Priya (first response met) and notes what he did.
            factory.Clock.Set(Start.AddMinutes(40));
            await StartWorkAsync(tom, password, tomId);
            await CommentAsync(tom, password, "Thanks Priya. I've cleared a stale sign-in token on your laptop. Could you restart Outlook and let me know if it still asks?", isInternal: false);
            await CommentAsync(tom, password, "Credential Manager held an expired token for the old tenant. Removed it remotely.", isInternal: true);

            // 10:05: Priya answers, then posts on the wrong ticket and takes it back.
            factory.Clock.Set(Start.AddMinutes(53));
            await CommentAsync(priya, password, "That's fixed it on the laptop, thanks. My phone still asks now and then.", isInternal: false);
            var mistake = await CommentAsync(priya, password, "Sorry, meant to put this on the mailbox ticket.", isInternal: false);
            await SendAsync(priya, HttpMethod.Delete, $"/api/tickets/{password}/comments/{mistake["id"]}", null, HttpStatusCode.NoContent);

            // 10:10: Tom needs the new starter's manager to approve access, so that ticket waits on Priya.
            factory.Clock.Set(Start.AddMinutes(58));
            await StartWorkAsync(tom, access, tomId);
            await CommentAsync(tom, access, "Happy to set this up. Could Grace's line manager reply here to approve access to the Finance share?", isInternal: false);
            await MoveAsync(tom, access, "Pending");

            // Nobody picks up the mailbox ticket: the sweep flags it at risk, then breached the next morning.
            var due = DateTimeOffset.Parse((await GetAsync(tom, $"/api/tickets/{mailbox}"))["sla"]!["firstResponse"]!["dueAt"]!.GetValue<string>());
            await SweepAsync(app, due.AddMinutes(-2), mailbox);
            await SweepAsync(app, due.AddMinutes(3), mailbox);

            // Next morning (fresh sessions: yesterday's have expired), Alex, the Service Desk lead, has seen the
            // at-risk warning.
            factory.Clock.Set(due.AddMinutes(10));
            using var alex = await app.SignInAsync(TestUsers.Admin);
            var warnings = (await GetAsync(alex, "/api/escalations")).AsArray();
            var atRisk = warnings.Single(e => e!["kind"]!.GetValue<string>() == "AtRisk")!;
            await SendAsync(alex, HttpMethod.Post, $"/api/escalations/{atRisk["id"]}/acknowledge", null, HttpStatusCode.OK);

            // One email went out overnight and one is failing, so the admin status has a success and a failure to show.
            await MarkOutboxHistoryAsync(app, sentAt: due.AddMinutes(-30), failedAt: due.AddMinutes(5));

            factory.Clock.Set(due.AddMinutes(15));
            using var tomToday = await app.SignInAsync(TestUsers.Agent);
            using var priyaToday = await app.SignInAsync(TestUsers.Staff);
            var captured = new SortedDictionary<string, JsonNode>
            {
                ["auth-me-agent"] = await GetAsync(tomToday, "/api/auth/me"),
                ["auth-me-staff"] = await GetAsync(priyaToday, "/api/auth/me"),
                ["auth-me-admin"] = await GetAsync(alex, "/api/auth/me"),
                ["categories"] = await GetAsync(tomToday, "/api/categories"),
                ["agents"] = await GetAsync(tomToday, "/api/agents"),
                ["tickets-agent"] = await GetAsync(tomToday, "/api/tickets?status=New&status=Open&status=Pending&sort=due"),
                ["tickets-staff"] = await GetAsync(priyaToday, "/api/tickets"),
                ["ticket-agent"] = await GetAsync(tomToday, $"/api/tickets/{password}"),
                ["ticket-staff"] = await GetAsync(priyaToday, $"/api/tickets/{password}"),
                ["comments"] = await GetAsync(tomToday, $"/api/tickets/{password}/comments"),
                ["teams"] = await GetAsync(alex, "/api/teams"),
                ["escalations"] = await GetAsync(alex, "/api/escalations"),
                ["sla-policies"] = await GetAsync(alex, "/api/sla/policies"),
                ["calendars"] = await GetAsync(alex, "/api/calendars"),
                ["holidays"] = await GetAsync(alex, $"/api/calendars/{CalendarIds.UkEnglandAndWales}/holidays?from=2027-01-14&to=2027-12-31"),
                ["admin-mail-status"] = await GetAsync(alex, "/api/admin/mail/status"),
                ["problem-validation"] = await SendAsync(priyaToday, HttpMethod.Post, "/api/tickets",
                    new { title = "", description = "", categoryId = 999, urgency = "Medium" }, HttpStatusCode.BadRequest),
            };

            var knownIds = new Dictionary<Guid, string>();
            foreach (var email in People)
            {
                knownIds[await app.UserIdAsync(email)] = email;
            }

            var normaliser = new ContractFiles.Normaliser(knownIds);
            return new SortedDictionary<string, JsonNode>(captured.ToDictionary(p => p.Key, p => normaliser.Apply(p.Value)));
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    private static async Task<int> RaiseAsync(
        HttpClient staff, string category, string title, string description, string urgency,
        string? device = null, string? location = null)
    {
        var categories = (await GetAsync(staff, "/api/categories")).AsArray();
        var categoryId = categories.Single(c => c!["name"]!.GetValue<string>() == category)!["id"]!.GetValue<int>();
        var ticket = await SendAsync(staff, HttpMethod.Post, "/api/tickets",
            new { title, description, categoryId, urgency, affectedDevice = device, location }, HttpStatusCode.Created);
        return ticket["id"]!.GetValue<int>();
    }

    /// <summary>Takes the ticket (whoever round-robin gave it to) and moves it to Open.</summary>
    private static async Task StartWorkAsync(HttpClient agent, int ticketId, Guid agentId)
    {
        var ticket = await GetAsync(agent, $"/api/tickets/{ticketId}");
        if (ticket["assignee"]?["id"]?.GetValue<string>() != agentId.ToString())
        {
            await SendAsync(agent, HttpMethod.Post, $"/api/tickets/{ticketId}/assign",
                new { version = ticket["version"]!.GetValue<uint>(), assigneeId = agentId }, HttpStatusCode.OK);
        }

        await MoveAsync(agent, ticketId, "Open");
    }

    private static async Task MoveAsync(HttpClient agent, int ticketId, string status)
    {
        var ticket = await GetAsync(agent, $"/api/tickets/{ticketId}");
        await SendAsync(agent, HttpMethod.Post, $"/api/tickets/{ticketId}/status",
            new { version = ticket["version"]!.GetValue<uint>(), status }, HttpStatusCode.OK);
    }

    private static Task<JsonNode> CommentAsync(HttpClient client, int ticketId, string body, bool isInternal) =>
        SendAsync(client, HttpMethod.Post, $"/api/tickets/{ticketId}/comments", new { body, isInternal }, HttpStatusCode.Created);

    private static async Task MarkOutboxHistoryAsync(WebApplicationFactory<Program> app, DateTimeOffset sentAt, DateTimeOffset failedAt)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var ids = await db.OutboundEmails.OrderBy(e => e.Id).Select(e => e.Id).Take(2).ToListAsync();
        Assert.Equal(2, ids.Count);
        await db.OutboundEmails.Where(e => e.Id == ids[0]).ExecuteUpdateAsync(set => set
            .SetProperty(e => e.Status, OutboundEmailStatus.Sent)
            .SetProperty(e => e.Attempts, 1)
            .SetProperty(e => e.SentAt, sentAt));
        await db.OutboundEmails.Where(e => e.Id == ids[1]).ExecuteUpdateAsync(set => set
            .SetProperty(e => e.Attempts, 1)
            .SetProperty(e => e.NextAttemptAt, failedAt.AddMinutes(1))
            .SetProperty(e => e.LastError, "451 4.3.0 Temporary local problem, please try again later")
            .SetProperty(e => e.LastFailedAt, failedAt));
    }

    private async Task SweepAsync(WebApplicationFactory<Program> app, DateTimeOffset now, int ticketId)
    {
        factory.Clock.Set(now);
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SlaSweep>().RunOnceAsync(now, CancellationToken.None, [ticketId]);
    }

    private static async Task<JsonNode> GetAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {url} returned {(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<JsonNode> SendAsync(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: TestJson.Options);
        }

        var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{method} {url} returned {(int)response.StatusCode}, expected {(int)expected}: {text}");
        return text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!;
    }
}
