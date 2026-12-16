using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Ticketline.Api.Users;

namespace Ticketline.Api.Auth;

public sealed record LoginRequest(string Email, string Password, bool RememberMe = false);

public sealed record CurrentUserResponse(
    Guid Id,
    string Email,
    string DisplayName,
    string? Department,
    IReadOnlyList<string> Roles);

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");

        auth.MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(LoginRateLimiting.PerIpPolicy);
        auth.MapPost("/logout", LogoutAsync).AllowAnonymous();
        auth.MapGet("/me", GetCurrentUserAsync);
    }

    private static async Task<Results<Ok<CurrentUserResponse>, ValidationProblem, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        HttpContext httpContext,
        LoginEmailThrottle emailThrottle,
        UserManager<AppUser> userManager,
        SignInManager<AppUser> signInManager)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["credentials"] = ["Email and password are required."],
            });
        }

        if (!emailThrottle.TryAcquire(request.Email, out var retryAfter))
        {
            LoginRateLimiting.SetRetryAfter(httpContext, retryAfter);
            return LoginRateLimiting.TooManyAttempts();
        }

        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            // Hash anyway so an unknown email takes as long as a wrong password,
            // otherwise response times would reveal which emails have accounts.
            userManager.PasswordHasher.HashPassword(new AppUser { DisplayName = "" }, request.Password);
            return InvalidCredentials();
        }

        var result = await signInManager.PasswordSignInAsync(
            user, request.Password, isPersistent: request.RememberMe, lockoutOnFailure: true);

        if (result.Succeeded)
        {
            return TypedResults.Ok(await ToResponseAsync(user, userManager));
        }

        if (result.IsLockedOut || result.IsNotAllowed)
        {
            // Identity answers these before checking the password. Hash anyway so a locked account
            // takes as long as a wrong password or an unknown email.
            userManager.PasswordHasher.HashPassword(user, request.Password);
        }

        // Same message for a wrong password and a locked account, so neither confirms the account exists.
        return InvalidCredentials();
    }

    private static async Task<NoContent> LogoutAsync(SignInManager<AppUser> signInManager)
    {
        await signInManager.SignOutAsync();
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<CurrentUserResponse>, UnauthorizedHttpResult>> GetCurrentUserAsync(
        ClaimsPrincipal principal,
        UserManager<AppUser> userManager)
    {
        var user = await userManager.GetUserAsync(principal);
        return user is null
            ? TypedResults.Unauthorized()
            : TypedResults.Ok(await ToResponseAsync(user, userManager));
    }

    private static ProblemHttpResult InvalidCredentials() => TypedResults.Problem(
        title: "Sign-in failed",
        detail: "Email or password is incorrect, or the account is temporarily locked.",
        statusCode: StatusCodes.Status401Unauthorized);

    private static async Task<CurrentUserResponse> ToResponseAsync(AppUser user, UserManager<AppUser> userManager) =>
        new(user.Id, user.Email!, user.DisplayName, user.Department, [.. await userManager.GetRolesAsync(user)]);
}
