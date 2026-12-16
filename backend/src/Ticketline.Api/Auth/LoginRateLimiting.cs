using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Ticketline.Api.Auth;

/// <summary>Limits on sign-in attempts, from the "RateLimits:Login" configuration section.</summary>
public sealed class LoginRateLimitOptions
{
    public const string Section = "RateLimits:Login";

    /// <summary>Attempts allowed from one client IP per window (stops password spraying across many accounts).</summary>
    public int PerIpPermitLimit { get; set; } = 10;

    /// <summary>Attempts allowed for one email per window, whoever sends them (slows guessing one account).</summary>
    public int PerEmailPermitLimit { get; set; } = 5;

    public int WindowSeconds { get; set; } = 60;

    public TimeSpan Window => TimeSpan.FromSeconds(WindowSeconds);
}

/// <summary>
/// Sign-in throttling in two layers: a per-IP limit on the endpoint (ASP.NET Core's rate limiter, keyed by
/// the client IP after forwarded headers are applied), and a per-email limit checked inside the handler,
/// because the email is only known once the JSON body has been read.
/// </summary>
public static class LoginRateLimiting
{
    public const string PerIpPolicy = "login-per-ip";

    public static IServiceCollection AddLoginRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<LoginRateLimitOptions>().BindConfiguration(LoginRateLimitOptions.Section);
        services.AddSingleton<LoginEmailThrottle>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, _) =>
            {
                TimeSpan? retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : null;
                SetRetryAfter(context.HttpContext, retryAfter);
                await TooManyAttempts().ExecuteAsync(context.HttpContext);
            };

            options.AddPolicy(PerIpPolicy, httpContext =>
            {
                var settings = httpContext.RequestServices.GetRequiredService<IOptions<LoginRateLimitOptions>>().Value;
                var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = settings.PerIpPermitLimit,
                    Window = settings.Window,
                    QueueLimit = 0,
                });
            });
        });

        return services;
    }

    public static ProblemHttpResult TooManyAttempts() => TypedResults.Problem(
        title: "Too many sign-in attempts",
        detail: "Wait a minute, then try again.",
        statusCode: StatusCodes.Status429TooManyRequests);

    public static void SetRetryAfter(HttpContext httpContext, TimeSpan? retryAfter)
    {
        if (retryAfter is { } wait)
        {
            httpContext.Response.Headers.RetryAfter =
                Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }
    }
}

/// <summary>Per-email sign-in limit. Emails are compared case-insensitively.</summary>
public sealed class LoginEmailThrottle : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public LoginEmailThrottle(IOptions<LoginRateLimitOptions> options)
    {
        var settings = options.Value;
        _limiter = PartitionedRateLimiter.Create<string, string>(email =>
            RateLimitPartition.GetFixedWindowLimiter(email, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = settings.PerEmailPermitLimit,
                Window = settings.Window,
                QueueLimit = 0,
            }));
    }

    /// <summary>Counts one attempt for this email; false (with how long to wait) once the limit is used up.</summary>
    public bool TryAcquire(string email, out TimeSpan? retryAfter)
    {
        using var lease = _limiter.AttemptAcquire(email.Trim().ToUpperInvariant());
        retryAfter = !lease.IsAcquired && lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : null;
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
