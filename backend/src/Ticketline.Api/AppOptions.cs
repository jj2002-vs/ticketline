using Microsoft.Extensions.Options;

namespace Ticketline.Api;

/// <summary>The <c>App</c> settings: facts about the deployment that the API can't work out for itself.</summary>
public sealed class AppOptions
{
    public const string Section = "App";

    /// <summary>
    /// The address people open Ticketline at, e.g. <c>https://helpdesk.example.com</c>. Emails link to tickets with
    /// it, so it's required once mail is switched on.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>The ticket's page, e.g. <c>https://helpdesk.example.com/tickets/1013</c>.</summary>
    public string TicketUrl(int ticketId) => $"{PublicBaseUrl!.TrimEnd('/')}/tickets/{ticketId}";
}

/// <summary>Requires <see cref="AppOptions.PublicBaseUrl"/> once <c>Mail:Enabled</c> is true, since every email links to its ticket.</summary>
public sealed class AppOptionsValidator(IConfiguration configuration) : IValidateOptions<AppOptions>
{
    public ValidateOptionsResult Validate(string? name, AppOptions options)
    {
        if (!configuration.GetValue<bool>("Mail:Enabled"))
        {
            return ValidateOptionsResult.Success;
        }

        return Uri.TryCreate(options.PublicBaseUrl, UriKind.Absolute, out var url)
            && url.Scheme is "http" or "https"
            && string.IsNullOrEmpty(url.Query)
            && string.IsNullOrEmpty(url.Fragment)
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail("App:PublicBaseUrl must be the http(s) address Ticketline is opened at, e.g. \"https://helpdesk.example.com\", when mail is switched on.");
    }
}
