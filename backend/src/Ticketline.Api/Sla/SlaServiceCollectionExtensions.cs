using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Ticketline.Api.Sla;

public static class SlaServiceCollectionExtensions
{
    /// <summary>
    /// Registers working calendars, <see cref="SlaService"/> and the SLA sweep. Settings (read when the sweep starts, so tests can override them):
    /// <c>Sla:Sweep:Enabled</c> (default true) and <c>Sla:Sweep:IntervalSeconds</c> (default 60).
    /// </summary>
    public static IServiceCollection AddSlaServices(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        services.AddMemoryCache();
        services.TryAddSingleton<CalendarCacheSignal>();
        services.TryAddScoped<CalendarProvider>();
        services.TryAddScoped<ISlaCalendars>(sp => sp.GetRequiredService<CalendarProvider>());
        services.TryAddScoped<SlaService>();
        services.TryAddScoped<SlaSweep>();
        services.AddHostedService<SlaSweepService>();
        return services;
    }
}
