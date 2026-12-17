using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ticketline.Api.Data;

namespace Ticketline.Api.Mail;

/// <summary>What one run of the dispatcher did.</summary>
/// <param name="Claimed">Rows claimed this run, including ones that went back to wait.</param>
/// <param name="Sent">Emails accepted by the mail server (a merged email counts once).</param>
/// <param name="Merged">Rows that went out inside another email.</param>
/// <param name="Retrying">Rows that failed this time and will be tried again.</param>
/// <param name="Failed">Rows given up on.</param>
/// <param name="Recovered">Rows taken back from a sender whose claim ran out (a crash or a stall).</param>
public sealed record OutboxRunResult(int Claimed, int Sent, int Merged, int Retrying, int Failed, int Recovered);

/// <summary>
/// Sends what's due in the outbox: claims a batch, groups emails to the same person about the same ticket,
/// sends them over one SMTP connection and records the outcome of each.
/// </summary>
/// <remarks>
/// Safe with several senders at once (several API instances, or a slow run overlapping the next):
/// <list type="bullet">
/// <item>Rows are claimed with <c>FOR UPDATE SKIP LOCKED</c>, so each goes to exactly one sender.</item>
/// <item>A claim lasts <see cref="LeaseDuration"/> and carries a lease ID. If a sender dies, the row goes back to
/// Pending once the claim runs out, keeping its Message-ID, so a re-send that duplicates an email that did go out is
/// threaded and de-duplicated by mail apps rather than looking like a second message.</item>
/// <item>Every outcome is written only where the row still carries this run's lease ID, so a sender whose claim ran
/// out can't overwrite what another sender has since done.</item>
/// </list>
/// Logs only outbox and ticket IDs, never addresses, subjects or bodies.
/// </remarks>
public sealed partial class OutboxDispatcher(
    TicketlineDbContext db,
    IMailTransport transport,
    IOptions<MailOptions> options,
    TimeProvider time,
    ILogger<OutboxDispatcher> logger)
{
    /// <summary>Rows claimed per run. The sender runs again straight away while it keeps getting full batches.</summary>
    public const int BatchSize = 20;

    /// <summary>How long a claim lasts. Renewed before each email, so only a sender that has stopped loses it.</summary>
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    /// <summary>The longest wait between tries.</summary>
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromHours(6);

    /// <summary>The wait after the <paramref name="attempts"/>th failed try: 1 minute, doubling, at most 6 hours.</summary>
    public static TimeSpan BackoffAfter(int attempts)
    {
        var exponent = Math.Clamp(attempts - 1, 0, 20);
        var minutes = Math.Pow(2, exponent);
        return minutes >= MaxBackoff.TotalMinutes ? MaxBackoff : TimeSpan.FromMinutes(minutes);
    }

    public async Task<OutboxRunResult> RunOnceAsync(CancellationToken ct)
    {
        var settings = options.Value;
        var now = time.GetUtcNow();
        var recovered = await RecoverExpiredClaimsAsync(now, settings.Outbox.MaxAttempts, ct);

        var leaseId = Guid.NewGuid();
        var claimed = await ClaimAsync(now, leaseId, TimeSpan.FromSeconds(settings.Outbox.CoalesceSeconds), ct);
        if (claimed.Count == 0)
        {
            return new OutboxRunResult(0, 0, 0, 0, 0, recovered);
        }

        int sent = 0, merged = 0, retrying = 0, failed = 0;
        IMailConnection? connection = null;
        MailSendException? connectFailure = null;
        try
        {
            foreach (var group in Group(claimed, TimeSpan.FromSeconds(settings.Outbox.CoalesceSeconds)))
            {
                if (group[0].NextAttemptAt > now)
                {
                    // Only claimed to join an earlier email, but it ended up starting a group of its own:
                    // put it back to wait for its own turn (and for later emails to join it).
                    await ReleaseAsync(group, leaseId, ct);
                    continue;
                }

                if (!await StillOursAsync(group, leaseId, ct))
                {
                    LogClaimLost(logger, group[0].Id);
                    continue;
                }

                try
                {
                    if (connectFailure is not null)
                    {
                        throw connectFailure;
                    }

                    if (connection is null)
                    {
                        try
                        {
                            connection = await transport.ConnectAsync(ct);
                        }
                        catch (MailSendException ex)
                        {
                            // The rest of this batch would fail the same way; they all wait for the next try.
                            connectFailure = ex;
                            throw;
                        }
                    }

                    await connection.SendAsync(OutboundMessageBuilder.Build(group, settings, now), ct);
                    await MarkSentAsync(group, leaseId, now, ct);
                    sent++;
                    merged += group.Count - 1;
                    LogSent(logger, group[0].Id, group[0].TicketId ?? 0, group.Count - 1);
                }
                catch (MailSendException ex)
                {
                    if (connection is not null && !ReferenceEquals(ex, connectFailure))
                    {
                        // Start the next email on a fresh connection rather than trust one that just failed.
                        await connection.DisposeAsync();
                        connection = null;
                    }

                    var (retry, fail) = await MarkFailedAttemptAsync(group, leaseId, now, ex, settings.Outbox.MaxAttempts, ct);
                    retrying += retry;
                    failed += fail;
                }
            }
        }
        finally
        {
            if (connection is not null)
            {
                await connection.DisposeAsync();
            }
        }

        return new OutboxRunResult(claimed.Count, sent, merged, retrying, failed, recovered);
    }

    /// <summary>Puts rows whose claim ran out back in the queue, or fails them if they have no tries left.</summary>
    private async Task<int> RecoverExpiredClaimsAsync(DateTimeOffset now, int maxAttempts, CancellationToken ct)
    {
        var expired = db.OutboundEmails.Where(e => e.Status == OutboundEmailStatus.Sending && e.LockedUntil < now);

        var failed = await expired.Where(e => e.Attempts >= maxAttempts).ExecuteUpdateAsync(set => set
            .SetProperty(e => e.Status, OutboundEmailStatus.Failed)
            .SetProperty(e => e.LockedUntil, (DateTimeOffset?)null)
            .SetProperty(e => e.LeaseId, (Guid?)null)
            .SetProperty(e => e.LastError, "Sending was interrupted and there are no tries left.")
            .SetProperty(e => e.LastFailedAt, now), ct);

        var requeued = await expired.ExecuteUpdateAsync(set => set
            .SetProperty(e => e.Status, OutboundEmailStatus.Pending)
            .SetProperty(e => e.NextAttemptAt, now)
            .SetProperty(e => e.LockedUntil, (DateTimeOffset?)null)
            .SetProperty(e => e.LeaseId, (Guid?)null)
            .SetProperty(e => e.LastError, "Sending was interrupted before it finished.")
            .SetProperty(e => e.LastFailedAt, now), ct);

        if (failed + requeued > 0)
        {
            LogRecovered(logger, requeued, failed);
        }

        return failed + requeued;
    }

    /// <summary>
    /// Claims up to <see cref="BatchSize"/> due rows, plus the not-yet-due rows that can merge into them (same
    /// person, same ticket, queued within the merge window), counting one try for each.
    /// </summary>
    private async Task<List<OutboundEmail>> ClaimAsync(DateTimeOffset now, Guid leaseId, TimeSpan window, CancellationToken ct)
    {
        var lockedUntil = now + LeaseDuration;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var due = await db.Database.SqlQuery<long>($"""
            UPDATE outbound_emails AS o
            SET status = 'Sending', locked_until = {lockedUntil}, lease_id = {leaseId}, attempts = o.attempts + 1
            WHERE o.id IN (
                SELECT id FROM outbound_emails
                WHERE status = 'Pending' AND next_attempt_at <= {now}
                ORDER BY next_attempt_at, id
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED)
            RETURNING o.id AS "Value"
            """).ToListAsync(ct);

        if (due.Count > 0 && window > TimeSpan.Zero)
        {
            var heads = due.ToArray();
            await db.Database.ExecuteSqlAsync($"""
                UPDATE outbound_emails AS o
                SET status = 'Sending', locked_until = {lockedUntil}, lease_id = {leaseId}, attempts = o.attempts + 1
                WHERE o.id IN (
                    SELECT c.id FROM outbound_emails AS c
                    WHERE c.status = 'Pending' AND c.can_merge
                      AND EXISTS (
                          SELECT 1 FROM outbound_emails AS h
                          WHERE h.id = ANY({heads}) AND h.can_merge
                            AND h.ticket_id = c.ticket_id AND h.recipient_address = c.recipient_address
                            AND c.created_at >= h.created_at AND c.created_at <= h.created_at + {window})
                    FOR UPDATE OF c SKIP LOCKED)
                """, ct);
        }

        await transaction.CommitAsync(ct);

        return await db.OutboundEmails.AsNoTracking()
            .Where(e => e.LeaseId == leaseId)
            .OrderBy(e => e.CreatedAt).ThenBy(e => e.Id)
            .ToListAsync(ct);
    }

    /// <summary>
    /// Splits the claimed rows into the emails that go out: mergeable rows to the same person about the same ticket
    /// form groups that each span at most <paramref name="window"/> from their first row; every other row is on its own.
    /// </summary>
    internal static List<List<OutboundEmail>> Group(IEnumerable<OutboundEmail> rows, TimeSpan window)
    {
        List<List<OutboundEmail>> groups = [];
        var ordered = rows.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).ToList();

        foreach (var conversation in ordered.Where(r => r.CanMerge && r.TicketId is not null)
                     .GroupBy(r => (r.RecipientAddress, r.TicketId)))
        {
            List<OutboundEmail>? current = null;
            foreach (var row in conversation)
            {
                if (current is null || row.CreatedAt > current[0].CreatedAt + window)
                {
                    current = [row];
                    groups.Add(current);
                }
                else
                {
                    current.Add(row);
                }
            }
        }

        groups.AddRange(ordered.Where(r => !(r.CanMerge && r.TicketId is not null)).Select(r => new List<OutboundEmail> { r }));
        return [.. groups.OrderBy(g => g[0].CreatedAt).ThenBy(g => g[0].Id)];
    }

    private async Task ReleaseAsync(List<OutboundEmail> group, Guid leaseId, CancellationToken ct)
    {
        var ids = group.Select(e => e.Id).ToArray();
        await db.OutboundEmails.Where(e => ids.Contains(e.Id) && e.LeaseId == leaseId).ExecuteUpdateAsync(set => set
            .SetProperty(e => e.Status, OutboundEmailStatus.Pending)
            .SetProperty(e => e.Attempts, e => e.Attempts - 1) // the claim wasn't a try
            .SetProperty(e => e.LockedUntil, (DateTimeOffset?)null)
            .SetProperty(e => e.LeaseId, (Guid?)null), ct);
    }

    /// <summary>Renews the claim on every row of the group; false if any was taken back in the meantime.</summary>
    private async Task<bool> StillOursAsync(List<OutboundEmail> group, Guid leaseId, CancellationToken ct)
    {
        var ids = group.Select(e => e.Id).ToArray();
        var renewedUntil = time.GetUtcNow() + LeaseDuration;
        var renewed = await db.OutboundEmails
            .Where(e => ids.Contains(e.Id) && e.LeaseId == leaseId && e.Status == OutboundEmailStatus.Sending)
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.LockedUntil, renewedUntil), ct);
        return renewed == ids.Length;
    }

    private async Task MarkSentAsync(List<OutboundEmail> group, Guid leaseId, DateTimeOffset now, CancellationToken ct)
    {
        var head = group[0].Id;
        await db.OutboundEmails.Where(e => e.Id == head && e.LeaseId == leaseId).ExecuteUpdateAsync(set => set
            .SetProperty(e => e.Status, OutboundEmailStatus.Sent)
            .SetProperty(e => e.SentAt, now)
            .SetProperty(e => e.LastError, (string?)null)
            .SetProperty(e => e.LockedUntil, (DateTimeOffset?)null)
            .SetProperty(e => e.LeaseId, (Guid?)null), ct);

        if (group.Count > 1)
        {
            var others = group.Skip(1).Select(e => e.Id).ToArray();
            await db.OutboundEmails.Where(e => others.Contains(e.Id) && e.LeaseId == leaseId).ExecuteUpdateAsync(set => set
                .SetProperty(e => e.Status, OutboundEmailStatus.Merged)
                .SetProperty(e => e.MergedIntoId, head)
                .SetProperty(e => e.SentAt, now)
                .SetProperty(e => e.LastError, (string?)null)
                .SetProperty(e => e.LockedUntil, (DateTimeOffset?)null)
                .SetProperty(e => e.LeaseId, (Guid?)null), ct);
        }
    }

    /// <summary>Schedules another try for each row of the group, or fails it if the error is permanent or it's out of tries.</summary>
    private async Task<(int Retrying, int Failed)> MarkFailedAttemptAsync(
        List<OutboundEmail> group, Guid leaseId, DateTimeOffset now, MailSendException error, int maxAttempts, CancellationToken ct)
    {
        var reason = MailText.SafeError(error);
        int retrying = 0, failed = 0;

        foreach (var row in group)
        {
            if (error.Permanent || row.Attempts >= maxAttempts)
            {
                await db.OutboundEmails.Where(e => e.Id == row.Id && e.LeaseId == leaseId).ExecuteUpdateAsync(set => set
                    .SetProperty(e => e.Status, OutboundEmailStatus.Failed)
                    .SetProperty(e => e.LastError, reason)
                    .SetProperty(e => e.LastFailedAt, now)
                    .SetProperty(e => e.LockedUntil, (DateTimeOffset?)null)
                    .SetProperty(e => e.LeaseId, (Guid?)null), ct);
                failed++;
                LogFailed(logger, row.Id, row.TicketId ?? 0, row.Attempts, reason);
            }
            else
            {
                var nextAttempt = now + BackoffAfter(row.Attempts);
                await db.OutboundEmails.Where(e => e.Id == row.Id && e.LeaseId == leaseId).ExecuteUpdateAsync(set => set
                    .SetProperty(e => e.Status, OutboundEmailStatus.Pending)
                    .SetProperty(e => e.NextAttemptAt, nextAttempt)
                    .SetProperty(e => e.LastError, reason)
                    .SetProperty(e => e.LastFailedAt, now)
                    .SetProperty(e => e.LockedUntil, (DateTimeOffset?)null)
                    .SetProperty(e => e.LeaseId, (Guid?)null), ct);
                retrying++;
                LogRetrying(logger, row.Id, row.TicketId ?? 0, row.Attempts, nextAttempt, reason);
            }
        }

        return (retrying, failed);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent outbox email {OutboxId} for ticket {TicketId} ({MergedCount} merged in)")]
    private static partial void LogSent(ILogger logger, long outboxId, int ticketId, int mergedCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox email {OutboxId} for ticket {TicketId} failed on try {Attempt}; retrying at {NextAttemptAt:o}: {Reason}")]
    private static partial void LogRetrying(ILogger logger, long outboxId, int ticketId, int attempt, DateTimeOffset nextAttemptAt, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox email {OutboxId} for ticket {TicketId} failed for good on try {Attempt}: {Reason}")]
    private static partial void LogFailed(ILogger logger, long outboxId, int ticketId, int attempt, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Took back outbox emails whose sender stopped: {Requeued} queued again, {Failed} out of tries")]
    private static partial void LogRecovered(ILogger logger, int requeued, int failed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped outbox email {OutboxId}: its claim ran out and another sender took it")]
    private static partial void LogClaimLost(ILogger logger, long outboxId);
}
