using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ticketline.Api.Data;
using Ticketline.Api.Sla;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Mail.Notifications;

/// <summary>
/// Decides who gets an email about a ticket event and queues it through <see cref="INotificationOutbox"/> on the
/// caller's DbContext, so it's saved in the same transaction as the change. Call it after the change is applied and
/// before the transaction commits.
/// </summary>
/// <remarks>
/// Rules that apply to every email:
/// <list type="bullet">
/// <item>Nobody is emailed about a change they made themselves (so a requester raising a ticket on the web isn't told
/// they raised it, but someone whose ticket was logged for them by phone is).</item>
/// <item>The system user and deactivated accounts (locked out indefinitely, which is how an account is switched off)
/// are never emailed.</item>
/// <item>Nothing goes out about a Closed ticket. Internal notes never reach the requester.</item>
/// </list>
/// </remarks>
public sealed class TicketNotifications(
    TicketlineDbContext db,
    INotificationOutbox outbox,
    TicketMailAddresses addresses,
    ISlaCalendars calendars,
    IOptions<MailOptions> mail,
    IOptions<AppOptions> app,
    TimeProvider time)
{
    /// <summary>Email kinds, stored on each outbox row for reporting and merging rules.</summary>
    public static class Kinds
    {
        public const string Received = "ticket.received";
        public const string AgentReplied = "comment.agent";
        public const string WaitingForYou = "status.pending";
        public const string Resolved = "status.resolved";
        public const string Assigned = "ticket.assigned";
        public const string RequesterReplied = "comment.requester";
        public const string SlaAtRisk = "sla.at-risk";
        public const string SlaBreached = "sla.breached";
    }

    /// <summary>A lockout ending further away than this means the account has been switched off, not briefly locked after failed sign-ins.</summary>
    private static readonly TimeSpan Deactivated = TimeSpan.FromDays(365);

    /// <summary>Whether mail is switched on; callers can skip loading what an email would need when it isn't.</summary>
    public bool Enabled => mail.Value.Enabled;

    /// <summary>
    /// A new ticket: the requester hears it was received (unless they raised it themselves), and an agent round-robin
    /// picked hears it's theirs (unless they logged it).
    /// </summary>
    public async Task TicketCreatedAsync(Ticket ticket, Guid actorId, CancellationToken ct = default)
    {
        if (!Enabled)
        {
            return;
        }

        var assignee = await PersonAsync(ticket.AssigneeId, ct);
        if (await RecipientAsync(ticket.RequesterId, actorId, ct) is { } requester)
        {
            await QueueAsync(ticket, requester, Kinds.Received,
                NotificationTemplates.Received(requester.Name, Facts(ticket), assignee?.Name), canMerge: true, ct);
        }

        await AssignedAsync(ticket, previousAssigneeId: null, actorId, automatically: true, ct);
    }

    /// <summary>A ticket changed hands: the new assignee is told, unless they took it themselves.</summary>
    /// <param name="automatically">Round-robin did it, rather than <paramref name="actorId"/> choosing the person.</param>
    public async Task AssignedAsync(Ticket ticket, Guid? previousAssigneeId, Guid actorId, bool automatically = false, CancellationToken ct = default)
    {
        if (!Enabled || ticket.AssigneeId is null || ticket.AssigneeId == previousAssigneeId || ticket.Status == TicketStatus.Closed)
        {
            return;
        }

        if (await RecipientAsync(ticket.AssigneeId, actorId, ct) is not { } agent)
        {
            return;
        }

        var requester = await PersonAsync(ticket.RequesterId, ct);
        var team = ticket.TeamId is { } teamId
            ? await db.Teams.AsNoTracking().Where(t => t.Id == teamId).Select(t => t.Name).SingleOrDefaultAsync(ct)
            : null;
        var assignedBy = automatically ? null : (await PersonAsync(actorId, ct))?.Name;

        await QueueAsync(ticket, agent, Kinds.Assigned,
            NotificationTemplates.Assigned(agent.Name, Facts(ticket), requester?.Name ?? "Unknown", team, assignedBy, ticket.Description),
            canMerge: true, ct);
    }

    /// <summary>A comment was added: a public reply from IT goes to the requester; a reply from the requester goes to the assignee (or the team lead while nobody has it).</summary>
    public async Task CommentAddedAsync(Ticket ticket, TicketComment comment, bool fromSupport, CancellationToken ct = default)
    {
        if (!Enabled || comment.IsInternal || ticket.Status == TicketStatus.Closed)
        {
            return;
        }

        var author = await PersonAsync(comment.AuthorId, ct);
        if (fromSupport)
        {
            if (await RecipientAsync(ticket.RequesterId, comment.AuthorId, ct) is { } requester)
            {
                await QueueAsync(ticket, requester, Kinds.AgentReplied,
                    NotificationTemplates.AgentReplied(requester.Name, author?.Name ?? "IT support", Facts(ticket), comment.Body ?? ""),
                    canMerge: true, ct);
            }

            return;
        }

        var unassigned = ticket.AssigneeId is null;
        var recipientId = ticket.AssigneeId ?? await LeadIdAsync(ticket, ct);
        if (await RecipientAsync(recipientId, comment.AuthorId, ct) is { } recipient)
        {
            await QueueAsync(ticket, recipient, Kinds.RequesterReplied,
                NotificationTemplates.RequesterReplied(recipient.Name, author?.Name ?? "The requester", Facts(ticket), comment.Body ?? "", unassigned),
                canMerge: true, ct);
        }
    }

    /// <summary>
    /// A status change: Pending tells the requester IT is waiting for them; Resolved tells them how it was fixed.
    /// Nothing else is emailed (Closed would only be noise).
    /// </summary>
    public async Task StatusChangedAsync(Ticket ticket, TicketStatus previous, Guid actorId, CancellationToken ct = default)
    {
        if (!Enabled || ticket.Status == previous || ticket.Status is not (TicketStatus.Pending or TicketStatus.Resolved))
        {
            return;
        }

        if (await RecipientAsync(ticket.RequesterId, actorId, ct) is not { } requester)
        {
            return;
        }

        var agentName = (await PersonAsync(actorId, ct))?.Name ?? "IT support";
        var (kind, content) = ticket.Status == TicketStatus.Pending
            ? (Kinds.WaitingForYou, NotificationTemplates.WaitingForYou(requester.Name, agentName, Facts(ticket)))
            : (Kinds.Resolved, NotificationTemplates.Resolved(requester.Name, agentName, Facts(ticket), ticket.Resolution, TicketWorkflow.AutoCloseAfter));
        await QueueAsync(ticket, requester, kind, content, canMerge: true, ct);
    }

    /// <summary>
    /// An SLA escalation from the sweep: the team lead it names gets an email straight away (never held back to merge).
    /// </summary>
    /// <param name="dueAt">The timer's due time: when it was missed, or when it will be.</param>
    public async Task EscalatedAsync(Ticket ticket, Escalation escalation, DateTimeOffset? dueAt, CancellationToken ct = default)
    {
        if (!Enabled || ticket.Status == TicketStatus.Closed)
        {
            return;
        }

        if (await RecipientAsync(escalation.NotifiedUserId, actorId: null, ct) is not { } lead)
        {
            return;
        }

        var calendar = await calendars.ForTeamAsync(ticket.TeamId, ct);
        var content = NotificationTemplates.Escalation(
            lead.Name, Facts(ticket), escalation.Kind, escalation.ClockKind, dueAt, calendar.TimeZone, escalation.PriorityBefore);
        var kind = escalation.Kind == EscalationKind.Breached ? Kinds.SlaBreached : Kinds.SlaAtRisk;
        await QueueAsync(ticket, lead, kind, content, canMerge: false, ct);
    }

    private TicketFacts Facts(Ticket ticket) => new(ticket.Id, ticket.Title, ticket.Priority, app.Value.TicketUrl(ticket.Id));

    private Task QueueAsync(Ticket ticket, Person to, string kind, EmailContent content, bool canMerge, CancellationToken ct) =>
        outbox.EnqueueAsync(new OutgoingEmail(
            RecipientAddress: to.Address,
            Kind: kind,
            Subject: content.Subject,
            TextBody: content.Body,
            RecipientUserId: to.Id,
            TicketId: ticket.Id,
            InReplyTo: addresses.RootMessageId(ticket.Id),
            CanMerge: canMerge,
            ReplyTo: addresses.ReplyAddress(ticket.Id)), ct);

    private async Task<Guid?> LeadIdAsync(Ticket ticket, CancellationToken ct) =>
        ticket.TeamId is { } teamId
            ? await db.Teams.AsNoTracking().Where(t => t.Id == teamId).Select(t => t.LeadId).SingleOrDefaultAsync(ct)
            : null;

    /// <summary>Someone to email: not the person who made the change, not the system user, and an account that's still on.</summary>
    private async Task<Person?> RecipientAsync(Guid? userId, Guid? actorId, CancellationToken ct)
    {
        if (userId is not { } id || id == actorId || id == SystemUser.Id)
        {
            return null;
        }

        var person = await PersonAsync(id, ct);
        if (person is null || string.IsNullOrWhiteSpace(person.Address) || person.LockoutEnd > time.GetUtcNow() + Deactivated)
        {
            return null;
        }

        return person;
    }

    private async Task<Person?> PersonAsync(Guid? userId, CancellationToken ct) =>
        userId is { } id
            ? await db.Users.AsNoTracking()
                .Where(u => u.Id == id)
                .Select(u => new Person(u.Id, u.Email ?? "", u.DisplayName, u.LockoutEnd))
                .SingleOrDefaultAsync(ct)
            : null;

    private sealed record Person(Guid Id, string Address, string Name, DateTimeOffset? LockoutEnd);
}
