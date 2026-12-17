using System.Globalization;
using Ticketline.Api.Sla;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Mail.Notifications;

/// <summary>A rendered email: subject and plain-text body. The reply marker is added above the body when it's sent.</summary>
public sealed record EmailContent(string Subject, string Body);

/// <summary>What every ticket email needs to say which ticket it's about and where to find it.</summary>
public sealed record TicketFacts(int Id, string Title, Priority Priority, string Url)
{
    public string Reference => TicketReference.For(Id);
}

/// <summary>
/// The notification emails, as plain text. Plain C# rather than a template engine: nothing to configure, nothing to
/// inject into, and each one is covered by a test of its exact wording. User content goes in as text and is never
/// interpreted; the subject is cleaned to one line when it's queued.
/// </summary>
public static class NotificationTemplates
{
    public const string SignOff = "Ticketline IT support";

    /// <summary>The longest stretch of a ticket's description quoted in an email to an agent.</summary>
    public const int DescriptionExcerptLength = 500;

    /// <summary><c>[TL-1013] Printer jams on floor 2</c>: the tag keeps replies on the ticket and mail apps threading.</summary>
    public static string Subject(TicketFacts ticket) => $"[{ticket.Reference}] {ticket.Title}";

    /// <summary>To the requester when a ticket is logged for them by someone else (or, later, by email).</summary>
    public static EmailContent Received(string requesterName, TicketFacts ticket, string? assigneeName) => new(
        Subject(ticket),
        Lines([
            Greeting(requesterName),
            "",
            $"We've received your request and logged it as {ticket.Reference}. "
                + (assigneeName is null ? "The IT team will pick it up shortly." : $"{assigneeName} is looking after it."),
            "",
            $"Request: {ticket.Title}",
            $"Priority: {ticket.Priority.Label()}",
            "",
            "To add anything, reply to this email. You can also follow it here:",
            ticket.Url,
            "",
            SignOff]));

    /// <summary>To the requester when someone in IT replies where they can see it. The reply is the email.</summary>
    public static EmailContent AgentReplied(string requesterName, string agentName, TicketFacts ticket, string reply) => new(
        Subject(ticket),
        Lines([
            Greeting(requesterName),
            "",
            $"{agentName} replied to {ticket.Reference}:",
            "",
            reply.Trim(),
            "",
            "Reply to this email to answer, or see the whole conversation here:",
            ticket.Url,
            "",
            SignOff]));

    /// <summary>To the requester when their ticket is set to Pending: IT is waiting for them.</summary>
    public static EmailContent WaitingForYou(string requesterName, string agentName, TicketFacts ticket) => new(
        Subject(ticket),
        Lines([
            Greeting(requesterName),
            "",
            $"{agentName} needs a bit more information from you before they can carry on with {ticket.Reference}.",
            "Please reply to this email with the details, and we'll pick it up again as soon as you do.",
            "",
            ticket.Url,
            "",
            SignOff]));

    /// <summary>To the requester when their ticket is resolved, with how it was fixed.</summary>
    public static EmailContent Resolved(string requesterName, string agentName, TicketFacts ticket, string? resolution, TimeSpan reopenWithin) => new(
        Subject(ticket),
        Lines([
            Greeting(requesterName),
            "",
            $"{agentName} has marked {ticket.Reference} as resolved.",
            "",
            .. (string.IsNullOrWhiteSpace(resolution) ? Array.Empty<string>() : ["How it was resolved:", resolution.Trim(), ""]),
            $"If it isn't fixed, you can reopen it within {Days(reopenWithin)} here:",
            ticket.Url,
            "Otherwise it will close automatically.",
            "",
            SignOff]));

    /// <summary>To an agent when a ticket is assigned to them, by someone else or by round-robin.</summary>
    /// <param name="assignedBy">Who assigned it; null when round-robin did.</param>
    public static EmailContent Assigned(
        string agentName, TicketFacts ticket, string requesterName, string? teamName, string? assignedBy, string description) => new(
        Subject(ticket),
        Lines([
            Greeting(agentName),
            "",
            $"{ticket.Reference} has been assigned to you" + (assignedBy is null ? " automatically." : $" by {assignedBy}."),
            "",
            $"Request: {ticket.Title}",
            $"Requester: {requesterName}",
            $"Priority: {ticket.Priority.Label()}",
            .. (teamName is null ? Array.Empty<string>() : [$"Team: {teamName}"]),
            "",
            Excerpt(description),
            "",
            "Open it here:",
            ticket.Url,
            "",
            SignOff]));

    /// <summary>To the assigned agent (or, while nobody is, the team lead) when the requester replies.</summary>
    public static EmailContent RequesterReplied(string recipientName, string requesterName, TicketFacts ticket, string reply, bool unassigned) => new(
        Subject(ticket),
        Lines([
            Greeting(recipientName),
            "",
            $"{requesterName} replied on {ticket.Reference}" + (unassigned ? ", which isn't assigned to anyone yet:" : ":"),
            "",
            reply.Trim(),
            "",
            "Open it here:",
            ticket.Url,
            "",
            SignOff]));

    /// <summary>To the team lead when one of the ticket's SLA timers is at risk or has been missed.</summary>
    /// <param name="dueAt">The timer's due time; for a breach, when it was missed.</param>
    /// <param name="zone">The team's time zone, for showing <paramref name="dueAt"/>.</param>
    /// <param name="priorityBefore">For a breach: the priority before it was raised.</param>
    public static EmailContent Escalation(
        string leadName,
        TicketFacts ticket,
        EscalationKind kind,
        ClockKind clock,
        DateTimeOffset? dueAt,
        TimeZoneInfo zone,
        Priority? priorityBefore)
    {
        var target = clock == ClockKind.FirstResponse ? "first-response" : "resolution";
        var when = dueAt is { } due ? FormatLocal(due, zone) : null;

        string what;
        string[] priority = [];
        if (kind == EscalationKind.Breached)
        {
            what = $"{ticket.Reference} has missed its {target} target" + (when is null ? "." : $", which was due {when}.");
            if (priorityBefore is { } before)
            {
                priority = before == ticket.Priority
                    ? [$"It's already {ticket.Priority.Label()}, so its priority stays the same."]
                    : [$"Its priority has been raised from {before.Label()} to {ticket.Priority.Label()}."];
            }
        }
        else
        {
            what = $"{ticket.Reference} is at risk of missing its {target} target" + (when is null ? "." : $", due {when}.");
        }

        var label = kind == EscalationKind.Breached ? "SLA breached" : "SLA at risk";
        return new EmailContent(
            $"[{ticket.Reference}] {label}: {ticket.Title}",
            Lines([
                Greeting(leadName),
                "",
                what,
                .. priority,
                "",
                $"Request: {ticket.Title}",
                "",
                "Open it here:",
                ticket.Url,
                "",
                SignOff]));
    }

    /// <summary>"Thu 17 Dec, 14:00" in <paramref name="zone"/>, the way the app shows due times.</summary>
    public static string FormatLocal(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"Hi Priya," from "Priya Shah".</summary>
    private static string Greeting(string displayName)
    {
        var first = displayName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrEmpty(first) ? "Hello," : $"Hi {first},";
    }

    private static string Excerpt(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= DescriptionExcerptLength ? trimmed : trimmed[..DescriptionExcerptLength].TrimEnd() + "…";
    }

    private static string Days(TimeSpan span) => span.TotalDays == 1 ? "1 day" : $"{span.TotalDays:0} days";

    private static string Lines(IEnumerable<string> lines) => string.Join('\n', lines);
}
