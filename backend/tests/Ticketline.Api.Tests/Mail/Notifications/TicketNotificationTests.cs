using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Ticketline.Api.Auth;
using Ticketline.Api.Mail;
using Ticketline.Api.Mail.Inbound;
using Ticketline.Api.Mail.Notifications;
using Ticketline.Api.Sla;
using Ticketline.Api.Teams;
using Ticketline.Api.Tests.Sla;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;
using Kinds = Ticketline.Api.Mail.Notifications.TicketNotifications.Kinds;

namespace Ticketline.Api.Tests.Mail.Notifications;

/// <summary>Which ticket events queue which emails, to whom, and with what in them.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TicketNotificationTests(PostgresApiFactory factory) : IAsyncLifetime
{
    private WebApplicationFactory<Program> _app = null!;
    private HttpClient _priya = null!;
    private HttpClient _tom = null!;
    private HttpClient _alex = null!;
    private Guid _priyaId;
    private Guid _tomId;
    private Guid _alexId;

    public async Task InitializeAsync()
    {
        _app = MailEnabledApp.For(factory);
        _priya = await _app.SignInAsync(TestUsers.Staff);
        _tom = await _app.SignInAsync(TestUsers.Agent);
        _alex = await _app.SignInAsync(TestUsers.Admin);
        _priyaId = await _app.UserIdAsync(TestUsers.Staff);
        _tomId = await _app.UserIdAsync(TestUsers.Agent);
        _alexId = await _app.UserIdAsync(TestUsers.Admin);
    }

    public async Task DisposeAsync()
    {
        _priya.Dispose();
        _tom.Dispose();
        _alex.Dispose();
        await _app.ClearEmailsAsync();
    }

    [Fact]
    public async Task Raising_your_own_ticket_sends_you_nothing_but_tells_the_agent_round_robin_picked()
    {
        var ticket = await _priya.RaiseAsync($"Monitor flickers {TicketTestHelpers.Token()}");

        var emails = await _app.EmailsAsync(ticket.Id);

        Assert.DoesNotContain(emails, e => e.Kind == Kinds.Received);
        if (ticket.Assignee is { } assignee)
        {
            var assigned = Assert.Single(emails, e => e.Kind == Kinds.Assigned);
            Assert.Equal(assignee.Id, assigned.RecipientUserId);
            Assert.Contains($"TL-{ticket.Id} has been assigned to you automatically.", assigned.TextBody);
        }
    }

    [Fact]
    public async Task A_ticket_logged_for_someone_else_tells_them_it_was_received()
    {
        var title = $"Phone call: VPN drops {TicketTestHelpers.Token()}";
        var response = await _tom.PostJsonAsync("/api/tickets", new CreateTicketRequest(
            title, "Called in: the VPN drops every few minutes.", await _tom.CategoryIdAsync("Software"), Urgency.High,
            RequesterId: _priyaId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ticket = await response.ReadJsonAsync<TicketDetail>();

        var received = Assert.Single(await _app.EmailsAsync(ticket.Id), e => e.Kind == Kinds.Received);

        Assert.Equal((TestUsers.Staff, _priyaId), (received.RecipientAddress, received.RecipientUserId));
        Assert.Equal($"[TL-{ticket.Id}] {title}", received.Subject);
        Assert.StartsWith("Hi Priya,\n\nWe've received your request and logged it as TL-", received.TextBody);
        Assert.Contains($"Request: {title}\nPriority: {ticket.Priority.Label()}", received.TextBody);
        Assert.Contains($"{MailEnabledApp.PublicBaseUrl}/tickets/{ticket.Id}", received.TextBody);
        Assert.EndsWith("Ticketline IT support", received.TextBody);
        Assert.True(received.CanMerge);
    }

    [Fact]
    public async Task Assigning_someone_tells_them_who_did_it_but_taking_a_ticket_yourself_sends_nothing()
    {
        var ticket = await RaiseUnassignedAsync();
        var queuedByRaising = (await _app.EmailsAsync(ticket.Id)).Select(e => e.Id).DefaultIfEmpty().Max();

        var assigned = await AssignAsync(_alex, ticket, _tomId);
        var unchanged = await AssignAsync(_tom, assigned, _tomId); // no change: nothing new
        var unassigned = await AssignAsync(_alex, unchanged, null);
        var mine = await AssignAsync(_alex, unassigned, _alexId); // Alex takes it himself

        var emails = (await _app.EmailsAsync(ticket.Id)).Where(e => e.Kind == Kinds.Assigned && e.Id > queuedByRaising).ToList();
        var toTom = Assert.Single(emails);
        Assert.Equal(TestUsers.Agent, toTom.RecipientAddress);
        Assert.StartsWith($"Hi Tom,\n\nTL-{ticket.Id} has been assigned to you by Alex Morgan.", toTom.TextBody);
        Assert.Contains("Requester: Priya Shah", toTom.TextBody);
        Assert.Contains("It stopped working this morning.", toTom.TextBody);
        Assert.Equal(_alexId, mine.Assignee!.Id);
    }

    [Fact]
    public async Task A_public_reply_from_IT_goes_to_the_requester_and_an_internal_note_goes_nowhere()
    {
        var ticket = await AssignAsync(_alex, await RaiseUnassignedAsync(), _tomId);

        await CommentAsync(_tom, ticket.Id, "Checked the logs: the dock firmware is out of date.", isInternal: true);
        await CommentAsync(_tom, ticket.Id, "Could you try the laptop without the dock for a day?");

        var reply = Assert.Single(await _app.EmailsAsync(ticket.Id), e => e.Kind == Kinds.AgentReplied);
        Assert.Equal(TestUsers.Staff, reply.RecipientAddress);
        Assert.Equal(
            $"Hi Priya,\n\nTom Reid replied to TL-{ticket.Id}:\n\nCould you try the laptop without the dock for a day?\n\n"
            + $"Reply to this email to answer, or see the whole conversation here:\n{MailEnabledApp.PublicBaseUrl}/tickets/{ticket.Id}\n\n"
            + "Ticketline IT support",
            reply.TextBody);
        Assert.DoesNotContain(await _app.EmailsAsync(ticket.Id), e => e.TextBody.Contains("dock firmware"));
    }

    [Fact]
    public async Task A_reply_from_the_requester_goes_to_the_assignee_or_while_nobody_has_it_to_the_team_lead()
    {
        var ticket = await RaiseUnassignedAsync();

        await CommentAsync(_priya, ticket.Id, "It's happening on my second screen too.");
        await AssignAsync(_alex, await TicketAsync(ticket.Id), _tomId);
        await CommentAsync(_priya, ticket.Id, "And now the first one as well.");

        var replies = (await _app.EmailsAsync(ticket.Id)).Where(e => e.Kind == Kinds.RequesterReplied).ToList();
        Assert.Equal([TestUsers.Admin, TestUsers.Agent], replies.Select(r => r.RecipientAddress));
        Assert.StartsWith($"Hi Alex,\n\nPriya Shah replied on TL-{ticket.Id}, which isn't assigned to anyone yet:\n\nIt's happening on my second screen too.", replies[0].TextBody);
        Assert.StartsWith($"Hi Tom,\n\nPriya Shah replied on TL-{ticket.Id}:\n\nAnd now the first one as well.", replies[1].TextBody);
    }

    [Fact]
    public async Task Pending_and_Resolved_tell_the_requester_and_closing_tells_nobody()
    {
        var ticket = await AssignAsync(_alex, await RaiseUnassignedAsync(), _tomId);

        var pending = await _tom.MoveAsync(ticket, TicketStatus.Pending);
        var open = await _priya.CommentThenReloadAsync(_tom, pending.Id, "Here's the error message: 0x8007.");
        var resolved = await _tom.MoveAsync(open, TicketStatus.Resolved, "Updated the dock firmware to 1.4.2.");
        await _priya.MoveAsync(resolved, TicketStatus.Closed); // Priya confirms the fix

        var emails = (await _app.EmailsAsync(ticket.Id)).Where(e => e.RecipientAddress == TestUsers.Staff).ToList();
        Assert.Equal([Kinds.WaitingForYou, Kinds.Resolved], emails.Select(e => e.Kind));
        Assert.StartsWith($"Hi Priya,\n\nTom Reid needs a bit more information from you before they can carry on with TL-{ticket.Id}.", emails[0].TextBody);
        Assert.Contains("How it was resolved:\nUpdated the dock firmware to 1.4.2.", emails[1].TextBody);
        Assert.Contains("If it isn't fixed, you can reopen it within 7 days here:", emails[1].TextBody);
        Assert.DoesNotContain(await _app.EmailsAsync(ticket.Id), e => e.CreatedAt > emails[1].CreatedAt && e.RecipientAddress == TestUsers.Staff);
    }

    [Fact]
    public async Task Deactivated_accounts_are_never_emailed()
    {
        var (gone, _) = await _app.CreateUserAsync(Roles.Agent, "Former Agent");
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = (await users.FindByIdAsync(gone.ToString()))!;
            await users.SetLockoutEnabledAsync(user, true);
            await users.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
        }

        var ticket = await AssignAsync(_alex, await RaiseUnassignedAsync(), gone);

        Assert.DoesNotContain(await _app.EmailsAsync(ticket.Id), e => e.RecipientUserId == gone);
    }

    [Fact]
    public async Task A_change_that_is_refused_queues_no_email()
    {
        var ticket = await AssignAsync(_alex, await RaiseUnassignedAsync(), _tomId);
        var before = (await _app.EmailsAsync(ticket.Id)).Count;

        var stale = await _tom.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(ticket.Version + 1000, TicketStatus.Pending));

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(before, (await _app.EmailsAsync(ticket.Id)).Count);
    }

    [Fact]
    public async Task Every_email_about_a_ticket_threads_together_and_replies_find_their_way_back()
    {
        var ticket = await AssignAsync(_alex, await RaiseUnassignedAsync(), _tomId);
        await CommentAsync(_tom, ticket.Id, "On my way over now.");

        var emails = await _app.EmailsAsync(ticket.Id);
        var reply = Assert.Single(emails, e => e.Kind == Kinds.AgentReplied);
        var addresses = _app.Services.GetRequiredService<TicketMailAddresses>();
        Assert.All(emails, e => Assert.Equal(addresses.RootMessageId(ticket.Id), e.InReplyTo));
        Assert.All(emails, e => Assert.Equal(addresses.ReplyAddress(ticket.Id), e.ReplyTo));
        Assert.Matches($@"^support\+tl{ticket.Id}\.[a-z2-7]{{10}}@ticketline\.test$", reply.ReplyTo!);

        var options = _app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<MailOptions>>().Value;
        var sent = OutboundMessageBuilder.Build([reply], options, DateTimeOffset.UtcNow);
        Assert.Equal(ReplyTextExtractor.ReplyMarker, sent.TextBody!.ReplaceLineEndings("\n").Split('\n')[0]);
        Assert.Equal(reply.ReplyTo, sent.ReplyTo.Mailboxes.Single().Address);
        Assert.Equal([addresses.RootMessageId(ticket.Id)], sent.References);

        // Priya answers from her mail app: it threads under our email and goes to the ticket's reply address.
        var answer = new MimeMessage { Subject = "Re: " + sent.Subject, InReplyTo = sent.MessageId! };
        answer.From.Add(MailboxAddress.Parse(TestUsers.Staff));
        answer.To.Add(MailboxAddress.Parse(reply.ReplyTo!));
        answer.References.AddRange(sent.References);
        answer.References.Add(sent.MessageId!);
        answer.Body = new TextPart("plain") { Text = "Thanks, see you soon.\n\n> " + ReplyTextExtractor.ReplyMarker };
        var parsed = InboundEmailParser.Parse(answer);
        var key = System.Text.Encoding.UTF8.GetBytes(MailEnabledApp.ReplyTokenKey);

        var candidates = ThreadMatcher.FindCandidates(parsed, MailEnabledApp.Domain, id => ReplyToken.Compute(key, id));

        Assert.NotEmpty(candidates);
        Assert.All(candidates, c => Assert.Equal(ticket.Id, c.TicketId));
        Assert.Contains(candidates, c => c.Reason == ThreadMatchReason.MessageReference);
        Assert.Contains(candidates, c => c.Reason == ThreadMatchReason.ReplyToken);
    }

    [Fact]
    public async Task SLA_escalations_email_the_team_lead_straight_away_once_each()
    {
        var since = new DateTimeOffset(2027, 3, 8, 9, 0, 0, TimeSpan.Zero);
        var id = await factory.SeedTicketAsync(_priya, TeamIds.ServiceDesk, Impact.Medium, Urgency.Medium,
            SlaTestData.Running(ClockKind.FirstResponse, 240, since));

        await SweepAsync(since.AddMinutes(200), id); // at risk (75% of 240 is 180)
        await SweepAsync(since.AddMinutes(250), id); // breached at 13:00 UTC, which is 13:00 in London in March
        await SweepAsync(since.AddMinutes(260), id); // nothing new

        var title = (await factory.TicketAsync(id)).Title;
        var leadEmails = (await _app.EmailsAsync(id)).Where(e => e.Kind is Kinds.SlaAtRisk or Kinds.SlaBreached).ToList();
        Assert.Equal([Kinds.SlaAtRisk, Kinds.SlaBreached], leadEmails.Select(e => e.Kind));
        Assert.All(leadEmails, e => Assert.Equal((TestUsers.Admin, false), (e.RecipientAddress, e.CanMerge)));
        Assert.All(leadEmails, e => Assert.Equal(e.CreatedAt, e.NotBefore));

        Assert.Equal($"[TL-{id}] SLA at risk: {title}", leadEmails[0].Subject);
        Assert.StartsWith($"Hi Alex,\n\nTL-{id} is at risk of missing its first-response target, due Mon 8 Mar, 13:00.", leadEmails[0].TextBody);
        Assert.Equal($"[TL-{id}] SLA breached: {title}", leadEmails[1].Subject);
        Assert.StartsWith(
            $"Hi Alex,\n\nTL-{id} has missed its first-response target, which was due Mon 8 Mar, 13:00.\n"
            + "Its priority has been raised from P3 Medium to P2 High.",
            leadEmails[1].TextBody);
    }

    [Fact]
    public async Task Admins_can_see_whether_email_is_working()
    {
        await RaiseUnassignedAsync(); // at least one email waiting

        var status = await _alex.GetJsonAsync<MailStatusResponse>("/api/admin/mail/status");

        Assert.True(status.Enabled);
        Assert.Equal(("127.0.0.1", 2525, MailEnabledApp.From), (status.SmtpHost, status.SmtpPort, status.From));
        Assert.True(status.Outbox.Pending > 0);
        Assert.NotNull(status.OldestPendingAgeSeconds);
        Assert.Equal(HttpStatusCode.Forbidden, (await _tom.GetAsync("/api/admin/mail/status")).StatusCode);
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    /// <summary>Raised by Priya, then unassigned by Alex, so each test decides who has it.</summary>
    private async Task<TicketDetail> RaiseUnassignedAsync()
    {
        var raised = await _priya.RaiseAsync($"Docking station {TicketTestHelpers.Token()}", description: "It stopped working this morning.");
        var onServiceDesk = await _alex.PatchJsonAsync($"/api/tickets/{raised.Id}", new UpdateTicketRequest(raised.Version, TeamId: TeamIds.ServiceDesk));
        Assert.Equal(HttpStatusCode.OK, onServiceDesk.StatusCode);
        var ticket = await onServiceDesk.ReadJsonAsync<TicketDetail>();
        return ticket.Assignee is null ? ticket : await AssignAsync(_alex, ticket, null);
    }

    private static async Task<TicketDetail> AssignAsync(HttpClient client, TicketDetail ticket, Guid? assigneeId)
    {
        var response = await client.PostJsonAsync($"/api/tickets/{ticket.Id}/assign", new AssignTicketRequest(ticket.Version, assigneeId));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync<TicketDetail>();
    }

    private static async Task CommentAsync(HttpClient client, int ticketId, string body, bool isInternal = false)
    {
        var response = await client.PostJsonAsync($"/api/tickets/{ticketId}/comments", new CreateCommentRequest(body, isInternal));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private Task<TicketDetail> TicketAsync(int id) => _alex.GetJsonAsync<TicketDetail>($"/api/tickets/{id}");

    private async Task SweepAsync(DateTimeOffset now, int ticketId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SlaSweep>().RunOnceAsync(now, CancellationToken.None, [ticketId]);
    }
}

file static class CommentThen
{
    /// <summary>The requester replies (which reopens a Pending ticket), then the agent reloads it for its new version.</summary>
    public static async Task<TicketDetail> CommentThenReloadAsync(this HttpClient requester, HttpClient agent, int ticketId, string body)
    {
        var response = await requester.PostJsonAsync($"/api/tickets/{ticketId}/comments", new CreateCommentRequest(body));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticketId}");
    }
}
