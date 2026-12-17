using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Mail;

namespace Ticketline.Api.Tests.Mail.Notifications;

/// <summary>
/// The shared test app with mail switched on (but its background sender off), so ticket changes queue their emails
/// in the outbox where tests can read them. Started once per test run on the shared database.
/// </summary>
public static class MailEnabledApp
{
    public const string From = "Ticketline <support@ticketline.test>";
    public const string Domain = "ticketline.test";
    public const string ReplyTokenKey = "notification-tests-reply-token-key-0123456789";
    public const string PublicBaseUrl = "https://helpdesk.test";

    private static readonly Lock Gate = new();
    private static WebApplicationFactory<Program>? _app;

    public static WebApplicationFactory<Program> For(PostgresApiFactory shared)
    {
        lock (Gate)
        {
            return _app ??= shared.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Mail:Enabled"] = "true",
                    ["Mail:From"] = From,
                    ["Mail:Domain"] = Domain,
                    ["Mail:ReplyTokenKey"] = ReplyTokenKey,
                    ["Mail:Smtp:Host"] = "127.0.0.1",
                    ["Mail:Smtp:Port"] = "2525",
                    ["Mail:Smtp:Security"] = "None",
                    ["App:PublicBaseUrl"] = PublicBaseUrl,
                })));
        }
    }

    /// <summary>The outbox rows queued about <paramref name="ticketId"/>, oldest first.</summary>
    public static async Task<List<OutboundEmail>> EmailsAsync(this WebApplicationFactory<Program> app, int ticketId)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        return await db.OutboundEmails.AsNoTracking().Where(e => e.TicketId == ticketId).OrderBy(e => e.Id).ToListAsync();
    }

    /// <summary>Removes the outbox rows these tests queued, so the outbox's own tests start from an empty one.</summary>
    public static async Task ClearEmailsAsync(this WebApplicationFactory<Program> app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TicketlineDbContext>().OutboundEmails.ExecuteDeleteAsync();
    }
}
