using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Ticketline.Api.Mail.Notifications;

namespace Ticketline.Api.Mail;

/// <summary>
/// Runs the <see cref="OutboxDispatcher"/> every <c>Mail:Outbox:PollSeconds</c>, and straight away again while it
/// keeps finding full batches. Does nothing unless <c>Mail:Enabled</c> and <c>Mail:Outbox:SenderEnabled</c> are both true.
/// </summary>
public sealed partial class OutboxSender(
    IServiceScopeFactory scopes,
    IOptions<MailOptions> options,
    TimeProvider time,
    ILogger<OutboxSender> logger) : BackgroundService
{
    /// <summary>Caps the catch-up after a backlog, so one tick can't run for ever; the rest waits for the next.</summary>
    private const int MaxRunsPerTick = 50;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled || !settings.Outbox.SenderEnabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(settings.Outbox.PollSeconds), time);
        do
        {
            try
            {
                for (var run = 0; run < MaxRunsPerTick; run++)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var result = await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().RunOnceAsync(stoppingToken);
                    if (result.Claimed < OutboxDispatcher.BatchSize)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // A failed run (e.g. the database briefly down) mustn't take the API down; the next tick tries again.
                LogRunFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox run failed")]
    private static partial void LogRunFailed(ILogger logger, Exception exception);
}

public static class MailServiceCollectionExtensions
{
    /// <summary>
    /// Registers the outbox (<see cref="INotificationOutbox"/>), the SMTP transport and the background sender, with the
    /// <c>Mail</c> settings checked at startup once mail is switched on.
    /// </summary>
    public static IServiceCollection AddMailServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MailOptions>()
            .Bind(configuration.GetSection(MailOptions.Section))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MailOptions>, MailOptionsValidator>());

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<AppOptions>()
            .Bind(configuration.GetSection(AppOptions.Section))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AppOptions>, AppOptionsValidator>());

        services.TryAddScoped<INotificationOutbox, NotificationOutbox>();
        services.TryAddSingleton<TicketMailAddresses>();
        services.TryAddScoped<TicketNotifications>();
        services.TryAddSingleton<IMailTransport, SmtpMailTransport>();
        services.TryAddScoped<OutboxDispatcher>();
        services.AddHostedService<OutboxSender>();
        return services;
    }
}
