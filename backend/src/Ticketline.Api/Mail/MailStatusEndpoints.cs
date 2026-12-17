using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;

namespace Ticketline.Api.Mail;

/// <summary>How many outbox emails are in each state.</summary>
public sealed record MailOutboxCounts(int Pending, int Sending, int Sent, int Failed, int Merged);

/// <summary>The most recent failed send: when, and why (no addresses).</summary>
public sealed record MailFailure(DateTimeOffset At, string Error);

/// <summary>
/// Whether email is working, for admins: settings in use (never credentials), the outbox's queue and the latest
/// success and failure.
/// </summary>
public sealed record MailStatusResponse(
    bool Enabled,
    string? SmtpHost,
    int? SmtpPort,
    string? From,
    MailOutboxCounts Outbox,
    int? OldestPendingAgeSeconds,
    DateTimeOffset? LastSentAt,
    MailFailure? LastFailure);

public static class MailStatusEndpoints
{
    public static void MapMailStatusEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/admin/mail").WithTags("Mail")
            .MapGet("/status", GetStatusAsync)
            .RequireAuthorization(Policies.Admin);
    }

    private static async Task<Ok<MailStatusResponse>> GetStatusAsync(
        TicketlineDbContext db, IOptions<MailOptions> options, TimeProvider time, CancellationToken ct)
    {
        var settings = options.Value;
        var emails = db.OutboundEmails.AsNoTracking();

        var counts = await emails
            .GroupBy(e => e.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, ct);
        int Count(OutboundEmailStatus status) => counts.GetValueOrDefault(status);

        var oldestPending = await emails
            .Where(e => e.Status == OutboundEmailStatus.Pending)
            .MinAsync(e => (DateTimeOffset?)e.CreatedAt, ct);
        var lastSent = await emails.MaxAsync(e => e.SentAt, ct);
        var lastFailure = await emails
            .Where(e => e.LastFailedAt != null && e.LastError != null)
            .OrderByDescending(e => e.LastFailedAt)
            .Select(e => new MailFailure(e.LastFailedAt!.Value, e.LastError!))
            .FirstOrDefaultAsync(ct);

        var now = time.GetUtcNow();
        return TypedResults.Ok(new MailStatusResponse(
            settings.Enabled,
            settings.Enabled ? settings.Smtp.Host : null,
            settings.Enabled ? settings.Smtp.Port : null,
            settings.Enabled ? settings.From : null,
            new MailOutboxCounts(
                Count(OutboundEmailStatus.Pending),
                Count(OutboundEmailStatus.Sending),
                Count(OutboundEmailStatus.Sent),
                Count(OutboundEmailStatus.Failed),
                Count(OutboundEmailStatus.Merged)),
            oldestPending is { } since ? (int)Math.Max(0, (now - since).TotalSeconds) : null,
            lastSent,
            lastFailure));
    }
}
