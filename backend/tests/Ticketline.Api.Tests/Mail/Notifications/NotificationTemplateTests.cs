using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Ticketline.Api.Mail;
using Ticketline.Api.Mail.Inbound;
using Ticketline.Api.Mail.Notifications;
using Ticketline.Api.Sla;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests.Mail.Notifications;

/// <summary>The exact wording of every notification email, so a change to one is a deliberate, reviewed change.</summary>
public sealed class NotificationTemplateTests
{
    private static readonly TicketFacts Ticket = new(1013, "Payroll system won't load", Priority.Critical, "https://helpdesk.test/tickets/1013");
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    [Fact]
    public void Received()
    {
        var email = NotificationTemplates.Received("Priya Shah", Ticket, assigneeName: "Tom Reid");

        Assert.Equal("[TL-1013] Payroll system won't load", email.Subject);
        Assert.Equal("""
            Hi Priya,

            We've received your request and logged it as TL-1013. Tom Reid is looking after it.

            Request: Payroll system won't load
            Priority: P1 Critical

            To add anything, reply to this email. You can also follow it here:
            https://helpdesk.test/tickets/1013

            Ticketline IT support
            """, email.Body);
        Assert.Contains("The IT team will pick it up shortly.", NotificationTemplates.Received("Priya Shah", Ticket, null).Body);
    }

    [Fact]
    public void Agent_replied()
    {
        var email = NotificationTemplates.AgentReplied("Priya Shah", "Tom Reid", Ticket, "  Could you restart the app?\n");

        Assert.Equal("""
            Hi Priya,

            Tom Reid replied to TL-1013:

            Could you restart the app?

            Reply to this email to answer, or see the whole conversation here:
            https://helpdesk.test/tickets/1013

            Ticketline IT support
            """, email.Body);
    }

    [Fact]
    public void Waiting_for_you()
    {
        Assert.Equal("""
            Hi Priya,

            Tom Reid needs a bit more information from you before they can carry on with TL-1013.
            Please reply to this email with the details, and we'll pick it up again as soon as you do.

            https://helpdesk.test/tickets/1013

            Ticketline IT support
            """, NotificationTemplates.WaitingForYou("Priya Shah", "Tom Reid", Ticket).Body);
    }

    [Fact]
    public void Resolved_with_and_without_a_note()
    {
        Assert.Equal("""
            Hi Priya,

            Tom Reid has marked TL-1013 as resolved.

            How it was resolved:
            Cleared the payroll app's cache.

            If it isn't fixed, you can reopen it within 7 days here:
            https://helpdesk.test/tickets/1013
            Otherwise it will close automatically.

            Ticketline IT support
            """, NotificationTemplates.Resolved("Priya Shah", "Tom Reid", Ticket, "Cleared the payroll app's cache.", TimeSpan.FromDays(7)).Body);

        Assert.DoesNotContain("How it was resolved", NotificationTemplates.Resolved("Priya Shah", "Tom Reid", Ticket, null, TimeSpan.FromDays(7)).Body);
    }

    [Fact]
    public void Assigned_by_someone_and_automatically()
    {
        Assert.Equal("""
            Hi Tom,

            TL-1013 has been assigned to you by Alex Morgan.

            Request: Payroll system won't load
            Requester: Priya Shah
            Priority: P1 Critical
            Team: Service Desk

            Blank screen after signing in.

            Open it here:
            https://helpdesk.test/tickets/1013

            Ticketline IT support
            """, NotificationTemplates.Assigned("Tom Reid", Ticket, "Priya Shah", "Service Desk", "Alex Morgan", "Blank screen after signing in.").Body);

        var automatic = NotificationTemplates.Assigned("Tom Reid", Ticket, "Priya Shah", teamName: null, assignedBy: null, new string('x', 900)).Body;
        Assert.Contains("TL-1013 has been assigned to you automatically.", automatic);
        Assert.DoesNotContain("Team:", automatic);
        Assert.Contains(new string('x', NotificationTemplates.DescriptionExcerptLength) + "…", automatic);
        Assert.DoesNotContain(new string('x', NotificationTemplates.DescriptionExcerptLength + 1), automatic);
    }

    [Fact]
    public void Requester_replied()
    {
        Assert.Equal("""
            Hi Alex,

            Priya Shah replied on TL-1013, which isn't assigned to anyone yet:

            It's still blank.

            Open it here:
            https://helpdesk.test/tickets/1013

            Ticketline IT support
            """, NotificationTemplates.RequesterReplied("Alex Morgan", "Priya Shah", Ticket, "It's still blank.", unassigned: true).Body);
    }

    [Fact]
    public void Escalations_at_risk_and_breached()
    {
        var due = new DateTimeOffset(2027, 6, 17, 13, 0, 0, TimeSpan.Zero); // 14:00 in London (BST)

        var atRisk = NotificationTemplates.Escalation("Alex Morgan", Ticket with { Priority = Priority.Medium }, EscalationKind.AtRisk, ClockKind.Resolution, due, London, null);
        Assert.Equal("[TL-1013] SLA at risk: Payroll system won't load", atRisk.Subject);
        Assert.Equal("""
            Hi Alex,

            TL-1013 is at risk of missing its resolution target, due Thu 17 Jun, 14:00.

            Request: Payroll system won't load

            Open it here:
            https://helpdesk.test/tickets/1013

            Ticketline IT support
            """, atRisk.Body);

        var raised = NotificationTemplates.Escalation("Alex Morgan", Ticket with { Priority = Priority.High }, EscalationKind.Breached, ClockKind.FirstResponse, due, London, Priority.Medium);
        Assert.Equal("[TL-1013] SLA breached: Payroll system won't load", raised.Subject);
        Assert.StartsWith("""
            Hi Alex,

            TL-1013 has missed its first-response target, which was due Thu 17 Jun, 14:00.
            Its priority has been raised from P3 Medium to P2 High.
            """, raised.Body);

        var atTop = NotificationTemplates.Escalation("Alex Morgan", Ticket, EscalationKind.Breached, ClockKind.FirstResponse, due, London, Priority.Critical);
        Assert.Contains("It's already P1 Critical, so its priority stays the same.", atTop.Body);
    }

    [Theory]
    [InlineData("Priya Shah", "Hi Priya,")]
    [InlineData("  Tom  ", "Hi Tom,")]
    [InlineData("", "Hello,")]
    public void Greets_people_by_their_first_name(string name, string greeting) =>
        Assert.StartsWith(greeting + "\n", NotificationTemplates.WaitingForYou(name, "Tom Reid", Ticket).Body);

    [Fact]
    public void A_ticket_thread_has_one_root_id_and_its_own_reply_address()
    {
        var addresses = new TicketMailAddresses(Options.Create(Settings()));

        var root = addresses.RootMessageId(1013);

        Assert.Matches(@"^tl\.1013\.0\.[0-9a-f]{12}@ticketline\.test$", root);
        Assert.Equal(root, addresses.RootMessageId(1013));
        Assert.NotEqual(root, addresses.RootMessageId(1014));
        Assert.NotEqual(root, new TicketMailAddresses(Options.Create(Settings(key: "another-key-that-is-also-32-characters-long"))).RootMessageId(1013));

        var key = System.Text.Encoding.UTF8.GetBytes(Settings().ReplyTokenKey!);
        Assert.Equal($"support+tl1013.{ReplyToken.Compute(key, 1013)}@ticketline.test", addresses.ReplyAddress(1013));
        Assert.Null(new TicketMailAddresses(Options.Create(Settings(plusAddressing: false))).ReplyAddress(1013));
    }

    [Theory]
    [InlineData("false", null, true)]
    [InlineData("true", null, false)]
    [InlineData("true", "helpdesk.test", false)]
    [InlineData("true", "ftp://helpdesk.test", false)]
    [InlineData("true", "https://helpdesk.test/?x=1", false)]
    [InlineData("true", "https://helpdesk.test", true)]
    [InlineData("true", "http://localhost:8080/", true)]
    public void The_public_address_is_required_once_mail_is_on(string mailEnabled, string? url, bool valid)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Mail:Enabled"] = mailEnabled })
            .Build();

        var result = new AppOptionsValidator(configuration).Validate(null, new AppOptions { PublicBaseUrl = url });

        Assert.Equal(valid, result.Succeeded);
    }

    [Fact]
    public void Ticket_links_use_the_public_address() =>
        Assert.Equal("https://helpdesk.test/tickets/7", new AppOptions { PublicBaseUrl = "https://helpdesk.test/" }.TicketUrl(7));

    private static MailOptions Settings(string key = "template-tests-reply-token-key-0123456789", bool plusAddressing = true) => new()
    {
        Enabled = true,
        From = "Ticketline <support@ticketline.test>",
        Domain = "ticketline.test",
        ReplyTokenKey = key,
        PlusAddressing = plusAddressing,
    };
}
