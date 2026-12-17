using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketline.Api.Data;
using Ticketline.Api.Mail;

namespace Ticketline.Api.Tests.Mail;

/// <summary>
/// Builds outboxes and dispatchers on the shared test database with their own clock and settings, so mail tests
/// don't depend on (or disturb) the app's own clock or configuration.
/// </summary>
internal sealed class MailTestKit(PostgresApiFactory factory, int smtpPort)
{
    /// <summary>A Monday morning, for readable times in assertions.</summary>
    public static readonly DateTimeOffset T0 = new(2027, 3, 8, 9, 0, 0, TimeSpan.Zero);

    public TestClock Clock { get; } = CreateClock();

    public MailOptions Options { get; } = new()
    {
        Enabled = true,
        From = "Ticketline <support@ticketline.test>",
        Domain = "ticketline.test",
        ReplyTokenKey = "test-reply-token-key-that-is-long-enough",
        Smtp = new MailOptions.SmtpSettings { Host = "127.0.0.1", Port = smtpPort, Security = SmtpSecurity.None, TimeoutSeconds = 10 },
        Outbox = new MailOptions.OutboxSettings { MaxAttempts = 6, CoalesceSeconds = 120 },
    };

    public void At(TimeSpan sinceStart) => Clock.Set(T0 + sinceStart);

    /// <summary>Queues one email and saves it, as domain code would with its change.</summary>
    public async Task<OutboundEmail> EnqueueAsync(OutgoingEmail email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var row = await new NotificationOutbox(db, Wrap(Options), Clock).EnqueueAsync(email)
            ?? throw new InvalidOperationException("Mail is switched off in this kit's options.");
        await db.SaveChangesAsync();
        return row;
    }

    /// <summary>One dispatcher run on its own DbContext, as one API instance's sender would do.</summary>
    public async Task<OutboxRunResult> RunAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var dispatcher = new OutboxDispatcher(
            db, new SmtpMailTransport(Wrap(Options)), Wrap(Options), Clock, NullLogger<OutboxDispatcher>.Instance);
        return await dispatcher.RunOnceAsync(CancellationToken.None);
    }

    public async Task<OutboundEmail> ReloadAsync(long id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        return await db.OutboundEmails.AsNoTracking().SingleAsync(e => e.Id == id);
    }

    public async Task ChangeAsync(long id, Action<OutboundEmail> change)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        change(await db.OutboundEmails.SingleAsync(e => e.Id == id));
        await db.SaveChangesAsync();
    }

    /// <summary>Mail tests are the only thing that writes to the outbox, so each starts from an empty one.</summary>
    public async Task ClearOutboxAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        await db.OutboundEmails.ExecuteDeleteAsync();
    }

    public static IOptions<MailOptions> Wrap(MailOptions options) => Microsoft.Extensions.Options.Options.Create(options);

    private static TestClock CreateClock()
    {
        var clock = new TestClock();
        clock.Set(T0);
        return clock;
    }
}
