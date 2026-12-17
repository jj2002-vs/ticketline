using Microsoft.Extensions.Options;
using MimeKit;

namespace Ticketline.Api.Mail;

/// <summary>How Ticketline connects to the outgoing mail server.</summary>
public enum SmtpSecurity
{
    /// <summary>Plain SMTP. Only for a relay on the same machine or private network, such as a test server.</summary>
    None,

    /// <summary>Connect in plain text, then upgrade with STARTTLS (usually port 587). The connection fails if the server can't.</summary>
    StartTls,

    /// <summary>TLS from the first byte (usually port 465).</summary>
    SslOnConnect,
}

/// <summary>
/// The <c>Mail</c> settings. Everything is off until <see cref="Enabled"/> is true; then the sender, the domain and
/// the SMTP host must be set, or the API refuses to start (see <see cref="MailOptionsValidator"/>).
/// </summary>
public sealed class MailOptions
{
    public const string Section = "Mail";

    /// <summary>The master switch. While false nothing is queued or sent.</summary>
    public bool Enabled { get; set; }

    /// <summary>The From address, e.g. <c>Ticketline &lt;support@example.com&gt;</c>.</summary>
    public string? From { get; set; }

    /// <summary>The domain used in Message-IDs (<c>…@example.com</c>), normally the From address's domain.</summary>
    public string? Domain { get; set; }

    /// <summary>
    /// The secret behind each ticket's reply address (<c>support+tl1013.{token}@…</c>), so a ticket's reply address
    /// can't be worked out from its number. At least 32 characters; keep it the same across restarts and instances,
    /// or replies to emails sent before a change won't match their ticket.
    /// </summary>
    public string? ReplyTokenKey { get; set; }

    /// <summary>
    /// Whether the support mailbox accepts plus-addressed mail (<c>support+anything@…</c>), as Gmail and Microsoft 365
    /// do. While true, Reply-To carries the ticket's own address; while false it's the plain From address.
    /// </summary>
    public bool PlusAddressing { get; set; } = true;

    public SmtpSettings Smtp { get; set; } = new();

    public OutboxSettings Outbox { get; set; } = new();

    public sealed class SmtpSettings
    {
        public string? Host { get; set; }

        public int Port { get; set; } = 587;

        public SmtpSecurity Security { get; set; } = SmtpSecurity.StartTls;

        /// <summary>Leave empty for a relay that doesn't need a sign-in.</summary>
        public string? Username { get; set; }

        public string? Password { get; set; }

        /// <summary>How long one SMTP command may take before the attempt counts as failed.</summary>
        public int TimeoutSeconds { get; set; } = 30;
    }

    public sealed class OutboxSettings
    {
        /// <summary>
        /// Whether this instance runs the background sender. Tests turn it off so they can queue emails without
        /// them being sent behind their backs; a deployment could also send from one instance only.
        /// </summary>
        public bool SenderEnabled { get; set; } = true;

        /// <summary>How often the sender looks for emails that are due.</summary>
        public int PollSeconds { get; set; } = 5;

        /// <summary>Tries before an email is given up on and marked Failed.</summary>
        public int MaxAttempts { get; set; } = 6;

        /// <summary>
        /// Emails to the same person about the same ticket that are queued within this many seconds of each other go
        /// out as one email. Each waits this long before it's sent so later ones can join it. 0 turns merging off.
        /// </summary>
        public int CoalesceSeconds { get; set; } = 120;
    }
}

/// <summary>Checks the <c>Mail</c> settings when the API starts, but only once mail is switched on.</summary>
public sealed class MailOptionsValidator : IValidateOptions<MailOptions>
{
    public const int MinReplyTokenKeyLength = 32;

    public ValidateOptionsResult Validate(string? name, MailOptions options)
    {
        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        List<string> failures = [];

        if (string.IsNullOrWhiteSpace(options.From) || !MailboxAddress.TryParse(options.From, out var from) || !from.Address.Contains('@'))
        {
            failures.Add("Mail:From must be an email address, e.g. \"Ticketline <support@example.com>\".");
        }

        if (string.IsNullOrWhiteSpace(options.Domain) || Uri.CheckHostName(options.Domain) != UriHostNameType.Dns)
        {
            failures.Add("Mail:Domain must be a domain name, e.g. \"example.com\".");
        }

        if (string.IsNullOrWhiteSpace(options.ReplyTokenKey) || options.ReplyTokenKey.Trim().Length < MinReplyTokenKeyLength)
        {
            failures.Add($"Mail:ReplyTokenKey must be a secret of at least {MinReplyTokenKeyLength} characters.");
        }

        var smtp = options.Smtp;
        if (string.IsNullOrWhiteSpace(smtp.Host))
        {
            failures.Add("Mail:Smtp:Host is required.");
        }

        if (smtp.Port is < 1 or > 65535)
        {
            failures.Add("Mail:Smtp:Port must be between 1 and 65535.");
        }

        if (!Enum.IsDefined(smtp.Security))
        {
            failures.Add("Mail:Smtp:Security must be None, StartTls or SslOnConnect.");
        }

        if (!string.IsNullOrEmpty(smtp.Username) && string.IsNullOrEmpty(smtp.Password))
        {
            failures.Add("Mail:Smtp:Password is required when Mail:Smtp:Username is set.");
        }

        if (smtp.TimeoutSeconds is < 1 or > 600)
        {
            failures.Add("Mail:Smtp:TimeoutSeconds must be between 1 and 600.");
        }

        var outbox = options.Outbox;
        if (outbox.PollSeconds is < 1 or > 3600)
        {
            failures.Add("Mail:Outbox:PollSeconds must be between 1 and 3600.");
        }

        if (outbox.MaxAttempts is < 1 or > 20)
        {
            failures.Add("Mail:Outbox:MaxAttempts must be between 1 and 20.");
        }

        if (outbox.CoalesceSeconds is < 0 or > 3600)
        {
            failures.Add("Mail:Outbox:CoalesceSeconds must be between 0 and 3600.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
