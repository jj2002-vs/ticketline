using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Ticketline.Api.Mail;

/// <summary>Opens connections to the outgoing mail server. One connection sends a whole batch.</summary>
public interface IMailTransport
{
    /// <summary>Connects (and signs in, if configured). Throws <see cref="MailSendException"/> if that fails.</summary>
    Task<IMailConnection> ConnectAsync(CancellationToken ct);
}

public interface IMailConnection : IAsyncDisposable
{
    /// <summary>Sends one message. Throws <see cref="MailSendException"/> if the server doesn't accept it.</summary>
    Task SendAsync(MimeMessage message, CancellationToken ct);
}

/// <summary>A message the mail server didn't accept, and whether trying again later could help.</summary>
public sealed class MailSendException(string message, bool permanent, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>
    /// True for a 5xx reply to the message itself (a bad or unknown recipient, a rejected message): retrying the
    /// same email can't succeed. Connection, sign-in, timeout and 4xx problems are worth retrying.
    /// </summary>
    public bool Permanent { get; } = permanent;
}

/// <summary>Sends through an SMTP relay with MailKit.</summary>
public sealed class SmtpMailTransport(IOptions<MailOptions> options) : IMailTransport
{
    public async Task<IMailConnection> ConnectAsync(CancellationToken ct)
    {
        var smtp = options.Value.Smtp;
        var host = smtp.Host ?? throw new InvalidOperationException("Mail:Smtp:Host is not configured.");
        var client = new SmtpClient { Timeout = smtp.TimeoutSeconds * 1000 };
        try
        {
            await client.ConnectAsync(host, smtp.Port, ToSocketOptions(smtp.Security), ct);
            if (!string.IsNullOrEmpty(smtp.Username))
            {
                await client.AuthenticateAsync(smtp.Username, smtp.Password ?? "", ct);
            }

            return new Connection(client);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            client.Dispose();
            // Can't reach or sign in to the relay: nothing about the emails themselves, so always worth retrying.
            throw new MailSendException("Couldn't connect to the mail server.", permanent: false, ex);
        }
    }

    private static SecureSocketOptions ToSocketOptions(SmtpSecurity security) => security switch
    {
        SmtpSecurity.None => SecureSocketOptions.None,
        SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        _ => SecureSocketOptions.StartTls,
    };

    private sealed class Connection(SmtpClient client) : IMailConnection
    {
        public async Task SendAsync(MimeMessage message, CancellationToken ct)
        {
            try
            {
                await client.SendAsync(message, ct);
            }
            catch (SmtpCommandException ex)
            {
                var code = (int)ex.StatusCode;
                throw new MailSendException($"The mail server replied {code}.", permanent: code is >= 500 and < 600, ex);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not MailSendException)
            {
                // Dropped connection, protocol error, timeout: transient as far as the email is concerned.
                throw new MailSendException("Sending was interrupted.", permanent: false, ex);
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (client.IsConnected)
                {
                    using var quit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await client.DisconnectAsync(quit: true, quit.Token);
                }
            }
            catch (Exception ex) when (ex is ServiceNotConnectedException or IOException or OperationCanceledException or ProtocolException)
            {
                // The messages are already accepted or already failed; a messy goodbye changes nothing.
            }
            finally
            {
                client.Dispose();
            }
        }
    }
}
