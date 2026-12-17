using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Ticketline.Api.Auth;

namespace Ticketline.Api.Tests;

/// <summary>
/// Every endpoint must appear in this table with the access it's meant to have. A new endpoint that
/// isn't listed fails the build, so nobody can add one and forget to decide who may call it.
/// </summary>
public sealed class AuthorizationMatrixTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    public enum Access { Anonymous, SignedIn, AgentOrAdmin, Admin }

    private static readonly Dictionary<string, Access> Expected = new()
    {
        ["GET /api/status"] = Access.Anonymous,
        ["ANY /health"] = Access.Anonymous,

        ["POST /api/auth/login"] = Access.Anonymous,
        ["POST /api/auth/logout"] = Access.Anonymous,
        ["GET /api/auth/me"] = Access.SignedIn,

        ["GET /api/users"] = Access.Admin,
        ["GET /api/agents"] = Access.AgentOrAdmin,
        ["GET /api/categories"] = Access.SignedIn,
        ["GET /api/events"] = Access.SignedIn,

        ["POST /api/tickets"] = Access.SignedIn,
        ["GET /api/tickets"] = Access.SignedIn,
        ["GET /api/tickets/{id:int}"] = Access.SignedIn,
        ["PATCH /api/tickets/{id:int}"] = Access.AgentOrAdmin,
        ["POST /api/tickets/{id:int}/assign"] = Access.AgentOrAdmin,
        ["POST /api/tickets/{id:int}/status"] = Access.SignedIn,

        ["GET /api/tickets/{ticketId:int}/comments"] = Access.SignedIn,
        ["POST /api/tickets/{ticketId:int}/comments"] = Access.SignedIn,
        ["PATCH /api/tickets/{ticketId:int}/comments/{commentId:long}"] = Access.SignedIn,
        ["DELETE /api/tickets/{ticketId:int}/comments/{commentId:long}"] = Access.SignedIn,

        ["GET /api/teams"] = Access.AgentOrAdmin,
        ["GET /api/teams/{id:int}"] = Access.AgentOrAdmin,
        ["POST /api/teams"] = Access.Admin,
        ["PATCH /api/teams/{id:int}"] = Access.Admin,
        ["PUT /api/teams/{id:int}/members/{userId:guid}"] = Access.Admin,
        ["DELETE /api/teams/{id:int}/members/{userId:guid}"] = Access.Admin,

        ["GET /api/escalations"] = Access.AgentOrAdmin,
        ["POST /api/escalations/{id:long}/acknowledge"] = Access.AgentOrAdmin,

        ["GET /api/sla/policies"] = Access.AgentOrAdmin,
        ["PUT /api/sla/policies/{priority}"] = Access.Admin,
        ["GET /api/calendars"] = Access.AgentOrAdmin,
        ["POST /api/calendars"] = Access.Admin,
        ["PATCH /api/calendars/{id:int}"] = Access.Admin,
        ["GET /api/calendars/{id:int}/holidays"] = Access.AgentOrAdmin,

        ["GET /api/admin/mail/status"] = Access.Admin,
    };

    /// <summary>Endpoints that exist only in some environments or builds (OpenAPI is Development-only).</summary>
    private static readonly Dictionary<string, Access> Optional = new()
    {
        ["GET /openapi/{documentName}.json"] = Access.Anonymous,
        ["ANY /health/live"] = Access.Anonymous,
        ["GET /health/live"] = Access.Anonymous,
        ["ANY /health/ready"] = Access.Anonymous,
        ["GET /health/ready"] = Access.Anonymous,
    };

    [Fact]
    public void Every_endpoint_has_the_access_the_table_expects()
    {
        var actual = Endpoints();
        var problems = new List<string>();

        foreach (var (route, access) in actual)
        {
            if (Expected.TryGetValue(route, out var expected) || Optional.TryGetValue(route, out expected))
            {
                if (expected != access) problems.Add($"{route}: expected {expected}, found {access}");
            }
            else
            {
                problems.Add($"{route}: not in the table (found {access}). Add it with the access it should have.");
            }
        }

        foreach (var route in Expected.Keys.Where(route => !actual.ContainsKey(route)))
        {
            problems.Add($"{route}: in the table but not mapped any more. Remove or rename it.");
        }

        Assert.True(problems.Count == 0,
            "Endpoint access doesn't match the table:\n" + string.Join("\n", problems)
            + "\n\nMapped endpoints:\n" + string.Join("\n", actual.Select(e => $"{e.Key} = {e.Value}")));
    }

    [Fact]
    public void Endpoints_without_their_own_rule_require_a_signed_in_user()
    {
        _ = factory.Server;
        var fallback = factory.Services.GetRequiredService<IOptions<AuthorizationOptions>>().Value.FallbackPolicy;

        Assert.NotNull(fallback);
        Assert.Contains(fallback.Requirements, r => r is DenyAnonymousAuthorizationRequirement);
    }

    private SortedDictionary<string, Access> Endpoints()
    {
        _ = factory.Server; // starts the app so its endpoints are built
        var source = factory.Services.GetRequiredService<EndpointDataSource>();
        var result = new SortedDictionary<string, Access>(StringComparer.Ordinal);

        foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
        {
            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["ANY"];
            // A group's own route ("/api/tickets" + "") comes out with a trailing slash; both forms match a request.
            var route = endpoint.RoutePattern.RawText?.TrimEnd('/') is { Length: > 0 } trimmed ? trimmed : "/";
            foreach (var method in methods)
            {
                result[$"{method} {route}"] = AccessOf(endpoint);
            }
        }

        return result;
    }

    private static Access AccessOf(Endpoint endpoint)
    {
        // [AllowAnonymous] wins over everything else in ASP.NET Core's authorization middleware.
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return Access.Anonymous;
        }

        var rules = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        Assert.All(rules, rule => Assert.True(string.IsNullOrEmpty(rule.Roles),
            $"{endpoint.DisplayName} uses roles directly; use a named policy so this table can check it."));

        var policies = rules.Select(rule => rule.Policy).ToHashSet();
        if (policies.Contains(Policies.Admin)) return Access.Admin;
        if (policies.Contains(Policies.AgentOrAdmin)) return Access.AgentOrAdmin;
        return Access.SignedIn; // no rule of its own: the fallback policy requires a signed-in user
    }
}
