using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Ticketline.Api.Data;

namespace Ticketline.Api.Auth;

/// <summary>
/// Running safely behind a proxy, keeping sign-ins across restarts, throttling sign-in attempts, and refusing changes
/// sent from other origins.
/// </summary>
public static class SecuritySetup
{
    /// <summary>
    /// Proxies trusted to report the client's IP and scheme when "ForwardedHeaders:KnownNetworks" isn't set:
    /// loopback plus the private ranges Docker and most hosting platforms use for their internal networks.
    /// </summary>
    public static readonly string[] DefaultTrustedNetworks =
        ["127.0.0.0/8", "::1/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16"];

    public static IServiceCollection AddTicketlineSecurity(this IServiceCollection services)
    {
        // nginx (or a hosting platform's load balancer) terminates the connection, so the API sees the proxy's
        // address and plain HTTP. Trust X-Forwarded-For/-Proto only from known proxy networks, so a client
        // can't spoof its IP (which the rate limiter uses) by sending the headers itself.
        services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();

            var configured = configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>();
            foreach (var network in configured is { Length: > 0 } ? configured : DefaultTrustedNetworks)
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });

        // Sign-in cookies are encrypted with data-protection keys. Keeping the keys in PostgreSQL means a
        // redeploy or a second API instance doesn't sign everyone out.
        services.AddDataProtection()
            .SetApplicationName("Ticketline")
            .PersistKeysToDbContext<TicketlineDbContext>();

        services.AddLoginRateLimiting();

        return services;
    }

    /// <summary>
    /// Runs first in the pipeline, so everything after it sees the real client IP and scheme, and a cross-origin change
    /// is refused before it reaches sign-in or any endpoint.
    /// </summary>
    public static WebApplication UseTicketlineSecurity(this WebApplication app)
    {
        app.UseForwardedHeaders();

        if (!app.Environment.IsDevelopment())
        {
            // Browsers that have seen the site over HTTPS refuse to fall back to plain HTTP.
            app.UseHsts();
        }

        // The session cookie is SameSite=Strict, but a "site" is the whole registrable domain, so a page on a sibling
        // sub-domain (intranet.example.com beside helpdesk.example.com) still gets it sent with a form it submits here.
        // Browsers say where each request came from in Sec-Fetch-Site, so refuse anything that changes data unless it
        // came from Ticketline's own pages. Clients that don't send the header (scripts, tests) are unaffected.
        app.Use(async (context, next) =>
        {
            if (IsCrossOriginWrite(context.Request))
            {
                await TypedResults.Problem(
                        title: "Request refused",
                        detail: "Changes can only be made from Ticketline itself.",
                        statusCode: StatusCodes.Status403Forbidden)
                    .ExecuteAsync(context);
                return;
            }

            await next(context);
        });

        return app;
    }

    /// <summary>
    /// True for a request that would change data (anything but GET, HEAD or OPTIONS) which the browser says came from
    /// another origin or another site. "same-origin" is Ticketline's own pages; "none" is the user acting directly.
    /// </summary>
    public static bool IsCrossOriginWrite(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        {
            return false;
        }

        var site = request.Headers["Sec-Fetch-Site"];
        return site.Count > 0 && site.Any(value =>
            !string.Equals(value, "same-origin", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(value, "none", StringComparison.OrdinalIgnoreCase));
    }
}
